using LuxuryStore.Application.Common;
using LuxuryStore.Application.Interfaces;

namespace LuxuryStore_Backend.BackgroundServices;

/// <summary>
/// Housekeeping for tables that only ever grow: every login and refresh adds
/// a refresh token, and every visitor who adds something to a bag creates a
/// guest bag. Every few hours this deletes the refresh tokens that expired
/// and the guest bags nobody touched for CartRules.GuestCartLifetime (the
/// same lifetime as their cookie, so the bag is gone when the cookie is).
///
/// A BackgroundService starts with the web server (app.Run) and stops with
/// it. It never runs in the one-shot --migrate / --seed modes, which exit
/// before app.Run.
///
/// Safe with several instances: both deletes are idempotent, two instances
/// running them at the same time just delete the same rows once.
/// </summary>
public sealed class ExpiredDataCleanupService(
    IServiceScopeFactory scopeFactory,
    ILogger<ExpiredDataCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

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
            logger.LogInformation(
                "Cleanup: deleted {Tokens} expired refresh token(s) and {Carts} idle guest bag(s)", tokens, carts);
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
