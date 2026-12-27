using DataLayer.Context;
using FluentAssertions;
using OnlineStore.Tests.Shared.SqlServer;

namespace OnlineStore.Tests.Migrations;

/// <summary>
/// Phase 9 (R25) — تست واقعی مایگریشن‌ها روی SQL Server.
///
/// چرا این پروژه لازم بود: تمام تست‌های یکپارچه از <c>EnsureCreated</c> استفاده می‌کنند،
/// یعنی **هیچ‌کدام مایگریشن را اجرا نمی‌کنند**. سه باگ تاریخ‌دار پروژه (نبود backfill
/// در فاز ۸) از همین شکاف بیرون آمده بودند.
///
/// این تست‌ها از اسکیمای قبلی شروع می‌کنند، داده می‌کارند، مایگریشن را اعمال می‌کنند،
/// داده را می‌سنجند، سپس rollback می‌زنند و دوباره می‌سنجند.
/// </summary>
[Trait("Category", "Migration")]
public class MigrationTests : IClassFixture<SqlServerContainerFixture>
{
    private readonly SqlServerContainerFixture _server;

    public MigrationTests(SqlServerContainerFixture server) => _server = server;

    // ==================== Phase 2 ====================

    [Fact]
    public async Task Phase2_OwnershipFoundation_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261021063020_Phase2_OwnershipFoundation");

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Seller'"))
            .Should().Be(1, "فاز ۲ جدول فروشنده را می‌سازد");

