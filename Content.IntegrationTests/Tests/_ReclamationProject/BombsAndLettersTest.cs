// #Reclamation Project - Forged fire shells and flare gun, the bigger bomb, its timer, the defusing steps, the gift box and letters (user, 2026-12-27).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._ReclamationProject.Bombs;
using Content.Server._ReclamationProject.Bombs;
using Content.Server._ReclamationProject.Forged;
using Content.Server._ReclamationProject.Letters;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Defusable.Components;
using Content.Server.Defusable.Systems;
using Content.Server.Explosion.Components;
using Content.Server.Instruments;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Storage.Components;
using Content.Server.Weapons.Ranged.Systems;
using Content.Server.Wires;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared._ReclamationProject.Letters;
using Content.Shared.Atmos;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.Explosion.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wires;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

[TestFixture]
public sealed class BombsAndLettersTest
{
    private static Entity<BombDefuseComponent> Arm(IEntityManager em, EntityUid bomb, EntityUid user, float delay = 600)
    {
        em.GetComponent<OnUseTimerTriggerComponent>(bomb).Delay = delay;
        em.System<DefusableSystem>().TryStartCountdown(bomb, user, em.GetComponent<DefusableComponent>(bomb));
        return (bomb, em.GetComponent<BombDefuseComponent>(bomb));
    }

    private static EntityUid Defuser(IEntityManager em, EntityCoordinates at)
    {
        var user = em.SpawnEntity("MobHuman", at);
        var hands = em.System<SharedHandsSystem>();
        Assert.That(hands.TryPickupAnyHand(user, em.SpawnEntity("Wirecutter", at)));
        Assert.That(hands.TryPickupAnyHand(user, em.SpawnEntity("Multitool", at)));
        return user;
    }

    private static void OpenPanel(IEntityManager em, EntityUid bomb)
        => em.System<WiresSystem>().TogglePanel(bomb, em.GetComponent<WiresPanelComponent>(bomb), true);

    private static int Right(BombDefuseComponent comp) => comp.Wires.FindIndex(w => w.Part == comp.Order[comp.CutCount]);

    /// <summary>The core wire the screen asks for now.</summary>
    private static int RightCore(BombDefuseComponent comp) => comp.CoreWires.FindIndex(w => w.Color == comp.CoreOrder[comp.CoreCut]);

    /// <summary>Every bomb shuffles its steps. Most tests want them in the plain order.</summary>
    private static void PlainOrder(BombDefuseSystem sys, Entity<BombDefuseComponent> bomb)
    {
        bomb.Comp.StepOrder = new List<int> { 1, 2, 3, BombDefuseComponent.CoreStep };
        bomb.Comp.StepIndex = 0;
        sys.StartStep(bomb, 1);
    }

    /// <summary>Takes one part out by the book. False when only the igniter is left.</summary>
    private static bool TakeNext(BombDefuseSystem sys, Entity<BombDefuseComponent> bomb, EntityUid user)
    {
        var comp = bomb.Comp;
        var battery = comp.Parts.Any(p => p is { Kind: BombLoose.Battery, Out: false });
        for (var i = 1; i < comp.Parts.Count; i++)
        {
            var part = comp.Parts[i];
            if (part.Out || BombGeometry.Covered(comp.Parts, i) || part.Wire != null && part.Wire != comp.SafeWire && battery
                || comp.TakeOrder.Any(o => o.Then == part.Kind && comp.Parts.Any(p => p.Kind == o.First && !p.Out)))
                continue;
            if (part.Wire != null)
                sys.TryCutLoose(bomb, i, user);
            sys.TryLift(bomb, i, user);
            Assert.That(part.Out, $"{part.Kind} comes out");
            return true;
        }

        return false;
    }

    private static void TakeApart(BombDefuseSystem sys, Entity<BombDefuseComponent> bomb, EntityUid user)
    {
        while (TakeNext(sys, bomb, user))
        {
        }

        Assert.That(bomb.Comp.Parts.Count(p => !p.Out), Is.EqualTo(1), "only the igniter is left");
        for (var i = 0; i < BombGeometry.SwitchCount; i++)
        {
            if (bomb.Comp.Switches[i] != bomb.Comp.SwitchAnswer[i])
                sys.TrySwitch(bomb, i);
        }

        sys.TryLift(bomb, 0, user);
    }

    /// <summary>A part that nothing covers and that still has its wire on: lifting it is always a mistake.</summary>
    private static int StillWired(BombDefuseComponent comp)
        => Enumerable.Range(1, comp.Parts.Count - 1).First(i => comp.Parts[i].Wire != null && !BombGeometry.Covered(comp.Parts, i));

    /// <summary>Skips the wait for the failsafe hatch, and the shortest time a step can take.</summary>
    private static void OpenHatch(BombDefuseComponent comp)
    {
        comp.LockedUntil = TimeSpan.Zero;
        comp.StepStart = TimeSpan.FromSeconds(-100);
    }

    [Test]
    public async Task BlastIsThirtyFiveTilesAcross()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var blast = em.System<ExplosionSystem>();
            float Across(string id)
            {
                var e = em.GetComponent<ExplosiveComponent>(em.SpawnEntity(id, map.GridCoords));
                return 2 * blast.IntensityToRadius(e.TotalIntensity, e.IntensitySlope, e.MaxIntensity);
            }

