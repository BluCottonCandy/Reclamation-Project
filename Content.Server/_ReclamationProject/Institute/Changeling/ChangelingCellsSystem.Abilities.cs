using System.Linq;
using Content.Server._ReclamationProject.Cryptids;
using Content.Server._ReclamationProject.Institute.Director;
using Content.Server._ReclamationProject.SkinWalker;
using Content.Server.Ghost.Roles.Components;
using Content.Server.IdentityManagement;
using Content.Server.Polymorph.Systems;
using Content.Shared._NC.TTS;
using Content.Shared._ReclamationProject.Institute.Changeling;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared._ReclamationProject.SkinWalker;
using Content.Shared.Actions;
using Content.Shared.Chat;
using Content.Shared.Cuffs;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage;
using Content.Shared.Humanoid;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Polymorph;
using Content.Shared.Popups;
using Content.Shared.Speech.Muting;
using Content.Shared.StatusEffect;
using Content.Shared.Stunnable;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute.Changeling;

public sealed partial class ChangelingCellsSystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly PolymorphSystem _morph = default!;
    [Dependency] private readonly SharedCuffableSystem _cuffs = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly DrugResistanceSystem _resist = default!;

    private static readonly SoundSpecifier AcidSound = new SoundPathSpecifier("/Audio/Effects/Fluids/splat.ogg");

    private void InitializeAbilities()
    {
        SubscribeLocalEvent<ChangelingAdaptationsComponent, ChangelingVoiceEvent>(OnVoice);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, ChangelingAcidEvent>(OnAcid);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, ChangelingStealFaceEvent>(OnStealFace);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, ChangelingMuteStingEvent>(OnMute);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, ChangelingSlowStingEvent>(OnSlow);
        // #Reclamation Project - the injector gets the Shapeshifter's older stings too (user, 2026-12-24).
        SubscribeLocalEvent<ChangelingAdaptationsComponent, SkinWalkerStingEvent>(OnSedate);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, SkinWalkerBlindingStingEvent>(OnBlind);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, SkinWalkerPoisonStingEvent>(OnPoison);
        SubscribeLocalEvent<ChangelingAdaptationsComponent, TransformSpeakerNameEvent>(OnSpeakerName, after: new[] { typeof(IdentitySystem) });
        SubscribeLocalEvent<ChangelingAdaptationsComponent, TransformSpeakerVoiceEvent>(OnSpeakerVoice);
    }

    // ---------------------------------------------------------------- voice

    private void OnVoice(Entity<ChangelingAdaptationsComponent> ent, ref ChangelingVoiceEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;
        args.Handled = true;

        if (args.Target == ent.Owner)
        {
            ent.Comp.VoiceName = null;
            ent.Comp.VoiceId = null;
            _popup.PopupEntity(Loc.GetString("changeling-cells-voice-off"), ent, ent);
            return;
        }

        if (!HasComp<HumanoidAppearanceComponent>(args.Target))
            return;
        ent.Comp.VoiceName = Name(args.Target);
        ent.Comp.VoiceId = CompOrNull<TTSComponent>(args.Target)?.VoicePrototypeId?.Id;
        _popup.PopupEntity(Loc.GetString("changeling-cells-voice-on", ("name", ent.Comp.VoiceName)), ent, ent);
    }

    private void OnSpeakerName(Entity<ChangelingAdaptationsComponent> ent, ref TransformSpeakerNameEvent args)
    {
        if (ent.Comp.VoiceName is { } name)
            args.VoiceName = name;
    }

    private void OnSpeakerVoice(Entity<ChangelingAdaptationsComponent> ent, ref TransformSpeakerVoiceEvent args)
    {
        if (ent.Comp.VoiceId is { } voice)
            args.VoiceId = voice;
    }

    // ---------------------------------------------------------------- acid

    private void OnAcid(Entity<ChangelingAdaptationsComponent> ent, ref ChangelingAcidEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || _mobs.IsDead(ent))
            return;

        var free = MeltCuffs(ent);
        if (TryComp<PullableComponent>(ent, out var pull) && pull.Puller is { } puller)
        {
            _stun.TryParalyze(puller, TimeSpan.FromSeconds(3), true);
            _popup.PopupEntity(Loc.GetString("changeling-cells-acid-hit"), puller, puller, PopupType.LargeCaution);
            free = true;
        }

        if (!free)
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-acid-nothing"), ent, ent);
            return;
        }

        args.Handled = true;
        _audio.PlayPvs(AcidSound, ent);
        _popup.PopupEntity(Loc.GetString("changeling-cells-acid", ("name", Name(ent))), ent, PopupType.MediumCaution);
    }

    private bool MeltCuffs(EntityUid uid)
    {
        if (!TryComp<CuffableComponent>(uid, out var cuffable))
            return false;
        var cuffs = _cuffs.GetAllCuffs(cuffable).ToArray();
        foreach (var cuff in cuffs)
        {
            _cuffs.Uncuff(uid, null, cuff, cuffable);
            QueueDel(cuff);
        }
        return cuffs.Length > 0;
    }

    // ---------------------------------------------------------------- stings

    private EntityUid? Sting(Entity<ChangelingAdaptationsComponent> ent, string ability, EntityTargetActionEvent args) =>
        ent.Comp.Actions.TryGetValue(ability, out var action)
            ? _shifters.TrySting(ent, action, args, "SkinWalkerBlindingStingDose")
            : null;

    private void OnStealFace(Entity<ChangelingAdaptationsComponent> ent, ref ChangelingStealFaceEvent args)
    {
        // A Shapeshifter keeps faces with their real body, and can only wear plain Humans.
        var predator = CompOrNull<SkinWalkerPredatorComponent>(AwayFrom(ent) ?? ent);
        if (!TryComp<HumanoidAppearanceComponent>(args.Target, out var body) ||
            (predator is { Evolved: false } ? body.Species.Id != "Human" : !HumanLooking(body)))
        {
            _popup.PopupEntity(Loc.GetString("changeling-cells-face-wrong"), ent, ent);
            return;
        }
        if (Sting(ent, "StealFace", args) is not { } target)
            return;
        var learned = predator != null ? _shifters.Remember(predator, target)
            : TryComp<ChangelingCellsComponent>(ent, out var cells) && Remember(cells.State, target);
        _popup.PopupEntity(Loc.GetString(learned ? "skin-walker-face" : "changeling-cells-face-known"), ent, ent);
    }

    private void OnMute(Entity<ChangelingAdaptationsComponent> ent, ref ChangelingMuteStingEvent args)
    {
        if (Sting(ent, "Mute", args) is { } target)
            _status.TryAddStatusEffect<MutedComponent>(target, "Muted", TimeSpan.FromSeconds(30) * _resist.StingMultiplier(target), true);
    }

    private void OnSlow(Entity<ChangelingAdaptationsComponent> ent, ref ChangelingSlowStingEvent args)
    {
        if (Sting(ent, "Slow", args) is { } target)
            _stun.TrySlowdown(target, TimeSpan.FromSeconds(15) * _resist.StingMultiplier(target), true, 0.4f, 0.4f);
    }

    // The normal Shapeshifter doesn't have these actions here, so its own system answers for it.
    private void OnSedate(Entity<ChangelingAdaptationsComponent> ent, ref SkinWalkerStingEvent args)
    {
        if (ent.Comp.Actions.TryGetValue("Sedate", out var action))
            _shifters.TrySting(ent, action, args, "SkinWalkerStingDose");
    }

    private void OnPoison(Entity<ChangelingAdaptationsComponent> ent, ref SkinWalkerPoisonStingEvent args)
    {
        if (ent.Comp.Actions.TryGetValue("Poison", out var action))
            _shifters.TrySting(ent, action, args, "SkinWalkerPoisonStingDose");
    }

    private void OnBlind(Entity<ChangelingAdaptationsComponent> ent, ref SkinWalkerBlindingStingEvent args)
    {
        if (ent.Comp.Actions.TryGetValue("Blind", out var action))
            _shifters.BlindTarget(ent, action, args);
    }

    // ---------------------------------------------------------------- changing shape

    private void OnShift(Entity<ChangelingCellsComponent> ent, ref SkinWalkerShiftEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !_mobs.IsAlive(ent) || ent.Comp.Implant is not { } implant)
            return;
        args.Handled = true;
        _ui.TryOpenUi(implant, FaceWheelKey.Choose, ent);
    }

    internal string FormName(string prototype) => _proto.TryIndex<EntityPrototype>(prototype, out var found) ? found.Name : prototype;

    private string[] Shapes(ChangelingState state) =>
        state.Faces.Select(face => face.Name).Concat(state.Forms.Select(FormName)).ToArray();

    private void OnWheel(Entity<ChangelingGlandComponent> ent, ref FaceRequest args)
    {
        var uid = args.Actor;
        if (!_ui.IsUiOpen(ent.Owner, FaceWheelKey.Choose, uid) || !_mobs.IsAlive(uid) ||
            !TryComp<ChangelingCellsComponent>(uid, out var cells) || cells.Implant != ent.Owner)
            return;

        if (args.Index >= 0 && ChooseShape((uid, cells), args.Index, args.Name, args.Forget) && !args.Forget)
        {
            _ui.CloseUi(ent.Owner, FaceWheelKey.Choose, uid);
            return;
        }

        _ui.ServerSendUiMessage(ent.Owner, FaceWheelKey.Choose, new FaceWheelPage(Shapes(cells.State), cells.State.Current), uid);
    }

    public bool ChooseShape(Entity<ChangelingCellsComponent> ent, int index, string name, bool forget)
    {
        var state = ent.Comp.State;
        var shapes = Shapes(state);
        // A stale wheel must never pick or delete the wrong shape.
        if ((uint) index >= (uint) shapes.Length || shapes[index] != name || forget && index == 0)
            return false;

        if (index >= state.Faces.Count)
        {
            var form = state.Forms[index - state.Faces.Count];
            if (forget)
                return state.Forms.Remove(form);
            return BecomeCreature(ent, form) != null;
        }

        if (forget)
        {
            state.Faces.RemoveAt(index);
            if (index != state.Current)
            {
                if (index < state.Current)
                    state.Current--;
                return true;
            }
            index = 0;
        }

        state.Current = index;
        var face = state.Faces[index];
        var before = Name(ent);
        // The Director's own look stays saved, and their ID cards follow the new name.
        if (TryComp<DirectorDisguiseComponent>(ent, out var disguise))
            EntityManager.System<DirectorDisguiseSystem>().OutsideChange((ent, disguise), face.Name);
        _shifters.ApplyFace(ent, face);
        _audio.PlayPvs(Shift, ent);
        _popup.PopupEntity(Loc.GetString("changeling-cells-face-seen", ("before", before), ("after", face.Name)), ent,
            Filter.PvsExcept(ent), true, PopupType.MediumCaution);
        return true;
    }

    /// <summary>Their body waits, untouched, until they change back, are badly hurt, or the creature dies.</summary>
    public EntityUid? BecomeCreature(EntityUid ent, string prototype)
    {
        if (!_mobs.IsAlive(ent) || !_proto.HasIndex<EntityPrototype>(prototype))
            return null;

        var creature = _morph.PolymorphEntity(ent, new PolymorphConfiguration
        {
            Entity = new EntProtoId(prototype),
            TransferDamage = true,
            Inventory = PolymorphInventoryChange.None,
            RevertOnCrit = true,
            RevertOnDeath = true,
            PolymorphSound = Shift,
            ExitPolymorphSound = Shift,
            PolymorphPopup = "changeling-cells-form-seen",
            ExitPolymorphPopup = "changeling-cells-form-back",
        });
        if (creature is not { } form)
            return null;

        // Some creatures are ghost roles. This one is taken.
        RemComp<GhostTakeoverAvailableComponent>(form);
        RemComp<GhostRoleComponent>(form);
        FinishForm(ent, form);
        return form;
    }
}
