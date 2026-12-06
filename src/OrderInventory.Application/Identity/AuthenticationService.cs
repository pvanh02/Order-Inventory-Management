using System.Security.Cryptography;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;

namespace OrderInventory.Application.Identity;

public sealed class AuthenticationService(IUserStore users, IPasswordService passwords, ITokenIssuer tokens, LoginThrottle? throttle = null)
{
    private readonly string dummyHash = passwords.Hash(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    public Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken) =>
        LoginAsync(request, "unknown", cancellationToken);

    /// <param name="clientAddress">Caller address used for rate limiting.</param>
    public async Task<LoginResult> LoginAsync(LoginRequest request, string clientAddress, CancellationToken cancellationToken)
    {
        var userName = IdentityValidation.UserName(request.UserName);
        IdentityValidation.Password(request.Password);
        var normalized = userName.ToUpperInvariant();
        // Checked before hashing so throttled guesses cost no password verification.
        if (throttle is not null) await throttle.CheckAsync(normalized, clientAddress, cancellationToken);
        var user = await users.FindByUserNameAsync(normalized, cancellationToken);
        var validPassword = passwords.Verify(user?.PasswordHash ?? dummyHash, request.Password);
        if (user is null || !validPassword || !user.IsActive)
        {
            if (throttle is not null) await throttle.RecordFailureAsync(normalized, clientAddress, cancellationToken);
            throw new UnauthorizedException();
        }
        if (throttle is not null) await throttle.RecordSuccessAsync(normalized, clientAddress, cancellationToken);

        var token = tokens.Issue(user);
        return new LoginResult(token.AccessToken, token.ExpiresAt, user.ToDto());
    }
}
