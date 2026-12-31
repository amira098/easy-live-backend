# Flutter Team Handoff — MoneyGrowth

هذا الملف هو العقد العملي لفريقي تطبيق المستخدم وCashier App. المصدر الفعلي:
[OpenAPI](./openapi.json)، ومسارات الاستخدام في [Phase 1](./PHASE1_API.md) إلى
[Phase 7](./PHASE7_API.md)، ومسارات الإشعارات والتشغيل في [Phase 8B](./PHASE8B.md)،
وحسابات الموظفين في [Phase 8C](./PHASE8C_API.md).

تم تصدير [openapi.json](./openapi.json) من التطبيق الحقيقي عبر
`WebApplicationFactory<Program>` و`ISwaggerProvider`؛ المستند هو OpenAPI 3.0.4،
ويتضمن 92 مساراً (110 عمليات) و121 schema.

## 1. Base URL والبيئات

- Development عبر VS Code/launch profile: `http://localhost:5080`، أو HTTPS
  `https://localhost:7080` في profile `https`.
- Docker local: `http://localhost:8080`.
- Production: استخدم domain deployment الحقيقي؛ domain الإنتاج غير موجود في الكود ولذلك هو **TBC**؛ لا يوجد prefix `/api/v1`.
- المسارات تبدأ دائماً بـ `/api/...`.
- أرسل JSON بوسم `Authorization: Bearer <accessToken>` لكل authenticated route.
- حماية التطبيق secure-by-default. لا تفترض أن endpoint اسمه `Public` هو
  anonymous؛ فئات البطاقات، المزودون، العناصر، ومجموعات الخطط تتطلب المصادقة.

Endpoints Health العامة: `GET /health/live` و`GET /health/ready`.

## 2. Authentication flow

1. `POST /api/auth/register` لإنشاء حساب.
2. `POST /api/auth/login` للحصول على زوج tokens.
3. احفظ `AccessToken` مؤقتاً وأرسله في header.
4. عمر `AccessToken` افتراضياً 15 دقيقة.
5. عمر `RefreshToken` افتراضياً 7 أيام.
6. عند اقتراب/انتهاء access token، استدعي
   `POST /api/auth/refresh` بالـ refresh token الحالي.
7. كل refresh يدور الرمز ويعطي refresh token جديداً. الرمز القديم one-time.
8. تقديم refresh token ملغي أو مستخدم مرة أخرى revokes كل refresh sessions للمستخدم.
9. `POST /api/auth/logout` يستدعيه مع refresh token وينهي الرمز المقدم فقط.
10. `GET /api/auth/me` يعيد الهوية والأدوار و`MustChangePassword`.

الـ refresh/logout مقبولان في middleware أثناء وجود
`MustChangePassword=true`؛ المسارات الأخرى تعيد `403` بالكود
`PasswordChangeRequired` باستثناء `/api/auth/me` و`/api/auth/change-password`.

عند تسجيل دخول حساب مؤقت أو مسؤول reset:

```text
Login ناجح
  -> GET /api/auth/me
  -> mustChangePassword == true
  -> افتح شاشة Change Password
  -> POST /api/auth/change-password
  -> استبدل Access/Refresh pair بالـ response
  -> امنع بقية التطبيق حتى نجاح العملية
```

لا تستخدم شاشة كلمة المرور لتعديل `MustChangePassword` من جهاز Flutter؛ اعتمد
الاستجابة من `/api/auth/me` وحالة الـ Problem Details.

## 3. خرائط الشاشات

### تطبيق المستخدم

