# Phase 1 API: Catalog, providers, branches, and staff

Routes use the secure-by-default authorization policy: a bearer access token is
required unless an endpoint explicitly opts out. There are no anonymous catalog
routes. Management routes require `AdminOnly`.

## Catalog browsing

| Method | Route | Access |
|---|---|---|
| `GET` | `/api/categories` | Authenticated |
| `GET` | `/api/categories/{id}/providers?page=&pageSize=` | Authenticated |

The category list contains active categories. Provider results contain active
providers and their active branches.

## Admin category management

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/categories` | List categories |
| `GET` | `/api/admin/categories/{id}` | Get one category |
| `POST` | `/api/admin/categories` | Create a category |
| `PUT` | `/api/admin/categories/{id}` | Update a category |
| `DELETE` | `/api/admin/categories/{id}` | Deactivate a category |

Create/update use `CategoryUpsertRequest`. Names must be unique; deletion is a
soft deactivation.

## Admin providers and branches

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/providers` | List providers |
| `GET` | `/api/admin/providers/{id}` | Get one provider |
| `POST` | `/api/admin/providers` | Create provider and owner account |
| `PUT` | `/api/admin/providers/{id}` | Update provider |
| `DELETE` | `/api/admin/providers/{id}` | Deactivate provider |
| `GET` | `/api/admin/providers/{providerId}/branches` | List provider branches |
| `POST` | `/api/admin/providers/{providerId}/branches` | Create branch |
| `PUT` | `/api/admin/providers/{providerId}/branches/{branchId}` | Update branch |
| `DELETE` | `/api/admin/providers/{providerId}/branches/{branchId}` | Deactivate branch |

Creating a provider also creates its owner as a `Provider` user with a generated
temporary password. The account is marked to require a password change at first
login. The temporary password is returned only in the creation response.

## Staff assignment

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/admin/staff` | Assign or reactivate staff for a branch |
| `DELETE` | `/api/admin/staff/{id}` | Deactivate staff assignment |

An existing user and branch are required. Assignment adds the `Cashier` Identity
role when needed; the request selects the staff role (`Cashier` or `Manager`).
To create a new cashier or manager account instead, see
[Phase 8C](./PHASE8C_API.md).
