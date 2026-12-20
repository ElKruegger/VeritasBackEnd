using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Exceptions;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Application.Services;
using LuxuryStore.Domain.Entities;
using LuxuryStore.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using static LuxuryStore.UnitTests.TestHelpers;

namespace LuxuryStore.UnitTests.Application.Services;

/// <summary>
/// AuthService against fakes: repositories and ITokenService are
/// NSubstitute substitutes, the password hasher is the real
/// PasswordHasher&lt;User&gt; (fast enough, and faking it would hide real
/// hash/verify mismatches).
/// </summary>
public class AuthServiceTests
{
    private const string Password = "Veritas2026";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IRefreshTokenRepository _refreshTokens = Substitute.For<IRefreshTokenRepository>();
    private readonly ITokenService _tokens = Substitute.For<ITokenService>();
    private readonly IEmailService _emails = Substitute.For<IEmailService>();
    private readonly PasswordHasher<User> _hasher = new();
    private readonly AuthService _sut;

    public AuthServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.RefreshTokens.Returns(_refreshTokens);

        _tokens.GenerateAccessToken(Arg.Any<User>()).Returns(("access-token", DateTime.UtcNow.AddMinutes(15)));
        _tokens.GenerateRefreshToken().Returns(("new-refresh-token", DateTime.UtcNow.AddDays(14)));
        _tokens.HashRefreshToken(Arg.Any<string>()).Returns(call => "hash:" + call.Arg<string>());
        _tokens.GenerateLinkToken().Returns("link-token");
        _tokens.HashToken(Arg.Any<string>()).Returns(call => "hash:" + call.Arg<string>());