| الشاشة | Endpoint | ملاحظات |
|---|---|---|
| Splash/Auth restore | `POST /api/auth/refresh` | احفظ refresh في secure storage |
| Login | `POST /api/auth/login` | عرض generic login failure |
| Profile / Password | `GET /api/auth/me`, `POST /api/auth/change-password` | `403 PasswordChangeRequired` |
| Categories | `GET /api/categories` | المصادقة إلزامية |
| Providers by category | `GET /api/categories/{id}/providers?page=&pageSize=` | Paged |
| Provider items | `GET /api/providers/{providerId}/items?type=&search=&page=&pageSize=` | Paged، المصادقة إلزامية |
| Card-plan groups | `GET /api/card-plan-groups?categoryId=&type=` | المصادقة إلزامية |
| Plans/entitlements | `GET /api/card-plan-groups/{id}/plans` | يعيد `CardPlanResponse[]` |
| Purchase | `POST /api/cards/purchase` | ينشئ بطاقة `PendingPayment` |
| My cards | `GET /api/cards/my` | بطاقات وأرصدة داخل كل بطاقة |
| Wallet summary | `GET /api/wallet/summary` | أرصدة goods والخدمات منفصلة ووحدات الخدمة حسب النوع والفئة |
| Wallet ledger | `GET /api/wallet/transactions?cardId=&from=&to=&page=&pageSize=` | Paged |
| Create QR | `POST /api/redemptions/qr` | الرد يحتوي `Token` raw مرة واحدة |
| QR status polling | `GET /api/redemptions/qr/{tokenId}/status` | لا ترسل raw token كـ route |
| Notifications | `GET /api/notifications?page=&pageSize=&unreadOnly=` | Paged |
| Mark notification read | `POST /api/notifications/{id}/read` | Owned notification فقط |
| Mark all read | `POST /api/notifications/read-all` | |
| Unread count | `GET /api/notifications/unread-count` | |
| Register push device | `POST /api/devices` | ضع device token في body |
| Remove push device | `DELETE /api/devices/{token}` | لا تسجله في logs |

لا تستخدم QR raw token في analytics أو crash logs. احفظه مؤقتاً فقط داخل تجربة
الكاشير/المستخدم.

### تطبيق الكاشير

| الشاشة/خطوة | Endpoint | سلوك إلزامي |
|---|---|---|
| Staff gate | تسجيل الدخول ثم JWT بدور `Cashier` | المدير (`Manager`) يحمل أيضاً دور `Cashier`؛ لا يوجد دور JWT باسم `Manager` |
| أول دخول | `GET /api/auth/me` ثم `POST /api/auth/change-password` | الحساب الجديد يأتي بكلمة مرور مؤقتة و`mustChangePassword=true`؛ راجع القسم 2 |
| Scan | `POST /api/provider/redemptions/scan` | validates QR ويعرض client balance |
| Quote | `POST /api/provider/redemptions/quote` | إلزامي قبل كل Confirm؛ dry run لا يكتب خصماً ولا يُحسب محاولة فاشلة |
| Confirm | `POST /api/provider/redemptions/confirm` | فقط بعد نجاح Quote لنفس السلة؛ UUID جديد لكل محاولة Confirm، ونفس `IdempotencyKey` فقط لإعادة الطلب نفسه (القسم 5) |

الكاشير يحتاج إسناداً نشطاً واحداً لفرع واحد.

لا يسجّل الكاشير نفسه: تنشئ الإدارة أو مالك المزود حسابه، ويستلم منهما البريد وكلمة المرور المؤقتة.
إذا عُطّل الموظف يتوقف الاسترداد فوراً: يرجع `401` من كل المسارات ويفشل refresh؛ امسح tokens وارجع
إلى شاشة Login. أما من يملك حساباً شخصياً خارج هذا المزود (عميل مثلاً) فيرجع له `403` من مسارات الاسترداد
وتبقى بقية حسابه تعمل بعد تسجيل دخول جديد.

### إدارة الموظفين (مالك المزود)

| الشاشة/خطوة | Endpoint | ملاحظات |
|---|---|---|
| قائمة الموظفين | `GET /api/provider/staff?branchId=&isActive=&page=&pageSize=` | Paged؛ تشمل المعطّلين ما لم ترسل `isActive` |
| إضافة موظف | `POST /api/provider/branches/{branchId}/staff-accounts` | `fullName`, `email`, `phone` اختياري، `role` = `Cashier` أو `Manager` |
| تعطيل / تفعيل | `POST /api/provider/staff/{id}/disable` و`/enable` | `204`؛ `{id}` هو `id` من القائمة أو `staffId` من الإنشاء، وليس `userId` |
| كلمة مرور جديدة | `POST /api/provider/staff/{id}/reset-password` | أخفِ الزر عندما `canResetPassword=false` |