        await db.MigrateToAsync("20261021060949_Phase1_RbacFoundation");

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Seller'"))
            .Should().Be(0, "rollback باید جدول را بردارد");
    }

    // ==================== Phase 6 ====================

    [Fact]
    public async Task Phase6_VariantsAndAttributes_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261021075900_Phase6_VariantsAndAttributes");

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'ProductVariant'"))
            .Should().Be(1);

        await db.MigrateToAsync("20261021072625_Phase5_ReviewsAndMedia");

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'ProductVariant'"))
            .Should().Be(0);
    }

    // ==================== Phase 8 — backfill وضعیت ====================

    [Fact]
    public async Task Phase8_BackfillsPaymentStateFromLegacyStatus()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        // اسکیمای «قبل از فاز ۸»: فقط Status وجود دارد.
        await db.MigrateToAsync("20261021075900_Phase6_VariantsAndAttributes");

        await db.ExecuteAsync(SeedInvoiceWithPaymentsSql(
            (0, "LEGACY-PENDING"),
            (1, "LEGACY-COMPLETED"),
            (2, "LEGACY-FAILED"),
            (3, "LEGACY-REFUNDED")));

        await db.MigrateToAsync("20261021083534_Phase8_PaymentAndDeliveredAt");

        // نگاشت باید Status → State باشد، نه پیش‌فرض 0.
        (await db.ScalarAsync<int>("SELECT [State] FROM [Payment] WHERE [TransactionId] = 'LEGACY-COMPLETED'"))
            .Should().Be(2, "Completed باید Succeeded شود");

        (await db.ScalarAsync<int>("SELECT [State] FROM [Payment] WHERE [TransactionId] = 'LEGACY-FAILED'"))
            .Should().Be(3);

        (await db.ScalarAsync<int>("SELECT [State] FROM [Payment] WHERE [TransactionId] = 'LEGACY-REFUNDED'"))
            .Should().Be(5);

        (await db.ScalarAsync<int>("SELECT [State] FROM [Payment] WHERE [TransactionId] = 'LEGACY-PENDING'"))
            .Should().Be(1);
    }

    [Fact]
    public async Task Phase8_BackfillsPaymentOrderIdFromInvoice()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261021075900_Phase6_VariantsAndAttributes");
        await db.ExecuteAsync(SeedInvoiceWithPaymentsSql((1, "LEGACY-ORDER")));

        await db.MigrateToAsync("20261021083534_Phase8_PaymentAndDeliveredAt");

        var orderId = await db.ScalarAsync<int>("SELECT TOP 1 [OrderId] FROM [Order]");

        (await db.ScalarAsync<int>("SELECT [OrderId] FROM [Payment] WHERE [TransactionId] = 'LEGACY-ORDER'"))
            .Should().Be(orderId, "OrderId باید از Invoice پر شود، وگرنه گزارش مالی بی‌سفارش است");
    }

    [Fact]
    public async Task Phase8_BackfillsLastStateChangedTimestamp()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261021075900_Phase6_VariantsAndAttributes");
        await db.ExecuteAsync(SeedInvoiceWithPaymentsSql((1, "LEGACY-TIME")));

        await db.MigrateToAsync("20261021083534_Phase8_PaymentAndDeliveredAt");

        // مقدار پیش‌فرض DateTime.MinValue یعنی پرداخت «هزاران سال پیش» تغییر کرده
        // و job رهاشده‌ها فوراً آن را می‌بندد.
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [TransactionId] = 'LEGACY-TIME' AND [LastStateChangedAtUtc] > '2000-01-01'"))
            .Should().Be(1);
    }

    // ==================== Phase 9 — حذف Status ====================

    [Fact]
    public async Task Phase9_DropStatus_RollbackRestoresMeaning()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        // ابتدا روی اسکیمای فاز ۸ (که هنوز Status دارد) داده می‌کاریم،
        // بعد مایگریشن حذف Status را اعمال می‌کنیم.
        await db.MigrateToAsync("20261021083534_Phase8_PaymentAndDeliveredAt");
        await db.ExecuteAsync(SeedInvoiceWithPaymentsSql((1, "P9-ROLLBACK")));

        await db.MigrateAllAsync();

        // در اسکیمای فعلی، State منبع حقیقت است.
        await db.ExecuteAsync("UPDATE [Payment] SET [State] = 2 WHERE [TransactionId] = 'P9-ROLLBACK'");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE name = 'Status' AND object_id = OBJECT_ID('Payment')"))
            .Should().Be(0, "R39: Status باید حذف شده باشد");

        await db.MigrateToAsync("20261021083534_Phase8_PaymentAndDeliveredAt");

        (await db.ScalarAsync<int>("SELECT [Status] FROM [Payment] WHERE [TransactionId] = 'P9-ROLLBACK'"))
            .Should().Be(1, "Succeeded باید به Completed برگردد، نه پیش‌فرض 0");
    }

    // ==================== Phase 9 — کش امتیاز ====================

    [Fact]
    public async Task Phase9_RatingCache_BackfillsApprovedSellerReviews()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261021083534_Phase8_PaymentAndDeliveredAt");

        // ایندکس یکتا روی (SellerId, CustomerId) است، پس هر نظر کاربر خودش را دارد.
        await db.ExecuteAsync(@"
INSERT INTO [User] ([FirstName],[LastName],[PasswordHash],[UserType],[IsActive],[PhoneNumber],[SecurityStamp],[FailedLoginAttempts],[CreatedOn],[ModifiedOn])
VALUES ('R','S','h',1,1,'09120000071','s',0,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @sellerUser INT = SCOPE_IDENTITY();

INSERT INTO [Seller] ([UserId],[StoreName],[Status],[IsActive],[CreatedOn],[ModifiedOn])
VALUES (@sellerUser,'RatingShop',1,1,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @s INT = SCOPE_IDENTITY();

DECLARE @cust TABLE (Id INT);
DECLARE @n INT = 1;
WHILE @n <= 3
BEGIN
    INSERT INTO [User] ([FirstName],[LastName],[PasswordHash],[UserType],[IsActive],[PhoneNumber],[SecurityStamp],[FailedLoginAttempts],[CreatedOn],[ModifiedOn])
    VALUES ('C','R','h',0,1,'0913000000' + CAST(@n AS varchar(1)),'s',0,SYSUTCDATETIME(),SYSUTCDATETIME());
    DECLARE @cu INT = SCOPE_IDENTITY();

    INSERT INTO [Customer] ([Points],[LoyaltyLevel],[TotalSpent],[OrderCount],[IsBlocked],[FailedLoginAttempts],[UserId],[CreatedOn],[ModifiedOn])
    VALUES (0,0,0,0,0,0,@cu,SYSUTCDATETIME(),SYSUTCDATETIME());
    DECLARE @cr INT = SCOPE_IDENTITY();

    INSERT INTO @cust (Id) VALUES (@cr);
    SET @n = @n + 1;
END

INSERT INTO [SellerReview] ([SellerId],[CustomerId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
SELECT @s, Id, 5, 'a', 1, SYSUTCDATETIME(), SYSUTCDATETIME() FROM @cust WHERE Id = (SELECT MIN(Id) FROM @cust);

INSERT INTO [SellerReview] ([SellerId],[CustomerId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
SELECT @s, Id, 3, 'b', 1, SYSUTCDATETIME(), SYSUTCDATETIME() FROM @cust WHERE Id = (SELECT MAX(Id) FROM @cust WHERE Id < (SELECT MAX(Id) FROM @cust));

INSERT INTO [SellerReview] ([SellerId],[CustomerId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
SELECT @s, Id, 1, 'c', 0, SYSUTCDATETIME(), SYSUTCDATETIME() FROM @cust WHERE Id = (SELECT MAX(Id) FROM @cust);
");

        await db.MigrateAllAsync();

        var count = await db.ScalarAsync<int>("SELECT [ReviewCount] FROM [Seller] WHERE [StoreName] = 'RatingShop'");
        var avg = await db.ScalarAsync<decimal>("SELECT [AverageRating] FROM [Seller] WHERE [StoreName] = 'RatingShop'");

        count.Should().Be(2, "نظر تأییدنشده نباید شمرده شود");
        avg.Should().Be(4m, "میانگین ۵ و ۳ برابر ۴ است");
    }

    [Fact]
    public async Task Phase9_RatingCache_ProductColumnsExistAndDefaultToZero()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateAllAsync();

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE name IN ('AverageRating','ReviewCount') AND object_id = OBJECT_ID('Product')"))
            .Should().Be(2);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE name IN ('AverageRating','ReviewCount') AND object_id = OBJECT_ID('Seller')"))
            .Should().Be(2);
    }

    // ==================== Batch 41 / 42 ====================

    private const string Phase14Migration = "20261103131218_Phase14_M713_ProductionDefensibility";
    private const string Batch41Migration = "20261114051734_Phase15_Batch41_RefundWorkflow";
    private const string Batch42Migration = "20261114054648_Phase15_Batch42_PaymentReview";

    [Fact]
    public async Task Batch41_RefundWorkflow_BackfillsRefundedAndVerifyStarted_AndRollbackMapsRefundPendingToSucceeded()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(Phase14Migration);

        // State: 1 = Pending، 2 = Succeeded، 5 = Refunded، 6 = RefundPending (فقط از Batch 41).
        await db.ExecuteAsync(SeedPaymentsSql(
            ("B41-REFUNDED", 5, "2026-11-02T08:30:00"),
            ("B41-PENDING-AUDITED", 1, "2026-11-01T09:00:00"),
            ("B41-PENDING-PLAIN", 1, "2026-11-01T09:00:00"),
            ("B41-SUCCEEDED", 2, "2026-11-01T09:00:00")));

        // دو رکورد «تأیید آغاز شد» با زمان‌های متفاوت؛ دیرتری عمداً اول درج می‌شود تا MIN سنجیده شود نه ترتیب درج.
        await db.ExecuteAsync(
            AuditSql("B41-PENDING-AUDITED", "Payment.VerificationStarted", "2026-11-01T10:05:00", "second") +
            AuditSql("B41-PENDING-AUDITED", "Payment.VerificationStarted", "2026-11-01T10:00:00", "first") +
            // پرداخت Succeeded هم رکورد دارد؛ back-fill فقط State = 1 را پر می‌کند.
            AuditSql("B41-SUCCEEDED", "Payment.VerificationStarted", "2026-11-01T09:30:00", "verified"));

        await db.MigrateToAsync(Batch41Migration);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [TransactionId] = 'B41-REFUNDED' " +
            "AND [RefundedAtUtc] = [LastStateChangedAtUtc]"))
            .Should().Be(1, "Refunded موجود: لحظهٔ برگشت = آخرین تغییر وضعیت");
        (await db.ScalarAsync<DateTime>(
            "SELECT [RefundedAtUtc] FROM [Payment] WHERE [TransactionId] = 'B41-REFUNDED'"))
            .Should().Be(new DateTime(2026, 11, 2, 8, 30, 0));

        (await db.ScalarAsync<DateTime>(
            "SELECT [VerifyStartedAtUtc] FROM [Payment] WHERE [TransactionId] = 'B41-PENDING-AUDITED'"))
            .Should().Be(new DateTime(2026, 11, 1, 10, 0, 0), "اولین رکورد Payment.VerificationStarted");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [TransactionId] IN ('B41-PENDING-PLAIN','B41-SUCCEEDED','B41-REFUNDED') " +
            "AND [VerifyStartedAtUtc] IS NULL"))
            .Should().Be(3, "بدون رکورد ممیزی یا غیر Pending → NULL");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [TransactionId] <> 'B41-REFUNDED' AND [RefundedAtUtc] IS NULL"))
            .Should().Be(3, "فقط پرداخت Refunded لحظهٔ برگشت می‌گیرد");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [RefundReason] IS NOT NULL OR [RefundReference] IS NOT NULL " +
            "OR [RefundRequestedAtUtc] IS NOT NULL"))
            .Should().Be(0);

        // RefundPending فقط در کد جدید وجود دارد.
        await db.ExecuteAsync("UPDATE [Payment] SET [State] = 6 WHERE [TransactionId] = 'B41-SUCCEEDED'");

        await db.MigrateToAsync(Phase14Migration);

        (await db.ScalarAsync<int>("SELECT [State] FROM [Payment] WHERE [TransactionId] = 'B41-SUCCEEDED'"))
            .Should().Be(2, "RefundPending در Down به Succeeded برمی‌گردد (پول هنوز برنگشته)، نه Refunded");
        (await db.ScalarAsync<int>("SELECT [State] FROM [Payment] WHERE [TransactionId] = 'B41-REFUNDED'"))
            .Should().Be(5);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Payment] WHERE [State] = 6"))
            .Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Payment]"))
            .Should().Be(4, "rollback نباید پرداختی را حذف کند");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Payment') AND name IN " +
            "('RefundReason','RefundReference','RefundRequestedAtUtc','RefundedAtUtc','VerifyStartedAtUtc')"))
            .Should().Be(0, "Down ستون‌های Batch 41 را برمی‌دارد");
    }

    [Fact]
    public async Task Batch42_PaymentReview_BackfillsFromAuditLog_AndRollbackDropsColumns()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(Batch41Migration);

        await db.ExecuteAsync(SeedPaymentsSql(
            ("B42-REVIEW", 2, "2026-11-03T08:00:00"),
            ("B42-REVIEW-LONG", 2, "2026-11-03T08:00:00"),
            ("B42-PLAIN", 2, "2026-11-03T08:00:00")));

        var longDetails = new string('x', 1500);

        await db.ExecuteAsync(
            // دیرترین شرح اول درج می‌شود: ReviewNote باید «آخرین» بر اساس زمان باشد، نه ترتیب درج.
            AuditSql("B42-REVIEW", "Payment.ReviewRequired", "2026-11-03T11:00:00", "latest details") +
            AuditSql("B42-REVIEW", "Payment.ReviewRequired", "2026-11-03T09:00:00", "first details") +
            AuditSql("B42-REVIEW-LONG", "Payment.ReviewRequired", "2026-11-03T08:15:00", "short old") +
            AuditSql("B42-REVIEW-LONG", "Payment.ReviewRequired", "2026-11-03T12:00:00", longDetails) +
            // رکورد ممیزی دیگری برای همان پرداخت؛ نباید در back-fill دیده شود.
            AuditSql("B42-PLAIN", "Payment.VerificationStarted", "2026-11-03T08:05:00", "not a review"));

        await db.MigrateToAsync(Batch42Migration);

        (await db.ScalarAsync<DateTime>(
            "SELECT [ReviewRequiredAtUtc] FROM [Payment] WHERE [TransactionId] = 'B42-REVIEW'"))
            .Should().Be(new DateTime(2026, 11, 3, 9, 0, 0), "اولین زمان Payment.ReviewRequired");
        (await db.ScalarAsync<string>(
            "SELECT [ReviewNote] FROM [Payment] WHERE [TransactionId] = 'B42-REVIEW'"))
            .Should().Be("latest details", "آخرین شرح Payment.ReviewRequired");

        (await db.ScalarAsync<DateTime>(
            "SELECT [ReviewRequiredAtUtc] FROM [Payment] WHERE [TransactionId] = 'B42-REVIEW-LONG'"))
            .Should().Be(new DateTime(2026, 11, 3, 8, 15, 0));
        (await db.ScalarAsync<string>(
            "SELECT [ReviewNote] FROM [Payment] WHERE [TransactionId] = 'B42-REVIEW-LONG'"))
            .Should().Be(new string('x', 1000), "شرح بلندتر از ۱۰۰۰ نویسه با LEFT(…, 1000) کوتاه می‌شود");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [TransactionId] = 'B42-PLAIN' " +
            "AND [ReviewRequiredAtUtc] IS NULL AND [ReviewNote] IS NULL"))
            .Should().Be(1, "بدون رکورد Payment.ReviewRequired → NULL");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Payment] WHERE [ReviewResolvedAtUtc] IS NOT NULL OR [ReviewResolvedByUserId] IS NOT NULL"))
            .Should().Be(0, "بستن مورد بررسی با ادمین است، نه با مایگریشن");

        await db.MigrateToAsync(Batch41Migration);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Payment') AND name IN " +
            "('ReviewNote','ReviewRequiredAtUtc','ReviewResolvedAtUtc','ReviewResolvedByUserId')"))
            .Should().Be(0, "Down ستون‌های Batch 42 را برمی‌دارد");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Payment]"))
            .Should().Be(3, "rollback نباید پرداختی را حذف کند");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Payment] WHERE [State] = 2"))
            .Should().Be(3, "Down در Batch 42 وضعیت را تغییر نمی‌دهد");
    }

    /// <summary>
    /// زنجیرهٔ User → Customer → Order → Invoice روی اسکیمای Phase14 (یا بعدتر: ستون‌های تازهٔ Payment همه nullable‌اند)
    /// و برای هر ورودی یک Payment با State و LastStateChangedAtUtc داده‌شده. RowVersion را SQL Server پر می‌کند.
    /// </summary>
    private static string SeedPaymentsSql(params (string TransactionId, int State, string LastStateChangedAtUtc)[] payments)
    {
        var values = string.Join(",\n",
            payments.Select(p =>
                $"(100, SYSUTCDATETIME(), 0, 0, {p.State}, '{p.LastStateChangedAtUtc}', 1, @i, @o, '{p.TransactionId}', SYSUTCDATETIME(), SYSUTCDATETIME())"));

        return $@"
INSERT INTO [User] ([FirstName],[LastName],[PasswordHash],[UserType],[IsActive],[PhoneNumber],[SecurityStamp],[FailedLoginAttempts],[CreatedOn],[ModifiedOn])
VALUES ('M','T','h',1,1,'09120004141','s',0,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @u INT = SCOPE_IDENTITY();

INSERT INTO [Customer] ([Points],[LoyaltyLevel],[TotalSpent],[OrderCount],[UserId],[CreatedOn],[ModifiedOn])
VALUES (0,0,0,0,@u,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @c INT = SCOPE_IDENTITY();

INSERT INTO [Order] ([OrderDate],[TotalAmount],[DiscountAmount],[ShippingCost],[CouponQuotaRefunded],[Status],[ShippingFullName],[ShippingAddress],[ShippingPhoneNumber],[CustomerId],[CreatedOn],[ModifiedOn])
VALUES (SYSUTCDATETIME(),100,0,0,0,0,'M','Addr','09120004141',@c,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @o INT = SCOPE_IDENTITY();

INSERT INTO [Invoice] ([OrderId],[InvoiceNumber],[InvoiceDate],[SubTotalAmount],[TaxAmount],[DiscountAmount],[TotalAmount],[Status],[CreatedOn],[ModifiedOn])
VALUES (@o,'INV-{Guid.NewGuid():N}',SYSUTCDATETIME(),100,0,0,100,0,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @i INT = SCOPE_IDENTITY();

INSERT INTO [Payment] ([Amount],[PaymentDate],[PaymentMethod],[Gateway],[State],[LastStateChangedAtUtc],[IsActive],[InvoiceId],[OrderId],[TransactionId],[CreatedOn],[ModifiedOn])
VALUES {values};
";
    }

    /// <summary>یک رکورد AuditLog برای پرداختِ دارای این TransactionId (EntityId = PaymentId به‌صورت متن، مانند AuditService).</summary>
    private static string AuditSql(string transactionId, string action, string occurredOnUtc, string details) => $@"
INSERT INTO [AuditLog] ([Action],[EntityName],[EntityId],[Details],[OccurredOnUtc],[UserId],[IpAddress])
SELECT N'{action}', N'Payment', CAST([PaymentId] AS nvarchar(20)), N'{details.Replace("'", "''")}', '{occurredOnUtc}', NULL, NULL
FROM [Payment] WHERE [TransactionId] = '{transactionId}';
";

    // ==================== ابزار ====================

    /// <summary>
    /// یک زنجیرهٔ User → Customer → Order → Invoice می‌سازد و برای هر ورودی
    /// یک Payment با Status قدیمی درج می‌کند.
    /// </summary>
    private static string SeedInvoiceWithPaymentsSql(params (int Status, string TransactionId)[] payments)
    {
        var values = string.Join(",\n",
            payments.Select(p =>
                $"({100}, SYSUTCDATETIME(), 0, {p.Status}, 1, @i, '{p.TransactionId}', SYSUTCDATETIME(), SYSUTCDATETIME())"));

        return $@"
INSERT INTO [User] ([FirstName],[LastName],[PasswordHash],[UserType],[IsActive],[PhoneNumber],[SecurityStamp],[FailedLoginAttempts],[CreatedOn],[ModifiedOn])
VALUES ('M','T','h',0,1,'09120000001','s',0,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @u INT = SCOPE_IDENTITY();

INSERT INTO [Customer] ([Points],[LoyaltyLevel],[TotalSpent],[OrderCount],[IsBlocked],[FailedLoginAttempts],[UserId],[CreatedOn],[ModifiedOn])
VALUES (0,0,0,0,0,0,@u,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @c INT = SCOPE_IDENTITY();

INSERT INTO [Order] ([OrderDate],[TotalAmount],[Status],[ShippingFullName],[ShippingAddress],[ShippingPhoneNumber],[CustomerId],[CreatedOn],[ModifiedOn])
VALUES (SYSUTCDATETIME(),100,0,'M','Addr','0912',@c,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @o INT = SCOPE_IDENTITY();

INSERT INTO [Invoice] ([OrderId],[InvoiceNumber],[InvoiceDate],[SubTotalAmount],[TaxAmount],[DiscountAmount],[TotalAmount],[Status],[CreatedOn],[ModifiedOn])
VALUES (@o,'INV-{Guid.NewGuid():N}',SYSUTCDATETIME(),100,0,0,100,0,SYSUTCDATETIME(),SYSUTCDATETIME());
DECLARE @i INT = SCOPE_IDENTITY();

INSERT INTO [Payment] ([Amount],[PaymentDate],[PaymentMethod],[Status],[IsActive],[InvoiceId],[TransactionId],[CreatedOn],[ModifiedOn])
VALUES {values};
";
    }

    // ==================== Batch 43 ====================

    /// <summary>
    /// Batch 43 (FIN-07) — <c>Phase15_Batch43_PaymentGatewayDetails</c>: سه ستون اختیاری روی Payment (کارمزد درگاه،
    /// پرداخت‌کنندهٔ کارمزد، کارت ماسک‌شده)، بدون back-fill. بالا: ستون‌ها با نوع و nullable درست ساخته می‌شوند؛
    /// پایین (تا Batch 42): هر سه برداشته می‌شوند؛ دوباره بالا: دوباره ساخته می‌شوند.
    /// </summary>
    [Fact]
    public async Task Phase15_Batch43_PaymentGatewayDetails_AppliesAndRollsBack()
    {
        const string batch43 = "20261114134136_Phase15_Batch43_PaymentGatewayDetails";
        const string batch42 = "20261114054648_Phase15_Batch42_PaymentReview";
        const string gatewayColumns =
            "SELECT COUNT(*) FROM sys.columns " +
            "WHERE name IN ('GatewayFee','GatewayFeeType','CardPanMasked') AND object_id = OBJECT_ID('Payment')";

        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(batch42);

        (await db.ScalarAsync<int>(gatewayColumns)).Should().Be(0, "پیش از Batch 43 این ستون‌ها وجود ندارند");

        await db.MigrateToAsync(batch43);

        (await db.ScalarAsync<int>(gatewayColumns)).Should().Be(3, "Batch 43 هر سه ستون را می‌سازد");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id " +
            "WHERE c.object_id = OBJECT_ID('Payment') AND c.name = 'GatewayFee' " +
            "AND t.name = 'decimal' AND c.precision = 18 AND c.scale = 0 AND c.is_nullable = 1"))
            .Should().Be(1, "GatewayFee باید decimal(18,0) NULL باشد");

        // nvarchar(20) در sys.columns طول ۴۰ بایت دارد.
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id " +
            "WHERE c.object_id = OBJECT_ID('Payment') AND c.name IN ('GatewayFeeType','CardPanMasked') " +
            "AND t.name = 'nvarchar' AND c.max_length = 40 AND c.is_nullable = 1"))
            .Should().Be(2, "GatewayFeeType و CardPanMasked باید nvarchar(20) NULL باشند");

        await db.MigrateToAsync(batch42);

        (await db.ScalarAsync<int>(gatewayColumns)).Should().Be(0, "rollback باید هر سه ستون را بردارد");

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE name = 'ReviewRequiredAtUtc' AND object_id = OBJECT_ID('Payment')"))
            .Should().Be(1, "rollback نباید به ستون‌های Batch 42 دست بزند");

        await db.MigrateToAsync(batch43);

        (await db.ScalarAsync<int>(gatewayColumns)).Should().Be(3, "اعمال دوباره پس از rollback باید ممکن باشد");
    }

    // ==================== Batch 44 ====================

    private const string Batch43Migration = "20261114134136_Phase15_Batch43_PaymentGatewayDetails";
    private const string Batch44Migration = "20261115133045_Phase15_Batch44_PayoutHoldAndNet";

    /// <summary>
    /// Batch 44 — <c>Phase15_Batch44_PayoutHoldAndNet</c>. بالا: تسویهٔ بسته از تحویل + ۷ روز و تسویهٔ دستی از PeriodEnd قابل پرداخت؛
    /// خالص = مبلغ و کسر = ۰؛ Amount بدهی به OriginalAmount تغییر نام می‌دهد و بدهی تسویه‌شده مبلغ تسویه‌شده و زمان می‌گیرد؛
    /// فقط حساب غیرفعالِ مالک نشانی انبار پلتفرم (بدون نقش و مشتری/کارمند/فروشنده) IsSystem می‌شود؛ انبار دوم پلتفرم رد می‌شود.
    /// پایین: ستون‌ها برداشته می‌شوند و Amount بدهی تسویه‌نشده دوباره «باقی‌مانده» است. با دو انبار پلتفرم مهاجرت متوقف می‌شود.
    /// </summary>
    [Fact]
    public async Task Batch44_PayoutHoldAndNet_BackfillsAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(Batch43Migration);
        await db.ExecuteAsync(Batch44SeedSql);

        await db.MigrateToAsync(Batch44Migration);

        (await db.ScalarAsync<DateTime>("SELECT [AvailableAtUtc] FROM [SellerPayout] WHERE [OrderSellerGroupId] IS NOT NULL"))
            .Should().Be(new DateTime(2026, 11, 8, 10, 0, 0), "تحویل ۲۰۲۶-۱۱-۰۱ ۱۰:۰۰ + ۷ روز");
        (await db.ScalarAsync<DateTime>("SELECT [AvailableAtUtc] FROM [SellerPayout] WHERE [OrderSellerGroupId] IS NULL"))
            .Should().Be(new DateTime(2026, 10, 31), "تسویهٔ دستی بدون تحویل: PeriodEnd");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [SellerPayout] WHERE [NetAmount] = [Amount] AND [DebtOffsetAmount] = 0"))
            .Should().Be(2);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [SellerDebt] WHERE [Reason] = 'B44-OPEN' AND [OriginalAmount] = 300 AND [SettledAmount] = 0 AND [SettledAtUtc] IS NULL"))
            .Should().Be(1);
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [SellerDebt] WHERE [Reason] = 'B44-SETTLED' AND [OriginalAmount] = 200 AND [SettledAmount] = 200 " +
            "AND [SettledAtUtc] = '2026-11-02T00:00:00'"))
            .Should().Be(1, "بدهی تسویه‌شده: تسویه‌شده = مبلغ، زمان = ModifiedOn");
        (await db.ScalarAsync<string>(
                "SELECT STRING_AGG(d.[Reason], ',') FROM [AuditLog] a JOIN [SellerDebt] d ON a.[EntityId] = CAST(d.[SellerDebtId] AS nvarchar(20)) " +
                "WHERE a.[Action] = 'SellerDebt.MigrationReview' AND a.[EntityName] = 'SellerDebt'"))
            .Should().Be("B44-PARTLY", "بدهی بازی که پس از ساخت تغییر کرده (کسر جزئی کد قدیمی) برای بررسی دستی ثبت می‌شود");
        (await db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM [SellerDebt] WHERE [Reason] = 'B44-PARTLY' AND [OriginalAmount] = 150 AND [SettledAmount] = 0"))
            .Should().Be(1, "مبلغ اصلی قابل بازسازی نیست؛ باقی‌ماندهٔ فعلی نگه داشته می‌شود");

        (await db.ScalarAsync<string>("SELECT STRING_AGG([FirstName], ',') FROM [User] WHERE [IsSystem] = 1"))
            .Should().Be("System", "فقط حساب غیرفعالِ مالک نشانی انبار پلتفرم");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Warehouse] WHERE [IsPlatform] = 1 AND [SellerId] IS NULL")).Should().Be(1);

        var secondPlatform = () => db.ExecuteAsync(SecondPlatformWarehouseSql);
        (await secondPlatform.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>())
            .Which.Number.Should().Be(2601, "UX_Warehouse_SinglePlatform");

        // پس از کسر جزئی، Down باید Amount را «باقی‌مانده» کند (معنای کد قدیمی).
        await db.ExecuteAsync("UPDATE [SellerDebt] SET [SettledAmount] = 100 WHERE [Reason] = 'B44-OPEN'");

        await db.MigrateToAsync(Batch43Migration);

        (await db.ScalarAsync<decimal>("SELECT [Amount] FROM [SellerDebt] WHERE [Reason] = 'B44-OPEN'")).Should().Be(200m);
        (await db.ScalarAsync<decimal>("SELECT [Amount] FROM [SellerDebt] WHERE [Reason] = 'B44-SETTLED'")).Should().Be(200m);
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE " +
            "(object_id = OBJECT_ID('SellerPayout') AND name IN ('AvailableAtUtc','DebtOffsetAmount','NetAmount')) OR " +
            "(object_id = OBJECT_ID('SellerDebt') AND name IN ('OriginalAmount','SettledAmount','SettledAtUtc')) OR " +
            "(object_id = OBJECT_ID('User') AND name = 'IsSystem') OR (object_id = OBJECT_ID('Warehouse') AND name = 'IsPlatform')"))
            .Should().Be(0, "Down همهٔ ستون‌های Batch 44 را برمی‌دارد");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [SellerPayout]")).Should().Be(2, "rollback نباید تسویه‌ای را حذف کند");

        // دو انبار پلتفرم پیش از مهاجرت: مهاجرت با پیام روشن متوقف می‌شود و چیزی تغییر نمی‌کند.
        await db.ExecuteAsync(SecondPlatformWarehouseSql);
        var blocked = () => db.MigrateToAsync(Batch44Migration);
        await blocked.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>().WithMessage("*more than one platform warehouse*");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('SellerDebt') AND name = 'Amount'"))
            .Should().Be(1, "مهاجرت ناموفق در تراکنش برمی‌گردد");

        await db.ExecuteAsync("DELETE FROM [Warehouse] WHERE [Name] = N'B44-Second'");
        await db.MigrateToAsync(Batch44Migration);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'UX_Warehouse_SinglePlatform'")).Should().Be(1);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [AuditLog] WHERE [Action] = 'SellerDebt.MigrationReview'"))
            .Should().Be(1, "اجرای دوباره رکورد بررسی تکراری نمی‌سازد");
    }

    private const string SecondPlatformWarehouseSql =
        "INSERT INTO [Warehouse] ([Name],[AddressId],[SellerId],[CreatedOn],[ModifiedOn]) " +
        "SELECT N'B44-Second', [AddressId], NULL, SYSUTCDATETIME(), SYSUTCDATETIME() FROM [Warehouse] WHERE [Name] = N'B44-Platform'";

    /// <summary>
    /// اسکیمای Batch 43: فروشنده، مشتری، حساب سیستمی غیرفعال (مالک نشانی انبار پلتفرم)، کاربر غیرفعال عادی، انبار پلتفرم و انبار
    /// فروشنده، سفارش با بستهٔ تحویل‌شده (۲۰۲۶-۱۱-۰۱ ۱۰:۰۰) و تسویهٔ Pending آن، تسویهٔ دستی Paid، بدهی باز ۳۰۰، تسویه‌شدهٔ ۲۰۰ و بدهی باز ۱۵۰ که پس از ساخت تغییر کرده (کسر جزئی کد قدیمی).    /// </summary>
    private const string Batch44SeedSql = @"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn) VALUES ('Seller','B44','h',2,1,'09124400001','s',0,@now,@now);
