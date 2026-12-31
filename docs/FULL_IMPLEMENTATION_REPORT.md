# تقرير التنفيذ الكامل لـ MoneyGrowth Backend

> يصف هذا التقرير شجرة العمل بعد إصلاحات التحقق المطلوبة، بما فيها تغييرات Phase 8A-2 غير الملتزمة مسبقاً. نتائج البناء والاختبارات أدناه هي التشغيل الفعلي الذي أُجري بعد الإصلاحات.

## 1. الملخص التنفيذي

MoneyGrowth هو Web API لإدارة شراء بطاقات مسبقة الدفع ذات أرصدة واستحقاقات، وفهرس مزودي الخدمة، واسترداد قيمة أو وحدات لدى نقاط البيع، وتسويات مزودي الخدمة ولوحة إدارة. التطبيق ليس بوابة دفع مكتملة ولا نظاماً جاهزاً للنشر دون قرارات تشغيلية ومراجعات إضافية.

**الموجود في الشيفرة:** مصادقة JWT وIdentity، إدارة الكتالوج والخطط والبطاقات، دفتر الحركات، QR للاسترداد، بوابة المزود، التسويات والعكس، الإدارة والتقارير والتدقيق، الإشعارات وسجلات الأجهزة، مهام انتهاء الصلاحية، وأدوات إعداد قاعدة البيانات.

**غير المكتمل أو غير المتحقق:** الدفع آلياً عبر مزود حقيقي، إرسال البريد والإشعارات push فعلياً، تنفيذ اختبارات SQL Server في هذه البيئة، سياسة نسخ احتياطي واستعادة مجرّبة، اختبارات حمل، ومراجعة قانونية. نجاح الاختبارات لا يثبت وحده جاهزية الإنتاج.

| المكوّن | الحالة المرصودة |
|---|---|
| إطار العمل | ASP.NET Core على .NET 10 |
| قاعدة بيانات الإنتاج | SQL Server عبر EF Core |
| قاعدة بيانات اختبار التكامل المعتاد | SQLite in-memory |
| المصادقة | ASP.NET Core Identity وJWT Bearer |
| الدفع | `ManualPaymentProvider`؛ تفعيل البطاقة يتم إدارياً |
| البناء المحلي | نجح، 0 تحذيرات و0 أخطاء |
| الاختبارات | Unit: 78 ناجحاً؛ Integration: 86 ناجحاً و10 متخطاة |
| SQL Server محلياً | 10 اختبارات معرّفة، 0 منفذة، 10 متخطاة |
| فحص EF | لا توجد تغييرات نموذج معلّقة |

## 2. البنية والتقنيات

### التقنية والحزم

المشروع يستهدف `net10.0`، ويستخدم `LangVersion=latest`، وNullable وImplicit Usings و.NET analyzers. إدارة إصدارات NuGet مركزية في `Directory.Packages.props`؛ هذه القائمة من الملف نفسه، لا من وثيقة القرارات الأقدم.

| النطاق | الحزم وإصداراتها |
|---|---|
| Runtime | `FluentValidation` 12.0.0؛ `FluentValidation.DependencyInjectionExtensions` 12.0.0؛ `Microsoft.EntityFrameworkCore.SqlServer` 10.0.0؛ `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.16؛ `Microsoft.Extensions.Identity.Core` 10.0.16؛ `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.0 |
| API والتسجيل | `Serilog.AspNetCore` 10.0.0؛ `Swashbuckle.AspNetCore` 10.3.1؛ `Microsoft.OpenApi` 2.7.5 |
| حماية وقياس | `System.Security.Cryptography.Pkcs` 10.0.16؛ `OpenTelemetry.Extensions.Hosting` 1.22.0؛ `OpenTelemetry.Exporter.OpenTelemetryProtocol` 1.22.0؛ `OpenTelemetry.Instrumentation.AspNetCore` 1.22.0؛ `OpenTelemetry.Instrumentation.Http` 1.22.0 |
| تطوير | `Microsoft.EntityFrameworkCore.Design` 10.0.0 (خاص بأدوات التطوير)؛ أداة `dotnet-ef` 10.0.16 |
| اختبار | `Microsoft.NET.Test.Sdk` 17.14.1؛ `xunit` 2.9.3؛ `xunit.runner.visualstudio` 3.0.2؛ `Microsoft.AspNetCore.Mvc.Testing` 10.0.0؛ `Microsoft.EntityFrameworkCore.Sqlite` 10.0.16؛ `SQLitePCLRaw.lib.e_sqlite3` 2.1.14؛ `Testcontainers.MsSql` 4.17.0 |

### تنظيم الملفات والأنماط

- `src/MoneyGrowth.Api/Auth/`: Identity، JWT، دورة refresh، تأكيد البريد، استعادة/تغيير كلمة المرور وسياسات الحساب.
- `src/MoneyGrowth.Api/Common/`: تسجيل endpoint discovery، validation filters، Problem Details، middleware، health checks، rate limiting، metrics، ومهام الخلفية وأوامر قاعدة البيانات.
- `src/MoneyGrowth.Api/Domain/`: كيانات المجال.
- `src/MoneyGrowth.Api/Features/`: `Catalog`، `CardPlans`، `Cards`، `Redemptions`، `Settlements`، `AdminDashboard`، `Notifications`.
- `src/MoneyGrowth.Api/Payments/`: واجهة مزود الدفع والتنفيذ اليدوي الحالي.
- `src/MoneyGrowth.Api/Persistence/`: `AppDbContext`، إعدادات EF لكل كيان، seeding، interceptor التدقيق، وmigrations.
- `tests/MoneyGrowth.UnitTests/`: اختبارات منطق ووحدات.
- `tests/MoneyGrowth.IntegrationTests/`: `WebApplicationFactory` واختبارات HTTP وSQLite، إضافة إلى اختبارات SQL Server عبر Testcontainers.

تُسجل نقاط النهاية عبر `IEndpoint` ومسح assembly. تستخدم DTOs وFluentValidation و`.WithValidation<T>()`، وEF Core مع `CancellationToken`. الحماية الافتراضية تتطلب مستخدماً مصادقاً. لا يوجد prefix إصدار مثل `/api/v1`.

## 3. نموذج المجال

ترث كيانات المجال عادةً من `BaseEntity` الذي يوفّر `Id` من GUID v7 و`CreatedAt` و`UpdatedAt`؛ تُملأ حقول التدقيق بواسطة `AuditSaveChangesInterceptor`. الاستثناءات المهمة: `AppUser` يتبع Identity، و`LedgerEntry` له `CreatedAt` دون `BaseEntity`.

