namespace Rpg.Application.Party;

public sealed record PartyMemberDto(Guid CharacterId, Guid UserId, string Name, string Archetype, int Level, string AreaId, float Health, float MaxHealth, bool IsAlive, bool IsLeader);
public sealed record PartyDto(Guid PartyId, Guid LeaderCharacterId, string ChannelId, IReadOnlyList<PartyMemberDto> Members);
public sealed record PartyInviteDto(Guid InviteId, Guid PartyId, Guid FromCharacterId, string FromName, Guid ToCharacterId, string ChannelId, DateTimeOffset ExpiresAtUtc);
public sealed record PartyStateDto(PartyDto? Party, IReadOnlyList<PartyInviteDto> PendingInvites);
public sealed record PartyOperationResult<T>(
    bool Success,
    T? Value,
    int StatusCode,
    string ErrorMessage = "",
    string? ErrorKey = null,
    IReadOnlyList<Rpg.Application.Contracts.StatusToastArgDto>? ErrorArgs = null);
public sealed record PartyLeaveResult(PartyOperationResult<PartyDto?> Result, IReadOnlyList<Guid> AffectedUserIds);
