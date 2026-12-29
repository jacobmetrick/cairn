using Microsoft.EntityFrameworkCore;

namespace Cairn.Server.Data;

/// <summary>The database. Reads don't track by default; a change says so with <c>AsTracking</c> or goes through SQL.</summary>
public sealed class CairnDb(DbContextOptions<CairnDb> options) : DbContext(options)
{
    public DbSet<ServerStateRow> ServerState => Set<ServerStateRow>();
    public DbSet<UserRow> Users => Set<UserRow>();
    public DbSet<ComputerRow> Computers => Set<ComputerRow>();
    public DbSet<TokenRow> Tokens => Set<TokenRow>();
    public DbSet<FileRow> Files => Set<FileRow>();
    public DbSet<UserFileRow> UserFiles => Set<UserFileRow>();

    public static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection).UseSnakeCaseNamingConvention().UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<ServerStateRow>(t =>
        {
            t.ToTable("server_state", b => b.HasCheckConstraint("ck_server_state_only_row", "only_row"));
            t.HasKey(r => r.OnlyRow);
            t.Property(r => r.OnlyRow).HasDefaultValue(true).ValueGeneratedNever();
        });
        model.Entity<UserRow>(t =>
        {
            t.ToTable("users", b => b.HasCheckConstraint("ck_users_limit_bytes", "limit_bytes >= 0"));
            t.HasKey(r => r.UserId);
            t.Property(r => r.UserId).ValueGeneratedNever();
            t.Property(r => r.CreatedAt).HasDefaultValueSql("now()");
            t.HasIndex(r => new { r.Issuer, r.Subject }).IsUnique();
        });
        model.Entity<ComputerRow>(t =>
        {
            t.ToTable("computers");
            t.HasKey(r => new { r.UserId, r.ComputerId });
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<TokenRow>(t =>
        {
            t.ToTable("tokens", b =>
            {
                b.HasCheckConstraint("ck_tokens_token_hash", "length(token_hash) = 32");
                b.HasCheckConstraint("ck_tokens_kind", "(personal_name is null) = (computer_id is not null and client_name is not null and profile_key is not null)");
            });
            t.HasKey(r => r.TokenId);
            t.Property(r => r.TokenId).ValueGeneratedNever();
            t.Property(r => r.CreatedAt).HasDefaultValueSql("now()");
            t.Property(r => r.LastUsedAt).HasDefaultValueSql("now()");
            t.HasIndex(r => r.TokenHash).IsUnique();
            // Connecting the same profile again replaces its token.
            t.HasIndex(r => new { r.UserId, r.ComputerId, r.ClientName, r.ProfileKey }).IsUnique();
            t.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            t.HasOne(r => r.Computer).WithMany().HasForeignKey(r => new { r.UserId, r.ComputerId }).OnDelete(DeleteBehavior.NoAction);
        });
        model.Entity<FileRow>(t =>
        {
            t.ToTable("files", b =>
            {
                b.HasCheckConstraint("ck_files_sha256", "length(sha256) = 32");
                b.HasCheckConstraint("ck_files_size_bytes", "size_bytes >= 0");
            });
            t.HasKey(r => r.Sha256);
            t.Property(r => r.CreatedAt).HasDefaultValueSql("now()");
        });
        model.Entity<UserFileRow>(t =>
        {
            t.ToTable("user_files");
            t.HasKey(r => new { r.UserId, r.Sha256 });
            t.Property(r => r.SentAt).HasDefaultValueSql("now()");
            t.HasIndex(r => r.Sha256);
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            t.HasOne<FileRow>().WithMany().HasForeignKey(r => r.Sha256).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
