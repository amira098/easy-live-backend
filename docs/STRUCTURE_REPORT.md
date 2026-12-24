# تقرير استراكشر مشروع MoneyGrowth

## نظرة عامة

مشروع **MoneyGrowth** هو Web API مبني باستخدام **ASP.NET Core .NET 10**. المشروع حاليًا قالب Starter يحتوي على البنية التحتية للمصادقة والأمان وقاعدة البيانات والاختبارات، ولم تتم إضافة ميزات أعمال مالية حقيقية بعد.

المشروع يحتوي على:

- مشروع API واحد في `src/MoneyGrowth.Api`
- مشروع Unit Tests
- مشروع Integration Tests
- إدارة مركزية لإصدارات حزم NuGet
- إعدادات للنشر والتطوير والاختبارات

---

## خريطة المشروع

```text
MoneyGrowth/
├── src/
│   └── MoneyGrowth.Api/
│       ├── Auth/
│       ├── Common/
│       ├── Domain/
│       ├── Features/
│       ├── Persistence/
│       ├── Properties/
│       └── Program.cs
├── tests/
│   ├── MoneyGrowth.UnitTests/
│   └── MoneyGrowth.IntegrationTests/
├── docs/
├── Directory.Build.props
├── Directory.Packages.props
├── MoneyGrowth.slnx
└── README.md
```

---

## المشروع الرئيسي

المشروع الرئيسي هو `MoneyGrowth.Api` ويعمل كـ ASP.NET Core Minimal API.

ملف `Program.cs` مسؤول عن:

- إنشاء الـ application builder
- إعداد Serilog
- إضافة FluentValidation
- تسجيل Endpoint implementations
- إعداد CORS وRate Limiting
- إضافة Health Checks
- إعداد EF Core وSQL Server
- إعداد المصادقة والتفويض
- إعداد Swagger
- إعداد Exception Handling
- تشغيل database migration وseeding عند تفعيلها
- تشغيل الـ middleware pipeline

بيئة التشغيل الرئيسية تستخدم SQL Server، بينما Integration Tests تستخدم SQLite في-memory.

---

## تفاصيل المجلدات

### `Auth`

يحتوي على نظام المصادقة الكامل نسبيًا.

المكونات الرئيسية:

- تسجيل المستخدم
- تسجيل الدخول
- توليد JWT Access Tokens
- توليد وتدوير Refresh Tokens
- تسجيل الخروج
- استرجاع بيانات المستخدم الحالي
- إضافة أدوار المستخدم
- التحقق من صلاحية الحساب
- قفل الحساب بعد محاولات الدخول الفاشلة

Endpoints المتاحة:

| Method | Endpoint | الوصف |
|---|---|---|
| POST | `/api/auth/register` | إنشاء حساب |
| POST | `/api/auth/login` | تسجيل الدخول |
| POST | `/api/auth/refresh` | تجديد الرموز |
| POST | `/api/auth/logout` | إلغاء Refresh Token |
| GET | `/api/auth/me` | استرجاع المستخدم الحالي |

جميع Endpoints محمية افتراضيًا ما لم يتم السماح لها بـ `AllowAnonymous`.

---

### `Common`

يحتوي على البنية التحتية المشتركة.

#### Endpoints

- Interface موحد لجميع endpoints
- تسجيل Endpoints تلقائيًا باستخدام Assembly Reflection
- لا يلزم تعديل `Program.cs` عند إضافة feature جديدة بشكل طبيعي

#### Validation

- FluentValidation
- Endpoint Filter موحد لطلبات الـ API
- إعادة رسائل خطأ الحقول بشكل منظم

#### Errors

- Exception handler موحد
- استخدام RFC 7807 Problem Details
- إخفاء تفاصيل الأخطاء الداخلية خارج بيئة Development
- دعم Conflict وUnauthorized وBad Request وInternal Server Error

#### Middleware

- Correlation ID لكل request
- Security headers
- HSTS وHTTPS redirection خارج بيئات الاختبار

#### Security

- CORS قائم على إعدادات التطبيق
- Global rate limiting
- Authentication-specific rate limiting

#### Pagination

