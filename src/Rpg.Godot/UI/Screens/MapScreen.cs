using Godot;
using Rpg.Core.Common;
using Rpg.Godot.Adapters;
using Rpg.Godot.UI.Common;

namespace Rpg.Godot.UI.Screens;

public partial class MapScreen : UiScreenBase
{
    public override string ScreenId => "Map";
    public event Action? CloseRequested;

    private VBoxContainer _routeBox = null!;
    private VBoxContainer _tierBox = null!;
    private VBoxContainer _modsBox = null!;
    private VBoxContainer _loreBox = null!;
    private int _selectedTier = 1;

    protected override void BuildScreenUi()
    {
        var bg = new ColorRect { Color = UiDesignTokens.SurfaceCanvas };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var body = new Control { Name = "Body" };
        body.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(body);

        // Waygate & Resonance Route (`X=48..688`)
        var routePanel = new PanelContainer { Name = "AreaRoutePanel", Position = new Vector2(48, 96), Size = new Vector2(640, 900) };
        routePanel.AddThemeStyleboxOverride("panel", UiDesignTokens.CreateOrnatePanelStyle(UiDesignTokens.SurfacePanel, UiDesignTokens.BorderGold, 10));
        body.AddChild(routePanel);
        _routeBox = new VBoxContainer();
        _routeBox.AddThemeConstantOverride("separation", 8);
        routePanel.AddChild(_routeBox);

        // Resonance Dial Tier Controls (`X=708..1276, Y=96..532`)
        var tierPanel = new PanelContainer { Name = "EndgameTierPanel", Position = new Vector2(708, 96), Size = new Vector2(568, 436) };
        tierPanel.AddThemeStyleboxOverride("panel", UiDesignTokens.CreateOrnatePanelStyle(UiDesignTokens.SurfaceElevated, UiDesignTokens.BorderGold, 10));
        body.AddChild(tierPanel);
        _tierBox = new VBoxContainer();
        _tierBox.AddThemeConstantOverride("separation", 8);
        tierPanel.AddChild(_tierBox);

        // Inscribed Map Modifiers Tablet (`X=708..1276, Y=548..996`)
        var modsPanel = new PanelContainer { Name = "MapModifiersPanel", Position = new Vector2(708, 548), Size = new Vector2(568, 448) };
        modsPanel.AddThemeStyleboxOverride("panel", UiDesignTokens.CreateOrnatePanelStyle(UiDesignTokens.SurfacePanel, UiDesignTokens.BorderCrimson, 10));
        body.AddChild(modsPanel);
        _modsBox = new VBoxContainer();
        _modsBox.AddThemeConstantOverride("separation", 6);
        modsPanel.AddChild(_modsBox);

        // Inquisitor's Chronicle & Boss Lore (`X=1296..1872`)
        var lorePanel = new PanelContainer { Name = "CodexLorePanel", Position = new Vector2(1296, 96), Size = new Vector2(576, 900) };
        lorePanel.AddThemeStyleboxOverride("panel", UiDesignTokens.CreateOrnatePanelStyle(UiDesignTokens.SurfacePanel, UiDesignTokens.BorderGold, 10));
        body.AddChild(lorePanel);
        _loreBox = new VBoxContainer();
        _loreBox.AddThemeConstantOverride("separation", 6);
        lorePanel.AddChild(_loreBox);

        var closeBtn = new Button { Text = "Close [M / ESC]", Position = new Vector2(48, 36), Size = new Vector2(160, 42), FocusMode = FocusModeEnum.None };
        UiDesignTokens.ApplyBeveledButtonTheme(closeBtn, UiDesignTokens.BorderGold);
        closeBtn.Pressed += () => CloseRequested?.Invoke();
        AddChild(closeBtn);
    }

