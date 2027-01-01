using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Shared._ReclamationProject.Letters;

/// <summary>Sealing and tearing open letters. While sealed nothing goes in or out.</summary>
public sealed class LetterSystem : EntitySystem
{
    private static readonly SoundSpecifier TearSound = new SoundPathSpecifier("/Audio/Effects/unwrap.ogg");

    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<LetterComponent, ComponentStartup>((uid, comp, _) => _appearance.SetData(uid, LetterVisuals.State, comp.State));
        SubscribeLocalEvent<LetterComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<LetterComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<LetterComponent, LetterTearDoAfterEvent>(OnTorn);
        SubscribeLocalEvent<LetterComponent, StorageInteractAttemptEvent>(OnStorage);
        SubscribeLocalEvent<LetterComponent, ContainerIsInsertingAttemptEvent>(OnInserting);
        SubscribeLocalEvent<LetterComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<LetterComponent, EntRemovedFromContainerMessage>(OnTakenOut);
    }

    /// <summary>
    /// A sealed letter holds the fuse of anything inside it, so a pulled pin can be posted instead of going off in
    /// the sender's hands (user, 2026-12-27). A burning fuse is fire, not a timer, so dynamite still burns down.
    /// </summary>
    private void HoldFuses(Entity<LetterComponent> ent, bool held)
    {
        if (!TryComp<StorageComponent>(ent, out var storage))
            return;

        foreach (var item in storage.Container.ContainedEntities)
        {
            if (held)
                EnsureComp<HeldFuseComponent>(item);
            else
                RemComp<HeldFuseComponent>(item);
        }
    }

    /// <summary>However it leaves the letter - torn open, burned or blown apart - its fuse runs again.</summary>
    private void OnTakenOut(Entity<LetterComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (!TerminatingOrDeleted(args.Entity))
            RemComp<HeldFuseComponent>(args.Entity);
    }

    public void SetState(Entity<LetterComponent> ent, LetterState state)
    {
        ent.Comp.State = state;
        Dirty(ent);
        _appearance.SetData(ent, LetterVisuals.State, state);
        HoldFuses(ent, state == LetterState.Sealed);
        if (state == LetterState.Sealed)
            _ui.CloseUi(ent.Owner, StorageComponent.StorageUiKey.Key);
    }

    private void OnVerbs(Entity<LetterComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.Hands == null)
            return;

        var user = args.User;
        if (ent.Comp.State == LetterState.Open)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("letter-verb-seal"),
                Priority = 5,
                Act = () =>
                {
                    if (ent.Comp.State != LetterState.Open)
                        return;
                    SetState(ent, LetterState.Sealed);
                    _popup.PopupClient(Loc.GetString("letter-sealed"), ent, user);
                },
            });
        }
        else if (ent.Comp.State == LetterState.Sealed)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("letter-verb-tear"),
                Priority = 5,
                Act = () => StartTearing(ent, user),
            });
        }
    }

    private void OnUse(Entity<LetterComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || ent.Comp.State != LetterState.Sealed)
            return;
        args.Handled = true;
        StartTearing(ent, args.User);
    }

    private void StartTearing(Entity<LetterComponent> ent, EntityUid user)
    {
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.TearTime, new LetterTearDoAfterEvent(), ent, ent, ent)
        {
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnTorn(Entity<LetterComponent> ent, ref LetterTearDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.State != LetterState.Sealed)
            return;
        args.Handled = true;
        SetState(ent, LetterState.Torn);
        _audio.PlayPredicted(TearSound, ent, args.User);
        _ui.TryOpenUi(ent.Owner, StorageComponent.StorageUiKey.Key, args.User);
    }

    private void OnStorage(Entity<LetterComponent> ent, ref StorageInteractAttemptEvent args)
    {
        if (ent.Comp.State == LetterState.Sealed)
            args.Cancelled = true;
    }

    private void OnInserting(Entity<LetterComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (ent.Comp.State == LetterState.Sealed)
            args.Cancel();
    }

    // Paper lies flat. Anything thicker can be felt through the envelope.
    private void OnExamined(Entity<LetterComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString($"letter-examine-{ent.Comp.State.ToString().ToLowerInvariant()}"));
        if (!ent.Comp.ShowsThickness || ent.Comp.State != LetterState.Sealed || !TryComp<StorageComponent>(ent, out var storage))
            return;
        foreach (var item in storage.Container.ContainedEntities)
        {
            if (!TryComp<ItemComponent>(item, out var size) || size.Size == "Tiny")
                continue;
            args.PushMarkup(Loc.GetString("letter-examine-bulky"));
            return;
        }
    }
}