| الكيان | الحقول الأساسية | الروابط |
|---|---|---|
| `AppUser` | حقول Identity، `DisplayName`، `IsActive`، `MustChangePassword`، `CreatedAt` | مستخدمو `StaffMember` و`UserCard` و`RedemptionToken` و`Redemption` و`RefreshToken` و`Notification` و`DeviceToken`؛ مرجع المدقق في `AdminAuditLog` |
| `Category` | `Name`، `NameAr`، `IconUrl`، `SortOrder`، `IsActive` | واحدة إلى عدة `Provider`؛ مرجع اختياري من `CardPlanGroup` و`CardPlanEntitlement` |
| `Provider` | `CategoryId`، `Name`، `LogoUrl`، `OwnerUserId`، `IsActive` | `Category`، عدة `Branch` و`CatalogItem` و`Redemption` و`Settlement` |
| `Branch` | `ProviderId`، `Name`، `Address`، `Latitude`، `Longitude`، `IsActive` | `Provider`؛ عدة `StaffMember` و`Redemption` |
| `StaffMember` | `UserId`، `BranchId`، `Role` (`Cashier`/`Manager`)، `IsActive` | `AppUser` و`Branch`؛ فريد `(UserId, BranchId)` |
| `CatalogItem` | `ProviderId`، `Type` (`Goods`/`Service`)، الاسم والوصف والصورة، `Price`، `Unit`، `ServiceCode`، `IsActive` | `Provider`؛ يستخدمه `RedemptionLine` |
| `CardPlanGroup` | `Type` (`Category`/`Group`)، `CategoryId?`، الاسمَان والوصف والصورة، `IsActive`، `SortOrder` | `Category?`؛ عدة `CardPlan` |
| `CardPlan` | `CardPlanGroupId`، `Name`، `Price`، `ValidityDays?`، `IsActive`، `SortOrder` | `CardPlanGroup`؛ عدة `CardPlanEntitlement` |
| `CardPlanEntitlement` | `CardPlanId`، `Kind` (`GoodsCredit`/`ServiceCredit`/`ServiceUnits`)، `Amount`، `CategoryId?`، `ServiceCode?` | `CardPlan` و`Category?` |
| `UserCard` | `UserId`، `CardPlanId`، `CardPlanGroupId`، أوقات الشراء/التفعيل/الانتهاء، `Status`، `PricePaid`، لقطات أسماء الخطة والمجموعة والنوع والفئة والصلاحية والاستحقاقات | `AppUser`؛ عدة أرصدة `UserCardBalance`؛ عدة سجلات `CardExpiryNotification` |
| `UserCardBalance` | `UserCardId`، `Kind`، `CategoryId?`، `ServiceCode?`، `InitialAmount`، `RemainingAmount`، `RowVersion` | `UserCard`؛ عدة `LedgerEntry` و`RedemptionLineAllocation` |
| `LedgerEntry` | `UserCardBalanceId`، `Type` (`Purchase`/`Redemption`/`Refund`/`Adjustment`)، `Amount`، `BalanceAfter`، نوع/معرف المرجع، `IdempotencyKey?`، `Note?`، `CreatedAt` | `UserCardBalance` |
| `RedemptionToken` | `UserId`، `TokenHash`، `ExpiresAt`، `Status`، `UsedAt?`، `FailedAttempts`، `RowVersion` | `AppUser`؛ مؤشر فريد لرمز نشط واحد لكل مستخدم |
| `Redemption` | المستخدم والفرع والمزود والكاشير، `RedemptionTokenId?`، `TotalAmount`، `Status`، `IdempotencyKey`، معلومات العكس، `RowVersion` | `AppUser` و`Branch` و`Provider`؛ عدة `RedemptionLine` و`SettlementLine` |
| `RedemptionLine` | `RedemptionId`، `CatalogItemId`، النوع والاسم والسعر كوحدات Snapshot، `Quantity`، `LineTotal` | `Redemption`؛ عدة تخصيصات |
| `RedemptionLineAllocation` | `RedemptionLineId`، `UserCardBalanceId`، `AmountOrUnitsDeducted` | سطر الاسترداد والرصيد المستخدم |
| `Settlement` | `ProviderId`، تواريخ الفترة المحلية وUTC، `TotalAmount`، `Status`، حقول الموافقة والدفع، `IsDeleted`، `RowVersion` | `Provider`؛ عدة `SettlementLine`؛ حقلا `ApprovedBy` و`PaidBy` يشيران إلى `AppUser` |
| `SettlementLine` | `SettlementId`، `Kind` (`Redemption`/`ReversalAdjustment`)، `RedemptionId`، `Amount`، سبب العكس | `Settlement` و`Redemption` |
| `AdminAuditLog` | `AdminUserId`، `Action`، `EntityType`، `EntityId`، `DetailsJson` | `AppUser` كمدير؛ لا توجد مسارات تعديل/حذف للسجل |
| `DashboardSection` | `Key`، العنوانان، `IsEnabled`، `SortOrder`، `Kind`، `Target` | مستقل؛ `Key` فريد |
| `RefreshToken` | `UserId`، SHA-256 `TokenHash`، `ExpiresAt`، `RevokedAt?`، `ReplacedByTokenHash?` | `AppUser` |
| `Notification` | `UserId`، `Type`، عنوان/نص عربي وإنجليزي، `DataJson`، `IsRead`، `ReadAt?` | `AppUser` |
| `DeviceToken` | `UserId`، `Token`، `TokenHash`، `Platform`، `LastSeenAt`، `IsActive` | `AppUser`؛ `TokenHash` فريد |
| `CardExpiryNotification` | `CardId`، `ThresholdDays`، `Status` (`Sent`/`Skipped`) | `UserCard`؛ فريد `(CardId, ThresholdDays)` |

**ملاحظة دقة العلاقات:** إعداد EF يعرّف بعض المعرفات كحقول منطقية لا كمفاتيح خارجية. تحديداً `Provider.OwnerUserId` و`Redemption.CashierUserId`، وكذلك `UserCard.CardPlanId` و`UserCard.CardPlanGroupId`، لا تظهر لها علاقات FK في إعدادات الكيانات الحالية. تبقى معرفات الخطة على البطاقة لأغراض الربط/التقرير مع تخزين لقطاتها.

```mermaid
erDiagram
    APP_USER ||--o{ STAFF_MEMBER : assigned
    APP_USER ||--o{ USER_CARD : owns
    APP_USER ||--o{ REDEMPTION_TOKEN : creates
    APP_USER ||--o{ REDEMPTION : redeems
    APP_USER ||--o{ REFRESH_TOKEN : issued
    APP_USER ||--o{ NOTIFICATION : receives
    APP_USER ||--o{ DEVICE_TOKEN : registers
    APP_USER ||--o{ ADMIN_AUDIT_LOG : administers
    APP_USER ||--o{ SETTLEMENT : approves_or_pays
    CATEGORY ||--o{ PROVIDER : classifies
    PROVIDER ||--o{ BRANCH : operates
    BRANCH ||--o{ STAFF_MEMBER : employs
    PROVIDER ||--o{ CATALOG_ITEM : lists
    PROVIDER ||--o{ REDEMPTION : owns
    BRANCH ||--o{ REDEMPTION : processes
    CATEGORY o|--o{ CARD_PLAN_GROUP : scopes
    CARD_PLAN_GROUP ||--o{ CARD_PLAN : contains
    CARD_PLAN ||--o{ CARD_PLAN_ENTITLEMENT : grants
    CATEGORY o|--o{ CARD_PLAN_ENTITLEMENT : scopes
    USER_CARD ||--o{ USER_CARD_BALANCE : contains
    USER_CARD ||--o{ CARD_EXPIRY_NOTIFICATION : notifies
    USER_CARD_BALANCE ||--o{ LEDGER_ENTRY : records
    USER_CARD_BALANCE ||--o{ REDEMPTION_LINE_ALLOCATION : funds
    REDEMPTION ||--o{ REDEMPTION_LINE : contains
    CATALOG_ITEM ||--o{ REDEMPTION_LINE : referenced_by
    REDEMPTION_LINE ||--o{ REDEMPTION_LINE_ALLOCATION : allocates
    PROVIDER ||--o{ SETTLEMENT : receives
    SETTLEMENT ||--o{ SETTLEMENT_LINE : contains
    REDEMPTION ||--o{ SETTLEMENT_LINE : settled_by
```

`DashboardSection` كيان مستقل. العلاقات ذات المعرفات المنطقية المذكورة أعلاه ليست مرسومة كعلاقات قاعدة بيانات في المخطط.

## 4. المراحل

الحالة أدناه مستنتجة من المصدر والترحيلات والاختبارات الحالية، لا من أسماء الفروع أو تقارير قديمة.

