# Whole-system acceptance tests

This document maps the 15 specified acceptance groups to the assertions in
[WholeSystemAcceptanceTests.cs](../tests/MoneyGrowth.IntegrationTests/WholeSystemAcceptanceTests.cs).
Line numbers refer to that file as of 2026-12-30 and move when it is edited; the `// Group N` comments in the
file do not.

- **PASS**: everything specified for the group is asserted, and the assertion passed.
- **WEAKER**: the test passed, but part of the group is checked less strictly than specified. The gap is described.
- **MISSING**: nothing asserts it.

No assertion failed, on SQLite or on SQL Server.

## Tests

| Test | SQLite | SQL Server | Covers |
|---|---|---|---|
| `WholeSystem_OperatesThroughTheHttpApi` | yes | yes, `_OnSqlServer` | Steps 1-43 |
| `ExpiredCard_IsRejectedBecauseOfExpiryBeforeTheJobRuns` | yes | yes, `_OnSqlServer` | Steps E1-E4 |
| `ReversalAfterPaid_RestoresUnitsInTheWallet` | yes | yes, `_OnSqlServer` | Step V1 |
| `ExpiringCards_CountOnlyCardsInsideTheThirtyDayWindow` | yes | yes, `_OnSqlServer` | Step X1 |
| `AdminAndProviderRoutes_RejectEveryOtherRole` | yes | no: authorization does not depend on the database | Step A1 |
| `InsufficientBalance_IsNeverCoveredByTheOtherCreditKind` | yes | no: the rule is in-memory allocation, not SQL | Steps K1-K2 |

Prices: Wash 10, Milk 40, Haircut 60. Cards: Laundry 300 (50 `WASH` units, 30 days) and Al-Mostafa 1000
(goods 1000, service 250, 365 days).

## The 15 groups

| Group | Steps | Endpoint calls | Expected | Lines | Result |
|---|---|---|---|---|---|
| 1. New category | 1, 37, 39 | `POST /api/admin/categories`; `GET /api/categories`; `GET /api/admin/reports/sales`; `GET /api/admin/reports/redemptions` | Three new categories in the public list and the redemption report; Laundry, the only category with its own card sale, in the sales report | 1490-1501, 1167-1187, 1239-1246 | PASS |
| 2. Purchase and activation | 2-5 | `POST /api/cards/purchase`; `POST /api/admin/cards/{id}/activate` twice; `GET /api/wallet/summary`; `GET /api/wallet/transactions` | `PendingPayment` with no balances; 50 units and the same balance ids after both activations; one `Purchase` entry of 50; `WASH` 50 | 605-657 | PASS |
| 3. Two washes | 6-9 | `POST /api/provider/redemptions/scan`, `/quote`, `/confirm` twice with one key; wallet summary and transactions | Scan shows "Acceptance customer" and only `WASH` 50; total 20; same redemption id; units 48; ledger -2, `BalanceAfter` 48 | 659-712 | PASS |
| 4. Used QR | 10 | `POST /api/provider/redemptions/confirm` with a new key | 409 | 714-722 | PASS |
| 5. Laundry card at the supermarket | 11 | `POST /api/provider/redemptions/confirm`; wallet summary | 400; units still 48, goods 0 | 724-740 | PASS |
| 6. Al-Mostafa 1000 | 12-14, 17 | Purchase, activate, three confirms, one scan, wallet summary after each | 1000/250, then 880/250, then 880/190; Wash leaves 880/190 and units 47 | 742-793, 820-844 | PASS |
| 7. Insufficient balance and lock | 15-17 | Five `confirm` calls for Milk x100; wallet summary; new QR; scan; confirm | Attempts 1-4: 400 "Insufficient balance"; attempt 5: 423 "QR token locked"; 880/190/48 unchanged; the new QR scans, then completes Wash x1 (units 47) | 795-844 | PASS |
| 8. Expired QR | 18-19 | `confirm` after the QR expires; `GET /api/redemptions/qr/{id}/status`; five more `confirm` calls | 400 and `Expired`; the lock then comes on the fifth later failure, not the fourth | 846-888 | PASS |
| 9. Expired card | 25-26, E1-E4 | `quote`, `confirm`, `POST /api/redemptions/qr`; expiry job; `GET /api/cards/my`; wallet summary; `GET /api/notifications` | 400 "Card expired", code `CardExpired`, before and after the job; a new QR gives 400 "Active card required", code `CardExpired`; 400 "Insufficient balance" without a code when expiry is not the only reason. After the job: `Expired`, units kept on the card (47; 50 in E3), gone from the summary, one `CardExpired` notification | 963-1013, 406-521 | PASS |
| 10. Settlements | 27-30 | `POST /api/admin/settlements/generate`, `/{id}/approve`, `/{id}/pay`; `GET /api/admin/settlements`; `GET /api/provider/settlements` | Laundry 30, hidden from the provider as Draft and visible as `Paid`; Supermarket 120; Barber 60 in the admin list under "Barber Provider"; duplicate period 409 | 1015-1078 | PASS |
| 11. Reversal after Paid | 31-34, V1 | `POST /api/admin/redemptions/{id}/reverse` twice; `GET /api/admin/settlements/{id}`; two later `generate` calls; wallet transactions and summary; `GET /api/cards/my` | Units 47 to 48 in the wallet summary and on the card, and still 48 after the second reversal (409); `Refund` +1, `BalanceAfter` 48; Paid stays 30; next settlement has one adjustment of -10; the one after has none and totals 0 | 1080-1134, 294-352 | PASS |
| 12. Dashboard and reports | 24, 35-38, X1 | `GET /api/admin/dashboard`; `GET /api/admin/reports/{sales, redemptions, balances, expiring-cards, settlements-summary}`, JSON and CSV | Revenue 1300; redeemed 200 (20+120+60, without the reversed 10); goods 880, service 190, units 47 before and 0 after expiry; no kinds summed; balances report equals the dashboard; of cards expiring in 10 days, in 40 days and never, dashboard and report both count exactly 1, the 10-day card | 957-961, 1136-1237, 223-292, 553-595, commission check in `SendAsync` (1971-1996) | PASS |
| 13. Security | 1, 20-22, 40-41, A1 | Every route under `/api/admin` (63), `/api/provider` (17) and `/api/provider/redemptions` (3) with each wrong role and without a token; `confirm` as another provider's cashier; `POST /api/admin/users/{id}/disable`; `POST /api/admin/branches/{id}/staff-accounts`; `POST /api/provider/branches/{id}/staff-accounts`; `POST /api/provider/staff/{id}/disable`; `POST /api/admin/users/{id}/reset-password`; every authenticated `/api` route while a password change is due | 403 for a wrong role, 401 without a token; foreign cashier 403 with nothing deducted; 401 for access and refresh after disabling; provider owner, new cashier and customer after a reset: 403 `PasswordChangeRequired` except on change-password, logout, refresh and me; the cashier works after the change and gets 401 once the provider disables them | 154-211, 890-930, 1248-1264, 1532-1535, 1739-1818, 1843-1907 | PASS |
| 14. Notifications | 42 | `GET /api/notifications` as the customer and as an unrelated user | `CardActivated`, `RedemptionCompleted`, `RedemptionReversed`, `CardExpired`; the unrelated user has none; no QR token or "secret" in `body`, `bodyAr` or `dataJson` | 1266-1301 | PASS |
| 15. Audit | 23, 43 | `GET /api/admin/audit-logs`; `POST`, `PUT`, `PATCH`, `DELETE` on the same path | `CardActivated`, `BalanceAdjusted`, `SettlementGenerated`, `SettlementApproved`, `SettlementPaid`, `RedemptionReversed`, `StaffAccountCreated`, `StaffDisabled`; 405 for each write method | 1303-1337 | PASS |

