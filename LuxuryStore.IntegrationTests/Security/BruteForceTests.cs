namespace LuxuryStore.IntegrationTests.Security;

/// <summary>
/// Guessing passwords. Two locks: a rate limit per IP (5 sign-in attempts a
/// minute), and a lock on the account itself after 5 wrong passwords, which
/// holds even when the guesses come from many IPs (a botnet).
/// </summary>
public class BruteForceTests(VeritasApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rapid_sign_in_attempts_from_one_address_are_slowed_down()
    {
        var attacker = api.NewVisitor();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 7; i++)
        {
            var response = await attacker.Http.PostAsJsonAsync("/api/v1/auth/login",
                new { email = "someone@example.com", password = $"guess-{i}" }, Visitor.Json, Ct);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(5).ShouldAllBe(s => s == HttpStatusCode.Unauthorized);
        statuses.Skip(5).ShouldAllBe(s => s == HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task An_account_guessed_from_many_addresses_gets_locked()
    {
        var owner = await api.NewVisitor().SignUpAsync();

        // Five wrong passwords, each from a different IP: the rate limit never kicks in.
        for (var i = 0; i < 5; i++)
        {
            var guess = await api.NewVisitor().Http.PostAsJsonAsync("/api/v1/auth/login",
                new { email = owner.Email, password = $"wrong-guess-{i}" }, Visitor.Json, Ct);
            await guess.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
        }

        // Now even the right password is refused, with the very same answer
        // as a wrong one: the attacker can't tell they finally guessed it.
        var wrong = await api.NewVisitor().Http.PostAsJsonAsync("/api/v1/auth/login",
            new { email = owner.Email, password = "yet-another-guess" }, Visitor.Json, Ct);
        var right = await api.NewVisitor().Http.PostAsJsonAsync("/api/v1/auth/login",
            new { email = owner.Email, password = Visitor.Password }, Visitor.Json, Ct);

        await right.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
        right.Headers.Contains("Set-Cookie").ShouldBeFalse();
        (await right.Content.ReadAsStringAsync(Ct)).ShouldBe(await wrong.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task An_unknown_email_gets_the_same_answer_as_a_wrong_password()
    {
        // Otherwise the sign-in form tells anyone which emails have an account.
        var owner = await api.NewVisitor().SignUpAsync();

        var wrongPassword = await api.NewVisitor().Http.PostAsJsonAsync("/api/v1/auth/login",
            new { email = owner.Email, password = "not-the-password" }, Visitor.Json, Ct);
        var unknownEmail = await api.NewVisitor().Http.PostAsJsonAsync("/api/v1/auth/login",
            new { email = $"nobody-{Guid.NewGuid():N}@example.com", password = "not-the-password" }, Visitor.Json, Ct);

        unknownEmail.StatusCode.ShouldBe(wrongPassword.StatusCode);
        (await unknownEmail.Content.ReadAsStringAsync(Ct)).ShouldBe(await wrongPassword.Content.ReadAsStringAsync(Ct));
    }
}
