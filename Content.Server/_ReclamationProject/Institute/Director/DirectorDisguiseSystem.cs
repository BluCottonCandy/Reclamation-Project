// #Reclamation Project - the Director's disguise (user, 2026-12-21). See DirectorDisguise.cs in Content.Shared.
using System.Linq;
using Content.Server.Forensics;
using Content.Server.IdentityManagement;
using Content.Server.PDA;
using Content.Server._ReclamationProject.Speech;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Actions;
using Content.Shared.Humanoid;
using Content.Shared.PDA;
using Content.Shared.Popups;
using Content.Shared.Preferences;
using Robust.Server.GameObjects;
using Content.Shared._NC.Speech.Synthesis;
using Content.Shared._NC.TTS;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.IdentityManagement;
using Content.Shared.IdentityManagement.Components;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute.Director;

public sealed partial class DirectorDisguiseSystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly ForensicsSystem _forensics = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly PdaSystem _pda = default!;
    [Dependency] private readonly IdentitySystem _identity = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly Content.Shared.Examine.ExamineSystemShared _examine = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private const float CopyRange = 8f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DirectorDisguiseComponent, MapInitEvent>(OnMapInit);
        // Institute members get the disguise when they join the network, after they have already spawned
        // (user, 2026-12-28), so the button has to be handed out then too.
        SubscribeLocalEvent<DirectorDisguiseComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<DirectorDisguiseComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DirectorDisguiseComponent, OpenDirectorDisguiseEvent>(OnOpen);
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseRandomMessage>((ent, comp, _) => RandomLook((ent, comp)));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseNameMessage>((ent, comp, args) => SetDisguiseName((ent, comp), args.Name));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseRevertMessage>((ent, comp, _) => Revert((ent, comp)));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseLookMessage>((ent, comp, args) => PickLook((ent, comp), args));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseRefreshMessage>((ent, comp, _) => SendState((ent, comp)));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseAccentMessage>((ent, comp, args) => PutOnAccent((ent, comp), args.Accent));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseBarkMessage>((ent, comp, args) => PutOnBark((ent, comp), args.Bark));
        InitializeSaved();
        InitializeProtected();
    }

    private void OnStartup(Entity<DirectorDisguiseComponent> ent, ref ComponentStartup args)
    {
        // Already up and walking around: this was handed to them mid-round, so MapInit is long past.
        if (ent.Comp.Action == null && MetaData(ent).EntityLifeStage >= EntityLifeStage.MapInitialized)
            _actions.AddAction(ent, ref ent.Comp.Action, ent.Comp.ActionProto);
    }

    private void OnMapInit(Entity<DirectorDisguiseComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.Action, ent.Comp.ActionProto);
        _ui.SetUi(ent.Owner, DirectorDisguiseUiKey.Key, new InterfaceData("DirectorDisguiseBoundUserInterface"));
    }

    private void OnShutdown(Entity<DirectorDisguiseComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.Action);
    }

    private void OnOpen(Entity<DirectorDisguiseComponent> ent, ref OpenDirectorDisguiseEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner)
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, DirectorDisguiseUiKey.Key, ent.Owner);
        SendState(ent);
    }

    private void SendState(Entity<DirectorDisguiseComponent> ent)
    {
        _ui.SetUiState(ent.Owner, DirectorDisguiseUiKey.Key,
            new DirectorDisguiseBoundUiState(Name(ent), ent.Comp.OriginalName, ent.Comp.Disguised, CopyablePeople(ent),
                SavedNames(ent), MaxSaved, Accents(), ent.Comp.Accent, Barks(), WornBark(ent)));
    }

    /// <summary>
    /// People close by the Director could pass for: they look human and nothing hides their face. The name is the one
    /// the Director sees on them.
    /// </summary>
    public List<DirectorDisguisePerson> CopyablePeople(EntityUid director)
    {
        var people = new List<DirectorDisguisePerson>();
        if (!TryComp<HumanoidAppearanceComponent>(director, out var own) || !_proto.TryIndex(own.Species, out var ownSpecies))
            return people;

        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(Transform(director).Coordinates, CopyRange))
        {
            if (other.Owner == director || !_proto.TryIndex(other.Comp.Species, out var species) ||
                species.SpriteSet != ownSpecies.SpriteSet || !_examine.InRangeUnOccluded(director, other.Owner, CopyRange))
                continue;
            var seen = new SeeIdentityAttemptEvent();
            RaiseLocalEvent(other.Owner, seen);
            if (seen.Cancelled || ShowsDirectorFace(other.Owner))
                continue;
            var known = _idCard.TryFindIdCard(other.Owner, out var id) && !string.IsNullOrWhiteSpace(id.Comp.FullName);
            people.Add(new DirectorDisguisePerson(GetNetEntity(other.Owner), Identity.Name(other.Owner, EntityManager, director), known));
        }
        return people.OrderBy(p => p.Name).ToList();
    }

    /// <summary>
    /// For the Institute's own lists (Overwatch, nanites, the tablet map): who a disguised member really is, so the
    /// Director never loses track of them.
    /// </summary>
    public string InstituteName(EntityUid uid)
    {
        var name = Name(uid);
        return TryComp<DirectorDisguiseComponent>(uid, out var disguise) && disguise.Disguised &&
               disguise.OriginalName is { } real && real != name
            ? Loc.GetString("institute-disguised-name", ("real", real), ("name", name))
            : name;
    }

    /// <summary>Another ability is about to change this person's face: keep their own look safe, and rename them and their IDs.</summary>
    public void OutsideChange(Entity<DirectorDisguiseComponent> ent, string name)
    {
        SaveOriginal(ent);
        ent.Comp.Disguised = true;
        ent.Comp.FaceChanged = true;
        Rename(ent, name);
    }

    /// <summary>The first time they change anything, remember who they really are.</summary>
    private void SaveOriginal(Entity<DirectorDisguiseComponent> ent)
    {
        if (ent.Comp.OriginalName != null)
            return;

        var humanoid = Comp<HumanoidAppearanceComponent>(ent);
        ent.Comp.OriginalProfile = humanoid.LastProfileLoaded ?? HumanoidCharacterProfile.DefaultWithSpecies(humanoid.Species);
        ent.Comp.OriginalName = Name(ent);
        ent.Comp.OriginalLook = DirectorDisguiseLook.From(humanoid, humanoid.Species, ent.Comp.OriginalName);
        ent.Comp.KnownNames.Add(ent.Comp.OriginalName);
        if (TryComp<DnaComponent>(ent, out var dna))
            ent.Comp.OriginalDna = dna.DNA;
        if (TryComp<FingerprintComponent>(ent, out var print))
            ent.Comp.OriginalFingerprint = print.Fingerprint;
    }

    /// <summary>A whole new random look, voice, name, DNA and fingerprints (still their own race).</summary>
    public bool RandomLook(Entity<DirectorDisguiseComponent> ent)
    {
        if (!TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return false;

        SaveOriginal(ent);
        var profile = HumanoidCharacterProfile.RandomWithSpecies(humanoid.Species);
        _humanoid.LoadProfile(ent, profile, humanoid);
        if (TryComp<DnaComponent>(ent, out var dna))
            dna.DNA = _forensics.GenerateDNA();
        if (TryComp<FingerprintComponent>(ent, out var print))
            print.Fingerprint = _forensics.GenerateFingerprint();
        ent.Comp.Disguised = true;
        ent.Comp.FaceChanged = true;
        Rename(ent, profile.Name);
        _popup.PopupEntity(Loc.GetString("director-disguise-new-look"), ent, ent);
        return true;
    }

    /// <summary>A look they picked: sex, hair, facial hair and colours. Keeps the name. Anything invalid is fixed up.</summary>
    public bool PickLook(Entity<DirectorDisguiseComponent> ent, DirectorDisguiseLookMessage look)
    {
        if (!TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return false;
        if (look.Sex is not (Sex.Male or Sex.Female or Sex.Unsexed))
            return false;
        if (IsDirectorsName(ent, CleanName(look.Name)))
            return Refuse(ent);

        SaveOriginal(ent);
        var profile = humanoid.LastProfileLoaded ?? HumanoidCharacterProfile.DefaultWithSpecies(humanoid.Species);
        var appearance = profile.Appearance
            .WithHairStyleName(look.Hair)
            .WithHairColor(look.HairColor)
            .WithFacialHairStyleName(look.FacialHair)
            .WithFacialHairColor(look.FacialHairColor ?? look.HairColor)
            .WithSkinColor(look.SkinColor)
            .WithEyeColor(look.EyeColor);
        if (look.Markings is { } markings)
            appearance = appearance.WithMarkings(markings);
        appearance = HumanoidCharacterAppearance.EnsureValid(appearance, humanoid.Species, look.Sex);
        profile = profile.WithSex(look.Sex).WithCharacterAppearance(appearance);
        if (IsDirectorsLook(ent, profile))
            return Refuse(ent);

        // Body options: everything is kept inside what the character editor allows for this race.
        var species = _proto.Index(humanoid.Species);
        if (look.Gender is { } gender && Enum.IsDefined(gender))
            profile = profile.WithGender(gender).WithDisplayPronouns(gender == profile.Gender ? profile.DisplayPronouns : null);
        if (look.Age is { } age)
            profile = profile.WithAge(Math.Clamp(age, species.MinAge, species.MaxAge));
        if (look.Height is { } height && float.IsFinite(height))
            profile = profile.WithHeight(Math.Clamp(height, species.MinHeight, species.MaxHeight));
        if (look.Width is { } width && float.IsFinite(width))
            profile = profile.WithWidth(Math.Clamp(width, species.MinWidth, species.MaxWidth));
        if (look.Voice is { } voice && _proto.TryIndex<TTSVoicePrototype>(voice, out var voiceProto) &&
            HumanoidCharacterProfile.CanHaveVoice(voiceProto, look.Sex))
            profile = profile.WithVoice(voice);
        if (look.BarkVoice is { } bark && _proto.HasIndex<Content.Shared._NC.Speech.Synthesis.BarkPrototype>(bark))
            profile = profile.WithBarkVoice(bark);
        if (look.Accent is { } accent)
            SetAccent(ent, accent);

        _humanoid.LoadProfile(ent, profile, humanoid);

        // Leaving their own look the first time also changes their DNA and fingerprints.
        if (!ent.Comp.Disguised)
        {
            if (TryComp<DnaComponent>(ent, out var dna))
                dna.DNA = _forensics.GenerateDNA();
            if (TryComp<FingerprintComponent>(ent, out var print))
                print.Fingerprint = _forensics.GenerateFingerprint();
        }
        ent.Comp.Disguised = true;
        ent.Comp.FaceChanged = true;
        if (!SetDisguiseName(ent, look.Name)) // empty = keep the name
        {
            _identity.QueueIdentityUpdate(ent);
            SendState(ent);
        }
        _popup.PopupEntity(Loc.GetString("director-disguise-new-look"), ent, ent);
        return true;
    }

    /// <summary>Every accent the picker can offer, plain speech first (user, 2026-12-28).</summary>
    public List<DirectorDisguiseChoice> Accents()
    {
        return _proto.EnumeratePrototypes<ReclamationAccentPrototype>()
            .OrderBy(a => a.Order)
            .ThenBy(a => Loc.GetString(a.Name))
            .Select(a => new DirectorDisguiseChoice(a.ID, Loc.GetString(a.Name)))
            .ToList();
    }

    /// <summary>The accent button in the disguise window: put one on right away (user, 2026-12-28).</summary>
    /// <summary>
    /// The Institute's own voices, their own first. They are not in character setup: this window is the only way
    /// anyone wears one (user, 2026-12-28).
    /// </summary>
    public List<DirectorDisguiseChoice> Barks()
    {
        var list = new List<DirectorDisguiseChoice> { new(string.Empty, Loc.GetString("director-disguise-bark-own")) };
        list.AddRange(_proto.EnumeratePrototypes<BarkPrototype>()
            .Where(b => b.Institute)
            .OrderBy(b => b.Name)
            .Select(b => new DirectorDisguiseChoice(b.ID, b.Name)));
        return list;
    }

    /// <summary>The Institute voice they speak with, or null when it is their own.</summary>
    public string? WornBark(Entity<DirectorDisguiseComponent> ent)
    {
        if (!TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return null;

        return _proto.TryIndex<BarkPrototype>(humanoid.BarkVoice, out var bark) && bark.Institute
            ? humanoid.BarkVoice.Id
            : null;
    }

    /// <summary>Put one of the Institute's voices on, or an empty id to go back to their own.</summary>
    public void PutOnBark(Entity<DirectorDisguiseComponent> ent, string? bark)
    {
        if (!TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return;

        ent.Comp.OriginalBark ??= humanoid.BarkVoice.Id;

        if (string.IsNullOrEmpty(bark))
        {
            _humanoid.SetBarkVoice(ent, ent.Comp.OriginalBark, humanoid);
            _popup.PopupEntity(Loc.GetString("director-disguise-bark-off"), ent, ent);
            SendState(ent);
            return;
        }

        // Only the Institute's own voices, so nobody picks a voice this window never offered.
        if (!_proto.TryIndex<BarkPrototype>(bark, out var proto) || !proto.Institute)
            return;

        _humanoid.SetBarkVoice(ent, bark, humanoid);
        _popup.PopupEntity(Loc.GetString("director-disguise-bark-on", ("bark", proto.Name)), ent, ent);
        SendState(ent);
    }

    public void PutOnAccent(Entity<DirectorDisguiseComponent> ent, string? accent)
    {
        SetAccent(ent, accent);
        _popup.PopupEntity(
            ent.Comp.Accent is { } worn && _proto.TryIndex<ReclamationAccentPrototype>(worn, out var proto)
                ? Loc.GetString("director-disguise-accent-on", ("accent", Loc.GetString(proto.Name)))
                : Loc.GetString("director-disguise-accent-off"),
            ent, ent);
        SendState(ent);
    }

    /// <summary>
    /// Put an accent on them, or take the one they have off. Null or an accent with nothing in it is plain speech.
    /// </summary>
    public void SetAccent(Entity<DirectorDisguiseComponent> ent, string? accent)
    {
        if (accent != null && !_proto.HasIndex<ReclamationAccentPrototype>(accent))
            return;

        if (ent.Comp.Accent is { } old && _proto.TryIndex<ReclamationAccentPrototype>(old, out var worn))
            EntityManager.RemoveComponents(ent, worn.Components);

        ent.Comp.Accent = null;
        if (accent == null || !_proto.TryIndex<ReclamationAccentPrototype>(accent, out var put))
            return;

        if (put.Components.Count > 0)
        {
            EntityManager.AddComponents(ent, put.Components);
            ent.Comp.Accent = accent;
        }
    }

    /// <summary>Plain text only, same length limit as a character name.</summary>
    private static string CleanName(string name)
    {
        name = new string(name.Where(c => !char.IsControl(c) && c != '[' && c != ']').ToArray()).Trim();
        return name.Length > HumanoidCharacterProfile.MaxNameLength ? name[..HumanoidCharacterProfile.MaxNameLength].Trim() : name;
    }

    /// <summary>Go by this name (the look stays as it is).</summary>
    public bool SetDisguiseName(Entity<DirectorDisguiseComponent> ent, string name)
    {
        name = CleanName(name);
        if (name.Length == 0)
            return false;
        if (IsDirectorsName(ent, name))
            return Refuse(ent);

        SaveOriginal(ent);
        ent.Comp.Disguised = name != ent.Comp.OriginalName || ent.Comp.Disguised;
        Rename(ent, name);
        return true;
    }

    /// <summary>Back to their own look, voice, name, DNA and fingerprints. Always works.</summary>
    public bool Revert(Entity<DirectorDisguiseComponent> ent)
    {
        if (ent.Comp.OriginalName is not { } name)
        {
            SendState(ent);
            return false;
        }

        if (ent.Comp.OriginalProfile is { } profile && TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            _humanoid.LoadProfile(ent, profile, humanoid);
        if (ent.Comp.OriginalDna is { } originalDna && TryComp<DnaComponent>(ent, out var dna))
            dna.DNA = originalDna;
        if (TryComp<FingerprintComponent>(ent, out var print))
            print.Fingerprint = ent.Comp.OriginalFingerprint;
        ent.Comp.Disguised = false;
        ent.Comp.FaceChanged = false;
        SetAccent(ent, null);
        if (ent.Comp.OriginalBark is { } ownBark && TryComp<HumanoidAppearanceComponent>(ent, out var voice))
            _humanoid.SetBarkVoice(ent, ownBark, voice);
        Rename(ent, name);
        _popup.PopupEntity(Loc.GetString("director-disguise-back"), ent, ent);
        return true;
    }

    /// <summary>Change their name, and every ID and PDA they carry that shows one of their names.</summary>
    private void Rename(Entity<DirectorDisguiseComponent> ent, string name)
    {
        ent.Comp.KnownNames.Add(name);
        _metaData.SetEntityName(ent, name);

        foreach (var item in AllCarried(ent))
        {
            if (TryComp<IdCardComponent>(item, out var id) && (id.FullName == null || ent.Comp.KnownNames.Contains(id.FullName)))
                _idCard.TryChangeFullName(item, name, id);
            if (TryComp<PdaComponent>(item, out var pda) && (pda.OwnerName == null || ent.Comp.KnownNames.Contains(pda.OwnerName)))
                _pda.SetOwner(item, pda, name);
        }

        _identity.QueueIdentityUpdate(ent);
        SendState(ent);
    }

    /// <summary>Everything on them: worn, in hands, in pockets, in bags, the ID in a PDA, and so on.</summary>
    public List<EntityUid> AllCarried(EntityUid body)
    {
        var found = new List<EntityUid>();
        var queue = new Queue<EntityUid>();
        queue.Enqueue(body);
        while (queue.Count > 0 && found.Count < 2000)
        {
            var current = queue.Dequeue();
            if (TerminatingOrDeleted(current) || !TryComp<ContainerManagerComponent>(current, out var manager))
                continue;
            foreach (var container in manager.Containers.Values)
            {
                // Some containers (an empty slot not set up yet) have no list at all.
                if (container?.ContainedEntities is not { } contents)
                    continue;
                foreach (var contained in contents)
                {
                    found.Add(contained);
                    queue.Enqueue(contained);
                }
            }
        }
        return found;
    }
}