- نموذج موحد للنتائج المرقمة
- حساب `Skip` و`Take`
- دعم EF Core pagination

---

### `Domain`

الكائنات الأساسية حاليًا:

#### `BaseEntity`

خصائص مشتركة:

- `Id` من نوع GUID v7
- `CreatedAt`
- `UpdatedAt`

تتم تعبئة بيانات التدقيق تلقائيًا بواسطة `AuditSaveChangesInterceptor`.

#### `AppUser`

يرث من ASP.NET Identity `IdentityUser<Guid>` ويحتوي أيضًا على:

- `DisplayName`

#### `RefreshToken`

يسجل Refresh Tokens الصادرة من الخادم.

- التخزين يشمل SHA-256 للرمز فقط وليس الرمز نفسه
- تاريخ الانتهاء
- تاريخ الإلغاء
- معرف الـ Refresh Token الذي حل محل الرمز القديم

---

### `Persistence`

مسؤول عن EF Core وقاعدة البيانات.

المكونات:

- `AppDbContext`
- EF Configurations
- Audit interceptor
- Database seeding
- Migration setup
- SQL Server provider
- SQLite provider للاختبارات

يتم دعم ما يلي:

- `Database:MigrateOnStartup`
- `Database:SeedOnStartup`
- إنشاء دور `Admin`
- إنشاء دور `User`
- إنشاء مستخدم مسؤول اختياريًا

يُفضل تشغيل migrations في pipeline الإنتاج، وليس الاعتماد على تشغيلها عند startup في بيئة متعددة Instances.

---

### `Features`

المجلد مخصص لإضافة ميزات الأعمال المستقبلية.

حاليًا لا توجد Features تنفيذية مالية أو تجارية داخل المجلد، مثل:

- المحافظ
- الحسابات المالية
- المعاملات
- الفئات
- الميزانيات
- الأهداف
- التقارير

---

## المصادقة والأمان

### Access Tokens

- JWT بتوقيع HS256
- مدة صلاحية افتراضية: 15 دقيقة
- Claims:
  - `sub`
  - `jti`
  - `email`
  - `role`

### Refresh Tokens

- طول الرموز: 64 bytes عشوائيًا
- تخزين Hash فقط
- مدة صلاحية افتراضية: 7 أيام
- دعم Single-use rotation
- عند إعادة استخدام رمز ملغي يتم إلغاء كل Refresh Tokens الخاصة بالمستخدم

### سياسة المصادقة

- `FallbackPolicy` يتطلب مستخدمًا مصادقًا
- Health وAuth endpoints تستخدم `AllowAnonymous`
- متاح سياسة `AdminOnly`

### إعدادات JWT

يجب توفير قيم قوية وآمنة:

- `Jwt:Key`
- `Jwt:Issuer`
- `Jwt:Audience`
- `Jwt:AccessTokenMinutes`
- `Jwt:RefreshTokenDays`

لا يجب حفظ `Jwt:Key` أو كلمات مرور قاعدة البيانات في مصدر Git.

---

## تكوين التطبيق

الإعدادات الرئيسية في `appsettings.json` وبيئات التشغيل:

| الإعداد | الوظيفة |
|---|---|
| `ConnectionStrings:DefaultConnection` | SQL Server connection |
| `Jwt:Key` | مفتاح توقيع JWT |
| `Jwt:Issuer` | جهة إصدار التوكن |
| `Jwt:Audience` | الجمهور المستهدف للتوكن |
| `Jwt:AccessTokenMinutes` | مدة Access Token |
| `Jwt:RefreshTokenDays` | مدة Refresh Token |
| `Cors:AllowedOrigins` | نطاقات الواجهة المسموح بها |
| `RateLimiting:*` | حدود الطلبات |
| `Database:MigrateOnStartup` | تطبيق migrations عند التشغيل |
| `Database:SeedOnStartup` | إنشاء البيانات الأساسية عند التشغيل |
| `Seed:AdminEmail` | حساب المسؤول الاختياري |
| `Seed:AdminPassword` | كلمة مرور المسؤول |

---

## الاختبارات

### Unit Tests

