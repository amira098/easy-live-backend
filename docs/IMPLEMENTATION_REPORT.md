# تقرير التنفيذ الكامل

## الملخص

تم تنفيذ المراحل التالية داخل مشروع **MoneyGrowth** بشكل تدريجي:

- Phase 0: Foundation hardening
- Phase 1: Categories, Providers, Branches, Staff
- Phase 2: Catalog Items
- Phase 3: Card Plans
- Phase 4: Card Purchase, Wallet and Ledger
- Phase 5: QR Redemption
- Phase 6: Provider portal, settlements, and redemption reversal
- Phase 7: Admin dashboard, reports, user management, and audit log

تكامل بوابات الدفع الفعلية وتقارير SQL Server concurrency المتخصصة ما زالا خارج النطاق المنفذ.

---

## الحالة العامة

| العنصر | الحالة |
|---|---|
| Target framework | .NET 10 |
| API style | ASP.NET Core Minimal API |
| Database | SQL Server في التشغيل، SQLite in-memory للاختبارات |
| ORM | Entity Framework Core 10 |
| Authentication | ASP.NET Core Identity + JWT |
| Authorization | Role-based policies |
| Validation | FluentValidation |
| API documentation | Swagger |
| البناء | ناجح |
| التحذيرات | 0 |
| الثغرات الحالية في NuGet | لا توجد ثغرات معلنة |

---

# Phase 0: Foundation hardening

## ما تم تنفيذه

- تحديث الحزم المعرضة للثغرات في إدارة الإصدارات المركزية.
- تكوين Swagger ليشمل JWT Bearer Authorize.
- إضافة أدوار:
  - `Provider`
  - `Cashier`
- إضافة Policies:
  - `AdminOnly`
  - `ProviderOnly`
  - `CashierOnly`
  - `ProviderOrAdmin`
- إضافة Forwarded Headers configuration.
- إضافة `IHostedService` لتنظيف Refresh Tokens:
  - يشمل الرموز المنتهية.
  - يشمل الرموز الملغاة.
  - يحذف فقط السجلات الأقدم من 30 يومًا.
- تأجيل API versioning بدلًا من `/api/v1` لتجنب كسر Auth endpoints الحالية.

## التحقق

- قبل الهاردنينغ: 34 تحذيرًا.
- بعد الهاردنينغ: 0 تحذيرات.
- جميع حزم المشروع خالية من Vulnerability warnings وقت التحقق.

---

# Phase 1: Categories, Providers, Branches, Staff

## Entities

تمت إضافة:

- `Category`
- `Provider`
- `Branch`
- `StaffMember`

### Category

- `Name`
- `NameAr`
- `IconUrl`
- `SortOrder`
- `IsActive`

### Provider

- `CategoryId`
- `Name`
- `LogoUrl`
- `OwnerUserId`
- `CommissionPercent`
- `IsActive`

### Branch

- `ProviderId`
- `Name`
- `Address`
- `Latitude`
- `Longitude`
- `IsActive`

### StaffMember

- `UserId`
- `BranchId`
- `Role`: `Cashier | Manager`
- `IsActive`

## Admin endpoints

جميعها محمية بـ `AdminOnly`.

- CRUD Categories
- CRUD Providers
- CRUD Branches
- Assign/reactivate Staff
- Soft-remove Staff
- إنشاء Provider يقوم أيضًا بإنشاء المستخدم Owner وإسناد دور `Provider`
- يعتمد إنشاء Provider على Email، ويولد Password مؤقتًا ويعيده في response إنشاء Provider

## User endpoints

- `GET /api/categories`
- `GET /api/categories/{id}/providers`

قواعد public catalog:

- لا تعرض إلا Active categories.
- ترتيب Categories حسب `SortOrder`.
- لا تعرض إلا Active providers.
- تعرض فقط Active branches.
- يدعم pagination للقائمة.

## Migration

- تمت إضافة Migration الخاصة بـ Phase 1.

## التوثيق

- [دليل Phase 1 API](./PHASE1_API.md)

---

# Phase 2: Goods and Services Catalog

## Entity

تمت إضافة `CatalogItem`.

- `ProviderId`
- `Type`: `Goods | Service`
- `Name`
- `Description`
- `ImageUrl`
- `Price`
- `Unit`
- `ServiceCode`
- `IsActive`

قاعدة `Price`:

- نوع database: `decimal(18,2)`
- يجب أن يكون أكبر من صفر

