using Content.Server.Chat.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.DoAfter;
using Content.Server.GameTicking;
using Content.Server.Popups;
using Content.Server.Preferences.Managers;
using Content.Server._ReclamationProject.Minutemen;
using Content.Shared._ReclamationProject.Forged;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Verbs;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Interaction;
using Content.Shared.Preferences;
using Content.Shared.DoAfter;
using Robust.Shared.Player;

namespace Content.Server._ReclamationProject.Forged;

public sealed partial class ForgedBrandingSystem : EntitySystem
{
    [Dependency] private readonly IServerPreferencesManager _preferences = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLogs = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SettlementSystem _settlements = default!;
    [Dependency] private readonly DoAfterSystem _doAfter = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    private readonly HashSet<EntityUid> _saving = new();

    public override void Initialize()
    {
        base.Initialize();
        InitializeRemoval();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<ForgedBrandingIronComponent, AfterInteractEvent>(OnUse);
        SubscribeLocalEvent<ForgedBrandingIronComponent, BeforeRangedInteractEvent>(OnSettlerClick);
        SubscribeLocalEvent<SettlementResidentComponent, GetVerbsEvent<InteractionVerb>>(OnSettlerVerb);
        SubscribeLocalEvent<ForgedBrandingIronComponent, ForgedBrandingDoAfterEvent>(OnFinished);
        SubscribeLocalEvent<HumanoidAppearanceComponent, GetVerbsEvent<InteractionVerb>>(OnShameVerb);
        SubscribeLocalEvent<ForgedBrandingIronComponent, ForgedShameDoAfterEvent>(OnShameFinished);
        SubscribeLocalEvent<ForgedBrandingPracticeComponent, MapInitEvent>(OnPracticeInit);
    }