DECLARE @u1 int = SCOPE_IDENTITY();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn) VALUES ('Buyer','B44','h',1,1,'09124400002','s',0,@now,@now);
DECLARE @u2 int = SCOPE_IDENTITY();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn) VALUES ('System','B44','h',2,0,'09124400003','s',0,@now,@now);
DECLARE @u3 int = SCOPE_IDENTITY();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn) VALUES ('Inactive','B44','h',1,0,'09124400004','s',0,@now,@now);
DECLARE @u4 int = SCOPE_IDENTITY();
INSERT INTO [Province] (ProvinceName,CreatedOn,ModifiedOn) VALUES (N'B44-P',@now,@now);
DECLARE @p int = SCOPE_IDENTITY();
INSERT INTO [City] (CityName,ProvinceId,CreatedOn,ModifiedOn) VALUES (N'B44-C',@p,@now,@now);
DECLARE @c int = SCOPE_IDENTITY();
INSERT INTO [Address] (CityId,Plaque,Unit,PostalCode,RecipientFirstName,RecipientLastName,IsDefault,UserId,CreatedOn,ModifiedOn) VALUES (@c,'1','1','1234567890','A','B',0,@u3,@now,@now);
DECLARE @a1 int = SCOPE_IDENTITY();
INSERT INTO [Address] (CityId,Plaque,Unit,PostalCode,RecipientFirstName,RecipientLastName,IsDefault,UserId,CreatedOn,ModifiedOn) VALUES (@c,'2','1','1234567890','A','B',0,@u4,@now,@now);
DECLARE @a2 int = SCOPE_IDENTITY();
INSERT INTO [Seller] (UserId,StoreName,Status,IsActive,CreatedOn,ModifiedOn) VALUES (@u1,N'B44 Store',1,1,@now,@now);
DECLARE @s int = SCOPE_IDENTITY();
INSERT INTO [Customer] (Points,LoyaltyLevel,TotalSpent,OrderCount,UserId,CreatedOn,ModifiedOn) VALUES (0,0,0,0,@u2,@now,@now);
DECLARE @cu int = SCOPE_IDENTITY();
INSERT INTO [Customer] (Points,LoyaltyLevel,TotalSpent,OrderCount,UserId,CreatedOn,ModifiedOn) VALUES (0,0,0,0,@u4,@now,@now);
INSERT INTO [Warehouse] (Name,AddressId,SellerId,CreatedOn,ModifiedOn) VALUES (N'B44-Platform',@a1,NULL,@now,@now);
INSERT INTO [Warehouse] (Name,AddressId,SellerId,CreatedOn,ModifiedOn) VALUES (N'B44-SellerWh',@a2,@s,@now,@now);
INSERT INTO [Order] (OrderDate,TotalAmount,Status,ShippingFullName,ShippingAddress,ShippingPhoneNumber,CustomerId,CouponQuotaRefunded,CreatedOn,ModifiedOn) VALUES (@now,1100,3,'B','Addr','09124400002',@cu,0,@now,@now);
DECLARE @o int = SCOPE_IDENTITY();
INSERT INTO [OrderSellerGroup] (OrderId,SellerId,SubTotal,CommissionRate,CommissionAmount,SellerPayable,Status,DeliveredAt,CreatedOn,ModifiedOn) VALUES (@o,@s,1100,10,110,1000,3,'2026-11-01T10:00:00',@now,@now);
DECLARE @g int = SCOPE_IDENTITY();
INSERT INTO [SellerPayout] (SellerId,OrderSellerGroupId,Amount,Status,PeriodStart,PeriodEnd,CreatedOn,ModifiedOn) VALUES (@s,@g,1000,0,'2026-10-30','2026-11-01T10:00:00',@now,@now);
INSERT INTO [SellerPayout] (SellerId,OrderSellerGroupId,Amount,Status,PeriodStart,PeriodEnd,Reference,PaidAt,CreatedOn,ModifiedOn) VALUES (@s,NULL,500,1,'2026-10-01','2026-10-31','MANUAL','2026-10-31',@now,@now);
INSERT INTO [SellerDebt] (SellerId,Amount,Reason,CreatedAtUtc,IsSettled,CreatedOn,ModifiedOn) VALUES (@s,300,'B44-OPEN','2026-11-01',0,@now,@now);
INSERT INTO [SellerDebt] (SellerId,Amount,Reason,CreatedAtUtc,IsSettled,CreatedOn,ModifiedOn) VALUES (@s,200,'B44-SETTLED','2026-10-01',1,@now,'2026-11-02T00:00:00');
INSERT INTO [SellerDebt] (SellerId,Amount,Reason,CreatedAtUtc,IsSettled,CreatedOn,ModifiedOn) VALUES (@s,150,'B44-PARTLY','2026-10-01',0,'2026-10-01T00:00:00','2026-10-20T00:00:00');
";

    // ==================== Batch 45 ====================

    private const string Batch45Migration = "20261116063113_Phase15_Batch45_PricingModel";

    /// <summary>
    /// Batch 45 — <c>Phase15_Batch45_PricingModel</c>. بالا: کوپن موجود FundedBy = پلتفرم (۰)؛ RemainingAmount بدهی =
    /// OriginalAmount − SettledAmount و بدهی‌ای که Batch 44 علامت زده بود برای بررسی ثبت می‌شود؛ گروه پرداخت‌نشده سهم کوپن پلتفرم و
    /// هزینهٔ ارسال بسته را می‌گیرد؛ گروه تحویل‌شده با تسویهٔ Pending SellerPayable ذخیره‌شده‌اش را نگه می‌دارد و اختلاف فقط گزارش می‌شود.
    /// پایین: ستون‌ها برداشته می‌شوند و داده حذف نمی‌شود. اجرای دوباره رکورد بررسی تکراری نمی‌سازد.
    /// </summary>
    [Fact]
    public async Task Batch45_PricingModel_BackfillsReportsAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(Batch43Migration);
        await db.ExecuteAsync(Batch44SeedSql);
        await db.MigrateToAsync(Batch44Migration);
        await db.ExecuteAsync(Batch45SeedSql);

        await db.MigrateToAsync(Batch45Migration);

        (await db.ScalarAsync<int>("SELECT [FundedBy] FROM [Coupon] WHERE [Code] = N'B45-COUPON'"))
            .Should().Be(0, "کوپن‌های موجود پلتفرمی‌اند");

        (await db.ScalarAsync<string>(
                "SELECT STRING_AGG(CONCAT([Reason], '=', CAST([RemainingAmount] AS int)), ',') WITHIN GROUP (ORDER BY [Reason]) FROM [SellerDebt]"))
            .Should().Be("B44-OPEN=300,B44-PARTLY=150,B44-SETTLED=0,B45-PARTLY=300", "RemainingAmount = OriginalAmount − SettledAmount");
        (await db.ScalarAsync<string>(
                "SELECT STRING_AGG(d.[Reason], ',') FROM [AuditLog] a JOIN [SellerDebt] d ON a.[EntityId] = CAST(d.[SellerDebtId] AS nvarchar(20)) " +
                "WHERE a.[Action] = 'SellerDebt.RemainingAmountReview' AND a.[EntityName] = 'SellerDebt'"))
            .Should().Be("B44-PARTLY", "فقط بدهی‌ای که Batch 44 علامت زده بود برای بررسی دستی ثبت می‌شود");

        (await db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM [OrderSellerGroup] WHERE [Status] = 0 AND [SubTotal] = 1000 " +
                "AND [PlatformDiscountShare] = 100 AND [ShippingAmount] = 50 AND [SellerPayable] = 850"))
            .Should().Be(1, "گروه پرداخت‌نشده سهم کوپن پلتفرم و هزینهٔ ارسال بسته را می‌گیرد؛ سهم هنگام پرداخت حساب می‌شود");
        (await db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM [OrderSellerGroup] WHERE [Status] = 3 AND [SubTotal] = 1100 " +
                "AND [PlatformDiscountShare] = 0 AND [ShippingAmount] = 0 AND [SellerPayable] = 1000"))
            .Should().Be(1, "تاریخچه بازمحاسبه نمی‌شود");
        (await db.ScalarAsync<string>(
                "SELECT a.[Details] FROM [AuditLog] a JOIN [OrderSellerGroup] g ON a.[EntityId] = CAST(g.[OrderSellerGroupId] AS nvarchar(20)) " +
                "WHERE a.[Action] = 'OrderSellerGroup.PricingReview' AND g.[Status] = 3"))
            .Should().Contain("SellerPayable=1000").And.Contain("would be 990").And.Contain("difference -10");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [AuditLog] WHERE [Action] = 'OrderSellerGroup.PricingReview'"))
            .Should().Be(1, "فقط تسویهٔ Pending با اختلاف گزارش می‌شود");

        await db.MigrateToAsync(Batch44Migration);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE " +
            "(object_id = OBJECT_ID('Coupon') AND name = 'FundedBy') OR " +
            "(object_id = OBJECT_ID('OrderSellerGroup') AND name IN ('ShippingAmount','PlatformDiscountShare')) OR " +
            "(object_id = OBJECT_ID('SellerDebt') AND name = 'RemainingAmount')"))
            .Should().Be(0, "Down همهٔ ستون‌های Batch 45 را برمی‌دارد");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [SellerDebt]")).Should().Be(4, "rollback نباید بدهی‌ای را حذف کند");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [OrderSellerGroup]")).Should().Be(2);

        await db.MigrateToAsync(Batch45Migration);
        (await db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM [AuditLog] WHERE [Action] IN ('SellerDebt.RemainingAmountReview','OrderSellerGroup.PricingReview')"))
            .Should().Be(2, "اجرای دوباره رکورد بررسی تکراری نمی‌سازد");
        (await db.ScalarAsync<decimal>("SELECT [RemainingAmount] FROM [SellerDebt] WHERE [Reason] = 'B45-PARTLY'")).Should().Be(300m);
    }

    // ==================== Batch 46 ====================

    private const string Batch46Migration = "20261116071003_Phase15_Batch46_PhoneVerification";

    /// <summary>
    /// Batch 46 — <c>Phase15_Batch46_PhoneVerification</c>. Up: <c>User.PhoneNumberConfirmed bit NOT NULL DEFAULT 0</c>; every existing
    /// non-system user is grandfathered as confirmed (N9), the inert system account stays unconfirmed; table <c>OtpCode</c> with its
    /// indexes. A user inserted after the migration without the column is unconfirmed (default 0). Down: column and table are dropped,
    /// no user is lost. Up again is clean.
    /// </summary>
    [Fact]
    public async Task Batch46_PhoneVerification_GrandfathersExistingUsers_AndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(Batch43Migration);
        await db.ExecuteAsync(Batch44SeedSql);
        await db.MigrateToAsync(Batch44Migration);
        await db.ExecuteAsync("UPDATE [User] SET [IsSystem] = 1 WHERE [PhoneNumber] = '09124400003'");
        await db.MigrateToAsync(Batch45Migration);

        await db.MigrateToAsync(Batch46Migration);

        (await db.ScalarAsync<string>(
                "SELECT STRING_AGG(CONCAT([PhoneNumber], '=', CAST([PhoneNumberConfirmed] AS int)), ',') WITHIN GROUP (ORDER BY [PhoneNumber]) FROM [User]"))
            .Should().Be("09124400001=1,09124400002=1,09124400003=0,09124400004=1",
                "existing users are grandfathered as confirmed; the system account is not");

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'OtpCode'")).Should().Be(1);
        (await db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID('OtpCode') AND name IN " +
                "('IX_OtpCode_PhoneNumber_Purpose','IX_OtpCode_PhoneNumber_CreatedAtUtc','IX_OtpCode_CreatedAtUtc','IX_OtpCode_ExpiresAtUtc')"))
            .Should().Be(4);

        await db.ExecuteAsync(
            "INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,IsSystem,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn) " +
            "VALUES ('New','B46','h',1,1,0,'09124600099','s',0,SYSUTCDATETIME(),SYSUTCDATETIME())");
        (await db.ScalarAsync<bool>("SELECT [PhoneNumberConfirmed] FROM [User] WHERE [PhoneNumber] = '09124600099'"))
            .Should().BeFalse("new users start unconfirmed; only OTP registration confirms them");

        await db.ExecuteAsync(
            "INSERT INTO [OtpCode] (PhoneNumber,Purpose,CodeHash,CreatedAtUtc,ExpiresAtUtc,AttemptCount,Version) " +
            "VALUES ('09124600099',1,REPLICATE('A',64),SYSUTCDATETIME(),DATEADD(minute,2,SYSUTCDATETIME()),0,0)");

        await db.MigrateToAsync(Batch45Migration);

        (await db.ScalarAsync<int>(
                "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('User') AND name = 'PhoneNumberConfirmed'"))
            .Should().Be(0, "Down drops the column");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'OtpCode'")).Should().Be(0, "Down drops the table");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [User]")).Should().Be(5, "rollback must not delete users");

        await db.MigrateToAsync(Batch46Migration);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [User] WHERE [PhoneNumberConfirmed] = 1")).Should().Be(4,
            "re-applying grandfathers every non-system user again");
    }

    /// <summary>
    /// Batch 70 — <c>Phase15_Batch70_DropLogsAndCustomerStats</c>. Up: the migration refuses to run while the loyalty/stat columns hold
    /// anything but defaults, and while <c>Logs</c> has rows, so data is never dropped silently; once they are empty the table and the
    /// six columns are dropped and no customer/user is lost. Down: the table and columns come back empty; Up again is clean.
    /// </summary>
    [Fact]
    public async Task Batch70_DropLogsAndCustomerStats_RefusesToDropData_AndRollsBack()
    {
        const string batch66 = "20261209202211_Phase15_Batch66_AuditLogIndex";
        const string batch70 = "20261212073847_Phase15_Batch70_DropLogsAndCustomerStats";
        const string customerStatsColumns =
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Customer') " +
            "AND name IN ('Points','LoyaltyLevel','TotalSpent','OrderCount','LastLoginDate','LastPurchaseDate')";

        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(batch66);
        await db.ExecuteAsync(Batch70SeedSql);

        // دادهٔ آماری غیرپیش‌فرض: حذف ستون‌ها یعنی از دست رفتن داده.
        var blockedByCustomer = () => db.MigrateToAsync(batch70);
        await blockedByCustomer.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()
            .WithMessage("*Customer loyalty/stat columns*");

        await db.ExecuteAsync(@"
UPDATE [Customer] SET [Points] = 0, [LoyaltyLevel] = 0, [TotalSpent] = 0, [OrderCount] = 0,
    [LastLoginDate] = NULL, [LastPurchaseDate] = NULL
WHERE [UserId] = (SELECT [UserId] FROM [User] WHERE [PhoneNumber] = '09127000001');");

        // ردیف لاگ هم باید ابتدا آرشیو شود.
        var blockedByLogs = () => db.MigrateToAsync(batch70);
        await blockedByLogs.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()
            .WithMessage("*Logs is not empty*");

        await db.ExecuteAsync("DELETE FROM [Logs]");
        await db.MigrateToAsync(batch70);

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Logs'")).Should().Be(0);
        (await db.ScalarAsync<int>(customerStatsColumns)).Should().Be(0, "هر شش ستون حذف می‌شوند");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Customer]")).Should().Be(1, "مشتری حذف نمی‌شود");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [User] WHERE [PhoneNumber] = '09127000001'")).Should().Be(1);

        await db.MigrateToAsync(batch66);

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Logs'")).Should().Be(1);
        (await db.ScalarAsync<int>(customerStatsColumns)).Should().Be(6, "Down ساختار را برمی‌گرداند");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Customer]")).Should().Be(1);
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [Customer] WHERE [Points] = 0 AND [LoyaltyLevel] = 0 AND [TotalSpent] = 0 " +
            "AND [OrderCount] = 0 AND [LastLoginDate] IS NULL AND [LastPurchaseDate] IS NULL"))
            .Should().Be(1, "مقادیر حذف‌شده برنمی‌گردند و پیش‌فرض می‌شوند");

        await db.MigrateToAsync(batch70);
        (await db.ScalarAsync<int>(customerStatsColumns)).Should().Be(0, "اعمال دوباره پس از rollback ممکن است");
    }

    /// <summary>
    /// Batch 72 — <c>Phase15_Batch72_CouponAndReviewStatus</c>: Up back-fills <c>Status</c> from <c>IsApproved</c>
    /// (approved → 1, everything else → 0), then drops the boolean; coupon gains <c>DiscountType</c> (default Percentage),
    /// <c>FixedAmount</c> and <c>StartsAtUtc</c>. Down restores <c>IsApproved</c> from <c>Status</c> (Approved → 1) and removes the
    /// coupon columns; no review or coupon is lost and a re-apply is clean.
    /// </summary>
    [Fact]
    public async Task Batch72_CouponAndReviewStatus_BackfillsAndRollsBack()
    {
        const string batch71 = "20261212082623_Phase15_Batch71_DropUnusedColumns";
        const string batch72 = "20261212091532_Phase15_Batch72_CouponAndReviewStatus";

        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(batch71);
        await db.ExecuteAsync(Batch72SeedSql);

        await db.MigrateToAsync(batch72);

        (await db.ScalarAsync<int>("SELECT [Status] FROM [ProductReview] WHERE [Comment] = N'B72 approved'"))
            .Should().Be(1, "IsApproved = 1 به Approved (۱) تبدیل می‌شود");
        (await db.ScalarAsync<int>("SELECT [Status] FROM [ProductReview] WHERE [Comment] = N'B72 pending'"))
            .Should().Be(0, "IsApproved = 0 به Pending (۰) تبدیل می‌شود");
        (await db.ScalarAsync<int>("SELECT [Status] FROM [SellerReview] WHERE [Comment] = N'B72 seller approved'"))
            .Should().Be(1);
        (await db.ScalarAsync<int>("SELECT [Status] FROM [SellerReview] WHERE [Comment] = N'B72 seller pending'"))
            .Should().Be(0);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('ProductReview') AND name = 'IsApproved'"))
            .Should().Be(0, "ستون بولی پس از back-fill برداشته می‌شود");
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Coupon') AND name IN ('DiscountType','FixedAmount','StartsAtUtc')"))
            .Should().Be(3);
        (await db.ScalarAsync<int>("SELECT [DiscountType] FROM [Coupon] WHERE [Code] = N'B72-COUPON'"))
            .Should().Be(0, "کوپن‌های موجود درصدی می‌مانند");

        await db.MigrateToAsync(batch71);

        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Coupon') AND name IN ('DiscountType','FixedAmount','StartsAtUtc')"))
            .Should().Be(0, "Down ستون‌های تازهٔ کوپن را برمی‌دارد");
        (await db.ScalarAsync<int>("SELECT [IsApproved] FROM [ProductReview] WHERE [Comment] = N'B72 approved'"))
            .Should().Be(1, "Approved در Down به IsApproved = 1 برمی‌گردد");
        (await db.ScalarAsync<int>("SELECT [IsApproved] FROM [ProductReview] WHERE [Comment] = N'B72 pending'"))
            .Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [ProductReview]")).Should().Be(2, "نظری حذف نمی‌شود");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [SellerReview]")).Should().Be(2);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Coupon]")).Should().Be(1, "کوپنی حذف نمی‌شود");

        await db.MigrateToAsync(batch72);
        (await db.ScalarAsync<int>("SELECT [Status] FROM [ProductReview] WHERE [Comment] = N'B72 approved'"))
            .Should().Be(1, "اعمال دوباره پس از rollback داده را نگه می‌دارد");
    }

    private const string Batch72SeedSql = @"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn)