## Provider endpoints

جميعها محمية بـ `ProviderOnly` وتعمل فقط على Provider المرتبط بـ `OwnerUserId`.

- `GET /api/provider/items`
- `POST /api/provider/items`
- `PUT /api/provider/items/{id}`
- `PATCH /api/provider/items/{id}/activate`
- `PATCH /api/provider/items/{id}/deactivate`
- `POST /api/provider/items/bulk-prices`
- `DELETE /api/provider/items/{id}`

## Bulk price update

شكل التصميم:

```json
{
  "mode": "FixedList",
  "items": [
    {
      "itemId": "guid",
      "price": 25.00
    }
  ]
}
```

التنفيذ:

- يدعم فقط `FixedList` حاليًا.
- حقل `mode` جاهز لإضافة modes مستقبلية.
- يجب أن تكون كل الـ IDs تابعة لنفس Provider.
- يجب أن تكون الأسعار أكبر من صفر.
- يتم التطبيق داخل transaction واحدة.
- Provider لا يستطيع تعديل item تابع لـ Provider آخر.

## Admin endpoints

- `GET /api/admin/items`
- `DELETE /api/admin/items/{id}`

## User endpoint

- `GET /api/providers/{providerId}/items`
- يدعم filter حسب `type`
- يدعم `search`
- يدعم paging
- يعرض فقط Active items

## Price snapshot behavior

تغيير سعر `CatalogItem` لا يعدل المعاملات السابقة. Snapshot الأسعار يتم خارج هذه المرحلة وسيتم تنفيذها عند إنشاء Redemption أو Transaction في مرحلة مستقبلية.

## Migration

- تمت إضافة Migration الخاصة بـ `CatalogItems`.

## التوثيق

- [دليل Phase 2 API](./PHASE2_API.md)

---

# Phase 3: Card Plans

## Entities

تمت إضافة:

- `CardPlanGroup`
- `CardPlan`
- `CardPlanEntitlement`

### CardPlanGroup

- `Type`: `Category | Group`
- `CategoryId`: nullable ويرجع إلزاميًا لـ category عندما يكون النوع Category
- `Name`
- `NameAr`
- `Description`
- `ImageUrl`
- `IsActive`
- `SortOrder`

لا يوجد seed لكائنات الخطط أو المجموعات أو الأسعار.

### CardPlan

- `CardPlanGroupId`
- `Name`
- `Price`
- `ValidityDays`
- `IsActive`
- `SortOrder`

- عدد الخطط داخل المجموعة غير محدود.
- لا يوجد حد أقصى لعدد الخطط.
- يجب أن تكون السعر أكبر من صفر.
- يجب أن تحتوي الخطة على Entitlement واحد على الأقل.

### CardPlanEntitlement

- `CardPlanId`
- `Kind`: `GoodsCredit | ServiceCredit | ServiceUnits`
- `Amount`
- `CategoryId`
- `ServiceCode`

معنى Category:

- `CategoryId = null` في Goods/Service credit يسمح باستخدامه عبر كل Categories.
- CategoryId محدد يسمح باستخدامه لفئة معينة فقط.

## Admin endpoints

جميعها محمية بـ `AdminOnly`.

### Plan groups

- CRUD كامل لـ Plan Groups
- Soft-disable للمجموعات

Routes:

- `GET /api/admin/card-plan-groups`
- `GET /api/admin/card-plan-groups/{id}`
- `POST /api/admin/card-plan-groups`
- `PUT /api/admin/card-plan-groups/{id}`
- `DELETE /api/admin/card-plan-groups/{id}`

### Plans

- إنشاء خطة مع entitlements في طلب واحد
- تعديل خطة
- عرض الخطط
- Activate/deactivate
- Soft-disable
- Duplicate

Routes:

- `GET /api/admin/card-plans`
- `GET /api/admin/card-plans/{id}`
- `POST /api/admin/card-plans`
- `PUT /api/admin/card-plans/{id}`
- `PATCH /api/admin/card-plans/{id}/activate`
- `PATCH /api/admin/card-plans/{id}/deactivate`
- `DELETE /api/admin/card-plans/{id}`
- `POST /api/admin/card-plans/{id}/duplicate`

## Entitlement endpoints

- `POST /api/admin/card-plans/{planId}/entitlements`
- `PUT /api/admin/card-plans/{planId}/entitlements/{entitlementId}`
- `DELETE /api/admin/card-plans/{planId}/entitlements/{entitlementId}`

