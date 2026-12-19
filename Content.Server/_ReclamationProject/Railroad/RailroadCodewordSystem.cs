using System.Linq;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Content.Server.Roles;
using Content.Shared.Dataset;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Roles.RoleCodeword;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Railroad;

public sealed class RailroadCodewordSystem : EntitySystem
{
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedRoleCodewordSystem _codewords = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    private const string Key = "railroad";
    private List<string>? _roundWords;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _roundWords = null);
        SubscribeLocalEvent<RoleCodewordComponent, GetBriefingEvent>(OnBriefing);
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        if (args.JobId?.StartsWith("Railroad", StringComparison.Ordinal) != true ||
            !_minds.TryGetMind(args.Player, out EntityUid mind, out _))
            return;

        _roundWords ??= PickWords();
        var comp = EnsureComp<RoleCodewordComponent>(mind);
        _codewords.SetRoleCodewords(comp, Key, new List<string>(_roundWords), Color.FromHex("#cc3b3b"));
        Dirty(mind, comp);
        _chat.DispatchServerMessage(args.Player, FormatBriefing(_roundWords), suppressLog: true);
    }

    private List<string> PickWords()
    {
        var pool = _prototypes.Index<DatasetPrototype>("adjectives").Values
            .Concat(_prototypes.Index<DatasetPrototype>("verbs").Values)
            .Where(word => !string.IsNullOrWhiteSpace(word))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var words = new List<string>(3);
        while (words.Count < 3)
            words.Add(_random.PickAndTake(pool));

        return words;
    }

    private void OnBriefing(EntityUid uid, RoleCodewordComponent comp, ref GetBriefingEvent args)
    {
        if (comp.RoleCodewords.TryGetValue(Key, out var data))
            args.Append(FormatBriefing(data.Codewords));
    }

    private static string FormatBriefing(List<string> words)
    {
        return Loc.GetString("railroad-role-codewords", ("codewords", string.Join(", ", words)));
    }
}
