using System.Threading.Tasks;
using Content.Server._ReclamationProject.Forged;
using Content.Server.Players.JobWhitelist;
using Content.Server.Preferences.Managers;
using Content.Shared._ReclamationProject.SynthVat;
using Content.Shared.Database;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Popups;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.SynthVat;

/// <summary>
/// A permanent chip (the Institute human chip) also changes the player's saved character and gives them the race's
/// whitelist, so they are still that race, and still tracked, next round (user, 2026-12-23).
/// </summary>
public sealed partial class SynthVatSystem
{
    [Dependency] private readonly IServerPreferencesManager _prefs = default!;
    [Dependency] private readonly JobWhitelistManager _whitelist = default!;

    private bool HasPermanentChip(Entity<SynthVatComponent> ent)
        => GetChip(ent) is { } chip && CompOrNull<SynthEndoskeletonComponent>(chip)?.Permanent == true;

    private string ChipSpecies(Entity<SynthVatComponent> ent)
        => GetChip(ent) is { } chip && TryComp<SynthEndoskeletonComponent>(chip, out var endo) && _proto.TryIndex(endo.Species, out var species)
            ? Loc.GetString(species.Name)
            : string.Empty;

    private void WarnPermanent(EntityUid occupant)
        => _popup.PopupEntity(Loc.GetString("synth-vat-permanent-warning"), occupant, occupant, PopupType.LargeCaution);

    /// <summary>The new body still knows which saved character it is. A permanent chip changes that character.</summary>
    private void KeepCharacter(EntityUid old, EntityUid body, SpeciesPrototype species, bool permanent)
    {
        if (!TryComp<ForgedBrandProfileComponent>(old, out var from))
        {
            if (permanent)
                _popup.PopupEntity(Loc.GetString("synth-vat-permanent-not-saved"), body, body, PopupType.LargeCaution);
            return;
        }

        var to = EnsureComp<ForgedBrandProfileComponent>(body);
        to.User = from.User;
        to.Slot = from.Slot;
        to.CharacterName = from.CharacterName;
        if (permanent)
            _ = SaveSpecies(body, to.User, to.Slot, to.CharacterName, species);
    }

    private async Task SaveSpecies(EntityUid body, NetUserId user, int slot, string name, SpeciesPrototype species)
    {
        var saved = false;
        try
        {
            // The race's own whitelist has the same id as the race. Without it the menu won't offer the race.
            if (_proto.HasIndex<JobPrototype>(species.ID))
                _whitelist.AddWhitelist(user, species.ID);

            // Only the character that climbed in, never another one in the same slot.
            if (_prefs.GetPreferencesOrNull(user)?.Characters.GetValueOrDefault(slot) is HumanoidCharacterProfile profile && profile.Name == name)
            {
                await _prefs.SetProfile(user, slot, profile.WithSpecies(species.ID), selectCharacter: false);
                saved = _prefs.GetPreferencesOrNull(user)?.Characters.GetValueOrDefault(slot) is HumanoidCharacterProfile now
                        && now.Species == species.ID;
            }
        }
        catch (Exception e)
        {
            Log.Error($"The synth vat could not save {name}'s new race: {e}");
        }

        _adminLog.Add(LogType.Action, LogImpact.High,
            $"Synth vat permanent chip: {name} (slot {slot}, {user}) to {species.ID}, saved: {saved}");
        if (!Deleted(body))
        {
            _popup.PopupEntity(saved
                ? Loc.GetString("synth-vat-permanent-saved", ("species", Loc.GetString(species.Name)))
                : Loc.GetString("synth-vat-permanent-not-saved"), body, body, PopupType.LargeCaution);
        }
    }
}