الإدارة تنشئ الموظف عبر `POST /api/admin/branches/{branchId}/staff-accounts` بنفس الطلب والاستجابة.

`temporaryPassword` يظهر مرة واحدة فقط في استجابة الإنشاء أو reset ولا يمكن استرجاعه. اعرضه مع زر نسخ وتحذير،
ولا تحفظه في التخزين المحلي أو logs أو analytics. إذا ضاع فاستخدم reset-password.

#### المحاولات الفاشلة وقفل QR

- `/confirm` وحده يزيد عداد المحاولات الفاشلة. `/quote` و`/scan` لا يزيدانه أبداً،
  حتى عندما يفشلان.
- يُحسب Confirm محاولة فاشلة إذا رُفضت السلة نفسها: `Card expired`،
  `Insufficient balance`، `Invalid catalog item`، `Inactive catalog item`، أو `403`
  لأن العنصر يتبع مزوداً آخر.
- لا يُحسب: أخطاء validation، وQR غير موجود أو منتهٍ أو مستخدم أو ملغى، و`403` بسبب
  إسناد الكاشير، و`409` و`503` و`429`، وإعادة إرسال `idempotencyKey` لعملية مكتملة أو قيد التنفيذ.
- المحاولة الفاشلة الخامسة ترجع `423` بدلاً من خطئها الأصلي، ويُقفل QR نهائياً.
  بعدها يرجع `423` من scan وquote وconfirm، وتظهر حالة QR للعميل `Cancelled`.
- العداد خاص بكل QR، ويشمل محاولات كل الكاشيرين عليه. QR الجديد يبدأ من صفر.

التسلسل الموصى به للكاشير:

1. Scan.
2. Quote للسلة، دائماً قبل Confirm.
3. إذا فشل Quote فلا ترسل Confirm: اعرض السبب، عدّل السلة، ثم أعد Quote.
4. إذا نجح Quote فأرسل Confirm مرة واحدة بنفس السلة.
5. إذا رُفض Confirm رغم نجاح Quote (تغير الرصيد مثلاً) فارجع إلى الخطوة 2.
6. عند `423` اطلب من العميل إنشاء QR جديد، ولا ترسل الرمز القديم مرة أخرى.

## 4. Problem Details وUI messages

جميع استجابات الخطأ المتوقعة تستخدم RFC 7807:

```json
{
  "type": "about:blank",
  "title": "Conflict",
  "status": 409,
  "detail": "The request conflicts with the current state of the resource.",
  "instance": "/api/example",
  "code": "example_conflict",
  "correlationId": "..."
}
```

`correlationId` و`code` موجودان كـ extensions عند توفرهما. لا تعتمد فقط على
HTTP status؛ اعرض `detail` المختصر أو `code` mapping.