## Gaps

### WEAKER

Nothing.

### MISSING

Nothing.

### Narrow points in groups marked PASS

- Groups 4, 5 and 8 assert the HTTP status, not the error title.
- Group 7: the API does not expose the failed-attempt counter, so the acceptance test asserts the response to each of
  the five attempts. `RedemptionEndpointsTests` reads the stored counter.
- Group 9: a customer whose cards have all expired cannot create a new QR. That request returns "Active card
  required" with code `CardExpired`. The other code, `ActiveCardRequired` (no card, or a card that is neither active
  nor expired), is covered by `RedemptionEndpointsTests`, on SQLite only.
- Group 12: in the main scenario the expiring-cards comparison is 0 to 0. Step X1 is the one that proves the count.
- Group 14 does not check notification titles for tokens.
- Group 15 checks that each action exists, not its entity id or administrator id. Write methods are tried on the
  collection path only.
- In group 13, editing another provider's item may return either 403 or 404. Customers register themselves, so their
  forced password change is reached through the administrator's reset. The staff account rules themselves (one-time
  password, isolation, duplicates, concurrency) are covered by `StaffAccountTests`.

## Credit kinds stay separate

`InsufficientBalance_IsNeverCoveredByTheOtherCreditKind` (lines 87-118 and 354-400) gives a customer one card per case.

| Step | Goods | Service | Rejected | Accepted with the same QR |
|---|---|---|---|---|
| K1 | 10 | 5000 | Milk (40): 400 "Insufficient balance", balances unchanged | Haircut (60) |
| K2 | 5000 | 10 | Haircut (60), no units: 400 "Insufficient balance", balances unchanged | Milk (40) |

## Steps

