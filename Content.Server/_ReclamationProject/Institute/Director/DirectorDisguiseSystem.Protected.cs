// #Reclamation Project - nobody can disguise as a Director (user, 2026-12-24). While a Director's body is in the round,
// their own face can't be copied, and nobody else can go by their name or wear their exact look. Saved identities too.
using System.Linq;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Server.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;

namespace Content.Server._ReclamationProject.Institute.Director;

public sealed partial class DirectorDisguiseSystem
{
    private void InitializeProtected()
    {
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawned);
    }

    /// <summary>A Director who joins late: whoever already goes by their name goes back to themselves.</summary>
    private void OnPlayerSpawned(PlayerSpawnCompleteEvent args)
    {
        if (DirectorRace.Is(args.Mob, EntityManager))
            UnmaskCopiesOf(args.Mob);
    }

    public void UnmaskCopiesOf(EntityUid director)
    {
        var real = RealName(director);
        var copies = new List<Entity<DirectorDisguiseComponent>>();
        var query = AllEntityQuery<DirectorDisguiseComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (uid != director && comp.Disguised && comp.OriginalName != Name(uid) && SamePerson(Name(uid), real))
                copies.Add((uid, comp));
        }

        foreach (var copy in copies)
        {
            Revert(copy);
        }
    }

    private string RealName(EntityUid uid) => CompOrNull<DirectorDisguiseComponent>(uid)?.OriginalName ?? Name(uid);

    /// <summary>A Director wearing their own face. One in disguise can be copied like anyone, or the list would give them away.</summary>
    private bool ShowsDirectorFace(EntityUid uid) =>
        DirectorRace.Is(uid, EntityManager) && CompOrNull<DirectorDisguiseComponent>(uid)?.FaceChanged != true;

    /// <summary>Is this the name of a Director in the round? Their own name is always fine for themselves.</summary>
    public bool IsDirectorsName(Entity<DirectorDisguiseComponent> user, string name)
    {
        return name != (user.Comp.OriginalName ?? Name(user)) && OtherDirectors(user).Any(d => SamePerson(name, RealName(d)));
    }

    /// <summary>Is this exactly the look of a Director in the round?</summary>
    private bool IsDirectorsLook(EntityUid user, HumanoidCharacterProfile look)
    {
        foreach (var director in OtherDirectors(user))
        {
            var humanoid = Comp<HumanoidAppearanceComponent>(director);
            var disguise = CompOrNull<DirectorDisguiseComponent>(director);
            var real = disguise is { FaceChanged: true, OriginalLook: { } original }
                ? original
                : DirectorDisguiseLook.From(humanoid, humanoid.Species, Name(director));
            // The same clean-up their own look got, so the two can be compared.
            var (a, b) = (look.Appearance, HumanoidCharacterAppearance.EnsureValid(real.Appearance, look.Species, real.Sex));
            if (look.Sex == real.Sex && a.HairStyleId == b.HairStyleId && a.FacialHairStyleId == b.FacialHairStyleId &&
                a.HairColor.ToHex() == b.HairColor.ToHex() && a.SkinColor.ToHex() == b.SkinColor.ToHex() &&
                a.EyeColor.ToHex() == b.EyeColor.ToHex())
                return true;
        }
        return false;
    }

    private List<EntityUid> OtherDirectors(EntityUid user)
    {
        var directors = new List<EntityUid>();
        var query = AllEntityQuery<HumanoidAppearanceComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (uid != user && !TerminatingOrDeleted(uid) && DirectorRace.Is(uid, EntityManager))
                directors.Add(uid);
        }
        return directors;
    }

    /// <summary>
    /// Capitals, spaces and punctuation don't matter, and neither does anything added around a full name ("Director Joshua
    /// Whitman"). A name of one word only counts on its own, so a Director called Sam doesn't block every Sam.
    /// </summary>
    public static bool SamePerson(string name, string real)
    {
        var (n, r) = (Words(name), Words(real));
        if (r.Length == 0)
            return false;
        if (string.Concat(n) == string.Concat(r))
            return true;
        return r.Length > 1 && $" {string.Join(' ', n)} ".Contains($" {string.Join(' ', r)} ");
    }

    private static string[] Words(string name)
    {
        return new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private bool Refuse(EntityUid user)
    {
        _popup.PopupEntity(Loc.GetString("director-disguise-not-a-director"), user, user);
        return false;
    }
}