    protected override void OnSessionBound(GameSessionController session)
    {
        var world = session.WorldMap;

        foreach (var c in _routeBox.GetChildren()) c.QueueFree();
        AddHeader(_routeBox, Loc.Key("loc.ui.map.route_header"));

        var riftCanvas = new Control { CustomMinimumSize = new Vector2(616, 260) };
        string currentAreaId = world.CurrentArea?.Id ?? "AR01";
        riftCanvas.Draw += () => DrawWaygateWeb(riftCanvas, currentAreaId);
        _routeBox.AddChild(riftCanvas);

        foreach (var act in session.Catalog.Acts.Values.OrderBy(a => a.Order))
        {
            _routeBox.AddChild(new Label { Text = $"{act.Id}: {Loc.Key(act.TitleKey)} ({string.Join(" -> ", act.AreaIds)})", AutowrapMode = TextServer.AutowrapMode.Word });
        }
        _routeBox.AddChild(new Label { Text = $"Active Waypoint: {world.CurrentArea?.Id ?? "None"} (Lv.{world.EffectiveMonsterLevel})" });

        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(616, 496), SizeFlagsVertical = SizeFlags.ExpandFill };
        _routeBox.AddChild(scroll);
        var routeList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        routeList.AddThemeConstantOverride("separation", 5);
        scroll.AddChild(routeList);

        (string AreaId, string StageTag)[] routeEntries =
        [
            ("AR04", "Safe Hub"),
            ("AR01", "Prologue / Act I"),
            ("AR05", "Act I March"),
            ("AR06", "Act I Sanctuary Boss"),
            ("AR02", "Act II Crypt"),
            ("AR07", "Act II Ossuary Boss"),
            ("AR08", "Act III Approach"),
            ("AR03", "Act III Citadel Boss"),
            ("AR09", "Resonance Site I"),
            ("AR10", "Resonance Site II"),
            ("AR11", "Resonance Site III"),
            ("AR12", "Pinnacle Fen"),
            ("AR13", "Pinnacle Cistern"),
            ("AR14", "Pinnacle Shear")
        ];

        foreach (var (areaId, stageTag) in routeEntries)
        {
            if (!session.Catalog.Maps.TryGetValue(areaId, out var map))
            {
                continue;
            }

            bool unlocked = session.UnlockedWaypointIds.Contains(map.Id);
            bool cleared = world.ClearedAreaIds.Contains(map.Id);
            bool active = world.CurrentArea?.Id == map.Id;
            string statusTag = active ? "ACTIVE" : cleared ? "CLEARED" : unlocked ? "UNLOCKED" : "LOCKED";
            int travelTier = map.Id == "AR04" ? 1 : _selectedTier;
            var btn = new Button
            {
                Text = $"Waygate -> {map.Id}: {Loc.Key(map.Name)} [{stageTag} | Boss: {map.BossId ?? "None"}] [{statusTag}]",
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(592, 34),
                ClipText = true,
                Disabled = !unlocked,
                FocusMode = FocusModeEnum.None
            };
            UiDesignTokens.ApplyBeveledButtonTheme(btn, active ? UiDesignTokens.BeneficialTeal : unlocked ? UiDesignTokens.BorderGold : UiDesignTokens.BorderSubtle);
            btn.Pressed += () =>
            {
                session.TravelToWaypoint(map.Id, travelTier);
                OnSessionBound(session);
            };
            routeList.AddChild(btn);
        }

        foreach (var c in _tierBox.GetChildren()) c.QueueFree();
        AddHeader(_tierBox, $"{Loc.Key("loc.ui.map.tier_header")} (T{world.CurrentEndgameTier} / Max T{world.HighestTierUnlocked})");
        var tierRow = new HBoxContainer();
        tierRow.AddThemeConstantOverride("separation", 8);
        _tierBox.AddChild(tierRow);
        for (int t = 1; t <= 4; t++)
        {
            int tier = t;
            bool unlocked = tier <= world.HighestTierUnlocked;
            var tBtn = new Button
            {
                Text = $"Tier {tier}\nLv.{20 + (tier - 1) * 5}",
                CustomMinimumSize = new Vector2(126, 56),
                Disabled = !unlocked,
                FocusMode = FocusModeEnum.None
            };
            UiDesignTokens.ApplyBeveledButtonTheme(tBtn, tier == world.CurrentEndgameTier ? UiDesignTokens.TextAccentGold : UiDesignTokens.BorderSubtle);
            tBtn.Pressed += () =>
            {
                _selectedTier = tier;
                session.EnterArea("AR03", tier);
                OnSessionBound(session);
            };
            tierRow.AddChild(tBtn);
        }
        _tierBox.AddChild(new Label { Text = $"XP Scaling Multiplier: x{world.EndgameXpMultiplier:F2}" });
        _tierBox.AddChild(new Label { Text = $"Minimum Drop Item Level: iLvl {world.MinimumLootItemLevel}" });
        _tierBox.AddChild(new Label { Text = $"Active Environmental Hazards: {session.HazardSystem.Zones.Count}" });
        _tierBox.AddChild(new Label { Text = $"Live Monster Packs in Sector: {session.ActiveMonsters.Count}" });

