using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Services;
using Microsoft.EntityFrameworkCore;

namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Confirming the email address: checkout waits for it, and only the link
/// we emailed confirms it. The token is unguessable, only its hash is
/// stored, it expires, and asking for a new link voids the old one.
/// </summary>
public class EmailConfirmationTests(VeritasApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_customer_is_emailed_a_link_and_starts_unconfirmed()
    {
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);

        customer.User!.EmailConfirmed.ShouldBeFalse();
        var email = api.Emails.To(customer.Email).ShouldHaveSingleItem();
        email.Subject.ShouldStartWith("Confirm your email");
    }

    [Fact]
    public async Task An_unconfirmed_customer_cannot_check_out()
    {
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);
        await customer.AddToBagAsync((await api.PieceAsync()).VariantId);
        var address = await customer.SaveAddressAsync();

        var response = await customer.Http.PostAsJsonAsync("/api/v1/checkout", new { addressId = address.Id }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        (await api.QueryAsync((db, ct) => db.Orders.CountAsync(o => o.UserId == customer.User!.Id, ct))).ShouldBe(0);
    }

    [Fact]
    public async Task Opening_the_link_confirms_the_email_and_unlocks_checkout()
    {
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);

        await customer.ConfirmEmailAsync();

        (await customer.MeAsync()).EmailConfirmed.ShouldBeTrue();
        await customer.PlaceOrderAsync((await api.PieceAsync()).VariantId); // expects 200
    }

    [Fact]
    public async Task The_link_works_in_another_browser_that_is_not_signed_in()
    {
        // Registered on the laptop, opened on the phone.
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);
        var phone = api.NewVisitor();

        var response = await phone.Http.PostAsJsonAsync("/api/v1/auth/confirm-email",
            new { token = api.Emails.ConfirmationTokenFor(customer.Email) }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        (await customer.MeAsync()).EmailConfirmed.ShouldBeTrue();
        phone.CookieValue("access_token").ShouldBeNull(); // confirming doesn't sign anyone in
    }

    [Fact]
    public async Task The_database_keeps_only_a_hash_of_the_token()
    {
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);
        var token = api.Emails.ConfirmationTokenFor(customer.Email);

        var stored = await api.QueryAsync((db, ct) => db.Users.Where(u => u.Id == customer.User!.Id)
            .Select(u => u.EmailConfirmationTokenHash).SingleAsync(ct));

        stored.ShouldNotBeNullOrEmpty();
        stored.ShouldNotContain(token);
    }

    [Theory]
    [InlineData("")]
    [InlineData("guessed-token")]
    [InlineData("' OR '1'='1")]
    public async Task A_made_up_token_confirms_nothing(string token)
    {
        var visitor = api.NewVisitor();

        var response = await visitor.Http.PostAsJsonAsync("/api/v1/auth/confirm-email", new { token }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(AuthService.InvalidConfirmationLinkMessage);
    }

    [Fact]
    public async Task An_expired_link_confirms_nothing()
    {
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);
        await api.WithDbAsync(db => db.Users.Where(u => u.Id == customer.User!.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmationTokenExpiresAt, DateTime.UtcNow.AddMinutes(-1)), Ct));

        var response = await customer.Http.PostAsJsonAsync("/api/v1/auth/confirm-email",
            new { token = api.Emails.ConfirmationTokenFor(customer.Email) }, Visitor.Json, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        (await customer.MeAsync()).EmailConfirmed.ShouldBeFalse();
    }

    [Fact]
    public async Task Asking_for_a_new_link_voids_the_old_one()
    {
        var customer = await api.NewVisitor().SignUpAsync(confirmEmail: false);
        var oldToken = api.Emails.ConfirmationTokenFor(customer.Email);

        var resend = await customer.Http.PostAsync("/api/v1/auth/resend-confirmation", null, Ct);
        await resend.ShouldHaveStatusAsync(HttpStatusCode.NoContent);

        var newToken = api.Emails.ConfirmationTokenFor(customer.Email);
        newToken.ShouldNotBe(oldToken);
        var withOld = await customer.Http.PostAsJsonAsync("/api/v1/auth/confirm-email", new { token = oldToken }, Visitor.Json, Ct);
        await withOld.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
        await customer.ConfirmEmailAsync(); // the newest link works
    }

    [Fact]
    public async Task One_customers_link_never_confirms_another_customer()
    {
        var first = await api.NewVisitor().SignUpAsync(confirmEmail: false);
        var second = await api.NewVisitor().SignUpAsync(confirmEmail: false);

        await first.ConfirmEmailAsync();

        (await first.MeAsync()).EmailConfirmed.ShouldBeTrue();
        (await second.MeAsync()).EmailConfirmed.ShouldBeFalse();
    }

    [Fact]
    public async Task A_confirmed_customer_asking_for_a_link_gets_no_email()
    {
        var customer = await api.NewVisitor().SignUpAsync();
        var before = api.Emails.To(customer.Email).Count;

        var resend = await customer.Http.PostAsync("/api/v1/auth/resend-confirmation", null, Ct);

        await resend.ShouldHaveStatusAsync(HttpStatusCode.NoContent);
        api.Emails.To(customer.Email).Count.ShouldBe(before);
    }

    [Fact]
    public async Task A_signed_out_visitor_cannot_trigger_emails()
    {
        var response = await api.NewVisitor().Http.PostAsync("/api/v1/auth/resend-confirmation", null, Ct);

        await response.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
    }
}
