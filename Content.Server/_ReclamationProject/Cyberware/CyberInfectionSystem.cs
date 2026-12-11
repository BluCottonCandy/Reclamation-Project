// #Reclamation Project - augments: infection from fitting an augment by hand.
using Content.Server.Body.Components;
using Content.Server.Chemistry.Containers.EntitySystems;
using Content.Server.Popups;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Popups;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberInfectionSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SolutionContainerSystem _solution = default!;

    /// <summary>The cure.</summary>
    public const string Antibiotics = "MisfitsAntibiotics";

    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    public override void Initialize()
    {
        base.Initialize();
        // #Reclamation Project - admin rejuvenate clears an augment infection too.
        SubscribeLocalEvent<CyberInfectionComponent, Content.Shared.Rejuvenate.RejuvenateEvent>((uid, _, _) => RemCompDeferred<CyberInfectionComponent>(uid));
    }

    public void Infect(EntityUid body)
    {
        var comp = EnsureComp<CyberInfectionComponent>(body);
        comp.EndTime = _timing.CurTime + Duration;
        comp.NextTick = _timing.CurTime + Interval;
        _popup.PopupEntity(Loc.GetString("cyber-infection-start"), body, body, PopupType.MediumCaution);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CyberInfectionComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now < comp.NextTick)
                continue;

            comp.NextTick = now + Interval;
            if (now >= comp.EndTime || HasAntibiotics(uid))
            {
                RemCompDeferred<CyberInfectionComponent>(uid);
                _popup.PopupEntity(Loc.GetString("cyber-infection-end"), uid, uid);
                continue;
            }

            var damage = new DamageSpecifier(_proto.Index<DamageTypePrototype>("Poison"), 1);
            _damage.TryChangeDamage(uid, damage, true, false);
            _popup.PopupEntity(Loc.GetString("cyber-infection-tick"), uid, uid, PopupType.SmallCaution);
        }
    }

    private bool HasAntibiotics(EntityUid uid)
    {
        if (!TryComp<BloodstreamComponent>(uid, out var blood)
            || !_solution.TryGetSolution(uid, blood.ChemicalSolutionName, out _, out var chem))
            return false;

        return chem.GetTotalPrototypeQuantity(Antibiotics) > 0;
    }
}
