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

### No usable card

Creating a QR requires at least one `Active` card that has not passed its
`ExpiresAt`. Otherwise `POST /api/redemptions/qr` returns `400 Bad Request` with
the title `Active card required` and one of these codes:

| `code` | Returned when |
|---|---|
| `CardExpired` | The customer has cards and all of them are expired, whether or not the expiry job has run |
| `ActiveCardRequired` | The customer has no card, or at least one card is `PendingPayment` or `Cancelled`, even if the others are expired |

## Cashier workflow

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/provider/redemptions/scan` | Validate a QR and show eligible balances |
| `POST` | `/api/provider/redemptions/quote` | Preview deductions for selected items |
| `POST` | `/api/provider/redemptions/confirm` | Atomically complete the redemption |

The cashier must belong to an active branch for the provider. Confirmation uses
an idempotency key and atomically records balance deductions, ledger entries,
and notification data. A retry with the same branch, key and basket returns the
original result with `200`, including a retry sent while the first call is still
running: it waits for that call and returns its result. A network retry with the
same key is therefore safe and never deducts twice.

A `409` from confirm means a genuine conflict:

| `code` | Returned when |
|---|---|
| `redemption_confirmation_conflict` | The key already completed a redemption with a different basket, or the database reported a conflicting write |
| none | The QR was already used with a different key, was cancelled or replaced, or another update to the same balance or QR kept winning |

If the first call is still running after about 15 seconds, the retry returns `503`
`redemption_confirmation_unavailable` with `Retry-After`. Retry with the same key.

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
run. In both cases a rejected confirm counts as a failed attempt; a rejected
quote does not.

### Failed attempts and the locked QR

Only `/confirm` counts toward the lock. `/quote` and `/scan` never change the
counter, even when they fail.

| Confirm result | Counts |
|---|---|
| `400` `Card expired`, `Insufficient balance`, `Invalid catalog item` or `Inactive catalog item` | Yes |
| `403` because an item belongs to another provider | Yes |
| `400` validation error | No |
| QR unknown, expired, used or cancelled | No |
| `403` because of the cashier's branch assignment | No |
| `409` conflict, `429` or `503` | No |
| Retry of a completed or running redemption with the same idempotency key | No |

The counter belongs to the QR token and includes attempts by every cashier. The
fifth failed confirm returns `423 Locked` instead of its own error and locks the
token permanently. After that, scan, quote and confirm all return `423` for it,
and the status endpoint reports `Cancelled`. The customer must create a new QR,
which starts from zero.

Recommended cashier flow:

1. Scan the QR.
2. Always quote the basket before confirming it.
3. If the quote fails, never confirm. Show the reason, change the basket and
   quote again. Five failed confirms lock the customer's QR (`423`).
4. If the quote succeeds, confirm the same basket.
5. If confirm is still rejected, for example because the balance changed, go back
   to step 2.
