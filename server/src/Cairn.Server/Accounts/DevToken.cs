#if DEBUG
using Cairn.Server.Data;
using Cairn.V1;
using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Accounts;

/// <summary>Until the sign-in exists (plan, phase 3): <c>dotnet run -- dev-token NAME</c> makes a user and prints a token. Only in Debug builds.</summary>
internal static class DevToken
{
    public const string Command = "dev-token";

    public static async Task<string> MakeAsync(IServiceProvider services, string name)
    {
        await using var db = await services.GetRequiredService<IDbContextFactory<CairnDb>>().CreateDbContextAsync();
        var user = await db.Users.Where(u => u.Issuer == "dev" && u.Subject == name).Select(u => (Guid?)u.UserId).SingleOrDefaultAsync();
        if (user == null)
        {
            user = Guid.NewGuid();
            db.Users.Add(new UserRow { UserId = user.Value, Issuer = "dev", Subject = name, DisplayName = name });
            await db.SaveChangesAsync();
        }
        return (await services.GetRequiredService<Tokens>().CreatePersonalAsync(user.Value, "dev", [Right.Runs, Right.Purge, Right.Tokens, Right.Links], CancellationToken.None)).Token;
    }
}
#endif