| المرحلة | الحالة | ما يوجد فعلياً |
|---|---|---|
| 0 — Foundation | مكتملة | Minimal API، Identity/JWT، سياسات الدور، FluentValidation، معالجة أخطاء موحدة، SQL Server/EF، CORS وrate limiting وlogging وhealth checks وendpoint discovery. لا migration خاصة بها. |
| 1 — Catalog/Providers/Branches/Staff | مكتملة | CRUD الإدارة للفئات والمزودين والفروع وإسناد الموظفين؛ قوائم فئات ومزودين؛ إنشاء المزود ينشئ حساب Owner ودور Provider ويرجع كلمة مرور مؤقتة. Migration `Phase1CatalogProvidersBranchesStaff`. |
| 2 — Catalog items | مكتملة | إدارة عناصر الكتالوج من المزود/المسؤول، أسعار مجمعة بنمط `FixedList`، تصفح حسب المزود والنوع والبحث. Migration `Phase2CatalogItems`. |
| 3 — Card plans | مكتملة | مجموعات حسب الفئة أو مجموعات عامة، خطط واستحقاقات بنوعي رصيد وقيمة وحدات؛ لا توجد بيانات خطط/أسعار افتراضية في seeder. Migration `Phase3CardPlans`. |
| 4 — Purchase/wallet/ledger | مكتملة مع دفع يدوي | إنشاء بطاقة `PendingPayment`، Snapshot الخطة والاستحقاقات، تفعيل إداري وإنشاء الأرصدة ودفتر الحركات، الإلغاء والتعديل، عرض بطاقات المستخدم ومحفظته. المزود الحالي `ManualPaymentProvider`. Migrations `Phase4CardPurchaseWalletLedger`, `FixCardBalanceConcurrencyToken`, `Phase4SnapshotFields`. |
| 5 — QR redemption | مكتملة | QR أحادي الاستخدام، scan/quote/confirm، تخصيص الاستحقاقات، ledger، idempotency، إشعار، وعكس إداري لاحقاً. Migration `Phase5Redemptions`. |
| 6 — Provider portal/settlements/reversals | مكتملة | لوحة وقراءات المزود، توليد واعتماد ودفع/حذف Draft settlement وتصديره، عكس redemption. Migration `Phase6SettlementsAndReversals`. |
| 7 — Admin | مكتملة | Dashboard وأقسامه، تقارير JSON/CSV، إدارة المستخدمين والأدوار وكلمات المرور، وسجل التدقيق. Migration `Phase7AdminDashboardUsersReports`. |
| 8A-1 — SQL concurrency/card expiry | مكتملة في المصدر؛ التحقق المحلي جزئي | RowVersion وقيود SQL Server، اختبارات Testcontainers معرفة، `CardExpiryJob` ومهمة إشعارات قرب الانتهاء. لا migration مستقلة باسم 8A-1؛ سجل `CardExpiryNotification` ضمن `Phase8BNotificationsAndDevices`. اختبارات SQL Server لم تعمل محلياً. |
| 8A-2 — account security | التنفيذ موجود؛ تحقق SQL Server جزئي | Migration `Phase8A2AccountSecurity` تضيف `MustChangePassword`؛ تغيير كلمة المرور وconfirmation/reset، معدلات حماية account، forced password change بعد reset الإداري/كلمة مؤقتة. توجد اختبارات SQLite ووحدة واختبار SQL Server مخصص، لكنه متخطى محلياً. **المرحلة موجودة فعلياً في شجرة العمل، لكن ملفاتها غير ملتزمة في Git وقت إعداد هذا التقرير.** |
| 8B — Notifications/operations | مكتملة في المصدر | Notification/device endpoints، مهام انتهاء/قرب الانتهاء، telemetry وhealth، أوامر migration، Docker، CI. الإرسال إلى FCM والبريد الإنتاجي غير منفذ. Migration `Phase8BNotificationsAndDevices`. |

أسماء migrations الدقيقة، بترتيب التطبيق:

1. `20261221142221_Phase1CatalogProvidersBranchesStaff`
2. `20261221143931_Phase2CatalogItems`
3. `20261221144522_Phase3CardPlans`
4. `20261221145527_Phase4CardPurchaseWalletLedger`
5. `20261221150006_FixCardBalanceConcurrencyToken`
6. `20261221150320_Phase4SnapshotFields`
7. `20261222100743_Phase5Redemptions`
8. `20261222105849_Phase6SettlementsAndReversals`
9. `20261222121755_Phase7AdminDashboardUsersReports`
10. `20261222141407_Phase8BNotificationsAndDevices`
11. `20261224145014_Phase8A2AccountSecurity`
12. `20261230141841_Phase8CStaffAccounts`
13. `20261231102211_Phase8DRedemptionTokenLink`

## 5. جرد نقاط النهاية الفعلي

الطرق أدناه مجمعة من `MapGet`/`MapPost`/`MapPut`/`MapPatch`/`MapDelete` الفعلية في endpoint registrations و`Program`. عُرضت مسارات الجذر دون slash نهائي للتيسير. أُهمل suffix القيد `:guid` من معاملات المسار في الجداول، لكن registrations تفرضه على معاملات GUID. `Authenticated` تعني سياسة fallback الافتراضية، وليست `AllowAnonymous`.

### تطبيق المستخدم

| الطريقة | المسار | التفويض |
|---|---|---|
| `GET` | `/api/categories` | `Authenticated` |
| `GET` | `/api/categories/{id}/providers` | `Authenticated` |
| `GET` | `/api/providers/{providerId}/items` | `Authenticated` |
| `GET` | `/api/card-plan-groups` | `Authenticated` |
| `GET` | `/api/card-plan-groups/{id}/plans` | `Authenticated` |
| `POST` | `/api/cards/purchase` | `Authenticated` |
| `GET` | `/api/cards/my` | `Authenticated` |
| `GET` | `/api/wallet/summary` | `Authenticated` |
| `GET` | `/api/wallet/transactions` | `Authenticated` |
| `POST` | `/api/redemptions/qr` | `Authenticated` |
| `GET` | `/api/redemptions/qr/{tokenId}/status` | `Authenticated` |
| `GET` | `/api/notifications` | `Authenticated` |
| `POST` | `/api/notifications/{id}/read` | `Authenticated` |
| `POST` | `/api/notifications/read-all` | `Authenticated` |
| `GET` | `/api/notifications/unread-count` | `Authenticated` |
| `POST` | `/api/devices` | `Authenticated` |
| `DELETE` | `/api/devices/{token}` | `Authenticated` |

**تنبيه:** أسماء `PublicCatalogItemEndpoints` و`PublicCardPlanEndpoints` لا تجعل المسارات عامة. هذه registrations لا تستدعي `.AllowAnonymous()`، لذلك تتطلب المصادقة حسب fallback policy.

### تطبيق الكاشير

جميعها تتطلب `CashierOnly` ومحدد المعدل `cashier` لكل مستخدم.

| الطريقة | المسار | التفويض |
|---|---|---|
| `POST` | `/api/provider/redemptions/scan` | `CashierOnly` |
| `POST` | `/api/provider/redemptions/quote` | `CashierOnly` |
| `POST` | `/api/provider/redemptions/confirm` | `CashierOnly` |

### بوابة المزود

قراءات البوابة تتطلب `ProviderOnly` وتُقيّد بهوية Owner المرتبطة بالمزود.

| الطريقة | المسار | التفويض |
|---|---|---|
| `GET` | `/api/provider/dashboard` | `ProviderOnly` |
| `GET` | `/api/provider/transactions` | `ProviderOnly` |
| `GET` | `/api/provider/transactions/{id}` | `ProviderOnly` |
| `GET` | `/api/provider/settlements` | `ProviderOnly` |
| `GET` | `/api/provider/settlements/{id}` | `ProviderOnly` |
| `GET` | `/api/provider/items` | `ProviderOnly` |
| `POST` | `/api/provider/items` | `ProviderOnly` |
| `PUT` | `/api/provider/items/{id}` | `ProviderOnly` |
| `PATCH` | `/api/provider/items/{id}/activate` | `ProviderOnly` |
| `PATCH` | `/api/provider/items/{id}/deactivate` | `ProviderOnly` |
| `POST` | `/api/provider/items/bulk-prices` | `ProviderOnly` |
| `DELETE` | `/api/provider/items/{id}` | `ProviderOnly` |

