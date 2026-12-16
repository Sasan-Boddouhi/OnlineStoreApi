using Application.Entities;
using Application.Exceptions;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Online_Store_Application.Filters;

/// <summary>
/// Phase 16 (Batch 94) — مسیرهای اختصاصی مارکت‌پلیس چندفروشنده را در حالت <see cref="StoreMode.SingleVendor"/>
/// با خطای 409 (<c>MARKETPLACE_DISABLED</c>) مسدود می‌کند.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class MarketplaceOnlyAttribute : TypeFilterAttribute
{
    public MarketplaceOnlyAttribute() : base(typeof(MarketplaceOnlyFilter))
    {
    }

    private sealed class MarketplaceOnlyFilter : IAsyncActionFilter
    {
        private readonly IStoreSettingsService _storeSettings;

        public MarketplaceOnlyFilter(IStoreSettingsService storeSettings)
        {
            _storeSettings = storeSettings;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var mode = await _storeSettings.GetStoreModeAsync(context.HttpContext.RequestAborted);
            if (mode == StoreMode.SingleVendor)
                throw new ConflictException(ErrorCodes.MarketplaceDisabled.Message, ErrorCodes.MarketplaceDisabled.Code);

            await next();
        }
    }
}