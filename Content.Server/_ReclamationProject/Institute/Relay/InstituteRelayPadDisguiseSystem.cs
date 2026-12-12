// #Reclamation Project - relay pad disguise (right-click, Institute only) and Institute-only examine lines.
using Content.Server._Misfits.WastelandMap;
using Content.Shared._ReclamationProject.Institute.Relay;
using Content.Shared.Examine;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Institute.Relay;

public sealed class InstituteRelayPadDisguiseSystem : EntitySystem
{
    private static readonly VerbCategory DisguiseCategory = new("institute-pad-disguise-category", "/Textures/Interface/VerbIcons/refresh.svg.192dpi.png");

    [Dependency] private readonly WastelandMapSystem _map = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly PointLightSystem _light = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InstituteRelayPadDisguiseComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<InstituteSecretExamineComponent, ExaminedEvent>(OnExamined);
    }

    private void OnVerbs(Entity<InstituteRelayPadDisguiseComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !_map.IsInstituteTracked(args.User))
            return;

        var priority = 0;
        foreach (var option in ent.Comp.Options)
        {
            if (option == ent.Comp.Disguise || !_proto.TryIndex(option, out var proto))
                continue;

            var id = option;
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("institute-pad-disguise-as", ("name", proto.Name)),
                Category = DisguiseCategory,
                Priority = priority--,
                Act = () => SetDisguise(ent, id),
            });
        }

        if (ent.Comp.Disguise != null)
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("institute-pad-disguise-remove"),
                Category = DisguiseCategory,
                Priority = priority - 1,
                Act = () => SetDisguise(ent, null),
            });
        }
    }

    /// <summary>Disguise the pad as that prototype (looks, name, description), or null for its real look.</summary>
    public void SetDisguise(Entity<InstituteRelayPadDisguiseComponent> ent, EntProtoId? disguise)
    {
        var own = MetaData(ent).EntityPrototype;
        EntityPrototype? look = null;
        if (disguise is { } id && !_proto.TryIndex(id, out look))
            return;

        ent.Comp.Disguise = disguise;
        Dirty(ent);

        var source = look ?? own;
        if (source != null)
        {
            _meta.SetEntityName(ent, source.Name);
            _meta.SetEntityDescription(ent, source.Description);
        }

        _light.SetEnabled(ent, disguise == null);
    }

    private void OnExamined(Entity<InstituteSecretExamineComponent> ent, ref ExaminedEvent args)
    {
        if (_map.IsInstituteTracked(args.Examiner))
            args.PushMarkup(Loc.GetString(ent.Comp.Text), -1);
    }
}
