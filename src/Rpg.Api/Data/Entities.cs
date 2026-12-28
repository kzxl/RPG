using System.ComponentModel.DataAnnotations;

namespace Rpg.Api.Data;

public sealed class UserEntity
{
    public Guid Id { get; set; }
    [MaxLength(32)]
    public string Username { get; set; } = string.Empty;
    [MaxLength(32)]
    public string NormalizedUsername { get; set; } = string.Empty;
    [MaxLength(160)]
    public string Email { get; set; } = string.Empty;
    [MaxLength(160)]
    public string NormalizedEmail { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    [MaxLength(24)]
    public string Role { get; set; } = "Player";
    public DateTime CreatedAtUtc { get; set; }

    public List<CharacterEntity> Characters { get; set; } = [];
    public List<RefreshTokenEntity> RefreshTokens { get; set; } = [];
}

public sealed class RefreshTokenEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserEntity User { get; set; } = null!;
    [MaxLength(128)]
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CharacterEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserEntity User { get; set; } = null!;
    [MaxLength(32)]
    public string Name { get; set; } = string.Empty;
    [MaxLength(32)]
    public string NormalizedName { get; set; } = string.Empty;
    [MaxLength(24)]
    public string Archetype { get; set; } = "ASSASSIN";
    public int Level { get; set; } = 1;
    [MaxLength(24)]
    public string CurrentAreaId { get; set; } = "AR01";
    [MaxLength(32)]
    public string LastChannelId { get; set; } = "ch-01";
    public int BossKillsCount { get; set; }
    public int HighestEndgameTier { get; set; } = 1;
    public int HighestSpireFloor { get; set; }
    public string SavePayloadJson { get; set; } = "{}";
    [ConcurrencyCheck]
    public int RowVersion { get; set; } = 1;
    public double PlaytimeSeconds { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class AccountStashItemEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    [MaxLength(32)] public string BaseItemId { get; set; } = string.Empty;
    [MaxLength(32)] public string? UniqueId { get; set; }
    [MaxLength(120)] public string DisplayName { get; set; } = string.Empty;
    [MaxLength(32)] public string Slot { get; set; } = string.Empty;
    [MaxLength(24)] public string Rarity { get; set; } = "Common";
    public int ItemLevel { get; set; } = 1;
    public string SavedItemJson { get; set; } = "{}";
    public DateTime StoredAtUtc { get; set; }
}

public sealed class MarketListingEntity
{
    public Guid Id { get; set; }
    public Guid SellerUserId { get; set; }
    [MaxLength(32)] public string SellerCharacterName { get; set; } = string.Empty;
    [MaxLength(32)] public string BaseItemId { get; set; } = string.Empty;
    [MaxLength(32)] public string? UniqueId { get; set; }
    [MaxLength(120)] public string DisplayName { get; set; } = string.Empty;
    [MaxLength(32)] public string Slot { get; set; } = string.Empty;
    [MaxLength(24)] public string Rarity { get; set; } = "Common";
    public int ItemLevel { get; set; } = 1;
    public string SavedItemJson { get; set; } = "{}";
    [MaxLength(32)] public string PriceOrbType { get; set; } = "Chaos";
    public int PriceAmount { get; set; }
    [MaxLength(24)] public string Status { get; set; } = "Active";
    public Guid? BuyerUserId { get; set; }
    [MaxLength(64)] public string? StackMaterialId { get; set; }
    public int StackQuantity { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? SoldAtUtc { get; set; }
}

public sealed class CommissionOrderEntity
{
    public Guid Id { get; set; }
    public Guid PosterUserId { get; set; }
    [MaxLength(32)] public string PosterCharacterName { get; set; } = string.Empty;
    [MaxLength(16)] public string TownAreaId { get; set; } = "AR04";
    [MaxLength(64)] public string MaterialId { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public long EscrowDustAmount { get; set; }
    [MaxLength(24)] public string Status { get; set; } = "Open";
    public Guid? FulfillerUserId { get; set; }
    [MaxLength(32)] public string? FulfillerCharacterName { get; set; }
    public bool DeliveryClaimed { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

public sealed class PendingCurrencyPayoutEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    [MaxLength(32)] public string OrbType { get; set; } = "Chaos";
    public int Amount { get; set; }
    [MaxLength(160)] public string SourceDescription { get; set; } = string.Empty;
    public DateTime? ClaimedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
