using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Electrocution;
using Content.Server.Popups;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Cryptids;

[RegisterComponent]
public sealed partial class HunterElixirComponent : Component { }

[RegisterComponent]
public sealed partial class HunterElixirCourseComponent : Component
{
    public bool Healing;
    public int Pulses;
    public float Elapsed;
}

public sealed class HunterElixirSystem : EntitySystem
{
    [Dependency] private SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private ElectrocutionSystem _shock = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HunterElixirComponent, UseInHandEvent>(OnUse);
    }

    private void OnUse(EntityUid uid, HunterElixirComponent component, UseInHandEvent args)
    {
        var user = args.User;
        if (args.Handled || TerminatingOrDeleted(uid) || !_hands.IsHolding(user, uid)
            || !TryComp<HumanoidAppearanceComponent>(user, out var body) || _mobs.IsDead(user))
            return;

        args.Handled = true;
        if (HasComp<HunterElixirCourseComponent>(user))
        {
            _popup.PopupEntity(Loc.GetString("hunter-elixir-busy"), user, user);
            return;
        }

        QueueDel(uid);
        Begin(user, body.Species == "Hunter", _random.Next(100));
    }

    private bool TryKillShapeshifter(EntityUid user)
    {
        // Both job and random Shapeshifters retain this component through disguises.
        if (TryComp<SkinWalkerPredatorComponent>(user, out var predator))
        {
            _popup.PopupEntity(Loc.GetString("hunter-elixir-fatal"), user, user);
            predator.ElixirDeath = true;
            try
            {
                _mobs.ChangeMobState(user, MobState.Dead);
            }
            finally
            {
                predator.ElixirDeath = false;
            }
            return true;
        }

        return false;
    }

    internal void Begin(EntityUid user, bool hunter, int roll)
    {
        if (TryKillShapeshifter(user))
            return;

        if (!hunter && roll < 5)
        {
            _popup.PopupEntity(Loc.GetString("hunter-elixir-fatal"), user, user);
            _mobs.ChangeMobState(user, MobState.Dead);
            return;
        }

        var course = AddComp<HunterElixirCourseComponent>(user);
        course.Healing = hunter;
        _popup.PopupEntity(Loc.GetString(hunter ? "hunter-elixir-healing" : "hunter-elixir-start"), user, user);
        Pulse(user, course);
    }

    private void Pulse(EntityUid user, HunterElixirCourseComponent course)
    {
        course.Pulses++;
        if (!course.Healing)
        {
            var duration = TimeSpan.FromSeconds(2);
            _shock.TryShockWithoutDamage(user, duration);
            _jitter.DoJitter(user, duration, true, 80f, 8f, true);
            return;
        }

        // Match Omnizine's four healing groups without introducing a reactive solution.
        var healing = new DamageSpecifier();
        foreach (var group in new[] { "Burn", "Toxin", "Airloss", "Brute" })
            healing += new DamageSpecifier(_prototypes.Index<DamageGroupPrototype>(group), -3);
        _damage.TryChangeDamage(user, healing, ignoreResistances: true, interruptsDoAfters: false, canSever: false);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<HunterElixirCourseComponent>();
        while (query.MoveNext(out var uid, out var course))
        {
            if (_mobs.IsDead(uid) || !HasComp<HumanoidAppearanceComponent>(uid))
            {
                RemCompDeferred<HunterElixirCourseComponent>(uid);
                continue;
            }

            // A role can be assigned during the 20-second conversion.
            if (TryKillShapeshifter(uid))
            {
                RemCompDeferred<HunterElixirCourseComponent>(uid);
                continue;
            }

            course.Elapsed += frameTime;
            if (course.Pulses < 10 && course.Elapsed >= course.Pulses * 2)
                Pulse(uid, course);
            if (course.Elapsed < 20)
                continue;

            if (!course.Healing)
            {
                _appearance.SetSpecies(uid, "Hunter");
                EntityManager.System<Content.Server.Language.LanguageSystem>().UpdateEntityLanguages(uid);
                _popup.PopupEntity(Loc.GetString("hunter-elixir-complete"), uid, uid);
            }
            RemCompDeferred<HunterElixirCourseComponent>(uid);
        }
    }
}
