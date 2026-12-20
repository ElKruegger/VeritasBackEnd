using System.Net;
using LuxuryStore.IntegrationTests.Infrastructure;
using LuxuryStore_Backend.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Who may call what, checked for every endpoint the API has: the list is
/// read from the running app, so a new endpoint is covered the day it is
/// added. A new endpoint without [Authorize] fails here until it is either
/// protected or deliberately added to <see cref="PublicEndpoints"/>.
/// </summary>
public class EndpointAccessTests(VeritasApiFactory api)
{
    /// <summary>Everything anyone may call without signing in. Keep it short, keep it deliberate.</summary>
    private static readonly HashSet<string> PublicEndpoints =
    [
        // The catalog the storefront shows to everyone.
        "GET api/v1/Brands",
        "GET api/v1/Brands/{id:guid}",
        "GET api/v1/Categories",
        "GET api/v1/Categories/{id:guid}",
        "GET api/v1/Products",
        "GET api/v1/Products/filters",
        "GET api/v1/Products/{id:guid}",
        "GET api/v1/Products/{id:guid}/related",
        "GET api/v1/Products/slug/{slug}",
        // Guests have a bag too (behind its own httpOnly cookie).
        "GET api/v1/cart",
        "POST api/v1/cart/items",
        "PUT api/v1/cart/items/{itemId:guid}",
        "DELETE api/v1/cart/items/{itemId:guid}",
        // Getting in and out of an account.
        "POST api/v1/auth/register",
        "POST api/v1/auth/login",
        "POST api/v1/auth/refresh",
        "POST api/v1/auth/logout",
        "POST api/v1/auth/confirm-email", // the token in the link is the proof
        // Stripe: trusted only through its signature (PaymentWebhookTests).
        "POST api/v1/payments/stripe/webhook",
        // Render's health check.
        "GET /health",
    ];

    [Fact]
    public void Every_endpoint_outside_the_public_list_requires_a_signed_in_user()
    {
        var open = Endpoints()
            .Where(e => !e.RequiresAuthorization)
            .Select(e => e.Key)
            .ToHashSet();

        open.Except(PublicEndpoints).ShouldBeEmpty(
            "these endpoints answer anyone: add [Authorize], or add them to PublicEndpoints on purpose");
        PublicEndpoints.Except(open).ShouldBeEmpty(
            "these are listed as public but no longer exist or now require sign-in: update PublicEndpoints");
    }

    [Fact]
    public async Task Every_protected_endpoint_answers_401_to_an_anonymous_visitor()
    {
        var visitor = api.NewVisitor();
        var failures = new List<string>();

        foreach (var endpoint in Endpoints().Where(e => e.RequiresAuthorization))
        {
            var response = await visitor.Http.SendAsync(endpoint.Request(), TestContext.Current.CancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                failures.Add($"{endpoint.Key} answered {(int)response.StatusCode}");
        }

        failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_admin_endpoint_refuses_a_customer()
    {
        var customer = await api.NewVisitor().SignUpAsync();
        var adminEndpoints = Endpoints().Where(e => e.Policies.Contains(Policies.AdminOnly)).ToList();
        adminEndpoints.ShouldNotBeEmpty();
        var failures = new List<string>();

        foreach (var endpoint in adminEndpoints)
        {
            var response = await customer.Http.SendAsync(endpoint.Request(), TestContext.Current.CancellationToken);
            if (response.StatusCode != HttpStatusCode.Forbidden)
                failures.Add($"{endpoint.Key} answered {(int)response.StatusCode}");
        }

        failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_admin_gets_past_the_admin_check()
    {
        // The control for the test above: the 403 comes from the role, not
        // from something that would refuse everyone.
        var admin = await api.NewVisitor().SignUpAsync();
        await api.WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Users" SET "Role" = 'Admin' WHERE "Id" = {admin.User!.Id}""", TestContext.Current.CancellationToken));
        var signIn = await admin.Http.PostAsJsonAsync("/api/v1/auth/login",
            new { email = admin.Email, password = Visitor.Password }, TestContext.Current.CancellationToken);
        await signIn.ShouldHaveStatusAsync(HttpStatusCode.OK);

        // An empty brand fails validation: past authorization, stopped by the rules.
        var response = await admin.Http.PostAsJsonAsync("/api/v1/brands", new { }, TestContext.Current.CancellationToken);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    private sealed record EndpointInfo(string Method, string Route, bool RequiresAuthorization, IReadOnlyList<string> Policies)
    {
        public string Key => $"{Method} {Route}";

        /// <summary>A request to this endpoint with made-up ids and an empty JSON body.</summary>
        public HttpRequestMessage Request()
        {
            var path = "/" + string.Join('/', Route.TrimStart('/').Split('/').Select(segment =>
                !segment.StartsWith('{') ? segment
                : segment.Contains(":guid") ? Guid.NewGuid().ToString()
                : "anything"));
            var request = new HttpRequestMessage(new HttpMethod(Method), path);
            if (Method is "POST" or "PUT")
                request.Content = JsonContent.Create(new { });
            return request;
        }
    }

    private IEnumerable<EndpointInfo> Endpoints() =>
        api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
                var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"];
                var policies = authorize.Select(a => a.Policy).OfType<string>().ToList();
                return methods.Select(method => new EndpointInfo(
                    method,
                    endpoint.RoutePattern.RawText ?? string.Empty,
                    authorize.Count > 0 && !anonymous,
                    policies));
            });
}
