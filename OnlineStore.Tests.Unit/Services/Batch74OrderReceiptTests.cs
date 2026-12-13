using Application.Common.Constants;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.Services.Implementations;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;

namespace OnlineStore.Tests.Unit.Services;

public class Batch74OrderReceiptTests
{
    [Fact]
    public void CreateReceipt_ComputesTrueSubTotalDiscountShippingAndZeroVat()
    {
        var order = new Order
        {
            OrderId = 7,
            OrderNumber = "OS00000007",
            CustomerId = 1,
            ShippingFullName = "Test",
            ShippingAddress = "Addr",
            ShippingPhoneNumber = "09120000000"
        };
        order.AddItem(new OrderItem(productId: 1, quantity: 2m, unitPrice: 300_000m)
        {
            OrderItemId = 1,
            SellerStoreName = "Shop A"
        });
        order.AddItem(new OrderItem(productId: 2, quantity: 1m, unitPrice: 400_000m)
        {
            OrderItemId = 2,
            SellerStoreName = "Shop B"
        });
        order.ApplyDiscountsAndShipping(discount: 100_000m, shippingCost: 50_000m, couponId: 1, shippingMethodId: 1);

        var now = new DateTime(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);
        var invoice = Invoice.CreateReceipt(order, sequenceNumber: 12, issuedAtUtc: now);

        invoice.InvoiceNumber.Should().Be("RCP-00000012");
        invoice.ReceiptSequenceNumber.Should().Be(12L);
        invoice.SubTotalAmount.Should().Be(1_000_000m);
        invoice.DiscountAmount.Should().Be(100_000m);
        invoice.ShippingAmount.Should().Be(50_000m);
        invoice.VatRate.Should().Be(0m);
        invoice.VatAmount.Should().Be(0m);
        invoice.TaxAmount.Should().Be(0m);
        invoice.IsOfficialInvoice.Should().BeFalse();
        invoice.TotalAmount.Should().Be(950_000m);
        invoice.InvoiceDate.Should().Be(now);
    }

    [Fact]
    public void ReceiptLifecycle_CancelUnpaid_AndCreditPaidIncrementally()
    {
        var t0 = new DateTime(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);
        var unpaidOrder = new Order { OrderId = 1, CustomerId = 1, ShippingFullName = "A", ShippingAddress = "B", ShippingPhoneNumber = "09120000000" };
        typeof(Order).GetProperty("TotalAmount")!.SetValue(unpaidOrder, 500_000m);
        var unpaid = Invoice.CreateReceipt(unpaidOrder, 1, t0);

        unpaid.MarkCancelled(t0.AddMinutes(5), "customer cancelled");
        unpaid.Status.Should().Be(InvoiceStatus.Cancelled);
        unpaid.CancelledAtUtc.Should().Be(t0.AddMinutes(5));
        unpaid.CreditedAmount.Should().Be(0m);

        var paidOrder = new Order { OrderId = 2, CustomerId = 1, ShippingFullName = "A", ShippingAddress = "B", ShippingPhoneNumber = "09120000000" };
        typeof(Order).GetProperty("TotalAmount")!.SetValue(paidOrder, 500_000m);
        var paid = Invoice.CreateReceipt(paidOrder, 2, t0);
        paid.MarkAsPaid(t0.AddMinutes(1));

        paid.ApplyCredit(200_000m, t0.AddHours(1), "Return RR1");
        paid.Status.Should().Be(InvoiceStatus.Credited);
        paid.CreditedAmount.Should().Be(200_000m);
        paid.CreditedAtUtc.Should().Be(t0.AddHours(1));

        paid.CreditRemaining(t0.AddHours(2), "Full refund");
        paid.CreditedAmount.Should().Be(500_000m);
        paid.CreditRemaining(t0.AddHours(3), "Idempotent replay");
        paid.CreditedAmount.Should().Be(500_000m);

        var negative = () => paid.ApplyCredit(-1m, t0, "invalid");
        negative.Should().Throw<BusinessRuleViolationException>().WithMessage("*negative*");
    }