### لوحة الإدارة

جميع المسارات أدناه تتطلب `AdminOnly`. مجموعة التقارير وسجل التدقيق تستخدم كذلك محدد `report-exports`.

| الطريقة | المسار | التفويض/محدد إضافي |
|---|---|---|
| `GET` | `/api/admin/categories` | `AdminOnly` |
| `GET` | `/api/admin/categories/{id}` | `AdminOnly` |
| `POST` | `/api/admin/categories` | `AdminOnly` |
| `PUT` | `/api/admin/categories/{id}` | `AdminOnly` |
| `DELETE` | `/api/admin/categories/{id}` | `AdminOnly` |
| `GET` | `/api/admin/providers` | `AdminOnly` |
| `GET` | `/api/admin/providers/{id}` | `AdminOnly` |
| `POST` | `/api/admin/providers` | `AdminOnly` |
| `PUT` | `/api/admin/providers/{id}` | `AdminOnly` |
| `DELETE` | `/api/admin/providers/{id}` | `AdminOnly` |
| `GET` | `/api/admin/providers/{providerId}/branches` | `AdminOnly` |
| `POST` | `/api/admin/providers/{providerId}/branches` | `AdminOnly` |
| `PUT` | `/api/admin/providers/{providerId}/branches/{branchId}` | `AdminOnly` |
| `DELETE` | `/api/admin/providers/{providerId}/branches/{branchId}` | `AdminOnly` |
| `POST` | `/api/admin/staff` | `AdminOnly` |
| `DELETE` | `/api/admin/staff/{id}` | `AdminOnly` |
| `GET` | `/api/admin/items` | `AdminOnly` |
| `DELETE` | `/api/admin/items/{id}` | `AdminOnly` |
| `GET` | `/api/admin/card-plan-groups` | `AdminOnly` |
| `GET` | `/api/admin/card-plan-groups/{id}` | `AdminOnly` |
| `POST` | `/api/admin/card-plan-groups` | `AdminOnly` |
| `PUT` | `/api/admin/card-plan-groups/{id}` | `AdminOnly` |
| `DELETE` | `/api/admin/card-plan-groups/{id}` | `AdminOnly` |
| `GET` | `/api/admin/card-plans` | `AdminOnly` |
| `GET` | `/api/admin/card-plans/{id}` | `AdminOnly` |
| `POST` | `/api/admin/card-plans` | `AdminOnly` |
| `PUT` | `/api/admin/card-plans/{id}` | `AdminOnly` |
| `PATCH` | `/api/admin/card-plans/{id}/activate` | `AdminOnly` |
| `PATCH` | `/api/admin/card-plans/{id}/deactivate` | `AdminOnly` |
| `POST` | `/api/admin/card-plans/{id}/duplicate` | `AdminOnly` |
| `DELETE` | `/api/admin/card-plans/{id}` | `AdminOnly` |
| `POST` | `/api/admin/card-plans/{planId}/entitlements` | `AdminOnly` |
| `PUT` | `/api/admin/card-plans/{planId}/entitlements/{entitlementId}` | `AdminOnly` |
| `DELETE` | `/api/admin/card-plans/{planId}/entitlements/{entitlementId}` | `AdminOnly` |
| `GET` | `/api/admin/cards` | `AdminOnly` |
| `POST` | `/api/admin/cards/{id}/activate` | `AdminOnly` |
| `POST` | `/api/admin/cards/{id}/cancel` | `AdminOnly` |
| `POST` | `/api/admin/balances/{id}/adjust` | `AdminOnly` |
| `POST` | `/api/admin/settlements/generate` | `AdminOnly` |
| `GET` | `/api/admin/settlements` | `AdminOnly` |
| `GET` | `/api/admin/settlements/{id}` | `AdminOnly` |
| `POST` | `/api/admin/settlements/{id}/approve` | `AdminOnly` |
| `POST` | `/api/admin/settlements/{id}/pay` | `AdminOnly` |
| `DELETE` | `/api/admin/settlements/{id}` | `AdminOnly` |
| `GET` | `/api/admin/settlements/{id}/export` | `AdminOnly` |
| `POST` | `/api/admin/redemptions/{id}/reverse` | `AdminOnly` |
| `GET` | `/api/admin/dashboard` | `AdminOnly` |
| `GET` | `/api/admin/dashboard/sections` | `AdminOnly` |
| `PUT` | `/api/admin/dashboard/sections/{id}` | `AdminOnly` |
| `GET` | `/api/admin/reports/sales` | `AdminOnly` + `report-exports` |
| `GET` | `/api/admin/reports/redemptions` | `AdminOnly` + `report-exports` |
| `GET` | `/api/admin/reports/balances` | `AdminOnly` + `report-exports` |
| `GET` | `/api/admin/reports/expiring-cards` | `AdminOnly` + `report-exports` |
| `GET` | `/api/admin/reports/settlements-summary` | `AdminOnly` + `report-exports` |
| `GET` | `/api/admin/users` | `AdminOnly` |
| `GET` | `/api/admin/users/{id}` | `AdminOnly` |
| `POST` | `/api/admin/users/{id}/disable` | `AdminOnly` |
| `POST` | `/api/admin/users/{id}/enable` | `AdminOnly` |
| `POST` | `/api/admin/users/{id}/roles` | `AdminOnly` |
| `POST` | `/api/admin/users/{id}/reset-password` | `AdminOnly` |
| `GET` | `/api/admin/users/{id}/ledger` | `AdminOnly` |
| `GET` | `/api/admin/audit-logs` | `AdminOnly` + `report-exports` |

### المصادقة

المسارات الموسومة `AllowAnonymous` لا تتطلب access token. التغيير يتطلب مصادقة؛ `/me` محمي بـ fallback policy.

| الطريقة | المسار | التفويض |
|---|---|---|
| `POST` | `/api/auth/register` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/login` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/change-password` | `Authenticated` + `auth` limiter |
| `POST` | `/api/auth/confirm-email` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/resend-confirmation` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/forgot-password` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/reset-password` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/refresh` | `AllowAnonymous` + `auth` limiter |
| `POST` | `/api/auth/logout` | `AllowAnonymous` + `auth` limiter |
| `GET` | `/api/auth/me` | `Authenticated` |

### المسارات العامة والتشغيلية

| الطريقة | المسار | التفويض | الوظيفة |
|---|---|---|---|
| `GET` | `/health/live` | `AllowAnonymous` | فحص الحياة دون dependency checks |
| `GET` | `/health/ready` | `AllowAnonymous` | فحص قاعدة البيانات |
| `GET` | `/health` | `AllowAnonymous` | فحص قاعدة البيانات نفسه |

Swagger UI موجود في Development فقط. لا توجد حالياً مسارات تصفح كتالوج عامة فعلياً بسبب fallback policy.

## 6. قواعد الأعمال

### الخطط والأرصدة واللقطات

