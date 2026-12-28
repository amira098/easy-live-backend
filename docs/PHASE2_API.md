# Phase 2 API: Provider catalog items

Every route requires a bearer access token. Admin routes require `AdminOnly`;
provider routes require `ProviderOnly` and are scoped to the authenticated
provider owner. Item deletion/deactivation is soft.

## Catalog browsing

| Method | Route | Query |
|---|---|---|
| `GET` | `/api/providers/{providerId}/items` | `type`, `search`, `page`, `pageSize` |

Only active items belonging to an active provider are returned. Despite the
endpoint's `Public` class name, this route is **not anonymous**.

## Provider management

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/provider/items` | List items belonging to the provider |
| `POST` | `/api/provider/items` | Create an item |
| `PUT` | `/api/provider/items/{id}` | Update an item |
| `PATCH` | `/api/provider/items/{id}/activate` | Activate an item |
| `PATCH` | `/api/provider/items/{id}/deactivate` | Deactivate an item |
| `POST` | `/api/provider/items/bulk-prices` | Update multiple item prices |
| `DELETE` | `/api/provider/items/{id}` | Deactivate an item |

Create/update use `CatalogItemUpsertRequest`. Service items can carry a service
code; `bulk-prices` validates that every item belongs to the current provider
and updates prices in one transaction.

## Admin management

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/items?providerId=&type=&search=` | Search catalog items |
| `DELETE` | `/api/admin/items/{id}` | Deactivate an item |
