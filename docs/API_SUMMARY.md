# Consolidated API summary

Unless stated otherwise, application routes require a bearer access token. In
particular, the catalog and card-plan browsing routes are authenticated despite
their `Public*` endpoint class names. The API uses the routes as implemented; it
does not currently have a `/api/v1` prefix.

## Flutter user app

### Authentication and account

- `POST /api/auth/register`
- `POST /api/auth/login`
- `POST /api/auth/change-password` (authenticated)
- `POST /api/auth/confirm-email`
- `POST /api/auth/resend-confirmation`
- `POST /api/auth/forgot-password`
- `POST /api/auth/reset-password`
- `POST /api/auth/refresh`
- `POST /api/auth/logout`
- `GET /api/auth/me`

### Browse and purchase

- `GET /api/categories`
- `GET /api/categories/{id}/providers`
- `GET /api/providers/{providerId}/items`
- `GET /api/card-plan-groups`
- `GET /api/card-plan-groups/{id}/plans`
- `POST /api/cards/purchase`
- `GET /api/cards/my`
- `GET /api/wallet/transactions`

### Redemptions and notifications

- `POST /api/redemptions/qr`
- `GET /api/redemptions/qr/{tokenId}/status`
- `GET /api/notifications` (paged; optional `unreadOnly`)
- `POST /api/notifications/{id}/read`
- `POST /api/notifications/read-all`
- `GET /api/notifications/unread-count`
- `POST /api/devices`
- `DELETE /api/devices/{token}`

## Cashier app

Routes are in the provider redemption group and require cashier authorization:

- `POST /api/provider/redemptions/scan`
- `POST /api/provider/redemptions/quote`
- `POST /api/provider/redemptions/confirm`

The QR token is a credential: do not persist it in logs or analytics. Cashiers should
use the quote/confirm workflow and handle expired or already-locked tokens as errors.
After the configured failed-confirmation threshold, confirm returns `423 Locked`
for that QR token.

## Provider portal

Provider owner routes are scoped to the signed-in provider:

- `GET /api/provider/dashboard`
- `GET /api/provider/transactions`
- `GET /api/provider/transactions/{id}`
- `GET /api/provider/settlements`
- `GET /api/provider/settlements/{id}`
- Catalog items: `GET|POST /api/provider/items`,
  `PUT /api/provider/items/{id}`, `PATCH /api/provider/items/{id}/activate`,
  `PATCH /api/provider/items/{id}/deactivate`,
  `POST /api/provider/items/bulk-prices`, and `DELETE /api/provider/items/{id}`.
- Staff: `GET /api/provider/staff`,
  `POST /api/provider/branches/{branchId}/staff-accounts`, and
  `POST /api/provider/staff/{id}/disable`, `/enable`, and `/reset-password`.

## Admin dashboard

Admin-only route groups:

- Catalog: `/api/admin/categories`, `/api/admin/providers`,
  `/api/admin/providers/{providerId}/branches`, `/api/admin/staff`,
  `/api/admin/items`
- Staff accounts: `POST /api/admin/branches/{branchId}/staff-accounts`
- Card plans: `/api/admin/card-plan-groups`, `/api/admin/card-plans`, and
  `/api/admin/card-plans/{planId}/entitlements`
- Cards and balances: `GET /api/admin/cards`, card activate/cancel actions, and
  `POST /api/admin/balances/{id}/adjust`
- Settlements/redemptions: `/api/admin/settlements` and
  `POST /api/admin/redemptions/{id}/reverse`
- Dashboard: `GET /api/admin/dashboard`,
  `/api/admin/dashboard/sections`
- Reports: `/api/admin/reports/sales`, `/redemptions`, `/balances`,
  `/expiring-cards`, and `/settlements-summary`
- Users and audit: `/api/admin/users` and `GET /api/admin/audit-logs`

See [Phase 8C](./PHASE8C_API.md) for staff accounts,
[Phase 7 API details](./PHASE7_API.md) for dashboard/report query semantics and
the [Phase 8B runbook](./PHASE8B.md) for notifications, operations, and health.

## Operational endpoints

- `GET /health/live`: anonymous liveness probe, no dependency checks.
- `GET /health/ready`: anonymous readiness probe, database dependency only.
- Swagger UI is enabled only in Development.