VALUES ('B72','Customer','h',0,1,'09127200001','s',0,@now,@now);
DECLARE @u int = SCOPE_IDENTITY();
INSERT INTO [Customer] ([UserId],[CreatedOn],[ModifiedOn]) VALUES (@u,@now,@now);
DECLARE @c int = SCOPE_IDENTITY();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn)
VALUES ('B72','Customer2','h',0,1,'09127200002','s',0,@now,@now);
DECLARE @u2 int = SCOPE_IDENTITY();
INSERT INTO [Customer] ([UserId],[CreatedOn],[ModifiedOn]) VALUES (@u2,@now,@now);
DECLARE @c2 int = SCOPE_IDENTITY();
INSERT INTO [ProductCategory] ([CategoryName],[IsActive],[CreatedOn],[ModifiedOn])
VALUES (N'B72 Category',1,@now,@now);
DECLARE @cat int = SCOPE_IDENTITY();
INSERT INTO [ProductSubcategory] ([SubcategoryName],[CategoryId],[IsActive],[CreatedOn],[ModifiedOn])
VALUES (N'B72 Sub',@cat,1,@now,@now);
DECLARE @sub int = SCOPE_IDENTITY();
INSERT INTO [Product] ([Name],[Slug],[SubcategoryId],[Unit],[IsActive],[CreatedOn],[ModifiedOn])
VALUES (N'B72 Product',N'b72-product',@sub,0,1,@now,@now);
DECLARE @p int = SCOPE_IDENTITY();
INSERT INTO [Seller] ([UserId],[StoreName],[Status],[IsActive],[CreatedOn],[ModifiedOn])
VALUES (@u,N'B72 Shop',1,1,@now,@now);
DECLARE @s int = SCOPE_IDENTITY();
INSERT INTO [ProductVariant] ([ProductId],[Name],[IsActive],[CreatedOn],[ModifiedOn])
VALUES (@p,N'Default',1,@now,@now);
DECLARE @v int = SCOPE_IDENTITY();
INSERT INTO [SellerProduct] ([SellerId],[VariantId],[Price],[Status],[CreatedOn],[ModifiedOn])
VALUES (@s,@v,100000,1,@now,@now);
DECLARE @l int = SCOPE_IDENTITY();
INSERT INTO [Order] ([OrderNumber],[OrderDate],[TotalAmount],[Status],[ShippingFullName],[ShippingAddress],[ShippingPhoneNumber],[CustomerId],[CouponQuotaRefunded],[CreatedOn],[ModifiedOn])
VALUES (N'OSB7200001',@now,100000,3,N'B72',N'Addr',N'09127200001',@c,0,@now,@now);
DECLARE @o int = SCOPE_IDENTITY();
INSERT INTO [OrderSellerGroup] ([OrderId],[SellerId],[SubTotal],[CommissionRate],[CommissionAmount],[DiscountAmount],[ShippingCostShare],[ShippingAmount],[PlatformDiscountShare],[SellerPayable],[Status],[CreatedOn],[ModifiedOn])
VALUES (@o,@s,100000,10,10000,0,0,0,0,90000,3,@now,@now);
DECLARE @osg int = SCOPE_IDENTITY();
INSERT INTO [OrderItem] ([OrderId],[OrderSellerGroupId],[ProductId],[ListingId],[Quantity],[UnitPrice],[TotalPrice],[ReturnedQuantity],[CreatedOn],[ModifiedOn])
VALUES (@o,@osg,@p,@l,1,100000,100000,0,@now,@now);
DECLARE @oi1 int = SCOPE_IDENTITY();
INSERT INTO [OrderItem] ([OrderId],[OrderSellerGroupId],[ProductId],[ListingId],[Quantity],[UnitPrice],[TotalPrice],[ReturnedQuantity],[CreatedOn],[ModifiedOn])
VALUES (@o,@osg,@p,@l,1,100000,100000,0,@now,@now);
DECLARE @oi2 int = SCOPE_IDENTITY();
INSERT INTO [ProductReview] ([ProductId],[CustomerId],[OrderItemId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
VALUES (@p,@c,@oi1,5,N'B72 approved',1,@now,@now);
INSERT INTO [ProductReview] ([ProductId],[CustomerId],[OrderItemId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
VALUES (@p,@c2,@oi2,3,N'B72 pending',0,@now,@now);
INSERT INTO [SellerReview] ([SellerId],[CustomerId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
VALUES (@s,@c,5,N'B72 seller approved',1,@now,@now);
INSERT INTO [SellerReview] ([SellerId],[CustomerId],[Rating],[Comment],[IsApproved],[CreatedOn],[ModifiedOn])
VALUES (@s,@c2,2,N'B72 seller pending',0,@now,@now);
INSERT INTO [Coupon] ([Code],[DiscountPercentage],[IsActive],[UsedCount],[CreatedOn],[ModifiedOn])
VALUES (N'B72-COUPON',10,1,0,@now,@now);
";

    private const string Batch70SeedSql = @"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn)
VALUES ('B70','Customer','h',0,1,'09127000001','s',0,@now,@now);
DECLARE @u int = SCOPE_IDENTITY();
INSERT INTO [Customer] ([Points],[LoyaltyLevel],[TotalSpent],[OrderCount],[LastLoginDate],[LastPurchaseDate],[UserId],[CreatedOn],[ModifiedOn])
VALUES (10,1,250.5,3,'2026-11-01T00:00:00','2026-11-02T00:00:00',@u,@now,@now);
INSERT INTO [Logs] ([Message],[MessageTemplate],[Level],[TimeStamp],[Exception],[Properties])
VALUES (N'B70 log',NULL,N'Information',@now,NULL,NULL);
";

    /// <summary>
    /// Batch 71 — <c>Phase15_Batch71_DropUnusedColumns</c>: Up drops the BCrypt <c>TokenHash</c> (SEC-14), the duplicate token
    /// timestamps, <c>Payment.IsActive</c>/<c>PaymentMethod</c>, <c>OrderItem.Description</c> and the token expiry index; payments and
    /// tokens are not deleted. Down re-adds them (token columns nullable, since their values cannot be reconstructed) and a re-apply is clean.
    /// </summary>
    [Fact]
    public async Task Batch71_DropUnusedColumns_AppliesAndRollsBack_WithoutLosingRows()
    {
        const string batch70 = "20261212073847_Phase15_Batch70_DropLogsAndCustomerStats";
        const string batch71 = "20261212082623_Phase15_Batch71_DropUnusedColumns";
        const string droppedColumns =
            "SELECT COUNT(*) FROM sys.columns WHERE " +
            "(object_id = OBJECT_ID('RefreshToken') AND name IN ('TokenHash','FamilyCreatedAt','AbsoluteExpiry')) OR " +
            "(object_id = OBJECT_ID('Payment') AND name IN ('IsActive','PaymentMethod')) OR " +
            "(object_id = OBJECT_ID('OrderItem') AND name = 'Description')";

        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(batch70);
        (await db.ScalarAsync<int>(droppedColumns)).Should().Be(6, "ستون‌ها پیش از Batch 71 وجود دارند");
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_RefreshToken_AbsoluteExpiry'")).Should().Be(1);

        await db.ExecuteAsync(Batch71SeedSql);
        await db.MigrateToAsync(batch71);

        (await db.ScalarAsync<int>(droppedColumns)).Should().Be(0, "همهٔ ستون‌های بی‌استفاده حذف می‌شوند");
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_RefreshToken_AbsoluteExpiry'")).Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Payment]")).Should().Be(1, "پرداختی حذف نمی‌شود");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [RefreshToken]")).Should().Be(1, "توکنی حذف نمی‌شود");

        await db.MigrateToAsync(batch70);

        (await db.ScalarAsync<int>(droppedColumns)).Should().Be(6);
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_RefreshToken_AbsoluteExpiry'")).Should().Be(1);
        (await db.ScalarAsync<string>("SELECT [TokenIdentifier] FROM [RefreshToken]")).Should().Be("B71-IDENT");
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [RefreshToken] WHERE [TokenHash] IS NULL AND [FamilyCreatedAt] IS NULL AND [AbsoluteExpiry] IS NULL"))
            .Should().Be(1, "مقدار هش و زمان‌های توکن قابل بازسازی نیستند؛ ستون‌ها با NULL برمی‌گردند");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Payment] WHERE [IsActive] = 1 AND [PaymentMethod] = 0"))
            .Should().Be(1, "پرداخت‌های موجود با معنای قبلی فعال و CreditCard می‌شوند");

        await db.MigrateToAsync(batch71);
        (await db.ScalarAsync<int>(droppedColumns)).Should().Be(0, "اعمال دوباره پس از rollback ممکن است");
    }

    /// <summary>
    /// Batch 73 — <c>Phase15_Batch73_RemoveEmployeeModule</c>. Up guards non-empty <c>Employee</c> and custom
    /// <c>EmployeeType</c> rows (after cleaning <c>IsSystem = 1</c> seed rows), drops both tables and <c>User.UserType</c>,
    /// and preserves all <c>User</c> rows. Down restores empty tables/FK and <c>User.UserType</c> defaulted to <c>1</c> (Customer).
    /// </summary>
    [Fact]
    public async Task Batch73_RemoveEmployeeModule_GuardsDataDeletesSystemSeedsPreservesUsersAndRollsBack()
    {
        const string batch72 = "20261212091532_Phase15_Batch72_CouponAndReviewStatus";
        const string batch73 = "20261212124158_Phase15_Batch73_RemoveEmployeeModule";
        const string schemaCountSql =
            "SELECT " +
            "(SELECT COUNT(*) FROM sys.tables WHERE name IN ('Employee','EmployeeType')) + " +
            "(SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('User') AND name = 'UserType')";

        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync(batch72);
        (await db.ScalarAsync<int>(schemaCountSql)).Should().Be(3, "Employee, EmployeeType, and User.UserType exist before Batch 73");

        // Seed system EmployeeType, custom EmployeeType, two users, and one Employee row.
        await db.ExecuteAsync(@"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [EmployeeType] ([TypeName],[DisplayName],[IsActive],[IsSystem],[CreatedOn],[ModifiedOn])
VALUES (N'Support',N'Support',1,1,@now,@now), (N'Contractor',N'Contractor',1,0,@now,@now);
DECLARE @customTypeId int = (SELECT [EmployeeTypeId] FROM [EmployeeType] WHERE [TypeName] = N'Contractor');
INSERT INTO [User] ([FirstName],[LastName],[PasswordHash],[UserType],[IsActive],[PhoneNumber],[SecurityStamp],[FailedLoginAttempts],[CreatedOn],[ModifiedOn])
VALUES ('B73','Emp','h',2,1,'09127300001','s',0,@now,@now),
       ('B73','Cust','h',1,1,'09127300002','s',0,@now,@now);
DECLARE @empUserId int = (SELECT [UserId] FROM [User] WHERE [PhoneNumber] = '09127300001');
INSERT INTO [Employee] ([UserId],[EmployeeTypeId],[EmployeeNumber],[HireDate],[Salary],[CreatedOn],[ModifiedOn])
VALUES (@empUserId,@customTypeId,'EMP-001',@now,1000,@now,@now);
");

        // Non-empty Employee row must block migration with a clear THROW message.
        var blockedByEmployee = () => db.MigrateToAsync(batch73);
        await blockedByEmployee.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()
            .WithMessage("*Employee is not empty*");

        // Clear Employee; custom EmployeeType (IsSystem = 0) must still block migration.
        await db.ExecuteAsync("DELETE FROM [Employee];");
        var blockedByCustomType = () => db.MigrateToAsync(batch73);
        await blockedByCustomType.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()
            .WithMessage("*EmployeeType is not empty*");

        // Clear custom EmployeeType; only IsSystem = 1 row remains, which Up cleans automatically.
        await db.ExecuteAsync("DELETE FROM [EmployeeType] WHERE [IsSystem] = 0;");
        await db.MigrateToAsync(batch73);

        (await db.ScalarAsync<int>(schemaCountSql)).Should().Be(0, "tables and User.UserType are removed");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [User]")).Should().Be(2, "no users are lost during migration");

        // Down restores empty Employee/EmployeeType tables with FK and defaults User.UserType to 1 (Customer).
        await db.MigrateToAsync(batch72);
        (await db.ScalarAsync<int>(schemaCountSql)).Should().Be(3);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Employee]")).Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [EmployeeType]")).Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [User] WHERE [UserType] = 1")).Should().Be(2,
            "all existing users restore with default UserType = 1 (Customer)");
        (await db.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.foreign_keys WHERE name IN ('FK_Employee_EmployeeType_EmployeeTypeId','FK_Employee_User_UserId')"))
            .Should().Be(2);

        await db.MigrateToAsync(batch73);
        (await db.ScalarAsync<int>(schemaCountSql)).Should().Be(0, "re-apply after rollback succeeds cleanly");
    }

    /// <summary>
    /// Batch 74 — <c>Phase15_Batch74_OrderReceipt</c>. Up creates <c>dbo.OrderReceiptSequence</c> starting strictly
    /// after <c>MAX(InvoiceId)</c>, preserves legacy <c>InvoiceNumber</c> values, backfills shipping/discount/subtotal
    /// and reversed statuses, and keeps VAT fields at zero. Down restores Credited rows to Paid and removes sequence/columns cleanly.
    /// </summary>
    [Fact]
    public async Task Batch74_OrderReceipt_StartsSequenceAfterMaxIdKeepsLegacyNumbersAndRollsBack()
    {
        const string batch73 = "20261212124158_Phase15_Batch73_RemoveEmployeeModule";
        const string batch74 = "20261213053638_Phase15_Batch74_OrderReceipt";

        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);
        await db.MigrateToAsync(batch73);

        // Seed 2 orders and a legacy Invoice at InvoiceId = 5 (with identity insert) to verify sequence starts at 6.
        await db.ExecuteAsync(@"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [User] ([FirstName],[LastName],[PasswordHash],[IsActive],[PhoneNumber],[SecurityStamp],[FailedLoginAttempts],[CreatedOn],[ModifiedOn])
VALUES ('B74','User','h',1,'09127400001','s',0,@now,@now);
DECLARE @u int = SCOPE_IDENTITY();
INSERT INTO [Customer] ([UserId],[CreatedOn],[ModifiedOn]) VALUES (@u,@now,@now);
DECLARE @c int = SCOPE_IDENTITY();
INSERT INTO [Order] ([OrderNumber],[OrderDate],[TotalAmount],[Status],[ShippingCost],[DiscountAmount],[ShippingFullName],[ShippingAddress],[ShippingPhoneNumber],[CustomerId],[CouponQuotaRefunded],[CreatedOn],[ModifiedOn])
VALUES ('OS00000001',@now,950,4,50,100,'B74','Addr','09127400001',@c,0,@now,@now),
       ('OS00000002',@now,500,5,0,0,'B74','Addr','09127400001',@c,0,@now,@now);
DECLARE @o1 int = (SELECT [OrderId] FROM [Order] WHERE [OrderNumber] = 'OS00000001');
DECLARE @o2 int = (SELECT [OrderId] FROM [Order] WHERE [OrderNumber] = 'OS00000002');
SET IDENTITY_INSERT [Invoice] ON;
INSERT INTO [Invoice] ([InvoiceId],[OrderId],[InvoiceNumber],[InvoiceDate],[SubTotalAmount],[TaxAmount],[DiscountAmount],[TotalAmount],[Status],[CreatedOn],[ModifiedOn])
VALUES (5,@o1,'INV-OLD-5',@now,950,0,0,950,0,@now,@now),
       (2,@o2,'INV-OLD-2',@now,500,0,0,500,1,@now,@now);
SET IDENTITY_INSERT [Invoice] OFF;
");

        await db.MigrateToAsync(batch74);

        // Sequence starts strictly after MAX(InvoiceId) = 5 -> 6, then 7.
        (await db.ScalarAsync<long>("SELECT NEXT VALUE FOR [dbo].[OrderReceiptSequence]")).Should().Be(6L);
        (await db.ScalarAsync<long>("SELECT NEXT VALUE FOR [dbo].[OrderReceiptSequence]")).Should().Be(7L);

        // Legacy invoice numbers preserved; subtotal/shipping/discount backfilled; cancelled/credited backfilled; VAT = 0.
        (await db.ScalarAsync<string>("SELECT [InvoiceNumber] FROM [Invoice] WHERE [InvoiceId] = 5")).Should().Be("INV-OLD-5");
        (await db.ScalarAsync<decimal>("SELECT [SubTotalAmount] FROM [Invoice] WHERE [InvoiceId] = 5")).Should().Be(1000m);
        (await db.ScalarAsync<decimal>("SELECT [DiscountAmount] FROM [Invoice] WHERE [InvoiceId] = 5")).Should().Be(100m);
        (await db.ScalarAsync<decimal>("SELECT [ShippingAmount] FROM [Invoice] WHERE [InvoiceId] = 5")).Should().Be(50m);
        (await db.ScalarAsync<decimal>("SELECT [VatAmount] + [VatRate] FROM [Invoice] WHERE [InvoiceId] = 5")).Should().Be(0m);
        (await db.ScalarAsync<int>("SELECT [Status] FROM [Invoice] WHERE [InvoiceId] = 5")).Should().Be(3, "cancelled order cancels unpaid receipt");
        (await db.ScalarAsync<int>("SELECT [Status] FROM [Invoice] WHERE [InvoiceId] = 2")).Should().Be(4, "returned paid order credits receipt");
        (await db.ScalarAsync<decimal>("SELECT [CreditedAmount] FROM [Invoice] WHERE [InvoiceId] = 2")).Should().Be(500m);

        // Down restores Credited -> Paid and removes sequence + new columns cleanly without losing invoices.
        await db.MigrateToAsync(batch73);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.sequences WHERE name = 'OrderReceiptSequence'")).Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Invoice]")).Should().Be(2);
        (await db.ScalarAsync<int>("SELECT [Status] FROM [Invoice] WHERE [InvoiceId] = 2")).Should().Be(1);

        await db.MigrateToAsync(batch74);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.sequences WHERE name = 'OrderReceiptSequence'")).Should().Be(1);
    }

    private const string Batch71SeedSql = @"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [User] (FirstName,LastName,PasswordHash,UserType,IsActive,PhoneNumber,SecurityStamp,FailedLoginAttempts,CreatedOn,ModifiedOn)
VALUES ('B71','User','h',0,1,'09127100001','s',0,@now,@now);
DECLARE @u int = SCOPE_IDENTITY();
INSERT INTO [Customer] ([UserId],[CreatedOn],[ModifiedOn]) VALUES (@u,@now,@now);
DECLARE @c int = SCOPE_IDENTITY();
INSERT INTO [Order] ([OrderNumber],[OrderDate],[TotalAmount],[Status],[ShippingFullName],[ShippingAddress],[ShippingPhoneNumber],[CustomerId],[CouponQuotaRefunded],[CreatedOn],[ModifiedOn])
VALUES (N'OSB7100001',@now,100,0,'B71','Addr','09127100001',@c,0,@now,@now);
DECLARE @o int = SCOPE_IDENTITY();
INSERT INTO [Invoice] ([OrderId],[InvoiceNumber],[InvoiceDate],[SubTotalAmount],[TaxAmount],[DiscountAmount],[TotalAmount],[Status],[CreatedOn],[ModifiedOn])
VALUES (@o,'INV-B71',@now,100,0,0,100,0,@now,@now);
DECLARE @i int = SCOPE_IDENTITY();
INSERT INTO [Payment] ([Amount],[PaymentDate],[Gateway],[State],[LastStateChangedAtUtc],[InvoiceId],[OrderId],[TransactionId],[IsActive],[PaymentMethod],[CreatedOn],[ModifiedOn])
VALUES (100,@now,0,2,@now,@i,@o,'B71-TX',1,0,@now,@now);
INSERT INTO [UserSessions] ([Id],[UserId],[DeviceId],[CreatedAtUtc],[LastActivityUtc],[AbsoluteExpiryUtc],[Status])
VALUES (NEWID(),@u,'dev-b71',@now,@now,DATEADD(day,7,@now),1);
DECLARE @s uniqueidentifier = (SELECT [Id] FROM [UserSessions] WHERE [DeviceId] = 'dev-b71');
INSERT INTO [RefreshToken] ([TokenIdentifier],[TokenHash],[FamilyCreatedAt],[AbsoluteExpiry],[SessionId],[UserId],[CreatedAt],[ExpiryDate],[IsRevoked])
VALUES ('B71-IDENT','legacy-bcrypt-hash',@now,DATEADD(day,30,@now),@s,@u,@now,DATEADD(day,7,@now),0);
";

    /// <summary>
    /// اسکیمای Batch 44 (پس از <see cref="Batch44SeedSql"/>): یک کوپن، بدهی ۵۰۰ که ۲۰۰ آن با کد Batch 44 تسویه شده، و سفارش
    /// پرداخت‌نشده با گروه Pending (اقلام ۱۰۰۰، سهم کوپن ۱۰۰، سهم ارسال ۵۰، سهم قدیمی ۸۵۰).
    /// </summary>
    private const string Batch45SeedSql = @"
DECLARE @now datetime2 = SYSUTCDATETIME();
DECLARE @s int = (SELECT [SellerId] FROM [Seller] WHERE [StoreName] = N'B44 Store');
DECLARE @cu int = (SELECT c.[CustomerId] FROM [Customer] c JOIN [User] u ON u.[UserId] = c.[UserId] WHERE u.[PhoneNumber] = '09124400002');
INSERT INTO [Coupon] (Code,DiscountPercentage,IsActive,UsedCount,CreatedOn,ModifiedOn) VALUES (N'B45-COUPON',10,1,0,@now,@now);
INSERT INTO [SellerDebt] (SellerId,OriginalAmount,SettledAmount,Reason,CreatedAtUtc,IsSettled,CreatedOn,ModifiedOn) VALUES (@s,500,200,'B45-PARTLY','2026-11-10',0,@now,@now);
INSERT INTO [Order] (OrderDate,TotalAmount,Status,ShippingCost,DiscountAmount,ShippingFullName,ShippingAddress,ShippingPhoneNumber,CustomerId,CouponQuotaRefunded,CreatedOn,ModifiedOn) VALUES (@now,950,0,50,100,'B','Addr','09124400002',@cu,0,@now,@now);
DECLARE @o int = SCOPE_IDENTITY();
INSERT INTO [OrderSellerGroup] (OrderId,SellerId,SubTotal,CommissionRate,CommissionAmount,DiscountAmount,ShippingCostShare,SellerPayable,Status,CreatedOn,ModifiedOn) VALUES (@o,@s,1000,10,0,100,50,850,0,@now,@now);
";

    // ==================== Phase 15 Batch 92 — Notification Outbox ====================

    [Fact]
    public async Task Phase15_Batch92_Outbox_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261213053638_Phase15_Batch74_OrderReceipt");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'OutboxMessage'"))
            .Should().Be(0);

        await db.MigrateToAsync("20261213123001_Phase15_Batch92_Outbox");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'OutboxMessage'"))
            .Should().Be(1, "Batch 92 creates the OutboxMessage table");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_OutboxMessage_DeduplicationKey' AND is_unique = 1"))
            .Should().Be(1, "DeduplicationKey must have a unique index");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_OutboxMessage_Status_NextAttemptAtUtc'"))
            .Should().Be(1, "Status + NextAttemptAtUtc index must exist for dispatcher polling");

        await db.MigrateToAsync("20261213053638_Phase15_Batch74_OrderReceipt");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'OutboxMessage'"))
            .Should().Be(0, "Rollback must drop OutboxMessage cleanly");
    }

    // ==================== Phase 16 Batch 94 — StoreSettings & Dual Mode ====================

    [Fact]
    public async Task Phase16_Batch94_StoreSettingsAndMode_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261213123001_Phase15_Batch92_Outbox");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'StoreSettings'"))
            .Should().Be(0);

        await db.MigrateToAsync("20261216092611_Phase16_Batch94_StoreSettingsAndMode");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'StoreSettings'"))
            .Should().Be(1, "Batch 94 creates StoreSettings table");
        (await db.ScalarAsync<int>("SELECT [StoreMode] FROM [StoreSettings] WHERE [Id] = 1"))
            .Should().Be(1, "default StoreSettings row must be seeded in Marketplace mode for backwards compatibility");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'UX_Seller_SingleStoreDefault' AND is_unique = 1"))
            .Should().Be(1, "filtered unique index must enforce at most one default store seller");

        await db.MigrateToAsync("20261213123001_Phase15_Batch92_Outbox");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'StoreSettings'"))
            .Should().Be(0, "Rollback must drop StoreSettings cleanly");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Seller') AND name = 'IsStoreDefault'"))
            .Should().Be(0, "Rollback must drop Seller.IsStoreDefault cleanly");
    }

    // ==================== Phase 16 Batch 95 — Nested Categories & SEO Slugs ====================

    [Fact]
    public async Task Phase16_Batch95_NestedCategories_BackfillsSlugPathAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261216092611_Phase16_Batch94_StoreSettingsAndMode");
        await db.ExecuteAsync(@"
DECLARE @now datetime2 = SYSUTCDATETIME();
INSERT INTO [ProductCategory] ([CategoryName], [IsActive], [CreatedOn], [ModifiedOn]) VALUES (N'B95-Cat-1', 1, @now, @now);
DECLARE @c1 int = SCOPE_IDENTITY();
INSERT INTO [ProductCategory] ([CategoryName], [IsActive], [CreatedOn], [ModifiedOn]) VALUES (N'B95-Cat-2', 1, @now, @now);
INSERT INTO [ProductSubcategory] ([SubcategoryName], [CategoryId], [IsActive], [CreatedOn], [ModifiedOn]) VALUES (N'B95-Sub-1', @c1, 1, @now, @now);
DECLARE @s1 int = SCOPE_IDENTITY();
INSERT INTO [Product] ([Name], [Slug], [Unit], [SubcategoryId], [IsActive], [AverageRating], [ReviewCount], [CreatedOn], [ModifiedOn])
VALUES (N'B95-Prod-1', N'b95-prod-1', 0, @s1, 1, 0, 0, @now, @now);");

        await db.MigrateToAsync("20261216095436_Phase16_Batch95_NestedCategories");

        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [ProductCategory] WHERE [Slug] LIKE 'category-%' AND [MaterializedPath] LIKE '/%/'"))
            .Should().Be(2, "existing categories must receive unique slugs and materialized paths");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [Product] WHERE [Slug] = N'b95-prod-1' AND [CategoryId] IS NOT NULL"))
            .Should().Be(1, "existing products must be backfilled with CategoryId from Subcategory");

        await db.MigrateToAsync("20261216092611_Phase16_Batch94_StoreSettingsAndMode");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.ProductCategory') AND name = 'ParentCategoryId'"))
            .Should().Be(0, "Rollback must drop nested category columns cleanly");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM [ProductCategory]"))
            .Should().Be(2, "Rollback must preserve existing categories");
    }

    // ==================== Phase 16 Batch 96 — Attribute Templates & Product Specs ====================

    [Fact]
    public async Task Phase16_Batch96_AttributeTemplatesAndSpecs_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261216095436_Phase16_Batch95_NestedCategories");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('AttributeDefinition','AttributeOption','CategoryAttribute','ProductSpecValue')"))
            .Should().Be(0);

        await db.MigrateToAsync("20261216103117_Phase16_Batch96_AttributeTemplatesAndSpecs");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('AttributeDefinition','AttributeOption','CategoryAttribute','ProductSpecValue')"))
            .Should().Be(4, "Batch 96 creates all 4 attribute template and spec tables");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_AttributeDefinition_Code' AND is_unique = 1"))
            .Should().Be(1);

        await db.MigrateToAsync("20261216095436_Phase16_Batch95_NestedCategories");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('AttributeDefinition','AttributeOption','CategoryAttribute','ProductSpecValue')"))
            .Should().Be(0, "Rollback must drop all 4 tables cleanly");
    }

    // ==================== Phase 16 Batch 97 — Rich Catalog, Variant Images & Compare-At Pricing ====================

    [Fact]
    public async Task Phase16_Batch97_RichCatalogVariantImagesAndPricing_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261216103117_Phase16_Batch96_AttributeTemplatesAndSpecs");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.SellerProduct') AND name = 'CompareAtPrice'"))
            .Should().Be(0);

        await db.MigrateToAsync("20261216105012_Phase16_Batch97_RichCatalogVariantImagesAndPricing");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.SellerProduct') AND name IN ('CompareAtPrice','SaleStartsAtUtc','SaleEndsAtUtc')"))
            .Should().Be(3);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.ProductImage') AND name = 'VariantId'"))
            .Should().Be(1);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.ProductVariant') AND name IN ('WeightGrams','LengthCm','WidthCm','HeightCm')"))
            .Should().Be(4);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.Product') AND name IN ('ShortDescription','FullDescription','MetaTitle','MetaDescription','SizeGuideOrSpecJson','NormalizedSearchText')"))
            .Should().Be(6);

        await db.MigrateToAsync("20261216103117_Phase16_Batch96_AttributeTemplatesAndSpecs");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.SellerProduct') AND name = 'CompareAtPrice'"))
            .Should().Be(0, "Rollback must drop CompareAtPrice cleanly");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.ProductImage') AND name = 'VariantId'"))
            .Should().Be(0, "Rollback must drop ProductImage.VariantId cleanly");
    }

    // ==================== Phase 16 Batch 98 — Storefront CMS, Wishlist & Stock Alerts ====================

    [Fact]
    public async Task Phase16_Batch98_StorefrontCmsAndEngagement_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261216105012_Phase16_Batch97_RichCatalogVariantImagesAndPricing");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('StoreBanner','StaticPage','NavigationMenuItem','WishlistItem','StockAlertSubscription')"))
            .Should().Be(0);

        await db.MigrateToAsync("20261216111950_Phase16_Batch98_StorefrontCmsAndEngagement");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('StoreBanner','StaticPage','NavigationMenuItem','WishlistItem','StockAlertSubscription')"))
            .Should().Be(5, "Batch 98 creates all 5 storefront CMS and engagement tables");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'UX_StockAlert_ActivePerPhoneVariant' AND is_unique = 1"))
            .Should().Be(1);

        await db.MigrateToAsync("20261216105012_Phase16_Batch97_RichCatalogVariantImagesAndPricing");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('StoreBanner','StaticPage','NavigationMenuItem','WishlistItem','StockAlertSubscription')"))
            .Should().Be(0, "Rollback must drop all 5 tables cleanly");
    }

    // ==================== Phase 17 Batch 101 — Merchandising (Collections, Tags, Related) ====================

    [Fact]
    public async Task Phase17_Batch101_MerchandisingCollectionsTagsRelations_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261216111950_Phase16_Batch98_StorefrontCmsAndEngagement");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ProductCollection','ProductCollectionItem','ProductTag','ProductTagLink','ProductRelation')"))
            .Should().Be(0);

        await db.MigrateToAsync("20261220074359_Phase17_Batch101_MerchandisingCollectionsTagsRelations");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ProductCollection','ProductCollectionItem','ProductTag','ProductTagLink','ProductRelation')"))
            .Should().Be(5, "Batch 101 creates all 5 merchandising tables");

        await db.MigrateToAsync("20261216111950_Phase16_Batch98_StorefrontCmsAndEngagement");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ProductCollection','ProductCollectionItem','ProductTag','ProductTagLink','ProductRelation')"))
            .Should().Be(0, "Rollback must drop all 5 merchandising tables cleanly");
    }

    // ==================== Phase 17 Batch 102 — Product Questions & Answers ====================

    [Fact]
    public async Task Phase17_Batch102_ProductQuestionsAndAnswers_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261220074359_Phase17_Batch101_MerchandisingCollectionsTagsRelations");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ProductQuestion','ProductAnswer')"))
            .Should().Be(0);

        await db.MigrateToAsync("20261220080738_Phase17_Batch102_ProductQuestionsAndAnswers");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ProductQuestion','ProductAnswer')"))
            .Should().Be(2, "Batch 102 creates ProductQuestion and ProductAnswer tables");

        await db.MigrateToAsync("20261220074359_Phase17_Batch101_MerchandisingCollectionsTagsRelations");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ProductQuestion','ProductAnswer')"))
            .Should().Be(0, "Rollback must drop ProductQuestion and ProductAnswer cleanly");
    }

    // ==================== Phase 17 Batch 103 — Targeted Coupons, Shipping Zones & Price Tiers ====================

    [Fact]
    public async Task Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261220080738_Phase17_Batch102_ProductQuestionsAndAnswers");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ShippingMethodZone','SellerProductPriceTier')"))
            .Should().Be(0);

        await db.MigrateToAsync("20261220083519_Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ShippingMethodZone','SellerProductPriceTier')"))
            .Should().Be(2, "Batch 103 creates ShippingMethodZone and SellerProductPriceTier tables");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Coupon') AND name IN ('CategoryId','BrandId','ProductId','FirstOrderOnly')"))
            .Should().Be(4, "Batch 103 adds targeting and FirstOrderOnly columns to Coupon");

        await db.MigrateToAsync("20261220080738_Phase17_Batch102_ProductQuestionsAndAnswers");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('ShippingMethodZone','SellerProductPriceTier')"))
            .Should().Be(0, "Rollback must drop ShippingMethodZone and SellerProductPriceTier cleanly");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Coupon') AND name IN ('CategoryId','BrandId','ProductId','FirstOrderOnly')"))
            .Should().Be(0);
    }

    // ==================== Phase 17 Batch 105 — Customer Wallet & Order Status Timeline ====================

    [Fact]
    public async Task Phase17_Batch105_WalletAndOrderTimeline_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261220083519_Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('Wallet','WalletTransaction','OrderStatusHistory')"))
            .Should().Be(0);

        await db.MigrateToAsync("20261220092559_Phase17_Batch105_WalletAndOrderTimeline");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('Wallet','WalletTransaction','OrderStatusHistory')"))
            .Should().Be(3, "Batch 105 creates Wallet, WalletTransaction, and OrderStatusHistory tables");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Order') AND name IN ('WalletAmountUsed','WalletRefunded')"))
            .Should().Be(2, "Batch 105 adds WalletAmountUsed and WalletRefunded columns to Order");

        await db.MigrateToAsync("20261220083519_Phase17_Batch103_TargetedCouponsShippingZonesAndPriceTiers");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name IN ('Wallet','WalletTransaction','OrderStatusHistory')"))
            .Should().Be(0, "Rollback must drop Wallet, WalletTransaction, and OrderStatusHistory cleanly");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Order') AND name IN ('WalletAmountUsed','WalletRefunded')"))
            .Should().Be(0);
    }

    // ==================== Phase 17 Batch 108 — Contact Messages & Alternative Payments (COD / Bank Transfer) ====================

    [Fact]
    public async Task Phase17_Batch108_ContactAndAlternativePayments_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261220092559_Phase17_Batch105_WalletAndOrderTimeline");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'ContactMessage'"))
            .Should().Be(0);

        await db.MigrateToAsync("20261220110749_Phase17_Batch108_ContactAndAlternativePayments");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'ContactMessage'"))
            .Should().Be(1, "Batch 108 creates ContactMessage table");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('StoreSettings') AND name IN ('EnableCod','EnableBankTransfer','BankTransferInstructions')"))
            .Should().Be(3);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Order') AND name IN ('PaymentMethod','BankTransferReceiptReference','BankTransferReceiptUrl','BankTransferSubmittedAtUtc')"))
            .Should().Be(4);

        await db.MigrateToAsync("20261220092559_Phase17_Batch105_WalletAndOrderTimeline");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'ContactMessage'"))
            .Should().Be(0, "Rollback must drop ContactMessage cleanly");
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('StoreSettings') AND name IN ('EnableCod','EnableBankTransfer','BankTransferInstructions')"))
            .Should().Be(0);
        (await db.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Order') AND name IN ('PaymentMethod','BankTransferReceiptReference','BankTransferReceiptUrl','BankTransferSubmittedAtUtc')"))
            .Should().Be(0);
    }

    // ==================== Phase 17 Batch 112 — Revoke Seller orders.read IDOR ====================

    [Fact]
    public async Task Phase17_Batch112_RevokeSellerOrdersRead_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261220110749_Phase17_Batch108_ContactAndAlternativePayments");
        const string sellerOrdersReadSql = @"
            SELECT COUNT(*) FROM [RolePermission] rp
            INNER JOIN [Role] r ON r.[RoleId] = rp.[RoleId]
            INNER JOIN [Permission] p ON p.[PermissionId] = rp.[PermissionId]
            WHERE r.[Code] = N'Seller' AND p.[Code] = N'orders.read'";
        const string managerOrdersReadSql = @"
            SELECT COUNT(*) FROM [RolePermission] rp
            INNER JOIN [Role] r ON r.[RoleId] = rp.[RoleId]
            INNER JOIN [Permission] p ON p.[PermissionId] = rp.[PermissionId]
            WHERE r.[Code] = N'Manager' AND p.[Code] = N'orders.read'";

        (await db.ScalarAsync<int>(sellerOrdersReadSql)).Should().Be(1);

        await db.MigrateToAsync("20261221053241_Phase17_Batch112_RevokeSellerOrdersRead");
        (await db.ScalarAsync<int>(sellerOrdersReadSql)).Should().Be(0, "Batch 112 revokes platform-wide orders.read from Seller");
        (await db.ScalarAsync<int>(managerOrdersReadSql)).Should().Be(1, "Manager retains orders.read");

        await db.MigrateToAsync("20261220110749_Phase17_Batch108_ContactAndAlternativePayments");
        (await db.ScalarAsync<int>(sellerOrdersReadSql)).Should().Be(1, "Rollback restores Seller orders.read idempotently");
    }

    // ==================== Phase 17 Batch 113 — Harden Delete Behaviors (Restrict) ====================

    [Fact]
    public async Task Phase17_Batch113_HardenDeleteBehaviors_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261221053241_Phase17_Batch112_RevokeSellerOrdersRead");

        await db.MigrateToAsync("20261221070853_Phase17_Batch113_HardenDeleteBehaviors");
        const string restrictCountSql = @"
            SELECT COUNT(*) FROM sys.foreign_keys
            WHERE name IN (
                'FK_Address_User_UserId',
                'FK_CartItem_ProductVariant_VariantId',
                'FK_OrderItem_Order_OrderId',
                'FK_SellerProduct_Seller_SellerId'
            ) AND delete_referential_action = 0";

        (await db.ScalarAsync<int>(restrictCountSql))
            .Should().Be(4, "Batch 113 sets all 4 FKs to NO_ACTION/Restrict");

        await db.MigrateToAsync("20261221053241_Phase17_Batch112_RevokeSellerOrdersRead");
        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.foreign_keys
            WHERE name IN ('FK_Address_User_UserId','FK_OrderItem_Order_OrderId','FK_SellerProduct_Seller_SellerId')
              AND delete_referential_action = 1"))
            .Should().Be(3, "Rollback restores prior Cascade actions");
    }

    // ==================== Phase 17 Batch 114 — ReturnRequest RowVersion & LedgerTransaction ReturnRequestId ====================

    [Fact]
    public async Task Phase17_Batch114_ReturnConcurrencyAndLedgerIdempotency_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261221070853_Phase17_Batch113_HardenDeleteBehaviors");
        await db.MigrateToAsync("20261221083058_Phase17_Batch114_ReturnConcurrencyAndLedgerIdempotency");

        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.columns
            WHERE (object_id = OBJECT_ID('ReturnRequest') AND name = 'RowVersion')
               OR (object_id = OBJECT_ID('LedgerTransaction') AND name = 'ReturnRequestId')"))
            .Should().Be(2, "Batch 114 adds ReturnRequest.RowVersion and LedgerTransaction.ReturnRequestId");

        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.indexes
            WHERE object_id = OBJECT_ID('LedgerTransaction')
              AND name = 'IX_LedgerTransaction_Kind_ReturnRequestId'
              AND is_unique = 1"))
            .Should().Be(1, "Filtered unique index enforces one ledger entry per (Kind, ReturnRequestId)");

        await db.MigrateToAsync("20261221070853_Phase17_Batch113_HardenDeleteBehaviors");

        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.columns
            WHERE (object_id = OBJECT_ID('ReturnRequest') AND name = 'RowVersion')
               OR (object_id = OBJECT_ID('LedgerTransaction') AND name = 'ReturnRequestId')"))
            .Should().Be(0, "Rollback removes Batch 114 columns");
    }

    // ==================== Phase 17 Batch 115 — Optional Product SubcategoryId ====================

    [Fact]
    public async Task Phase17_Batch115_OptionalProductSubcategory_AppliesGuardsNullAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261221083058_Phase17_Batch114_ReturnConcurrencyAndLedgerIdempotency");
        await db.MigrateToAsync("20261221091816_Phase17_Batch115_OptionalProductSubcategory");

        (await db.ScalarAsync<int>(@"
            SELECT is_nullable FROM sys.columns
            WHERE object_id = OBJECT_ID('Product') AND name = 'SubcategoryId'"))
            .Should().Be(1, "Batch 115 makes Product.SubcategoryId nullable");

        await db.MigrateToAsync("20261221083058_Phase17_Batch114_ReturnConcurrencyAndLedgerIdempotency");

        (await db.ScalarAsync<int>(@"
            SELECT is_nullable FROM sys.columns
            WHERE object_id = OBJECT_ID('Product') AND name = 'SubcategoryId'"))
            .Should().Be(0, "Rollback restores NOT NULL Product.SubcategoryId");
    }

    // ==================== Phase 18 Batch 118 — Exchange Rates & Proxy Orders ====================

    [Fact]
    public async Task Phase18_Batch118_ExchangeRatesAndProxyOrders_AppliesAndRollsBack()
    {
        await using var db = await MigrationTestDatabase.CreateAsync(_server.MasterConnectionString);

        await db.MigrateToAsync("20261221091816_Phase17_Batch115_OptionalProductSubcategory");
        await db.MigrateToAsync("20261222064430_Phase18_Batch118_ExchangeRatesAndProxyOrders");

        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.tables
            WHERE name IN ('ExchangeRate','ExchangeRateHistory','ProxyOrderSettings','ProxyOrder','ProxyOrderStatusHistory')"))
            .Should().Be(5, "Batch 118 creates FX and proxy order tables");

        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.columns
            WHERE object_id = OBJECT_ID('StoreSettings') AND name = 'EnableProxyOrders'"))
            .Should().Be(1, "Batch 118 adds opt-in EnableProxyOrders flag to StoreSettings");

        await db.MigrateToAsync("20261221091816_Phase17_Batch115_OptionalProductSubcategory");

        (await db.ScalarAsync<int>(@"
            SELECT COUNT(*) FROM sys.tables
            WHERE name IN ('ExchangeRate','ExchangeRateHistory','ProxyOrderSettings','ProxyOrder','ProxyOrderStatusHistory')"))
            .Should().Be(0, "Rollback removes Batch 118 tables cleanly");
    }
}