لا يمكن حذف آخر Entitlement من الخطة.

## Duplicate plan

تعمل Duplicate على:

- نسخ سعر الخطة وValidity.
- نسخ Entitlements كصفوف جديدة.
- استخدام اسم `<original name> Copy`.
- بدء الخطة المكررة بحالة inactive حتى يراجعها الأدمن ويعدلها ويفعلها.

## User endpoints

Endpoints محمية بالمصادقة:

- `GET /api/card-plan-groups`
- `GET /api/card-plan-groups/{id}/plans`

تعرض للمستخدم فقط:

- Active plan groups
- Active plans
- Entitlements التابعة للخطط

## Editing purchased cards

تعديل خطة حاليًا لا يغيّر Entitlement rows الحالية ولا ينشئ Purchasing card snapshot.

Phase 4 ستحتاج إلى:

- نسخ بيانات الخطة عند الشراء.
- نسخ Entitlements عند الشراء.
- حفظ قيمة سعر البطاقة وبيانات صلاحيتها.
- عدم استخدام تعديل خطة لاحقًا لتغيير بطاقات مستخدمين مشتراة.

## Migration

- تمت إضافة Migration الخاصة بـ Card Plan entities.

## التوثيق

- [دليل Phase 3 API](./PHASE3_API.md)

---

# التوثيق المراجع

- [README](../README.md)
- [هيكل المشروع](./STRUCTURE_REPORT.md)
- [Phase 1 API](./PHASE1_API.md)
- [Phase 2 API](./PHASE2_API.md)
- [Phase 3 API](./PHASE3_API.md)
- [Phase 4 API](./PHASE4_API.md)
- [Package decisions](./package-decisions.md)

---

# Phase 4: Card Purchase, Wallet and Ledger

## Entities

تمت إضافة:

- `UserCard`
- `UserCardBalance`
- `LedgerEntry`

### UserCard

- `UserId`
- `CardPlanId`
- `CardPlanGroupId`
- `PurchasedAt`
- `ActivatedAt`
- `ExpiresAt`
- `Status`
- `PricePaid`
- خطة ومجموعة اسمية محفوظة كـ snapshot
- `CardPlanGroupType`
- `CategoryId`
- validity snapshot
- entitlements snapshot JSON

Statuses:

- `PendingPayment`
- `Active`
- `Expired`
- `Cancelled`

### UserCardBalance

- نسخة مستقلة من entitlement عند activation.
- `Kind`
- `CategoryId`
- `ServiceCode`
- `InitialAmount`
- `RemainingAmount`
- `RowVersion`

لا يعتمد منطق الرصيد مستقبلًا على روابط CardPlan أو CardPlanEntitlement.

### LedgerEntry

- `Purchase`
- `Redemption`
- `Refund`
- `Adjustment`

Ledger entries غير قابلة للتعديل أو الحذف من application code.

## Snapshot behavior

عند purchase يتم نسخ:

- اسم الخطة
- اسم المجموعة ونوعها وفئة المجموعة
- السعر المدفوع
- validity days
- جميع Entitlements

Activation يستخدم snapshot الخاص بالبطاقة وليس الخطة الحالية. لذلك تعديل الخطة أو تعطيلها بعد الشراء لا يغير البطاقة المشتراه.

## Payment abstraction

تمت إضافة:

- `IPaymentProvider`
- `ManualPaymentProvider`

Manual provider هو التنفيذ الحالي فقط. `IPaymentProvider` يمثل نقطة تمديد مستقبلية لـ Paymob أو Fawry أو غيرهما بدون دمج بوابة حقيقية في Phase 4.

## Activation

- تقوم Purchase بإنشاء بطاقة `PendingPayment`.
- يقوم Admin activation بالمعاملة التالية:
  - تحديث حالة البطاقة إلى `Active`
  - حساب `ExpiresAt`
  - إنشاء UserCard balances
  - إنشاء Purchase ledger entries
- Activation الثاني يكتشف البطاقة النشطة ويعيدها بدون إنشاء أرصدة أو ledger مكررة.

## Cancellation

- PendingPayment يمكن إلغاءه بدون reversal ledger.
- Active card يمكن إلغاءه مع إرسال Reason إلزامي.
- الإلغاء النشط ينشئ Refund entries سالبة ويجعل كل RemainingAmount يساوي صفرًا.

## Adjustments

`/api/admin/balances/{id}/adjust`:

- يقبل amount موجبًا أو سالبًا.
- يرفض صفرًا.
- يرفض ما يخفض الرصيد دون الصفر.
- ينشئ Adjustment ledger entry.
- يجعل BalanceAfter مساويًا لـ RemainingAmount.

## Wallet and ownership

- `/api/cards/my` يعيد بطاقات المستخدم الحالي فقط.
- `/api/wallet/transactions` يعيد ledger entries المرتبط بأرصدة بطاقات المستخدم الحالي فقط.
- Admin cards endpoint يدعم filter by user/status/plan وpagination.

## Migrations

تمت إضافة migrations لـ Phase 4 ولإصلاح:

- balance row-version/configuration
- EntitlementsSnapshot
- ValidityDaysSnapshot

## توثيق Flutter وDashboard

- [دليل Phase 4 API](./PHASE4_API.md)

---

# نتائج الاختبارات عند إغلاق Phase 4

هذه هي النتائج المسجلة قبل بدء Phase 5:

| مجموعة الاختبارات | النتيجة |
|---|---:|
| Unit Tests | 41 من 41 ناجحة |
| Integration Tests | 26 من 26 ناجحة |
| الإجمالي | 67 من 67 ناجحة |

اختبارات التكامل تشمل أيضًا:

- منع Provider من تعديل item خاص بـ Provider آخر.
- رفض خطة بلا entitlements.
- عدم تغيير entitlements عند تعديل خطة.
- إخفاء الخطط المعطلة عن المستخدمين.
- نسخ entitlements عند Duplicate.
- Soft-disable للسجلات.
- Snapshot شراء البطاقة وإخفاء/تعديل الخطة بعد الشراء دون التأثير على البطاقة.
- تفعيل البطاقة مرتين دون تكرار الأرصدة.
- رفض شراء خطة غير نشطة.
- رفض Adjustment يخفض الرصيد إلى أقل من صفر.
- تطابق Ledger `BalanceAfter` مع `RemainingAmount`.
- إظهار بطاقات المستخدم الخاصة فقط.

---

# Build وNuGet عند إغلاق Phase 4

- Build: نجح
- Build Errors: 0
- Build Warnings: 0
- Vulnerable NuGet packages: لا توجد ثغرات معلنة وقت التحقق

---

# ما كان خارج النطاق عند إغلاق Phase 4

في ذلك الوقت لم تكن قد أضيفت:

- Redemptions
- Card usage
- Real payment gateway
- Reporting
- Admin sales reporting

---

# Phase 5: Redemption (QR + cashier confirmation)

## Entities and persistence

تمت إضافة:

- `RedemptionToken`: يخزن SHA-256 hash للـ QR فقط، ويحتوي expiry والحالة وعداد المحاولات الفاشلة.
- `Redemption`: يسجل المستخدم والفرع والمزود والكاشير والإجمالي ونسبة العمولة snapshot ومفتاح idempotency.
- `RedemptionLine`: يحفظ اسم العنصر ونوعه وكميته وسعره وإجماليه كـ snapshots.
- `RedemptionLineAllocation`: يربط كل خصم بالرصيد الذي تم استخدامه.

تمت إضافة migration `Phase5Redemptions`. رصيد `UserCardBalance` يستخدم concurrency token يديره التطبيق؛ يُحدّث token عند كل تعديل رصيد، وتتحقق EF Core منه كشرط في التحديث.

## QR and cashier endpoints

User:

- `POST /api/redemptions/qr`: ينشئ QR صالحًا 90 ثانية، ويلغي QR النشط السابق.
- `GET /api/redemptions/qr/{tokenId}/status`: يعرض حالة الرمز لمالكه فقط.

Cashier/Manager:

- `POST /api/provider/redemptions/scan`: يعرض اسم العميل والأرصدة الصالحة عند فئة المزود.
- `POST /api/provider/redemptions/quote`: dry-run بلا كتابة ويعرض التخصيص المتوقع.
- `POST /api/provider/redemptions/confirm`: ينفذ الخصم والـ ledger والـ snapshots واستهلاك الرمز في transaction واحدة.

كل endpoint للكاشير يتطلب `CashierOnly`، ويستنتج الفرع من staff assignment لا من request body. يتطلب الحساب تعيين فرع نشط واحدًا فقط؛ يجب أن يحمل حساب Manager أيضًا Identity role `Cashier`. لتفعيل ذلك عبر مسار الإدارة الموجود، يضيف `POST /api/admin/staff` دور `Cashier` عند تعيين Cashier أو Manager. ما زالت الخدمة تتحقق من نشاط staff والفرع والمزود.