- شراء البطاقة يتطلب خطة ومجموعة نشطتين وخطة لها استحقاق واحد على الأقل. يبدأ السجل `PendingPayment`.
- تُحفظ عند الشراء لقطات `PricePaid` واسم الخطة والمجموعة ونوع المجموعة والفئة وأيام الصلاحية وJSON الاستحقاقات. لا تتغير هذه البيانات بتعديل الخطة لاحقاً.
- التفعيل الإداري يحسب `ExpiresAt` من وقت التفعيل، لا وقت الشراء. كل استحقاق ينتج `UserCardBalance` و`Purchase` ledger entry. تكرار مفتاح purchase لا يكرر الدفتر.
- `CategoryId = null` في الرصيد يعني صالحاً لكل فئة؛ وإلا لا يستخدم إلا لدى مزود من الفئة نفسها.
- السلعة تخصم `GoodsCredit`. الخدمة تستهلك أولاً وحدات `ServiceUnits` المطابقة لـ `ServiceCode` (مقارنة غير حساسة لحالة الأحرف، وبعدد وحدات صحيحة من الرصيد)، ثم تغطي المتبقي من `ServiceCredit`.
- عند اختيار عدة أرصدة مؤهلة، تسبق البطاقة الأقرب انتهاءً؛ البطاقات بلا انتهاء تأتي أخيراً، ثم `CreatedAt`. لا يظهر tie-breaker إضافي للترتيب المتساوي.
- لا تستخدم إلا أرصدة موجبة من بطاقات `Active` وغير منتهية. تُرفض عمليات الاسترداد إذا كان أي عنصر غير نشط أو لا يتبع مزود الكاشير أو لم تكفِ الأرصدة لتغطية الإجمالي.

### QR وIdempotency

- QR عشوائي بـ 32 بايت، مشفر Base64Url، صلاحية 90 ثانية؛ يخزن SHA-256 فقط، ويعاد الرمز الخام عند الإنشاء.
- لا يبقى للمستخدم أكثر من QR واحد بحالة `Active`. إنشاء واحد جديد يلغي السابق.
- بعد خمس محاولات confirm فاشلة من نوع business errors التي تسجل على الرمز، يصل QR إلى lock ويعيد confirm حالة `423`; حالات الرمز المستخدم/الملغى/المنتهي لا تعاد كعملية جديدة.
- مفتاح idempotency للاسترداد فريد لكل `(BranchId, IdempotencyKey)`. استدعاء confirm مجدداً بالمفتاح نفسه ونفس QR ونفس السلة يعيد النتيجة الأصلية بدلاً من الخصم ثانية؛ أما QR أو سلة مختلفة فترجع `409 redemption_confirmation_conflict`.
- الكاشير يحتاج إسناداً نشطاً واحداً بالضبط إلى فرع واحد. يجب أن يكون الموظف والفرع والمزود نشطين؛ ويسمح الدور الوظيفي `Cashier` أو `Manager`.

### التسويات والعكس

- تُفسر `PeriodStart` و`PeriodEnd` كتاريخين شاملين حسب `Africa/Cairo`، ثم يحولان إلى فترة UTC نصف مفتوحة `[start, day after end)`.
- يحدد `ISettlementValueCalculator` وحده المبلغ المستحق للمزود من لقطات سطور الاسترداد. يحسب `UnitPriceSnapshot × Quantity`، بما في ذلك السطور المدفوعة بوحدات خدمة؛ لا يجري تسعير وحدة الرصيد نفسها.
- تحتوي التسوية على `TotalAmount`، ويحتوي كل سطر على `Amount` واحد. عكس الاسترداد المسدد أو المعتمد ينشئ تعديلاً سالباً.
- حالات التسوية: `Draft → Approved → Paid`. حذف `Draft` soft-delete ويحذف خطوطه لإتاحتها للتوليد من جديد. لا يسمح بالحذف بعد الاعتماد.
- لا يتداخل نطاق تسوية حية لمزود مع نطاق جديد. كل redemption لها SettlementLine واحد من نوع `Redemption`، وكل adjustment خط مستقل فريد.
- عكس redemption مكتملة مسموح مرة واحدة. يستعيد التخصيصات إلى أرصدتها الأصلية إلا إذا كانت البطاقة `Cancelled`. إذا كانت التسوية المرتبطة `Draft` يحذف الخط منها ويعيد الحساب؛ إذا كانت `Approved` أو `Paid` يسجل عكس موجب/سالب لاحقاً كـ `ReversalAdjustment` مرة واحدة.
- adjustment للعكس يُلتقط عند توليد تسوية للمزود بعد العكس، ولا يشترط الكود أن يقع تاريخ العكس داخل فترة التسوية المختارة.

### انتهاء البطاقات والإشعارات

- `CardExpiryJob` يعمل افتراضياً كل 60 دقيقة وبحد 100 بطاقة. ينقل البطاقات النشطة المنتهية إلى `Expired` ويضيف `CardExpired` notification في transaction واحدة. لا يغير الأرصدة ولا ledger.
- قبول الاسترداد يتحقق من `ExpiresAt` مباشرة، حتى قبل تشغيل المهمة.
- ملخص المحفظة يجمع `GoodsCredit` و`ServiceCredit` كلٌّ على حدة للبطاقات النشطة غير المنتهية. تعرض `ServiceUnits` مجمعة بحسب `ServiceCode` والفئة كوحدات منفصلة مع توزيعها حسب البطاقة.
- مهمة إشعار قرب الانتهاء تبحث عن البطاقات النشطة ذات أرصدة موجبة؛ تسجل إشعار عتبة 7 أيام أو يوم واحد ضمن `ExpiryGraceHours` (12 ساعة افتراضياً). الإشعارات/التجاوزات تمنع التكرار بواسطة `(CardId, ThresholdDays)`.
- `ReadNotificationCleanupService` يحذف المقروء بعد 90 يوماً افتراضياً.

### مقاييس Dashboard

- التواريخ `from/to` شاملة حسب تقويم القاهرة؛ يجب إرسال الاثنين أو عدم إرسال أي منهما. الافتراضي 30 يوماً تقويمياً حتى اليوم الحالي.
- `newUsers`: إنشاء المستخدمين الواقع في الفترة.
- `pendingSales`: بطاقات `PendingPayment` المشتراة في الفترة وقيمتها `PricePaid`؛ ليست إيراداً.
- `activatedCardsSold` و`revenue`: بطاقات فُعّلت في الفترة وحالتها الحالية `Active` أو `Expired`؛ الإيراد `PricePaid`، وتستبعد `Cancelled`.
- قيمة وعدد الاستردادات: فقط `Completed` التي أنشئت في الفترة؛ `Reversed` مستبعدة.
- `redeemedFromCancelledCards`: إجمالي الاستردادات المكتملة بالفترة التي لها تخصيص واحد على الأقل لبطاقة ملغاة حالياً؛ معلومة منفصلة ولا تخصم من إجمالي الاسترداد.
- `activeProviders`: عدد المزودين النشطين الآن، لا خلال تاريخ التقرير.
- ترتيب أعلى المزودين والفئات بالقيمة ثم العدد ثم الاسم؛ الخطط بعدد البطاقات المفعلة ثم الإيراد ثم الاسم.
- الالتزام القائم يجمع الأرصدة الموجبة لبطاقات نشطة غير منتهية حسب نوع الاستحقاق والفئة. `ServiceUnits` بوحدة units ولا تجمع مع العملة. تقرير الانتهاء يستخدم نافذة `[asOf, asOf + 30 days)`.

## 7. الأمن

