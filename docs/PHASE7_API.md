# Phase 7 API: Admin dashboard, reports, users, and audit

All routes in this document require the `AdminOnly` policy unless explicitly stated.
Dates in `from` and `to` are inclusive Africa/Cairo calendar dates (`yyyy-MM-dd`).
Supply both or neither. When omitted, date-based dashboard and report queries use the
last 30 Cairo calendar days, including today. Responses include the resolved dates and
an `asOf` UTC timestamp where a result is a current snapshot.

## Dashboard

### `GET /api/admin/dashboard?from=&to=&topLimit=`

Returns range metrics, dynamic top lists, and current liabilities.

```json
{
  "from": "2026-06-01",
  "to": "2026-06-30",
  "asOf": "2026-06-30T12:00:00+00:00",
  "newUsers": 42,
  "pendingSales": { "count": 3, "amount": 450.00 },
  "activatedCardsSold": 18,
  "revenue": 2700.00,
  "totalRedeemedValue": 830.50,
  "redemptionCount": 29,
  "redeemedFromCancelledCards": 0.00,
  "activeProviders": 7,
  "topProviders": {
    "metric": "RedeemedValue",
    "unit": "currency",
    "total": 830.50,
    "items": [
      { "providerId": "00000000-0000-7000-8000-000000000101", "providerName": "Example provider", "redeemedValue": 500.00, "redemptionCount": 16 }
    ]
  },
  "topCategories": {
    "metric": "RedeemedValue",
    "unit": "currency",
    "total": 830.50,
    "items": [
      { "categoryId": "00000000-0000-7000-8000-000000000102", "categoryName": "Example category", "redeemedValue": 500.00, "redemptionCount": 16 }
    ]
  },
  "topPlans": {
    "metric": "ActivatedCardCount",
    "unit": "cards",
    "total": 18,
    "items": [
      { "planId": "00000000-0000-7000-8000-000000000103", "planName": "Example plan", "activatedCardCount": 8, "revenue": 1200.00 }
    ]
  },
  "outstandingLiability": [
    { "kind": "GoodsCredit", "categoryId": null, "categoryName": "All categories", "unit": "currency", "remainingAmount": 1200.00 },
    { "kind": "ServiceCredit", "categoryId": "00000000-0000-7000-8000-000000000102", "categoryName": "Example category", "unit": "currency", "remainingAmount": 400.00 },
    { "kind": "ServiceUnits", "categoryId": null, "categoryName": "All categories", "unit": "units", "remainingAmount": 15.00 }
  ],
  "cardsExpiringInNext30Days": 2,
  "expiringLiabilityInNext30Days": []
}
```

Metric definitions:

- `newUsers`: users whose UTC `CreatedAt` falls within the selected Cairo date range.
- `pendingSales`: cards still `PendingPayment` whose `PurchasedAt` is in the range; amount is their `PricePaid`. This is not revenue.
- `activatedCardsSold` and `revenue`: cards activated in the range whose current status is `Active` or `Expired`; revenue is the sum of snapshotted `PricePaid`. `Cancelled` cards are excluded.
- `totalRedeemedValue` and `redemptionCount`: only `Completed` redemptions created in the range. `Reversed` redemptions are excluded.
- `redeemedFromCancelledCards`: the full total of completed redemptions in the range that have at least one allocation to a card currently `Cancelled`. This is informational and is not subtracted from `totalRedeemedValue`.
- `activeProviders`: providers currently marked active, independent of the selected date range.
- Top providers and categories rank completed redeemed value; ties use redemption count and then name. Top plans rank activated-card count; ties use revenue and then name. The plan list also returns revenue for context.
- Liability counts positive `RemainingAmount` values only for cards currently `Active` and not expired as of `asOf`. `GoodsCredit` and `ServiceCredit` are currency; `ServiceUnits` are units and are never combined with money. Rows are grouped by kind and category; null category means `All categories`.
- Expiring cards are active cards with positive balances and `ExpiresAt` in the half-open UTC window `[asOf, asOf + 30 days)`. The expiring liability uses the same eligibility and grouping rules.

### Dashboard sections

- `GET /api/admin/dashboard/sections?includeDisabled=false`
- `PUT /api/admin/dashboard/sections/{id}`

PUT body:

```json
{
  "title": "Outstanding balances",
  "titleAr": "الأرصدة المتبقية",
  "isEnabled": true,
  "sortOrder": 50
}
```

`Key`, `Kind`, and `Target` are migration-seeded, stable identifiers and cannot be changed through this endpoint.
The 12 default sections are inserted only when their key does not exist; later seeding never overwrites admin edits.

