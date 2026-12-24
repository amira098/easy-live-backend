# Phase 8A

## 8A-1: SQL Server concurrency and card expiry

### SQL Server test gating

Every SQL Server test uses `SqlServerFactAttribute`. When
`RUN_SQLSERVER_TESTS` is not exactly `true` (case-insensitive), xUnit reports the
test as skipped with the reason `Set RUN_SQLSERVER_TESTS=true to run SQL Server
Testcontainers tests.` The test is no longer reported as a pass when it did not
run.

CI sets `RUN_SQLSERVER_TESTS=true`, filters for `FullyQualifiedName~SqlServer`,
writes a TRX result, and fails if the TRX `Counters/executed` value is zero.

### SQL Server concurrency tests

The test project starts a SQL Server 2022 Testcontainers instance, creates a
fresh database, and runs real EF Core migrations. `SqlServerApiFactory` points
the real `WebApplicationFactory<Program>` at that database; it never calls
`EnsureCreated`.

The following named tests are defined:

1. `ConcurrentRedemptionConfirms_NeverOverspendAndConsumeQrOnce`
2. `ParallelIdempotencyCalls_DeductOnceAndReturnSameResult`
3. `ParallelSettlementGeneration_UsesUniqueLiveLineAndFailsCleanly`
4. `ParallelActivation_CreatesBalancesAndPurchaseLedgerOnce`
5. `ParallelReversal_RestoresBalanceOnceAndOtherCallGetsConflict`
6. `ParallelAdjustmentAndRedemption_PreserveFinalBalanceAndNeverGoNegative`
7. `PhaseMigrationsApplyOnSqlServerAndCreateExpiryUniquenessIndex`

The first six use real HTTP endpoints, real transactions, and SQL Server
concurrency tokens. The migration test verifies applied migrations and the
expiry-notification uniqueness index.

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
