using Asp.Versioning;
using BusinessLogic.DTOs.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Authorization;

/// <summary>
/// Batch 40 (SEC-01): فهرست کامل endpointها و مجوز مورد انتظار هرکدام.
/// هر endpoint تازه باید آگاهانه در این جدول ثبت شود؛ endpoint بدون هیچ ویژگی مجوز
/// با سیاست پیش‌فرض (fallback) فقط برای کاربر احراز هویت‌شده باز است.
/// </summary>
public sealed class EndpointAuthorizationInventoryTests : IClassFixture<IntegrationTestFactory<Program>>
{
    private const string Anonymous = "Anonymous";
    private const string Authenticated = "Authenticated";
    private const string AdminOnly = "Policy:AdminOnly";
    private const string CanManageCatalog = "Policy:CanManageCatalog";
    private const string AuthenticatedAdminOnly = "Authenticated + Policy:AdminOnly";

    /// <summary>کلید: «METHOD route»؛ مقدار: وضعیت مجوز مؤثر endpoint.</summary>
    private static readonly IReadOnlyDictionary<string, string> Expected = new Dictionary<string, string>
    {
        // Batch 52 (OPS-07): خروجی تفصیلی (نام وابستگی‌ها) بیرون از Development فقط برای مدیر.
        // این جدول در محیط Testing ساخته می‌شود؛ در Development همین endpoint ناشناس است.
        ["GET /health"] = AdminOnly,
        ["GET /health/live"] = Anonymous,
        ["GET /health/ready"] = Anonymous,
        ["DELETE api/v{version:apiVersion}/Categories/{id:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/Cities/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/Listings/{id:int}"] = Authenticated,
        ["DELETE api/v{version:apiVersion}/Products/{id:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/Products/{id:int}/variants/{variantId:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/Provinces/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/Roles/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/Sellers/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/Subcategories/{id:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/Users/me/addresses/{addressId:int}"] = Authenticated,
        ["DELETE api/v{version:apiVersion}/Users/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/Warehouses/{id:int}"] = Authenticated,
        // Batch 47: a user revokes one of their own sessions.
        ["DELETE api/v{version:apiVersion}/auth/sessions/{id:guid}"] = Authenticated,
        ["DELETE api/v{version:apiVersion}/brands/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/carts/current"] = Anonymous,
        ["DELETE api/v{version:apiVersion}/carts/items/{listingId:int}"] = Anonymous,
        ["DELETE api/v{version:apiVersion}/coupons/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/products/{productId:int}/images/{imageId:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/reviews/product/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/reviews/seller/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/shipping-methods/{id:int}"] = AdminOnly,
        ["GET /version"] = Anonymous,
        ["GET api/v{version:apiVersion}/Categories"] = Anonymous,
        // Batch 56: پیکربندی عمومی اپ حتی برای نسخهٔ قدیمی باز است.
        ["GET api/v{version:apiVersion}/app/config"] = Anonymous,
        ["GET api/v{version:apiVersion}/Categories/tree"] = Anonymous,
        ["GET api/v{version:apiVersion}/Categories/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Cities"] = Anonymous,
        ["GET api/v{version:apiVersion}/Cities/by-province/{provinceId:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Cities/{id:int}"] = Anonymous,
        // Batch 51 (FIN-07): گزارش‌های دفتر مالی فقط ادمین.
        ["GET api/v{version:apiVersion}/finance/ledger"] = AdminOnly,
        ["GET api/v{version:apiVersion}/finance/trial-balance"] = AdminOnly,
        ["GET api/v{version:apiVersion}/inventory/available/{listingId:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/invoices/by-order/{orderId:int}"] = Authenticated,
        ["GET api/v{version:apiVersion}/invoices/my"] = Authenticated,
        ["GET api/v{version:apiVersion}/invoices/{id:int}"] = Authenticated,
        ["GET api/v{version:apiVersion}/Listings"] = Anonymous,
        ["GET api/v{version:apiVersion}/Listings/variant/{variantId:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Listings/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/payments"] = AdminOnly,
        ["GET api/v{version:apiVersion}/payments/order/{orderId:int}"] = Authenticated,
        ["GET api/v{version:apiVersion}/payments/refunds"] = AdminOnly,
        ["GET api/v{version:apiVersion}/payments/review"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Products"] = Anonymous,
        ["GET api/v{version:apiVersion}/Products/by-slug/{slug}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Products/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Products/{id:int}/attributes"] = Anonymous,
        ["GET api/v{version:apiVersion}/Products/{id:int}/variants"] = Anonymous,
        ["GET api/v{version:apiVersion}/Provinces"] = Anonymous,
        ["GET api/v{version:apiVersion}/Provinces/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Roles"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Roles/code/{code}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Roles/permissions"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Roles/permissions/{id:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Roles/{id:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/seller-payouts"] = AuthenticatedAdminOnly,
        ["GET api/v{version:apiVersion}/seller-payouts/my"] = Authenticated,
        ["GET api/v{version:apiVersion}/Sellers"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Sellers/by-slug/{slug}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Sellers/me"] = Authenticated,
        ["GET api/v{version:apiVersion}/Sellers/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Subcategories"] = Anonymous,
        ["GET api/v{version:apiVersion}/Subcategories/by-category/{categoryId:int}/count"] = Anonymous,
        ["GET api/v{version:apiVersion}/Subcategories/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/Users"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Users/me"] = Authenticated,
        ["GET api/v{version:apiVersion}/Users/me/addresses"] = Authenticated,
        ["GET api/v{version:apiVersion}/Users/{id:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Warehouses"] = Authenticated,
        ["GET api/v{version:apiVersion}/Warehouses/{id:int}"] = Authenticated,
        ["GET api/v{version:apiVersion}/auth/me"] = Authenticated,
        ["GET api/v{version:apiVersion}/auth/sessions"] = Authenticated,
        ["GET api/v{version:apiVersion}/brands"] = Anonymous,
        ["GET api/v{version:apiVersion}/brands/by-slug/{slug}"] = Anonymous,
        ["GET api/v{version:apiVersion}/exchange-rates"] = Anonymous,
        ["GET api/v{version:apiVersion}/admin/exchange-rates"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/admin/exchange-rates/{currencyCode}"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/exchange-rates/refresh"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/exchange-rates/{currencyCode}/history"] = AdminOnly,
        ["GET api/v{version:apiVersion}/proxy-orders/config"] = Anonymous,
        ["POST api/v{version:apiVersion}/proxy-orders/inspect-url"] = Anonymous,
        ["POST api/v{version:apiVersion}/proxy-orders/quote"] = Anonymous,
        ["POST api/v{version:apiVersion}/proxy-orders"] = Authenticated,
        ["GET api/v{version:apiVersion}/proxy-orders/my"] = Authenticated,
        ["GET api/v{version:apiVersion}/proxy-orders/{id:int}"] = Authenticated,
        ["POST api/v{version:apiVersion}/proxy-orders/{id:int}/receipt"] = Authenticated,
        ["POST api/v{version:apiVersion}/proxy-orders/{id:int}/receipt/upload"] = Authenticated,
        ["GET api/v{version:apiVersion}/proxy-orders/{id:int}/receipt/file"] = Authenticated,
        ["POST api/v{version:apiVersion}/proxy-orders/{id:int}/cancel"] = Authenticated,
        ["GET api/v{version:apiVersion}/admin/proxy-orders"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/proxy-orders/{id:int}/confirm-payment"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/proxy-orders/{id:int}/reject-receipt"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/proxy-orders/{id:int}/adjust-quote"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/proxy-orders/{id:int}/status"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/proxy-orders/{id:int}/refund"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/proxy-orders/settings"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/admin/proxy-orders/settings"] = AdminOnly,
        ["GET api/v{version:apiVersion}/brands/{id:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/carts/current"] = Anonymous,
        ["GET api/v{version:apiVersion}/audit-logs"] = AdminOnly,
        ["GET api/v{version:apiVersion}/coupons"] = AdminOnly,
        ["GET api/v{version:apiVersion}/coupons/{id:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/coupons/{id:int}/usage"] = AdminOnly,
        ["GET api/v{version:apiVersion}/orders"] = Authenticated,
        ["GET api/v{version:apiVersion}/orders/admin"] = AuthenticatedAdminOnly,
        ["GET api/v{version:apiVersion}/orders/{id:int}"] = Authenticated,
        ["GET api/v{version:apiVersion}/orders/{id:int}/receipt"] = Authenticated,
        // Batch 64: customers see the return requests of their own order; admins see any.
        ["GET api/v{version:apiVersion}/orders/{orderId:int}/return-requests"] = Authenticated,
        ["GET api/v{version:apiVersion}/return-requests"] = Authenticated,
        ["GET api/v{version:apiVersion}/products/{productId:int}/images"] = Anonymous,
        ["GET api/v{version:apiVersion}/reviews/product/pending"] = AdminOnly,
        ["GET api/v{version:apiVersion}/reviews/product/{productId:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/reviews/seller/pending"] = AdminOnly,
        ["GET api/v{version:apiVersion}/reviews/seller/{sellerId:int}"] = Anonymous,
        ["GET api/v{version:apiVersion}/seller-payouts"] = AuthenticatedAdminOnly,
        ["GET api/v{version:apiVersion}/seller-payouts/my"] = Authenticated,
        ["GET api/v{version:apiVersion}/sellers/orders/{orderId:int}"] = Authenticated,
        // Batch 65: the current seller's own orders, debts and statement (identity from the token, not the route).
        ["GET api/v{version:apiVersion}/sellers/me/orders"] = Authenticated,
        ["GET api/v{version:apiVersion}/sellers/me/debts"] = Authenticated,
        ["GET api/v{version:apiVersion}/sellers/me/statement"] = Authenticated,
        ["GET api/v{version:apiVersion}/sellers/{sellerId:int}/dashboard/recent-orders"] = Authenticated,
        ["GET api/v{version:apiVersion}/sellers/{sellerId:int}/dashboard/summary"] = Authenticated,
        ["GET api/v{version:apiVersion}/sellers/{sellerId:int}/dashboard/top-products"] = Authenticated,
        ["GET api/v{version:apiVersion}/shipping-methods"] = Anonymous,
        ["GET api/v{version:apiVersion}/shipping-methods/{id:int}"] = Anonymous,
        ["PATCH api/v{version:apiVersion}/Listings/{id:int}/price"] = Authenticated,
        ["PATCH api/v{version:apiVersion}/Users/{id:int}"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Categories"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/Cities"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Listings"] = Authenticated,
        ["POST api/v{version:apiVersion}/Listings/{id:int}/inventory"] = Authenticated,
        ["POST api/v{version:apiVersion}/payments/initiate"] = Authenticated,
        ["POST api/v{version:apiVersion}/payments/verify"] = Authenticated,
        ["POST api/v{version:apiVersion}/payments/verify-by-authority"] = AdminOnly,
        ["POST api/v{version:apiVersion}/payments/{paymentId:int}/refund"] = AdminOnly,
        // Batch 42 (FIN-12): صف برگشت وجه و صف بررسی دستی.
        ["POST api/v{version:apiVersion}/payments/{paymentId:int}/refund/confirm"] = AdminOnly,
        ["POST api/v{version:apiVersion}/payments/{paymentId:int}/review/resolve"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Products"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/Products/{id:int}/attributes"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/Products/{id:int}/variants"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/Provinces"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Roles"] = AdminOnly,
        ["POST api/v{version:apiVersion}/seller-payouts/{id:int}/cancel"] = AuthenticatedAdminOnly,
        ["POST api/v{version:apiVersion}/seller-payouts/{id:int}/pay"] = AuthenticatedAdminOnly,
        ["POST api/v{version:apiVersion}/Sellers"] = Authenticated,
        ["POST api/v{version:apiVersion}/Subcategories"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/Users"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Users/me/addresses"] = Authenticated,
        ["POST api/v{version:apiVersion}/Warehouses"] = Authenticated,
        ["POST api/v{version:apiVersion}/auth/login"] = Anonymous,
        ["POST api/v{version:apiVersion}/auth/logout"] = Authenticated,
        ["POST api/v{version:apiVersion}/auth/logout-all"] = Authenticated,
        // Batch 46: OTP send/verify are the first steps of registration, so they are public (rate-limited per IP and phone).
        ["POST api/v{version:apiVersion}/auth/otp/send"] = Anonymous,
        ["POST api/v{version:apiVersion}/auth/otp/verify"] = Anonymous,
        // Batch 47: forgot/reset are used without a session (OTP, generic answer); change needs the current password.
        ["POST api/v{version:apiVersion}/auth/password/change"] = Authenticated,
        ["POST api/v{version:apiVersion}/auth/password/forgot"] = Anonymous,
        ["POST api/v{version:apiVersion}/auth/password/reset"] = Anonymous,
        ["POST api/v{version:apiVersion}/auth/refresh"] = Anonymous,
        ["POST api/v{version:apiVersion}/auth/register"] = Anonymous,
        ["POST api/v{version:apiVersion}/brands"] = AdminOnly,
        ["POST api/v{version:apiVersion}/carts/checkout"] = Authenticated,
        ["POST api/v{version:apiVersion}/carts/items"] = Anonymous,
        ["POST api/v{version:apiVersion}/carts/merge"] = Authenticated,
        // Batch 63: the quote previews checkout totals and writes nothing; guests may use it.
        ["POST api/v{version:apiVersion}/carts/quote"] = Anonymous,
        ["POST api/v{version:apiVersion}/coupons"] = AdminOnly,
        ["POST api/v{version:apiVersion}/orders/{id:int}/cancel"] = Authenticated,
        ["POST api/v{version:apiVersion}/orders/{id:int}/deliver"] = AuthenticatedAdminOnly,
        ["POST api/v{version:apiVersion}/orders/{id:int}/return"] = AuthenticatedAdminOnly,
        // Batch 64: the customer creates a return request; the seller/admin decides and the admin confirms the refund.
        ["POST api/v{version:apiVersion}/orders/{orderId:int}/return-requests"] = Authenticated,
        ["POST api/v{version:apiVersion}/return-requests/{returnRequestId:int}/decision"] = Authenticated,
        ["POST api/v{version:apiVersion}/return-requests/{returnRequestId:int}/refund/confirm"] = AuthenticatedAdminOnly,
        ["POST api/v{version:apiVersion}/products/{productId:int}/images"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/products/{productId:int}/images/url"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/reviews/product/{id:int}/reject"] = AdminOnly,
        ["POST api/v{version:apiVersion}/reviews/product/{productId:int}"] = Authenticated,
        ["POST api/v{version:apiVersion}/reviews/product/{reviewId:int}/approve"] = AdminOnly,
        ["POST api/v{version:apiVersion}/reviews/seller/{id:int}/reject"] = AdminOnly,
        ["POST api/v{version:apiVersion}/reviews/seller/{reviewId:int}/approve"] = AdminOnly,
        ["POST api/v{version:apiVersion}/reviews/seller/{sellerId:int}"] = Authenticated,
        ["POST api/v{version:apiVersion}/seller-payouts/{id:int}/cancel"] = AuthenticatedAdminOnly,
        ["POST api/v{version:apiVersion}/seller-payouts/{id:int}/pay"] = AuthenticatedAdminOnly,
        ["POST api/v{version:apiVersion}/sellers/orders/{orderId:int}/groups/{groupId:int}/deliver"] = Authenticated,
        ["POST api/v{version:apiVersion}/sellers/orders/{orderId:int}/groups/{groupId:int}/ship"] = Authenticated,
        ["POST api/v{version:apiVersion}/shipping-methods"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Categories/{id:int}"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/Cities/{id:int}"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Listings/{id:int}"] = Authenticated,
        ["PUT api/v{version:apiVersion}/Products/{id:int}"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/Products/{id:int}/variants/{variantId:int}"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/Provinces/{id:int}"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Roles/{id:int}"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Sellers/{id:int}"] = Authenticated,
        ["PUT api/v{version:apiVersion}/Sellers/{id:int}/admin"] = AdminOnly,
        // Batch 50 (CEO-03): فروشنده مدارک KYC می‌فرستد؛ تصمیم تأیید/رد/تعلیق فقط با ادمین است.
        ["PUT api/v{version:apiVersion}/Sellers/me/kyc"] = Authenticated,
        ["POST api/v{version:apiVersion}/Sellers/{id:int}/approve"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Sellers/{id:int}/reject"] = AdminOnly,
        ["POST api/v{version:apiVersion}/Sellers/{id:int}/suspend"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Subcategories/{id:int}"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/Users/me"] = Authenticated,
        ["PUT api/v{version:apiVersion}/Users/me/addresses/{addressId:int}"] = Authenticated,
        ["PUT api/v{version:apiVersion}/Users/{id:int}"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Users/{id:int}/roles"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Warehouses/{id:int}"] = Authenticated,
        ["PUT api/v{version:apiVersion}/brands/{id:int}"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/carts/items/{listingId:int}"] = Anonymous,
        ["PUT api/v{version:apiVersion}/coupons/{id:int}"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/shipping-methods/{id:int}"] = AdminOnly,
        // Phase 16 (Batch 94): تنظیمات عمومی فروشگاه، تنظیمات ادمین و ثبت پیشنهاد فروش مستقیم فروشگاه.
        ["GET api/v{version:apiVersion}/store/settings"] = Anonymous,
        ["PUT api/v{version:apiVersion}/admin/store/settings"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/Products/{productId:int}/variants/{variantId:int}/offer"] = CanManageCatalog,
        // Phase 16 (Batch 95): دریافت دسته‌بندی با اسلاگ سئو.
        ["GET api/v{version:apiVersion}/Categories/by-slug/{slug}"] = Anonymous,
        // Phase 16 (Batch 96): قالب ویژگی‌های دسته‌بندی، مشخصات فنی محصول و پریست‌های صنفی.
        ["GET api/v{version:apiVersion}/attributes"] = Anonymous,
        ["GET api/v{version:apiVersion}/attributes/{id:int}"] = Anonymous,
        ["POST api/v{version:apiVersion}/attributes"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/attributes/{id:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/attributes/{id:int}"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/attributes/{id:int}/options"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/attributes/{id:int}/options/{optionId:int}"] = CanManageCatalog,
        ["GET api/v{version:apiVersion}/categories/{categoryId:int}/attributes"] = Anonymous,
        ["POST api/v{version:apiVersion}/categories/{categoryId:int}/attributes"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/categories/{categoryId:int}/attributes/{attributeDefinitionId:int}"] = CanManageCatalog,
        ["GET api/v{version:apiVersion}/products/{productId:int}/specs"] = Anonymous,
        ["PUT api/v{version:apiVersion}/products/{productId:int}/specs"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/admin/catalog/apply-preset/{presetName}"] = AdminOnly,
        // Phase 16 (Batch 97): فیلترهای جانبی محصولات (Faceted Search).
        ["GET api/v{version:apiVersion}/Products/facets"] = Anonymous,
        // Phase 16 (Batch 98): CMS ویترین، لیست علاقه‌مندی‌ها و اطلاع‌رسانی موجودشدن کالا.
        ["GET api/v{version:apiVersion}/storefront/banners"] = Anonymous,
        ["GET api/v{version:apiVersion}/storefront/pages"] = Anonymous,
        ["GET api/v{version:apiVersion}/storefront/pages/{slug}"] = Anonymous,
        ["GET api/v{version:apiVersion}/storefront/menus"] = Anonymous,
        ["GET api/v{version:apiVersion}/admin/storefront/banners"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/storefront/banners"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/admin/storefront/banners/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/admin/storefront/banners/{id:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/storefront/pages"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/storefront/pages"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/admin/storefront/pages/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/admin/storefront/pages/{id:int}"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/storefront/menus"] = AdminOnly,
        ["PUT api/v{version:apiVersion}/admin/storefront/menus/{id:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/admin/storefront/menus/{id:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/wishlist"] = Authenticated,
        ["POST api/v{version:apiVersion}/wishlist/{productId:int}"] = Authenticated,
        ["DELETE api/v{version:apiVersion}/wishlist/{productId:int}"] = Authenticated,
        ["GET api/v{version:apiVersion}/stock-alerts/my"] = Authenticated,
        ["POST api/v{version:apiVersion}/products/variants/{variantId:int}/stock-alert"] = Anonymous,
        ["DELETE api/v{version:apiVersion}/products/variants/{variantId:int}/stock-alert"] = Authenticated,
        // Phase 17 (Batch 100): داشبورد تحلیلی و عملیاتی ادمین.
        ["GET api/v{version:apiVersion}/admin/analytics/overview"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/analytics/sales-series"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/analytics/top-products"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/analytics/low-stock"] = AdminOnly,
        // Phase 17 (Batch 101): کالکشن‌ها، برچسب‌ها و کالاهای مرتبط/مکمل.
        ["GET api/v{version:apiVersion}/collections"] = Anonymous,
        ["GET api/v{version:apiVersion}/admin/collections"] = CanManageCatalog,
        ["GET api/v{version:apiVersion}/collections/{slug}"] = Anonymous,
        ["POST api/v{version:apiVersion}/collections"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/collections/{id:int}"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/collections/{id:int}"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/collections/{id:int}/products"] = CanManageCatalog,
        ["GET api/v{version:apiVersion}/tags"] = Anonymous,
        ["POST api/v{version:apiVersion}/tags"] = CanManageCatalog,
        ["DELETE api/v{version:apiVersion}/tags/{id:int}"] = CanManageCatalog,
        ["PUT api/v{version:apiVersion}/products/{productId:int}/tags"] = CanManageCatalog,
        ["GET api/v{version:apiVersion}/products/{productId:int}/related"] = Anonymous,
        ["PUT api/v{version:apiVersion}/products/{productId:int}/related"] = CanManageCatalog,
        // Phase 17 (Batch 102): پرسش و پاسخ کالا و جست‌وجوی پیشنهادی لحظه‌ای.
        ["GET api/v{version:apiVersion}/products/{productId:int}/questions"] = Anonymous,
        ["POST api/v{version:apiVersion}/products/{productId:int}/questions"] = Authenticated,
        ["POST api/v{version:apiVersion}/questions/{questionId:int}/answers"] = Authenticated,
        ["POST api/v{version:apiVersion}/answers/{answerId:int}/helpful"] = Authenticated,
        ["GET api/v{version:apiVersion}/admin/questions"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/questions/{questionId:int}/moderate"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/answers/{answerId:int}/moderate"] = AdminOnly,
        ["GET api/v{version:apiVersion}/search/suggest"] = Anonymous,
        // Phase 17 (Batch 103): تعرفهٔ استانی ارسال و پلکان‌های قیمت عمده‌فروشی.
        ["GET api/v{version:apiVersion}/shipping-methods/{id:int}/zones"] = Anonymous,
        ["PUT api/v{version:apiVersion}/shipping-methods/{id:int}/zones/{provinceId:int}"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/shipping-methods/{id:int}/zones/{provinceId:int}"] = AdminOnly,
        ["GET api/v{version:apiVersion}/Listings/{id:int}/price-tiers"] = Anonymous,
        ["PUT api/v{version:apiVersion}/Listings/{id:int}/price-tiers"] = Authenticated,
        // Phase 17 (Batch 104): عملیات گروهی کاتالوگ، خروجی CSV، مانیتور/Retry صف Outbox و خوراک Sitemap.
        ["POST api/v{version:apiVersion}/admin/catalog/bulk-price"] = CanManageCatalog,
        ["POST api/v{version:apiVersion}/admin/catalog/bulk-stock"] = CanManageCatalog,
        ["GET api/v{version:apiVersion}/admin/exports/orders"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/exports/products"] = AdminOnly,
        ["GET api/v{version:apiVersion}/admin/outbox"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/outbox/{id:long}/retry"] = AdminOnly,
        ["GET api/v{version:apiVersion}/storefront/sitemap"] = Anonymous,
        // Phase 17 (Batch 105): کیف پول مشتری و خط زمانی وضعیت سفارش.
        ["GET api/v{version:apiVersion}/wallet/me"] = Authenticated,
        ["GET api/v{version:apiVersion}/admin/wallets/{userId:int}"] = AdminOnly,
        ["POST api/v{version:apiVersion}/admin/wallets/{userId:int}/adjust"] = AdminOnly,
        ["GET api/v{version:apiVersion}/orders/{id:int}/timeline"] = Authenticated,
        // Phase 17 (Batch 108): ورود مستقیم با OTP، آپلود مدیای عمومی ادمین، فرم تماس با ما و کارت‌به‌کارت.
        ["POST api/v{version:apiVersion}/auth/otp/login"] = Anonymous,
        ["POST api/v{version:apiVersion}/admin/media/upload"] = AdminOnly,
        ["DELETE api/v{version:apiVersion}/admin/media"] = AdminOnly,
        ["POST api/v{version:apiVersion}/storefront/contact"] = Anonymous,
        ["GET api/v{version:apiVersion}/admin/contact-messages"] = AdminOnly,
        ["PATCH api/v{version:apiVersion}/admin/contact-messages/{id:int}"] = AdminOnly,
        ["POST api/v{version:apiVersion}/orders/{id:int}/bank-transfer/receipt"] = Authenticated,
        ["POST api/v{version:apiVersion}/orders/{id:int}/bank-transfer/receipt/upload"] = Authenticated,
        ["GET api/v{version:apiVersion}/orders/{id:int}/bank-transfer/receipt/file"] = Authenticated,
        ["POST api/v{version:apiVersion}/orders/{id:int}/bank-transfer/confirm"] = AuthenticatedAdminOnly,
        // Phase 17 (Batch 112): ثبت ارسال سفارش توسط ادمین (تک‌فروشنده و چندفروشنده).
        ["POST api/v{version:apiVersion}/orders/{id:int}/ship"] = AuthenticatedAdminOnly,
    };

    private readonly IntegrationTestFactory<Program> _factory;

    public EndpointAuthorizationInventoryTests(IntegrationTestFactory<Program> factory) => _factory = factory;

    [Fact]
    public void EveryEndpoint_HasTheExpectedAuthorization()
    {
        using var client = _factory.CreateClient();

        var actual = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToDictionary(Describe, Classify);

        var unexpected = actual.Keys.Except(Expected.Keys).Select(k => $"{k} => {actual[k]} (در جدول نیست)");
        var missing = Expected.Keys.Except(actual.Keys).Select(k => $"{k} (endpoint وجود ندارد)");
        var mismatched = actual.Keys.Intersect(Expected.Keys)
            .Where(k => actual[k] != Expected[k])
            .Select(k => $"{k}: انتظار {Expected[k]}، واقعی {actual[k]}");

        unexpected.Concat(missing).Concat(mismatched).Should().BeEmpty();
    }

    [Fact]
    public async Task EndpointWithoutAuthorizationMetadata_RequiresAnAuthenticatedUser()
    {
        await _factory.InitializeDatabaseAsync();
        using var factory = WithProbeController();
        using var client = factory.CreateClient();

        var anonymous = await client.GetAsync(FallbackProbeController.Route);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { PhoneNumber = "09123456789", Password = "Test@123", DeviceId = "fallback-probe" });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options))!.AccessToken;

        using var request = new HttpRequestMessage(HttpMethod.Get, FallbackProbeController.Route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var authenticated = await client.SendAsync(request);
        authenticated.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // Batch 52 (OPS-07): «/health» از این فهرست بیرون آمد؛ بیرون از Development دیگر ناشناس نیست
    // و رفتار آن در HealthEndpointExposureTests سنجیده می‌شود.
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/version")]
    public async Task HealthAndVersionEndpoints_StayAnonymous(string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
        response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task UnknownRoute_StillReturnsNotFound_ForAnonymousCaller()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/v1/no-such-endpoint");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithProbeController() =>
        _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddControllers().AddApplicationPart(typeof(FallbackProbeController).Assembly)));

    private static string Describe(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? new[] { "GET" };
        var route = endpoint.RoutePattern.RawText ?? string.Empty;
        return $"{string.Join(",", methods)} {route}";
    }

    private static string Classify(Endpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null)
            return Anonymous;

        var tokens = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(d => !string.IsNullOrEmpty(d.Policy) ? $"Policy:{d.Policy}"
                : !string.IsNullOrEmpty(d.Roles) ? $"Roles:{d.Roles}"
                : Authenticated)
            .Concat(endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().Select(_ => "InlinePolicy"))
            .Distinct()
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToList();

        return tokens.Count == 0 ? "None (fallback)" : string.Join(" + ", tokens);
    }
}

/// <summary>
/// کنترلر آزمایشی بدون هیچ ویژگی مجوز؛ فقط در تست fallback به برنامه افزوده می‌شود.
/// </summary>
[ApiController]
[ApiVersionNeutral]
[Route(Route)]
public sealed class FallbackProbeController : ControllerBase
{
    public const string Route = "test/fallback-probe";

    [HttpGet]
    public IActionResult Get() => Ok(new { reached = true });
}