| Step | What happens | Lines |
|---|---|---|
| 1 | Create the admin, categories, providers, branches, cashiers, items, plans and customer | 1482-1705 |
| 2 | Empty wallet, then purchase Laundry 300 | 605-619 |
| 3 | Wallet while payment is pending | 621-626 |
| 4 | Activate twice | 628-638 |
| 5 | Purchase ledger entry and wallet units | 640-657 |
| 6 | Laundry cashier scans | 659-667 |
| 7 | Quote 2 Wash | 668-677 |
| 8 | Confirm, then repeat with the same key | 678-695 |
| 9 | Units and ledger after the wash | 697-712 |
| 10 | Confirm the used QR with another key | 714-722 |
| 11 | Laundry card at the Supermarket cashier | 724-740 |
| 12 | Purchase and activate Al-Mostafa 1000 | 742-761 |
| 13 | Milk x3 | 763-777 |
| 14 | Haircut x1 | 779-793 |
| 15 | Milk x100 five times: four rejections, then the lock | 795-818 |
| 16 | New QR after the lock scans all three balances | 820-830 |
| 17 | The same new QR completes Wash x1 | 831-844 |
| 18 | Another QR scans the two Al-Mostafa balances, then expires | 846-872 |
| 19 | Five more failures on that QR | 874-888 |
| 20 | Customer calls an admin endpoint | 890-895 |
| 21 | Laundry provider edits a Supermarket item | 897-912 |
| 22 | Barber cashier tries to redeem a wash | 914-930 |
| 23 | Adjust goods +1 to 881, then -1 to 880, each with its `Adjustment` ledger entry | 932-955 |
| 24 | Dashboard balances before expiry | 957-961 |
| 25 | After expiry, before the job: a wash is quoted from service credit, not from the expired units | 963-990 |
| 26 | Run the expiry job | 992-1013 |
| 27 | Laundry settlement, hidden from the provider as Draft | 1015-1028 |
| 28 | Supermarket and Barber settlements; admin list | 1030-1049 |
| 29 | Generate the same period again | 1051-1055 |
| 30 | Approve and pay | 1057-1078 |
| 31 | Reverse the single wash | 1080-1087 |
| 32 | Reverse it again; Paid settlement unchanged | 1089-1099 |
| 33 | Two later Laundry settlements | 1101-1114 |
| 34 | Refund ledger entry; 48 units on the expired card, none in the summary | 1116-1134 |
| 35 | Dashboard | 1136-1146 |
| 36 | Balances and expiring-cards reports | 1148-1165 |
| 37 | Sales and redemption reports | 1167-1187 |
| 38 | Balance filters, settlement summary, CSV exports | 1189-1237 |
| 39 | Public categories | 1239-1246 |
| 40 | Disable a user | 1248-1261 |
| 41 | New cashier: password gate, change, scan, then disabled by the provider; password gate for a customer after an administrator's reset | 1263-1264, 1771-1818 |
| 42 | Notifications | 1266-1301 |
| 43 | Audit log | 1303-1337 |
| E1 | Customer owns only Laundry 300; quote succeeds 30 seconds before expiry | 406-431 |
| E2 | One second after expiry: confirm and quote give `CardExpired`; a new QR is refused with "Active card required", code `CardExpired` | 433-455 |
| E3 | Card still `Active` with 50; run the job; `Expired` with 50, one notification | 457-475 |
| E4 | After the job, with a live card of goods 10: Wash x1 gives `CardExpired`; Wash x51 and Milk x1 give "Insufficient balance" | 477-520 |
| V1 | Reverse a paid wash while the card is active: 47 to 48 in the summary and on the card | 298-352 |
| X1 | Cards expiring in 10 days, in 40 days and never; a 45-day window finds the first two | 224-292 |
| A1 | Call every admin, provider and cashier route with every other role and without a token | 154-211 |

## Arranged outside the HTTP API

Everything else in these tests goes through HTTP.

| What | How | Lines |
|---|---|---|
| First administrator | Created with `UserManager`, because no endpoint creates the first one | 1707-1722 |
| Card expiry | `CardExpiryJob.ProcessBatchAsync` is called directly instead of waiting for the hosted service | 1476-1480 |
| Time | `MutableTimeProvider` replaces the clock. It moves past QR and card expiry, and in the main scenario it moves back afterwards | 858, 874, 975, 994, 418, 433 |
| Later settlements | Generated for tomorrow and the day after without moving the clock | 1101-1112 |
| Rate limits | Raised to 1000 in the test host only, for authentication, account security and, in the main scenario, report exports | 40-59, 66-83, 90-95, 213-221 |
| Route list | Read from `EndpointDataSource`, so new routes are included in the password-change and role checks; placeholders get random GUIDs | 1820-1838 |
| Database | SQLite in memory; on SQL Server, a new database per test with the real migrations | 53, 78, 130, 147 |

## Running them

```bash
dotnet test tests/MoneyGrowth.IntegrationTests --filter "FullyQualifiedName~WholeSystemAcceptanceTests"
```

The SQL Server versions are skipped unless `RUN_SQLSERVER_TESTS=true`. See [PHASE8A.md](PHASE8A.md) for the
connection options.