## Deduction and concurrency behavior

- الخصم يعتمد فقط على `UserCardBalance` snapshots؛ لا يقرأ CardPlan أو CardPlanEntitlement.
- Goods يخصم من `GoodsCredit`.
- Service يستخدم ServiceUnits المطابقة لـ `ServiceCode` أولًا، ثم `ServiceCredit` لباقي الكمية.
- الأرصدة ذات الفئة المحددة لا تستخدم إلا لدى فئة المزود نفسها؛ الفئة الفارغة تصلح لمختلف الفئات.
- ترتيب التخصيص: أقرب انتهاء أولًا، ثم الأقدم؛ البطاقات بلا انتهاء تأتي أخيرًا.
- عند عدم كفاية الرصيد، تُرفض العملية كلها ولا يحدث خصم.
- `(BranchId, IdempotencyKey)` يعيد النتيجة الأصلية دون إعادة الخصم.
- فشل الأعمال في confirm يُسجّل بعد rollback وبحفظ منفصل. المحاولة التجارية الخامسة تقفل الرمز؛ scan وquote وconflict وidempotent replay والرموز المنتهية/المستهلكة لا تزيد العداد.
- يُعاد المحاولة عند concurrency conflict بحد أقصى ثلاث مرات، ثم يرجع `409`.
- توجد rate limit مشتركة لكل كاشير، افتراضيًا 30 طلبًا خلال 60 ثانية، وقابلة للضبط عبر إعدادات `RateLimiting`.

## API documentation

- [دليل Phase 5 API](./PHASE5_API.md)
- [طلبات HTTP لـ Phase 5](./PHASE5_API.http)

## حدود اختبار concurrency

اختبار التكامل يستخدم SQLite in-memory مع اتصال مشترك؛ لذلك ينفذ تأكيدين بالتتابع للتحقق من عدم الخصم المزدوج واستهلاك الرمز مرة واحدة. لا يثبت هذا اختبار SQL Server row-version أو التزامن الحقيقي. عند تشغيله على مزود غير SQLite، يرسل الاختبار التأكيدين بالتوازي؛ ينبغي تشغيل هذا المسار على SQL Server/Testcontainers في Phase 8.

## التحقق بعد Phase 5

| الفحص | النتيجة |
|---|---:|
| Unit Tests | 48 من 48 ناجحة |
| Integration Tests | 39 من 39 ناجحة |
| الإجمالي | 87 من 87 ناجحة |
| Build Errors | 0 |
| Build Warnings | 0 |

تشمل اختبارات Phase 5 تخصيص Goods وServiceUnits ثم ServiceCredit، وترتيب الأرصدة، ورفض الفئات غير المطابقة والبطاقات المنتهية وعدم كفاية الرصيد، وانتهاء/إلغاء QR وإعادة استخدامه، وrollback مع تسجيل منفصل لمحاولات الأعمال، وidempotency، وقفل الرمز بعد خامس إخفاق، ورفض الفرع المعطل والعناصر التابعة لمزود آخر، وكون scan/quote بلا كتابة، ومنح `Cashier` role عند تعيين Manager.

---

# Phase 6: Provider portal, settlements and redemption reversal

## بوابة المزود

تمت إضافة endpoints محمية بـ `ProviderOnly`، وتُحل هوية المزود دائمًا من OwnerUserId للمستخدم الحالي:

- `GET /api/provider/transactions`: معاملات المزود مع الفلاتر والصفحات وخطوط المعاملة المحفوظة كـ snapshots.
- `GET /api/provider/transactions/{id}`: تفاصيل معاملة واحدة مع التحقق من ملكية المزود.
- `GET /api/provider/dashboard`: إجماليات اليوم وآخر 7/30 يومًا بتوقيت القاهرة، وملخص الفروع وأفضل 5 عناصر حسب الكمية والقيمة. المعاملات المعكوسة مستبعدة.
- `GET /api/provider/settlements` و`GET /api/provider/settlements/{id}`: عرض read-only لتسويات المزود فقط.

بيانات العميل الظاهرة تقتصر على DisplayName. لا يتم إرسال البريد أو الهاتف أو UserId للعميل.

## التسويات الإدارية

تمت إضافة:

- `Settlement` و`SettlementLine` مع حالات `Draft`, `Approved`, `Paid`.
- احتساب قيمة المعاملة معزول في `ISettlementValueCalculator`، والتنفيذ الافتراضي يستخدم سعر وكمية snapshot لكل سطر.
- العمولة تستخدم CommissionPercentSnapshot لكل Redemption، مع التقريب إلى منزلتين بمنهج half away from zero لكل settlement line ثم جمع الخطوط.
- فترات الإدخال شاملة لتواريخ القاهرة، وتُحفظ الحدود الزمنية UTC كنطاق نصف مفتوح `[start, end)`.
- منع إنشاء تسويات حية متداخلة للمزود نفسه؛ الفترات المتتابعة مسموحة.
- توليد التسويات من المعاملات المكتملة غير المسواة فقط؛ المعكوسة تُستبعد من الخطوط العادية.
- الانتقالات: `Draft -> Approved -> Paid`. حذف Draft فقط soft-delete للرأس مع حذف سطوره وتسجيل snapshot كامل في سجل التدقيق.
- تصدير CSV بأرقام invariant-culture وUTF-8 BOM.
- صافي سالب مسموح، ويظهر عبر `HasNegativeNet`.

عكس Redemption كان داخل تسوية Approved/Paid ينشئ مرشح ReversalAdjustment سالبًا في أول تسوية جديدة للمزود، باستخدام نسبة العمولة الأصلية. المرشح لا يُستخدم مرة ثانية بعد إدراجه، ويمكن تحريره إذا حُذفت مسودة التسوية التي احتوته.

## عكس Redemption وسجل التدقيق

- `POST /api/admin/redemptions/{id}/reverse` محمي بـ `AdminOnly` ويشترط سببًا.
- في transaction واحدة: تغيير الحالة إلى Reversed، إعادة كل تخصيص إلى الرصيد نفسه، تحديث RowVersion، وإضافة Refund LedgerEntry موجب.
- البطاقة المنتهية تستعيد رصيدها مع بقاء حالتها؛ البطاقة الملغاة لا تستعيد الرصيد، ويظهر ذلك في response وReversalNotes.
- العكس المتكرر يرجع `409`.
- `AdminAuditLog` يسجل توليد التسوية واعتمادها ودفعها وحذفها وعكس Redemption.

## Migration والتوثيق

- Migration: `Phase6SettlementsAndReversals`.
- [دليل Phase 6 API](./PHASE6_API.md)
- [طلبات HTTP لـ Phase 6](./PHASE6_API.http)

## اختبارات Phase 6

تشمل الاختبارات المضافة حساب commission snapshot والتقريب وadjustment السالب واستبعاد المعكوسات والفترات المتداخلة، بالإضافة إلى تكامل ملكية المزود، ومنع تكرار settlement، والانتقالات غير الصالحة، وCSV BOM، واستعادة الأرصدة والـ ledger، وإزالة خط Draft، وإضافة adjustment بعد Paid مرة واحدة، ورفض إعادة العكس، وعدم استعادة رصيد بطاقة ملغاة.

أعداد Phase 5 أعلاه تاريخية وتظل خاصة بإغلاق Phase 5؛ نتائج Phase 6 بعد التحقق الكامل تُسجل أدناه.

## التحقق بعد Phase 6

| الفحص | النتيجة |
|---|---:|
| Unit Tests | 55 من 55 ناجحة |
| Integration Tests | 44 من 44 ناجحة |
| الإجمالي | 99 من 99 ناجحة |
| Build Errors | 0 |
| Build Warnings | 0 |

كان عدد تحذيرات البناء عند إغلاق Phase 5 يساوي 0؛ بقي 0 بعد Phase 6.

---

# Phase 7: Admin dashboard, reports, user management, and audit log

## ما تم تنفيذه