| HTTP | Code إن وجد | Recommended UI message |
|---|---|---|
| 400 | none / validation fields | بيانات غير صالحة؛ اعرض errors حسب field |
| 400 | none — `Invalid password` | كلمة المرور الحالية غير صحيحة أو لا تحقق قواعد Strength |
| 400 | none — `Invalid report query` | تصحيح فلتر التاريخ أو المعرّف أو النوع |
| 400 | none — `QR token expired` | انتهت صلاحية QR؛ اطلب QR جديداً |
| 400 | `CardExpired` — `Card expired` | من Quote وConfirm: بطاقة العميل التي كانت ستغطي السلة منتهية؛ اطلب منه تجديدها أو شراء بطاقة جديدة |
| 400 | none — `Insufficient balance` | الرصيد لا يكفي لهذا السلة |
| 400 | `CardExpired` — `Active card required` | من إنشاء QR: كل بطاقات العميل منتهية؛ اعرض له تجديدها أو شراء بطاقة جديدة |
| 400 | `ActiveCardRequired` — `Active card required` | من إنشاء QR: لا توجد أي بطاقة، أو توجد بطاقة غير مفعّلة (مثل `PendingPayment`)؛ اعرض شراء بطاقة أو انتظار التفعيل |
| 401 | none | سجل الدخول مرة أخرى |
| 401 | none — Invalid refresh token | انتهت الجلسة؛ امسح tokens وارجع للشاشة Login |
| 403 | `PasswordChangeRequired` | يلزم تغيير كلمة المرور قبل المتابعة |
| 403 | `EmailNotConfirmed` | تم إنشاء الحساب لكن البريد يحتاج تأكيداً |
| 403 | `StaffAccountNotManaged` | لا يمكن للمزود إعادة تعيين كلمة مرور هذا الحساب؛ تواصل مع الإدارة |
| 403 | none | ليس لديك صلاحية لهذه العملية |
| 404 | none | العنصر أو المورد غير موجود |
| 409 | `settlement_generation_conflict` | توجد تسوية متداخلة أو تعارضت العملية؛ لا تعد المحاولة تلقائياً |
| 409 | `settlement_update_conflict` | تغيرت حالة التسوية؛ حدّث الصفحة |
| 409 | `redemption_confirmation_conflict` | تعارض حقيقي فقط: المفتاح نفسه أكمل عملية بـ QR مختلف أو سلة مختلفة، أو تعارض مع تحديث آخر. إعادة نفس الطلب بنفس المفتاح ترجع `200` وليس هذا الكود. لا تعد إرسال Confirm تلقائياً؛ امسح QR نفسه لمعرفة الحالة (القسم 5) |
| 409 | `redemption_reversal_conflict` | تعارض عكس الاسترداد؛ حدّث وافحص الحالة |
| 409 | `card_activation_conflict` | تعارض تفعيل البطاقة؛ حدّث البطاقة |
| 409 | `balance_adjustment_conflict` | تعارض تعديل الرصيد؛ حدّث الرصيد |
| 409 | `admin_password_reset_conflict` | تعارضت إعادة تعيين كلمة المرور؛ أعد المحاولة يدوياً |
| 409 | `password_change_conflict` | تعارضت عملية تغيير كلمة المرور؛ حدّث الحالة |
| 409 | `email_confirmation_conflict` | تعارض تأكيد البريد؛ اطلب رابطاً جديداً |
| 409 | `password_reset_conflict` | تعارضت عملية reset؛ اطلب رابطاً جديداً |
| 409 | `device_token_registration_conflict` | تعارض سجل device؛ أعد تسجيل الجهاز مرة بعد التحقق |
| 409 | `EmailAlreadyInUse` | يوجد حساب بهذا البريد؛ استخدم بريداً آخر |
| 409 | `StaffAccountDisabled` | لم يُعطَّل هذا الحساب من جهة المزود؛ تواصل مع الإدارة لتفعيله |
| 409 | `StaffAlreadyAssigned` | الموظف لديه إسناد نشط آخر؛ عطّله أولاً |
| 409 | `staff_account_creation_conflict`, `staff_disable_conflict`, `staff_enable_conflict`, `staff_password_reset_conflict` | تعارض مع تحديث آخر؛ حدّث قائمة الموظفين |
| 409 | none — duplicate account/provider/category | الاسم أو الحساب موجود مسبقاً |
| 409 | none — QR already used/cancelled | QR أصبح مستخدماً أو ملغياً؛ اطلب QR جديداً |
| 423 | none — QR token locked | رمز QR مقفل بعد 5 محاولات Confirm فاشلة؛ اطلب من العميل QR جديداً ولا تستخدم الرمز القديم |
| 429 | `RateLimitExceeded` | أنت ترسل طلبات بسرعة؛ انتظر وأعد المحاولة |
| 429 | none | تجاوزت الحد، ومنه حد إنشاء حسابات الموظفين؛ انتظر مدة `Retry-After` |
| 503 | `*_unavailable` | الخدمة مشغولة مؤقتاً؛ اتبع Retry-After ثم جرب مرة واحدة |
| 500 | none | خطأ غير متوقع؛ اعرض رسالة عامة ولا ترسل بيانات حساسة |

