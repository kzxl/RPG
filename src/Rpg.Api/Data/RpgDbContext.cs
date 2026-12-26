using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Rpg.Api.Data;

public static class UtcTime
{
    public static DateTime EnsureUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    public static DateTimeOffset ToOffset(DateTime value)
        => new(EnsureUtc(value), TimeSpan.Zero);

    public static DateTimeOffset? ToOffset(DateTime? value)
        => value.HasValue ? ToOffset(value.Value) : null;
}

internal sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(v => UtcTime.EnsureUtc(v), v => DateTime.SpecifyKind(v, DateTimeKind.Utc))
    {
    }
}

internal sealed class NullableUtcDateTimeConverter : ValueConverter<DateTime?, DateTime?>
{
    public NullableUtcDateTimeConverter()
        : base(
            v => v.HasValue ? UtcTime.EnsureUtc(v.Value) : null,
            v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : null)
    {
    }
}

public sealed class RpgDbContext : DbContext
{
    public RpgDbContext(DbContextOptions<RpgDbContext> options) : base(options) { }

    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<RefreshTokenEntity> RefreshTokens => Set<RefreshTokenEntity>();
    public DbSet<CharacterEntity> Characters => Set<CharacterEntity>();
    public DbSet<AccountStashItemEntity> AccountStashItems => Set<AccountStashItemEntity>();
    public DbSet<MarketListingEntity> MarketListings => Set<MarketListingEntity>();
    public DbSet<PendingCurrencyPayoutEntity> PendingCurrencyPayouts => Set<PendingCurrencyPayoutEntity>();
    public DbSet<EconomyAuditLogEntity> EconomyAuditLogs => Set<EconomyAuditLogEntity>();
    public DbSet<LiveEventEntity> LiveEvents => Set<LiveEventEntity>();
    public DbSet<CommissionOrderEntity> CommissionOrders => Set<CommissionOrderEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(e =>
        {
            e.ToTable("users");
            e.HasKey(u => u.Id);
            e.HasIndex(u => u.NormalizedUsername).IsUnique();
            e.HasIndex(u => u.NormalizedEmail).IsUnique();
            e.Property(u => u.Username).IsRequired();
            e.Property(u => u.Email).IsRequired();
            e.Property(u => u.PasswordHash).IsRequired();
        });

        modelBuilder.Entity<RefreshTokenEntity>(e =>
        {
            e.ToTable("refresh_tokens");
            e.HasKey(t => t.Id);
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.ExpiresAtUtc);
            e.HasOne(t => t.User)
                .WithMany(u => u.RefreshTokens)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CharacterEntity>(e =>
        {
            e.ToTable("characters");
            e.HasKey(c => c.Id);
            e.HasIndex(c => new { c.UserId, c.NormalizedName }).IsUnique();
            e.HasIndex(c => new { c.Level, c.BossKillsCount });
            e.HasIndex(c => new { c.HighestEndgameTier, c.Level });
            e.HasIndex(c => new { c.HighestSpireFloor, c.Level });
            e.Property(c => c.Name).IsRequired();
            e.Property(c => c.SavePayloadJson).IsRequired();
            e.Property(c => c.RowVersion).IsConcurrencyToken();
            e.HasOne(c => c.User)
                .WithMany(u => u.Characters)
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountStashItemEntity>(e =>
        {
            e.ToTable("account_stash_items");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.UserId);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MarketListingEntity>(e =>
        {
            e.ToTable("market_listings");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Status, x.Rarity });
            e.HasIndex(x => x.SellerUserId);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.SellerUserId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.BuyerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CommissionOrderEntity>(e =>
        {
            e.ToTable("ec_commission_orders");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Status, x.TownAreaId });
            e.HasIndex(x => x.PosterUserId);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.PosterUserId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.FulfillerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PendingCurrencyPayoutEntity>(e =>
        {
            e.ToTable("pending_currency_payouts");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.ClaimedAtUtc });
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EconomyAuditLogEntity>(e =>
        {
            e.ToTable("ec_audit_ledger");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => new { x.ActionType, x.CreatedAtUtc });
            e.HasIndex(x => x.ActorUserId);
            e.HasIndex(x => x.ReferenceId);
        });

        modelBuilder.Entity<LiveEventEntity>(e =>
        {
            e.ToTable("ev_live_events");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.IsActive, x.StartsAtUtc, x.EndsAtUtc });
            e.HasIndex(x => x.Code);
        });
    }

