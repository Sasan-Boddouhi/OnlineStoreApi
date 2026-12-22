using Application.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Collections.Generic;

namespace DataLayer.Context
{
    public class AppDbContext : DbContext
    {
        /// <summary>Batch 44: ستون محاسبه‌شده (سایه) که برای انبار پلتفرم (SellerId = NULL) برابر ۱ است.</summary>
        public const string PlatformWarehouseFlagColumn = "IsPlatform";

        /// <summary>Batch 44: ایندکس یکتای «حداکثر یک انبار پلتفرم».</summary>
        public const string SinglePlatformWarehouseIndex = "UX_Warehouse_SinglePlatform";

        private readonly IEnumerable<ISaveChangesInterceptor> _interceptors;

        public AppDbContext(DbContextOptions<AppDbContext> options, IEnumerable<ISaveChangesInterceptor> interceptors)
            : base(options)
        {
            _interceptors = interceptors;
        }

        // ------------------- DbSets -------------------
        public DbSet<User> User { get; set; }
        public DbSet<Customer> Customer { get; set; }
        public DbSet<Address> Address { get; set; }
        public DbSet<City> City { get; set; }
        public DbSet<Province> Province { get; set; }
        public DbSet<Product> Product { get; set; }
        public DbSet<ProductCategory> ProductCategory { get; set; }
        public DbSet<ProductSubcategory> ProductSubcategory { get; set; }
        public DbSet<Warehouse> Warehouse { get; set; }
        public DbSet<Inventory> Inventory { get; set; }
        public DbSet<Order> Order { get; set; }
        public DbSet<OrderItem> OrderItem { get; set; }
        public DbSet<Invoice> Invoice { get; set; }
        public DbSet<Payment> Payment { get; set; }
        public DbSet<RefreshTokenEntity> RefreshToken { get; set; }
        public DbSet<UserSession> UserSession { get; set; }

        // RBAC (Phase 1)
        public DbSet<Role> Role { get; set; }
        public DbSet<Permission> Permission { get; set; }
        public DbSet<RolePermission> RolePermission { get; set; }
        public DbSet<UserRole> UserRole { get; set; }
        public DbSet<AuditLog> AuditLog { get; set; }

        // Marketplace (Phase 2)
        public DbSet<Seller> Seller { get; set; }
        public DbSet<SellerBankAccount> SellerBankAccount { get; set; }
        public DbSet<SellerProduct> SellerProduct { get; set; }

        // Financials & Order Splitting (Phase 3)
        public DbSet<OrderSellerGroup> OrderSellerGroup { get; set; }
        public DbSet<SellerPayout> SellerPayout { get; set; }

        // Phase 4 — سبد خرید
        public DbSet<Cart> Cart { get; set; }
        public DbSet<CartItem> CartItem { get; set; }

        // Phase 6 — تنوع و ویژگی‌ها
        public DbSet<ProductVariant> ProductVariant { get; set; }
        public DbSet<ProductAttribute> ProductAttribute { get; set; }
        public DbSet<ProductAttributeValue> ProductAttributeValue { get; set; }

        // Phase 5 — رسانه و نظرات
        public DbSet<ProductImage> ProductImage { get; set; }
        public DbSet<ProductReview> ProductReview { get; set; }
        public DbSet<SellerReview> SellerReview { get; set; }

        // M7.10 — بازرگانی و تخفیفات
        public DbSet<ShippingMethod> ShippingMethod { get; set; }
        public DbSet<Coupon> Coupon { get; set; }
        public DbSet<Brand> Brand { get; set; }

        // M7.12 — بدهی و مطالبات فروشنده
        public DbSet<SellerDebt> SellerDebt { get; set; }

        // Batch 51 — دفتر مالی الحاقی
        public DbSet<LedgerTransaction> LedgerTransaction { get; set; }
        public DbSet<LedgerLine> LedgerLine { get; set; }

        // Batch 46 — کدهای یک‌بار مصرف پیامکی
        public DbSet<OtpCode> OtpCode { get; set; }

        // Batch 64 — درخواست‌های مرجوعی (بسته‌به‌بسته)
        public DbSet<ReturnRequest> ReturnRequest { get; set; }
        public DbSet<ReturnRequestItem> ReturnRequestItem { get; set; }

        // Batch 92 — صف خروجی اعلان‌ها (Transactional Outbox)
        public DbSet<OutboxMessage> OutboxMessage { get; set; }

        // Phase 16 (Batch 94) — تنظیمات پویای فروشگاه و حالت دوگانه
        public DbSet<StoreSettings> StoreSettings { get; set; }

        // Phase 16 (Batch 96) — قالب ویژگی‌های دسته‌بندی و مشخصات فنی محصول
        public DbSet<AttributeDefinition> AttributeDefinition { get; set; }
        public DbSet<AttributeOption> AttributeOption { get; set; }
        public DbSet<CategoryAttribute> CategoryAttribute { get; set; }
        public DbSet<ProductSpecValue> ProductSpecValue { get; set; }

        // Phase 16 (Batch 98) — CMS سبک ویترین، علاقه‌مندی‌ها و اطلاع‌رسانی موجودشدن کالا
        public DbSet<StoreBanner> StoreBanner { get; set; }
        public DbSet<StaticPage> StaticPage { get; set; }
        public DbSet<NavigationMenuItem> NavigationMenuItem { get; set; }
        public DbSet<WishlistItem> WishlistItem { get; set; }
        public DbSet<StockAlertSubscription> StockAlertSubscription { get; set; }

        // Phase 17 (Batch 101) — کالکشن‌ها، برچسب‌ها و کالاهای مرتبط/مکمل
        public DbSet<ProductCollection> ProductCollection { get; set; }
        public DbSet<ProductCollectionItem> ProductCollectionItem { get; set; }
        public DbSet<ProductTag> ProductTag { get; set; }
        public DbSet<ProductTagLink> ProductTagLink { get; set; }
        public DbSet<ProductRelation> ProductRelation { get; set; }

        // Phase 17 (Batch 102) — پرسش و پاسخ کالا
        public DbSet<ProductQuestion> ProductQuestion { get; set; }
        public DbSet<ProductAnswer> ProductAnswer { get; set; }

        // Phase 17 (Batch 103) — تعرفهٔ استانی ارسال و قیمت‌گذاری پلکانی عمده‌فروشی
        public DbSet<ShippingMethodZone> ShippingMethodZone { get; set; }
        public DbSet<SellerProductPriceTier> SellerProductPriceTier { get; set; }

        // Phase 17 (Batch 105) — کیف پول مشتری و خط زمانی وضعیت سفارش
        public DbSet<Wallet> Wallet { get; set; }
        public DbSet<WalletTransaction> WalletTransaction { get; set; }
        public DbSet<OrderStatusHistory> OrderStatusHistory { get; set; }

