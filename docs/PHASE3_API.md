# Phase 3 API: Card-plan groups, plans, and entitlements

All routes require a bearer access token. The browsing endpoints are not
anonymous despite their consumer-facing purpose. Management routes require
`AdminOnly`.

## Browse active plans

| Method | Route | Query |
|---|---|---|
| `GET` | `/api/card-plan-groups?categoryId=&type=` | Filter active groups |
| `GET` | `/api/card-plan-groups/{id}/plans` | List active plans and entitlements |

Group types support category-specific and general groups. Entitlements represent
goods/service credit or service units and can be scoped by category or service
code.

## Admin group management

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/card-plan-groups?type=&categoryId=` | List groups |
| `GET` | `/api/admin/card-plan-groups/{id}` | Get a group |
| `POST` | `/api/admin/card-plan-groups` | Create a group |
| `PUT` | `/api/admin/card-plan-groups/{id}` | Update a group |
| `DELETE` | `/api/admin/card-plan-groups/{id}` | Deactivate a group |

## Admin plan management

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/api/admin/card-plans?groupId=` | List plans |
| `GET` | `/api/admin/card-plans/{id}` | Get a plan and entitlements |
| `POST` | `/api/admin/card-plans` | Create a plan with entitlements |
| `PUT` | `/api/admin/card-plans/{id}` | Update plan details |
| `PATCH` | `/api/admin/card-plans/{id}/activate` | Activate a plan |
| `PATCH` | `/api/admin/card-plans/{id}/deactivate` | Deactivate a plan |
| `POST` | `/api/admin/card-plans/{id}/duplicate` | Duplicate a plan and entitlements |
| `DELETE` | `/api/admin/card-plans/{id}` | Deactivate a plan |
| `POST` | `/api/admin/card-plans/{planId}/entitlements` | Add an entitlement |
| `PUT` | `/api/admin/card-plans/{planId}/entitlements/{entitlementId}` | Update an entitlement |
| `DELETE` | `/api/admin/card-plans/{planId}/entitlements/{entitlementId}` | Remove an entitlement |

Plan creation validates its group and entitlement definitions. No sample plans
or default prices are inserted by the database seeder.
