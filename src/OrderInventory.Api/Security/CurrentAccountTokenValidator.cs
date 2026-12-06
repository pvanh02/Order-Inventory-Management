using System.Globalization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using OrderInventory.Application.Identity;

namespace OrderInventory.Api.Security;

public static class CurrentAccountTokenValidator
{
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        if (principal is null ||
            !int.TryParse(principal.FindFirst("sub")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            !int.TryParse(principal.FindFirst("token_version")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            context.Fail("Invalid account token.");
            return;
        }
        var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountStateCache>();
        var account = await accounts.GetAsync(id, context.HttpContext.RequestAborted);
        if (account is null || !account.IsActive || account.TokenVersion != version ||
            !string.Equals(account.Role, principal.FindFirst("role")?.Value, StringComparison.Ordinal))
            context.Fail("The account token is no longer valid.");
    }
}
