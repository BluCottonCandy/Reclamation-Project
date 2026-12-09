using System.Linq;
using System.Numerics;
using Content.Client._Misfits.TribalHunt.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Roles.Jobs;
using Content.Shared._Misfits.TribalHunt;
using Content.Shared.CombatMode;
using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Mind;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._ReclamationProject;

public sealed class PackHuntInteractionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task SelectDifficultyAfterStartPackHunt()
    {
        await Server.WaitPost(() =>
        {
            var minds = SEntMan.System<SharedMindSystem>();
            var mind = minds.CreateMind(ServerSession.UserId, "Tracker tester");
            SEntMan.System<JobSystem>().MindAddJob(mind, "PackBeastTamer");
            minds.TransferTo(mind, SPlayer);
            SEntMan.AddComponent(SPlayer, new TribalHuntParticipantComponent
            {
                TargetDepartment = "Pack",
                OpenTrackerAction = "ActionPackHuntTracker",
                StartMinorHuntAction = "ActionPackStartHunt",
            });
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new PerformTribalToggleHuntGuiActionEvent());
        });
        await RunTicks(8);
        var window = GetWindow<TribalHuntWindow>();
        var start = window.FindControl<Button>("StartPackButton");
        var choices = window.FindControl<BoxContainer>("TierChoices");
        Assert.That(start.VisibleInTree, Is.True);
        Assert.That(choices.VisibleInTree, Is.False);
        await ClickControl(start);
        foreach (var name in new[] { "EasyHunt", "MediumHunt", "HardHunt" })
            Assert.That(window.FindControl<Button>(name).VisibleInTree, Is.True);
        await ClickControl(window.FindControl<Button>("BackButton"));
        Assert.That(start.VisibleInTree, Is.True);

        // The hotbar action opens the same picker, even with the tracker already open.
        await Server.WaitPost(() =>
        {
            var launcher = SEntMan.GetComponent<TribalHuntParticipantComponent>(SPlayer).StartMinorHuntActionEntity;
            var action = SEntMan.GetComponent<InstantActionComponent>(launcher!.Value);
            var open = (PerformTribalToggleHuntGuiActionEvent) action.BaseEvent!;
            Assert.That(open.ChooseDifficulty, Is.True);
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, open);
        });
        await RunTicks(5);
        Assert.That(choices.VisibleInTree, Is.True);
        await ClickControl(window.FindControl<Button>("HardHunt"));
        await RunTicks(8);
        Assert.That(window.FindControl<Label>("StatusValue").Text, Does.Contain("Hard"));
        Assert.That(window.FindControl<Button>("JoinHuntButton").Disabled, Is.True, "Caller already joined.");
        Assert.That(choices.VisibleInTree || start.VisibleInTree, Is.False);
        await Client.WaitPost(window.Close);
    }

    [Test]
    public async Task ShooterSeesBoltTravelAndEmbedFromMagazine()
    {
        NetEntity gun = default, target = default;
        await Server.WaitPost(() =>
        {
            var origin = SEntMan.GetCoordinates(PlayerCoords);
            var crossbow = SEntMan.SpawnEntity("PackRepeatingCrossbow", origin);
            var mag = SEntMan.SpawnEntity("PackBoltMagazine", origin);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(crossbow, "gun_magazine", mag, null));
            Assert.That(HandSys.TryPickup(SPlayer, crossbow));
            gun = SEntMan.GetNetEntity(crossbow);
            target = SEntMan.GetNetEntity(SEntMan.SpawnEntity("MobHuman", origin.Offset(Vector2.UnitX * 7)));
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        // Equipping the crossbow starts its normal one-second firing cooldown.
        await RunSeconds(2);
        await Client.WaitPost(() =>
        {
            var aim = CEntMan.GetNetCoordinates(CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(target)).Coordinates);
            var system = CEntMan.System<Content.Client.Weapons.Ranged.Systems.GunSystem>();
            Assert.That(CEntMan.System<SharedCombatModeSystem>().IsInCombatMode(CPlayer), Is.True);
            Assert.That(system.TryGetGun(CPlayer, out var held, out _), Is.True);
            Assert.That(CEntMan.GetNetEntity(held), Is.EqualTo(gun));
            var predicted = system.ShootRequested(gun, aim, target, null, ClientSession);
            CEntMan.EntityNetManager!.SendSystemNetworkMessage(new RequestShootEvent
            {
                Gun = gun,
                Coordinates = aim,
                Target = target,
                Shot = predicted?.Select(uid => uid.Id).ToList(),
            });
        });

        NetEntity? flying = null, embedded = null;
        var samples = new System.Collections.Generic.List<string>();
        for (var i = 0; i < 45 && embedded == null; i++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                var bolts = CEntMan.EntityQueryEnumerator<EmbeddableProjectileComponent, SpriteComponent, MetaDataComponent>();
                while (bolts.MoveNext(out var uid, out var bolt, out var sprite, out var meta))
                {
                    if (meta.EntityPrototype?.ID == "PackCrossbowBolt" && i % 8 == 0)
                        samples.Add($"tick {i}: {CEntMan.GetComponent<TransformComponent>(uid).MapID}, world {CEntMan.System<SharedTransformSystem>().GetWorldPosition(uid)}, shooter {CEntMan.System<SharedTransformSystem>().GetWorldPosition(CPlayer)}, embedded {bolt.Target}, visible {sprite.Visible}/{sprite.ContainerOccluded}/{sprite[0].Visible}");
                    if (meta.EntityPrototype?.ID != "PackCrossbowBolt" || !sprite.Visible || sprite.ContainerOccluded
                        || !sprite[0].Visible || CEntMan.GetComponent<TransformComponent>(uid).MapID != MapId)
                        continue;
                    var xform = CEntMan.System<SharedTransformSystem>();
                    var distance = (xform.GetWorldPosition(uid) - xform.GetWorldPosition(CPlayer)).Length();
                    if (bolt.Target == null && distance > 0.5f && distance < 7)
                        flying = CEntMan.GetNetEntity(uid);
                    if (bolt.Target == CEntMan.GetEntity(target))
                        embedded = CEntMan.GetNetEntity(uid);
                }
            });
        }
        await Server.WaitPost(() =>
        {
            var g = SEntMan.GetEntity(gun);
            var info = new GetAmmoCountEvent();
            SEntMan.EventBus.RaiseLocalEvent(g, ref info);
            Assert.That(info.Count, Is.EqualTo(9), "The normal trigger request must consume a bolt.");
        });
        Assert.That(flying, Is.Not.Null, "The shooter must see the magazine bolt moving at gameplay speed. " + string.Join(" | ", samples));
        Assert.That(embedded, Is.EqualTo(flying), "The same visible bolt must stick in the target.");
    }
}
