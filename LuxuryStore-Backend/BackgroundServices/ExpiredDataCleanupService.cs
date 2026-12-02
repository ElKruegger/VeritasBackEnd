using LuxuryStore.Application.Common;
using LuxuryStore.Application.Interfaces;

namespace LuxuryStore_Backend.BackgroundServices;

/// <summary>
/// Housekeeping for tables that only ever grow: every login and refresh adds
/// a refresh token, and every visitor who adds something to a bag creates a
/// guest bag. This deletes the refresh tokens that expired and the guest
/// bags nobody touched for CartRules.GuestCartLifetime (the same lifetime as
/// their cookie, so the bag is gone when the cookie is).
///
/// It also cancels unpaid orders whose stock hold ran out, as a safety net
/// for a Stripe "expired" notification that never arrived — which is why it
/// runs every 15 minutes rather than a few times a day: stock held by an
/// abandoned checkout must not stay unsellable for long.
///
/// A BackgroundService starts with the web server (app.Run) and stops with
/// it. It never runs in the one-shot --migrate / --seed modes, which exit
/// before app.Run.
///
/// Safe with several instances: the deletes are idempotent, and an order is
/// cancelled by a conditional UPDATE that only one instance can win.
/// </summary>
public sealed class ExpiredDataCleanupService(
    IServiceScopeFactory scopeFactory,
    ILogger<ExpiredDataCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    // Not right at startup: let the API come up (and pass the Render
    // health check) before touching the database for housekeeping.
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                await PurgeOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task PurgeOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            // AppDbContext/UnitOfWork are Scoped and a BackgroundService is
            // a Singleton, so each run creates its own short-lived scope.
            using var scope = scopeFactory.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var now = DateTime.UtcNow;

            var tokens = await unitOfWork.RefreshTokens.DeleteExpiredAsync(now, cancellationToken);
            var carts = await unitOfWork.Carts.DeleteIdleGuestCartsAsync(now - CartRules.GuestCartLifetime, cancellationToken);
            var orders = await scope.ServiceProvider.GetRequiredService<ICheckoutService>()
                .CancelExpiredOrdersAsync(cancellationToken);

            // Quiet when there was nothing to do (it now runs every 15 minutes).
            if (tokens + carts + orders > 0)
                logger.LogInformation(
                    "Cleanup: deleted {Tokens} expired refresh token(s) and {Carts} idle guest bag(s), cancelled {Orders} expired order(s)",
                    tokens, carts, orders);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Never let a failed run (database briefly unreachable...) escape:
            // an unhandled exception in a BackgroundService stops the whole
            // host, i.e. it would take the API down. Try again next tick.
            logger.LogWarning(ex, "Cleanup failed; retrying in {Interval}", Interval);
        }
    }
}
