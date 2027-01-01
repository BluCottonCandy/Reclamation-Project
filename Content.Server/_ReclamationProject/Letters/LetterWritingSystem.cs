using Content.Server.Administration;
using Content.Server.Paper;
using Content.Shared._ReclamationProject.Letters;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Letters;

/// <summary>#Reclamation Project - writing on letters and gift tags with a pen, and folding paper into an envelope.</summary>
public sealed class LetterWritingSystem : EntitySystem
{
    private const string Envelope = "ReclamationLetter";

    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly QuickDialogSystem _dialog = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly TagSystem _tag = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<WritableTagComponent, InteractUsingEvent>(OnPen, before: new[] { typeof(SharedStorageSystem) });
        SubscribeLocalEvent<WritableTagComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<FoldsIntoLetterComponent, GetVerbsEvent<AlternativeVerb>>(OnFoldVerb);
    }

    private void OnPen(Entity<WritableTagComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tag.HasTag(args.Used, "Write") || !TryComp<ActorComponent>(args.User, out var actor))
            return;

        args.Handled = true;
        var user = args.User;
        var pen = args.Used;
        _dialog.OpenDialog(actor.PlayerSession, Loc.GetString("letter-write-title"),
            Loc.GetString("letter-write-prompt", ("max", ent.Comp.MaxLength)), (string text) =>
            {
                if (!TerminatingOrDeleted(ent) && !TerminatingOrDeleted(user) && _hands.IsHolding(user, pen)
                    && _interaction.InRangeAndAccessible(user, ent.Owner))
                    Write(ent, user, text);
            });
    }

    public void Write(Entity<WritableTagComponent> ent, EntityUid user, string text)
    {
        text = text.Replace('\n', ' ').Trim();
        if (text.Length > ent.Comp.MaxLength)
            text = text[..ent.Comp.MaxLength];
        ent.Comp.Text = text;
        _log.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(user):user} wrote \"{text}\" on {ToPrettyString(ent):target}");
    }

    private void OnExamined(Entity<WritableTagComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange && ent.Comp.Text.Length > 0)
            args.PushMarkup(Loc.GetString("letter-examine-text", ("text", FormattedMessage.EscapeText(ent.Comp.Text))));
    }

    private void OnFoldVerb(Entity<FoldsIntoLetterComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.Hands == null || !IsBlank(ent))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("letter-verb-fold"),
            Act = () => Fold(ent, user),
        });
    }

    private bool IsBlank(EntityUid uid)
        => MetaData(uid).EntityPrototype?.ID == "Paper" && TryComp<PaperComponent>(uid, out var paper)
           && string.IsNullOrWhiteSpace(paper.PaperContent) && paper.StampedBy.Count == 0;

    public EntityUid? Fold(EntityUid paper, EntityUid user)
    {
        if (TerminatingOrDeleted(paper) || !IsBlank(paper))
            return null;

        var letter = Spawn(Envelope, Transform(user).Coordinates);
        if (_containers.TryGetContainingContainer((paper, null, null), out var container))
            _containers.Remove(paper, container);
        Del(paper);
        _hands.PickupOrDrop(user, letter);
        return letter;
    }
}
