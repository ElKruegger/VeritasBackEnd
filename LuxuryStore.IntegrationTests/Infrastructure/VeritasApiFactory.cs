using LuxuryStore.Application.Interfaces;
using LuxuryStore.Infrastructure.Email;
using LuxuryStore.Infrastructure.Persistence;
using LuxuryStore.Infrastructure.Persistence.Seed;
using LuxuryStore_Backend.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LuxuryStore.IntegrationTests.Infrastructure.VeritasApiFactory))]

namespace LuxuryStore.IntegrationTests.Infrastructure;

/// <summary>
/// The whole API, started once for the test run: the real Program.cs
/// (middleware, authentication, rate limits, CSRF check, EF Core) served in
/// memory by WebApplicationFactory, against a real PostgreSQL that
/// Testcontainers starts in Docker and throws away afterwards. Migrations
/// and the demo catalog are applied exactly as the --migrate and --seed
/// modes do.
///
/// One instance for every test class (an assembly fixture): Serilog's
/// bootstrap logger in Program.cs can only be frozen once per process, and
/// one database is much faster than one per class. Tests stay independent
/// by each creating their own accounts, each from its own visitor IP.
/// </summary>
public sealed class VeritasApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>The storefront's origin: what the CSRF check trusts.</summary>
    public const string StorefrontOrigin = "http://localhost:3000";

    /// <summary>Lets test clients choose their visitor IP, like the storefront relay.</summary>
    public const string ProxySecret = "integration-tests-proxy-secret-0123456789";

    /// <summary>The webhook secret the tests sign Stripe events with.</summary>
    public const string WebhookSecret = "whsec_integration_tests";

    /// <summary>The key access tokens are signed with; a token signed with anything else is forged.</summary>
    public const string JwtSigningKey = "integration-tests-jwt-signing-key-0123456789";

    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private int _visitors;

    public PaymentRecorder Payments { get; } = new();

    /// <summary>Every email the API sent during the run.</summary>
    public EmailOutbox Emails { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();

        // Builds the host (Services), then prepares the database the way
        // the CD pipeline does before a deploy.
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<CatalogSeeder>().SeedAsync();

        // Plenty of every piece: tests run in parallel and hold stock while
        // a checkout is open, and none of them is about running out.
        await db.ProductVariants.ExecuteUpdateAsync(v => v.SetProperty(x => x.StockQuantity, 1000));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development: no user-secrets (the developer's real Stripe key
        // must never reach a test), and the same pipeline as production.
        builder.UseEnvironment("Testing");

        // UseSetting, not ConfigureAppConfiguration: Program.cs reads these
        // while it is still building the host.
        builder.UseSetting("ConnectionStrings:DefaultConnection", _database.GetConnectionString());
        builder.UseSetting("Jwt:SigningKey", JwtSigningKey);
        builder.UseSetting("FRONTEND_URL", StorefrontOrigin);
        builder.UseSetting("STOREFRONT_PROXY_SECRET", ProxySecret);
        builder.UseSetting("Stripe:SecretKey", "sk_test_integration");
        builder.UseSetting("Stripe:WebhookSecret", WebhookSecret);
        builder.UseSetting("Stripe:StorefrontUrl", StorefrontOrigin);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        builder.ConfigureServices(services =>
        {
            // The 15-minute cleanup would cancel orders under the tests' feet.
            services.RemoveAll<IHostedService>();

            // Stripe is never called: payment pages are made up, webhook
            // signatures are checked by the real code (FakePaymentGateway).
            services.AddSingleton(Payments);
            services.RemoveAll<IPaymentGateway>();
            services.AddScoped<IPaymentGateway, FakePaymentGateway>();

            // No email leaves the machine: they are kept for the tests to read.
            services.RemoveAll<IEmailTransport>();
            services.AddSingleton<IEmailTransport>(Emails);
        });
    }

    /// <summary>
    /// A new visitor: its own cookies and its own IP address (relayed with
    /// the storefront's secret, so rate limits are counted per test, not for
    /// the whole run). Sends the storefront's Origin, like the browser does.
    /// </summary>
    public Visitor NewVisitor()
    {
        var n = Interlocked.Increment(ref _visitors);
        var cookies = new CookieContainer();
        // https: the auth cookies are Secure and would not be sent back over
        // http. No redirect handler: a redirect is an answer worth seeing.
        var client = CreateDefaultClient(new Uri("https://localhost"), new CookieContainerHandler(cookies));
        client.DefaultRequestHeaders.Add(StorefrontClientIpMiddleware.SecretHeader, ProxySecret);
        client.DefaultRequestHeaders.Add(StorefrontClientIpMiddleware.ClientIpHeader, $"10.{n / 65536 % 256}.{n / 256 % 256}.{n % 256}");
        client.DefaultRequestHeaders.Add("Origin", StorefrontOrigin);
        return new Visitor(client, cookies, Emails);
    }

    /// <summary>A client with no cookies and no headers at all, for hand-made requests.</summary>
    public HttpClient NewRawClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = false
    });

    /// <summary>Reads or changes the database directly, to check what a request really did.</summary>
    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