- JWT بـ HS256 والتحقق من issuer/audience/التوقيع/الصلاحية؛ انحراف الساعة 30 ثانية. Access token الافتراضي 15 دقيقة، وrefresh token سبعة أيام.
- refresh token عشوائي 64 بايت، يخزن SHA-256 hex فقط. التدوير conditional single-use؛ إعادة استخدام revoked token تسحب كل refresh tokens للمستخدم. logout لا يحتاج access token ويعطّل الرمز المقدم. cleanup يحذف المنتهي/الملغى الأقدم من 30 يوماً.
- عند كل تحقق JWT يُقرأ المستخدم وأدواره الحالية من قاعدة البيانات؛ الحساب غير النشط أو المقفل أو تغير أدواره يرفض فوراً، وتُفحص `MustChangePassword`.
- أدوار وسياسات: `AdminOnly`، `ProviderOnly`، `CashierOnly`، `ProviderOrAdmin`؛ كل ما لا يصرح anonymous يتطلب authentication.
- سياسة Identity: 5 محاولات دخول فاشلة تقفل 15 دقيقة؛ إخفاق unknown user وكلمة مرور خاطئة والقفل يعيد رسالة دخول عامة. الحد الأدنى لكلمة المرور 8 مع upper/lower/digit؛ لا يشترط رمزاً خاصاً افتراضياً.
- Email confirmation token عمره 24 ساعة؛ reset token ساعة. ميزتا confirmation/reset معطلتان افتراضياً بالإعدادات. `forgot-password` يعيد استجابة موحدة ويؤخر الإجابة إلى قرابة ثانية.
- محدد عام: 100 طلب/60 ثانية لكل IP؛ `auth`: 10/60 ثانية لكل IP؛ `cashier`: 30/60 ثانية لكل مستخدم؛ التقارير والتدقيق: 10/60 ثانية لكل مستخدم. توجد نافذة account security افتراضياً 5/60 ثانية في الذاكرة للعملية الواحدة؛ ليست موزعة بين instances.
- حماية CSV لتقارير الإدارة وتسويات المزود: BOM UTF-8، صياغة أرقام invariant، cells النصية التي تبدأ بـ `= + - @ TAB CR` تسبقها apostrophe عبر helper مشترك، وحد 100,000 صف افتراضياً لتقارير الإدارة ثم `400` دون اقتطاع صامت.
- إعداد Production يرفض JWT ضعيفاً/قصيراً، connection string محلياً أو غير مشفر أو مع `TrustServerCertificate=True`، وبيانات bootstrap admin الضعيفة/الغائبة. يتطلب email/password المسؤول حتى لو كان seeding معطلاً. HSTS وHTTPS خارج Development/Testing؛ CORS origins فارغة افتراضياً؛ forwarded headers لا تثق إلا بـ `KnownProxies`.
- Request logging يضيف correlation ID ويستخدم route template آمن ويخفي قيمة route الخاصة بـ device token. لا يسجل request bodies في middleware الحالي. QR وrefresh secrets لا تخزن إلا hashes، لكن **device token الخام مخزن بجانب hash لإرساله لاحقاً**.
- استثناء مهم: `ConsoleEmailSender` في Development يسجل `ToEmail` و`TextBody`. روابط تأكيد البريد/reset تتضمن token؛ لذلك قد يظهر token ورقم البريد في سجلات Development. لا يصح وصف كل الأسرار بأنها لا تُسجل مطلقاً. اختبار كلمة المرور المؤقتة يؤكد عدم ظهورها في audit/logs، لكن لا يعالج روابط البريد.
- التسجيل لا يرسل رسالة إلا عند تفعيل `RequireConfirmedEmail`؛ وعمليات البريد المعطلة لا تستدعي sender. في Production يسجل `DisabledEmailSender` كبديل غير مرسل عند تعطيل confirmation/reset. تظل قاعدة startup قائمة: تفعيل confirmation أو reset دون sender حقيقي يفشل بوضوح. لا يوجد sender إنتاجي مرفق.

## 8. التزامن وسلامة البيانات

| المسار | الضمان الحالي |
|---|---|
| تحديث الرصيد | `RowVersion` byte array كـ EF concurrency token، وتغيير صريح للرمز قبل الحفظ؛ transaction وتعارض optimistic يمنعان الكتابة على نسخة قديمة. |
| تفعيل بطاقة | `Serializable`؛ في SQL Server قراءة `UPDLOCK, HOLDLOCK` على صف البطاقة؛ مفاتيح ledger من نمط `purchase:{card}:{index}` وقيد unique يمنعان تكرار أرصدة/قيود الشراء. |
| إنشاء QR | transaction `Serializable` وإلغاء الرمز النشط السابق؛ filtered unique index يفرض active QR واحد لكل مستخدم، وunique hash يمنع تصادم token hash. |
| تأكيد الاسترداد | transaction؛ RowVersion للرصيد والـ QR؛ unique `(BranchId, IdempotencyKey)` وunique ledger idempotency key؛ retries حتى 3 عند تعارضات معروفة. |
| عكس الاسترداد | transaction `Serializable`؛ RowVersion للـ Redemption/Balance؛ عكس الحالة مرة واحدة ومفاتيح ledger ثابتة للتخصيصات. |
| تعديل الرصيد | transaction وRowVersion؛ التحقق من عدم نزول الرصيد تحت الصفر. |
| إنشاء التسوية | `Serializable` مع `sp_getapplock` حصري لكل provider (مهلة 5 ثوانٍ) وexecution strategy؛ إعادة حتى 3 مرات؛ partial unique indexes تمنع تكرار settlement lines الحية حسب النوع. |
| انتهاء البطاقة | SQL Server ينفذ `UPDATE TOP (@BatchSize)` شرطياً للحالة Active مع `OUTPUT` داخل transaction، فتُحدّث الحالة والإشعار ذرياً. |

`DatabaseExceptionClassifier` يبحث في exception chain عن SQL Server errors: `1205` deadlock، `2601/2627` unique constraint، و`3960/3961` snapshot conflict؛ كما يتعرف على SQLite lock/unique conflicts. التعارضات المتوقعة تتحول غالباً إلى `409 Conflict`. إذا كان الخطأ deadlock بعد مسار المحاولة/الإعادة، يتحول إلى `503 Service Unavailable` مع `Retry-After: 1` في المسارات التي تستخدم mapper؛ المعالجة ليست موحدة لكل exception خارج تلك المسارات.

## 9. الاختبارات

### تشغيل الاختبارات الفعلي

| المشروع | النتيجة |
|---|---|
| `MoneyGrowth.UnitTests` | 78 إجمالاً: 78 Passed، 0 Failed، 0 Skipped |
| `MoneyGrowth.IntegrationTests` | 96 إجمالاً: 86 Passed، 0 Failed، 10 Skipped |
| اختبارات SQL Server المعرفة/المنفذة/المتخطاة | 10 معرفة: 0 Executed، 10 Skipped؛ Docker CLI غير متاح |

اختبار `ObservabilityAndConfigurationTests.EmailSenderConfiguration_RegistersConsoleOnlyInDevelopmentAndTesting` يمر بعد تسجيل `IHostEnvironment` الوهمي في إعدادات الاختبار. تغطي اختبارات التكامل تشغيل التطبيق فعلياً في Production مع تعطيل البريد، وتأكيد فشل startup عند تفعيل تأكيد البريد دون sender حقيقي.

### اختبارات SQL Server المعرفة وما تختبره

كل اختبار يستخدم `SqlServerFactAttribute` ويعمل فقط عند `RUN_SQLSERVER_TESTS=true`. لم تُشغلها هذه الجلسة؛ المعاني التالية مستنتجة من assertions في الشيفرة، لا نتيجة نجاح تنفيذ SQL Server.

| اسم الاختبار | ما يتحقق منه |
|---|---|
| `ConcurrentRedemptionConfirms_NeverOverspendAndConsumeQrOnce` | 20 تأكيداً متزامناً لا تنجح إلا مرة؛ الرصيد لا يصبح سالباً، وQR/ledger يعكسان خصماً واحداً. |
| `ParallelIdempotencyCalls_DeductOnceAndReturnSameResult` | 20 طلباً بالمفتاح نفسه تعيد Redemption واحدة والخصم مرة واحدة. |
| `ParallelSettlementGeneration_UsesUniqueLiveLineAndFailsCleanly` | طلبا توليد متزامنان ينتجان تسوية/خطاً واحداً؛ الخاسر `409` ولا `500`. |
| `ParallelSettlementGeneration_EightCallsRemainCleanAcrossFiveIterations` | 8 طلبات في كل من 5 تكرارات؛ واحد ينشئ و7 تتعارض دون `500` أو خطوط مكررة. |
| `ParallelActivation_CreatesBalancesAndPurchaseLedgerOnce` | التفعيل المتوازي ينشئ الأرصدة وقيود الشراء مرة واحدة. |
| `ParallelReversal_RestoresBalanceOnceAndOtherCallGetsConflict` | عكس متوازٍ يستعيد الرصيد مرة، والطلب المنافس يتعارض. |
| `ParallelAdjustmentAndRedemption_PreserveFinalBalanceAndNeverGoNegative` | تعديل الرصيد والاسترداد المتزامنان يحافظان على القيمة ولا يسمحان بالسالب. |
| `Phase8A2MigrationAndChangePasswordWorkOnSqlServer` | تطبيق migration الحساب وتغيير كلمة المرور على SQL Server فعلي. |
| `PhaseMigrationsApplyOnSqlServerAndCreateExpiryUniquenessIndex` | تطبيق سلسلة migrations وفحص عدم وجود migrations معلقة وفهرس الانتهاء الفريد. |
| `FixCardBalanceConcurrencyToken_PreservesExistingBalancesWithToken` | ترحيل بيانات رصيد موجودة إلى عمود concurrency token دون فقد الصف. |

