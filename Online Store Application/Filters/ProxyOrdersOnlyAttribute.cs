using Application.Entities;
using Application.Exceptions;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Online_Store_Application.Filters;

/// <summary>
/// Phase 18 (Batch 118) — مسیرهای خرید با لینک از خارج را وقتی <see cref="StoreSettings.EnableProxyOrders"/>
/// خاموش باشد با خطای 409 (<c>PROXY_ORDERS_DISABLED</c>) مسدود می‌کند تا هستهٔ white-label برای فروشگاه‌های عادی تمیز بماند.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ProxyOrdersOnlyAttribute : TypeFilterAttribute
{
    public ProxyOrdersOnlyAttribute() : base(typeof(ProxyOrdersOnlyFilter))
    {
    }

    private sealed class ProxyOrdersOnlyFilter : IAsyncActionFilter
    {
        private readonly IStoreSettingsService _storeSettings;

        public ProxyOrdersOnlyFilter(IStoreSettingsService storeSettings)
        {
            _storeSettings = storeSettings;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var settings = await _storeSettings.GetSettingsAsync(context.HttpContext.RequestAborted);
            if (!settings.EnableProxyOrders)
                throw new ConflictException(ErrorCodes.ProxyOrdersDisabled.Message, ErrorCodes.ProxyOrdersDisabled.Code);

            await next();
        }
    }
}