`503` codes المشروحة هي على الأقل:
`settlement_generation_unavailable`,
`settlement_update_unavailable`,
`redemption_confirmation_unavailable`,
`redemption_reversal_unavailable`,
`card_activation_unavailable`,
`balance_adjustment_unavailable`,
`admin_password_reset_unavailable`,
`password_change_unavailable`,
`email_confirmation_unavailable`,
`password_reset_unavailable`,
`device_token_registration_unavailable`,
`staff_account_creation_unavailable`,
`staff_disable_unavailable`,
`staff_enable_unavailable`,
`staff_password_reset_unavailable`.

لا تولّد code جديداً في Flutter. أعد الـ code raw من المشكلة داخل logs دون QR
token أو refresh/access token.

## 5. Retry والسياسات

- `409 Conflict`: اعرض رسالة واضحة وحدّث المورد، ولا تستخدم retry تلقائي.
- `503 Service Unavailable`: اقرأ `Retry-After` بالثواني، انتظر، ثم retry مرة واحدة
  فقط. إذا فشل مجدداً توقف واعرض الوضع المؤقت.
- `423 Locked` من Scan أو Quote أو Confirm: لا retry. QR مقفل نهائياً لهذه الحالة؛ أنشئ QR جديداً من
  العميل.
- قواعد `IdempotencyKey` في Confirm:
  - ولّد UUID عشوائياً جديداً لكل شاشة/محاولة Confirm.
  - أعد استخدام المفتاح فقط لإعادة الطلب نفسه: نفس QR ونفس السلة. عند network uncertainty أعد
    الطلب بنفس المفتاح أولاً، ولا تبدأ عملية جديدة قبل معرفة نتيجته.
  - تغيير السلة أو QR جديد أو عميل جديد يحتاج دائماً مفتاحاً جديداً.
  - لا تشتق المفتاح أبداً من عداد أو من الفرع أو من التاريخ؛ فقد يولّد جهازان المفتاح نفسه لعميلين
    مختلفين.
- إعادة Confirm بنفس `IdempotencyKey` ونفس QR ونفس السلة ترجع النتيجة الأصلية بـ `200`، حتى لو وصلت أثناء
  تنفيذ الطلب الأول: تنتظره ثم ترجع نتيجته، ولا يتكرر الخصم. إذا طال الانتظار (حوالي 15 ثانية) يرجع
  `503 redemption_confirmation_unavailable`؛ اتبع `Retry-After` وأعد المحاولة بنفس المفتاح.
- المفتاح المستخدم في عملية مكتملة يرجع `409 redemption_confirmation_conflict` إذا أُرسل مع QR مختلف أو سلة
  مختلفة، ولا يُخصم شيء.
- إذا رجع Confirm بـ `409 redemption_confirmation_conflict` فلا ترسله مرة أخرى
  تلقائياً. امسح QR نفسه (Scan) أولاً لمعرفة ما حدث:
  - رجع `409` ومعه `The QR token has already been used.`: العملية اكتملت بالفعل؛ لا
    تكررها.
  - نجح Scan: لم يُخصم شيء بهذا الرمز؛ ابدأ من Quote ثم Confirm بـ
    `idempotencyKey` جديد.
  - رجع أن QR منتهٍ أو ملغى: لم يُخصم شيء بهذا الرمز؛ اطلب من العميل QR جديداً
    وابدأ من Scan.
- إنشاء QR ينشّط QR جديداً ويلغي QR نشطاً سابقاً لنفس المستخدم.

## 6. Pagination والتواريخ والأموال والأرصدة

### Pagination

استخدم `PagedResult<T>`:

```json
{
  "items": [],
  "page": 1,
  "pageSize": 20,
  "totalCount": 0,
  "totalPages": 0
}
```

- Default page: `1`.
- Default pageSize: `20`.
- Valid pageSize: `1..100`؛ القيم الأكبر تُحصر إلى `100`.
- اطلب الصفحة التالية عندما `page < totalPages`.
- بعض المسارات غير المرقمة ترجع arrays مباشرة.
- CSV/Admin reports لا تستخدم pagination عند format=csv.

