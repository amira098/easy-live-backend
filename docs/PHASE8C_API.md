# Phase 8C API: staff accounts

Administrators and provider owners create cashier and manager accounts directly, so staff no longer have to register
themselves. `POST /api/admin/staff` still assigns a user who already exists.

| Method | Route | Access | Purpose |
|---|---|---|---|
| `POST` | `/api/admin/branches/{branchId}/staff-accounts` | `AdminOnly` | Create a staff account for any branch |
| `POST` | `/api/provider/branches/{branchId}/staff-accounts` | `ProviderOnly` | Create a staff account for an own branch |
| `GET` | `/api/provider/staff?branchId=&isActive=&page=&pageSize=` | `ProviderOnly` | Page through own staff, including disabled staff |
| `POST` | `/api/provider/staff/{id}/disable` | `ProviderOnly` | Stop redemption rights and sessions |
| `POST` | `/api/provider/staff/{id}/enable` | `ProviderOnly` | Undo the provider's own disable |
| `POST` | `/api/provider/staff/{id}/reset-password` | `ProviderOnly` | Issue a new temporary password |

`{id}` is the staff assignment id (`staffId` in the creation response, `id` in the list), not the user id. A branch or
staff member of another provider returns `404`.

## Creating an account

```json
{
  "fullName": "Mona Ali",
  "email": "mona@example.com",
  "phone": "+20 100 000 0000",
  "role": "Cashier"
}
```

`phone` is optional. `role` is `Cashier` (default) or `Manager`; anything else returns `400`. Response `201`:

```json
{
  "staffId": "11111111-1111-4111-8111-111111111111",
  "userId": "22222222-2222-4222-8222-222222222222",
  "branchId": "33333333-3333-4333-8333-333333333333",
  "fullName": "Mona Ali",
  "email": "mona@example.com",
  "phone": "+20 100 000 0000",
  "role": "Cashier",
  "mustChangePassword": true,
  "temporaryPassword": "<shown once>"
}
```

- The temporary password appears only in this response and in the reset response. It is not logged, audited, sent as a
  notification or returned by any other route. If it is lost, reset it.
- The email is already confirmed. Until the password is changed, every route except change-password, logout, refresh
  and me returns `403 PasswordChangeRequired`.
- Both staff roles get the `Cashier` authorization role, as with `POST /api/admin/staff`. `Manager` is stored on the
  assignment and currently grants nothing extra.

## Disable, enable, reset

**Disable** deactivates all of the person's assignments at this provider and revokes their refresh tokens. If the
account belongs only to this provider, it is also deactivated, so existing access tokens return `401` at once.

**Accounts that do not belong only to the provider.** An administrator can assign any existing user to a branch, for
example a customer with a wallet. If the user has any role besides `Cashier`, or has ever been assigned to another
provider, the provider can end the assignment but not control the account:

- `reset-password` returns `403 StaffAccountNotManaged`; only an administrator can reset it. The list shows this as
  `canResetPassword: false`.
- `disable` stops redemption immediately and revokes refresh tokens, but the person can still sign in to their own
  account.

**Enable** reverses only the provider's own disable. It returns `409 StaffAccountDisabled` if an administrator disabled
the account, including when the administrator did so after the provider. An administrator's enable restores sign-in but
not the assignment; the provider's enable or `POST /api/admin/staff` restores that. Enable returns
`409 StaffAlreadyAssigned` if the person has another active assignment, because redemption requires exactly one.

Disable and enable return `204` and can be repeated safely.

## Errors

| HTTP | Code | Meaning |
|---|---|---|
| 403 | `StaffAccountNotManaged` | Only an administrator can reset this password |
| 409 | `EmailAlreadyInUse` | An account with this email exists; nothing was created |
| 409 | `StaffAccountDisabled` | The account was not disabled by this provider |
| 409 | `StaffAlreadyAssigned` | The person has another active assignment |
| 409 | `staff_account_creation_conflict`, `staff_disable_conflict`, `staff_enable_conflict`, `staff_password_reset_conflict` | Conflicting concurrent update; reload |
| 429 | none | Creation limit reached; see `Retry-After` |
| 503 | the same four prefixes with `_unavailable` | Temporary database contention; see `Retry-After` |

Only creation has its own rate limit, counted per administrator and per provider. See
[CONFIGURATION.md](./CONFIGURATION.md).

## Audit

`StaffAccountCreated`, `StaffDisabled`, `StaffEnabled` and `StaffPasswordReset` are written to the admin audit log with
entity type `StaffMember`. For provider actions, `adminUserId` holds the provider owner's user id and the details contain
`"ActorRole": "Provider"`. Details contain ids only, never the email or password.

## Migration

`Phase8CStaffAccounts` adds the nullable column `AspNetUsers.DisabledByProviderId`. It records which provider disabled
an account, so that a provider cannot undo an administrator's decision.