        if (world.CurrentMapInstance is { } proc)
        {
            int shrinesOpen = proc.Interactives.Count(o => o.Kind == Core.World.MapInteractiveKind.DevotionShrine && !o.IsActivated);
            float kb = proc.EstimateMemoryBytes() / 1024f;
            var procLbl = new Label
            {
                Text = $"Procedural Instance: Seed 0x{proc.Seed:X8} | Layout: {proc.Layout}\nWalkable Tiles: {proc.CountWalkableTiles()} | Shrines Active: {shrinesOpen} | RAM: ~{kb:F1} KB",
                AutowrapMode = TextServer.AutowrapMode.Word
            };
            procLbl.AddThemeColorOverride("font_color", UiDesignTokens.BeneficialTeal.Lightened(0.2f));
            _tierBox.AddChild(procLbl);

            var rerollBtn = new Button
            {
                Text = $"Open New Procedural Instance ({currentAreaId}) [Resonance Dial]",
                CustomMinimumSize = new Vector2(540, 38),
                FocusMode = FocusModeEnum.None
            };
            UiDesignTokens.ApplyBeveledButtonTheme(rerollBtn, UiDesignTokens.BeneficialTeal);
            rerollBtn.Pressed += () =>
            {
                session.OpenNewMapInstance(currentAreaId, currentAreaId == "AR04" ? 1 : _selectedTier);
                OnSessionBound(session);
            };
            _tierBox.AddChild(rerollBtn);
        }

        foreach (var c in _modsBox.GetChildren()) c.QueueFree();
        AddHeader(_modsBox, $"{Loc.Key("loc.ui.map.affix_header")} ({world.ActiveMapModifiers.Count} / {RuntimeConfig.MaxMapModifiers})");
        if (world.ActiveMapModifiers.Count == 0)
        {
            _modsBox.AddChild(new Label { Text = "Zone free of Resonance modifiers." });
        }
        else
        {
            foreach (var mod in world.ActiveMapModifiers)
            {
                var pill = new PanelContainer();
                pill.AddThemeStyleboxOverride("panel", UiDesignTokens.CreatePanelStyle(UiDesignTokens.SurfaceCanvas, UiDesignTokens.BorderCrimson, 2, 6));
                var ml = new Label { Text = $"◆ {mod.Id}: {Loc.Key(mod.NameKey)} [{mod.Scope}] ({mod.Modifier.Type} {mod.Modifier.Value:+0.##;-0.##})", ClipText = true };
                ml.AddThemeColorOverride("font_color", UiDesignTokens.TelegraphDanger.Lightened(0.25f));
                pill.AddChild(ml);
                _modsBox.AddChild(pill);
            }
        }