### Date/time

- `DateTimeOffset` وtimestamps القادمة من API هي UTC. JSON يستخدم ISO-8601 offset،
  مثلاً `2026-12-28T11:15:08+00:00`.
- حولها دائماً إلى Africa/Cairo للعرض.
- حقول `DateOnly` مثل range filters تستخدم `yyyy-MM-dd` حسب Cairo.
- لا ترسل datetime بصيغة locale؛ استخدم ISO أو الـ DateOnly string.
- Report Dashboard: `from/to` هما inclusive Cairo dates.

### Money

- اعرض جميع قيم currency بحد أقصى مكانين عشريين: `123.40`.
- JSON يأتي `decimal` رقماً لا كسلسلة؛ افتح parser decimal بدقة ولا تستخدم double
  للحسابات المحاسبية.
- استخدم currency symbol من إعدادات المنتج؛ لا تفترض رمز عملة في الـ API.

### Balance kinds

| Kind | العرض |
|---|---|
| `GoodsCredit` | رصيد قيمة نقدية/سلعية؛ اعرضه كـ currency بعملتين عشريتين |
| `ServiceCredit` | رصيد قيمة خدمة؛ اعرضه كـ currency بعملتين عشريتين |
| `ServiceUnits` | وحدات خدمة؛ اعرضه كوحدات ولا تجمعه مع GoodsCredit أو ServiceCredit |

لا تجمع الأنواع الثلاثة في رقم واحد. كل balance يحتوي `Kind`,
`RemainingAmount`, و`InitialAmount` عند استعمال `UserCardBalanceResponse`.

## 7. أمثلة الطلب والاستجابة

### 7.1 Login

Request:

```http
POST /api/auth/login
Content-Type: application/json
```

```json
{
  "email": "user@example.com",
  "password": "Passw0rdOK"
}
```

Response `200`:

```json
{
  "accessToken": "<jwt>",
  "accessTokenExpiresAt": "2026-12-28T13:15:00+00:00",
  "refreshToken": "<refresh-token>",
  "refreshTokenExpiresAt": "2027-01-04T12:15:00+00:00"
}
```

### 7.2 Refresh

```http
POST /api/auth/refresh
Content-Type: application/json
```

```json
{
  "refreshToken": "<refresh-token>"
}
```

Response `200` بنفس شكل `AuthResponse` وبـ refresh token جديد.

### 7.3 Change password

```http
POST /api/auth/change-password
Authorization: Bearer <accessToken>
Content-Type: application/json
```

```json
{
  "currentPassword": "Passw0rdOK",
  "newPassword": "ChangedP4ss"
}
```

Response `200` يعيد pair tokens جديد ويصفي `MustChangePassword`.

### 7.4 Get categories and providers

```http
GET /api/categories
Authorization: Bearer <accessToken>
```

```json
[
  {
    "id": "11111111-1111-4111-8111-111111111111",
    "name": "Telecom",
    "nameAr": "اتصالات",
    "iconUrl": null,
    "sortOrder": 1,
    "isActive": true,
    "createdAt": "2026-12-28T10:00:00+00:00",
    "updatedAt": null
  }
]
```

```http
GET /api/categories/11111111-1111-4111-8111-111111111111/providers?page=1&pageSize=20
Authorization: Bearer <accessToken>
```

Response `200`:

```json
{
  "items": [
    {
      "id": "22222222-2222-4222-8222-222222222222",
      "name": "Example provider",
      "logoUrl": null,
      "branches": []
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "totalPages": 1
}
```

### 7.5 Provider items

```http
GET /api/providers/22222222-2222-4222-8222-222222222222/items?type=Goods&page=1&pageSize=20
Authorization: Bearer <accessToken>
```

Response `200`:

```json
{
  "items": [
    {
      "id": "33333333-3333-4333-8333-333333333333",
      "providerId": "22222222-2222-4222-8222-222222222222",
      "type": "Goods",
      "name": "Mobile package",
      "description": "Example item",
      "imageUrl": null,
      "price": 20.00,
      "unit": null,
      "serviceCode": null,
      "isActive": true,
      "createdAt": "2026-12-28T10:00:00+00:00",
      "updatedAt": null
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "totalPages": 1
}
```