        // Phase 17 (Batch 108) — پیام‌های فرم تماس با ما
        public DbSet<ContactMessage> ContactMessage { get; set; }

        // Phase 18 (Batch 118) — نرخ ارز و سفارش‌های خرید با لینک از خارج (ماژول اختیاری)
        public DbSet<ExchangeRate> ExchangeRate { get; set; }
        public DbSet<ExchangeRateHistory> ExchangeRateHistory { get; set; }
        public DbSet<ProxyOrderSettings> ProxyOrderSettings { get; set; }
        public DbSet<ProxyOrder> ProxyOrder { get; set; }
        public DbSet<ProxyOrderStatusHistory> ProxyOrderStatusHistory { get; set; }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            foreach (var interceptor in _interceptors)
                optionsBuilder.AddInterceptors(interceptor);

            base.OnConfiguring(optionsBuilder);
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            // Batch 55 (API-01): هر DateTime/DateTime? در مدل همیشه UTC خوانده و نوشته می‌شود.
            // تبدیل مدل‌سطح است و نگاشت ستون را عوض نمی‌کند (بدون تغییر اسکیما).
            configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeValueConverter>();
            configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeValueConverter>();

            base.ConfigureConventions(configurationBuilder);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // ------------------- Indexes -------------------
            modelBuilder.Entity<User>().HasIndex(u => u.PhoneNumber).IsUnique();
            modelBuilder.Entity<Product>().HasIndex(p => p.Name);
            // Batch 61: اسلاگ یکتای سئو جای بارکدِ محصول را می‌گیرد (بارکد روی واریانت است).
            modelBuilder.Entity<Product>().HasIndex(p => p.Slug).IsUnique();
            modelBuilder.Entity<ProductCategory>().HasIndex(c => c.CategoryName).IsUnique();
            modelBuilder.Entity<ProductCategory>().HasIndex(c => c.Slug).IsUnique();
            modelBuilder.Entity<ProductCategory>().HasIndex(c => c.ParentCategoryId);
            modelBuilder.Entity<ProductCategory>().HasIndex(c => c.MaterializedPath);
            modelBuilder.Entity<ProductSubcategory>().HasIndex(sc => sc.SubcategoryName).IsUnique();
            // Phase 2: نام انبار به‌ازای فروشنده یکتاست، نه سراسری.
            modelBuilder.Entity<Warehouse>()
                .HasIndex(w => new { w.SellerId, w.Name })
                .IsUnique();

            // و برای انبارهای پلتفرم (SellerId NULL) نام باید همچنان یکتا بماند.
            // SQL Server در ایندکس یکتا NULLها را برابر می‌داند، اما ایندکس فیلترشده صریح‌تر و مطمئن‌تر است.
            modelBuilder.Entity<Warehouse>()
                .HasIndex(w => w.Name)
                .IsUnique()
                .HasFilter("[SellerId] IS NULL");

            // Batch 44 (پاسخ مالک به Batch 49b): حداکثر یک انبار پلتفرم. ستون محاسبه‌شدهٔ ذخیره‌شدهٔ IsPlatform برای همهٔ
            // انبارهای پلتفرم ۱ است و ایندکس یکتای فیلترشده روی آن دومی را رد می‌کند (هم SQL Server و هم SQLite تست‌ها؛
            // ایندکس یکتا روی خودِ SellerId در SQLite NULLها را متمایز می‌داند). ویژگی سایه است تا در نگاشت‌ها دیده نشود.
            modelBuilder.Entity<Warehouse>()
                .Property<bool>(PlatformWarehouseFlagColumn)
                .HasComputedColumnSql("CASE WHEN [SellerId] IS NULL THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END", stored: true);
            modelBuilder.Entity<Warehouse>()
                .HasIndex(PlatformWarehouseFlagColumn)
                .IsUnique()
                .HasFilter("[SellerId] IS NULL")
                .HasDatabaseName(SinglePlatformWarehouseIndex);
            modelBuilder.Entity<Order>().HasIndex(o => o.OrderDate);
            // Batch 62: شمارهٔ سفارش خوانا و یکتا.
            modelBuilder.Entity<Order>().HasIndex(o => o.OrderNumber).IsUnique();
            modelBuilder.Entity<Order>().HasIndex(o => o.CustomerId);
            modelBuilder.Entity<Order>().HasIndex(o => o.Status);
            modelBuilder.Entity<OrderItem>().HasIndex(oi => oi.OrderId);
            modelBuilder.Entity<OrderItem>().HasIndex(oi => oi.ProductId);
            modelBuilder.Entity<Invoice>().HasIndex(i => i.InvoiceNumber).IsUnique();
            modelBuilder.Entity<Invoice>().HasIndex(i => i.OrderId);
            modelBuilder.Entity<Invoice>().HasIndex(i => i.Status);
            modelBuilder.Entity<Address>().HasIndex(a => a.UserId);
            modelBuilder.Entity<Address>().HasIndex(a => a.CityId);
            modelBuilder.Entity<City>().HasIndex(c => c.ProvinceId);
            modelBuilder.Entity<Product>().HasIndex(p => p.SubcategoryId);
            modelBuilder.Entity<Product>().HasIndex(p => p.CategoryId);
            modelBuilder.Entity<Product>().HasIndex(p => p.IsActive);
            modelBuilder.Entity<ProductVariant>().HasIndex(v => v.ProductId);
            // Phase 9: فیلتر صریح اعلام می‌شود تا مدل با اسکیما یکی باشد.
            // توجه: این ایندکس از InitialCreate فیلتر داشته و هیچ‌گاه یکتایِ بدون فیلتر نبوده؛
            // پیش از این فقط در مدل C# اعلام نشده بود و همین واگرایی، ادعای اشتباه
            // «باگ بحرانی» را در گزارش فاز ۸ ایجاد کرد.
            modelBuilder.Entity<Payment>()
                .HasIndex(p => p.TransactionId)
                .IsUnique()
                .HasFilter("[TransactionId] IS NOT NULL");

            // Phase 8 — Idempotency در سطح دیتابیس، نه فقط کد.
            // Batch 63: کلید به ازای هر سفارش یکتاست؛ همان کلید روی سفارش دیگر پرداخت مستقل می‌سازد.
            // فیلتر لازم است چون SQL Server فقط یک NULL را در ایندکس یکتا می‌پذیرد
            // و پرداخت‌های بدون کلید (مثلاً دستی) باید بتوانند چندتایی باشند.
            modelBuilder.Entity<Payment>()
                .HasIndex(p => new { p.OrderId, p.IdempotencyKey })
                .IsUnique()
                .HasFilter("[IdempotencyKey] IS NOT NULL");