- إضافة لوحة إدارة بمقاييس النطاق الزمني، قوائم أعلى المزودين والتصنيفات والخطط، والالتزامات حسب نوع الرصيد والتصنيف.
- إضافة أقسام لوحة تحكم قابلة للإدارة، مع seed idempotent لا يستبدل تعديلات الإدارة.
- إضافة تقارير المبيعات والاستردادات والأرصدة والبطاقات القريبة من الانتهاء وملخص التسويات، مع paging وفلاتر وتصدير CSV كامل بترميز UTF-8 BOM وثقافة invariant.
- إضافة إدارة المستخدمين: البحث والملف الشخصي وسجل المحفظة وتفعيل/تعطيل الحساب وإدارة الأدوار المسموح بها.
- تعطيل المستخدم يلغي Refresh Tokens، والتحقق من JWT يقرأ حالة المستخدم والأدوار الحالية، لذلك تُرفض access tokens القائمة مباشرةً بعد التعطيل أو تغيير الأدوار.
- إضافة سجل تدقيق للعمليات الإدارية المطلوبة، وتصدير التقارير، مع حفظ التدقيق ضمن معاملة العملية وعدم توفير مسارات تعديل أو حذف للسجل.
- فحص Phase 6 المسبق: فهرس قاعدة البيانات الفريد الذي يمنع إدراج Redemption نفسه في أكثر من SettlementLine من نوع Redemption موجود؛ لم تلزم Migration إضافية لهذا الفهرس.
- تقييد بوابة المزود لتعرض التسويات Approved وPaid فقط، واستبعاد Draft والمحذوفة منطقيًا.

## تعريفات محورية للمقاييس

- الإيراد وعدد البطاقات المباعة: البطاقات التي فُعّلت ضمن النطاق وحالتها الحالية Active أو Expired؛ تُستبعد Cancelled وPendingPayment.
- قيمة وعدد الاستردادات: Completed فقط ضمن النطاق؛ تُستبعد Reversed.
- الالتزام القائم: RemainingAmount الموجب على بطاقات Active غير المنتهية فقط. تبقى `GoodsCredit` و`ServiceCredit` بوحدة العملة، و`ServiceUnits` بوحدة الوحدات، ولا تجمع القيم بين هذه الأنواع.
- تُحسب حدود الأيام وفق Africa/Cairo؛ وتفاصيل بقية المقاييس والاستثناءات موثقة في [دليل Phase 7 API](./PHASE7_API.md).

## Migration والتوثيق

- Migration: `20261222121755_Phase7AdminDashboardUsersReports`.
- أُضيفت أقسام لوحة التحكم الافتراضية عند غياب مفاتيحها فقط؛ إعادة seed لا تطغى على إعدادات الإدارة.
- [دليل Phase 7 API](./PHASE7_API.md)
- [طلبات HTTP لـ Phase 7](./PHASE7_API.http)

## اختبارات Phase 7

تغطي الاختبارات حساب الالتزامات دون خلط الوحدات واستبعاد البطاقات الملغاة/المنتهية، استبعاد الاستردادات المعكوسة، حدود الأيام، التقارير وCSV/BOM، الصلاحيات، إبطال الرموز بعد تعطيل المستخدم، منع تعطيل آخر Admin أو تعطيل الذات، تعديل أقسام اللوحة، ظهور التسويات المسموح بها للمزود، والتراجع عن العملية وسجل التدقيق معًا عند الفشل.

## التحقق بعد Phase 7

| الفحص | النتيجة |
|---|---:|
| Unit Tests | 60 من 60 ناجحة |
| Integration Tests | 51 من 51 ناجحة |
| الإجمالي | 111 من 111 ناجحة |
| Build Errors | 0 |
| Build Warnings | 0 |

أعداد اختبارات Phase 4 و5 و6 أعلاه تاريخية وتظل معنونة بنتيجة إغلاق كل مرحلة؛ نتائج Phase 7 أعلاه هي آخر تشغيل كامل.

---

# Phase 8B: Notifications, observability, production operations, and CI

## ما تم تنفيذه

- إضافة `Notification` و`DeviceToken` و`CardExpiryNotification` وmigration باسم `20261222141407_Phase8BNotificationsAndDevices`.
- إضافة APIs للإشعارات غير المقروءة/المقروءة والأجهزة، مع حصر البيانات بالمستخدم الحالي ونقل ملكية device token الفريد داخل transaction.
- إنشاء إشعارات ضمن transactions لأحداث تفعيل/إلغاء البطاقة، إتمام/عكس الاسترداد، ودفع التسوية؛ وإضافة job idempotent لتنبيهات انتهاء البطاقات عند 7 و1 يوم، وتنظيف الإشعارات المقروءة حسب مدة الاحتفاظ.
- إضافة `IPushSender` دون FCM، وmetrics مخصصة، وOpenTelemetry قابلًا للتفعيل عبر OTLP، correlation ID في headers وProblem Details، وفحوص liveness/readiness آمنة.
- جعل إعدادات الترحيل والـ seeding في Production معطلة افتراضيًا، والتحقق من الأسرار وSQL Server الآمن عند بدء التشغيل، وإضافة أوامر `--migrate` و`--generate-idempotent-script`.
- صيغة أوامر قاعدة البيانات هي `dotnet MoneyGrowth.Api.dll --migrate` و`dotnet MoneyGrowth.Api.dll --generate-idempotent-script <output-path>`؛ يجب أن يكون الوسيط الأول مطابقًا تمامًا وبحساسية الحالة، ويجب تمرير مسار إخراج عند توليد script.
- إضافة workflow لـ GitHub Actions، وDockerfile متعدد المراحل يعمل كمستخدم غير root، وCompose محلي لـ SQL Server.
- إضافة [ملخص API الموحد](./API_SUMMARY.md)، و[دليل Phase 8B](./PHASE8B.md)، و[مرجع الإعدادات](./CONFIGURATION.md).

