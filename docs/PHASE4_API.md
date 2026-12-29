# Phase 4 API: Card purchase, wallet, and ledger

Every route requires a bearer access token. User routes are scoped to the
authenticated account; administrative card and balance routes require
`AdminOnly`.

## User card and wallet routes

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/cards/purchase` | Start purchase of an active plan |
| `GET` | `/api/cards/my` | List the current user's cards and balances |
| `GET` | `/api/wallet/summary` | Get separate goods and service balances with per-card breakdowns |
| `GET` | `/api/wallet/transactions?cardId=&from=&to=&page=&pageSize=` | List the current user's ledger entries |

The wallet summary includes `goodsBalance` (active, unexpired `GoodsCredit`),
`serviceBalance` (active, unexpired `ServiceCredit`), and a `serviceUnits` list
grouped by service code and category. Service units remain quantities and are
never added to monetary balances. Each total includes its next expiry and
per-card breakdown; service-unit groups include their own breakdowns.

Purchase creates a `PendingPayment` card and snapshots the plan and its
entitlements. The configured payment provider is currently manual; accepted
payments still require an admin activation before balances and purchase ledger
entries are created.

## Admin card and balance routes

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/cards?userId=&status=&plan=&page=&pageSize=` | Search cards |
| `POST` | `/api/admin/cards/{id}/activate` | Activate a pending card and create balances |
| `POST` | `/api/admin/cards/{id}/cancel` | Cancel a pending or active card |
| `POST` | `/api/admin/balances/{id}/adjust` | Apply a balance adjustment |

Activation and balance adjustments write ledger and audit records. Active-card
cancellation zeros remaining balances and records refund ledger entries.