    public async Task EnsureDatabaseReadyAsync(CancellationToken ct = default)
    {
        if (Database.IsSqlite())
        {
            await BaselineLegacySqliteIfNeededAsync(ct).ConfigureAwait(false);
        }

        await Database.MigrateAsync(ct).ConfigureAwait(false);

        if (Database.IsSqlite())
        {
            await Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;", ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// One-time bridge for pre-migration SQLite databases created via EnsureCreated:
    /// detects existing `users` table without `__EFMigrationsHistory`, ensures legacy additive
    /// columns/tables/indexes match InitialSchema, and baselines InitialSchema in history.
    /// </summary>
    private async Task BaselineLegacySqliteIfNeededAsync(CancellationToken ct)
    {
        string? initialMigration = Database.GetMigrations().FirstOrDefault();
        if (string.IsNullOrEmpty(initialMigration)) return;

        var conn = Database.GetDbConnection();
        bool shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose) await conn.OpenAsync(ct).ConfigureAwait(false);
        try
        {
            bool hasUsers = await SqliteTableExistsAsync(conn, "users", ct).ConfigureAwait(false);
            if (!hasUsers) return;

            bool hasHistory = await SqliteTableExistsAsync(conn, "__EFMigrationsHistory", ct).ConfigureAwait(false);
            if (hasHistory)
            {
                await using var cntCmd = conn.CreateCommand();
                cntCmd.CommandText = "SELECT COUNT(1) FROM \"__EFMigrationsHistory\";";
                long count = Convert.ToInt64(await cntCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
                if (count > 0) return;
            }

            await EnsureLegacySqliteColumnsAndTablesAsync(conn, ct).ConfigureAwait(false);

            await Database.ExecuteSqlRawAsync(
                "CREATE TABLE IF NOT EXISTS \"__EFMigrationsHistory\" (\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL);",
                ct).ConfigureAwait(false);

            string efVersion = typeof(DbContext).Assembly.GetName().Version?.ToString(3) ?? "8.0.11";
            await using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ($id, $ver);";
            var pId = ins.CreateParameter();
            pId.ParameterName = "$id";
            pId.Value = initialMigration;
            var pVer = ins.CreateParameter();
            pVer.ParameterName = "$ver";
            pVer.Value = efVersion;
            ins.Parameters.Add(pId);
            ins.Parameters.Add(pVer);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (shouldClose) await conn.CloseAsync().ConfigureAwait(false);
        }
    }

    private static async Task<bool> SqliteTableExistsAsync(System.Data.Common.DbConnection conn, string tableName, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        var p = cmd.CreateParameter();
        p.ParameterName = "$name";
        p.Value = tableName;
        cmd.Parameters.Add(p);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) > 0;
    }

    private async Task EnsureLegacySqliteColumnsAndTablesAsync(System.Data.Common.DbConnection conn, CancellationToken ct)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(characters);";
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var colName = reader["name"]?.ToString();
                if (!string.IsNullOrEmpty(colName)) cols.Add(colName);
            }
        }

        foreach (var (col, ddl) in new[]
        {
            ("LastChannelId", "ALTER TABLE characters ADD COLUMN LastChannelId TEXT NOT NULL DEFAULT 'ch-01';"),
            ("BossKillsCount", "ALTER TABLE characters ADD COLUMN BossKillsCount INTEGER NOT NULL DEFAULT 0;"),
            ("HighestEndgameTier", "ALTER TABLE characters ADD COLUMN HighestEndgameTier INTEGER NOT NULL DEFAULT 1;")
        })
        {
            if (cols.Contains(col)) continue;
            await Database.ExecuteSqlRawAsync(ddl, ct).ConfigureAwait(false);
        }

        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS account_stash_items (
                Id TEXT NOT NULL PRIMARY KEY,
                UserId TEXT NOT NULL REFERENCES users(Id) ON DELETE CASCADE,
                BaseItemId TEXT NOT NULL,
                UniqueId TEXT NULL,
                DisplayName TEXT NOT NULL,
                Slot TEXT NOT NULL,
                Rarity TEXT NOT NULL,
                ItemLevel INTEGER NOT NULL,
                SavedItemJson TEXT NOT NULL,
                StoredAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS market_listings (
                Id TEXT NOT NULL PRIMARY KEY,
                SellerUserId TEXT NOT NULL REFERENCES users(Id) ON DELETE RESTRICT,
                SellerCharacterName TEXT NOT NULL,
                BaseItemId TEXT NOT NULL,
                UniqueId TEXT NULL,
                DisplayName TEXT NOT NULL,
                Slot TEXT NOT NULL,
                Rarity TEXT NOT NULL,
                ItemLevel INTEGER NOT NULL,
                SavedItemJson TEXT NOT NULL,
                PriceOrbType TEXT NOT NULL,
                PriceAmount INTEGER NOT NULL,
                Status TEXT NOT NULL,
                BuyerUserId TEXT NULL REFERENCES users(Id) ON DELETE SET NULL,
                CreatedAtUtc TEXT NOT NULL,
                SoldAtUtc TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS pending_currency_payouts (
                Id TEXT NOT NULL PRIMARY KEY,
                UserId TEXT NOT NULL REFERENCES users(Id) ON DELETE CASCADE,
                OrbType TEXT NOT NULL,
                Amount INTEGER NOT NULL,
                SourceDescription TEXT NOT NULL,
                ClaimedAtUtc TEXT NULL,
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ec_audit_ledger (
                Id TEXT NOT NULL PRIMARY KEY,
                ActionType TEXT NOT NULL,
                ActorUserId TEXT NOT NULL,
                CounterpartyUserId TEXT NULL,
                CharacterId TEXT NULL,
                ItemInstanceId TEXT NULL,
                ItemDisplayName TEXT NOT NULL,
                OrbType TEXT NULL,
                OrbDelta INTEGER NOT NULL,
                ReferenceId TEXT NULL,
                CreatedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ev_live_events (
                Id TEXT NOT NULL PRIMARY KEY,
                Code TEXT NOT NULL,
                Title TEXT NOT NULL,
                Description TEXT NOT NULL,
                EventType TEXT NOT NULL,
                ModifierValue REAL NOT NULL,
                IsActive INTEGER NOT NULL,
                StartsAtUtc TEXT NOT NULL,
                EndsAtUtc TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                CreatedByUserId TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_refresh_tokens_ExpiresAtUtc ON refresh_tokens (ExpiresAtUtc);
            CREATE INDEX IF NOT EXISTS IX_characters_Level_BossKillsCount ON characters (Level, BossKillsCount);
            CREATE INDEX IF NOT EXISTS IX_characters_HighestEndgameTier_Level ON characters (HighestEndgameTier, Level);
            CREATE INDEX IF NOT EXISTS IX_account_stash_items_UserId ON account_stash_items (UserId);
            CREATE INDEX IF NOT EXISTS IX_market_listings_Status_Rarity ON market_listings (Status, Rarity);
            CREATE INDEX IF NOT EXISTS IX_market_listings_SellerUserId ON market_listings (SellerUserId);
            CREATE INDEX IF NOT EXISTS IX_pending_currency_payouts_UserId ON pending_currency_payouts (UserId);
            CREATE INDEX IF NOT EXISTS IX_pending_currency_payouts_UserId_ClaimedAtUtc ON pending_currency_payouts (UserId, ClaimedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_ec_audit_ledger_CreatedAtUtc ON ec_audit_ledger (CreatedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_ec_audit_ledger_ActionType_CreatedAtUtc ON ec_audit_ledger (ActionType, CreatedAtUtc);
            CREATE INDEX IF NOT EXISTS IX_ec_audit_ledger_ActorUserId ON ec_audit_ledger (ActorUserId);
            CREATE INDEX IF NOT EXISTS IX_ec_audit_ledger_ReferenceId ON ec_audit_ledger (ReferenceId);
            CREATE INDEX IF NOT EXISTS IX_ev_live_events_IsActive_StartsAtUtc_EndsAtUtc ON ev_live_events (IsActive, StartsAtUtc, EndsAtUtc);
            CREATE INDEX IF NOT EXISTS IX_ev_live_events_Code ON ev_live_events (Code);
            """, ct).ConfigureAwait(false);
    }
}
