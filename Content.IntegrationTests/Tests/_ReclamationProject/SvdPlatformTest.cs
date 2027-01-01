#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._ReclamationProject.GunPlatforms;
using Content.Shared._ReclamationProject.GunPlatforms;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>#Reclamation Project - the Dragunov is its own rifle, not a build of an AK (user, 2026-12-28).
/// A short-stroke piston, a three-lug bolt and a full-power round: nothing crosses between the two.</summary>
public sealed class SvdPlatformTest
{
    private const string Receiver = "RPWeaponRifleSVD";

    /// <summary>The build -> the parts that have to be fitted for it.</summary>
    private static readonly Dictionary<string, string[]> Builds = new()
    {
        ["svds"] = new[] { "SVDShortBarrel", "SVDFoldingStock" },
        ["svdk"] = new[] { "SVDShortBarrel" },
        ["svdf"] = new[] { "SVDFoldingStock" },
        ["svd90"] = new[] { "SVDPolymerFurniture" },
    };

    /// <summary>Parts that are pressed or pinned in, so a bench is the only way they go on.</summary>
    private static readonly string[] BenchWork =
        { "SVDHeavyBarrel", "SVDShortBarrel", "SVDFoldingStock" };

    /// <summary>Parts anyone can change with their hands.</summary>
    private static readonly string[] HandWork =
        { "SVDGasClosed", "SVDPolymerFurniture", "SVDScopePSO1", "SVDScopeNight" };

