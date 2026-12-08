using LuxuryStore.Application.Interfaces;
using LuxuryStore.Infrastructure.Email;
using LuxuryStore.Infrastructure.Payments;
using LuxuryStore.Infrastructure.Persistence;
using LuxuryStore.Infrastructure.Repositories;
using LuxuryStore.Infrastructure.Security;
using LuxuryStore.Infrastructure.Persistence.Seed;
using LuxuryStore.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LuxuryStore.Infrastructure;

/// <summary>
/// Everything the Infrastructure layer needs to register lives behind this
/// one extension method. Program.cs calls
/// builder.Services.AddInfrastructure(builder.Configuration) without
/// knowing — or needing to know — that Postgres, EF Core or these
/// repository classes exist; it only ever depends on the Application
/// layer's interfaces (IUnitOfWork, IProductRepository...). That's the
/// Dependency Inversion Principle in practice: high-level code (Program.cs,
/// the Application services) depends on abstractions, and this is the one
/// place that wires the concrete Infrastructure types behind them.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // IsNullOrWhiteSpace, not "?? throw": appsettings.json ships an empty
        // "" placeholder, and an unset CI secret also arrives as "". Neither
        // is null, so "??" let them through and Npgsql later failed with
        // the unhelpful "The ConnectionString property has not been
        // initialized" (seen on the first CD run). Same pattern as the
        // Jwt:SigningKey check in Program.cs.
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                "Connection string 'DefaultConnection' was not found or is empty. Set it via user-secrets locally " +
                "(dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"...\") or the " +
                "ConnectionStrings__DefaultConnection environment variable in every other environment.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString));

        // Scoped: one instance per HTTP request, matching AppDbContext's own
        // lifetime (AddDbContext registers it as Scoped by default).
        //   - Never Singleton: DbContext is not thread-safe, so a Singleton
        //     UnitOfWork would hand every concurrent request the same
        //     DbContext instance and corrupt data under load.
        //   - Never Transient here: each repository inside the same
        //     UnitOfWork needs to share one DbContext, and each service
        //     resolved during one request needs to share one UnitOfWork —
        //     Transient would break both and Brands/Categories/Products
        //     would stop sharing a transaction.
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Stateless (reads IConfiguration per call, no mutable state), so
        // Scoped vs Singleton makes no real difference — Scoped chosen only
        // to stay consistent with everything else this layer registers.
        services.AddScoped<ITokenService, TokenService>();

        // Stateless and read-only after construction (the base URL is read
        // once from options), so a single shared instance is fine.
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddSingleton<IImageUrlResolver, ImageUrlResolver>();

        // Stripe Checkout behind IPaymentGateway. StorefrontUrl falls back to
        // the first FRONTEND_URL (already set on Render), so production needs
        // only the two secrets. Missing keys don't stop the API from starting:
        // the gateway answers 503 when checkout is used.
        services.Configure<StripeOptions>(configuration.GetSection(StripeOptions.SectionName));
        services.PostConfigure<StripeOptions>(stripe =>
        {
            if (string.IsNullOrWhiteSpace(stripe.StorefrontUrl))
                stripe.StorefrontUrl = (configuration["FRONTEND_URL"] ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault() ?? string.Empty;
        });
        // Scoped like the services that use it; the Stripe client inside is created lazily.
        services.AddScoped<IPaymentGateway, StripePaymentGateway>();

        // Emails through Brevo's HTTP API, or into the log while no key is
        // set (see LogEmailTransport). StorefrontUrl falls back to the first
        // FRONTEND_URL, like Stripe's, for the links in the emails.
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        services.PostConfigure<EmailOptions>(email =>
        {
            if (string.IsNullOrWhiteSpace(email.StorefrontUrl))
                email.StorefrontUrl = (configuration["FRONTEND_URL"] ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .FirstOrDefault() ?? string.Empty;
        });
        if (string.IsNullOrWhiteSpace(configuration["Email:BrevoApiKey"]))
            services.AddSingleton<IEmailTransport, LogEmailTransport>();
        else
            // A typed HttpClient from the factory (pooled connections), with
            // a timeout: a slow provider must not hold a webhook for long.
            services.AddHttpClient<IEmailTransport, BrevoEmailTransport>(client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<IEmailService, EmailService>();

        // Only resolved when the app is started with --seed (see Program.cs).
        services.AddScoped<CatalogSeeder>();

        return services;
    }
}
