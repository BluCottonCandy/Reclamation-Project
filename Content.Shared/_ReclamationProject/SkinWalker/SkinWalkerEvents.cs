using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.SkinWalker;

public sealed partial class SkinWalkerFeedEvent : EntityTargetActionEvent;
public sealed partial class SkinWalkerShiftEvent : InstantActionEvent;
public sealed partial class SkinWalkerShopEvent : InstantActionEvent;
public sealed partial class SkinWalkerCentaurEvent : InstantActionEvent;
public sealed partial class SkinWalkerDeerEvent : InstantActionEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyDeerEvent : EntityEventArgs;

public sealed partial class SkinWalkerWakeEvent : InstantActionEvent;
public sealed partial class SkinWalkerRegrowEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class SkinWalkerRegrowCompleteEvent : SimpleDoAfterEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyRegrowEvent : EntityEventArgs;

public sealed partial class SkinWalkerBlindingStingEvent : EntityTargetActionEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyBlindingStingEvent : EntityEventArgs;

public sealed partial class SkinWalkerPoisonStingEvent : EntityTargetActionEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyPoisonStingEvent : EntityEventArgs;

public sealed partial class SkinWalkerStingEvent : EntityTargetActionEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyStingEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyEvolutionEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyChameleonEvent : EntityEventArgs;

[Serializable, NetSerializable]
public enum FaceWheelKey : byte { Choose }

[Serializable, NetSerializable]
public sealed class FaceRequest(int index = -1, string name = "", bool forget = false) : BoundUserInterfaceMessage
{
    public readonly int Index = index;
    public readonly string Name = name;
    public readonly bool Forget = forget;
}

[Serializable, NetSerializable]
public sealed class FaceWheelPage(string[] names, int current) : BoundUserInterfaceMessage
{
    public readonly string[] Names = names;
    public readonly int Current = current;
}

[Serializable, NetSerializable]
public sealed partial class SkinWalkerWindupEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class SkinWalkerConsumeEvent : SimpleDoAfterEvent;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyBladeEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyRegenerationEvent : EntityEventArgs;

[DataDefinition, Serializable, NetSerializable]
public sealed partial class SkinWalkerBuyArmorEvent : EntityEventArgs;

[RegisterComponent, Robust.Shared.GameStates.NetworkedComponent]
public sealed partial class SkinWalkerCrawlComponent : Component;

[RegisterComponent, Robust.Shared.GameStates.NetworkedComponent]
public sealed partial class SkinWalkerFeigningComponent : Component;

public sealed class SkinWalkerFeigningSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SkinWalkerFeigningComponent, Content.Shared.Movement.Events.UpdateCanMoveEvent>(
            (Entity<SkinWalkerFeigningComponent> ent, ref Content.Shared.Movement.Events.UpdateCanMoveEvent args) => args.Cancel());
        SubscribeLocalEvent<SkinWalkerFeigningComponent, Content.Shared.Standing.StandAttemptEvent>(
            (uid, comp, args) => args.Cancel());
        SubscribeLocalEvent<SkinWalkerFeigningComponent, Content.Shared.Speech.SpeakAttemptEvent>(
            (uid, comp, args) => args.Cancel());
        SubscribeLocalEvent<SkinWalkerFeigningComponent, Content.Shared.Mobs.Systems.BeforeMobStateChangedEvent>(
            (Entity<SkinWalkerFeigningComponent> ent, ref Content.Shared.Mobs.Systems.BeforeMobStateChangedEvent args) =>
            {
                // Healing cannot wake the player. Lethal damage can still kill them.
                if (args.NewState != Content.Shared.Mobs.MobState.Dead)
                    args.Cancelled = true;
            });
    }
}

[RegisterComponent, Robust.Shared.GameStates.NetworkedComponent]
public sealed partial class StingBlindnessComponent : Component;

public sealed class StingBlindnessSystem : EntitySystem
{
    [Dependency] private readonly Content.Shared.Eye.Blinding.Systems.BlindableSystem _eyes = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StingBlindnessComponent, ComponentStartup>(OnStart);
        SubscribeLocalEvent<StingBlindnessComponent, ComponentShutdown>(OnStop);
        SubscribeLocalEvent<StingBlindnessComponent, Content.Shared.Eye.Blinding.Systems.CanSeeAttemptEvent>(OnSee);
    }

    private void OnStart(EntityUid uid, StingBlindnessComponent component, ComponentStartup args) =>
        _eyes.UpdateIsBlind(uid);

    private void OnStop(EntityUid uid, StingBlindnessComponent component, ComponentShutdown args) =>
        _eyes.UpdateIsBlind(uid);

    private void OnSee(EntityUid uid, StingBlindnessComponent component, Content.Shared.Eye.Blinding.Systems.CanSeeAttemptEvent args)
    {
        if (component.LifeStage <= ComponentLifeStage.Running)
            args.Cancel();
    }
}
