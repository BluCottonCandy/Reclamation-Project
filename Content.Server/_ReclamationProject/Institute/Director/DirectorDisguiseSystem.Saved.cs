using System.Linq;
using System.Text.Json;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Server.Forensics;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._ReclamationProject.Institute.Director;

// #Reclamation Project - saved identities (user, 2026-12-24): a disguise can be saved and used again, in this round or any
// later one. Each player has their own list, kept in the server's data folder. An identity is the look, voice, name, DNA
// and fingerprints, so it's always the same person.
public sealed partial class DirectorDisguiseSystem
{
    [Dependency] private readonly IResourceManager _resources = default!;

    public const int MaxSaved = 20;
    private static readonly ResPath SavePath = new("/institute_identities.json");

    private Dictionary<Guid, List<SavedIdentity>> _saved = new();

    public sealed class SavedIdentity
    {
        public string Name { get; set; } = string.Empty;
        public string Sex { get; set; } = string.Empty;
        public string Gender { get; set; } = string.Empty;
        public int Age { get; set; }
        public float Height { get; set; }
        public float Width { get; set; }
        public string Hair { get; set; } = string.Empty;
        public string HairColor { get; set; } = string.Empty;
        public string FacialHair { get; set; } = string.Empty;
        public string FacialHairColor { get; set; } = string.Empty;
        public string SkinColor { get; set; } = string.Empty;
        public string EyeColor { get; set; } = string.Empty;
        public List<string> Markings { get; set; } = new();
        public string? Voice { get; set; }
        public string? BarkVoice { get; set; }
        /// <summary>The accent that went with this identity, if any (user, 2026-12-28).</summary>
        public string? Accent { get; set; }
        public string? Dna { get; set; }
        public string? Fingerprint { get; set; }
    }

    private void InitializeSaved()
    {
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseSaveMessage>((ent, comp, _) => SaveIdentity((ent, comp)));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseUseSavedMessage>((ent, comp, args) => UseIdentity((ent, comp), args.Name));
        SubscribeLocalEvent<DirectorDisguiseComponent, DirectorDisguiseDeleteSavedMessage>((ent, comp, args) => DeleteIdentity((ent, comp), args.Name));
        LoadIdentities();
    }

    private List<SavedIdentity>? SavedOf(EntityUid body)
    {
        if (!TryComp<ActorComponent>(body, out var actor))
            return null;
        if (!_saved.TryGetValue(actor.PlayerSession.UserId, out var list))
            _saved[actor.PlayerSession.UserId] = list = new List<SavedIdentity>();
        return list;
    }

    public List<string> SavedNames(EntityUid body) => SavedOf(body)?.Select(i => i.Name).ToList() ?? new List<string>();

    /// <summary>Save the disguise they have on. One with the same name is replaced. Their own look isn't a disguise.</summary>
    public bool SaveIdentity(Entity<DirectorDisguiseComponent> ent)
    {
        if (!ent.Comp.Disguised || SavedOf(ent) is not { } list || !TryComp<HumanoidAppearanceComponent>(ent, out var humanoid))
            return false;

        var name = Name(ent);
        if (IsDirectorsName(ent, name))
            return Refuse(ent);
        var index = list.FindIndex(i => i.Name == name);
        if (index < 0 && list.Count >= MaxSaved)
        {
            _popup.PopupEntity(Loc.GetString("director-disguise-saved-full", ("max", MaxSaved)), ent, ent);
            return false;
        }

        var look = DirectorDisguiseLook.From(humanoid, humanoid.Species, name);
        var a = look.Appearance;
        var identity = new SavedIdentity
        {
            Name = name,
            Sex = look.Sex.ToString(),
            Gender = look.Gender.ToString(),
            Age = look.Age,
            Height = look.Height,
            Width = look.Width,
            Hair = a.HairStyleId,
            HairColor = a.HairColor.ToHex(),
            FacialHair = a.FacialHairStyleId,
            FacialHairColor = a.FacialHairColor.ToHex(),
            SkinColor = a.SkinColor.ToHex(),
            EyeColor = a.EyeColor.ToHex(),
            Markings = a.Markings.Select(m => m.ToString()).ToList(),
            Voice = look.Voice,
            BarkVoice = look.BarkVoice,
            Accent = ent.Comp.Accent,
            Dna = CompOrNull<DnaComponent>(ent)?.DNA,
            Fingerprint = CompOrNull<FingerprintComponent>(ent)?.Fingerprint,
        };
        if (index < 0)
            list.Add(identity);
        else
            list[index] = identity;

        WriteIdentities();
        _popup.PopupEntity(Loc.GetString("director-disguise-saved-done", ("name", name)), ent, ent);
        SendState(ent);
        return true;
    }

    /// <summary>Become a saved identity. Hair or markings the game no longer has are left out.</summary>
    public bool UseIdentity(Entity<DirectorDisguiseComponent> ent, string name)
    {
        if (SavedOf(ent)?.Find(i => i.Name == name) is not { } saved || !Enum.TryParse<Sex>(saved.Sex, out var sex))
            return false;

        var look = new DirectorDisguiseLookMessage(sex, saved.Hair, ColorOf(saved.HairColor), saved.FacialHair,
            ColorOf(saved.SkinColor), ColorOf(saved.EyeColor))
        {
            FacialHairColor = ColorOf(saved.FacialHairColor),
            Markings = saved.Markings.Select(Marking.ParseFromDbString).OfType<Marking>().ToList(),
            Gender = Enum.TryParse<Gender>(saved.Gender, out var gender) ? gender : null,
            Age = saved.Age,
            Height = saved.Height,
            Width = saved.Width,
            Voice = saved.Voice,
            BarkVoice = saved.BarkVoice,
            Name = saved.Name,
            Accent = saved.Accent,
        };
        if (!PickLook(ent, look))
            return false;

        // The same person every time.
        if (saved.Dna is { } savedDna && TryComp<DnaComponent>(ent, out var dna))
            dna.DNA = savedDna;
        if (saved.Fingerprint is { } savedPrint && TryComp<FingerprintComponent>(ent, out var print))
            print.Fingerprint = savedPrint;
        return true;
    }

    public bool DeleteIdentity(Entity<DirectorDisguiseComponent> ent, string name)
    {
        if (SavedOf(ent) is not { } list || list.RemoveAll(i => i.Name == name) == 0)
            return false;
        WriteIdentities();
        SendState(ent);
        return true;
    }

    private static Color ColorOf(string hex) => Color.TryFromHex(hex, out var color) ? color : Color.Black;

    private void WriteIdentities()
    {
        try
        {
            _resources.UserData.WriteAllText(SavePath, JsonSerializer.Serialize(_saved.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key, p => p.Value)));
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't save the disguise identities: {e}");
        }
    }

    internal void LoadIdentities()
    {
        try
        {
            if (_resources.UserData.Exists(SavePath))
                _saved = JsonSerializer.Deserialize<Dictionary<Guid, List<SavedIdentity>>>(_resources.UserData.ReadAllText(SavePath)) ?? new();
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't load the disguise identities: {e}");
        }
    }
}