### 7.6 Card plans

```http
GET /api/card-plan-groups/44444444-4444-4444-8444-444444444444/plans
Authorization: Bearer <accessToken>
```

Response `200`:

```json
[
  {
    "id": "55555555-5555-4555-8555-555555555555",
    "cardPlanGroupId": "44444444-4444-4444-8444-444444444444",
    "name": "Starter plan",
    "price": 100.00,
    "validityDays": 30,
    "isActive": true,
    "sortOrder": 1,
    "createdAt": "2026-12-28T10:00:00+00:00",
    "updatedAt": null,
    "entitlements": [
      {
        "id": "66666666-6666-4666-8666-666666666666",
        "kind": "GoodsCredit",
        "amount": 80.00,
        "categoryId": null,
        "serviceCode": null,
        "createdAt": "2026-12-28T10:00:00+00:00",
        "updatedAt": null
      }
    ]
  }
]
```

### 7.7 Purchase card

```http
POST /api/cards/purchase
Authorization: Bearer <accessToken>
Content-Type: application/json
```

```json
{
  "cardPlanId": "55555555-5555-4555-8555-555555555555"
}
```

Response `201`:

```json
{
  "id": "77777777-7777-4777-8777-777777777777",
  "userId": "88888888-8888-4888-8888-888888888888",
  "cardPlanId": "55555555-5555-4555-8555-555555555555",
  "cardPlanGroupId": "44444444-4444-4444-8444-444444444444",
  "purchasedAt": "2026-12-28T10:30:00+00:00",
  "activatedAt": null,
  "expiresAt": null,
  "status": "PendingPayment",
  "pricePaid": 100.00,
  "planName": "Starter plan",
  "groupName": "Example group",
  "groupType": "Group",
  "categoryId": null,
  "balances": []
}
```

لا تعرض البطاقة كـ usable حتى تنتهي حالتها إلى `Active` ويكون لها balances.

### 7.8 My cards and wallet ledger

```http
GET /api/cards/my
Authorization: Bearer <accessToken>
```

```json
[
  {
    "id": "77777777-7777-4777-8777-777777777777",
    "status": "Active",
    "activatedAt": "2026-12-28T10:35:00+00:00",
    "expiresAt": "2027-01-27T10:35:00+00:00",
    "balances": [
      {
        "id": "99999999-9999-4999-8999-999999999999",
        "kind": "GoodsCredit",
        "remainingAmount": 80.00,
        "initialAmount": 80.00,
        "categoryId": null,
        "serviceCode": null
      }
    ]
  }
]
```

```http
GET /api/wallet/summary
Authorization: Bearer <accessToken>
```

Response `200` separates money from service-unit quantities:

```json
{
  "goodsBalance": 80.00,
  "goodsNextExpiry": "2027-01-27T10:35:00+00:00",
  "goodsCardBreakdown": [
    {
      "cardId": "77777777-7777-4777-8777-777777777777",
      "planName": "Example plan",
      "groupType": "Group",
      "expiresAt": "2027-01-27T10:35:00+00:00",
      "remainingAmount": 80.00
    }
  ],
  "serviceBalance": 25.00,
  "serviceNextExpiry": "2027-01-27T10:35:00+00:00",
  "serviceCardBreakdown": [
    {
      "cardId": "77777777-7777-4777-8777-777777777777",
      "planName": "Example plan",
      "groupType": "Group",
      "expiresAt": "2027-01-27T10:35:00+00:00",
      "remainingAmount": 25.00
    }
  ],
  "serviceUnits": [
    {
      "categoryId": null,
      "serviceCode": "WASH",
      "units": 2.00,
      "nextExpiry": "2027-01-27T10:35:00+00:00",
      "cardBreakdown": [
        {
          "cardId": "77777777-7777-4777-8777-777777777777",
          "planName": "Example plan",
          "groupType": "Group",
          "expiresAt": "2027-01-27T10:35:00+00:00",
          "remainingAmount": 2.00
        }
      ]
    }
  ]
}
```

