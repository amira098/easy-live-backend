# Phase 6 API: Provider portal, settlements, and reversals

All provider-portal routes require `ProviderOnly` and are scoped to the
authenticated provider owner. Settlement administration and reversal routes
require `AdminOnly`.

## Provider portal

| Method | Route | Query |
|---|---|---|
| `GET` | `/api/provider/dashboard` | Provider totals and rankings |
| `GET` | `/api/provider/transactions?branchId=&cashierUserId=&from=&to=&status=&page=&pageSize=` | List provider redemptions |
| `GET` | `/api/provider/transactions/{id}` | Read one provider redemption |
| `GET` | `/api/provider/settlements?page=&pageSize=` | List provider settlements |
| `GET` | `/api/provider/settlements/{id}` | Read one provider settlement |

These are read-only provider views.

## Admin settlements

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/admin/settlements/generate` | Generate a draft for a provider/date range |
| `GET` | `/api/admin/settlements?providerId=&status=&periodStart=&periodEnd=&page=&pageSize=` | Search settlements |
| `GET` | `/api/admin/settlements/{id}` | Get settlement and lines |
| `POST` | `/api/admin/settlements/{id}/approve` | Approve a draft |
| `POST` | `/api/admin/settlements/{id}/pay` | Mark an approved settlement paid |
| `DELETE` | `/api/admin/settlements/{id}` | Soft-delete a draft |
| `GET` | `/api/admin/settlements/{id}/export` | Download UTF-8-BOM CSV |
| `POST` | `/api/admin/redemptions/{id}/reverse` | Reverse a completed redemption |

Settlement periods use inclusive Cairo calendar dates, resolved to a half-open
UTC interval. Overlapping live settlements are rejected. The settlement's
`totalAmount` and each line's `amount` are the amounts owed to the provider,
calculated by `ISettlementValueCalculator`; reversal adjustments are negative.
Settlement CSV columns are
`Kind,ProviderName,RedemptionId,Amount,ReversalReason`. Text cells are quoted
and formula-leading values are apostrophe-prefixed; numeric cells use invariant
formatting.