مشروع `MoneyGrowth.UnitTests` ويغطي حاليًا:

- Auth validators
- Token service
- Paging

### Integration Tests

مشروع `MoneyGrowth.IntegrationTests` يستخدم:

- `WebApplicationFactory`
- SQLite in-memory
- بيئة `Testing`
- إعدادات JWT وRate Limiting منفصلة للاختبارات

---

## الحزم المستخدمة

الحزم التشغيلية الرئيسية:

- FluentValidation
- FluentValidation.DependencyInjectionExtensions
- Entity Framework Core SQL Server
- ASP.NET Core Identity Entity Framework Core
- JWT Bearer Authentication
- Serilog.AspNetCore
- Swashbuckle.AspNetCore

الحزم الاختبارية:

- Microsoft.NET.Test.Sdk
- xUnit
- xUnit.runner.visualstudio
- ASP.NET Core MVC Testing
- Entity Framework Core SQLite

إدارة الإصدارات تتم مركزيًا عبر `Directory.Packages.props`.

---

## الجودة والنقاط الإيجابية

- فصل واضح للمكونات
- استخدام Minimal APIs
- تسجيل Endpoints آليًا
- Secure-by-default authorization
- Error handling موحد
- Validation موحد
- التحقق من خيارات JWT عند startup
- بيانات التدقيق آلية
- دعم اختبار قابلية تشغيل المصادقة
- إعدادات حزم مركزية
- Nullable reference types مفعّلة
- .NET analyzers مفعّلة

---

## مخاطر ونواقص

### ثغرات الحزم

أظهر build حاليًا تحذيرات ثغرات للأحزمة المباشرة وغير المباشرة، من بينها:

- `Microsoft.AspNetCore.Identity.EntityFrameworkCore`
- `Microsoft.Extensions.Identity.Core`
- `Microsoft.OpenApi`
- `System.Security.Cryptography.Pkcs`
- `SQLitePCLRaw.lib.e_sqlite3`

يجب تحديث الحزم وإعادة التشغيل والاختبار قبل استخدام المشروع في الإنتاج.

### Swagger

زر `Authorize` غير مضبوط حاليًا، ولذلك يتطلب اختبار الـ JWT مكننة خارج Swagger أو عبر HTTP requests file.

### قاعدة البيانات للاختبارات

اختبارات التكامل تستخدم SQLite، وليس SQL Server الحقيقي. هذا لا يكشف دائمًا مشكلات مثل:

- translations خاصة بـ SQL Server
- collations
- concurrency behavior
- row locking
- migrations المعقدة

من الأفضل إضافة اختبارات SQL Server باستخدام Testcontainers عند استقرار Features التي تعتمد على سلوك SQL Server.

### Production Readiness

الأشياء التالية غير منفذة أو لا تزال تحتاج مراجعة:

- email confirmation
- password reset
- MFA
- external login providers
- refresh-token cleanup job
- access-token denylist
- device/session management
- forwarded headers
- open telemetry
- API versioning
- production secret management
- deployment pipeline لـ migrations
- ميزات أعمال مالية حقيقية

---

## نتيجة التحقق الفعلي

تم التحقق من المشروع باستخدام SDK إصدار `10.0.405`.

- البناء: نجح
- Unit tests: 25 نجح، 0 فشل
- Integration tests: 11 نجح، 0 فشل
- إجمالي الاختبارات الناجحة: 36
- تحذيرات البناء: 34 تحذيرًا
- أخطاء البناء: 0

---

## التقييم النهائي

المشروع يمتلك **بنية starter قوية ومنظمة** ويمكن استخدامه كأساس لتطبيق جديد.

الحالة الحالية:

| الجانب | التقييم |
|---|---|
| هيكل المشروع | قوي ومنظم |
| البناء | ناجح |
| الاختبارات | ناجحة |
| المصادقة | منفذة بشكل جيد |
| الأمان الأساسي | منفذ |
| ميزات الأعمال المالية | غير موجودة بعد |
| جاهزية الإنتاج | غير مكتملة |
| تحديث الحزم | مطلوب |
| SQL Server integration | يحتاج اختبارات موثوقة |
