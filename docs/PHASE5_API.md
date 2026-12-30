# Phase 5 API: QR redemption

Routes require bearer authentication by default. User QR routes are scoped to
the authenticated user. Cashier routes require `CashierOnly` and the per-user
`cashier` rate-limit policy.

## User QR routes

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/redemptions/qr` | Create a single-use QR token |
| `GET` | `/api/redemptions/qr/{tokenId}/status` | Get the caller's token status |

The raw token is returned only when created; the database stores its SHA-256
hash. Treat the token as a credential and do not log or persist it in analytics.

## Cashier workflow

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/provider/redemptions/scan` | Validate a QR and show eligible balances |
| `POST` | `/api/provider/redemptions/quote` | Preview deductions for selected items |
| `POST` | `/api/provider/redemptions/confirm` | Atomically complete the redemption |

The cashier must belong to an active branch for the provider. Confirmation uses
an idempotency key and atomically records balance deductions, ledger entries,
and notification data. Replays for the same branch and key return the original
result.

Goods items deduct only `GoodsCredit`. Service items deduct matching
`ServiceUnits` first and then `ServiceCredit`; neither item type can consume the
other type's credit.

### Uncovered basket: `CardExpired` or insufficient balance

Quote and confirm return `400 Bad Request` when the customer's balances cannot
cover the whole basket. The problem details separate two cases:

| `title` | `code` | Returned when |
|---|---|---|
| `Card expired` | `CardExpired` | No unexpired card can pay for any part of the basket, and the customer's expired cards would have covered all of it |
| `Insufficient balance` | none | Every other uncovered basket, including one that the expired cards would not have covered, or that an unexpired balance could pay for in part |

A card counts as expired from its `ExpiresAt`, whether or not the expiry job has
run. Both cases count as a failed confirmation attempt. A customer whose cards
have all expired cannot create a new QR: `POST /api/redemptions/qr` still returns
`400` with the title `Active card required` and no `code`.

### Locked QR response

Repeated failed confirmations can lock the QR token. Confirmation then returns
`423 Locked`; clients must stop retrying that token and request a new QR. The
token status endpoint reports token state but does not unlock a locked token.
