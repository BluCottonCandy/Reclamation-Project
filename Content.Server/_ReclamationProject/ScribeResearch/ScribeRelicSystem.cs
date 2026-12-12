using Content.Server.Beam;
using Content.Server.Xenoarchaeology.Equipment.Components;
using Content.Server.Xenoarchaeology.Equipment.Systems;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids;
using Content.Shared.Fluids.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Placeable;
using Content.Shared.Inventory;
using Content.Shared.Xenoarchaeology.Equipment;
using Content.Shared.Examine;
using Content.Shared.Inventory.Events;
using Content.Shared.Electrocution;
using Content.Server.Xenoarchaeology.XenoArtifacts;
using Robust.Shared.Spawners;
using Content.Server.Electrocution;
using Content.Server.Xenoarchaeology.XenoArtifacts.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.ScribeResearch;

public sealed class ScribeRelicSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly BeamSystem _beam = default!;
    [Dependency] private readonly ArtifactSystem _artifacts = default!;
    [Dependency] private readonly SharedToolSystem _tools = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly ElectrocutionSystem _electrocution = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly ReactiveSystem _reactive = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly SoundSpecifier Crackle = new SoundPathSpecifier("/Audio/Effects/sparks4.ogg");

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeHandlingGlovesComponent, GotEquippedEvent>((_, _, ev) =>
        {
            if (ev.SlotFlags == SlotFlags.GLOVES)
                EnsureComp<ScribeRelicProtectionComponent>(ev.Equipee);
        });
        SubscribeLocalEvent<ScribeHandlingGlovesComponent, GotUnequippedEvent>((_, _, ev) =>
        {
            if (ev.SlotFlags == SlotFlags.GLOVES)
                RemComp<ScribeRelicProtectionComponent>(ev.Equipee);
        });
        SubscribeLocalEvent<ScribeRelicProtectionComponent, BeforeDamageChangedEvent>(OnRelicDamage);
        SubscribeLocalEvent<ScribeRelicProtectionComponent, ElectrocutionAttemptEvent>((_, _, ev) =>
        {
            if (HasComp<ArtifactComponent>(ev.SourceUid))
                ev.Cancel();
        });
        SubscribeLocalEvent<ScribeRelicComponent, ComponentStartup>((uid, _, _) =>
        {
            if (TryComp<ArtifactComponent>(uid, out var artifact) && artifact.Contained)
                _appearance.SetData(uid, ScribeRelicVisuals.Contained, true);
        });
        SubscribeLocalEvent<ScribeRelicComponent, ExaminedEvent>((uid, _, ev) =>
        {
            if (Comp<ArtifactComponent>(uid).Contained)
                ev.PushText(Loc.GetString("bos-scribe-relic-inert"));
        });
        SubscribeLocalEvent<ContainerEmptiedOnTileEvent>(OnSpillOnTile);
        SubscribeLocalEvent<ScribeRelicComponent, InteractUsingEvent>((uid, _, args) => TryPourSample(uid, args));
        SubscribeLocalEvent<ArtifactAnalyzerComponent, InteractUsingEvent>((uid, pad, args) =>
        {
            if (!pad.RequiresDeployment || !Transform(uid).Anchored || !TryComp<ItemPlacerComponent>(uid, out var placer))
                return;
            foreach (var relic in placer.PlacedEntities)
            {
                if (HasComp<ScribeRelicComponent>(relic))
                {
                    TryPourSample(relic, args);
                    break;
                }
            }
        });
        SubscribeLocalEvent<ScribeRelicComponent, GotEquippedHandEvent>(OnPickup);
        SubscribeLocalEvent<ScribePryTriggerComponent, InteractUsingEvent>(OnPry);
        SubscribeLocalEvent<ScribeRadioactiveArtifactComponent, ArtifactActivatedEvent>(OnRadioactive);
        SubscribeLocalEvent<ScribeArcArtifactComponent, ArtifactActivatedEvent>(OnDischarge);
    }

    private void TryPourSample(EntityUid relic, InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<ReactiveComponent>(relic) || Comp<ArtifactComponent>(relic).Contained ||
            _openable.IsClosed(args.Used) || !TryComp<SpillableComponent>(args.Used, out var container) ||
            !_solutions.TryGetSolution(args.Used, container.SolutionName, out var source, out var contents) || contents.Volume == 0)
            return;

        var amount = TryComp<SolutionTransferComponent>(args.Used, out var transfer) ? transfer.TransferAmount : 5;
        var sample = _solutions.SplitSolution(source.Value, FixedPoint2.Min(amount, contents.Volume));
        args.Handled = true;
        var volume = sample.Volume;
        _reactive.DoEntityReaction(relic, sample, ReactionMethod.Touch);
        _popup.PopupEntity(Loc.GetString("bos-relic-sample-poured", ("amount", volume), ("relic", relic)), relic, args.User);
    }

    private void OnSpillOnTile(ref ContainerEmptiedOnTileEvent args)
    {
        var xform = Transform(args.Container);
        var tile = _transform.GetGridOrMapTilePosition(args.Container, xform);
        foreach (var relic in _lookup.GetEntitiesInRange<ScribeRelicComponent>(xform.Coordinates, 1.5f, LookupFlags.Uncontained))
        {
            var target = Transform(relic);
            if (target.GridUid != xform.GridUid || _transform.GetGridOrMapTilePosition(relic, target) != tile ||
                !TryComp<ArtifactComponent>(relic, out var artifact) || artifact.Contained || !HasComp<ReactiveComponent>(relic))
                continue;

            var dose = args.Liquid.SplitSolution(FixedPoint2.Min(5, args.Liquid.Volume));
            _reactive.DoEntityReaction(relic, dose, ReactionMethod.Touch);
            if (args.Liquid.Volume == 0)
                break;
        }
    }

    private void OnPry(EntityUid uid, ScribePryTriggerComponent component, InteractUsingEvent args)
    {
        if (!args.Handled && _tools.HasQuality(args.Used, "Prying"))
            args.Handled = _artifacts.TryActivateArtifact(uid, args.User);
    }

    private void OnRelicDamage(Entity<ScribeRelicProtectionComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if ((!HasComp<ArtifactComponent>(args.DamageSource) && !HasComp<ArtifactComponent>(args.Origin)) ||
            !args.Damage.DamageDict.TryGetValue("Shock", out var shock) || shock <= 0)
            return;

        // EMP hits on synthetic bodies bypass ordinary electrical resistance.
        args.Damage = new DamageSpecifier(args.Damage);
        args.Damage.DamageDict.Remove("Shock");
        if (args.Damage.Empty)
            args.Cancelled = true;
    }

    private void OnPickup(EntityUid uid, ScribeRelicComponent component, GotEquippedHandEvent args)
    {
        if (Comp<ArtifactComponent>(uid).Contained)
            return;

        _audio.PlayPvs(Crackle, args.User);
        if (HasComp<ScribeRelicProtectionComponent>(args.User))
        {
            _popup.PopupEntity(Loc.GetString("bos-scribe-grounded"), args.User, args.User);
            return;
        }

        var burns = _random.Prob(0.5f);
        var type = _prototypes.Index<DamageTypePrototype>(burns ? "Heat" : "Shock");
        _damage.TryChangeDamage(args.User, new DamageSpecifier(type, burns ? 5 : 50), ignoreResistances: true, origin: uid);
        _popup.PopupEntity(Loc.GetString(burns ? "bos-scribe-burn" : "bos-scribe-shock"), args.User, args.User);
    }

    public void Contain(EntityUid uid, ArtifactComponent artifact, ScribeRelicComponent relic)
    {
        _artifacts.MarkContained(artifact);
        if (TryComp<ActiveScannedArtifactComponent>(uid, out var scan))
            EntityManager.System<ArtifactAnalyzerSystem>().CancelScan(uid, scan);

        if (relic.RadiationEmitter is {} emitter)
        {
            // A bunker snapshot may be serialized before the next deletion queue flush.
            if (Exists(emitter))
                Del(emitter);
            relic.RadiationEmitter = null;
        }
        _appearance.SetData(uid, ScribeRelicVisuals.Contained, true);
    }

    private void OnRadioactive(EntityUid uid, ScribeRadioactiveArtifactComponent component, ArtifactActivatedEvent args)
    {
        var relic = Comp<ScribeRelicComponent>(uid);
        if (TryComp<TimedDespawnComponent>(relic.RadiationEmitter, out var active))
            active.Lifetime = component.Duration;
        else if (TrySpawnInContainer("BoSScribeRelicRadiation", uid, "relic-radiation", out var emitter))
        {
            relic.RadiationEmitter = emitter;
            Comp<TimedDespawnComponent>(emitter.Value).Lifetime = component.Duration;
        }

        _popup.PopupEntity(Loc.GetString("bos-scribe-radiates"), uid);
    }

    private void OnDischarge(EntityUid uid, ScribeArcArtifactComponent component, ArtifactActivatedEvent args)
    {
        const float range = 3;
        _audio.PlayPvs(Crackle, uid);
        foreach (var target in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(uid).Coordinates, range))
        {
            if (!_interaction.InRangeUnobstructed(uid, target.Owner, range))
                continue;

            _beam.TryCreateBeam(uid, target.Owner, "MagicLightningBeam");
            _electrocution.TryDoElectrocution(target.Owner, uid, 8, TimeSpan.FromSeconds(1), refresh: false);
        }
    }
}