SQLite tests لا تثبت SQL Server `rowversion`/نوع العمود وسلوك تحويل migration، أو `UPDLOCK/HOLDLOCK` و`sp_getapplock` والعزل والتنازع الحقيقي، أو SQL DDL والفهارس الجزئية الخاصة بالمزود. يلزم تشغيل Testcontainers في بيئة Docker/CI لإثبات هذه المسارات.

## 10. CI والتشغيل والإعداد

- `.github/workflows/ci.yml` يعمل على `ubuntu-latest` مع .NET 10: checkout، restore، فحص حزم NuGet vulnerable، build بـ warnings-as-errors، unit tests، integration tests، ثم SQL Server Testcontainers مع `RUN_SQLSERVER_TESTS=true` وفلتر `FullyQualifiedName~SqlServer`. يفشل إذا كان عدد SQL tests المنفذة صفراً. أخيراً يستعيد الأدوات المحلية ويفحص pending EF model changes.
- لا يظهر في workflow الحالي نشر تلقائي أو deployment migration step.
- `Dockerfile` متعدد المراحل: ASP.NET 10 runtime، .NET SDK 10 للبناء والنشر، المنفذ 8080، تشغيل المستخدم غير root `$APP_UID`.
- `docker-compose.yml` يشغل SQL Server 2022 وAPI محلياً، ويشترط `MSSQL_SA_PASSWORD` و`JWT_KEY`، ويفعل `Database__MigrateOnStartup=true` مع seeding معطل و`TrustServerCertificate=True`. هذا ملف تطوير محلي وليس إعداد Production.
- إعدادات مفصلة موثقة في [CONFIGURATION.md](./CONFIGURATION.md). من أهمها: `ConnectionStrings:DefaultConnection`، `Jwt:Key/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays`، `Seed:AdminEmail/AdminPassword`، `Auth:RequireConfirmedEmail/PasswordResetEnabled/ResetPasswordUrlTemplate/ConfirmEmailUrlTemplate/AllowedResetPasswordHosts/AllowedConfirmEmailHosts`، `Database:MigrateOnStartup/SeedOnStartup`، `Cors:AllowedOrigins`، `ForwardedHeaders:KnownProxies`، `RateLimiting:*`، `Reports:CsvMaxRows`، `Notifications:*`، `Telemetry:*`.
- `CONFIGURATION.md` يوثق مفاتيح `AccountSecurityPermitLimit` و`AccountSecurityWindowSeconds` و`CashierPermitLimit` و`CashierWindowSeconds`.
- أوامر migration في `Program` يجب أن تكون أول وسيط:

```powershell
dotnet MoneyGrowth.Api.dll --migrate
dotnet MoneyGrowth.Api.dll --generate-idempotent-script .\artifacts\MoneyGrowth.Migrations.sql
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src\MoneyGrowth.Api
```

### Health

`GET /health/live` يفحص العملية فقط؛ `GET /health/ready` و`GET /health` يفحصان قاعدة البيانات. جميعها anonymous وتعيد status عاماً.

## 11. مشكلات عولجت أو قيود موثقة باختبارات

| المسألة | المعالجة الحالية | اختبار الحماية/الدليل | حدود ما يمكن الجزم به |
|---|---|---|---|
| ترحيل `UserCardBalances.RowVersion` على SQL Server | migration `FixCardBalanceConcurrencyToken` تعيد إنشاء العمود كـ `varbinary(max)` مع قيمة ابتدائية بدلاً من SQL Server-generated `rowversion`، بما يناسب التغيير اليدوي للرمز. | `FixCardBalanceConcurrencyToken_PreservesExistingBalancesWithToken` | الاختبار معرف لكنه متخطى محلياً؛ لم نثبت نجاحه بهذه الجلسة. |
| تنازع توليد settlements/خطأ deadlock SQL `1205` | قفل تطبيقي `sp_getapplock` لكل مزود، `Serializable`، retries محدودة وتصنيف deadlock إلى 503 عند الفشل النهائي. | `ParallelSettlementGeneration_UsesUniqueLiveLineAndFailsCleanly` و`ParallelSettlementGeneration_EightCallsRemainCleanAcrossFiveIterations` | لا يوجد trace أصلي للـ deadlock في المصدر الحالي؛ اختبارات الضغط معرفة ولم تعمل محلياً. |
| ترتيب وسيطات أوامر قاعدة البيانات | parser يقبل الأمر فقط كأول وسيط وبحالة مطابقة؛ الاختبار يثبت أن `--environment Testing --migrate` لا يشغل الأمر، وأن بيئة Testing تعطل وضع أوامر DB. | `DatabaseCommandTests.Parse_UnknownOrNotFirstArguments_ReturnsNull` و`TestingEnvironment_DisablesDatabaseCommandMode` | العقد الحالي مثبت؛ السبب التاريخي الدقيق للـ regression غير موثق في الملفات الحالية. |

## 12. القيود والعناصر المفتوحة قبل الإنتاج

- **بوابة الدفع:** التنفيذ `ManualPaymentProvider` يعتبر الطلب مقبولاً ويرجع مرجعاً يدوياً؛ البطاقة تبقى `PendingPayment` حتى التفعيل الإداري. لا يوجد gateway أو webhook أو تسوية دفع آلية.
- **البريد:** `ConsoleEmailSender` للتطوير/الاختبار فقط و`DisabledEmailSender` لا يرسل في Production عند تعطيل الميزات. لا يوجد sender إنتاجي مرفق؛ يلزم اختياره قبل تفعيل confirmation/reset.
- **FCM/APNs:** `LoggingPushSender` extension point فقط، لا يرسل إلى خدمة push فعلية. سجلات device tokens موجودة، والـ token الخام محفوظ للإرسال.
- **كلمات المرور المؤقتة:** التنفيذ موجود؛ إنشاء Provider ينشئ owner ويعيد كلمة مؤقتة، وإعادة ضبط كلمة مرور المستخدم من الإدارة تعيد كلمة مؤقتة وتضبط `MustChangePassword`. middleware يمنع المسارات الأخرى حتى التغيير. يلزم قرار آمن لتسليمها ودورة دعم/انتهاء صلاحيتها؛ وهي حالياً في response.
- **إنشاء حساب الكاشير:** اكتمل في Phase 8C؛ الإدارة ومالك المزود ينشئان حساب الكاشير أو المدير بكلمة مرور مؤقتة. راجع [PHASE8C_API.md](./PHASE8C_API.md). يبقى `POST /api/admin/staff` لإسناد مستخدم موجود.
- **قيمة وحدات الخدمة في settlement:** تحسب حالياً من سعر الكتالوج Snapshot × الكمية عن طريق `ISettlementValueCalculator`، وليس من قيمة مالية مستقلة لكل وحدة entitlement. يجب اعتماد سياسة المنتج/المحاسبة.
- **تصدير Settlement CSV:** الأعمدة `Kind,ProviderName,RedemptionId,Amount,ReversalReason`؛ يطبق الحماية المشتركة ضد formula injection ويغطي اختبار التكامل اسم مزود يبدأ بـ `=`.
- **النسخ والاستعادة:** المستودع يحتوي توصيات تشغيلية فقط؛ لا توجد سياسة backup مجدولة أو restore automation أو اختبار استعادة ضمن CI.
- **الحمل والتشغيل:** لا توجد اختبارات load/stress عامة أو إعداد alerts/metrics dashboards منشور. اختبارات التوازي SQL Server ليست load testing.
- **قانونياً:** لا توجد مراجعة قانونية أو إقرار متطلبات خصوصية/حفظ سجلات/تسويات ضمن المستودع.
- **بوابات الحساب:** confirmation وreset متاحان في الكود لكن إعداداتهما default-off؛ يلزم اعتماد hosts وsender وسياسة الحساب قبل تفعيلهما.
- **التحقق:** اختبارات SQL Server غير منفذة محلياً لأن Docker CLI غير متاح؛ جميع اختبارات unit وintegration غير المرتبطة بـ SQL Server ناجحة.

