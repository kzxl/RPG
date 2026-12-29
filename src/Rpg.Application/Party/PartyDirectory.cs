namespace Rpg.Application.Party;

public sealed class PartyDirectory
{
    private const int Capacity = 4;
    private static readonly TimeSpan InviteLifetime = TimeSpan.FromMinutes(5);
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Party> _parties = [];
    private readonly Dictionary<Guid, Guid> _characterParties = [];
    private readonly Dictionary<Guid, PartyInviteDto> _invites = [];
    private sealed class Party(Guid id, string channel, PartyMemberDto leader)
    { public Guid Id = id; public string Channel = channel; public PartyLootMode LootMode = PartyLootMode.FreeForAll; public List<PartyMemberDto> Members = [leader]; }

    private static PartyDto Snapshot(Party p) => new(p.Id, p.Members[0].CharacterId, p.Channel,
        p.Members.Select((m, i) => m with { IsLeader = i == 0 }).ToArray(), p.LootMode);
    public PartyStateDto GetStateForCharacter(Guid id) { lock (_gate) return new(GetPartyForCharacterCore(id), Pending(id)); }
    public PartyDto? GetPartyForCharacter(Guid id) { lock (_gate) return GetPartyForCharacterCore(id); }
    private PartyDto? GetPartyForCharacterCore(Guid id) => _characterParties.TryGetValue(id, out var pid) && _parties.TryGetValue(pid, out var p) ? Snapshot(p) : null;
    public PartyDto? GetPartyById(Guid id) { lock (_gate) return _parties.TryGetValue(id, out var p) ? Snapshot(p) : null; }
    public IReadOnlyList<PartyInviteDto> GetPendingInvites(Guid id) { lock (_gate) return Pending(id); }
    private PartyInviteDto[] Pending(Guid id) { Prune(); return _invites.Values.Where(i => i.ToCharacterId == id).ToArray(); }
    private void Prune() { var now = DateTimeOffset.UtcNow; foreach (var id in _invites.Where(kv => kv.Value.ExpiresAtUtc <= now).Select(kv => kv.Key).ToArray()) _invites.Remove(id); }
    public PartyOperationResult<PartyDto> CreateParty(PartyMemberDto leader, string channelId) { lock (_gate) { if (_characterParties.ContainsKey(leader.CharacterId)) return new(false, null, 409, "Already in a party.", "err.party.already_in_party"); var p = new Party(Guid.NewGuid(), channelId, leader with { IsLeader = true }); _parties[p.Id] = p; _characterParties[leader.CharacterId] = p.Id; return new(true, Snapshot(p), 200); } }
    public PartyOperationResult<PartyInviteDto> InvitePlayer(PartyMemberDto sender, Guid target, string channel) { lock (_gate) { Party p; if (!_characterParties.TryGetValue(sender.CharacterId, out var pid)) { var created = CreateParty(sender, channel); p = _parties[created.Value!.PartyId]; } else p = _parties[pid]; if (p.Members[0].CharacterId != sender.CharacterId) return new(false, null, 403, "Only the leader can invite.", "err.party.only_leader_invite"); if (p.Members.Count >= Capacity) return new(false, null, 409, "Party is full.", "err.party.full"); if (_characterParties.ContainsKey(target)) return new(false, null, 409, "Target is already in a party.", "err.party.target_already_in_party"); var invite = new PartyInviteDto(Guid.NewGuid(), p.Id, sender.CharacterId, sender.Name, target, p.Channel, DateTimeOffset.UtcNow + InviteLifetime); _invites[invite.InviteId] = invite; return new(true, invite, 200); } }
    public PartyOperationResult<PartyDto> AcceptInvite(Guid id, PartyMemberDto accepter) { lock (_gate) { Prune(); if (!_invites.TryGetValue(id, out var i) || i.ToCharacterId != accepter.CharacterId) return new(false, null, 404, "Invite not found or expired.", "err.party.invite_expired"); if (_characterParties.ContainsKey(accepter.CharacterId)) return new(false, null, 409, "Already in a party.", "err.party.already_in_party"); if (!_parties.TryGetValue(i.PartyId, out var p) || p.Members.Count >= Capacity) return new(false, null, 409, "Party is full or no longer exists.", "err.party.full_or_gone"); p.Members.Add(accepter with { IsLeader = false }); _characterParties[accepter.CharacterId] = p.Id; _invites.Remove(id); return new(true, Snapshot(p), 200); } }
    public PartyOperationResult<bool> DeclineInvite(Guid id, Guid characterId) { lock (_gate) { if (!_invites.TryGetValue(id, out var i) || i.ToCharacterId != characterId) return new(false, false, 404, "Invite not found.", "err.party.invite_not_found"); _invites.Remove(id); return new(true, true, 200); } }
    public PartyLeaveResult LeaveParty(Guid id) { lock (_gate) { if (!_characterParties.Remove(id, out var pid) || !_parties.TryGetValue(pid, out var p)) return new(new(false, null, 404, "Not in a party.", "err.party.not_in_party"), []); var affected = p.Members.Select(m => m.UserId).Distinct().ToArray(); p.Members.RemoveAll(m => m.CharacterId == id); if (p.Members.Count == 0) _parties.Remove(pid); return new(new(true, p.Members.Count == 0 ? null : Snapshot(p), 200), affected); } }
    public PartyOperationResult<PartyDto> KickMember(Guid leader, Guid target) { lock (_gate) { if (!_characterParties.TryGetValue(leader, out var pid) || !_parties.TryGetValue(pid, out var p) || p.Members[0].CharacterId != leader) return new(false, null, 403, "Only the leader can kick.", "err.party.only_leader_kick"); if (leader == target || !_characterParties.TryGetValue(target, out var targetPid) || targetPid != pid) return new(false, null, 404, "Target is not in the party.", "err.party.target_not_in_party"); _characterParties.Remove(target); p.Members.RemoveAll(m => m.CharacterId == target); return new(true, Snapshot(p), 200); } }
    public void UpdateMemberVitals(Guid id, string area, float health, float max, bool alive, int level) { lock (_gate) if (_characterParties.TryGetValue(id, out var pid) && _parties.TryGetValue(pid, out var p)) { int n = p.Members.FindIndex(m => m.CharacterId == id); if (n >= 0) p.Members[n] = p.Members[n] with { AreaId = area, Health = health, MaxHealth = max, IsAlive = alive, Level = level }; } }
    public void SetPartyChannel(Guid id, string channel) { lock (_gate) if (_parties.TryGetValue(id, out var p)) p.Channel = channel; }

    public PartyOperationResult<PartyDto> SetLootMode(Guid partyId, Guid leaderCharacterId, PartyLootMode mode)
    {
        lock (_gate)
        {
            if (!_parties.TryGetValue(partyId, out var p))
                return new(false, null, 404, "Party not found.", "err.party.not_found");
            if (p.Members[0].CharacterId != leaderCharacterId)
                return new(false, null, 403, "Only the leader can change loot mode.", "err.party.only_leader_loot_mode");
            p.LootMode = mode;
            return new(true, Snapshot(p), 200);
        }
    }
}
