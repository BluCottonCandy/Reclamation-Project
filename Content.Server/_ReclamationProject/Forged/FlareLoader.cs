using Content.Server.Light.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Forged;

/// <summary>#Reclamation Project - on a gun: also takes the flares you hold in your hand (user, 2026-12-27).</summary>
[RegisterComponent]
public sealed partial class FlareLoaderComponent : Component
{
    [DataField] public string Slot = "gun_chamber";
    /// <summary>Only plain flares: the ones that call in a strike keep their own job.</summary>
    [DataField] public List<EntProtoId> Flares = new() { "Flare", "N14Flare", "CryptidTrailFlare" };
    /// <summary>What a loaded flare turns into.</summary>
    [DataField] public EntProtoId Round = "ForgedPackedFlare";
}

public sealed class FlareLoaderSystem : EntitySystem
{
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
        => SubscribeLocalEvent<FlareLoaderComponent, InteractUsingEvent>(OnUsing, before: new[] { typeof(ItemSlotsSystem) });

    private void OnUsing(Entity<FlareLoaderComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || MetaData(args.Used).EntityPrototype?.ID is not { } id || !ent.Comp.Flares.Contains(id))
            return;

        args.Handled = true;
        if (TryLoad(ent, args.Used, args.User) is { } problem)
            _popup.PopupEntity(Loc.GetString(problem), ent, args.User);
    }

    /// <summary>Loads the flare. Null when it worked, otherwise what to tell them.</summary>
    public string? TryLoad(Entity<FlareLoaderComponent> ent, EntityUid flare, EntityUid user)
    {
        if (!TryComp<ExpendableLightComponent>(flare, out var light) || light.CurrentState != ExpendableLightState.BrandNew)
            return "flare-loader-used";
        if (!_slots.TryGetSlot(ent, ent.Comp.Slot, out var slot) || slot.HasItem)
            return "flare-loader-full";
        if (slot.Locked)
            return "flare-loader-closed";

        var round = Spawn(ent.Comp.Round, Transform(ent).Coordinates);
        if (!_slots.TryInsert(ent, slot, round, user))
        {
            Del(round);
            return "flare-loader-closed";
        }

        Del(flare);
        return null;
    }
}
