using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.DTOs.Return;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Services;

/// <summary>
/// Batch 64 — درخواست مرجوعی بسته‌به‌بسته: پنجرهٔ ۷ روز، مقدار قابل مرجوع، تصمیم فروشنده/ادمین،
/// مرجوعی جزئی، سهم فروشنده و بازگشت موجودی فقط برای کالای قابل‌فروش.
/// </summary>
public class Phase15Batch64ReturnRequestTests : BaseIntegrationTest
{
    public Phase15Batch64ReturnRequestTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private IOrderService OrderService => GetService<IOrderService>();
    private IPaymentService PaymentService => GetService<IPaymentService>();
    private IReturnRequestService ReturnService => GetService<IReturnRequestService>();
    private IInventoryService InventoryService => GetService<IInventoryService>();

    [Fact]
    public async Task Customer_CanRequestWithinSevenDays_AndSellerApprovesPartialReturn()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 2m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "one item arrived damaged",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        request.Status.Should().Be(ReturnRequestStatus.Requested);
        request.Items.Should().ContainSingle();
        request.Items[0].RefundAmount.Should().Be(100_000m);
        request.Items[0].SellerClawbackAmount.Should().BeNull("the seller clawback is internal to the marketplace");

        // Only the seller of the parcel can decide.
        SetCurrentUser(order.SellerUserId, "Seller");
        var approved = await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = request.Items[0].ReturnRequestItemId, Restock = true } }
        });

        approved.Status.Should().Be(ReturnRequestStatus.Approved);
        approved.RefundAmount.Should().Be(100_000m);
        approved.SellerClawbackAmount.Should().Be(90_000m);
        approved.RefundRequestedAtUtc.Should().NotBeNull();
        approved.Items[0].Restocked.Should().BeTrue();

        Db.ChangeTracker.Clear();
        var orderItem = await Db.OrderItem.AsNoTracking().SingleAsync(i => i.OrderItemId == order.OrderItemId);
        orderItem.ReturnedQuantity.Should().Be(1m);
        orderItem.RemainingReturnableQuantity.Should().Be(1m);

        var group = await Db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderSellerGroupId == order.GroupId);
        group.Status.Should().Be(SellerGroupStatus.Delivered, "only part of the parcel was returned");

        // 10 initially, 2 reserved by checkout, 1 restocked by the approved return.
        (await InventoryService.GetAvailableAsync(order.ListingId)).Should().Be(9m);

        var debt = await Db.SellerDebt.AsNoTracking().SingleAsync(d => d.SellerId == order.SellerId);
        debt.OriginalAmount.Should().Be(90_000m);
    }

    [Fact]
    public async Task ApprovingTheWholeParcel_ReturnsTheShippingAndMarksGroupAndOrderReturned()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 2m, shippingCost: 50m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "changed my mind",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 2m } }
        });

        request.RefundAmount.Should().Be(0m, "the refund is finalised on approval");

        SetCurrentUser(order.SellerUserId, "Seller");
        var approved = await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = request.Items[0].ReturnRequestItemId, Restock = true } }
        });

        approved.RefundAmount.Should().Be(200_050m, "items plus the parcel shipping");
        approved.SellerClawbackAmount.Should().Be(180_050m, "seller share plus shipping");

        Db.ChangeTracker.Clear();
        (await Db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderSellerGroupId == order.GroupId))
            .Status.Should().Be(SellerGroupStatus.Returned);
        (await Db.Order.AsNoTracking().SingleAsync(o => o.OrderId == order.OrderId))
            .Status.Should().Be(OrderStatus.Returned);
    }

    [Fact]
    public async Task AnotherCustomersOrder_IsNotFound()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        var (otherUser, _) = await CreateUserAsync();
        SetCurrentUser(otherUser.UserId, "Customer");

        var act = () => ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "not mine",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        await act.Should().ThrowAsync<NotFoundException>(
            "another customer's order must look like a missing order, not a forbidden one");
    }

    [Fact]
    public async Task RequestOutsideTheSevenDayWindow_IsRejected()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        Db.ChangeTracker.Clear();
        var group = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderSellerGroupId == order.GroupId);
        Db.Entry(group).Property(nameof(OrderSellerGroup.DeliveredAt)).CurrentValue = DateTime.UtcNow.AddDays(-8);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var act = () => ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "late",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        var ex = await act.Should().ThrowAsync<ConflictException>();
        ex.And.Code.Should().Be("RETURN_WINDOW_CLOSED");
    }

    [Fact]
    public async Task TwoRequestsCannotReturnMoreThanTheOrderedQuantity()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 2m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "first return",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        var act = () => ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "second return",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 2m } }
        });

        var ex = await act.Should().ThrowAsync<ConflictException>();
        ex.And.Code.Should().Be("RETURN_QUANTITY_EXCEEDED");
    }

    [Fact]
    public async Task AfterApproval_TheRemainingQuantityCanStillBeRequested()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 2m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var first = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "first item",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        SetCurrentUser(order.SellerUserId, "Seller");
        await ReturnService.DecideAsync(first.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = first.Items[0].ReturnRequestItemId, Restock = true } }
        });

        SetCurrentUser(order.BuyerUserId, "Customer");
        var second = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "second item",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        second.Status.Should().Be(ReturnRequestStatus.Requested);

        var tooMany = () => ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "third item",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        var ex = await tooMany.Should().ThrowAsync<ConflictException>();
        ex.And.Code.Should().Be("RETURN_QUANTITY_EXCEEDED");
    }

    [Fact]
    public async Task AnotherSeller_CannotDecideTheRequest()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "damaged",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        var (otherSellerUser, _) = await CreateUserAsync();
        var otherSeller = new Seller
        {
            UserId = otherSellerUser.UserId,
            StoreName = $"B64Other-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        Db.Seller.Add(otherSeller);
        await Db.SaveChangesAsync();

        SetCurrentUser(otherSellerUser.UserId, "Seller");
        var act = () => ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true
        });

        var ex = await act.Should().ThrowAsync<ForbiddenException>();
        ex.And.Code.Should().Be("RETURN_REQUEST_FORBIDDEN");
    }

    [Fact]
    public async Task ApprovalDoesNotRestockWhenTheListingIsNoLongerSellable()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "damaged",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        Db.ChangeTracker.Clear();
        var listing = await Db.SellerProduct.AsTracking().SingleAsync(l => l.ListingId == order.ListingId);
        listing.Status = SellerProductStatus.Inactive;
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var availableBefore = await InventoryService.GetAvailableAsync(order.ListingId);

        SetCurrentUser(order.SellerUserId, "Seller");
        var approved = await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = request.Items[0].ReturnRequestItemId, Restock = true } }
        });

        approved.Items[0].Restocked.Should().BeFalse("an inactive listing is not sellable");
        (await InventoryService.GetAvailableAsync(order.ListingId)).Should().Be(availableBefore);
    }

    [Fact]
    public async Task Rejection_LeavesStockAndSellerDebtsUntouched()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "changed my mind",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        var availableBefore = await InventoryService.GetAvailableAsync(order.ListingId);

        SetCurrentUser(order.SellerUserId, "Seller");
        var rejected = await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = false,
            Note = "outside the return policy"
        });

        rejected.Status.Should().Be(ReturnRequestStatus.Rejected);
        rejected.RefundAmount.Should().Be(0m);
        (await InventoryService.GetAvailableAsync(order.ListingId)).Should().Be(availableBefore);
        (await Db.SellerDebt.CountAsync(d => d.SellerId == order.SellerId)).Should().Be(0);
    }

    [Fact]
    public async Task AdminConfirmRefund_RecordsTheBankReferenceIdempotently()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "damaged",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        SetCurrentUser(order.SellerUserId, "Seller");
        await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = request.Items[0].ReturnRequestItemId, Restock = true } }
        });

        SetCurrentUser(1, "Admin");
        var confirmed = await ReturnService.ConfirmRefundAsync(request.ReturnRequestId, new ConfirmReturnRefundDto
        {
            BankReference = "BANK-B64-1"
        });

        confirmed.RefundedAtUtc.Should().NotBeNull();
        confirmed.RefundReference.Should().Be("BANK-B64-1");

        var again = () => ReturnService.ConfirmRefundAsync(request.ReturnRequestId, new ConfirmReturnRefundDto
        {
            BankReference = "BANK-B64-2"
        });
        var ex = await again.Should().ThrowAsync<BusinessRuleViolationException>();
        ex.And.Code.Should().Be("RETURN_REFUND_ALREADY_CONFIRMED");
    }

    [Fact]
    public async Task ReturnRefund_IsPostedToTheLedgerAndBalanced()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 1m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "damaged",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        SetCurrentUser(order.SellerUserId, "Seller");
        await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = request.Items[0].ReturnRequestItemId, Restock = false } }
        });

        var ledger = GetService<ILedgerService>();
        var requested = await ledger.GetTrialBalanceAsync();

        requested.TotalDebit.Should().Be(requested.TotalCredit, "the return refund entry must balance");
        requested.Rows.Single(r => r.Account == LedgerAccounts.CustomerRefundPayable)
            .Balance.Should().Be(-100_000m, "the customer is owed the returned amount");

        SetCurrentUser(1, "Admin");
        await ReturnService.ConfirmRefundAsync(request.ReturnRequestId, new ConfirmReturnRefundDto
        {
            BankReference = "BANK-B64-LEDGER"
        });

        var confirmed = await ledger.GetTrialBalanceAsync();
        confirmed.TotalDebit.Should().Be(confirmed.TotalCredit);
        confirmed.Rows.Single(r => r.Account == LedgerAccounts.CustomerRefundPayable)
            .Balance.Should().Be(0m, "the confirmed refund settles the customer payable");
        confirmed.Rows.Single(r => r.Account == LedgerAccounts.Bank)
            .CreditTotal.Should().BeGreaterThanOrEqualTo(100_000m);
    }

    [Fact]
    public async Task FullAdminReturnAfterAPartialReturn_DoesNotClawBackTheSameAmountTwice()
    {
        var order = await CreateDeliveredOrderAsync(price: 100_000m, quantity: 2m);
        SetCurrentUser(order.BuyerUserId, "Customer");

        var request = await ReturnService.CreateAsync(order.OrderId, new CreateReturnRequestDto
        {
            OrderSellerGroupId = order.GroupId,
            Reason = "one item is damaged",
            Items = { new CreateReturnRequestItemDto { OrderItemId = order.OrderItemId, Quantity = 1m } }
        });

        SetCurrentUser(order.SellerUserId, "Seller");
        await ReturnService.DecideAsync(request.ReturnRequestId, new DecideReturnRequestDto
        {
            Approved = true,
            Items = { new ReturnDecisionItemDto { ReturnRequestItemId = request.Items[0].ReturnRequestItemId, Restock = false } }
        });

        Db.ChangeTracker.Clear();
        var payout = await Db.SellerPayout.AsNoTracking().SingleAsync(p => p.OrderSellerGroupId == order.GroupId);
        payout.Status.Should().Be(PayoutStatus.Pending);

        (await Db.SellerDebt.AsNoTracking().SingleAsync(d => d.OrderSellerGroupId == order.GroupId))
            .OriginalAmount.Should().Be(90_000m);

        // The admin now returns the rest through the existing reversal path.
        SetCurrentUser(1, "Admin");
        await OrderService.MarkReturnedAsync(order.OrderId);
        Db.ChangeTracker.Clear();

        (await Db.SellerPayout.AsNoTracking().SingleAsync(p => p.OrderSellerGroupId == order.GroupId))
            .Status.Should().Be(PayoutStatus.Cancelled);

        var debt = await Db.SellerDebt.AsNoTracking().SingleAsync(d => d.OrderSellerGroupId == order.GroupId);
        debt.IsSettled.Should().BeTrue("the payout was cancelled, so the seller never received the money");

        (await Db.Order.AsNoTracking().SingleAsync(o => o.OrderId == order.OrderId))
            .Status.Should().Be(OrderStatus.Returned);
    }

    // ==================== helpers ====================

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<(User User, Customer Customer)> CreateUserAsync()
    {
        var user = new User
        {
            FirstName = "B64",
            LastName = "User",
            PhoneNumber = $"0918{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var customer = new Customer { UserId = user.UserId };
        Db.Customer.Add(customer);
        await Db.SaveChangesAsync();

        return (user, customer);
    }

    private async Task<(int OrderId, int BuyerUserId, int SellerUserId, int SellerId, int GroupId, int OrderItemId, int ListingId)>
        CreateDeliveredOrderAsync(decimal price, decimal quantity, decimal shippingCost = 0m)
    {
        var (sellerUser, _) = await CreateUserAsync();
        var (sellerId, listingId) = await CreateSellerWithListingAsync(sellerUser.UserId, price, stock: 10m);

        var (buyerUser, buyer) = await CreateUserAsync();
        SetCurrentUser(buyerUser.UserId, "Customer");

        var order = await OrderService.CreateEmptyOrderAsync(
            buyer.CustomerId, "B64 Buyer", "Tehran", "09120000000");
        await OrderService.AddItemsToOrderAsync(order.OrderId, new[] { new AddOrderItemDto
        {
            ListingId = listingId,
            Quantity = quantity
        } });

        if (shippingCost > 0)
        {
            Db.ChangeTracker.Clear();
            var trackedOrder = await Db.Order.AsTracking()
                .Include(o => o.OrderItems)
                .SingleAsync(o => o.OrderId == order.OrderId);
            trackedOrder.ApplyDiscountsAndShipping(0m, shippingCost, null, null);
            var trackedGroup = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderId == order.OrderId);
            trackedGroup.ApplyPricing(0m, 0m, shippingCost);
            await Db.SaveChangesAsync();
        }

        Db.ChangeTracker.Clear();

        var initiation = await PaymentService.InitiateAsync(order.OrderId, null);
        await PaymentService.VerifyAsync(initiation.Authority!);

        Db.ChangeTracker.Clear();
        var group = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderId == order.OrderId);
        group.MarkShipped("Post", $"TRK-{Guid.NewGuid():N}"[..12], DateTime.UtcNow);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        // Use the real delivery path so the seller payout (and ledger entry) exist, like production.
        await OrderService.MarkDeliveredAsync(order.OrderId);
        Db.ChangeTracker.Clear();

        var item = await Db.OrderItem.AsNoTracking().SingleAsync(i => i.OrderId == order.OrderId);

        return (order.OrderId, buyerUser.UserId, sellerUser.UserId, sellerId, group.OrderSellerGroupId, item.OrderItemId, listingId);
    }

    private async Task<(int SellerId, int ListingId)> CreateSellerWithListingAsync(
        int sellerUserId,
        decimal price,
        decimal stock)
    {
        var seller = new Seller
        {
            UserId = sellerUserId,
            StoreName = $"B64Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        Db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B64-{Guid.NewGuid():N}"[..30],
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        Db.Product.Add(product);
        await Db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        Db.ProductVariant.Add(variant);
        await Db.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = SellerProductStatus.Active
        };
        Db.SellerProduct.Add(listing);
        await Db.SaveChangesAsync();

        var warehouse = await Db.Warehouse.FirstAsync(w => w.SellerId == null);
        Db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, stock));
        await Db.SaveChangesAsync();

        return (seller.SellerId, listing.ListingId);
    }
}