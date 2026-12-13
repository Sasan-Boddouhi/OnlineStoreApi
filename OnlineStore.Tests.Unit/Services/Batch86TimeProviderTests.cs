using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using Application.Options;
using AutoMapper;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace OnlineStore.Tests.Unit.Services;

public class Batch86TimeProviderTests
{
    [Fact]
    public async Task PaymentInitiationService_StaleOpenPayment_UsesInjectedTimeProvider_NotSystemClock()
    {
        var paymentCreatedAt = new DateTime(2099, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var nowAtRetry = new DateTimeOffset(2099, 6, 1, 13, 0, 0, TimeSpan.Zero); // 60 min later (> 15 min reuse window)
        var clock = new FakeTimeProvider(nowAtRetry);

        var customer = new Customer { CustomerId = 10, UserId = 42 };
        var order = new Order
        {
            OrderId = 100,
            CustomerId = 10,
            OrderDate = paymentCreatedAt
        };
        order.AddItem(new OrderItem(productId: 1, quantity: 1, unitPrice: 500_000m));

        var staleOpenPayment = new Payment
        {
            PaymentId = 55,
            OrderId = 100,
            InvoiceId = 77,
            Amount = 500_000m,
            State = PaymentState.Pending,
            TransactionId = "AUTH-OLD",
            PaymentDate = paymentCreatedAt,
            LastStateChangedAtUtc = paymentCreatedAt
        };

        var existingInvoice = Invoice.CreateReceipt(order, 1, paymentCreatedAt);
        existingInvoice.InvoiceId = 77;

        var uow = new Mock<IUnitOfWork>();
        var orderRepo = new Mock<IGenericRepository<Order>>();
        var customerRepo = new Mock<IGenericRepository<Customer>>();
        var paymentRepo = new Mock<IGenericRepository<Payment>>();
        var invoiceRepo = new Mock<IGenericRepository<Invoice>>();

        uow.Setup(u => u.Repository<Order>()).Returns(orderRepo.Object);
        uow.Setup(u => u.Repository<Customer>()).Returns(customerRepo.Object);
        uow.Setup(u => u.Repository<Payment>()).Returns(paymentRepo.Object);
        uow.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepo.Object);

        orderRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Order>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        customerRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Customer>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(customer);
        paymentRepo.Setup(r => r.ListAsync(It.IsAny<Spec<Payment>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Payment> { staleOpenPayment });
        invoiceRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Invoice>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingInvoice);

        Payment? addedPayment = null;
        paymentRepo.Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .Callback<Payment, CancellationToken>((p, _) => addedPayment = p)
            .Returns(Task.CompletedTask);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(42);
        currentUser.Setup(c => c.HasPermissionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var gateway = new Mock<IPaymentGateway>();
        gateway.Setup(g => g.InitiateAsync(It.IsAny<PaymentInitiationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PaymentInitiationResult(true, "AUTH-NEW", "https://pay.test/AUTH-NEW", null, null));
        gateway.Setup(g => g.BuildRedirectUrl(It.IsAny<string>()))
            .Returns<string>(a => $"https://pay.test/{a}");

        var audit = new Mock<IAuditService>();
        audit.Setup(a => a.RecordAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var settings = Options.Create(new PaymentGatewaySettings
        {
            CallbackUrl = "https://api.test/callback",
            OpenPaymentReuseMinutes = 15,
            MinimumAmountRial = 10_000m
        });

        var service = new PaymentInitiationService(
            uow.Object,
            Mock.Of<IMapper>(),
            gateway.Object,
            currentUser.Object,
            audit.Object,
            clock,
            settings,
            Mock.Of<ILogger<PaymentInitiationService>>());

        var result = await service.InitiateAsync(100, idempotencyKey: null);

        result.IsReplay.Should().BeFalse("open payment is 60 minutes old on the injected clock and exceeds OpenPaymentReuseMinutes");
        result.Authority.Should().Be("AUTH-NEW");
        staleOpenPayment.State.Should().Be(PaymentState.Cancelled);
        staleOpenPayment.LastStateChangedAtUtc.Should().Be(nowAtRetry.UtcDateTime);
        addedPayment.Should().NotBeNull();
        addedPayment!.PaymentDate.Should().Be(nowAtRetry.UtcDateTime);
        addedPayment.LastStateChangedAtUtc.Should().Be(nowAtRetry.UtcDateTime);
    }

    [Fact]
    public async Task OrderQueryService_GetOrderDetailsAsync_UsesInjectedTimeProvider_ForCanRequestReturn()
    {
        var deliveredAt = new DateTime(2099, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = new FakeTimeProvider(new DateTimeOffset(deliveredAt.AddDays(4), TimeSpan.Zero));

        var customer = new Customer { CustomerId = 10, UserId = 42 };
        var order = new Order
        {
            OrderId = 200,
            CustomerId = 10,
            OrderDate = deliveredAt.AddDays(-2)
        };
        var group = new OrderSellerGroup(sellerId: 5, commissionRate: 10m);
        group.ApplyCommission();
        group.MarkShipped("Post", "TRK-1", deliveredAt.AddDays(-1));
        group.MarkDelivered(deliveredAt);
        order.SellerGroups.Add(group);
        order.Confirm();
        order.MarkShipped();
        order.MarkDelivered();

        var uow = new Mock<IUnitOfWork>();
        var customerRepo = new Mock<IGenericRepository<Customer>>();
        var orderRepo = new Mock<IGenericRepository<Order>>();
        var sellerRepo = new Mock<IGenericRepository<Seller>>();

        uow.Setup(u => u.Repository<Customer>()).Returns(customerRepo.Object);
        uow.Setup(u => u.Repository<Order>()).Returns(orderRepo.Object);
        uow.Setup(u => u.Repository<Seller>()).Returns(sellerRepo.Object);

        customerRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Customer>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(customer);
        orderRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Order>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        sellerRepo.Setup(r => r.ListAsync(It.IsAny<Spec<Seller>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Seller> { new() { SellerId = 5, StoreName = "Shop" } });

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.HasPermissionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var service = new OrderQueryService(
            uow.Object,
            Mock.Of<IMapper>(),
            Mock.Of<ILogger<OrderQueryService>>(),
            currentUser.Object,
            clock);

        var withinWindow = await service.GetOrderDetailsAsync(userId: 42, orderId: 200);
        withinWindow.Should().NotBeNull();
        withinWindow!.CanRequestReturn.Should().BeTrue();

        clock.Advance(TimeSpan.FromDays(4)); // now 8 days after delivery (> 7 day return window)

        var afterWindow = await service.GetOrderDetailsAsync(userId: 42, orderId: 200);
        afterWindow.Should().NotBeNull();
        afterWindow!.CanRequestReturn.Should().BeFalse();
    }

    [Fact]
    public async Task OrderLifecycleService_CreateEmptyOrderAsync_UsesInjectedTimeProvider_ForOrderDate()
    {
        var fixedNow = new DateTimeOffset(2099, 6, 1, 15, 30, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(fixedNow);

        var uow = new Mock<IUnitOfWork>();
        var customerRepo = new Mock<IGenericRepository<Customer>>();
        var orderRepo = new Mock<IGenericRepository<Order>>();

        uow.Setup(u => u.Repository<Customer>()).Returns(customerRepo.Object);
        uow.Setup(u => u.Repository<Order>()).Returns(orderRepo.Object);

        customerRepo.Setup(r => r.GetByIdAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Customer { CustomerId = 10, UserId = 42 });

        Order? addedOrder = null;
        orderRepo.Setup(r => r.AddAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()))
            .Callback<Order, CancellationToken>((o, _) => addedOrder = o)
            .Returns(Task.CompletedTask);

        var mapper = new Mock<IMapper>();
        mapper.Setup(m => m.Map<BusinessLogic.DTOs.Order.OrderDto>(It.IsAny<Order>()))
            .Returns((Order o) => new BusinessLogic.DTOs.Order.OrderDto { OrderDate = o.OrderDate });

        var service = new OrderLifecycleService(
            uow.Object,
            mapper.Object,
            Mock.Of<ILogger<OrderLifecycleService>>(),
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IInventoryService>(),
            Mock.Of<IOrderReversalService>(),
            Mock.Of<ILedgerService>(),
            Options.Create(new CommissionSettings()),
            Options.Create(new PayoutSettings()),
            clock);

        var dto = await service.CreateEmptyOrderAsync(10, "Test User", "Tehran", "09120000000");

        addedOrder.Should().NotBeNull();
        addedOrder!.OrderDate.Should().Be(fixedNow.UtcDateTime);
        dto.OrderDate.Should().Be(fixedNow.UtcDateTime);
    }

    [Fact]
    public async Task AuditService_RecordAsync_UsesInjectedTimeProvider_ForOccurredOnUtc()
    {
        var fixedNow = new DateTimeOffset(2099, 8, 15, 10, 45, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(fixedNow);

        var uow = new Mock<IUnitOfWork>();
        var auditRepo = new Mock<IGenericRepository<AuditLog>>();
        uow.Setup(u => u.Repository<AuditLog>()).Returns(auditRepo.Object);

        AuditLog? recorded = null;
        auditRepo.Setup(r => r.AddAsync(It.IsAny<AuditLog>(), It.IsAny<CancellationToken>()))
            .Callback<AuditLog, CancellationToken>((a, _) => recorded = a)
            .Returns(Task.CompletedTask);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(7);

        var service = new AuditService(uow.Object, currentUser.Object, clock);
        await service.RecordAsync("Test.Action", "Order", "123", "details");

        recorded.Should().NotBeNull();
        recorded!.OccurredOnUtc.Should().Be(fixedNow.UtcDateTime);
        recorded.UserId.Should().Be(7);
    }
}