## 13. قرارات تنتظر مالك المنتج

لا يحتوي المستودع على سجل قرارات منتج معتمد؛ البنود التالية قرارات لازمة مستنتجة من الوظائف والقيود الموجودة، وليست قرارات منسوبة مسبقاً للمالك:

1. بوابة الدفع المطلوبة، سياسة callback/idempotency/refund، ومتى تصبح البطاقة مفعلة.
2. مزود البريد وFCM/APNs، وسياسة confirmation/reset والتسليم الآمن لكلمة المرور المؤقتة.
3. سياسة إنشاء حسابات الكاشير، وتعدد الفروع/الإسنادات، ومن يملك صلاحية إدارتها.
4. هل تسويات `ServiceUnits` تحسب بسعر الكتالوج أم بسعر وحدة متفق عليه بعقد منفصل.
5. سياسة settlement adjustment عند العكس: الفترة التي يجب أن يظهر فيها، والموافقة على net سالب.
6. اعتماد حد CSV وسياسة حجب/توزيع تقارير settlement وبيانات المستخدم.
7. سياسة backups وRPO/RTO والاحتفاظ، وبيئة اختبار restore.
8. متطلبات حمل وإتاحة وتشغيل، ومناطق reverse proxy الموثوقة وواجهات CORS الإنتاجية.
9. API versioning؛ `/api/v1` غير موجود ويحتاج قرار توافق قبل إضافته.
10. مراجعة قانونية للمدفوعات والأرصدة والعمولات والخصوصية والاحتفاظ بالبيانات.

## 14. الملحق

### ملفات الوثائق داخل `docs/`

عند بدء هذه المهمة لم تكن ملفات `PHASE1_API.md` و`PHASE2_API.md` و
`PHASE3_API.md` و`PHASE4_API.md` و`PHASE5_API.md` و`PHASE6_API.md` موجودة
(كانت ملفات الطلبات `.http` لبعض المراحل موجودة). أُعيد إنشاء ملفات Markdown
الستة بالاستناد إلى endpoint registrations الفعلية.

| الملف | وصف |
|---|---|
| `API_SUMMARY.md` | ملخص المسارات حسب الجمهور؛ يوضح أن تصفح الكتالوج يتطلب المصادقة وأن confirm قد يعيد 423. |
| `CONFIGURATION.md` | إعدادات البيئة والأسرار وCompose المحلي، بما فيها جميع مفاتيح RateLimiting الحالية. |
| `FULL_IMPLEMENTATION_REPORT.md` | هذا التقرير، المبني على الشيفرة والاختبارات والترحيلات الحالية. |
| `IMPLEMENTATION_REPORT.md` | رابط فقط إلى هذا التقرير الشامل. |
| `PHASE1_API.md` | API الكتالوج والمزودين والفروع والموظفين. |
| `PHASE2_API.md` | API عناصر كتالوج المزود. |
| `PHASE3_API.md` | API مجموعات وخطط البطاقات والاستحقاقات. |
| `PHASE4_API.md` | API شراء البطاقات والمحفظة والدفتر. |
| `PHASE5_API.md` | API QR والاسترداد، بما فيه حالة 423 للرمز المقفل. |
| `PHASE6_API.md` | API بوابة المزود والتسويات والعكس. |
| `PHASE5_API.http` | طلبات HTTP لاختبار Phase 5. |
| `PHASE6_API.http` | طلبات HTTP لاختبار Phase 6. |
| `PHASE7_API.http` | طلبات HTTP للوحة الإدارة والتقارير في Phase 7. |
| `PHASE7_API.md` | مواصفات Dashboard والتقارير ومقاييسها. |
| `PHASE8A.md` | توثيق SQL concurrency وانتهاء البطاقات وأمان الحساب 8A-2. |
| `PHASE8B.md` | توثيق الإشعارات والتشغيل وCI وأوامر migrations. |
| `STRUCTURE_REPORT.md` | وصف الهيكل والميزات والمراحل الحالية. |
| `package-decisions.md` | أسباب اختيار الحزم وإصدارات `Directory.Packages.props` الحالية. |

### تشغيل محلي

المتطلبات: .NET 10 SDK؛ SQL Server محلي أو Docker عند الحاجة؛ Docker daemon لتشغيل اختبارات SQL Server.

```powershell
dotnet tool restore
dotnet restore MoneyGrowth.slnx
dotnet build MoneyGrowth.slnx
dotnet test tests\MoneyGrowth.UnitTests\MoneyGrowth.UnitTests.csproj
dotnet test tests\MoneyGrowth.IntegrationTests\MoneyGrowth.IntegrationTests.csproj
dotnet ef migrations has-pending-model-changes --project src\MoneyGrowth.Api
```

لتشغيل SQL Server tests بعد تشغيل Docker:

```powershell
$env:RUN_SQLSERVER_TESTS = 'true'
dotnet test tests\MoneyGrowth.IntegrationTests\MoneyGrowth.IntegrationTests.csproj --filter "Category=SqlServer"
```

لتشغيل Compose محلياً، زوّد `MSSQL_SA_PASSWORD` و`JWT_KEY` في بيئة PowerShell ثم:

```powershell
docker compose up --build
```

لتشغيل API مباشرةً بعد إعداد `ConnectionStrings:DefaultConnection` و`Jwt:Key` عبر User Secrets أو البيئة:

```powershell
dotnet run --project src\MoneyGrowth.Api --launch-profile http
```

Swagger في Development عبر `/swagger`. لا تستخدم إعدادات Compose أو `TrustServerCertificate=True` في Production.

### سجل التحقق

الأوامر التالية نُفذت بعد إصلاحات التحقق. اختبارات SQL Server تتخطى نفسها افتراضياً عند عدم ضبط `RUN_SQLSERVER_TESTS=true`؛ Docker CLI غير متاح في هذه البيئة.

| الأمر | النتيجة |
|---|---|
| `dotnet build MoneyGrowth.slnx -warnaserror` | نجاح؛ 0 warnings، 0 errors. |
| `dotnet test tests\MoneyGrowth.UnitTests\MoneyGrowth.UnitTests.csproj --no-build` | نجاح: 78 Passed، 0 Failed، 0 Skipped، 78 Total. |
| `dotnet test tests\MoneyGrowth.IntegrationTests\MoneyGrowth.IntegrationTests.csproj --no-build` | نجاح: 86 Passed، 0 Failed، 10 Skipped، 96 Total. العشرة هي اختبارات SQL Server gated المعتمدة على Testcontainers. |
| `dotnet ef migrations has-pending-model-changes --project src\MoneyGrowth.Api` | نجاح؛ `No changes have been made to the model since the last migration.` |

