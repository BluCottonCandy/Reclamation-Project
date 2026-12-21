// #Reclamation Project - the Director's disguise (user, 2026-12-21). See DirectorDisguise.cs in Content.Shared.
using System.Linq;
using Content.Server.Forensics;
using Content.Server.IdentityManagement;
using Content.Server.PDA;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Actions;
using Content.Shared.Humanoid;
using Content.Shared.PDA;
using Content.Shared.Popups;
using Content.Shared.Preferences;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;

namespace Content.Server._ReclamationProject.Institute.Director;

public sealed class DirectorDisguiseSystem : EntitySystem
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

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DirectorDisguiseComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<DirectorDisguiseComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DirectorDisguiseComponent, OpenDirectorDisguiseEvent>(OnOpen);
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseRandomMessage>((ent, comp, _) => RandomLook((ent, comp)));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseNameMessage>((ent, comp, args) => SetDisguiseName((ent, comp), args.Name));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseRevertMessage>((ent, comp, _) => Revert((ent, comp)));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseLookMessage>((ent, comp, args) => PickLook((ent, comp), args));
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
            new DirectorDisguiseBoundUiState(Name(ent), ent.Comp.OriginalName, ent.Comp.Disguised));
    }

    /// <summary>The first time they change anything, remember who they really are.</summary>
    private void SaveOriginal(Entity<DirectorDisguiseComponent> ent)
    {
        if (ent.Comp.OriginalName != null)
            return;

        var humanoid = Comp<HumanoidAppearanceComponent>(ent);
        ent.Comp.OriginalProfile = humanoid.LastProfileLoaded ?? HumanoidCharacterProfile.DefaultWithSpecies(humanoid.Species);
        ent.Comp.OriginalName = Name(ent);
        ent.Comp.KnownNames.Add(ent.Comp.OriginalName);
        if (TryComp<DnaComponent>(ent, out var dna))
            ent.Comp.OriginalDna = dna.DNA;
        if (TryComp<FingerprintComponent>(ent, out var print))
            ent.Comp.OriginalFingerprint = print.Fingerprint;
    }

    /// <summary>A whole new random look, voice, name, DNA and fingerprints (still the Director race).</summary>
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

        SaveOriginal(ent);
        var profile = humanoid.LastProfileLoaded ?? HumanoidCharacterProfile.DefaultWithSpecies(humanoid.Species);
        var appearance = profile.Appearance
            .WithHairStyleName(look.Hair)
            .WithHairColor(look.HairColor)
            .WithFacialHairStyleName(look.FacialHair)
            .WithFacialHairColor(look.HairColor)
            .WithSkinColor(look.SkinColor)
            .WithEyeColor(look.EyeColor);
        appearance = HumanoidCharacterAppearance.EnsureValid(appearance, humanoid.Species, look.Sex);
        profile = profile.WithSex(look.Sex).WithCharacterAppearance(appearance);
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
        _identity.QueueIdentityUpdate(ent);
        SendState(ent);
        _popup.PopupEntity(Loc.GetString("director-disguise-new-look"), ent, ent);
        return true;
    }

    /// <summary>Go by this name (the look stays as it is).</summary>
    public bool SetDisguiseName(Entity<DirectorDisguiseComponent> ent, string name)
    {
        // Plain text only, same length limit as a character name.
        name = new string(name.Where(c => !char.IsControl(c) && c != '[' && c != ']').ToArray()).Trim();
        if (name.Length > HumanoidCharacterProfile.MaxNameLength)
            name = name[..HumanoidCharacterProfile.MaxNameLength].Trim();
        if (name.Length == 0)
            return false;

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