            modelBuilder.Entity<Payment>()
                .HasIndex(p => p.OrderId);

            modelBuilder.Entity<Payment>()
                .HasIndex(p => p.State);

            modelBuilder.Entity<Payment>()
                .HasOne(p => p.Order)
                .WithMany(o => o.Payments)
                .HasForeignKey(p => p.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // RBAC (Phase 1)
            modelBuilder.Entity<Role>().HasIndex(r => r.Code).IsUnique();
            modelBuilder.Entity<Permission>().HasIndex(p => p.Code).IsUnique();
            modelBuilder.Entity<UserRole>().HasIndex(ur => ur.UserId);
            modelBuilder.Entity<RolePermission>().HasIndex(rp => rp.RoleId);
            modelBuilder.Entity<AuditLog>().HasIndex(a => a.OccurredOnUtc);
            modelBuilder.Entity<AuditLog>().HasIndex(a => new { a.UserId, a.Action });
            // Batch 66: ایندکس‌های فیلترهای پنل ادمین (کنش+زمان، موجودیت+شناسه، کاربر+زمان).
            modelBuilder.Entity<AuditLog>().HasIndex(a => new { a.Action, a.OccurredOnUtc });
            modelBuilder.Entity<AuditLog>().HasIndex(a => new { a.EntityName, a.EntityId });
            modelBuilder.Entity<AuditLog>().HasIndex(a => new { a.UserId, a.OccurredOnUtc });

            // Marketplace (Phase 2)
            modelBuilder.Entity<Seller>().HasIndex(s => s.UserId).IsUnique();
            modelBuilder.Entity<Seller>().HasIndex(s => s.StoreName).IsUnique();
            modelBuilder.Entity<Seller>()
                .HasIndex(s => s.Slug)
                .IsUnique()
                .HasFilter("[Slug] IS NOT NULL");
            modelBuilder.Entity<Seller>()
                .HasIndex(s => s.IsStoreDefault)
                .IsUnique()
                .HasFilter("[IsStoreDefault] = 1")
                .HasDatabaseName("UX_Seller_SingleStoreDefault");

            // Batch 50 (CEO-03): هر فروشنده حداکثر یک حساب بانکی دارد.
            modelBuilder.Entity<SellerBankAccount>().HasIndex(b => b.SellerId).IsUnique();

            // Phase 6: یک فروشنده یک Listing به‌ازای هر واریانت.
            modelBuilder.Entity<SellerProduct>()
                .HasIndex(l => new { l.SellerId, l.VariantId })
                .IsUnique();
            modelBuilder.Entity<SellerProduct>().HasIndex(l => l.VariantId);
            modelBuilder.Entity<SellerProduct>().HasIndex(l => new { l.SellerId, l.Status });
            modelBuilder.Entity<OrderItem>().HasIndex(oi => oi.ListingId);

            // Financials & Splitting (Phase 3)
            modelBuilder.Entity<OrderSellerGroup>()
                .HasIndex(g => new { g.OrderId, g.SellerId })
                .IsUnique();
            modelBuilder.Entity<OrderItem>().HasIndex(i => i.OrderSellerGroupId);
            modelBuilder.Entity<SellerPayout>().HasIndex(p => p.SellerId);
            modelBuilder.Entity<SellerPayout>().HasIndex(p => p.Status);

            // پرداخت تکراری برای یک گروه ممکن نباشد (idempotency تحویل).
            modelBuilder.Entity<SellerPayout>()
                .HasIndex(p => p.OrderSellerGroupId)
                .IsUnique()
                .HasFilter("[OrderSellerGroupId] IS NOT NULL");

            modelBuilder.Entity<Seller>()
                .Property(s => s.CommissionRate)
                .HasPrecision(5, 2);

            // ------------------- Relations -------------------

            // User : Customer (1:1)
            modelBuilder.Entity<User>()
                .HasOne(u => u.Customer)
                .WithOne(c => c.User)
                .HasForeignKey<Customer>(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<User>()
                .HasIndex(u => u.Email)
                .IsUnique();

            // ProductCategory : ProductCategory (Self-referencing tree — Phase 16 Batch 95)
            modelBuilder.Entity<ProductCategory>()
                .HasOne(c => c.ParentCategory)
                .WithMany(c => c.Children)
                .HasForeignKey(c => c.ParentCategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // ProductCategory : Product (1:N direct link — Phase 16 Batch 95)
            modelBuilder.Entity<Product>()
                .HasOne(p => p.Category)
                .WithMany(c => c.Products)
                .HasForeignKey(p => p.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // ProductCategory : ProductSubcategory (1:N)
            modelBuilder.Entity<ProductCategory>()
                .HasMany(c => c.Subcategories)
                .WithOne(sc => sc.Category)
                .HasForeignKey(sc => sc.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // ProductSubcategory : Product (1:N)
            modelBuilder.Entity<ProductSubcategory>()
                .HasMany(sc => sc.Products)
                .WithOne(p => p.Subcategory)
                .HasForeignKey(p => p.SubcategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Inventory>(entity =>
            {
                entity.Property(i => i.MinimumStock)
                    .HasPrecision(18, 2);

                entity.Property(i => i.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            // ------------------- RBAC (Phase 1) -------------------

            modelBuilder.Entity<RolePermission>(entity =>
            {
                entity.HasKey(rp => new { rp.RoleId, rp.PermissionId });

                entity.HasOne(rp => rp.Role)
                    .WithMany(r => r.RolePermissions)
                    .HasForeignKey(rp => rp.RoleId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Restrict: SQL Server چند مسیر Cascade به RolePermission را رد می‌کند.
                entity.HasOne(rp => rp.Permission)
                    .WithMany(p => p.RolePermissions)
                    .HasForeignKey(rp => rp.PermissionId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<UserRole>(entity =>
            {
                entity.HasKey(ur => new { ur.UserId, ur.RoleId });

                entity.HasOne(ur => ur.User)
                    .WithMany(u => u.UserRoles)
                    .HasForeignKey(ur => ur.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Restrict: همان دلیل بالا (چند مسیر Cascade به UserRole).
                entity.HasOne(ur => ur.Role)
                    .WithMany(r => r.UserRoles)
                    .HasForeignKey(ur => ur.RoleId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // ------------------- Marketplace (Phase 2) -------------------

            // User : Seller (1:1) — Restrict: حذف کاربر نباید فروشگاه را بی‌صدا پاک کند.
            modelBuilder.Entity<Seller>()
                .HasOne(s => s.User)
                .WithOne(u => u.Seller)
                .HasForeignKey<Seller>(s => s.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // Seller : SellerProduct (1:N) — Phase 17 (Batch 113): Restrict تا حذف فروشنده نتواند پیشنهادها و موجودی‌ها را بی‌صدا پاک کند.
            modelBuilder.Entity<Seller>()
                .HasMany(s => s.Listings)
                .WithOne(l => l.Seller)
                .HasForeignKey(l => l.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            // Batch 50 (CEO-03): Seller : SellerBankAccount (1:1) — Restrict: تاریخ مالی نباید حساب را بی‌صدا پاک کند.
            modelBuilder.Entity<Seller>()
                .HasOne(s => s.BankAccount)
                .WithOne(b => b.Seller)
                .HasForeignKey<SellerBankAccount>(b => b.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            // Phase 6 — Product : ProductVariant (1:N)
            modelBuilder.Entity<Product>()
                .HasMany(p => p.Variants)
                .WithOne(v => v.Product)
                .HasForeignKey(v => v.ProductId)
                .OnDelete(DeleteBehavior.Cascade);

            // Phase 6 — ProductVariant : SellerProduct (1:N).
            // Restrict: حذف واریانت نباید پیشنهاد فروشی که سفارش گرفته را پاک کند.
            modelBuilder.Entity<ProductVariant>()
                .HasMany(v => v.Listings)
                .WithOne(l => l.Variant)
                .HasForeignKey(l => l.VariantId)
                .OnDelete(DeleteBehavior.Restrict);

            // Phase 6 — Product : ProductAttribute (1:N)
            modelBuilder.Entity<Product>()
                .HasMany(p => p.Attributes)
                .WithOne(a => a.Product)
                .HasForeignKey(a => a.ProductId)
                .OnDelete(DeleteBehavior.Cascade);

            // Phase 6 — ProductAttributeValue: یک مقدار برای هر (واریانت، ویژگی).
            modelBuilder.Entity<ProductAttributeValue>()
                .HasIndex(av => new { av.VariantId, av.AttributeId })
                .IsUnique();

            modelBuilder.Entity<ProductAttributeValue>()
                .HasOne(av => av.Variant)
                .WithMany(v => v.AttributeValues)
                .HasForeignKey(av => av.VariantId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ProductAttributeValue>()
                .HasOne(av => av.Attribute)
                .WithMany(a => a.Values)
                .HasForeignKey(av => av.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<ProductAttributeValue>()
                .HasOne(av => av.AttributeDefinition)
                .WithMany()
                .HasForeignKey(av => av.AttributeDefinitionId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<ProductAttributeValue>()
                .HasOne(av => av.AttributeOption)
                .WithMany()
                .HasForeignKey(av => av.AttributeOptionId)
                .OnDelete(DeleteBehavior.Restrict);

            // Phase 6 — SKU یکتاست (وقتی مقدار دارد).
            modelBuilder.Entity<ProductVariant>()
                .HasIndex(v => v.Sku)
                .IsUnique()
                .HasFilter("[Sku] IS NOT NULL");

            modelBuilder.Entity<ProductAttribute>()
                .HasIndex(a => new { a.ProductId, a.Name })
                .IsUnique();

            // Seller : Warehouse (1:N) — null یعنی انبار پلتفرم.
            modelBuilder.Entity<Seller>()
                .HasMany(s => s.Warehouses)
                .WithOne(w => w.Seller)
                .HasForeignKey(w => w.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            // SellerProduct : Inventory (1:N) — D1: موجودی مال Listing است.
            modelBuilder.Entity<SellerProduct>()
                .HasMany(l => l.Inventories)
                .WithOne(i => i.Listing)
                .HasForeignKey(i => i.ListingId)
                .OnDelete(DeleteBehavior.Cascade);

            // Warehouse : Inventory (1:N)
            modelBuilder.Entity<Warehouse>()
                .HasMany(w => w.Inventories)
                .WithOne(i => i.Warehouse)
                .HasForeignKey(i => i.WarehouseId)
                .OnDelete(DeleteBehavior.Restrict);

            // OrderItem : SellerProduct (N:1) — در فاز ۲ nullable بود و در فاز ۳ اجباری شد.
            modelBuilder.Entity<OrderItem>()
                .HasOne(oi => oi.Listing)
                .WithMany(l => l.OrderItems)
                .HasForeignKey(oi => oi.ListingId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<OrderItem>()
                .HasOne(oi => oi.Variant)
                .WithMany(v => v.OrderItems)
                .HasForeignKey(oi => oi.VariantId)
                .OnDelete(DeleteBehavior.Restrict);

            // ------------------- Financials & Splitting (Phase 3) -------------------

            // Order : OrderSellerGroup (1:N)
            modelBuilder.Entity<Order>()
                .HasMany(o => o.SellerGroups)
                .WithOne(g => g.Order)
                .HasForeignKey(g => g.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // Seller : OrderSellerGroup (1:N) — Restrict: حذف فروشنده نباید تاریخ مالی را پاک کند.
            modelBuilder.Entity<OrderSellerGroup>()
                .HasOne(g => g.Seller)
                .WithMany(s => s.OrderSellerGroups)
                .HasForeignKey(g => g.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            // OrderSellerGroup : OrderItem (1:N)
            modelBuilder.Entity<OrderSellerGroup>()
                .HasMany(g => g.Items)
                .WithOne(i => i.OrderSellerGroup)
                .HasForeignKey(i => i.OrderSellerGroupId)
                .OnDelete(DeleteBehavior.Restrict);

            // SellerPayout : Seller (N:1)
            modelBuilder.Entity<SellerPayout>()
                .HasOne(p => p.Seller)
                .WithMany(s => s.Payouts)
                .HasForeignKey(p => p.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            // SellerPayout : OrderSellerGroup (1:1) — یک گروه، یک پرداخت.
            modelBuilder.Entity<SellerPayout>()
                .HasOne(p => p.OrderSellerGroup)
                .WithOne(g => g.Payout)
                .HasForeignKey<SellerPayout>(p => p.OrderSellerGroupId)
                .OnDelete(DeleteBehavior.Restrict);

            // Customer : Order (1:N)
            modelBuilder.Entity<Customer>()
                .HasMany(c => c.Orders)
                .WithOne(o => o.Customer)
                .HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            // Order : OrderItem (1:N) — Phase 17 (Batch 113): Restrict صریح برای محافظت از تاریخچهٔ سفارش.
            modelBuilder.Entity<Order>()
                .HasMany(o => o.OrderItems)
                .WithOne(oi => oi.Order)
                .HasForeignKey(oi => oi.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // Order : Invoice (1:1, optional)
            modelBuilder.Entity<Order>()
                .HasOne(o => o.Invoice)
                .WithOne(i => i.Order)
                .HasForeignKey<Invoice>(i => i.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            // Invoice : Payment (1:N)
            modelBuilder.Entity<Invoice>()
                .HasMany(i => i.Payments)
                .WithOne(p => p.Invoice)
                .HasForeignKey(p => p.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);

            // Province : City (1:N)
            modelBuilder.Entity<Province>()
                .HasMany(p => p.Cities)
                .WithOne(c => c.Province)
                .HasForeignKey(c => c.ProvinceId)
                .OnDelete(DeleteBehavior.Restrict);

            // City : Address (1:N)
            modelBuilder.Entity<City>()
                .HasMany(c => c.Addresses)
                .WithOne(a => a.City)
                .HasForeignKey(a => a.CityId)
                .OnDelete(DeleteBehavior.Restrict);

            // User : Address (1:N) — Phase 17 (Batch 113): Restrict صریح به‌جای Cascade ضمنی EF Core.
            modelBuilder.Entity<Address>()
                .HasOne(a => a.User)
                .WithMany(u => u.Addresses)
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // Warehouse : Address (N:1) 
            modelBuilder.Entity<Warehouse>()
                .HasOne(w => w.Address)
                .WithMany(a => a.Warehouses)
                .HasForeignKey(w => w.AddressId)
                .OnDelete(DeleteBehavior.Restrict);

            // ------------------- UserSession -------------------
            modelBuilder.Entity<UserSession>(entity =>
            {
                entity.ToTable("UserSessions");

                entity.HasKey(s => s.Id);

                entity.HasOne(s => s.User)
                    .WithMany(u => u.Sessions)
                    .HasForeignKey(s => s.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasMany(s => s.RefreshTokens)
                    .WithOne(r => r.Session)
                    .HasForeignKey(r => r.SessionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.Property(s => s.DeviceId)
                    .IsRequired()
                    .HasMaxLength(200);

                entity.Property(s => s.DeviceName)
                    .HasMaxLength(200);

                entity.Property(s => s.IpAddress)
                    .HasMaxLength(45);

                entity.Property(s => s.UserAgent)
                    .HasMaxLength(500);

                entity.Property(s => s.CreatedAtUtc)
                    .IsRequired();

                entity.Property(s => s.LastActivityUtc)
                    .IsRequired();

                entity.Property(s => s.AbsoluteExpiryUtc)
                    .IsRequired();

                entity.Property(s => s.Status)
                    .HasConversion<int>()
                    .IsRequired();

                entity.Property(s => s.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();

                entity.HasIndex(s => s.UserId);
                entity.HasIndex(s => s.Status);
                entity.HasIndex(s => s.AbsoluteExpiryUtc);
                entity.HasIndex(s => new { s.UserId, s.Status });
            });

            modelBuilder.Entity<RefreshTokenEntity>()
                .HasIndex(r => new { r.SessionId, r.IsRevoked });

            // ------------------- RefreshToken -------------------

            modelBuilder.Entity<RefreshTokenEntity>()
                .HasIndex(r => r.TokenIdentifier)
                .IsUnique();

            modelBuilder.Entity<RefreshTokenEntity>()
                .Property(r => r.RowVersion)
                .IsRowVersion();

            modelBuilder.Entity<RefreshTokenEntity>()
                .HasOne(r => r.Session)
                .WithMany(s => s.RefreshTokens)
                .HasForeignKey(r => r.SessionId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<RefreshTokenEntity>()
                .HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<RefreshTokenEntity>()
                .HasOne(r => r.ReplacedByToken)
                .WithMany()
                .HasForeignKey(r => r.ReplacedByTokenId)
                .OnDelete(DeleteBehavior.Restrict);

            // ------------------- Cart (Phase 4) -------------------

            modelBuilder.Entity<Cart>(entity =>
            {
                // هر کاربر و هر نشست فقط یک سبد دارد. ایندکس فیلترشده لازم است
                // چون SQL Server چند NULL را در ایندکس یکتا مجاز می‌داند ولی
                // بدون فیلتر، دو سبد مهمان با SessionId=NULL هم رد می‌شدند.
                entity.HasIndex(c => c.UserId)
                    .IsUnique()
                    .HasFilter("[UserId] IS NOT NULL");

                entity.HasIndex(c => c.SessionId)
                    .IsUnique()
                    .HasFilter("[SessionId] IS NOT NULL");

                entity.HasOne(c => c.User)
                    .WithOne(u => u.Cart)
                    .HasForeignKey<Cart>(c => c.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasMany(c => c.Items)
                    .WithOne(i => i.Cart)
                    .HasForeignKey(i => i.CartId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CartItem>(entity =>
            {
                // یک Listing در یک سبد فقط یک قلم دارد؛ افزودن دوباره، تعداد را زیاد می‌کند.
                entity.HasIndex(i => new { i.CartId, i.ListingId }).IsUnique();

                entity.HasOne(i => i.Listing)
                    .WithMany(l => l.CartItems)
                    .HasForeignKey(i => i.ListingId)
                    .OnDelete(DeleteBehavior.Restrict);

                // Phase 17 (Batch 113): Restrict صریح به‌جای ClientSetNull ضمنی.
                entity.HasOne(i => i.Variant)
                    .WithMany()
                    .HasForeignKey(i => i.VariantId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // ------------------- ProductImage (Phase 5) -------------------

            modelBuilder.Entity<ProductImage>(entity =>
            {
                entity.HasOne(i => i.Product)
                    .WithMany(p => p.Images)
                    .HasForeignKey(i => i.ProductId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Phase 16 (Batch 97): Restrict برای جلوگیری از چند مسیر Cascade در SQL Server.
                entity.HasOne(i => i.Variant)
                    .WithMany(v => v.Images)
                    .HasForeignKey(i => i.VariantId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(i => new { i.ProductId, i.SortOrder });
                entity.HasIndex(i => i.VariantId);

                // حداکثر یک تصویر شاخص برای هر محصول — در سطح دیتابیس، نه فقط کد.
                entity.HasIndex(i => i.ProductId)
                    .IsUnique()
                    .HasFilter("[IsPrimary] = 1");
            });

            // ------------------- ProductReview (Phase 5) -------------------

            modelBuilder.Entity<ProductReview>(entity =>
            {
                entity.HasOne(r => r.Product)
                    .WithMany(p => p.Reviews)
                    .HasForeignKey(r => r.ProductId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Customer)
                    .WithMany(c => c.ProductReviews)
                    .HasForeignKey(r => r.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                // آیتم سفارشی که خرید را اثبات می‌کند؛ حذفش نظر را از بین نمی‌برد.
                entity.HasOne(r => r.OrderItem)
                    .WithOne(oi => oi.Review)
                    .HasForeignKey<ProductReview>(r => r.OrderItemId)
                    .OnDelete(DeleteBehavior.Restrict);

                // یک نظر برای هر (محصول، مشتری).
                entity.HasIndex(r => new { r.ProductId, r.CustomerId }).IsUnique();

                // Batch 72: صف بازبینی و فهرست عمومی بر اساس Status فیلتر می‌شوند.
                entity.HasIndex(r => new { r.ProductId, r.Status });
            });

            // ------------------- SellerReview (Phase 5) -------------------

            modelBuilder.Entity<SellerReview>(entity =>
            {
                entity.HasOne(r => r.Seller)
                    .WithMany(s => s.Reviews)
                    .HasForeignKey(r => r.SellerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Customer)
                    .WithMany(c => c.SellerReviews)
                    .HasForeignKey(r => r.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(r => new { r.SellerId, r.CustomerId }).IsUnique();

                // Batch 72: صف بازبینی و فهرست عمومی بر اساس Status فیلتر می‌شوند.
                entity.HasIndex(r => new { r.SellerId, r.Status });
            });

            // Concurrency tokens
            modelBuilder.Entity<Order>(entity =>
            {
                entity.Property(o => o.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            modelBuilder.Entity<SellerProduct>(entity =>
            {
                entity.Property(sp => sp.CompareAtPrice).HasPrecision(18, 2);
                entity.Property(sp => sp.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            modelBuilder.Entity<ProductVariant>(entity =>
            {
                entity.Property(v => v.LengthCm).HasPrecision(10, 2);
                entity.Property(v => v.WidthCm).HasPrecision(10, 2);
                entity.Property(v => v.HeightCm).HasPrecision(10, 2);
            });

            modelBuilder.Entity<Payment>(entity =>
            {
                entity.Property(p => p.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            modelBuilder.Entity<OrderSellerGroup>(entity =>
            {
                entity.Property(g => g.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            modelBuilder.Entity<SellerPayout>(entity =>
            {
                entity.Property(p => p.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            // M7.10 Entities Config
            modelBuilder.Entity<ShippingMethod>().HasIndex(s => s.Slug).IsUnique();
            modelBuilder.Entity<Coupon>().HasIndex(c => c.Code).IsUnique();
            modelBuilder.Entity<Brand>().HasIndex(b => b.Slug).IsUnique();
            modelBuilder.Entity<Product>()
                .HasOne(p => p.Brand)
                .WithMany(b => b.Products)
                .HasForeignKey(p => p.BrandId)
                .OnDelete(DeleteBehavior.Restrict);

            // M7.11 Order ShippingMethod & Coupon relations
            modelBuilder.Entity<Order>()
                .HasOne(o => o.ShippingMethod)
                .WithMany()
                .HasForeignKey(o => o.ShippingMethodId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Order>()
                .HasOne(o => o.Coupon)
                .WithMany()
                .HasForeignKey(o => o.CouponId)
                .OnDelete(DeleteBehavior.Restrict);

            // M7.12 OrderItem Product Restrict
            modelBuilder.Entity<OrderItem>()
                .HasOne(oi => oi.Product)
                .WithMany()
                .HasForeignKey(oi => oi.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            // M7.12 SellerDebt Config
            modelBuilder.Entity<SellerDebt>().HasIndex(d => d.SellerId);
            modelBuilder.Entity<SellerDebt>()
                .HasOne(d => d.Seller)
                .WithMany()
                .HasForeignKey(d => d.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            // M7.13 Concurrency tokens & Idempotency
            modelBuilder.Entity<Coupon>(entity =>
            {
                entity.Property(c => c.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            modelBuilder.Entity<SellerDebt>(entity =>
            {
                entity.Property(d => d.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
                // Batch 64: بدهی‌های هر بسته برای جلوگیری از بازپس‌گیری دوباره در مرجوعی کامل بعدی.
                entity.HasIndex(d => d.OrderSellerGroupId);
            });

            modelBuilder.Entity<Order>(entity =>
            {
                entity.HasIndex(o => new { o.CustomerId, o.IdempotencyKey })
                    .IsUnique()
                    .HasFilter("[IdempotencyKey] IS NOT NULL");
            });

            // Batch 64 — درخواست مرجوعی در سطح بسته. هر درخواست یک بسته دارد و اقلامش snapshot می‌شوند.
            modelBuilder.Entity<ReturnRequest>(entity =>
            {
                entity.HasIndex(r => r.ReturnNumber).IsUnique();
                entity.HasIndex(r => new { r.OrderId, r.Status });
                entity.HasIndex(r => new { r.OrderSellerGroupId, r.Status });
                entity.HasIndex(r => new { r.CustomerId, r.Status });

                entity.Property(r => r.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();

                entity.HasOne(r => r.Order)
                    .WithMany()
                    .HasForeignKey(r => r.OrderId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.Customer)
                    .WithMany()
                    .HasForeignKey(r => r.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.OrderSellerGroup)
                    .WithMany()
                    .HasForeignKey(r => r.OrderSellerGroupId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ReturnRequestItem>(entity =>
            {
                entity.HasIndex(i => i.ReturnRequestId);
                entity.HasIndex(i => i.OrderItemId);

                entity.HasOne(i => i.ReturnRequest)
                    .WithMany(r => r.Items)
                    .HasForeignKey(i => i.ReturnRequestId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(i => i.OrderItem)
                    .WithMany()
                    .HasForeignKey(i => i.OrderItemId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // Batch 46 — OTP: جست‌وجوی کد فعال هر (شماره، هدف)، سقف‌های هر شماره و بودجهٔ روزانه، پاک‌سازی منقضی‌ها.
            modelBuilder.Entity<OtpCode>(entity =>
            {
                entity.Property(o => o.Purpose).HasConversion<int>();
                entity.Property(o => o.CodeHash).IsUnicode(false);
                entity.Property(o => o.VerificationTokenHash).IsUnicode(false);
                entity.Property(o => o.PhoneNumber).IsUnicode(false);

                entity.HasIndex(o => new { o.PhoneNumber, o.Purpose });
                entity.HasIndex(o => new { o.PhoneNumber, o.CreatedAtUtc });
                entity.HasIndex(o => o.CreatedAtUtc);
                entity.HasIndex(o => o.ExpiresAtUtc);
            });

            // Batch 51 (FIN-07): دفتر مالی. یک رویداد (نوع + شناسهٔ منبع) حداکثر یک بار ثبت می‌شود؛
            // ایندکس‌های یکتای فیلترشده این را در سطح پایگاه داده تضمین می‌کنند.
            modelBuilder.Entity<LedgerLine>(entity =>
            {
                entity.HasOne(l => l.Transaction)
                    .WithMany(t => t.Lines)
                    .HasForeignKey(l => l.LedgerTransactionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(l => new { l.Account, l.SellerId });
                entity.HasIndex(l => l.OrderId);
                entity.HasIndex(l => l.OccurredAtUtc);
            });

            modelBuilder.Entity<LedgerTransaction>(entity =>
            {
                entity.HasIndex(t => new { t.Kind, t.PaymentId }).IsUnique().HasFilter("[PaymentId] IS NOT NULL");
                entity.HasIndex(t => new { t.Kind, t.SellerPayoutId }).IsUnique().HasFilter("[SellerPayoutId] IS NOT NULL");
                entity.HasIndex(t => new { t.Kind, t.SellerDebtId }).IsUnique().HasFilter("[SellerDebtId] IS NOT NULL");
                entity.HasIndex(t => new { t.Kind, t.OrderSellerGroupId }).IsUnique().HasFilter("[OrderSellerGroupId] IS NOT NULL");
                entity.HasIndex(t => new { t.Kind, t.ReturnRequestId }).IsUnique().HasFilter("[ReturnRequestId] IS NOT NULL");
                entity.HasIndex(t => t.OrderId);
                entity.HasIndex(t => t.OccurredAtUtc);
            });

            // Batch 92 (FP 38): صف خروجی اعلان‌ها (Transactional Outbox).
            modelBuilder.Entity<OutboxMessage>(entity =>
            {
                entity.HasIndex(o => o.DeduplicationKey)
                    .IsUnique()
                    .HasDatabaseName("IX_OutboxMessage_DeduplicationKey");

                entity.HasIndex(o => new { o.Status, o.NextAttemptAtUtc, o.OutboxMessageId })
                    .HasDatabaseName("IX_OutboxMessage_Status_NextAttemptAtUtc");
            });

            // Phase 16 (Batch 94): تنظیمات فروشگاه (تک‌ردیف).
            modelBuilder.Entity<StoreSettings>(entity =>
            {
                entity.Property(s => s.FreeShippingThresholdRial)
                    .HasPrecision(18, 0);

                entity.Property(s => s.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();
            });

            // Phase 16 (Batch 96): قالب ویژگی‌های دسته‌بندی و مشخصات فنی محصول.
            modelBuilder.Entity<AttributeDefinition>(entity =>
            {
                entity.HasIndex(a => a.Code).IsUnique();
                entity.HasIndex(a => new { a.IsActive, a.IsFilterable });
            });

            modelBuilder.Entity<AttributeOption>(entity =>
            {
                entity.HasOne(o => o.AttributeDefinition)
                    .WithMany(d => d.Options)
                    .HasForeignKey(o => o.AttributeDefinitionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(o => new { o.AttributeDefinitionId, o.Value }).IsUnique();
            });

            modelBuilder.Entity<CategoryAttribute>(entity =>
            {
                entity.HasKey(ca => new { ca.CategoryId, ca.AttributeDefinitionId });

                entity.HasOne(ca => ca.Category)
                    .WithMany(c => c.CategoryAttributes)
                    .HasForeignKey(ca => ca.CategoryId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(ca => ca.AttributeDefinition)
                    .WithMany(d => d.CategoryAttributes)
                    .HasForeignKey(ca => ca.AttributeDefinitionId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ProductSpecValue>(entity =>
            {
                entity.Property(v => v.NumberValue).HasPrecision(18, 4);

                entity.HasOne(v => v.Product)
                    .WithMany(p => p.SpecValues)
                    .HasForeignKey(v => v.ProductId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(v => v.AttributeDefinition)
                    .WithMany(d => d.ProductSpecValues)
                    .HasForeignKey(v => v.AttributeDefinitionId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(v => v.AttributeOption)
                    .WithMany()
                    .HasForeignKey(v => v.AttributeOptionId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(v => new { v.ProductId, v.AttributeDefinitionId });
                entity.HasIndex(v => new { v.AttributeDefinitionId, v.AttributeOptionId });
                entity.HasIndex(v => new { v.AttributeDefinitionId, v.NumberValue });
            });

            // Phase 16 (Batch 98): CMS ویترین، علاقه‌مندی‌ها و هشدار موجودی.
            modelBuilder.Entity<StoreBanner>(entity =>
            {
                entity.HasIndex(b => new { b.Placement, b.IsActive, b.SortOrder });
            });

            modelBuilder.Entity<StaticPage>(entity =>
            {
                entity.HasIndex(p => p.Slug).IsUnique();
            });

            modelBuilder.Entity<NavigationMenuItem>(entity =>
            {
                entity.HasOne(m => m.Parent)
                    .WithMany(m => m.Children)
                    .HasForeignKey(m => m.ParentId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(m => m.Category)
                    .WithMany()
                    .HasForeignKey(m => m.CategoryId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(m => new { m.MenuLocation, m.IsActive, m.SortOrder });
            });

            modelBuilder.Entity<WishlistItem>(entity =>
            {
                entity.HasOne(w => w.User)
                    .WithMany()
                    .HasForeignKey(w => w.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(w => w.Product)
                    .WithMany()
                    .HasForeignKey(w => w.ProductId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(w => new { w.UserId, w.ProductId }).IsUnique();
            });

            modelBuilder.Entity<StockAlertSubscription>(entity =>
            {
                entity.HasOne(s => s.User)
                    .WithMany()
                    .HasForeignKey(s => s.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(s => s.Variant)
                    .WithMany()
                    .HasForeignKey(s => s.VariantId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(s => new { s.PhoneNumber, s.VariantId })
                    .IsUnique()
                    .HasFilter("[NotifiedAtUtc] IS NULL")
                    .HasDatabaseName("UX_StockAlert_ActivePerPhoneVariant");

                entity.HasIndex(s => new { s.VariantId, s.NotifiedAtUtc });
            });

            // Phase 17 (Batch 101): کالکشن‌ها، برچسب‌ها و کالاهای مرتبط/مکمل.
            modelBuilder.Entity<ProductCollection>(entity =>
            {
                entity.HasIndex(c => c.Slug).IsUnique();
                entity.HasIndex(c => new { c.IsActive, c.SortOrder });
            });

            modelBuilder.Entity<ProductCollectionItem>(entity =>
            {
                entity.HasKey(i => new { i.ProductCollectionId, i.ProductId });

                entity.HasOne(i => i.Collection)
                    .WithMany(c => c.Items)
                    .HasForeignKey(i => i.ProductCollectionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(i => i.Product)
                    .WithMany(p => p.CollectionItems)
                    .HasForeignKey(i => i.ProductId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ProductTag>(entity =>
            {
                entity.HasIndex(t => t.Slug).IsUnique();
                entity.HasIndex(t => t.Name).IsUnique();
            });

            modelBuilder.Entity<ProductTagLink>(entity =>
            {
                entity.HasKey(l => new { l.ProductId, l.ProductTagId });

                entity.HasOne(l => l.Product)
                    .WithMany(p => p.TagLinks)
                    .HasForeignKey(l => l.ProductId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(l => l.Tag)
                    .WithMany(t => t.ProductLinks)
                    .HasForeignKey(l => l.ProductTagId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ProductRelation>(entity =>
            {
                entity.HasKey(r => new { r.SourceProductId, r.RelatedProductId, r.RelationType });

                entity.HasOne(r => r.SourceProduct)
                    .WithMany()
                    .HasForeignKey(r => r.SourceProductId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Restrict برای جلوگیری از چند مسیر Cascade روی Product در SQL Server.
                entity.HasOne(r => r.RelatedProduct)
                    .WithMany()
                    .HasForeignKey(r => r.RelatedProductId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(r => new { r.SourceProductId, r.RelationType, r.SortOrder });
            });

            // Phase 17 (Batch 102): پرسش و پاسخ محصول.
            modelBuilder.Entity<ProductQuestion>(entity =>
            {
                entity.HasOne(q => q.Product)
                    .WithMany()
                    .HasForeignKey(q => q.ProductId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(q => q.User)
                    .WithMany()
                    .HasForeignKey(q => q.UserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(q => new { q.ProductId, q.Status, q.CreatedAtUtc });
                entity.HasIndex(q => new { q.Status, q.CreatedAtUtc });
            });

            modelBuilder.Entity<ProductAnswer>(entity =>
            {
                entity.HasOne(a => a.Question)
                    .WithMany(q => q.Answers)
                    .HasForeignKey(a => a.ProductQuestionId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(a => a.User)
                    .WithMany()
                    .HasForeignKey(a => a.UserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(a => new { a.ProductQuestionId, a.Status });
            });

            // Phase 17 (Batch 103): کوپن‌های هدفمند، تعرفهٔ استانی ارسال و پلکان‌های قیمت عمده‌فروشی.
            modelBuilder.Entity<Coupon>(entity =>
            {
                entity.HasIndex(c => c.CategoryId);
                entity.HasIndex(c => c.BrandId);
                entity.HasIndex(c => c.ProductId);
            });

            modelBuilder.Entity<ShippingMethodZone>(entity =>
            {
                entity.HasOne(z => z.ShippingMethod)
                    .WithMany(m => m.Zones)
                    .HasForeignKey(z => z.ShippingMethodId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(z => z.Province)
                    .WithMany()
                    .HasForeignKey(z => z.ProvinceId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(z => new { z.ShippingMethodId, z.ProvinceId }).IsUnique();
            });

            modelBuilder.Entity<SellerProductPriceTier>(entity =>
            {
                entity.HasOne(t => t.Listing)
                    .WithMany(l => l.PriceTiers)
                    .HasForeignKey(t => t.ListingId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(t => new { t.ListingId, t.MinQuantity }).IsUnique();
            });

            // Phase 17 (Batch 105): کیف پول مشتری و خط زمانی وضعیت سفارش.
            modelBuilder.Entity<Wallet>(entity =>
            {
                entity.HasOne(w => w.User)
                    .WithMany()
                    .HasForeignKey(w => w.UserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(w => w.UserId).IsUnique();
            });

            modelBuilder.Entity<WalletTransaction>(entity =>
            {
                entity.HasOne(t => t.Wallet)
                    .WithMany(w => w.Transactions)
                    .HasForeignKey(t => t.WalletId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(t => new { t.WalletId, t.CreatedAtUtc });
                entity.HasIndex(t => t.DeduplicationKey)
                    .IsUnique()
                    .HasFilter("[DeduplicationKey] IS NOT NULL");
            });

            modelBuilder.Entity<OrderStatusHistory>(entity =>
            {
                entity.HasOne(h => h.Order)
                    .WithMany(o => o.StatusHistory)
                    .HasForeignKey(h => h.OrderId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(h => new { h.OrderId, h.ChangedAtUtc });
            });

            // Phase 17 (Batch 108): پیام‌های فرم تماس با ما.
            modelBuilder.Entity<ContactMessage>(entity =>
            {
                entity.HasIndex(m => new { m.Status, m.CreatedAtUtc });
            });

            // Phase 18 (Batch 118): نرخ ارز و ماژول خرید با لینک از خارج.
            modelBuilder.Entity<ExchangeRate>(entity =>
            {
                entity.HasIndex(e => e.CurrencyCode).IsUnique();
                entity.Property(e => e.RowVersion).IsRowVersion();
            });

            modelBuilder.Entity<ExchangeRateHistory>(entity =>
            {
                entity.HasIndex(h => new { h.CurrencyCode, h.RecordedAtUtc });
            });

            modelBuilder.Entity<ProxyOrderSettings>(entity =>
            {
                entity.Property(s => s.RowVersion).IsRowVersion();
            });

            modelBuilder.Entity<ProxyOrder>(entity =>
            {
                entity.HasIndex(p => p.OrderNumber).IsUnique();
                entity.HasIndex(p => new { p.UserId, p.CreatedAtUtc });
                entity.HasIndex(p => new { p.Status, p.CreatedAtUtc });
                entity.HasOne(p => p.User)
                    .WithMany()
                    .HasForeignKey(p => p.UserId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.Property(p => p.RowVersion).IsRowVersion();
            });

            modelBuilder.Entity<ProxyOrderStatusHistory>(entity =>
            {
                entity.HasOne(h => h.ProxyOrder)
                    .WithMany(p => p.StatusHistory)
                    .HasForeignKey(h => h.ProxyOrderId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(h => new { h.ProxyOrderId, h.ChangedAtUtc });
            });

            // Batch 74 (N11): توالی شماره‌گذاری رسید غیررسمی سفارش روی SQL Server.
            if (Database.IsSqlServer())
                modelBuilder.HasSequence<long>("OrderReceiptSequence", schema: "dbo");
        }

        /// <summary>Batch 51: دفتر مالی فقط الحاقی است؛ هیچ ردیفی به‌روزرسانی یا حذف نمی‌شود.</summary>
        private void EnsureLedgerIsAppendOnly()
        {
            foreach (var entry in ChangeTracker.Entries())
            {
                if ((entry.Entity is Application.Entities.LedgerTransaction or Application.Entities.LedgerLine)
                    && (entry.State is EntityState.Modified or EntityState.Deleted))
                {
                    throw new InvalidOperationException("Ledger entries are append-only and cannot be updated or deleted.");
                }
            }
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            EnsureLedgerIsAppendOnly();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            EnsureLedgerIsAppendOnly();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
    }
}