        foreach (var c in _loreBox.GetChildren()) c.QueueFree();
        int unlockedCount = session.Catalog.LoreEntries.Values.Count(l => session.UnlockedLoreIds.Contains(l.Id));
        AddHeader(_loreBox, $"{Loc.Key("loc.ui.map.lore_header")} ({unlockedCount}/{session.Catalog.LoreEntries.Count} Unlocked)");
        foreach (var lore in session.Catalog.LoreEntries.Values.OrderBy(l => l.Id, StringComparer.Ordinal).Take(10))
        {
            bool unlocked = session.UnlockedLoreIds.Contains(lore.Id);
            string prefix = unlocked ? "[OPEN]" : "[LOCKED]";
            string line = unlocked
                ? $"{lore.Id} ({lore.Kind}): {Loc.Key(lore.Name)}"
                : $"{lore.Id} ({lore.Kind}): ??? (Unlock: {lore.UnlockEvent} {lore.UnlockRefId})";
            var lbl = new Label { Text = $"{prefix} {line}", AutowrapMode = TextServer.AutowrapMode.Word };
            lbl.AddThemeColorOverride("font_color", unlocked ? UiDesignTokens.TextPrimary : UiDesignTokens.TextMuted);
            _loreBox.AddChild(lbl);
        }
    }

    private static void DrawWaygateWeb(Control canvas, string currentAreaId)
    {
        var rect = new Rect2(Vector2.Zero, canvas.Size);
        canvas.DrawRect(rect, UiDesignTokens.DevotionSkyBg, true);
        canvas.DrawRect(rect, UiDesignTokens.BorderGold, false, 1.5f);
        UiDesignTokens.DrawCornerBrackets(canvas, rect, UiDesignTokens.BorderGold, 10f, 1.8f);

        var nodes = new Dictionary<string, (string Tag, Vector2 Pt)>
        {
            ["AR01"] = ("AR01", new Vector2(48, 66)),
            ["AR04"] = ("AR04", new Vector2(124, 124)),
            ["AR05"] = ("AR05", new Vector2(202, 66)),
            ["AR06"] = ("AR06 [B2]", new Vector2(280, 66)),
            ["AR02"] = ("AR02", new Vector2(356, 124)),
            ["AR07"] = ("AR07 [B3]", new Vector2(432, 66)),
            ["AR08"] = ("AR08", new Vector2(498, 124)),
            ["AR03"] = ("AR03 [B1]", new Vector2(566, 66)),
            ["AR09"] = ("AR09", new Vector2(166, 198)),
            ["AR10"] = ("AR10", new Vector2(244, 198)),
            ["AR11"] = ("AR11", new Vector2(322, 198)),
            ["AR12"] = ("AR12", new Vector2(400, 198)),
            ["AR13"] = ("AR13", new Vector2(478, 198)),
            ["AR14"] = ("AR14", new Vector2(556, 198))
        };

        (string A, string B, bool Dashed)[] edges =
        [
            ("AR01", "AR04", false), ("AR04", "AR05", false), ("AR05", "AR06", false),
            ("AR06", "AR02", false), ("AR02", "AR07", false), ("AR07", "AR08", false), ("AR08", "AR03", false),
            ("AR04", "AR02", true), ("AR04", "AR03", true), ("AR04", "AR09", true),
            ("AR09", "AR10", false), ("AR10", "AR11", false), ("AR11", "AR12", false),
            ("AR12", "AR13", false), ("AR13", "AR14", false), ("AR03", "AR12", true)
        ];

        foreach (var e in edges)
        {
            if (e.Dashed)
                canvas.DrawDashedLine(nodes[e.A].Pt, nodes[e.B].Pt, UiDesignTokens.BeneficialTeal with { A = 0.50f }, 1.4f, 5f);
            else
                canvas.DrawLine(nodes[e.A].Pt, nodes[e.B].Pt, UiDesignTokens.BorderGold, 2.0f);
        }

        var font = ThemeDB.FallbackFont;
        foreach (var kv in nodes)
        {
            bool active = kv.Key == currentAreaId;
            bool isBoss = kv.Key is "AR03" or "AR06" or "AR07" or "AR12" or "AR13" or "AR14";
            Color ring = active ? UiDesignTokens.BeneficialTeal : isBoss ? UiDesignTokens.TelegraphDanger : UiDesignTokens.BorderGold;
            canvas.DrawCircle(kv.Value.Pt, 14f, UiDesignTokens.SurfaceHeader);
            canvas.DrawArc(kv.Value.Pt, 14f, 0f, MathF.Tau, 20, ring, active ? 3.5f : 2.0f);
            if (active) canvas.DrawArc(kv.Value.Pt, 20f, 0f, MathF.Tau, 20, ring with { A = 0.45f }, 1.8f);
            if (font != null)
                canvas.DrawString(font, kv.Value.Pt + new Vector2(-28, 25), kv.Value.Tag, HorizontalAlignment.Center, 56, 10, active ? UiDesignTokens.InteractableGold : UiDesignTokens.TextPrimary);
        }
    }

    private static void AddHeader(VBoxContainer parent, string text)
    {
        var hdr = new PanelContainer();
        hdr.AddThemeStyleboxOverride("panel", UiDesignTokens.CreatePanelStyle(UiDesignTokens.SurfaceHeader, UiDesignTokens.BorderSubtle, 2, 6));
        var lbl = new Label { Text = text, ClipText = true };
        lbl.AddThemeColorOverride("font_color", UiDesignTokens.TextAccentGold);
        hdr.AddChild(lbl);
        parent.AddChild(hdr);
    }
}
