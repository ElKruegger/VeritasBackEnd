using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Mapping;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace LuxuryStore.Application.Services;

/// <summary>
/// Turns a bag into an order and follows its payment.
///
/// 1. StartAsync: the bag is checked and priced by the API (never by the
///    browser), the stock is held with conditional UPDATEs, and the order is
///    saved in one transaction; then the provider's payment page is opened.
/// 2. The provider calls the webhook: "paid" marks the order Paid and takes
///    those pieces out of the bag; "expired" cancels it and gives the stock
///    back.
/// 3. CancelExpiredOrdersAsync is the safety net for a notification that
///    never arrives.
///
/// Every status change is conditional (IOrderRepository), so repeated or
/// racing notifications are harmless.
/// </summary>
public class CheckoutService(
    IUnitOfWork unitOfWork,
    IPaymentGateway payments,
    IImageUrlResolver urls,
    IEmailService emails,
    ILogger<CheckoutService> logger) : ICheckoutService
{
    private const int ExpiredOrdersPerRun = 100;

    public const string EmailNotConfirmedMessage =
        "Confirm your email address before checking out: open the link we sent you, or ask for a new one from your account.";

    public async Task<CheckoutStartedDto> StartAsync(Guid userId, StartCheckoutDto dto, CancellationToken cancellationToken = default)
    {
        var user = await unitOfWork.Users.GetByIdAsync(userId, cancellationToken);
        if (user is null || !user.IsActive)
            throw new UnauthorizedException("Sign in again to check out.");

        // The receipt and any word about the order go to this address, so
        // it must be one the customer has proved is theirs.
        if (user.EmailConfirmedAt is null)
            throw new ForbiddenException(EmailNotConfirmedMessage);

        var address = await unitOfWork.Addresses.GetForUserAsync(userId, dto.AddressId, cancellationToken)
            ?? throw new NotFoundException("This address is not in your address book.");

        var cart = await unitOfWork.Carts.GetByUserIdAsync(userId, cancellationToken);
        var lines = cart is null ? [] : await unitOfWork.Carts.GetItemsWithDetailsAsync(cart.Id, cancellationToken);
        if (lines.Count == 0)
            throw new ConflictException("Your bag is empty.");
        if (lines.Any(l => l.Quantity > CartRules.Limit(l.ProductVariant)))
            throw new ConflictException(
                "Some pieces in your bag are no longer available as they are. Review your bag before checking out.");

        // One unpaid order at a time: starting again (back from the payment
        // page, a second tab) replaces the previous attempt.
        await CancelPendingOrdersAsync(userId, cancellationToken);

        var order = BuildOrder(userId, address, lines);
        await PlaceAsync(order, cancellationToken);

        PaymentSession session;
        try
        {
            session = await payments.CreateSessionAsync(new PaymentSessionRequest(
                order.Id,
                order.Number,
                user.Email,
                lines.Select(ToPaymentLine).ToList(),
                order.ShippingCost,
                order.ReservedUntil), cancellationToken);
        }
        catch (Exception ex)
        {
            // No payment page, no order: give the stock back right away.
            await CancelAsync(order, CancellationToken.None);
            if (ex is PaymentUnavailableException) throw;
            throw new PaymentUnavailableException("Payment is unavailable right now. Please try again in a few minutes.", ex);
        }

        await unitOfWork.Orders.SetPaymentSessionAsync(order.Id, session.Id, cancellationToken);
        logger.LogInformation("Order {OrderNumber} placed, waiting for payment", order.Number);

        return new CheckoutStartedDto { OrderId = order.Id, OrderNumber = order.Number, PaymentUrl = session.Url };
    }

    public async Task HandlePaymentEventAsync(PaymentEvent paymentEvent, CancellationToken cancellationToken = default)
    {
        if (paymentEvent.Kind == PaymentEventKind.Other) return;

        if (paymentEvent.OrderId is not { } orderId ||
            await unitOfWork.Orders.GetWithItemsAsync(orderId, cancellationToken) is not { } order)
        {
            // Not one of ours (another integration on the same account), or
            // a test event: acknowledge it so the provider stops resending.
            logger.LogWarning("Payment event {EventId} names no known order; ignored", paymentEvent.EventId);
            return;
        }

        if (order.PaymentSessionId is not null && paymentEvent.SessionId is not null &&
            order.PaymentSessionId != paymentEvent.SessionId)
        {
            logger.LogWarning("Payment event {EventId} is for another payment page of order {OrderNumber}; ignored",
                paymentEvent.EventId, order.Number);
            return;
        }

        if (paymentEvent.Kind == PaymentEventKind.Abandoned)
        {
            if (await CancelAsync(order, cancellationToken))
                logger.LogInformation("Order {OrderNumber} cancelled: payment page expired", order.Number);
            return;
        }

        // Paid. The amount must be the order's: a mismatch means the order
        // and the payment page disagree, which needs a person, not code.
        if (paymentEvent.AmountTotalCents != CheckoutRules.ToCents(order.Total))
        {
            logger.LogError("Order {OrderNumber}: paid {Paid} cents but the order totals {Total}; left unpaid for review",
                order.Number, paymentEvent.AmountTotalCents, CheckoutRules.ToCents(order.Total));
            return;
        }

        if (await unitOfWork.Orders.TryMarkPaidAsync(order.Id, paymentEvent.PaymentReference, DateTime.UtcNow, cancellationToken))
        {
            var variantIds = order.Items
                .Where(i => i.ProductVariantId is not null)
                .Select(i => i.ProductVariantId!.Value)
                .ToList();
            await unitOfWork.Carts.RemoveVariantsFromUserCartAsync(order.UserId, variantIds, cancellationToken);
            logger.LogInformation("Order {OrderNumber} paid", order.Number);

            // Only the notification that actually marked it paid sends the
            // receipt: a repeated one finds the order Paid and stops above.
            if (await unitOfWork.Users.GetByIdAsync(order.UserId, cancellationToken) is { } customer)
                await emails.SendOrderReceiptAsync(customer, order, cancellationToken);
        }
        else if (order.Status == OrderStatus.Cancelled)
        {
            // The page is closed before an order is cancelled, so this should
            // never happen; if it does, the money must go back by hand.
            logger.LogCritical("Order {OrderNumber} was paid after it was cancelled: refund it", order.Number);
        }
        // Already Paid: a repeated notification. Nothing to do.
    }

    public async Task<int> CancelExpiredOrdersAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - CheckoutRules.ExpiredOrderGracePeriod;
        var orders = await unitOfWork.Orders.GetExpiredPendingAsync(cutoff, ExpiredOrdersPerRun, cancellationToken);

        var cancelled = 0;
        foreach (var order in orders)
        {
            try
            {
                if (!await CloseSessionAsync(order, cancellationToken)) continue;
                if (await CancelAsync(order, cancellationToken)) cancelled++;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // One order the provider can't answer for must not hold up
                // the others; it is tried again on the next run.
                logger.LogWarning(ex, "Could not cancel expired order {OrderNumber}", order.Number);
            }
        }
        return cancelled;
    }

    private async Task CancelPendingOrdersAsync(Guid userId, CancellationToken cancellationToken)
    {
        foreach (var pending in await unitOfWork.Orders.GetPendingForUserAsync(userId, cancellationToken))
        {
            if (!await CloseSessionAsync(pending, cancellationToken))
                throw new ConflictException(
                    "Your previous payment is being confirmed. Check your orders in a minute before ordering again.");
            await CancelAsync(pending, cancellationToken);
        }
    }

    /// <summary>
    /// Closes the order's payment page before the order is cancelled, so it
    /// can't be paid afterwards. False when it was paid in the meantime: the
    /// order must then stay as it is (its "paid" notification is on the way).
    /// </summary>
    private async Task<bool> CloseSessionAsync(Order order, CancellationToken cancellationToken)
    {
        if (order.PaymentSessionId is null) return true;
        return await payments.ExpireSessionAsync(order.PaymentSessionId, cancellationToken);
    }

    /// <summary>
    /// PendingPayment → Cancelled and the stock back, in one transaction.
    /// False (and nothing changes) when the order was no longer pending.
    /// </summary>
    private async Task<bool> CancelAsync(Order order, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        if (!await unitOfWork.Orders.TryCancelAsync(order.Id, DateTime.UtcNow, cancellationToken))
            return false;

        foreach (var item in order.Items.Where(i => i.ProductVariantId is not null))
            await unitOfWork.Products.ReturnStockAsync(item.ProductVariantId!.Value, item.Quantity, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Holds the stock and saves the order, all or nothing.</summary>
    private async Task PlaceAsync(Order order, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        // Always in the same order (by variant id): two checkouts holding
        // the same pieces lock their rows in the same sequence and can't
        // deadlock each other.
        foreach (var item in order.Items.OrderBy(i => i.ProductVariantId))
        {
            if (!await unitOfWork.Products.TryTakeStockAsync(item.ProductVariantId!.Value, item.Quantity, cancellationToken))
                throw new ConflictException(
                    $"{item.ProductName} ({item.Size}) sold out while you were checking out. Review your bag and try again.");
        }

        await unitOfWork.Orders.AddAsync(order, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static Order BuildOrder(Guid userId, Address address, IReadOnlyList<CartItem> lines)
    {
        var order = new Order
        {
            Number = CheckoutRules.NewOrderNumber(),
            UserId = userId,
            ShippingAddress = address.ToShippingAddress(),
            ReservedUntil = DateTime.UtcNow + CheckoutRules.ReservationLifetime
        };

        foreach (var line in lines)
        {
            var variant = line.ProductVariant;
            var product = variant.Product;
            var image = variant.LineImage();
            var unitPrice = variant.PriceOverride ?? product.BasePrice;

            order.Items.Add(new OrderItem
            {
                OrderId = order.Id,
                ProductVariantId = variant.Id,
                ProductSlug = product.Slug,
                ProductName = product.Name,
                BrandName = product.Brand.Name,
                Size = variant.VariantLabel,
                Sku = variant.Sku,
                ImagePath = image?.Path,
                ImageAltText = image?.AltText,
                UnitPrice = unitPrice,
                Quantity = line.Quantity,
                LineTotal = unitPrice * line.Quantity
            });
        }

        order.Subtotal = order.Items.Sum(i => i.LineTotal);
        order.ShippingCost = CheckoutRules.ShippingCostFor(order.Subtotal);
        order.Total = order.Subtotal + order.ShippingCost;
        return order;
    }

    private PaymentLine ToPaymentLine(CartItem line)
    {
        var variant = line.ProductVariant;
        var product = variant.Product;
        var image = variant.LineImage();
        return new PaymentLine(
            $"{product.Brand.Name} {product.Name}",
            $"Size: {variant.VariantLabel}",
            variant.PriceOverride ?? product.BasePrice,
            line.Quantity,
            image is null ? null : urls.Resolve(image.Path, image.AltText));
    }
}