## Reports

All report routes share `from`, `to`, `page`, `pageSize`, and `format=json|csv`.
Report-specific filters are optional: `providerId`, `branchId`, `categoryId`,
`cashierUserId`, `userId`, `kind`, `status`, `minAmount`, `includeReversed`,
`includeExpired`, `includeEmpty`, and `days`.

JSON response shape:

```json
{
  "metadata": {
    "from": "2026-06-01",
    "to": "2026-06-30",
    "asOf": "2026-06-30T12:00:00+00:00",
    "dateFilter": "ActivatedAt"
  },
  "items": [],
  "page": 1,
  "pageSize": 50,
  "totalCount": 0,
  "totals": [{ "metric": "Revenue", "unit": "currency", "value": 0.00 }]
}
```

- `GET /api/admin/reports/sales`: grouped by Cairo day, plan group, plan, and category. Only cards activated during the range are sales; canceled cards are excluded. Revenue uses `PricePaid`.
- `GET /api/admin/reports/redemptions`: grouped by Cairo day, provider, branch, category, cashier, and status. Reversed rows are excluded unless `includeReversed=true`; a `status` filter may narrow the selected states.
- `GET /api/admin/reports/balances`: current positive balances by user and card. Supports `kind`, `categoryId`, and non-negative `minAmount`. Optional dates filter cards by `ActivatedAt`; without dates, this is a current snapshot and has no default range. `includeExpired=true` also includes expired cards, but cancelled and pending cards remain excluded.
- `GET /api/admin/reports/expiring-cards`: active, non-expired cards and their remaining balances. Without `from`/`to`, `days` defaults to 30 and must be 1–365; expiry is in `[asOf, asOf + days)`. With dates, the dates select the Cairo expiry period. Empty cards are omitted unless `includeEmpty=true`.
- `GET /api/admin/reports/settlements-summary`: grouped by provider and settlement status, for settlements whose period overlaps the selected range. Supports `providerId` and settlement `status`. `totalAmount` sums the provider-owed amount; `unpaidAmountOwed` includes `Draft` and `Approved` settlements, while `Paid` contributes zero.

For JSON, `totals` describe the complete filtered result, not only the current page.
CSV returns the complete matching report, not a page. CSV is streamed, encoded as UTF-8
with BOM, uses invariant numeric formatting, and prefixes formula-leading text cells
(`=`, `+`, `-`, `@`, tab, or CR) with an apostrophe. Exports above
`Reports:CsvMaxRows` (default 100,000) fail with `400`; rows are never silently truncated.
Every accepted export attempt writes a `ReportExported` audit entry. CSV
exports use a strict per-admin rate limit (`RateLimiting:ReportExportPermitLimit` per
`RateLimiting:ReportExportWindowSeconds`, default 10 per 60 seconds). The dashboard, JSON
reports, and audit log share a separate, higher per-admin limit
(`RateLimiting:ReportViewPermitLimit` per `RateLimiting:ReportViewWindowSeconds`, default
60 per 60 seconds). Rejected requests return `429` with `Retry-After`.

## User management

- `GET /api/admin/users?search=&role=&isActive=&page=&pageSize=`
- `GET /api/admin/users/{id}`
- `POST /api/admin/users/{id}/disable` with `{ "reason": "..." }`
- `POST /api/admin/users/{id}/enable`
- `POST /api/admin/users/{id}/roles` with `{ "roles": ["User"] }`
- `GET /api/admin/users/{id}/ledger?page=&pageSize=`

User profile responses contain email, display name, phone, current roles, card counts,
and up to five recent redemptions; password hashes and credentials are never returned.
Only `User` and `Admin` can be set through the roles endpoint. Provider and Cashier
roles remain managed by provider/staff workflows. Disabling revokes refresh tokens,
and JWT validation checks the current user active/lockout state and role set against
the database on every request, so already-issued access tokens are rejected immediately.
This immediate-revocation behavior adds a user/role database lookup to authenticated
requests. Self-disable and removal/disable of the last active Admin are rejected with
`409 Conflict`.

## Audit log

- `GET /api/admin/audit-logs?adminUserId=&action=&entityType=&entityId=&from=&to=&page=&pageSize=`

The endpoint is read-only. There are no update/delete paths for audit records.
Phase 7 entries include card activation/cancellation, balance adjustment, user
disable/enable and role changes, category/provider/branch disable, card-plan
activation/deactivation, dashboard-section edits, and report exports. Audit details
exclude passwords, refresh/access tokens, and QR token values.
