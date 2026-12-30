using Microsoft.EntityFrameworkCore;
using Npgsql;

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
    public DbSet<SignInRow> SignIns => Set<SignInRow>();
    public DbSet<RunRow> Runs => Set<RunRow>();
    public DbSet<TapeRow> Tapes => Set<TapeRow>();
    public DbSet<RunFileRow> RunFiles => Set<RunFileRow>();
    public DbSet<RunDetailRow> RunDetails => Set<RunDetailRow>();
    public DbSet<RunItemRow> RunItems => Set<RunItemRow>();
    public DbSet<RunRoomRow> RunRooms => Set<RunRoomRow>();
    public DbSet<LinkRow> Links => Set<LinkRow>();
    public DbSet<PurgedRunRow> PurgedRuns => Set<PurgedRunRow>();
    public DbSet<PurgeMarkRow> PurgeMarks => Set<PurgeMarkRow>();
    public DbSet<UploadProblemRow> UploadProblems => Set<UploadProblemRow>();

    /// <summary>Without Kerberos: asked for it, Npgsql looks for a library the small image doesn't have, and says so on every connection.</summary>
    internal static string Plain(string connection) => new NpgsqlConnectionStringBuilder(connection) { GssEncryptionMode = GssEncryptionMode.Disable }.ConnectionString;

    public static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(Plain(connection)).UseSnakeCaseNamingConvention().UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<ServerStateRow>(t =>
        {
            t.ToTable("server_state", b => b.HasCheckConstraint("ck_server_state_only_row", "only_row"));
            t.HasKey(r => r.OnlyRow);
            t.Property(r => r.OnlyRow).ValueGeneratedNever();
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
        model.Entity<SignInRow>(t =>
        {
            t.ToTable("sign_ins", b => b.HasCheckConstraint("ck_sign_ins_poll_secret_hash", "length(poll_secret_hash) = 32"));
            t.HasKey(r => r.PollSecretHash);
            t.HasIndex(r => r.UserCode).IsUnique();
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<RunRow>(t =>
        {
            t.ToTable("runs", b => b.HasCheckConstraint("ck_runs_match_key", "length(match_key) = 32"));
            t.HasKey(r => r.RunId);
            t.Property(r => r.RunId).ValueGeneratedNever();
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            t.HasIndex(r => new { r.UserId, r.ChangeNumber }).IsUnique();
            t.HasAlternateKey(r => new { r.UserId, r.RunId });
            t.HasIndex(r => new { r.UserId, r.ListTime, r.RunId }).IsDescending(false, true, true);
            t.HasIndex(r => new { r.MatchKey, r.StartTime }).HasFilter("match_key is not null");
            t.HasIndex(r => r.BranchRootRun).HasFilter("branch_root_run is not null");
            t.HasIndex(r => r.BranchSourceRun).HasFilter("branch_source_run is not null");
            t.HasIndex(r => new { r.UserId, r.BranchSourceHash }).HasFilter("branch_source_hash is not null");
            t.HasIndex(r => r.DetailsBy);
            // The two foreign keys to a branch's source and root are written by hand in the migration: EF Core can't say
            // "on delete set null (one column)".
        });
        model.Entity<TapeRow>(t =>
        {
            t.ToTable("tapes", b => b.HasCheckConstraint("ck_tapes_content_hash", "length(content_hash) = 32"));
            t.HasKey(r => r.TapeId);
            t.Property(r => r.TapeId).ValueGeneratedNever();
            t.HasOne<RunRow>().WithMany().HasForeignKey(r => new { r.UserId, r.RunId }).HasPrincipalKey(r => new { r.UserId, r.RunId }).OnDelete(DeleteBehavior.Cascade);
            t.HasOne<UserFileRow>().WithMany().HasForeignKey(r => new { r.UserId, r.Sha256 }).OnDelete(DeleteBehavior.NoAction);
            t.HasIndex(r => new { r.UserId, r.Sha256 }).IsUnique();
            t.HasIndex(r => new { r.UserId, r.ContentHash }).IsUnique(); // one recording once, however it is compressed
            t.HasIndex(r => new { r.UserId, r.RunId });
            t.HasIndex(r => r.ReadBy);
        });
        model.Entity<RunFileRow>(t =>
        {
            t.ToTable("run_files");
            t.HasKey(r => r.RunFileId);
            t.Property(r => r.RunFileId).ValueGeneratedNever();
            t.HasOne<RunRow>().WithMany().HasForeignKey(r => new { r.UserId, r.RunId }).HasPrincipalKey(r => new { r.UserId, r.RunId }).OnDelete(DeleteBehavior.Cascade);
            t.HasOne<UserFileRow>().WithMany().HasForeignKey(r => new { r.UserId, r.Sha256 }).OnDelete(DeleteBehavior.NoAction);
            t.HasIndex(r => new { r.UserId, r.RunId }).IsUnique(); // at most one
            t.HasIndex(r => new { r.UserId, r.Sha256 }).IsUnique();
            t.HasIndex(r => r.ReadBy);
        });
        // Everything below a run's details goes with the run, and can't belong to another user's.
        model.Entity<RunDetailRow>(t =>
        {
            t.ToTable("run_details");
            t.HasKey(r => r.RunId);
            t.Property(r => r.RunId).ValueGeneratedNever();
            t.HasOne<RunRow>().WithOne().HasForeignKey<RunDetailRow>(r => new { r.UserId, r.RunId }).HasPrincipalKey<RunRow>(r => new { r.UserId, r.RunId }).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<RunItemRow>(t =>
        {
            t.ToTable("run_items");
            t.HasKey(r => new { r.UserId, r.RunId, r.Number });
            t.HasOne<RunDetailRow>().WithMany().HasForeignKey(r => new { r.UserId, r.RunId }).HasPrincipalKey(r => new { r.UserId, r.RunId }).OnDelete(DeleteBehavior.Cascade);
            t.HasIndex(r => new { r.UserId, r.Kind, r.What, r.How, r.RunId });
        });
        model.Entity<RunRoomRow>(t =>
        {
            t.ToTable("run_rooms");
            t.HasKey(r => new { r.UserId, r.RunId, r.Number });
            t.HasOne<RunDetailRow>().WithMany().HasForeignKey(r => new { r.UserId, r.RunId }).HasPrincipalKey(r => new { r.UserId, r.RunId }).OnDelete(DeleteBehavior.Cascade);
            t.HasIndex(r => new { r.UserId, r.What, r.RunId });
        });
        model.Entity<LinkRow>(t =>
        {
            t.ToTable("links");
            t.HasKey(r => r.LinkId);
            t.Property(r => r.LinkId).ValueGeneratedNever();
            t.Property(r => r.CreatedAt).HasDefaultValueSql("now()");
            t.HasIndex(r => r.Token).IsUnique();
            // Only to a tape of the same user, whatever the code does.
            t.HasOne<TapeRow>().WithMany().HasForeignKey(r => new { r.UserId, r.TapeId }).HasPrincipalKey(r => new { r.UserId, r.TapeId }).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<PurgedRunRow>(t =>
        {
            t.ToTable("purged_runs");
            t.HasKey(r => new { r.UserId, r.ChangeNumber });
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<PurgeMarkRow>(t =>
        {
            t.ToTable("purge_marks", b =>
            {
                b.HasCheckConstraint("ck_purge_marks_kind", "kind in (1, 2, 3)");
                b.HasCheckConstraint("ck_purge_marks_mark", "length(mark) = 32");
            });
            t.HasKey(r => new { r.UserId, r.Kind, r.Mark });
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<UploadProblemRow>(t =>
        {
            t.ToTable("upload_problems");
            t.HasKey(r => r.ProblemId);
            t.Property(r => r.ProblemId).UseIdentityAlwaysColumn();
            t.HasOne<UserRow>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            t.HasIndex(r => r.At);
            t.HasIndex(r => new { r.UserId, r.Sha256 }).IsUnique(); // the same file again is no news
        });
    }
}
