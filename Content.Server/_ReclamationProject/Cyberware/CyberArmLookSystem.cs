// #Reclamation Project - players pick how their arm guns look. It is saved for the character and comes back every round,
// even if the augment itself is lost.
using System.Text.Json;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Mind;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberArmLookSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private static readonly ResPath SavePath = new("/reclamation_arm_looks.json");

    public sealed class SavedLook
    {
        public string Look { get; set; } = string.Empty;
        public string? Metal { get; set; }
        public string? Light { get; set; }
    }

    private Dictionary<string, SavedLook> _saves = new();

    public override void Initialize()
    {
        base.Initialize();
        LoadFile();
        SubscribeLocalEvent<CyberPopOutComponent, OpenCyberArmLookEvent>(OnOpen);
        SubscribeLocalEvent<CyberBodyComponent, CyberArmLookSaveMessage>(OnSave);
    }

    /// <summary>Reads the saved looks again from disk.</summary>
    public void LoadFile()
    {
        _saves = new();
        try
        {
            if (_resources.UserData.Exists(SavePath))
                _saves = JsonSerializer.Deserialize<Dictionary<string, SavedLook>>(_resources.UserData.ReadAllText(SavePath)) ?? new();
        }
        catch (Exception e)
        {
            Log.Error($"Failed to load {SavePath}: {e}");
        }
    }

    /// <summary>The character, not the name they show: a disguise doesn't change your arm.</summary>
    private string? Key(EntityUid body, bool laser) =>
        _mind.TryGetMind(body, out _, out var mind) && (mind.OriginalOwnerUserId ?? mind.UserId) is { } user && mind.CharacterName is { } name
            ? $"{user}|{name}|{(laser ? "laser" : "rifle")}"
            : null;

    /// <summary>Puts this character's saved look on an arm gun, once.</summary>
    public void Load(EntityUid item, EntityUid body)
    {
        if (!TryComp<CyberArmLookComponent>(item, out var comp) || Key(body, comp.Laser) is not { } key || comp.LoadedFor == key)
            return;

        comp.LoadedFor = key;
        if (!_saves.TryGetValue(key, out var saved) || !_proto.HasIndex<CyberArmLookPrototype>(saved.Look))
            return;

        comp.Look = saved.Look;
        comp.Metal = saved.Metal is { } metal ? Color.FromHex(metal, Color.White) : null;
        comp.Light = saved.Light is { } light ? Color.FromHex(light, Color.White) : null;
        Dirty(item, comp);
    }

    /// <summary>The arm gun of an augment that is working in this body.</summary>
    private Entity<CyberArmLookComponent>? Item(EntityUid augment, EntityUid body)
    {
        if (!TryComp<CyberAugmentComponent>(augment, out var aug) || !aug.Active || aug.Body != body ||
            !TryComp<CyberPopOutComponent>(augment, out var popOut))
            return null;

        var item = EntityManager.System<CyberFeaturesSystem>().GetOrMake((augment, popOut));
        Load(item, body);
        return TryComp<CyberArmLookComponent>(item, out var look) ? (item, look) : null;
    }

    private void OnOpen(Entity<CyberPopOutComponent> ent, ref OpenCyberArmLookEvent args)
    {
        if (args.Handled || Item(ent, args.Performer) is not { } item)
            return;

        args.Handled = true;
        _ui.SetUi(args.Performer, CyberArmLookUiKey.Key, new InterfaceData("CyberArmLookBoundUserInterface", 0f, false));
        _ui.OpenUi(args.Performer, CyberArmLookUiKey.Key, args.Performer);
        _ui.SetUiState(args.Performer, CyberArmLookUiKey.Key,
            new CyberArmLookState(GetNetEntity(ent), item.Comp.Laser, item.Comp.Look, item.Comp.Metal, item.Comp.Light));
    }

    private void OnSave(Entity<CyberBodyComponent> ent, ref CyberArmLookSaveMessage args)
    {
        if (args.Actor == ent.Owner && TryGetEntity(args.Augment, out var augment) && Item(augment.Value, ent) is { } item)
            SetLook(item, ent, args.Look, args.Metal, args.Light);
    }

    public void SetLook(Entity<CyberArmLookComponent> item, EntityUid body, ProtoId<CyberArmLookPrototype> look, Color? metal, Color? light)
    {
        if (!_proto.HasIndex(look))
            return;

        item.Comp.Look = look;
        item.Comp.Metal = Clean(metal);
        item.Comp.Light = Clean(light);
        Dirty(item);

        if (Key(body, item.Comp.Laser) is not { } key)
        {
            _popup.PopupEntity(Loc.GetString("cyber-arm-look-changed"), body, body);
            return;
        }

        item.Comp.LoadedFor = key;
        _saves[key] = new SavedLook { Look = look, Metal = item.Comp.Metal?.ToHex(), Light = item.Comp.Light?.ToHex() };
        try
        {
            _resources.UserData.WriteAllText(SavePath, JsonSerializer.Serialize(_saves));
            _popup.PopupEntity(Loc.GetString("cyber-arm-look-saved"), body, body);
        }
        catch (Exception e)
        {
            Log.Error($"Failed to save {SavePath}: {e}");
            _popup.PopupEntity(Loc.GetString("cyber-arm-look-changed"), body, body);
        }
    }

    /// <summary>The colour comes from a client: no see-through or broken colours.</summary>
    private static Color? Clean(Color? colour)
    {
        if (colour is not { } c || !float.IsFinite(c.R) || !float.IsFinite(c.G) || !float.IsFinite(c.B))
            return null;

        return new Color(Math.Clamp(c.R, 0f, 1f), Math.Clamp(c.G, 0f, 1f), Math.Clamp(c.B, 0f, 1f));
    }
}
