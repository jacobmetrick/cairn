using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cairn.Server.Data;

/// <summary>Only for <c>dotnet ef migrations add</c>, which needs the model and no database.</summary>
internal sealed class DesignTime : IDesignTimeDbContextFactory<CairnDb>
{
    public CairnDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CairnDb>();
        CairnDb.Configure(options, "Host=none");
        return new CairnDb(options.Options);
    }
}