            Assert.That(Across("ReclamationFissionCharge"), Is.EqualTo(35f).Within(0.3f));
            Assert.That(Across("ReclamationFissionChargeTraining"), Is.LessThan(5f));
            Assert.That(Across("TrainingBomb"), Is.LessThan(5f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AllTheStepsAreNeeded()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var sys = em.System<BombDefuseSystem>();
        EntityUid user = default;
        Entity<BombDefuseComponent> bomb = default;
        DefusableComponent state = default;

        await pair.Server.WaitAssertion(() =>
        {
            foreach (var id in new[] { "ReclamationFissionCharge", "ReclamationFissionChargeTraining", "TrainingBomb" })
            {
                var other = em.SpawnEntity(id, map.GridCoords);
                Assert.That(em.HasComponent<BombDefuseComponent>(other), id);
                Assert.That(em.HasComponent<WiresComponent>(other), Is.False, $"{id}: the old wires could skip the steps");
                em.DeleteEntity(other);
            }

            user = Defuser(em, map.GridCoords);
            bomb = Arm(em, em.SpawnEntity("ReclamationFissionCharge", map.GridCoords), user);
            state = em.GetComponent<DefusableComponent>(bomb);
            PlainOrder(sys, bomb);

            // A closed panel stops everything.
            sys.TryCut(bomb, Right(bomb.Comp), user);
            Assert.That(bomb.Comp.CutCount, Is.Zero);
            OpenPanel(em, bomb);

            // Later steps don't count before their turn.
            sys.TryCode(bomb, new[] { 1, 2, 3, 4 }, user);
            sys.TryLift(bomb, 0, user);
            Assert.That(bomb.Comp.Step, Is.EqualTo(1));
            Assert.That(state.Activated);

            // Bare hands can't cut.
            sys.TryCut(bomb, Right(bomb.Comp), em.SpawnEntity("MobHuman", map.GridCoords));
            Assert.That(bomb.Comp.CutCount, Is.Zero);

            for (var i = 0; i < BombGeometry.WireCuts; i++)
                sys.TryCut(bomb, Right(bomb.Comp), user);
            Assert.That(bomb.Comp.Step, Is.EqualTo(2));
            Assert.That(state.Activated, "wires alone aren't enough");

            sys.TryLift(bomb, 0, user);
            Assert.That(bomb.Comp.Step, Is.EqualTo(2));
            sys.TryCode(bomb, bomb.Comp.Code.ToArray(), user);
            Assert.That(bomb.Comp.Step, Is.EqualTo(3));
            Assert.That(state.Activated, "wires and code aren't enough");

            TakeApart(sys, bomb, user);
            Assert.That(bomb.Comp.Step, Is.EqualTo(BombDefuseComponent.CoreStep), "on to the next one");
            Assert.That(state.Activated, "the core is still in");
            sys.TryCutCore(bomb, RightCore(bomb.Comp), user);
            Assert.That(bomb.Comp.CoreCut, Is.Zero, "nobody has the core up that fast");
        });

        await pair.RunSeconds(1.5f);
        await pair.Server.WaitAssertion(() =>
        {
            sys.TryCutCore(bomb, RightCore(bomb.Comp), em.SpawnEntity("MobHuman", map.GridCoords));
            Assert.That(bomb.Comp.CoreCut, Is.Zero, "bare hands can't cut");
            for (var i = 0; i < BombGeometry.CoreCuts; i++)
            {
                Assert.That(state.Activated);
                sys.TryCutCore(bomb, RightCore(bomb.Comp), user);
            }

            Assert.That(state.Activated, Is.False);
            Assert.That(state.Usable, Is.False);
            Assert.That(em.HasComponent<ActiveTimerTriggerComponent>(bomb), Is.False);
            Assert.That(bomb.Comp.Mistakes, Is.Zero);
            em.DeleteEntity(bomb);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The panel comes off bolt by bolt, then the core. The bomb says it is defused, the clock stands still, and then
    /// the failsafe starts and the rest is still to do (user, 2026-12-28).
    /// </summary>
    [Test]
    public async Task ThePanelThenTheCoreThenItLies()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var sys = em.System<BombDefuseSystem>();
        EntityUid user = default;
        EntityUid driver = default;
        Entity<BombDefuseComponent> bomb = default;
        DefusableComponent state = default;
        ActiveTimerTriggerComponent timer = default;
        var left = 0f;
        await pair.Server.WaitAssertion(() =>
        {
            user = Defuser(em, map.GridCoords);
            driver = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(driver, em.SpawnEntity("Screwdriver", map.GridCoords)));
            bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            state = em.GetComponent<DefusableComponent>(bomb);
            timer = em.GetComponent<ActiveTimerTriggerComponent>(bomb);
            var panel = em.GetComponent<WiresPanelComponent>(bomb);
            Assert.That(bomb.Comp.Step, Is.EqualTo(BombDefuseComponent.PanelStep), "the panel comes first");
            Assert.That(em.System<WiresSystem>().TogglePanel(bomb, panel, true, driver), Is.False, "a screwdriver doesn't pop it in one go");

            sys.TryBolt(bomb, 0, em.SpawnEntity("MobHuman", map.GridCoords));
            Assert.That(bomb.Comp.Bolts[0], Is.False, "bare hands don't turn bolts");
            sys.TryBolt(bomb, 0, driver);
            Assert.That(bomb.Comp.Bolts[0]);
            sys.TryBolt(bomb, 1, driver);
            Assert.That(bomb.Comp.Bolts[1], Is.False, "one at a time");
            for (var i = 1; i < BombGeometry.BoltCount; i++)
            {
                Assert.That(panel.Open, Is.False);
                bomb.Comp.LastBolt = TimeSpan.FromSeconds(-100);
                sys.TryBolt(bomb, i, driver);
            }

            Assert.That(panel.Open, "the last bolt takes the panel off");
            Assert.That(bomb.Comp.Step, Is.EqualTo(BombDefuseComponent.CoreStep), "the core is next");
            OpenHatch(bomb.Comp);
            for (var i = 0; i < BombGeometry.CoreCuts; i++)
                sys.TryCutCore(bomb, RightCore(bomb.Comp), user);
            Assert.That(bomb.Comp.FakeUntil, Is.Not.Null, "it says it is defused");
            Assert.That(state.Activated, "and it is lying");
            left = timer.TimeRemaining;
        });

        await pair.RunSeconds(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(bomb.Comp.FakeUntil, Is.Not.Null);
            Assert.That(bomb.Comp.Kidding, Is.False);
        });
        await pair.RunSeconds(4);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(bomb.Comp.FakeUntil, Is.Not.Null);
            Assert.That(bomb.Comp.Kidding, "just kidding");
            Assert.That(timer.TimeRemaining, Is.EqualTo(left).Within(0.3f), "the clock stands still while it lies");
        });
        await pair.RunSeconds(1.5f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(bomb.Comp.FakeUntil, Is.Null);
            Assert.That(bomb.Comp.Step, Is.EqualTo(bomb.Comp.StepOrder[2]), "the rest is still to do");
            Assert.That(timer.TimeRemaining, Is.EqualTo(left).Within(1f), "ten seconds for free");
            Assert.That(bomb.Comp.LockedUntil, Is.GreaterThan(TimeSpan.Zero), "behind the failsafe hatch");
            Assert.That(bomb.Comp.Mistakes, Is.Zero, "and it isn't a mistake");
            Assert.That(state.Activated);
            left = timer.TimeRemaining;
        });
        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(timer.TimeRemaining, Is.LessThan(left - 1.5f), "the clock runs again");
            em.DeleteEntity(bomb);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MistakesCostTimeAndTheThirdExplodes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        Entity<BombDefuseComponent> bomb = default;
        await pair.Server.WaitAssertion(() =>
        {
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            PlainOrder(sys, bomb);
            var timer = em.GetComponent<ActiveTimerTriggerComponent>(bomb);

            sys.TryTest(bomb, 0, user);
            Assert.That(timer.TimeRemaining, Is.EqualTo(595).Within(0.1));
            Assert.That(bomb.Comp.Tested, Is.Zero);

            int Wrong() => bomb.Comp.Wires.FindIndex(w => w.Part == BombPart.Spare);
            sys.TryCut(bomb, Wrong(), user);
            Assert.That(bomb.Comp.Mistakes, Is.EqualTo(1));
            Assert.That(timer.TimeRemaining, Is.EqualTo(595 * 0.67).Within(0.5));
            Assert.That(bomb.Comp.Speed, Is.EqualTo(1.35f).Within(0.01f));

            // The failsafe hatch is shut: nothing can be cut until it opens (user, 2026-12-28).
            sys.TryCut(bomb, Right(bomb.Comp), user);
            Assert.That(bomb.Comp.CutCount, Is.Zero, "the hatch is in the way");
            OpenHatch(bomb.Comp);

            // The three mistakes cover all the steps, and nothing you spend comes back (user, 2026-12-27).
            for (var i = 0; i < BombGeometry.WireCuts; i++)
                sys.TryCut(bomb, Right(bomb.Comp), user);
            var code = bomb.Comp.Code.ToArray();
            var wrong = bomb.Comp.Code.Reverse().ToArray();
            for (var i = 0; i < bomb.Comp.CodeTries; i++)
                sys.TryCode(bomb, wrong, user);
            Assert.Multiple(() =>
            {
                Assert.That(bomb.Comp.Mistakes, Is.EqualTo(2), "the mistake from the wires is still counted");
                Assert.That(bomb.Comp.CodeUsed, Is.EqualTo(bomb.Comp.CodeTries), "the guesses are spent for good");
                Assert.That(bomb.Comp.Guesses, Has.Count.EqualTo(bomb.Comp.CodeTries), "and they stay on the screen");
                Assert.That(bomb.Comp.Code, Is.EqualTo(code), "the bomb does not hand out a fresh code");
                Assert.That(bomb.Comp.Step, Is.EqualTo(2));
            });
            OpenHatch(bomb.Comp);

            sys.TryCode(bomb, bomb.Comp.Code.ToArray(), user);
            sys.TryLift(bomb, StillWired(bomb.Comp), user);
            Assert.That(bomb.Comp.Mistakes, Is.EqualTo(3));

            // It says goodbye first, and nothing helps any more (user, 2026-12-28).
            var charge = em.GetComponent<FissionChargeComponent>(bomb);
            Assert.That(charge.Doomed && charge.Said, "the last mistake dooms it");
            Assert.That(timer.TimeRemaining, Is.LessThanOrEqualTo(charge.FarewellFrom));
            sys.TrySwitch(bomb, 0);
            Assert.That(bomb.Comp.Switches[0], Is.False);
            Assert.That(em.GetComponent<DefusableComponent>(bomb).Activated, "the hatch stays shut");
        });
        await pair.RunTicksSync(5);
        Assert.That(em.EntityExists(bomb), "it takes a moment to say it");
        await pair.RunSeconds(3);
        Assert.That(em.EntityExists(bomb), Is.False, "the third mistake sets it off");
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryPuzzleCanBeSolved()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            var bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            var firsts = new HashSet<int>();
            for (var round = 0; round < 40; round++)
            {
                sys.Reset(bomb);
                var comp = bomb.Comp;
                Assert.That(comp.StepOrder.Take(2), Is.EqualTo(new[] { BombDefuseComponent.PanelStep, BombDefuseComponent.CoreStep }), "the panel, then the core");
                Assert.That(comp.StepOrder.Skip(2), Is.EquivalentTo(new[] { 1, 2, 3 }));
                Assert.That(comp.Step, Is.EqualTo(comp.StepOrder[0]));
                firsts.Add(comp.StepOrder[2]);
                PlainOrder(sys, bomb);
                Assert.That(comp.Wires.Select(w => w.Part).Distinct().Count(), Is.EqualTo(BombGeometry.WireCount));
                Assert.That(comp.Wires.GroupBy(w => w.Color).Select(g => g.Count()), Is.EqualTo(new[] { 4, 4 }), "two colors, four of each");
                Assert.That(comp.Order.Distinct().Count(), Is.EqualTo(BombGeometry.WireCuts));
                Assert.That(comp.Order, Does.Not.Contain(BombPart.Spare));
                for (var c = 0; c < 5; c++)
                    Assert.That(comp.Wires.Select(w => w.Rows[c]).Distinct().Count(), Is.EqualTo(BombGeometry.WireCount), "wires never share a row");
                for (var i = 0; i < BombGeometry.WireCuts; i++)
                    sys.TryCut(bomb, Right(comp), user);
                Assert.That(comp.Code.Distinct().Count(), Is.EqualTo(4));
                sys.TryCode(bomb, comp.Code.ToArray(), user);
                Assert.That(comp.Step, Is.EqualTo(3));

                TakeApart(sys, bomb, user);
                Assert.That(comp.Step, Is.EqualTo(BombDefuseComponent.CoreStep));
                Assert.That(comp.Mistakes, Is.Zero);
            }

            Assert.That(firsts, Has.Count.EqualTo(3), "the rest comes in a different order every time");
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A mistake mixes up the wires that aren't cut yet and picks a new cutting order (user, 2026-12-28). Good cuts
    /// stay cut, and it can always still be solved.
    /// </summary>
    [Test]
    public async Task AMistakeMixesUpTheWiresAndTheOrder()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            var bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            var comp = bomb.Comp;
            for (var round = 0; round < 40; round++)
            {
                PlainOrder(sys, bomb);
                OpenHatch(comp);
                sys.TryCut(bomb, Right(comp), user);
                var cut = comp.Wires.FindIndex(w => w.Cut);
                var cutRows = comp.Wires[cut].Rows.ToArray();
                var parts = comp.Wires.Select(w => w.Part).ToList();
                var order = comp.Order.ToList();

                comp.Mistakes = 0;
                sys.TryCut(bomb, comp.Wires.FindIndex(w => w.Part == BombPart.Spare), user);
                Assert.Multiple(() =>
                {
                    Assert.That(comp.Mistakes, Is.EqualTo(1));
                    Assert.That(comp.CutCount, Is.EqualTo(1), "the good cut still counts");
                    Assert.That(comp.Wires[cut].Cut && comp.Wires.Count(w => w.Cut) == 1, "and stays cut");
                    Assert.That(comp.Wires[cut].Rows, Is.EqualTo(cutRows), "the cut wire stays where it was");
                    Assert.That(comp.Wires.Select(w => w.Part), Is.Not.EqualTo(parts), "the other wires go somewhere else");
                    Assert.That(comp.Wires.Select(w => w.Part), Is.EquivalentTo(parts), "every part still has one wire");
                    Assert.That(comp.Order, Is.Not.EqualTo(order), "the order is new");
                    Assert.That(comp.Order[0], Is.EqualTo(order[0]));
                    Assert.That(comp.Order.Distinct().Count(), Is.EqualTo(BombGeometry.WireCuts));
                    Assert.That(comp.Order, Does.Not.Contain(BombPart.Spare));
                    for (var c = 0; c < 5; c++)
                        Assert.That(comp.Wires.Select(w => w.Rows[c]).Distinct().Count(), Is.EqualTo(BombGeometry.WireCount), "wires never share a row");
                    for (var i = 0; i < BombGeometry.WireCount; i++)
                        Assert.That(comp.Wires[i].Rows[0], Is.EqualTo(i), "the numbers on the left stay put");
                });
                OpenHatch(comp);
                while (comp.Step == 1 && comp.Mistakes == 1)
                    sys.TryCut(bomb, Right(comp), user);
                Assert.That(comp.Step, Is.EqualTo(2), "it can still be solved");
                em.GetComponent<ActiveTimerTriggerComponent>(bomb).TimeRemaining = 600;
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Every good cut makes the wires that are left change places, and only the next one is named (user, 2026-12-28).</summary>
    [Test]
    public async Task AGoodCutMovesTheOtherWires()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var loc = pair.Server.ResolveDependency<ILocalizationManager>();
            string Name(BombPart part) => loc.GetString($"bomb-defuse-part-{part.ToString().ToLowerInvariant()}");
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            var bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            var comp = bomb.Comp;
            for (var round = 0; round < 40; round++)
            {
                PlainOrder(sys, bomb);
                Assert.That(comp.Message, Does.Contain(Name(comp.Order[0])).And.Not.Contain(Name(comp.Order[1])), "only the next one");
                for (var cuts = 1; cuts < BombGeometry.WireCuts; cuts++)
                {
                    var parts = comp.Wires.Select(w => w.Part).ToList();
                    sys.TryCut(bomb, Right(comp), user);
                    Assert.That(comp.CutCount, Is.EqualTo(cuts));
                    Assert.That(comp.Wires.Select(w => w.Part), Is.Not.EqualTo(parts), "they moved");
                    Assert.That(comp.Wires.Where(w => w.Cut).Select(w => w.Part), Is.EquivalentTo(comp.Order.Take(cuts)), "the cut ones didn't");
                    Assert.That(comp.Message, Does.Contain(Name(comp.Order[cuts])), "it says which is next");
                    for (var c = 0; c < 5; c++)
                        Assert.That(comp.Wires.Select(w => w.Rows[c]).Distinct().Count(), Is.EqualTo(BombGeometry.WireCount), "wires never share a row");
                }

                sys.TryCut(bomb, Right(comp), user);
                Assert.That(comp.Step, Is.EqualTo(2));
                Assert.That(comp.Mistakes, Is.Zero);
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The take-apart step is solved here with nothing but what is on the screen: the lamp, the serial number, the parts
    /// and the manual (user, 2026-12-28). So the manual is never wrong, and never leaves anybody stuck.
    /// </summary>
    [Test]
    public async Task TheManualAlwaysWorks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var loc = pair.Server.ResolveDependency<ILocalizationManager>();
            string Name(BombLoose kind) => loc.GetString($"bomb-defuse-loose-{kind.ToString().ToLowerInvariant()}");
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            var bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            var comp = bomb.Comp;
            var kinds = new HashSet<BombLoose>();
            for (var round = 0; round < 300; round++)
            {
                comp.StepOrder = new List<int> { 3, 1 };
                comp.StepIndex = 0;
                sys.StartStep(bomb, BombDefuseComponent.PartsStep);
                Assert.That(comp.Manual.SelectMany(p => p.Lines.Append(p.Title)).All(l => !l.Contains("bomb-")), "every line has its text");
                Assert.That(comp.Parts, Has.Count.EqualTo(7));
                Assert.That(comp.Parts.Select(p => p.Kind).Distinct().Count(), Is.EqualTo(7));
                kinds.UnionWith(comp.Parts.Select(p => p.Kind));

                // Page one: which wires are safe.
                var lamp = comp.Lamp.ToString().ToLowerInvariant();
                var line = comp.Manual[0].Lines[comp.Manual[0].Lines[0].Split(':')[0].Contains(lamp) ? 0 : 1].Split(':')[1];
                var safe = Enum.GetValues<BombColor>().Single(c => line.Contains(c.ToString().ToLowerInvariant()));

                // Page two: what comes before what.
                var radio = comp.Parts.Any(p => p.Kind == BombLoose.Radio);
                var before = new List<(string First, string Then)>();
                foreach (var i in new[] { (comp.Serial[^1] - '0') % 2 == 0 ? 0 : 1, radio ? 2 : 3 })
                {
                    var words = comp.Manual[1].Lines[i].Split(": ")[1].TrimEnd('.').Split(" before ");
                    before.Add((words[0], words[1]));
                }

                // Page three: the switches.
                var letters = comp.Manual[2].Lines[1].Split("has ")[1].TrimEnd('.').Split(" or ");
                var two = letters.Any(comp.Serial.Contains);
                var three = comp.Manual[2].Lines[2].Contains("same") ? radio == two : radio != two;

                bool Inside(string name) => comp.Parts.Any(p => !p.Out && Name(p.Kind) == name);
                while (comp.Parts.Count(p => !p.Out) > 1)
                {
                    var next = Enumerable.Range(1, 6).FirstOrDefault(i => !comp.Parts[i].Out && !BombGeometry.Covered(comp.Parts, i)
                        && (comp.Parts[i].Wire == null || comp.Parts[i].Wire == safe || !Inside(Name(BombLoose.Battery)))
                        && !before.Any(b => b.Then == Name(comp.Parts[i].Kind) && Inside(b.First)));
                    Assert.That(next, Is.Not.Zero, "there is always a next part");
                    // It has to be possible to click it, and its wire: something of both has to show.
                    var part = comp.Parts[next];
                    if (part.Wire != null)
                    {
                        Assert.That(Shows(comp.Parts, next), $"the wire of the {part.Kind} can be reached");
                        sys.TryCutLoose(bomb, next, user);
                    }

                    sys.TryLift(bomb, next, user);
                    Assert.That(part.Out);
                }

                foreach (var (i, up) in new[] { (0, radio), (1, two), (2, three) })
                {
                    if (up)
                        sys.TrySwitch(bomb, i);
                }

                sys.TryLift(bomb, 0, user);
                Assert.That(comp.Mistakes, Is.Zero, comp.Message);
                Assert.That(comp.Step, Is.EqualTo(1), "and it is done");
            }

            Assert.That(kinds, Has.Count.EqualTo(8), "every part turns up sooner or later");
        });
        await pair.CleanReturnAsync();

        static bool Shows(List<BombLoosePart> parts, int index)
        {
            var (from, bend, to) = BombGeometry.WirePath(parts[index]);
            for (var i = 0; i <= 40; i++)
            {
                foreach (var at in new[] { Vector2.Lerp(from, bend, i / 40f), Vector2.Lerp(bend, to, i / 40f) })
                {
                    var hidden = Enumerable.Range(0, parts.Count).Any(k => !parts[k].Out && (BombGeometry.Touches(parts[k], at.X + 0.5f, at.Y + 0.5f)
                        || k > index && parts[k] is { Wire: not null, WireCut: false } && BombGeometry.WireDistance(parts[k], at) < 1.8f));
                    if (!hidden)
                        return true;
                }
            }

            return false;
        }
    }

    /// <summary>What counts as a mistake while taking it apart, and what doesn't (user, 2026-12-28).</summary>
    [Test]
    public async Task TakingItApartWrongIsAMistake()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            var bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            var comp = bomb.Comp;

            void Start()
            {
                comp.StepOrder = new List<int> { 3, 1 };
                comp.StepIndex = 0;
                comp.Mistakes = 0;
                OpenHatch(comp);
                em.GetComponent<ActiveTimerTriggerComponent>(bomb).TimeRemaining = 600;
                sys.StartStep(bomb, BombDefuseComponent.PartsStep);
            }

            void Wrong(string what)
            {
                Assert.That(comp.Mistakes, Is.EqualTo(1), what);
                Assert.That(comp.Parts.All(p => !p.Out && !p.WireCut), $"{what}: it is all new again");
                Assert.That(comp.Switches, Is.All.False);
            }

            for (var round = 0; round < 40; round++)
            {
                Start();
                sys.TryLift(bomb, 0, user);
                Assert.That(comp.Mistakes, Is.Zero, "the igniter is stuck under the board, that costs nothing");
                sys.TryCutLoose(bomb, 1, em.SpawnEntity("MobHuman", map.GridCoords));
                Assert.That(comp.Parts[1].WireCut, Is.False, "bare hands can't cut");
                sys.TryCutLoose(bomb, comp.Parts.FindIndex(p => p.Wire != null && p.Wire != comp.SafeWire), user);
                Wrong("a live wire");

                Start();
                sys.TryLift(bomb, StillWired(comp), user);
                Wrong("a part with its wire on");

                Start();
                while (TakeNext(sys, bomb, user))
                {
                }

                for (var i = 0; i < BombGeometry.SwitchCount; i++)
                {
                    if (comp.Switches[i] != comp.SwitchAnswer[i])
                        sys.TrySwitch(bomb, i);
                }

                sys.TrySwitch(bomb, round % 3);
                sys.TryLift(bomb, 0, user);
                Wrong("the wrong switches");

                // The order: take out everything that is free but the first one, until the second one is.
                Start();
                var (first, then) = comp.TakeOrder[0];
                comp.TakeOrder.RemoveAt(1);
                foreach (var part in comp.Parts)
                    part.WireCut = true;
                var index = comp.Parts.FindIndex(p => p.Kind == then);
                for (var tries = 0; tries < 6 && BombGeometry.Covered(comp.Parts, index); tries++)
                {
                    for (var i = 1; i < comp.Parts.Count; i++)
                    {
                        if (comp.Parts[i].Kind != first && i != index)
                            sys.TryLift(bomb, i, user);
                    }
                }

                Assert.That(comp.Mistakes, Is.Zero);
                sys.TryLift(bomb, index, user);
                Wrong("the wrong order");
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The core: wrong wires and dropping it are mistakes, and both mix it up (user, 2026-12-28).</summary>
    [Test]
    public async Task TheCoreMixesUpTooAndDroppingItCounts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var sys = em.System<BombDefuseSystem>();
            var user = Defuser(em, map.GridCoords);
            var bomb = Arm(em, em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords), user);
            OpenPanel(em, bomb);
            var comp = bomb.Comp;
            comp.StepOrder = new List<int> { 1, 2, 3, BombDefuseComponent.CoreStep };
            comp.StepIndex = 3;
            for (var round = 0; round < 40; round++)
            {
                sys.StartStep(bomb, BombDefuseComponent.CoreStep);
                OpenHatch(comp);
                Assert.That(comp.CoreWires.Select(w => w.Color).Distinct().Count(), Is.EqualTo(BombGeometry.CoreWireCount));
                Assert.That(comp.CoreOrder.Distinct().Count(), Is.EqualTo(BombGeometry.CoreCuts));
                sys.TryCutCore(bomb, RightCore(comp), user);
                Assert.That(comp.CoreCut, Is.EqualTo(1));

                var wires = comp.CoreWires.Select(w => w.Color).ToList();
                var order = comp.CoreOrder.ToList();
                comp.Mistakes = 0;
                if (round % 2 == 0)
                    sys.TryDropCore(bomb, user);
                else
                    sys.TryCutCore(bomb, comp.CoreWires.FindIndex(w => !w.Cut && w.Color != comp.CoreOrder[1]), user);
                Assert.Multiple(() =>
                {
                    Assert.That(comp.Mistakes, Is.EqualTo(1));
                    Assert.That(comp.CoreCut, Is.EqualTo(1), "the good cut still counts");
                    Assert.That(comp.CoreWires.Single(w => w.Cut).Color, Is.EqualTo(order[0]));
                    Assert.That(comp.CoreWires.Select(w => w.Color), Is.Not.EqualTo(wires), "its wires swapped places");
                    Assert.That(comp.CoreOrder, Is.Not.EqualTo(order), "the screen asks for a new order");
                    Assert.That(comp.CoreOrder[0], Is.EqualTo(order[0]));
                    Assert.That(comp.CoreOrder.Distinct().Count(), Is.EqualTo(BombGeometry.CoreCuts));
                });

                sys.TryDropCore(bomb, user);
                Assert.That(comp.Mistakes, Is.EqualTo(1), "nothing counts while the hatch is shut");
                em.GetComponent<ActiveTimerTriggerComponent>(bomb).TimeRemaining = 600;
            }

            OpenHatch(comp);
            for (var i = 1; i < BombGeometry.CoreCuts; i++)
                sys.TryCutCore(bomb, RightCore(comp), user);
            Assert.That(em.GetComponent<DefusableComponent>(bomb).Activated, Is.False, "it can still be solved");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SilentTimersNeverBeep()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            foreach (var silent in new[] { false, true })
            {
                var bomb = em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords);
                em.GetComponent<OnUseTimerTriggerComponent>(bomb).Silent = silent;
                Arm(em, bomb, user);
                Assert.That(em.GetComponent<ActiveTimerTriggerComponent>(bomb).BeepSound, silent ? Is.Null : Is.Not.Null);
                em.DeleteEntity(bomb);

                var c4 = em.SpawnEntity("C4", map.GridCoords);
                var timer = em.GetComponent<OnUseTimerTriggerComponent>(c4);
                Assert.That(timer.CanToggleSilent);
                timer.Silent = silent;
                em.System<TriggerSystem>().StartTimer((c4, timer), user);
                Assert.That(em.GetComponent<ActiveTimerTriggerComponent>(c4).BeepSound, silent ? Is.Null : Is.Not.Null);
                em.DeleteEntity(c4);
            }

            var limits = em.GetComponent<BombTimerComponent>(em.SpawnEntity("ReclamationFissionChargeTraining", map.GridCoords));
            Assert.That((limits.MinSeconds, limits.MaxSeconds), Is.EqualTo((60, 3600)));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task BombHidesInABoxTickingOrNot(bool parcel)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var sys = em.System<BombGiftBoxSystem>();
        var containers = em.System<SharedContainerSystem>();
        EntityUid bomb = default, box = default, user = default;

        await pair.Server.WaitAssertion(() =>
        {
            // Room to put a carried box down on: a one tile map leaves nowhere to drop it (user, 2026-12-27).
            var maps = em.System<SharedMapSystem>();
            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                    maps.SetTile(map.Grid, map.GridCoords.Offset(new Vector2(x, y)), map.Tile.Tile);
            }

            user = em.SpawnEntity("MobGen3Synth", map.GridCoords); // Institute: nobody else can pack one

            // Not ticking.
            var quiet = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
            var outsider = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(sys.TryWrap((quiet, em.GetComponent<BombGiftBoxComponent>(quiet)), outsider, parcel), Is.False, "only the Institute can pack it");
            var verbs = em.System<SharedVerbSystem>();
            var names = new[] { "bomb-gift-verb", "bomb-parcel-verb" }.Select(n => pair.Server.ResolveDependency<ILocalizationManager>().GetString(n)).ToArray();
            Assert.That(verbs.GetLocalVerbs(quiet, outsider, typeof(AlternativeVerb), true).Any(v => names.Contains(v.Text)), Is.False, "outsiders don't even see it");
            Assert.That(verbs.GetLocalVerbs(quiet, user, typeof(AlternativeVerb), true).Count(v => names.Contains(v.Text)), Is.EqualTo(2));
            Assert.That(sys.TryWrap((quiet, em.GetComponent<BombGiftBoxComponent>(quiet)), user, parcel));
            Assert.That(containers.TryGetContainingContainer((quiet, null, null), out var quietBox));
            sys.Open((quietBox!.Owner, em.GetComponent<BigGiftBoxComponent>(quietBox.Owner)));
            Assert.That(containers.IsEntityInContainer(quiet), Is.False);
            Assert.That(sys.TryWrap((quiet, em.GetComponent<BombGiftBoxComponent>(quiet)), user), Is.False, "one box per bomb");
            em.DeleteEntity(quiet);

            // Ticking: only whoever started it can box it up.
            bomb = em.SpawnEntity("ReclamationFissionCharge", map.GridCoords);
            Arm(em, bomb, user);
            var gift = (bomb, em.GetComponent<BombGiftBoxComponent>(bomb));
            Assert.That(sys.TryWrap(gift, em.SpawnEntity("MobGen3Synth", map.GridCoords)), Is.False, "only whoever started it");
            Assert.That(sys.TryWrap(gift, user, parcel));
            Assert.That(containers.TryGetContainingContainer((bomb, null, null), out var holder));
            box = holder!.Owner;
            Assert.That(em.GetComponent<MetaDataComponent>(box).EntityPrototype?.ID, Is.EqualTo(parcel ? "ReclamationParcelBig" : "ReclamationGiftBoxBig"));
        });

        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<ActiveTimerTriggerComponent>(bomb).TimeRemaining, Is.LessThan(599), "it keeps ticking inside");

            // You can pick the box up and walk it somewhere, bomb and all (user, 2026-12-27).
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, box), "the box can be carried");
            Assert.That(em.System<SharedContainerSystem>().IsEntityInContainer(box), "it really is in a hand");
            Assert.That(em.System<SharedHandsSystem>().TryDrop(user, box), "and put down again");
        });

        await pair.RunTicksSync(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.System<SharedContainerSystem>().IsEntityInContainer(box), Is.False, "back on the floor");
            sys.Open((box, em.GetComponent<BigGiftBoxComponent>(box)));
            Assert.That(containers.IsEntityInContainer(bomb), Is.False);
            Assert.That(em.GetComponent<TransformComponent>(bomb).Anchored, "bolted down again");
        });
        await pair.RunTicksSync(3);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(box), Is.False);
            em.DeleteEntity(bomb);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LettersHoldALiveBomb()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var storage = em.System<SharedStorageSystem>();
        var letters = em.System<LetterSystem>();
        var writing = em.System<LetterWritingSystem>();
        EntityUid c4 = default, user = default;
        Entity<LetterComponent> letter = default;

        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var folded = writing.Fold(em.SpawnEntity("Paper", map.GridCoords), user);
            Assert.That(folded, Is.Not.Null);
            letter = (folded!.Value, em.GetComponent<LetterComponent>(folded.Value));

            c4 = em.SpawnEntity("C4", map.GridCoords);
            em.System<TriggerSystem>().StartTimer((c4, em.GetComponent<OnUseTimerTriggerComponent>(c4)), user);
            Assert.That(storage.Insert(letter, em.SpawnEntity("Paper", map.GridCoords), out _, playSound: false), "a note fits");
            Assert.That(storage.Insert(letter, c4, out _, playSound: false), "a live C4 fits next to it");
            Assert.That(storage.Insert(letter, em.SpawnEntity("ReclamationLetter", map.GridCoords), out _, playSound: false), Is.False, "no letters in letters");

            writing.Write((letter, em.GetComponent<WritableTagComponent>(letter)), user, "To the [color=red]Mayor\n" + new string('x', 200));
            var tag = em.GetComponent<WritableTagComponent>(letter).Text;
            Assert.That(tag, Has.Length.EqualTo(80));
            Assert.That(tag, Does.Not.Contain("\n"));

            letters.SetState(letter, LetterState.Sealed);
            var attempt = new StorageInteractAttemptEvent(true, user);
            em.EventBus.RaiseLocalEvent(letter, ref attempt);
            Assert.That(attempt.Cancelled, "sealed: nobody looks inside");
            Assert.That(storage.Insert(letter, em.SpawnEntity("Paper", map.GridCoords), out _, playSound: false), Is.False, "sealed: nothing goes in");

            var text = em.System<ExamineSystemShared>().GetExamineText(letter, user).ToMarkup();
            Assert.That(text, Does.Contain("something thick"));
            Assert.That(text, Does.Contain("Mayor"));
        });

        await pair.RunSeconds(2);
        await pair.Server.WaitAssertion(() =>
        {
            // Sealed, the fuse is held, so it can be posted instead of going off on the sender (user, 2026-12-27).
            Assert.That(em.GetComponent<ActiveTimerTriggerComponent>(c4).TimeRemaining, Is.EqualTo(10f).Within(0.1f),
                "a sealed letter holds the fuse");
            letters.SetState(letter, LetterState.Torn);
            Assert.That(em.HasComponent<HeldFuseComponent>(c4), Is.False, "torn open, it ticks again");
            var attempt = new StorageInteractAttemptEvent(true, user);
            em.EventBus.RaiseLocalEvent(letter, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
        });
        await pair.RunSeconds(10);
        Assert.That(em.EntityExists(c4), Is.False, "and it goes off");
        await pair.CleanReturnAsync();
    }

    /// <summary>A parcel is a letter for bigger things, and it doesn't give away what's inside.</summary>
    [Test]
    public async Task ParcelsHoldBiggerThings()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var storage = em.System<SharedStorageSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var parcel = em.SpawnEntity("ReclamationParcel", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, parcel));
            foreach (var id in new[] { "N14LandMine", "ExGrenade", "ExGrenade", "C4", "ReclamationLetter" })
                Assert.That(storage.Insert(parcel, em.SpawnEntity(id, map.GridCoords), out _, playSound: false), id);
            Assert.That(storage.Insert(parcel, em.SpawnEntity("ReclamationParcel", map.GridCoords), out _, playSound: false), Is.False, "no parcels in parcels");

            em.System<LetterWritingSystem>().Write((parcel, em.GetComponent<WritableTagComponent>(parcel)), user, "To the Mayor");
            em.System<LetterSystem>().SetState((parcel, em.GetComponent<LetterComponent>(parcel)), LetterState.Sealed);
            Assert.That(storage.Insert(parcel, em.SpawnEntity("Paper", map.GridCoords), out _, playSound: false), Is.False, "sealed: nothing goes in");
            var text = em.System<ExamineSystemShared>().GetExamineText(parcel, user).ToMarkup();
            Assert.That(text, Does.Contain("Mayor").And.Contain("sealed").And.Not.Contain("something thick"));
            em.DeleteEntity(parcel);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Every grenade goes in, with a note next to it (user, 2026-12-27).</summary>
    [Test]
    public async Task EveryGrenadeFitsInALetter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var storage = em.System<SharedStorageSystem>();
            var tested = 0;
            Assert.Multiple(() =>
            {
                foreach (var proto in pair.Server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (proto.Abstract || pair.IsTestPrototype(proto) || !proto.Components.ContainsKey("Item"))
                        continue;
                    var id = proto.ID.ToLowerInvariant();
                    if (id.Contains("mob") || id.Contains("rifle") && !id.Contains("synth") || id.Contains("mine") || id.Contains("launcher") || id.Contains("magazine"))
                        continue;
                    if (!proto.Components.ContainsKey("OnUseTimerTrigger") && !id.Contains("grenade") && !id.Contains("dynamite") && !id.Contains("molotov"))
                        continue;

                    var grenade = em.SpawnEntity(proto.ID, map.GridCoords);
                    // Boxes of them, pouches and the like.
                    if (!em.HasComponent<StorageComponent>(grenade))
                    {
                        var letter = em.SpawnEntity("ReclamationLetter", map.GridCoords);
                        Assert.That(storage.Insert(letter, em.SpawnEntity("Paper", map.GridCoords), out _, playSound: false), proto.ID);
                        Assert.That(storage.Insert(letter, grenade, out _, playSound: false), $"{proto.ID} doesn't fit");
                        em.DeleteEntity(letter);
                        tested++;
                    }

                    if (em.EntityExists(grenade))
                        em.DeleteEntity(grenade);
                }
            });
            TestContext.Out.WriteLine($"{tested} grenades");
            Assert.That(tested, Is.GreaterThan(50));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Pin pulled, sealed and posted: a sealed letter holds the fuse so it does not go off in the sender's hands,
    /// and whoever tears it open gets it (user, 2026-12-27).
    /// </summary>
    [TestCase("ExGrenade", true)]
    [TestCase("MisfitsGrenadeFragDefensive", true)]
    [TestCase("PipeBomb", true)]
    [TestCase("GrenadeIncendiary", false)]
    [TestCase("GrenadeFlashBang", false)]
    [TestCase("N14PlasmaGrenade", true)]
    [TestCase("SmokeGrenade", false)]
    public async Task LiveGrenadesGoOffInALetter(string id, bool hurts)
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid user = default, grenade = default, sealed_ = default;
        await pair.Server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var letter = em.SpawnEntity("ReclamationLetter", map.GridCoords);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, letter));
            grenade = em.SpawnEntity(id, map.GridCoords);
            em.System<TriggerSystem>().StartTimer((grenade, em.GetComponent<OnUseTimerTriggerComponent>(grenade)), user);
            Assert.That(em.HasComponent<ActiveTimerTriggerComponent>(grenade), "it's ticking");
            Assert.That(em.System<SharedStorageSystem>().Insert(letter, grenade, out _, playSound: false));
            em.System<LetterSystem>().SetState((letter, em.GetComponent<LetterComponent>(letter)), LetterState.Sealed);
            Assert.That(em.HasComponent<HeldFuseComponent>(grenade), "sealing holds the fuse");
            sealed_ = letter;
        });

        // Sealed, it waits: the sender can post it instead of being blown up by it.
        for (var i = 0; i < 12; i++)
            await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<ActiveTimerTriggerComponent>(grenade), "the fuse is held, not spent");
            if (em.TryGetComponent(user, out DamageableComponent unhurt))
                Assert.That(unhurt.Damage.GetTotal().Float(), Is.LessThan(10), "the sender is fine");

            // Torn open, the fuse runs again and it goes off on whoever opened it.
            em.System<LetterSystem>().SetState((sealed_, em.GetComponent<LetterComponent>(sealed_)), LetterState.Torn);
            Assert.That(em.HasComponent<HeldFuseComponent>(grenade), Is.False, "tearing it open lets the fuse run");
        });

        // The test map has no air, that hurts a little by itself.
        var hurt = 0f;
        for (var i = 0; i < 12 && em.HasComponent<ActiveTimerTriggerComponent>(grenade); i++)
            await pair.RunSeconds(1);
        await pair.RunTicksSync(5);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<ActiveTimerTriggerComponent>(grenade), Is.False, "it went off");
            if (em.TryGetComponent(user, out DamageableComponent damage))
            {
                foreach (var type in new[] { "Blunt", "Slash", "Piercing", "Heat", "Shock", "Radiation", "Structural" })
                    hurt += damage.Damage.DamageDict.GetValueOrDefault(type).Float();
            }
            else
                hurt = 1000;

            TestContext.Out.WriteLine($"{id}: {hurt} damage");
            if (hurts)
                Assert.That(hurt, Is.GreaterThan(10), id);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Dynamite has no timer, it burns down.</summary>
    [Test]
    public async Task LitDynamiteGoesOffInALetter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid inside = default, outside = default;
        await pair.Server.WaitAssertion(() =>
        {
            // Fuses need air.
            var air = new GasMixture(2500) { Temperature = 293.15f };
            air.AdjustMoles(Gas.Oxygen, 21.8f);
            air.AdjustMoles(Gas.Nitrogen, 82.1f);
            em.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, false, air);

            var fire = em.System<FlammableSystem>();
            inside = em.SpawnEntity("N14Dynamite", map.GridCoords);
            outside = em.SpawnEntity("N14Dynamite", map.GridCoords.Offset(new Vector2(30, 0)));
            var letter = em.SpawnEntity("ReclamationLetter", map.GridCoords);
            foreach (var stick in new[] { inside, outside })
            {
                fire.AdjustFireStacks(stick, 1);
                fire.Ignite(stick, stick);
            }

            Assert.That(em.System<SharedStorageSystem>().Insert(letter, inside, out _, playSound: false));
            em.System<LetterSystem>().SetState((letter, em.GetComponent<LetterComponent>(letter)), LetterState.Sealed);
        });
        for (var i = 0; i < 40 && (em.EntityExists(inside) || em.EntityExists(outside)); i++)
            await pair.RunSeconds(1);
        Assert.Multiple(() =>
        {
            Assert.That(em.EntityExists(outside), Is.False, "on the ground");
            Assert.That(em.EntityExists(inside), Is.False, "in the letter");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FireShellsBurnPeople()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        EntityUid target = default;
        await pair.Server.WaitAssertion(() =>
        {
            var guns = em.System<GunSystem>();
            var gun = em.SpawnEntity("ForgedFlareGun", map.GridCoords);
            target = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(1.5f, 0)));
            var shell = em.SpawnEntity("ForgedFireShell", map.GridCoords);
            guns.Shoot(gun, em.GetComponent<GunComponent>(gun),
                new List<(EntityUid? Entity, IShootable Shootable)> { ((EntityUid?) shell, em.GetComponent<CartridgeAmmoComponent>(shell)) },
                map.GridCoords, em.GetComponent<TransformComponent>(target).Coordinates, out _);
        });
        // The test map has no air, so a fire there goes out again within a second.
        var burned = false;
        for (var i = 0; i < 20; i++)
        {
            await pair.RunTicksSync(1);
            burned |= em.GetComponent<FlammableComponent>(target).OnFire;
        }

        Assert.That(em.GetComponent<DamageableComponent>(target).TotalDamage.Float(), Is.InRange(5f, 80f), "the pellets hit");
        Assert.That(burned);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FlareGunTakesFlaresAndShells()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var slots = em.System<ItemSlotsSystem>();
            var guns = em.System<GunSystem>();
            var loader = em.System<FlareLoaderSystem>();
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var gun = em.SpawnEntity("ForgedFlareGun", map.GridCoords);
            var load = (gun, em.GetComponent<FlareLoaderComponent>(gun));
            Assert.That(slots.TryGetSlot(gun, "gun_chamber", out var slot));

            Assert.That(loader.TryLoad(load, em.SpawnEntity("N14Flare", map.GridCoords), user), Is.EqualTo("flare-loader-full"));
            guns.SetBoltClosed(gun, em.GetComponent<ChamberMagazineAmmoProviderComponent>(gun), false, user);
            void Empty()
            {
                if (slot!.Item is { } old)
                    em.DeleteEntity(old);
            }

            foreach (var shell in new[] { "ForgedFireShell", "N14ShellShotgun12", "N14ShellShotgun20", "ShellShotgun", "ShellShotgunFlare" })
            {
                Empty();
                Assert.That(slots.TryInsert(gun, slot!, em.SpawnEntity(shell, map.GridCoords), user), shell);
            }

            foreach (var id in load.Item2.Flares)
            {
                Empty();
                var flare = em.SpawnEntity(id, map.GridCoords);
                Assert.That(loader.TryLoad(load, flare, user), Is.Null, id.Id);
                Assert.That(em.EntityExists(flare), Is.False);
                Assert.That(em.HasComponent<CartridgeAmmoComponent>(slot!.Item!.Value));
            }

            Assert.That(load.Item2.Flares.Select(f => f.Id), Does.Not.Contain("N14AttackPlaneFlare").And.Not.Contain("N14ArtilleryFlare"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ForgedKitsHaveThem()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            foreach (var kit in new[] { "ForgedKitUnbrandedFurnaceBreacher", "ForgedKitBrandedCloseQuarters", "ForgedKitForgedFurnaceBreacher" })
            {
                var box = em.SpawnEntity(kit, map.GridCoords);
                var inside = em.GetComponent<SpawnItemsOnUseComponent>(box).Items.Select(i => i.PrototypeId?.Id).ToList();
                Assert.That(inside, Does.Contain("ForgedFireShellBox").And.Contain("ForgedFlareGun"), kit);
                Assert.That(inside.Count(i => i == "N14Flare"), Is.EqualTo(3), kit);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PortableWorkstationPlaysLikeTheBigOne()
    {
        await using var pair = await PoolManager.GetServerClient();
        var em = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var small = em.SpawnEntity("ReclamationPortableWorkstation", map.GridCoords);
            var big = em.GetComponent<InstrumentComponent>(em.SpawnEntity("DawInstrument", map.GridCoords));
            var comp = em.GetComponent<InstrumentComponent>(small);
            Assert.That((comp.AllowPercussion, comp.AllowProgramChange), Is.EqualTo((big.AllowPercussion, big.AllowProgramChange)));
            Assert.That(comp.AllowProgramChange);
            Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(user, small), "it can be carried");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WindowsOpen()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        await pair.Client.WaitAssertion(() =>
        {
            var timer = new BombTimerWindow();
            timer.UpdateState(new BombTimerBuiState(180, true, 60, 3600));
            timer.Measure(new Vector2(2000));

            var window = new BombDefuseWindow();
            for (var step = 1; step <= BombDefuseComponent.Steps; step++)
            {
                window.UpdateState(new BombDefuseBuiState { Step = step, Remaining = 60, Speed = 1 });
                window.Measure(new Vector2(2000));
                Assert.That(window.DesiredSize.X, Is.LessThan(900), "fits the screen");
                Assert.That(window.DesiredSize.Y, Is.LessThan(650), "fits the screen");
            }

            var loc = pair.Client.ResolveDependency<ILocalizationManager>();
            foreach (var color in Enum.GetNames<BombCoreColor>())
                Assert.That(loc.HasString($"bomb-defuse-core-{color.ToLowerInvariant()}"), color);
            foreach (var part in Enum.GetNames<BombPart>())
                Assert.That(loc.HasString($"bomb-defuse-part-{part.ToLowerInvariant()}"), part);
            foreach (var part in Enum.GetNames<BombLoose>())
                Assert.That(loc.HasString($"bomb-defuse-loose-{part.ToLowerInvariant()}"), part);
            foreach (var color in Enum.GetNames<BombColor>())
                Assert.That(loc.HasString($"bomb-defuse-color-{color.ToLowerInvariant()}"), color);
        });
        await pair.CleanReturnAsync();
    }
}
