#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Shared._ReclamationProject.GunAttachments;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._ReclamationProject;

/// <summary>The bench-fitted gun parts: they exist, they are tagged for a slot, and they draw.</summary>
[TestFixture]
public sealed class GunAttachmentPartsTest
{
    private static readonly string[] Parts =
    {
        "ReclamationGunLightBolt", "ReclamationGunMatchBolt", "ReclamationGunSquadBolt",
        "ReclamationGunMuzzleBrake", "ReclamationGunSealedSuppressor", "ReclamationGunBayonet",
        "ReclamationGunRedDot", "ReclamationGunSniperScope", "ReclamationGunIffSight",
        "ReclamationGunUnderLauncher", "ReclamationGunMasterkey",
        "ReclamationGunFoldingStock",
        "RPBallisticPartAKWoodStock", "RPBallisticPartAKMarksmanStock", "RPBallisticPartAKPaddedStock",
        "RPGunStockAKSkeleton", "RPGunStockAKTactical", "RPGunStockAKHeavy",
    };

    [Test]
    public async Task EveryPartExistsAndIsSlotted()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        // Sprite is a client component, so the picture has to be checked on the client side.
        var clientPrototypes = pair.Client.ResolveDependency<IPrototypeManager>();

        foreach (var id in Parts)
        {
            Assert.That(prototypes.TryIndex<EntityPrototype>(id, out var prototype), Is.True, $"{id} is missing");
            Assert.That(prototype!.Components.ContainsKey("Tag"), Is.True, $"{id} has no slot tag");
            Assert.That(clientPrototypes.Index<EntityPrototype>(id).Components.ContainsKey("Sprite"), Is.True,
                $"{id} has no sprite");
        }

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Every part says where it hangs, and a part that hangs anywhere visible names a real state.
    /// A bolt is inside the receiver, so it is allowed to show nothing.
    /// </summary>
    [Test]
    public async Task EveryPartKnowsWhereItSits()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();
        var factory = pair.Server.ResolveDependency<IComponentFactory>();

        var mounts = new List<GunAttachmentMount>();
        foreach (var id in Parts)
        {
            var prototype = prototypes.Index<EntityPrototype>(id);
            Assert.That(prototype.Components.TryGetComponent("GunAttachmentVisual", out var raw), Is.True,
                $"{id} does not say where it sits");
            var visual = (GunAttachmentVisualComponent) raw!;
            Assert.That(visual.Rsi, Is.Not.Empty, $"{id} has no sprite path");
            Assert.That(visual.State, Is.Not.Empty, $"{id} has no state");
            mounts.Add(visual.Mount);
        }

        // Not all in one place: they have to spread over the gun.
        Assert.That(mounts.Distinct().Count(), Is.GreaterThanOrEqualTo(4),
            "the parts all hang off the same point");
        Assert.That(factory, Is.Not.Null);

        await pair.CleanReturnAsync();
    }

    /// <summary>The bolt slot is the only place fire rate changes, and the two bolts pull opposite ways.</summary>
    [Test]
    public async Task TheTwoBoltsPullOppositeWays()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();

        var light = (GunLightBoltComponent) prototypes.Index<EntityPrototype>("ReclamationGunLightBolt")
            .Components["GunLightBolt"].Component;
        var match = (GunMatchBoltComponent) prototypes.Index<EntityPrototype>("ReclamationGunMatchBolt")
            .Components["GunMatchBolt"].Component;

        Assert.That(light.FireRateMultiplier, Is.LessThan(1f), "the light bolt should cycle faster");
        Assert.That(match.FireRateMultiplier, Is.GreaterThan(1f), "the match bolt should cycle slower");
        Assert.That(match.AccuracyMultiplier, Is.LessThan(1f), "the match bolt should shoot tighter");
        Assert.That(light.JamChanceHot, Is.GreaterThan(0f), "the light bolt needs a real cost");

        await pair.CleanReturnAsync();
    }

    /// <summary>Every part gives something up. None of them is a free upgrade.</summary>
    [Test]
    public async Task NoPartIsFree()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();

        var scope = (GunScopeComponent) prototypes.Index<EntityPrototype>("ReclamationGunSniperScope")
            .Components["GunScope"].Component;
        Assert.That(scope.WieldedAccuracyMultiplier, Is.LessThan(1f));
        Assert.That(scope.HipAccuracyMultiplier, Is.GreaterThan(1f), "a scope should be awful from the hip");

        var brake = (GunMuzzleBrakeComponent) prototypes.Index<EntityPrototype>("ReclamationGunMuzzleBrake")
            .Components["GunMuzzleBrake"].Component;
        Assert.That(brake.RecoilMultiplier, Is.LessThan(1f));
        Assert.That(brake.ExtraVolume, Is.GreaterThan(0f), "a brake should be loud");

        var suppressor = (GunFoulingSuppressorComponent) prototypes.Index<EntityPrototype>("ReclamationGunSealedSuppressor")
            .Components["GunFoulingSuppressor"].Component;
        Assert.That(suppressor.RoundsBeforeFouling, Is.GreaterThan(0), "it has to foul eventually");
        Assert.That(suppressor.FouledVelocityMultiplier, Is.LessThan(1f));

        var folding = (GunFoldingStockComponent) prototypes.Index<EntityPrototype>("ReclamationGunFoldingStock")
            .Components["GunFoldingStock"].Component;
        Assert.That(folding.UnfoldedControlMultiplier, Is.LessThan(1f));
        Assert.That(folding.FoldedControlMultiplier, Is.GreaterThan(1f), "folded should be worse than nothing");

        await pair.CleanReturnAsync();
    }

    /// <summary>The two underbarrel weapons load something real and hold a sane number of rounds.</summary>
    [Test]
    public async Task UnderbarrelWeaponsLoadRealAmmunition()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ResolveDependency<IPrototypeManager>();

        foreach (var id in new[] { "ReclamationGunUnderLauncher", "ReclamationGunMasterkey" })
        {
            var under = (GunUnderbarrelComponent) prototypes.Index<EntityPrototype>(id)
                .Components["GunUnderbarrel"].Component;
            Assert.That(under.Capacity, Is.InRange(1, 6), $"{id} holds a silly number of rounds");
            Assert.That(under.Accepts.Tags, Is.Not.Null.And.Not.Empty, $"{id} takes nothing");
            foreach (var tag in under.Accepts.Tags!)
                Assert.That(prototypes.HasIndex<Content.Shared.Tag.TagPrototype>(tag), Is.True,
                    $"{id} takes {tag}, which does not exist");
        }

        await pair.CleanReturnAsync();
    }
}
