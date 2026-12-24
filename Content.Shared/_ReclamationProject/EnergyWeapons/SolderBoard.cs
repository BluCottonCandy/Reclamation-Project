// #Reclamation Project - the soldering board.
using System.Linq;
using Robust.Shared.Random;
using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.EnergyWeapons;

[Serializable, NetSerializable]
public enum SolderJoint : byte
{
    Empty,
    Thin,
    Good,
    Blob,
    Cold,
}

/// <summary>
/// The circuit board you solder a part onto. The server makes it and checks the result, the client does the feel.
/// Numbers are from the approved prototype, on Hard. The Director gets easier boards (user, 2026-12-24).
/// </summary>
[Serializable, NetSerializable]
public sealed class SolderBoard
{
    public const int Width = 10;
    public const int Height = 7;
    public const int Holes = Width * Height;
    public const int MaxBurns = 3;
    public const int Blockers = 18;
    public const int EasyBlockers = 8;
    public const int EasySpareWire = 6;
    public const float MeltHeat = 200f;
    public const float HotHeat = 300f;
    public const float SetHeat = 183f;
    public const float MinMatch = 45f;

    /// <summary>Which hole each wire starts and ends in.</summary>
    public List<Vector2i> Wires = new();

    /// <summary>Holes with something already in them.</summary>
    public List<int> Blocked = new();

    /// <summary>How many holes of wire there are. It is exactly enough, with some to spare on an easy board.</summary>
    public int Spool;

    /// <summary>The wave to match when tuning: width, height, shift.</summary>
    public List<int> Target = new() { 50, 50, 50 };

    public int Seed;
    public int Intelligence;

    /// <summary>
    /// For the Director: fewer holes in the way, spare wire, a wider range of good solder, pads that take twice the heat,
    /// and a wave that drifts less and is easier to match.
    /// </summary>
    public bool Easy;

    public float Drift => Easy ? 4f : 12f;
    public float MinSolder => (Easy ? 48f : 60f) - (Intelligence - 6) * 0.8f;
    public float MaxSolder => (Easy ? 110f : 92f) + (Intelligence - 6) * 0.8f;

    /// <summary>How much overheating a pad takes before it burns.</summary>
    public float BurnLimit => (Easy ? 2.2f : 1.1f) * (0.8f + 0.035f * Intelligence);

    public static int WiresFor(int joints) => (int) MathF.Ceiling(joints / 2f) + 1;

    public static int Hole(int x, int y) => y * Width + x;

    public static Vector2i At(int hole) => new(hole % Width, hole / Width);

    public static bool Adjacent(int a, int b)
    {
        var d = At(a) - At(b);
        return Math.Abs(d.X) + Math.Abs(d.Y) == 1;
    }

    public SolderJoint Judge(float amount, bool cold)
    {
        if (amount < 15f)
            return SolderJoint.Empty;
        if (cold)
            return SolderJoint.Cold;
        if (amount < MinSolder)
            return SolderJoint.Thin;
        return amount > MaxSolder ? SolderJoint.Blob : SolderJoint.Good;
    }

    /// <summary>Makes a board that can always be wired: it lays the wires first and forgets the routes.</summary>
    public static SolderBoard Make(int wires, int intelligence, IRobustRandom random, bool easy = false)
    {
        for (var tries = 0; ; tries++)
        {
            var used = new HashSet<int>();
            var routes = new List<List<int>>();
            var longest = tries > 1500 ? 4 : 5 + (int) MathF.Ceiling((9 - wires) / 2f);

            while (routes.Count < wires)
            {
                var free = Enumerable.Range(0, Holes).Where(i => !used.Contains(i)).ToList();
                var route = new List<int> { random.Pick(free) };
                used.Add(route[0]);
                var length = 4 + random.Next(Math.Max(1, longest - 3));
                while (route.Count < length)
                {
                    var next = Enumerable.Range(0, Holes).Where(i => !used.Contains(i) && Adjacent(route[^1], i)).ToList();
                    if (next.Count == 0)
                        break;
                    route.Add(random.Pick(next));
                    used.Add(route[^1]);
                }

                if (route.Count < 4 || Adjacent(route[0], route[^1]))
                    break;
                routes.Add(route);
            }

            if (routes.Count < wires)
                continue;

            var rest = Enumerable.Range(0, Holes).Where(i => !used.Contains(i)).ToList();
            random.Shuffle(rest);
            return new SolderBoard
            {
                Wires = routes.Select(r => new Vector2i(r[0], r[^1])).ToList(),
                Blocked = rest.Take(easy ? EasyBlockers : Blockers).ToList(),
                Spool = routes.Sum(r => r.Count - 1) + (easy ? EasySpareWire : 0),
                Target = new List<int> { 25 + random.Next(55), 35 + random.Next(55), random.Next(100) },
                Seed = random.Next(1, 100000),
                Intelligence = intelligence,
                Easy = easy,
            };
        }
    }

    /// <summary>Checks routes sent by a client: joined up, not crossing anything, and no more wire than there is.</summary>
    public bool ValidRoutes(List<List<int>> routes)
    {
        if (routes.Count != Wires.Count)
            return false;

        var used = new HashSet<int>();
        var ends = Wires.SelectMany((w, i) => new[] { (w.X, i), (w.Y, i) }).ToDictionary(e => e.Item1, e => e.i);
        var length = 0;
        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            if (route.Count < 2 || route.Count > Holes)
                return false;
            var (a, b) = (Wires[i].X, Wires[i].Y);
            if (!(route[0] == a && route[^1] == b || route[0] == b && route[^1] == a))
                return false;

            for (var k = 0; k < route.Count; k++)
            {
                var hole = route[k];
                if (hole < 0 || hole >= Holes || Blocked.Contains(hole) || !used.Add(hole))
                    return false;
                if (ends.TryGetValue(hole, out var owner) && owner != i)
                    return false;
                if (k > 0 && !Adjacent(route[k - 1], hole))
                    return false;
            }

            length += route.Count - 1;
        }

        return length <= Spool;
    }

    /// <summary>0 to 100, from how good the joints are, how many pads burnt, and how well it was tuned.</summary>
    public static int Score(IReadOnlyCollection<SolderJoint> joints, int burns, float match)
    {
        var soldering = joints.Average(j => j switch
        {
            SolderJoint.Good => 100f,
            SolderJoint.Blob => 60f,
            SolderJoint.Thin => 50f,
            SolderJoint.Cold => 35f,
            _ => 0f,
        });
        return (int) MathF.Round(Math.Clamp(Math.Max(0f, soldering - burns * 18f) * 0.65f + match * 0.35f, 5f, 100f));
    }

    public static SolderGrade Grade(int score) => score >= 82 ? SolderGrade.Clean : score >= 58 ? SolderGrade.Good : SolderGrade.Messy;

    /// <summary>How well the dials line up with the wave, 0 to 100.</summary>
    public float Match(System.Numerics.Vector3 target, System.Numerics.Vector3 dials)
    {
        var shift = MathF.Abs(target.Z - dials.Z);
        var off = MathF.Abs(target.X - dials.X) * 2f + MathF.Abs(target.Y - dials.Y) * 1.1f + Math.Min(shift, 100f - shift) * 1.2f;
        return Math.Clamp(104f - off * (Easy ? 0.5f : 1f), 0f, 100f);
    }
}