    /// <summary>It shoots, it is held, it is semi-automatic only, and it takes .308 — not the AK's round.</summary>
    [Test]
    public async Task TheDragunovIsItsOwnRifle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            Assert.That(proto.TryIndex<EntityPrototype>(Receiver, out var gun), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(gun!.TryGetComponent<GunComponent>(out var shoot, factory), Is.True, "it cannot shoot");
                Assert.That(shoot!.AvailableModes, Is.EqualTo(SelectiveFire.SemiAuto),
                    "the Dragunov was only ever semi-automatic");
                Assert.That(gun.TryGetComponent<ItemComponent>(out _, factory), Is.True, "it cannot be held");
                Assert.That(gun.TryGetComponent<GunPlatformComponent>(out var platform, factory), Is.True);
                Assert.That(platform!.Platform, Is.EqualTo("svd"), "it is sitting on the wrong platform");
                Assert.That(platform.Bare.State, Is.Not.Empty, "it has no bare look");

                Assert.That(gun.TryGetComponent<ItemSlotsComponent>(out var slots, factory), Is.True);
                Assert.That(slots!.Slots, Does.ContainKey("gun_magazine"));
                var tags = slots.Slots["gun_magazine"].Whitelist?.Tags?.Select(x => x.Id).ToList() ?? new List<string>();
                Assert.That(tags.Any(x => x.Contains("308")), Is.True, "it is not chambered for a full-power round");
                Assert.That(tags.Any(x => x.Contains("762")), Is.False, "it is taking the AK's magazines");
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Every build names a picture the sprite really has, and parts that really exist.</summary>
    [Test]
    public async Task EveryBuildHasAPictureAndParts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var factory = server.ResolveDependency<IComponentFactory>();

        await server.WaitAssertion(() =>
        {
            var gun = proto.Index<EntityPrototype>(Receiver);
            Assert.That(gun.TryGetComponent<GunPlatformComponent>(out var platform, factory), Is.True);

            Assert.That(platform!.Looks, Has.Count.EqualTo(Builds.Count),
                "the number of builds changed without the test changing");

            foreach (var look in platform.Looks)
            {
                Assert.That(Builds, Does.ContainKey(look.State), $"{look.State} is a build nobody asked for");
                Assert.That(look.Needs.Select(x => x.Id), Is.EquivalentTo(Builds[look.State]),
                    $"{look.State} needs different parts than the test expects");
                Assert.That(look.Name.Id, Is.Not.Empty, $"{look.State} has no name");

                foreach (var need in look.Needs)
                    Assert.That(proto.HasIndex<BallisticPartPrototype>(need), Is.True, $"{need} is not a real part");
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Fitting the parts turns it into the folder and the polymer rifle, with their own names.</summary>
    [Test]
    public async Task FittingThePartsBuildsTheOtherDragunovs()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var loc = server.ResolveDependency<ILocalizationManager>();
        var em = server.EntMan;
        var platforms = em.System<GunPlatformSystem>();
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            foreach (var (state, needs) in Builds)
            {
                var uid = em.SpawnEntity(Receiver, testMap.GridCoords);
                var comp = em.GetComponent<GunPlatformComponent>(uid);

                foreach (var need in needs)
                {
                    var part = proto.Index<BallisticPartPrototype>(need);
                    Assert.That(platforms.FitAt((uid, comp), part, false, FitGrade.Fitted), Is.True,
                        $"{need} would not go on");
                }

                Assert.That(comp.Look, Is.EqualTo(state), $"fitting {string.Join(" + ", needs)} did not build {state}");
                var built = comp.Looks.First(x => x.State == state);
                Assert.That(em.GetComponent<MetaDataComponent>(uid).EntityName,
                    Is.EqualTo(loc.GetString(built.Name)), $"{state} kept the wrong name");

                em.DeleteEntity(uid);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>A barrel is pressed in and gauged after, so it is bench work. Furniture and optics are not.</summary>
    [Test]
    public async Task PressedPartsNeedABench()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var id in BenchWork)
                    Assert.That(proto.Index<BallisticPartPrototype>(id).BenchOnly, Is.True,
                        $"{id} is pressed or pinned in and should need a bench");

                foreach (var id in HandWork)
                    Assert.That(proto.Index<BallisticPartPrototype>(id).BenchOnly, Is.False,
                        $"{id} comes off by hand in real life and should not need a bench");

                // Every AK barrel is pressed into its trunnion too.
                foreach (var id in new[] { "AKShortBarrel", "AKHeavyBarrel", "AKLongBarrel" })
                    Assert.That(proto.Index<BallisticPartPrototype>(id).BenchOnly, Is.True,
                        $"{id} should need a bench as well");
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Only the scopes cross between the two rifles: an AK has the same rail on its side.</summary>
    [Test]
    public async Task OnlyTheScopesAreSharedWithTheAk()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var em = server.EntMan;
        var platforms = em.System<GunPlatformSystem>();
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            foreach (var part in proto.EnumeratePrototypes<BallisticPartPrototype>())
            {
                Assert.That(part.Platforms.Contains("ak") && part.Platforms.Contains("svd"), Is.EqualTo(part.Slot == BallisticPartSlot.Optic), part.ID);
            }

            var svd = em.SpawnEntity(Receiver, testMap.GridCoords);
            var svdComp = em.GetComponent<GunPlatformComponent>(svd);
            Assert.That(platforms.FitAt((svd, svdComp), proto.Index<BallisticPartPrototype>("AKHeavyBarrel"), false, FitGrade.Fitted),
                Is.False, "an AK barrel went into a Dragunov");

            var ak = em.SpawnEntity("RPWeaponRifleAK", testMap.GridCoords);
            var akComp = em.GetComponent<GunPlatformComponent>(ak);
            Assert.That(platforms.FitAt((ak, akComp), proto.Index<BallisticPartPrototype>("SVDHeavyBarrel"), false, FitGrade.Fitted),
                Is.False, "a Dragunov barrel went into an AK");

            // Any scope lets the AK zoom, there is no room for a small sight with it, and both end when it comes off.
            var slots = em.System<Content.Shared.Containers.ItemSlots.ItemSlotsSystem>();
            const string sights = Content.Shared._ReclamationProject.GunAttachments.GunAttachmentsSystem.HoloSlotId;
            var dot = em.SpawnEntity("ReclamationGunRedDot", testMap.GridCoords);
            foreach (var id in new[] { "SVDScopePSO1", "SVDScopeNight" })
            {
                Assert.That(em.HasComponent<Content.Shared._Misfits.Scope.ScopeComponent>(ak), Is.False);
                Assert.That(platforms.FitAt((ak, akComp), proto.Index<BallisticPartPrototype>(id), false, FitGrade.Fitted), Is.True, id);
                Assert.That(em.GetComponent<Content.Shared._Misfits.Scope.ScopeComponent>(ak).ScopingToggleActionEntity, Is.Not.Null, $"{id} has no zoom button");
                Assert.That(slots.TryInsert(ak, sights, dot, null), Is.False, $"a red dot went on with {id}");
                platforms.SetPart((ak, akComp), BallisticPartSlot.Optic, null);
            }
            Assert.That(em.HasComponent<Content.Shared._Misfits.Scope.ScopeComponent>(ak), Is.False, "it still zooms");
            Assert.That(slots.TryInsert(ak, sights, dot, null), Is.True, "the red dot will not go on a gun with no scope");

            // The AK built into a Dragunov is bare until a scope is fitted, like every other build.
            foreach (var id in new[] { "AKDragunovBarrel", "AKDragunovChamber" })
                platforms.FitAt((ak, akComp), proto.Index<BallisticPartPrototype>(id), false, FitGrade.Fitted);
            Assert.That(em.HasComponent<Content.Shared._Misfits.Scope.ScopeComponent>(ak), Is.False);
            Assert.That(slots.TryEject(ak, sights, null, out _), Is.True);
            Assert.That(platforms.FitAt((ak, akComp), proto.Index<BallisticPartPrototype>("SVDScopePSO1"), false, FitGrade.Fitted), Is.True);
            Assert.That(em.HasComponent<Content.Shared._Misfits.Scope.ScopeComponent>(ak), Is.True);

            em.DeleteEntity(svd);
            em.DeleteEntity(ak);
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The optic slot really is a slot of its own, so a scope and a stock can both be on.</summary>
    [Test]
    public async Task TheOpticHasItsOwnPlaceOnTheRifle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var proto = server.ResolveDependency<IPrototypeManager>();
        var em = server.EntMan;
        var platforms = em.System<GunPlatformSystem>();
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity(Receiver, testMap.GridCoords);
            var comp = em.GetComponent<GunPlatformComponent>(uid);

            var scope = proto.Index<BallisticPartPrototype>("SVDScopePSO1");
            var night = proto.Index<BallisticPartPrototype>("SVDScopeNight");

            Assert.That(scope.Slot, Is.EqualTo(BallisticPartSlot.Optic));
            Assert.That(platforms.FitAt((uid, comp), scope, false, FitGrade.Fitted), Is.True);
            Assert.That(platforms.FitAt((uid, comp), proto.Index<BallisticPartPrototype>("SVDGasClosed"), false, FitGrade.Fitted),
                Is.True, "the regulator and the scope fought over a slot");
            Assert.That(platforms.FitAt((uid, comp), night, false, FitGrade.Fitted), Is.False,
                "two sights went on the same rail");

            em.DeleteEntity(uid);
        });

        await pair.CleanReturnAsync();
    }
}
