using Content.Server.Beam;
using Content.Server.Electrocution;
using Content.Server.Xenoarchaeology.XenoArtifacts.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.ScribeResearch;

public sealed class ScribeRelicSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly BeamSystem _beam = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly ElectrocutionSystem _electrocution = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    private static readonly SoundSpecifier Crackle = new SoundPathSpecifier("/Audio/Effects/sparks4.ogg");

    public override void Initialize()
    {
        SubscribeLocalEvent<ScribeRelicComponent, GotEquippedHandEvent>(OnPickup);
        SubscribeLocalEvent<ScribeArcArtifactComponent, ArtifactActivatedEvent>(OnDischarge);
    }

    private void OnPickup(EntityUid uid, ScribeRelicComponent component, GotEquippedHandEvent args)
    {
        var burns = _random.Prob(0.5f);
        var type = _prototypes.Index<DamageTypePrototype>(burns ? "Heat" : "Shock");
        _damage.TryChangeDamage(args.User, new DamageSpecifier(type, 5), ignoreResistances: true, origin: uid);
        _audio.PlayPvs(Crackle, args.User);
        _popup.PopupEntity(Loc.GetString(burns ? "bos-scribe-burn" : "bos-scribe-shock"), args.User, args.User);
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
