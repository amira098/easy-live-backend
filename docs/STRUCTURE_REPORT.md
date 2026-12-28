# تقرير استراكشر مشروع MoneyGrowth

## نظرة عامة

مشروع **MoneyGrowth** هو Web API مبني باستخدام **ASP.NET Core .NET 10** لإدارة بطاقات مسبقة الدفع وأرصدة واستحقاقات واستردادات وتسويات مزودي الخدمة. يحتوي كذلك على إدارة المستخدمين والتقارير والإشعارات والبنية التشغيلية.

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

## مراحل التنفيذ الحالية

| المرحلة | الحالة والوظائف |
|---|---|
| Foundation | اكتشاف endpoints، Identity/JWT، authorization، validation، EF Core، logging، health، CORS وrate limiting |
| 1 | الفئات والمزودون والفروع وإسناد الموظفين |
| 2 | عناصر كتالوج المزود والتصفح |
| 3 | مجموعات وخطط البطاقات والاستحقاقات |
| 4 | شراء البطاقات والمحفظة والدفتر والتفعيل والتعديل |
| 5 | QR والاسترداد لدى الكاشير |
| 6 | بوابة المزود والتسويات وعكس الاسترداد |
| 7 | لوحة الإدارة والتقارير وإدارة المستخدمين والتدقيق |
| 8A-1 | تزامن SQL Server وانتهاء البطاقات |
| 8A-2 | تأكيد البريد/reset الاختياريان وفرض تغيير كلمة المرور وأمان الحساب |
| 8B | الإشعارات وسجلات الأجهزة والقياس والصحة وعمليات migration وCI |

### `Auth`

يحتوي على نظام المصادقة وإدارة أمان الحسابات.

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
- تأكيد البريد وإعادة التعيين الاختيارية لكلمة المرور
- فرض تغيير كلمة المرور المؤقتة بعد إعادة تعيين المسؤول
- حدود طلبات مستقلة لعمليات أمان الحساب

Endpoints المتاحة:

| Method | Endpoint | الوصف |
|---|---|---|
| POST | `/api/auth/register` | إنشاء حساب |
| POST | `/api/auth/login` | تسجيل الدخول |
| POST | `/api/auth/refresh` | تجديد الرموز |
| POST | `/api/auth/logout` | إلغاء Refresh Token |
| GET | `/api/auth/me` | استرجاع المستخدم الحالي |

التسجيل وتسجيل الدخول وتحديث/إلغاء refresh token ومسارات البريد المخصصة لذلك
تسمح بالوصول المجهول صراحةً. المسارات الأخرى محمية افتراضيًا.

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
- `IsActive`
- `MustChangePassword`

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

يضم ميزات الكتالوج والمزودين والفروع والموظفين، عناصر الكتالوج، مجموعات وخطط
البطاقات، شراء البطاقات والمحفظة والدفتر، QR والاسترداد، بوابة المزود والتسويات،
ولوحة الإدارة والتقارير والإشعارات.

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
- Health ومسارات Auth التي صُممت للوصول المجهول تستخدم `AllowAnonymous`
- السياسات: `AdminOnly` و`ProviderOnly` و`CashierOnly` و`ProviderOrAdmin`
- مسارات تصفح الكتالوج والخطط تتطلب مصادقة؛ لا تستخدم `.AllowAnonymous()`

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
| `RateLimiting:*` | حدود عامة وAuth وAccountSecurity وCashier وتصدير التقارير |
| `Auth:*` | تأكيد البريد وإعادة تعيين كلمة المرور وقوالب الروابط |
| `Reports:CsvMaxRows` | الحد الأقصى لصفوف تصدير CSV |
| `Database:MigrateOnStartup` | تطبيق migrations عند التشغيل |
| `Database:SeedOnStartup` | إنشاء البيانات الأساسية عند التشغيل |
| `Seed:AdminEmail` | بريد مسؤول bootstrap؛ مطلوب في Production |
| `Seed:AdminPassword` | كلمة مرور مسؤول bootstrap؛ مطلوبة وقوية في Production |

---

## الاختبارات

### Unit Tests

مشروع `MoneyGrowth.UnitTests` يغطي validators وAuth/configuration وtokens وpaging
وحسابات لوحة الإدارة والاسترداد والتسوية وأوامر قاعدة البيانات.

### Integration Tests

مشروع `MoneyGrowth.IntegrationTests` يستخدم:

- `WebApplicationFactory`
- SQLite in-memory
- بيئة `Testing`
- إعدادات JWT وRate Limiting منفصلة للاختبارات

---

## الحزم المستخدمة

تُدار الإصدارات مركزياً في `Directory.Packages.props`. الإصدارات الرئيسية الحالية:
FluentValidation `12.0.0`، EF Core SQL Server وDesign `10.0.0`، Identity
`10.0.16`، JWT Bearer `10.0.0`، Serilog `10.0.0`، Swashbuckle `10.3.1`،
OpenTelemetry `1.22.0`، Test SDK `17.14.1`، xUnit `2.9.3`، SQLite `10.0.16`
وTestcontainers.MsSql `4.17.0`. راجع [package decisions](./package-decisions.md)
للقائمة الدقيقة.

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

### تحديث الحزم

يجب التحقق من نتائج تدقيق NuGet الحالية قبل النشر؛ أرقام الإصدارات وحدها لا تثبت
غياب الثغرات.

### Swagger

يُعرض Swagger UI في Development فقط، ويُضبط bearer authorization scheme في OpenAPI.

### قاعدة البيانات للاختبارات

اختبارات التكامل تستخدم SQLite، وليس SQL Server الحقيقي. هذا لا يكشف دائمًا مشكلات مثل:

- translations خاصة بـ SQL Server
- collations
- concurrency behavior
- row locking
- migrations المعقدة

توجد اختبارات SQL Server gated باستخدام Testcontainers للسلوك الخاص بالمزود،
لكن SQLite لا يثبت وحده سلوك `rowversion` وSQL locking والمigrations.

### Production Readiness

الأشياء التالية غير منفذة أو لا تزال تحتاج مراجعة:

- MFA
- external login providers
- access-token denylist
- API versioning
- production secret management
- deployment pipeline لـ migrations
- مزود دفع خارجي، مزود بريد إنتاجي، وتكامل FCM حقيقي

---

## نتيجة التحقق الفعلي

تم البناء مع warnings-as-errors دون تحذيرات أو أخطاء. اجتازت اختبارات الوحدة
78/78، واجتازت اختبارات التكامل 86/86 غير SQL Server؛ تخطت 10 اختبارات SQL Server
gated لعدم توفر Docker. فحص EF أكد عدم وجود تغييرات نموذج معلقة. التفاصيل في
`FULL_IMPLEMENTATION_REPORT.md`.

---

## التقييم النهائي

المشروع يحتوي على API فعلي متعدد الميزات مع بنية منظمة؛ جاهزية الإنتاج تظل
مرتبطة بتكوين الأسرار ومزود البريد/الدفع والنشر المراقب.

الحالة الحالية:

| الجانب | التقييم |
|---|---|
| هيكل المشروع | قوي ومنظم |
| البناء | ناجح |
| الاختبارات | ناجحة |
| المصادقة | منفذة بشكل جيد |
| الأمان الأساسي | منفذ |
| ميزات الأعمال المالية | بطاقات وأرصدة واسترداد وتسويات؛ لا يوجد مزود دفع خارجي |
| جاهزية الإنتاج | غير مكتملة |
| تحديث الحزم | يُراجع عبر تدقيق NuGet |
| SQL Server integration | اختبارات Testcontainers gated |
