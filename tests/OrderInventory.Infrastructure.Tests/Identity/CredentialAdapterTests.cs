using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OrderInventory.Domain.Identity;
using OrderInventory.Infrastructure.Configuration;
using OrderInventory.Infrastructure.Identity;

namespace OrderInventory.Infrastructure.Tests.Identity;

public sealed class CredentialAdapterTests
{
    [Fact]
    public void Password_hash_is_salted_and_verifies_only_the_original_password()
    {
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var service = new PasswordService();
        var hash = service.Hash(password);

        Assert.False(string.Equals(password, hash, StringComparison.Ordinal), "A password must never be stored in plaintext.");
        Assert.False(string.Equals(hash, service.Hash(password), StringComparison.Ordinal), "Each hash must use a new salt.");
        Assert.True(service.Verify(hash, password));
        Assert.False(service.Verify(hash, password + "x"));
        Assert.False(service.Verify("malformed", password));
    }

    [Fact]
    public void Issued_token_has_server_role_version_and_30_minute_expiry()
    {
        var now = new DateTimeOffset(2026, 11, 3, 0, 0, 0, TimeSpan.Zero);
        var key = RandomNumberGenerator.GetBytes(32);
        var options = new JwtOptions
        {
            Issuer = "test-issuer", Audience = "test-audience", SigningKeyBase64 = Convert.ToBase64String(key),
            AccessTokenMinutes = 30
        };
        var user = UserAccount.Create("token.user", "opaque-hash", UserRole.Staff, now);
        user.Id = 42;
        user.ChangeRole(UserRole.Admin);
        var issuer = new JwtTokenIssuer(Options.Create(options), new FixedClock(now));
        var result = issuer.Issue(user);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        handler.ValidateToken(result.AccessToken, new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidIssuer = "test-issuer", ValidAudience = "test-audience", ValidateLifetime = false,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
        }, out var validated);
        var token = Assert.IsType<JwtSecurityToken>(validated);

        Assert.Equal("42", token.Claims.Single(c => c.Type == "sub").Value);
        Assert.Equal("Admin", token.Claims.Single(c => c.Type == "role").Value);
        Assert.Equal("2", token.Claims.Single(c => c.Type == "token_version").Value);
        Assert.False(string.IsNullOrEmpty(token.Claims.Single(c => c.Type == "jti").Value));
        Assert.Equal(now.AddMinutes(30), result.ExpiresAt);
        Assert.Equal(now.AddMinutes(30).UtcDateTime, token.ValidTo);
    }

    [Fact]
    public void Invalid_signing_key_is_rejected_before_issuing_tokens()
    {
        var options = new JwtOptions
        {
            Issuer = "issuer", Audience = "audience", SigningKeyBase64 = Convert.ToBase64String(new byte[16]),
            AccessTokenMinutes = 30
        };
        Assert.False(JwtOptions.IsValid(options));
        options.SigningKeyBase64 = "not-base64";
        Assert.False(JwtOptions.IsValid(options));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