## التحقق عند إغلاق Phase 8B

| الفحص | النتيجة |
|---|---:|
| Build مع Treat Warnings as Errors | ناجح؛ 0 تحذيرات و0 أخطاء |
| Unit Tests | 74 من 74 ناجحة |
| Integration Tests | 69 من 69 ناجحة؛ اختبار SQL Server كان gated ولم ينفذ محليًا |
| EF pending-model-changes check | ناجح؛ لا توجد تغييرات نموذج بلا migration |
| توليد idempotent migration script | ناجح؛ أُنشئ ملف SQL مؤقت وتمت إزالته |
| NuGet vulnerability check | لا توجد حزم معرضة للثغرات في المصادر الحالية |
| SQL Server Testcontainers محليًا | لم يُشغّل؛ Docker غير متاح في بيئة التحقق. يتضمنه CI مع `RUN_SQLSERVER_TESTS=true`. |

تشمل الاختبارات المضافة ملكية الإشعارات، الكتابة ضمن transaction، عدم تكرار عتبات انتهاء البطاقة، نقل/تعطيل device tokens، health endpoints، وإعداد Production fail-fast. راجع [Phase 8B](./PHASE8B.md) للقيود التشغيلية والعناصر المؤجلة.

---

# Phase 8A-1: SQL Server concurrency and card expiry

## ما تم تنفيذه

- استبدال early-return في اختبارات SQL Server بـ custom xUnit fact يعرضها كـ SKIPPED مع سبب واضح عند غياب `RUN_SQLSERVER_TESTS=true`.
- إضافة ستة اختبارات SQL Server حقيقية باستخدام Testcontainers ومigrations حقيقية و`WebApplicationFactory<Program>`، تغطي تأكيد الاسترداد المتزامن، idempotency، settlements، activation، reversal، وadjustment مع redemption.
- جعل CI ينفذ اختبارات SQL Server مع `RUN_SQLSERVER_TESTS=true` ويفشل إذا كان عدد الاختبارات المنفذة في TRX صفرًا.
- إضافة `CardExpiryJob` كـ hosted service، بinterval وbatch size قابلين للإعداد، ويستخدم UPDATE شرطي ذري في SQL Server ويكتب إشعارًا واحدًا لكل بطاقة داخل نفس transaction.
- إضافة اختبارات job للبطاقات الماضية فقط، الحالات المستثناة، idempotency، التشغيل المتزامن، وقياسات dashboard.
- إضافة اختبار يثبت رفض redemption لبطاقة منتهية قبل تشغيل job.

## إصلاحات الإنتاج المرتبط بالاختبارات

- جعل activation يستخدم Serializable transaction لمنع تزامن activation لنفس البطاقة من إنشاء duplicate balances/ledger entries.
- تحويل unique-violation في settlement generation إلى 409 نظيف بدل 500.

## التحقق عند إغلاق Phase 8A-1

| الفحص | النتيجة |
|---|---:|
| Build مع Treat Warnings as Errors | ناجح؛ 0 تحذيرات و0 أخطاء |
| Unit Tests | 74 من 74 ناجحة |
| Integration Tests | 72 ناجحة، 7 SKIPPED، 79 إجمالي |
| SQL Server Tests المعرفّة | 7 |
| SQL Server Tests المنفذة محليًا | 0 |
| SQL Server Tests SKIPPED محليًا | 7 |
| Docker محليًا | غير متاح؛ اختبارات SQL Server بقيت SKIPPED |

الأعداد التاريخية للـ phases السابقة تبقى معنونة بمرحلتها. راجع [Phase 8A](./PHASE8A.md) لتفاصيل 8A-1 وسبب الـ gating.