        _sut = new AuthService(_unitOfWork, _hasher, _tokens, _emails);
    }

    private User ExistingUser(bool isActive = true, int failedLogins = 0, DateTime? lockoutEndsAt = null)
    {
        var user = new User
        {
            Email = "erick@example.com",
            FirstName = "Erick",
            LastName = "Krug",
            IsActive = isActive,
            FailedLoginCount = failedLogins,
            LockoutEndsAt = lockoutEndsAt,
            Role = UserRole.Customer
        };
        user.PasswordHash = _hasher.HashPassword(user, Password);
        _users.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _users.GetByEmailAsync(user.Email, Arg.Any<CancellationToken>()).Returns(user);
        return user;
    }

    private RefreshToken StoredToken(Guid userId, string raw = "old-refresh-token",
        DateTime? expiresAt = null, DateTime? revokedAt = null)
    {
        var token = new RefreshToken
        {
            UserId = userId,
            TokenHash = "hash:" + raw,
            ExpiresAt = expiresAt ?? DateTime.UtcNow.AddDays(7),
            RevokedAt = revokedAt
        };
        _refreshTokens.GetByTokenHashAsync(token.TokenHash, Arg.Any<CancellationToken>()).Returns(token);
        return token;
    }

    // --- Register -------------------------------------------------------

    [Fact]
    public async Task Register_with_an_email_already_in_use_throws_conflict()
    {
        _users.EmailExistsAsync("erick@example.com", Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(true);

        var dto = new RegisterDto { Email = "erick@example.com", Password = Password, FirstName = "E", LastName = "K" };

        await Should.ThrowAsync<ConflictException>(() => _sut.RegisterAsync(dto, Ct));
        await _users.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Register_normalizes_email_hashes_password_and_creates_a_customer()
    {
        var dto = new RegisterDto { Email = "  Erick@Example.COM ", Password = Password, FirstName = "Erick", LastName = "Krug" };
        User? saved = null;
        _users.When(x => x.AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>()))
            .Do(call => saved = call.Arg<User>());

        var result = await _sut.RegisterAsync(dto, Ct);

        saved.ShouldNotBeNull();
        saved.Email.ShouldBe("erick@example.com");
        saved.Role.ShouldBe(UserRole.Customer);
        saved.PasswordHash.ShouldNotBe(Password);
        _hasher.VerifyHashedPassword(saved, saved.PasswordHash, Password).ShouldNotBe(PasswordVerificationResult.Failed);
        result.User.Role.ShouldBe("Customer");
        result.AccessToken.ShouldBe("access-token");
    }

    // --- Login ----------------------------------------------------------

    [Fact]
    public async Task Login_with_unknown_email_throws_unauthorized()
    {
        var dto = new LoginDto { Email = "nobody@example.com", Password = Password };

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));
    }

    [Fact]
    public async Task Login_with_wrong_password_throws_the_same_generic_error_as_unknown_email()
    {
        ExistingUser();
        var dto = new LoginDto { Email = "erick@example.com", Password = "WrongPassword1" };

        var ex = await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));

        ex.Message.ShouldBe(AuthService.InvalidCredentialsMessage);
    }

    [Fact]
    public async Task Login_of_a_deactivated_account_is_refused()
    {
        ExistingUser(isActive: false);
        var dto = new LoginDto { Email = "erick@example.com", Password = Password };

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));
        await _refreshTokens.DidNotReceive().AddAsync(Arg.Any<RefreshToken>(), Arg.Any<CancellationToken>());
    }

    // --- Lockout and user enumeration -------------------------------------

    [Fact]
    public async Task A_wrong_password_counts_one_failed_attempt()
    {
        var user = ExistingUser();
        var dto = new LoginDto { Email = "erick@example.com", Password = "WrongPassword1" };

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));

        user.FailedLoginCount.ShouldBe(1);
        user.LockoutEndsAt.ShouldBeNull();
        _users.Received(1).Update(user);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_fifth_consecutive_wrong_password_locks_the_account_for_15_minutes()
    {
        var user = ExistingUser(failedLogins: AuthService.MaxFailedLogins - 1);
        var dto = new LoginDto { Email = "erick@example.com", Password = "WrongPassword1" };
        var before = DateTime.UtcNow;

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));

        user.LockoutEndsAt.ShouldNotBeNull();
        user.LockoutEndsAt.Value.ShouldBeInRange(before + AuthService.LockoutDuration, DateTime.UtcNow + AuthService.LockoutDuration);
        user.FailedLoginCount.ShouldBe(0);
    }

    [Fact]
    public async Task A_locked_account_is_refused_even_with_the_right_password()
    {
        ExistingUser(lockoutEndsAt: DateTime.UtcNow.AddMinutes(10));
        var dto = new LoginDto { Email = "erick@example.com", Password = Password };

        var ex = await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));

        ex.Message.ShouldBe(AuthService.InvalidCredentialsMessage);
        await _refreshTokens.DidNotReceive().AddAsync(Arg.Any<RefreshToken>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logging_in_after_the_lockout_expired_succeeds_and_resets_the_counter()
    {
        var user = ExistingUser(failedLogins: 3, lockoutEndsAt: DateTime.UtcNow.AddMinutes(-1));
        var dto = new LoginDto { Email = "erick@example.com", Password = Password };

        await _sut.LoginAsync(dto, Ct);

        user.FailedLoginCount.ShouldBe(0);
        user.LockoutEndsAt.ShouldBeNull();
        _users.Received(1).Update(user);
    }

    [Fact]
    public async Task A_successful_login_without_previous_failures_does_not_rewrite_the_user()
    {
        ExistingUser();
        var dto = new LoginDto { Email = "erick@example.com", Password = Password };

        await _sut.LoginAsync(dto, Ct);

        _users.DidNotReceive().Update(Arg.Any<User>());
    }

    [Fact]
    public async Task Unknown_email_wrong_password_and_locked_account_all_get_the_same_error()
    {
        var unknown = await Should.ThrowAsync<UnauthorizedException>(() =>
            _sut.LoginAsync(new LoginDto { Email = "nobody@example.com", Password = Password }, Ct));

        ExistingUser();
        var wrongPassword = await Should.ThrowAsync<UnauthorizedException>(() =>
            _sut.LoginAsync(new LoginDto { Email = "erick@example.com", Password = "WrongPassword1" }, Ct));

        ExistingUser(lockoutEndsAt: DateTime.UtcNow.AddMinutes(10));
        var locked = await Should.ThrowAsync<UnauthorizedException>(() =>
            _sut.LoginAsync(new LoginDto { Email = "erick@example.com", Password = Password }, Ct));

        unknown.Message.ShouldBe(AuthService.InvalidCredentialsMessage);
        wrongPassword.Message.ShouldBe(unknown.Message);
        locked.Message.ShouldBe(unknown.Message);
    }

    [Fact]
    public async Task A_deactivated_account_with_a_wrong_password_does_not_reveal_that_it_is_deactivated()
    {
        ExistingUser(isActive: false);
        var dto = new LoginDto { Email = "erick@example.com", Password = "WrongPassword1" };

        var ex = await Should.ThrowAsync<UnauthorizedException>(() => _sut.LoginAsync(dto, Ct));

        ex.Message.ShouldBe(AuthService.InvalidCredentialsMessage);
    }

    [Fact]
    public async Task Register_conflict_does_not_echo_the_email_back()
    {
        _users.EmailExistsAsync("erick@example.com", Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(true);
        var dto = new RegisterDto { Email = "erick@example.com", Password = Password, FirstName = "E", LastName = "K" };

        var ex = await Should.ThrowAsync<ConflictException>(() => _sut.RegisterAsync(dto, Ct));

        ex.Message.ShouldNotContain("erick@example.com");
    }

    [Fact]
    public async Task Successful_login_persists_only_the_hash_of_the_refresh_token()
    {
        var user = ExistingUser();
        var dto = new LoginDto { Email = "erick@example.com", Password = Password };

        var result = await _sut.LoginAsync(dto, Ct);

        result.RefreshToken.ShouldBe("new-refresh-token");
        await _refreshTokens.Received(1).AddAsync(
            Arg.Is<RefreshToken>(t => t.UserId == user.Id && t.TokenHash == "hash:new-refresh-token"),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // --- Refresh --------------------------------------------------------

    [Fact]
    public async Task Refresh_with_an_unknown_token_throws_unauthorized()
    {
        await Should.ThrowAsync<UnauthorizedException>(() => _sut.RefreshAsync("forged-token", Ct));
    }

    [Fact]
    public async Task Reusing_an_already_rotated_token_revokes_every_session_of_the_user()
    {
        var user = ExistingUser();
        StoredToken(user.Id, revokedAt: DateTime.UtcNow.AddMinutes(-5));

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.RefreshAsync("old-refresh-token", Ct));

        await _refreshTokens.Received(1).RevokeAllActiveForUserAsync(user.Id, Arg.Any<CancellationToken>());
        await _refreshTokens.DidNotReceive().AddAsync(Arg.Any<RefreshToken>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refresh_with_an_expired_token_throws_unauthorized()
    {
        var user = ExistingUser();
        StoredToken(user.Id, expiresAt: DateTime.UtcNow.AddMinutes(-1));

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.RefreshAsync("old-refresh-token", Ct));
        await _refreshTokens.DidNotReceive().AddAsync(Arg.Any<RefreshToken>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refresh_for_a_deactivated_user_revokes_all_sessions()
    {
        var user = ExistingUser(isActive: false);
        StoredToken(user.Id);

        await Should.ThrowAsync<UnauthorizedException>(() => _sut.RefreshAsync("old-refresh-token", Ct));

        await _refreshTokens.Received(1).RevokeAllActiveForUserAsync(user.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Valid_refresh_rotates_the_token_and_chains_it_to_its_replacement()
    {
        var user = ExistingUser();
        var stored = StoredToken(user.Id);

        var result = await _sut.RefreshAsync("old-refresh-token", Ct);

        stored.RevokedAt.ShouldNotBeNull();
        stored.ReplacedByTokenHash.ShouldBe("hash:new-refresh-token");
        _refreshTokens.Received(1).Update(stored);
        await _refreshTokens.Received(1).AddAsync(
            Arg.Is<RefreshToken>(t => t.TokenHash == "hash:new-refresh-token" && t.UserId == user.Id),
            Arg.Any<CancellationToken>());
        result.RefreshToken.ShouldBe("new-refresh-token");
        result.User.Id.ShouldBe(user.Id);
    }

    // --- Logout ---------------------------------------------------------

    [Fact]
    public async Task Logout_with_an_unknown_token_is_a_silent_no_op()
    {
        await _sut.LogoutAsync("unknown-token", Ct);

        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logout_revokes_the_presented_token()
    {
        var user = ExistingUser();
        var stored = StoredToken(user.Id);

        await _sut.LogoutAsync("old-refresh-token", Ct);

        stored.RevokedAt.ShouldNotBeNull();
        _refreshTokens.Received(1).Update(stored);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // --- Email confirmation ---------------------------------------------

    private User UnconfirmedUser(DateTime? linkExpiresAt = null, DateTime? confirmedAt = null)
    {
        var user = ExistingUser();
        user.EmailConfirmedAt = confirmedAt;
        user.EmailConfirmationTokenHash = "hash:link-token";
        user.EmailConfirmationTokenExpiresAt = linkExpiresAt ?? DateTime.UtcNow.AddHours(1);
        _users.GetByEmailConfirmationTokenHashAsync("hash:link-token", Arg.Any<CancellationToken>()).Returns(user);
        _users.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        return user;
    }

    [Fact]
    public async Task Registering_emails_a_confirmation_link_and_stores_only_its_hash()
    {
        var dto = new RegisterDto { Email = "erick@example.com", Password = Password, FirstName = "Erick", LastName = "Krug" };
        User? saved = null;
        _users.When(x => x.AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>()))
            .Do(call => saved = call.Arg<User>());

        var result = await _sut.RegisterAsync(dto, Ct);

        saved.ShouldNotBeNull();
        saved.EmailConfirmedAt.ShouldBeNull();
        saved.EmailConfirmationTokenHash.ShouldBe("hash:link-token");
        saved.EmailConfirmationTokenExpiresAt.ShouldNotBeNull().ShouldBeInRange(
            DateTime.UtcNow.AddHours(23), DateTime.UtcNow.AddHours(25));
        result.User.EmailConfirmed.ShouldBeFalse();
        await _emails.Received(1).SendEmailConfirmationAsync(saved, "link-token", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Opening_a_valid_link_confirms_the_email()
    {
        var user = UnconfirmedUser();

        var confirmed = await _sut.ConfirmEmailAsync("link-token", Ct);

        confirmed.EmailConfirmed.ShouldBeTrue();
        user.EmailConfirmedAt.ShouldNotBeNull();
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Opening_the_link_again_still_says_confirmed_without_rewriting_anything()
    {
        var confirmedAt = DateTime.UtcNow.AddMinutes(-5);
        var user = UnconfirmedUser(confirmedAt: confirmedAt);

        var confirmed = await _sut.ConfirmEmailAsync("link-token", Ct);

        confirmed.EmailConfirmed.ShouldBeTrue();
        user.EmailConfirmedAt.ShouldBe(confirmedAt);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("someone-elses-guess")]
    public async Task A_link_that_was_never_sent_is_refused(string token)
    {
        var ex = await Should.ThrowAsync<BadRequestException>(() => _sut.ConfirmEmailAsync(token, Ct));
        ex.Message.ShouldBe(AuthService.InvalidConfirmationLinkMessage);
    }

    [Fact]
    public async Task An_expired_link_is_refused()
    {
        var user = UnconfirmedUser(linkExpiresAt: DateTime.UtcNow.AddMinutes(-1));

        await Should.ThrowAsync<BadRequestException>(() => _sut.ConfirmEmailAsync("link-token", Ct));
        user.EmailConfirmedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Asking_for_a_new_link_replaces_the_old_one()
    {
        var user = UnconfirmedUser();
        _tokens.GenerateLinkToken().Returns("newer-link-token");

        await _sut.ResendEmailConfirmationAsync(user.Id, Ct);

        user.EmailConfirmationTokenHash.ShouldBe("hash:newer-link-token");
        _users.Received(1).Update(user);
        await _emails.Received(1).SendEmailConfirmationAsync(user, "newer-link-token", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_confirmed_customer_asking_for_a_link_gets_no_email()
    {
        var user = UnconfirmedUser(confirmedAt: DateTime.UtcNow);

        await _sut.ResendEmailConfirmationAsync(user.Id, Ct);

        await _emails.DidNotReceiveWithAnyArgs().SendEmailConfirmationAsync(default!, default!, Ct);
    }
}