    [Fact]
    public async Task GetOrderReceiptAsync_EnforcesOwnership_AndPopulatesGroupsAndPaymentRef()
    {
        var uow = new Mock<IUnitOfWork>();
        var currentUser = new Mock<ICurrentUserService>();
        var orderRepo = new Mock<IGenericRepository<Order>>();
        var invoiceRepo = new Mock<IGenericRepository<Invoice>>();
        var customerRepo = new Mock<IGenericRepository<Customer>>();
        var sellerRepo = new Mock<IGenericRepository<Seller>>();

        uow.Setup(u => u.Repository<Order>()).Returns(orderRepo.Object);
        uow.Setup(u => u.Repository<Invoice>()).Returns(invoiceRepo.Object);
        uow.Setup(u => u.Repository<Customer>()).Returns(customerRepo.Object);
        uow.Setup(u => u.Repository<Seller>()).Returns(sellerRepo.Object);

        var order = new Order
        {
            OrderId = 50,
            OrderNumber = "OS00000050",
            CustomerId = 9,
            ShippingFullName = "Buyer",
            ShippingAddress = "Addr",
            ShippingPhoneNumber = "09120000000"
        };
        var group = new OrderSellerGroup(sellerId: 3, commissionRate: 10m);
        typeof(OrderSellerGroup).GetProperty("OrderSellerGroupId")!.SetValue(group, 11);
        typeof(OrderSellerGroup).GetProperty("SubTotal")!.SetValue(group, 300_000m);
        group.ApplyPricing(0m, 0m, 20_000m);
        order.SellerGroups.Add(group);

        var item = new OrderItem(productId: 1, quantity: 1m, unitPrice: 300_000m)
        {
            OrderItemId = 99,
            OrderId = 50,
            OrderSellerGroupId = 11,
            SellerStoreName = "Alpha Store",
            ProductName = "Keyboard"
        };
        order.OrderItems.Add(item);
        order.ApplyDiscountsAndShipping(0m, 20_000m, null, 1);
        order.Payments.Add(new Payment
        {
            PaymentId = 5,
            OrderId = 50,
            State = PaymentState.Succeeded,
            GatewayReference = "ZRN-REF-999"
        });

        var invoice = Invoice.CreateReceipt(order, 100, new DateTime(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc));
        invoice.InvoiceId = 100;
        invoice.Order = order;
        invoice.MarkAsPaid(new DateTime(2026, 12, 13, 9, 1, 0, DateTimeKind.Utc));

        invoiceRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Invoice>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        orderRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<Order>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        sellerRepo.Setup(r => r.ListAsync(It.IsAny<Spec<Seller>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Seller> { new() { SellerId = 3, StoreName = "Alpha Store" } });
        customerRepo.Setup(r => r.GetByIdAsync(9, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Customer { CustomerId = 9, UserId = 777 });

        var svc = new InvoiceService(
            uow.Object,
            Mock.Of<IMapper>(),
            currentUser.Object,
            Mock.Of<ILogger<InvoiceService>>());

        // Different customer -> returns null (controller responds 404)
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(888);
        currentUser.Setup(c => c.HasPermissionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await svc.GetOrderReceiptAsync(50)).Should().BeNull();

        // Owner customer -> full receipt with zero VAT and group breakdown
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(777);
        var ownerReceipt = await svc.GetOrderReceiptAsync(50);
        ownerReceipt.Should().NotBeNull();
        ownerReceipt!.ReceiptNumber.Should().Be("RCP-00000100");
        ownerReceipt.IsOfficialInvoice.Should().BeFalse();
        ownerReceipt.VatRate.Should().Be(0m);
        ownerReceipt.VatAmount.Should().Be(0m);
        ownerReceipt.SubTotalAmount.Should().Be(300_000m);
        ownerReceipt.ShippingAmount.Should().Be(20_000m);
        ownerReceipt.TotalAmount.Should().Be(320_000m);
        ownerReceipt.PaidAmount.Should().Be(320_000m);
        ownerReceipt.PaymentReference.Should().Be("ZRN-REF-999");
        ownerReceipt.Groups.Should().ContainSingle(g => g.SellerStoreName == "Alpha Store" && g.Items.Count == 1);

        // Staff with orders.read can also read any order's receipt
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(999);
        currentUser.Setup(c => c.HasPermissionAsync(PermissionCodes.OrdersRead, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await svc.GetOrderReceiptAsync(50)).Should().NotBeNull();
    }
}