```http
GET /api/wallet/transactions?cardId=77777777-7777-4777-8777-777777777777&page=1&pageSize=20
Authorization: Bearer <accessToken>
```

Response `200` من نوع `PagedResult<LedgerEntryResponse>`، الأحدث أولاً:

```json
{
  "items": [
    {
      "id": "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
      "userCardBalanceId": "99999999-9999-4999-8999-999999999999",
      "type": "Purchase",
      "amount": 80.00,
      "balanceAfter": 80.00,
      "referenceType": "UserCard",
      "referenceId": "77777777-7777-4777-8777-777777777777",
      "idempotencyKey": "purchase:77777777777777777777777777777777:000",
      "note": "Initial entitlement at card activation.",
      "createdAt": "2026-12-28T10:35:00+00:00"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "totalPages": 1
}
```

### 7.9 Create/status QR

```http
POST /api/redemptions/qr
Authorization: Bearer <accessToken>
```

Response `201`:

```json
{
  "tokenId": "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
  "token": "<raw-qr-token>",
  "expiresAt": "2026-12-28T10:45:00+00:00"
}
```

لا تخزن `token` في shared preferences/database. للاختبار أو polling استخدم
`tokenId`:

```http
GET /api/redemptions/qr/bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb/status
Authorization: Bearer <accessToken>
```

```json
{
  "status": "Active"
}
```

قيم status الممكنة مأخوذة من enum: `Active`, `Used`, `Cancelled`, `Expired`.

### 7.10 Cashier scan, quote, confirm

Scan request:

```json
{
  "token": "<raw-qr-token>"
}
```

Scan response:

```json
{
  "tokenId": "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
  "customerDisplayName": "Customer",
  "balances": [
    {
      "balanceId": "99999999-9999-4999-8999-999999999999",
      "cardId": "77777777-7777-4777-8777-777777777777",
      "kind": "GoodsCredit",
      "categoryId": null,
      "serviceCode": null,
      "remainingAmount": 80.00,
      "cardExpiresAt": "2027-01-27T10:35:00+00:00"
    }
  ]
}
```

Quote and confirm body:

```json
{
  "token": "<raw-qr-token>",
  "items": [
    {
      "catalogItemId": "33333333-3333-4333-8333-333333333333",
      "quantity": 1
    }
  ]
}
```

Confirm يمتلك أيضاً `idempotencyKey`:

```json
{
  "token": "<raw-qr-token>",
  "items": [
    {
      "catalogItemId": "33333333-3333-4333-8333-333333333333",
      "quantity": 1
    }
  ],
  "idempotencyKey": "3f2b8c1e-7a4d-4e9b-9c65-1d0e8f7a6b52"
}
```

Quote response `200`:

```json
{
  "totalAmount": 20.00,
  "lines": [
    {
      "catalogItemId": "33333333-3333-4333-8333-333333333333",
      "itemName": "Mobile package",
      "type": "Goods",
      "quantity": 1,
      "unitPrice": 20.00,
      "lineTotal": 20.00,
      "allocations": [
        {
          "balanceId": "99999999-9999-4999-8999-999999999999",
          "kind": "GoodsCredit",
          "amountOrUnitsDeducted": 20.00
        }
      ]
    }
  ]
}
```

Confirm response `200`:

```json
{
  "id": "cccccccc-cccc-4ccc-8ccc-cccccccccccc",
  "userId": "88888888-8888-4888-8888-888888888888",
  "branchId": "dddddddd-dddd-4ddd-8ddd-dddddddddddd",
  "providerId": "22222222-2222-4222-8222-222222222222",
  "totalAmount": 20.00,
  "status": "Completed",
  "idempotencyKey": "3f2b8c1e-7a4d-4e9b-9c65-1d0e8f7a6b52",
  "createdAt": "2026-12-28T10:40:00+00:00",
  "lines": []
}
```

في جميع retries، أرسل نفس `token`, `items`, و`idempotencyKey`. إذا تغيّر أي من `token` أو `items` فولّد UUID جديداً.