    private void OnPracticeInit(Entity<ForgedBrandingPracticeComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.StartingBrand is { } brand && ForgedBrandingProfiles.IsBrand(brand))
            ApplyVisible(ent, brand);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        var prefs = _preferences.GetPreferencesOrNull(args.Player.UserId);
        if (prefs == null || !HasComp<HumanoidAppearanceComponent>(args.Mob))
            return;
        var identity = EnsureComp<ForgedBrandProfileComponent>(args.Mob);
        identity.User = args.Player.UserId;
        identity.Slot = prefs.TryIndexOfCharacter(args.Profile, out var slot) ? slot : prefs.SelectedCharacterIndex;
        identity.CharacterName = args.Profile.Name;
        RefreshBrandPlacement(args.Mob);
        var brand = args.JobId switch
        {
            "ForgedWorker" => ForgedBrandingProfiles.Captive,
            "ForgedBranded" or "ForgedEnforcer" or "ForgedVeteran" or "Forgemaster"
                or "ForgedSmithy" or "ForgedAdminForgemaster" => ForgedBrandingProfiles.Forged,
            _ => null
        };
        if (brand != null)
            _ = ChangeBrand(args.Mob, args.Mob, brand, false);
    }

    private bool HasBrand(EntityUid target, string brand) =>
        TryComp<HumanoidAppearanceComponent>(target, out var appearance) &&
        appearance.MarkingSet.GetForwardEnumerator().Any(m => m.MarkingId == brand || brand == ForgedBrandingProfiles.Captive && m.MarkingId == ForgedBrandingProfiles.CaptiveChest);

    private bool Eligible(EntityUid target) => HasComp<HumanoidAppearanceComponent>(target)
        && (HasComp<ForgedBrandProfileComponent>(target) || HasComp<ForgedBrandingPracticeComponent>(target) || HasComp<SettlementResidentComponent>(target));

    private void OnSettlerClick(Entity<ForgedBrandingIronComponent> ent, ref BeforeRangedInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not {} target || !HasComp<SettlementResidentComponent>(target))
            return;
        args.Handled = true;
        UseIron(ent, args.User, target);
    }

    private void OnSettlerVerb(Entity<SettlementResidentComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not {} iron || !TryComp<ForgedBrandingIronComponent>(iron, out var tool) ||
            tool.Unbrand || tool.Brand != ForgedBrandingProfiles.Captive || ent.Comp.Branded || !_settlements.IsForged(user))
            return;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("mm-settler-brand"),
            Act = () =>
            {
                if (!TerminatingOrDeleted(ent) && _hands.GetActiveItem(user) == iron && _interaction.InRangeUnobstructed(user, ent.Owner))
                    _interaction.InteractUsing(user, iron, ent, Transform(ent).Coordinates);
            }
        });
    }

    private void OnUse(Entity<ForgedBrandingIronComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !Eligible(target))
            return;
        args.Handled = true;
        UseIron(ent, args.User, target);
    }

    private bool CanShame(EntityUid user, EntityUid target, EntityUid iron) =>
        user != target && Eligible(target) && !_saving.Contains(target) &&
        !HasComp<SettlementResidentComponent>(target) &&
        TryComp<ForgedBrandingIronComponent>(iron, out var tool) && !tool.Unbrand &&
        tool.Brand == ForgedBrandingProfiles.Forged && _hands.GetActiveItem(user) == iron &&
        HasBrand(target, ForgedBrandingProfiles.Forged) && !HasBrand(target, ForgedBrandingProfiles.Shame) &&
        _settlements.IsForged(user);

    private void OnShameVerb(Entity<HumanoidAppearanceComponent> target, ref GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || args.Using is not { } iron || !CanShame(user, target, iron))
            return;

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("forged-shame-verb"),
            Act = () =>
            {
                if (CanShame(user, target, iron) && _interaction.InRangeUnobstructed(user, target.Owner))
                    UseIron((iron, Comp<ForgedBrandingIronComponent>(iron)), user, target, shame: true);
            }
        });
    }

    private void OnShameFinished(Entity<ForgedBrandingIronComponent> iron, ref ForgedShameDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target ||
            !CanShame(args.User, target, iron) || !_interaction.InRangeUnobstructed(args.User, target) ||
            Comp<HumanoidAppearanceComponent>(target).HiddenLayers.Contains(HumanoidVisualLayers.Chest))
            return;

        args.Handled = true;
        _ = ChangeBrand(target, args.User, ForgedBrandingProfiles.Shame, false);
    }

    private void UseIron(Entity<ForgedBrandingIronComponent> ent, EntityUid user, EntityUid target, bool shame = false)
    {
        if (ent.Comp.Unbrand)
        {
            if (!_admins.HasAdminFlag(user, AdminFlags.Admin))
            {
                _popup.PopupEntity(Loc.GetString("forged-unbrand-admin-only"), ent, user);
                return;
            }
            _ = ChangeBrand(target, user, null, true);
            return;
        }
        if (TryComp<SettlementResidentComponent>(target, out var resident))
        {
            if (ent.Comp.Brand != ForgedBrandingProfiles.Captive || !_settlements.IsForged(user))
            {
                _popup.PopupEntity(Loc.GetString("mm-settler-brand-requirements"), target, user);
                return;
            }
            if (resident.Branded || _settlements.BrandingInProgress(resident))
            {
                _popup.PopupEntity(Loc.GetString("forged-brand-unavailable"), target, user);
                return;
            }
        }
        var brand = shame ? ForgedBrandingProfiles.Shame : ent.Comp.Brand;
        if (target == user || _saving.Contains(target) || HasBrand(target, brand))
        {
            _popup.PopupEntity(Loc.GetString("forged-brand-unavailable"), target, user);
            return;
        }
        var chest = ent.Comp.Brand == ForgedBrandingProfiles.Forged || HasBrand(target, ForgedBrandingProfiles.Forged);
        if (resident == null && TryComp<HumanoidAppearanceComponent>(target, out var humanoid) &&
            humanoid.HiddenLayers.Contains(chest ? HumanoidVisualLayers.Chest : HumanoidVisualLayers.LArm))
        {
            _popup.PopupEntity(Loc.GetString(chest ? "forged-brand-no-chest" : "forged-brand-no-arm"), target, user);
            return;
        }
        if (_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(20),
                shame ? new ForgedShameDoAfterEvent() : new ForgedBrandingDoAfterEvent(), ent, target: target, used: ent)
            {
                MultiplyDelay = false,
                NeedHand = true,
                BreakOnMove = true,
                BreakOnDamage = true,
                DistanceThreshold = 1.5f,
                BlockDuplicate = true,
                DuplicateCondition = DuplicateConditions.SameTool,
                CancelDuplicate = false
            }, out var attempt))
        {
            if (resident != null)
            {
                _settlements.HoldResidentForBrandProcedure((target, resident), attempt);
                _settlements.AlertIfResident(target, user);
            }
            var message = shame ? "forged-shame-start" : chest ? "forged-brand-start-chest" : "forged-brand-start";
            _popup.PopupEntity(Loc.GetString(message), target, user);
            if (resident == null || TryComp<MobStateComponent>(target, out var state) && state.CurrentState != MobState.Dead)
                _chat.TryEmoteWithChat(target, "Scream", ignoreActionBlocker: true, forceEmote: true);
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/_Nuclear14/Weapons/Effects/Wpn_dynam_fuse.ogg"), target,
                AudioParams.Default.WithVolume(-12f).WithPitchScale(0.75f));
        }
    }

    private void OnFinished(Entity<ForgedBrandingIronComponent> ent, ref ForgedBrandingDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } target || ent.Comp.Unbrand
            || !Eligible(target) || !_interaction.InRangeUnobstructed(args.User, target) || HasBrand(target, ent.Comp.Brand))
            return;
        if (TryComp<SettlementResidentComponent>(target, out var resident) && (resident.Branded || resident.BrandingAttempt != args.DoAfter.Id ||
            ent.Comp.Brand != ForgedBrandingProfiles.Captive || !_settlements.IsForged(args.User)))
            return;
        args.Handled = true;
        _ = ChangeBrand(target, args.User, ent.Comp.Brand, false);
    }

    private async Task ChangeBrand(EntityUid target, EntityUid user, string? brand, bool remove, EntityUid? cuttingTool = null)
    {
        if (!_saving.Add(target))
            return;
        try
        {
            var captiveOnly = cuttingTool != null;
            if (remove && !captiveOnly && !_admins.HasAdminFlag(user, AdminFlags.Admin))
                return;
            if (TryComp<ForgedBrandProfileComponent>(target, out var identity))
            {
                var prefs = _preferences.GetPreferencesOrNull(identity.User);
                if (prefs == null || !prefs.Characters.TryGetValue(identity.Slot, out var character)
                    || character is not HumanoidCharacterProfile profile || profile.Name != identity.CharacterName)
                    throw new InvalidOperationException("The target character preferences are unavailable.");
                if (brand == ForgedBrandingProfiles.Shame &&
                    !profile.Appearance.Markings.Any(m => m.MarkingId == ForgedBrandingProfiles.Forged))
                {
                    _popup.PopupEntity(Loc.GetString("forged-brand-unavailable"), target, user);
                    return;
                }
                var updated = captiveOnly ? ForgedBrandingProfiles.WithoutCaptiveBrand(profile)
                    : remove ? ForgedBrandingProfiles.WithoutBrands(profile)
                    : ForgedBrandingProfiles.WithBrand(profile, brand!);
                await _preferences.SetProfile(identity.User, identity.Slot, updated, selectCharacter: false, allowBrandChanges: true);
            }
            else if (!HasComp<ForgedBrandingPracticeComponent>(target) && !HasComp<SettlementResidentComponent>(target))
                return;

            if (Deleted(target))
                return;
            if (remove && TryComp<HumanoidAppearanceComponent>(target, out var appearance))
            {
                if (!captiveOnly)
                {
                    appearance.MarkingSet.Remove(MarkingCategories.Chest, ForgedBrandingProfiles.Shame);
                    appearance.MarkingSet.Remove(MarkingCategories.Chest, ForgedBrandingProfiles.Forged);
                }
                appearance.MarkingSet.Remove(MarkingCategories.LeftArm, ForgedBrandingProfiles.Captive);
                appearance.MarkingSet.Remove(MarkingCategories.Chest, ForgedBrandingProfiles.CaptiveChest);
                Dirty(target, appearance);
            }
            else if (brand != null)
                ApplyVisible(target, brand);
            if (HasComp<SettlementResidentComponent>(target))
                _settlements.ChangeResidentBrand(target, !remove && brand == ForgedBrandingProfiles.Captive,
                    cuttingTool is {} tool && _brandTags.HasTag(tool, "Knife"));
            _adminLogs.Add(LogType.Action, LogImpact.High,
                $"{ToPrettyString(user):user} {(remove ? "removed permanent brands from" : "permanently branded")} {ToPrettyString(target):target} ({brand ?? "both brands"})");
            if (!Deleted(user))
                _popup.PopupEntity(Loc.GetString(captiveOnly ? "forged-brand-cut-complete" : remove ? "forged-unbrand-complete" : "forged-brand-complete"), target, user);
        }
        catch (Exception error)
        {
            Log.Error($"Failed to save brand for {ToPrettyString(target)}: {error}");
            if (!Deleted(user))
                _popup.PopupEntity(Loc.GetString("forged-brand-save-failed"), user, user);
        }
        finally
        {
            _saving.Remove(target);
        }
    }

    private void ApplyVisible(EntityUid target, string brand)
    {
        if (!HasBrand(target, brand))
            _appearance.AddMarking(target, brand, ForgedBrandingProfiles.ColorFor(brand), forced: true);
        RefreshBrandPlacement(target);
    }

    private void RefreshBrandPlacement(EntityUid target)
    {
        if (!TryComp<HumanoidAppearanceComponent>(target, out var appearance)
            || !HasBrand(target, ForgedBrandingProfiles.Captive))
            return;
        var chest = HasBrand(target, ForgedBrandingProfiles.Forged);
        appearance.MarkingSet.Remove(MarkingCategories.LeftArm, ForgedBrandingProfiles.Captive);
        appearance.MarkingSet.Remove(MarkingCategories.Chest, ForgedBrandingProfiles.CaptiveChest);
        // Keep the saved captive brand canonical; only its display changes when an anvil is present.
        _appearance.AddMarking(target, chest ? ForgedBrandingProfiles.CaptiveChest : ForgedBrandingProfiles.Captive,
            chest ? Color.FromHex("#B96552") : ForgedBrandingProfiles.BrandColor, forced: true);
        Dirty(target, appearance);
    }
}
