# Phase 8A

## 8A-1: SQL Server concurrency and card expiry

### SQL Server test gating

Every SQL Server test uses `SqlServerFactAttribute`. When
`RUN_SQLSERVER_TESTS` is not exactly `true` (case-insensitive), xUnit reports the
test as skipped. The test is no longer reported as a pass when it did not run.

The attribute also adds the xUnit trait `Category=SqlServer` to every test that
uses it. CI sets `RUN_SQLSERVER_TESTS=true`, filters for `Category=SqlServer`,
prints the executed test names, and fails if fewer tests executed than
`MIN_SQLSERVER_TESTS` in `.github/workflows/ci.yml`. Raise that value when adding
a SQL Server test.

### Running without Docker

Testcontainers is the default. Set `SQLSERVER_TEST_CONNECTION` to an admin
connection string to use an existing instance instead:

```powershell
$env:RUN_SQLSERVER_TESTS = "true"
$env:SQLSERVER_TEST_CONNECTION = "Server=localhost\SQLEXPRESS;Trusted_Connection=True;TrustServerCertificate=True"
dotnet test tests/MoneyGrowth.IntegrationTests --filter "Category=SqlServer"
```

The login must be able to create databases and view server state. Each test
creates a database named `MoneyGrowth_Test_<id>`, applies the real migrations, and
drops it afterwards. If a run is killed, its databases can remain and are safe to
drop. MARS is always disabled on the test connection, whatever the variable says.

`LargeDataSet_ReturnsTheRightPageAndTotalsWithinTheTimeBudget` seeds 50,000
ledger entries and 20,000 redemptions. On a machine with little free memory, set
`LARGE_DATA_TEST_SCALE` to a number from 0.1 to 1, to shrink the data set. CI
leaves it unset, so it always runs the full size. The test prints the time of
every call.

### SQL Server concurrency tests

The test project uses a SQL Server 2022 Testcontainers instance (or the existing
instance described above), creates a fresh database, and runs real EF Core migrations. `SqlServerApiFactory` points
the real `WebApplicationFactory<Program>` at that database; it never calls
`EnsureCreated`.

The following named tests are defined:

1. `ConcurrentRedemptionConfirms_NeverOverspendAndConsumeQrOnce`
2. `ParallelIdempotencyCalls_DeductOnceAndReturnSameResult`
3. `ParallelSettlementGeneration_UsesUniqueLiveLineAndFailsCleanly`
4. `ParallelSettlementGeneration_EightCallsRemainCleanAcrossFiveIterations`
5. `ParallelActivation_CreatesBalancesAndPurchaseLedgerOnce`
6. `ParallelReversal_RestoresBalanceOnceAndOtherCallGetsConflict`
7. `ParallelAdjustmentAndRedemption_PreserveFinalBalanceAndNeverGoNegative`
8. `Phase8A2MigrationAndChangePasswordWorkOnSqlServer`
9. `PhaseMigrationsApplyOnSqlServerAndCreateExpiryUniquenessIndex`
10. `FixCardBalanceConcurrencyToken_PreservesExistingBalancesWithToken`
11. `CardExpiryJob_RunsWithRetryingStrategyAndCreatesOneExpiryNotification`
12. `CardExpiryJob_ExpiresEveryMatchingCardInOneBatchWithoutMars`
13. `CardExpiryJob_SecondBatchChangesNothing`
14. `CardExpiryJob_TwoParallelRunsExpireEachCardOnce`
15. `CardExpiryJob_OverlappingInstancesExpireEachCardOnce`
16. `WholeSystem_OperatesThroughTheHttpApi_OnSqlServer`
17. `ExpiredCard_IsRejectedBecauseOfExpiryBeforeTheJobRuns_OnSqlServer`
18. `ExpiringCards_CountOnlyCardsInsideTheThirtyDayWindow_OnSqlServer`
19. `ReversalAfterPaid_RestoresUnitsInTheWallet_OnSqlServer`
20. `TemporaryPassword_IsReturnedOnceAndNeverLoggedOrStored_OnSqlServer`
21. `NewCashier_ChangesPasswordThenRedeemsForOwnBranchOnly_OnSqlServer`
22. `DisabledStaff_LoseRedemptionAndSessionsImmediately_OnSqlServer`
23. `Provider_CannotTouchAnotherProvidersStaff_OnSqlServer`
24. `DuplicateEmail_ReturnsConflictAndCreatesNothing_OnSqlServer`
25. `ParallelStaffCreation_SameEmailCreatesOneAccountAndDistinctEmailsAllSucceed`
26. `ParallelStaffChanges_NeverFailWithServerErrorAndLeaveConsistentState`

The first seven use real HTTP endpoints, transactions, and SQL Server
concurrency behavior. The migration tests apply migrations, verify the
expiry-notification uniqueness index, exercise the account-security migration,
and preserve existing balance data through the concurrency-token migration.

### Card expiry job

`CardExpiryJob` is a hosted background service with a configurable interval
(`Notifications:CardExpiryJobIntervalMinutes`, default 60 minutes) and bounded
batch size (`Notifications:CardExpiryBatchSize`, default 100).

For SQL Server it executes one atomic conditional `UPDATE TOP (@BatchSize)`
with `WHERE Status = Active AND ExpiresAt <= now` and `OUTPUT` for the newly
expired card IDs. The status update and notification inserts occur in the same
transaction. A second instance cannot update the same card because the status
condition changes to `Expired` after the first update. The job does not mutate
balances or ledger entries.

The job creates one `CardExpired` notification per newly expired card and logs
only marked/notification counts. It does not write `AdminAuditLog`.

### Dashboard and redemption behavior

The dashboard definitions remain unchanged:

- `Active` and `Expired` cards count as sold revenue.
- Only active, unexpired cards contribute to outstanding liability.

The integration test for the expiry job verifies that sales remain unchanged
and that the expired card leaves the liability total. A separate integration
test verifies that redemption rejects a card whose expiry is already past even
when the expiry job has not run.

## 8A-2: Account security

### Email confirmation and password reset

Email confirmation and password reset are disabled by default through
`Auth:RequireConfirmedEmail` and `Auth:PasswordResetEnabled`. Development and
Testing register `ConsoleEmailSender`; Production requires a real `IEmailSender`
at startup whenever either feature is enabled. When both features are disabled,
Production registers a disabled sender but registration/login do not attempt
email delivery. The disabled sender fails explicitly if code attempts delivery.

Confirmation tokens live for 24 hours and password-reset tokens for one hour.
Production confirmation/reset URLs must be HTTPS and use an explicitly allowed
host. The `forgot-password` response is generic and has a minimum response delay.

### Password-change enforcement

Administrative password resets issue a generated temporary password and mark
the account `MustChangePassword`. Authenticated API requests are blocked until
the user changes their password; `POST /api/auth/change-password` is the
permitted change route. Changing the password clears the flag and revokes
existing refresh tokens.

### Account security rate limits

The in-memory account security limiter applies per normalized email or user key.
Its defaults are 5 requests per 60 seconds and are configured through
`RateLimiting:AccountSecurityPermitLimit` and
`RateLimiting:AccountSecurityWindowSeconds`. It is process-local, not distributed.

### Migration and verification

`Phase8A2AccountSecurity` adds `AppUser.MustChangePassword`. SQLite integration
coverage exercises the account-security workflows; the SQL Server gated
`Phase8A2MigrationAndChangePasswordWorkOnSqlServer` test verifies migration and
password-change behavior against SQL Server Testcontainers.
