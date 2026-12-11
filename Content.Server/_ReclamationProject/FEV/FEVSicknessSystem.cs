// #Reclamation Project - FEV Sickness (from the Sickness strain).
using Content.Server._Misfits.Disease;
using Content.Server.Chat.Systems;
using Content.Shared._Misfits.Disease.Components;
using Content.Shared._ReclamationProject.FEV;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Drunk;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.FEV;

/// <summary>
/// The FEV Sickness (the disease itself, stutter and the antibiotics cure are in the disease prototype):
/// - coughing; a cough can infect people nearby who have nothing in their mask slot;
/// - slow and dizzy while moving, fine when standing still;
/// - a little poison damage and a sore body, but it stops before it can kill.
/// </summary>
public sealed class FEVSicknessSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly DiseaseSystem _disease = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedDrunkSystem _drunk = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public const float Interval = 1f;
    public const float CoughChance = 0.06f;
    public const float CoughRange = 2f;
    public const float SpreadChance = 0.3f;
    public const float PoisonChance = 0.2f;
    public const float PoisonPerHit = 1f;
    /// <summary>The sickness stops hurting once someone has this much damage in total.</summary>
    public const float DamageCap = 40f;
    public const float MovingSpeed = 0.1f;

    private float _accumulator;
    private readonly HashSet<Entity<HumanoidAppearanceComponent>> _nearby = new();

    public bool IsSick(EntityUid uid)
        => TryComp<DiseaseCarrierComponent>(uid, out var carrier) && carrier.Diseases.ContainsKey(FEVStrainSystem.Sickness);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _accumulator += frameTime;
        if (_accumulator < Interval)
            return;
        _accumulator = 0f;

        // Slowed people who are no longer sick get their speed back.
        var slowed = EntityQueryEnumerator<FEVSicknessSlowComponent>();
        while (slowed.MoveNext(out var uid, out _))
        {
            if (!IsSick(uid))
                RemCompDeferred<FEVSicknessSlowComponent>(uid);
        }

        var query = EntityQueryEnumerator<DiseaseCarrierComponent>();
        while (query.MoveNext(out var uid, out var carrier))
        {
            if (!carrier.Diseases.ContainsKey(FEVStrainSystem.Sickness) || _mobState.IsDead(uid))
                continue;

            Tick(uid);
        }
    }

    private void Tick(EntityUid uid)
    {
        var moving = TryComp<PhysicsComponent>(uid, out var physics) && physics.LinearVelocity.Length() > MovingSpeed;
        if (moving)
        {
            EnsureComp<FEVSicknessSlowComponent>(uid);
            _drunk.TryApplyDrunkenness(uid, 2f, applySlur: false);
        }
        else
        {
            RemCompDeferred<FEVSicknessSlowComponent>(uid);
        }

        if (_random.Prob(PoisonChance)
            && TryComp<DamageableComponent>(uid, out var damageable)
            && damageable.TotalDamage.Float() < DamageCap)
        {
            _damage.TryChangeDamage(uid, new DamageSpecifier(_proto.Index<DamageTypePrototype>("Poison"), PoisonPerHit),
                ignoreResistances: true, interruptsDoAfters: false);
            if (_random.Prob(0.3f))
                _popup.PopupEntity(Loc.GetString("fev-sickness-ache"), uid, uid, PopupType.SmallCaution);
        }

        if (_random.Prob(CoughChance))
            Cough(uid);
    }

    public void Cough(EntityUid uid)
    {
        _chat.TryEmoteWithChat(uid, "Cough", ignoreActionBlocker: true, forceEmote: true);

        _nearby.Clear();
        _lookup.GetEntitiesInRange(Transform(uid).Coordinates, CoughRange, _nearby);
        foreach (var target in _nearby)
        {
            if (target.Owner == uid || _mobState.IsDead(target) || IsSick(target))
                continue;
            if (_inventory.TryGetSlotEntity(target, "mask", out _))
                continue; // any mask blocks it
            if (TryComp<DiseaseCarrierComponent>(target, out var carrier) && carrier.PastDiseases.Contains(FEVStrainSystem.Sickness))
                continue; // cured before = immune
            if (!_random.Prob(SpreadChance))
                continue;

            _disease.AddDisease(target, FEVStrainSystem.Sickness);
        }
    }
}
