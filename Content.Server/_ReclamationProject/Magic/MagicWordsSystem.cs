using System.Linq;
using System.Text;
using Content.Shared._ReclamationProject.Magic;
using Content.Shared.GameTicking;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Magic;

/// <summary>
/// #Reclamation Project - makes this round's secret Arcane words and turns written text into spells.
/// Every base word gets a new random written form each round, and every merge gets one random
/// "true" word order (writing it in that order makes the spell Empowered).
/// The words are never sent to clients.
/// </summary>
public sealed class MagicWordsSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    // #Reclamation Project - easy-to-say syllables only (the hard clusters like YRR, RRA, AKH are gone).
    private static readonly string[] Syllables =
    {
        "VOR", "TEL", "MIR", "SKA", "HAL", "KOR", "VEN", "RAX", "THA", "ZUL", "NEH", "ARU", "GOR", "DRA",
        "MOL", "SAR", "BEL", "ZEN", "FAR", "LUM", "NOX", "VEX", "KAL", "RUN", "SOL", "TAU", "OVA", "GRI",
        "MAL", "TOR", "KEN", "LOR", "VAL", "DUN", "PEL", "RIM", "SEN", "BAR",
    };

    private readonly Dictionary<string, string> _wordText = new();      // word id -> written form
    private readonly Dictionary<string, string> _textWord = new();      // written form -> word id
    private readonly Dictionary<string, List<string>> _trueOrder = new(); // spell id -> true word order
    private readonly Dictionary<string, List<string>> _spellsByKey = new(); // sorted word key -> spell ids
    private readonly Dictionary<string, string> _scrambled = new();     // word id -> its syllables shuffled (Codex)
    private readonly Dictionary<string, List<string>> _parts = new();   // word id -> its syllables in order
    private readonly Dictionary<string, List<string>> _syllableSets = new(); // sorted syllables -> word ids (near-miss hint)

    public int CipherShift { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Clear());
        _proto.PrototypesReloaded += _ => Clear();
    }

    private void Clear()
    {
        _wordText.Clear();
        _textWord.Clear();
        _trueOrder.Clear();
        _spellsByKey.Clear();
        _scrambled.Clear();
        _parts.Clear();
        _syllableSets.Clear();
    }

    private void EnsureGenerated()
    {
        if (_wordText.Count > 0)
            return;

        foreach (var word in _proto.EnumeratePrototypes<MagicWordPrototype>().OrderBy(w => w.ID))
        {
            string text;
            List<string> parts;
            var tries = 0;
            do
            {
                // No syllable twice in one word, so the Codex jumble is always a real puzzle.
                parts = Syllables.OrderBy(_ => _random.Next()).Take(_random.Next(2, 4)).ToList();
                text = string.Concat(parts);
                tries++;
            } while ((_textWord.ContainsKey(text) || text.Length > 9
                      || parts.Skip(1).Any(p => p[0] == parts[0][0])) // only the first syllable starts with the glowing rune
                     && tries < 200);

            _parts[word.ID] = parts;
            var setKey = string.Join("|", parts.OrderBy(p => p));
            if (!_syllableSets.TryGetValue(setKey, out var sameSet))
                _syllableSets[setKey] = sameSet = new List<string>();
            sameSet.Add(word.ID);
            _wordText[word.ID] = text;
            _textWord[text] = word.ID;
        }

        foreach (var spell in _proto.EnumeratePrototypes<MagicSpellPrototype>())
        {
            var order = spell.Words.Select(w => w.Id).ToList();
            _random.Shuffle(order);
            _trueOrder[spell.ID] = order;

            var key = Key(spell.Words.Select(w => w.Id));
            if (!_spellsByKey.TryGetValue(key, out var list))
                _spellsByKey[key] = list = new List<string>();
            list.Add(spell.ID);
        }

        CipherShift = _random.Next(1, 26);

        // #Reclamation Project - the Codex shows every word with its syllables shuffled (never in the right order),
        // each syllable still readable, instead of every letter jumbled.
        foreach (var (id, text) in _wordText)
        {
            var parts = _parts[id].ToList();
            for (var tries = 0; tries < 20; tries++)
            {
                _random.Shuffle(parts);
                if (string.Concat(parts) != text)
                    break;
            }
            _scrambled[id] = string.Join(" ", parts);
        }
    }

    private static string Key(IEnumerable<string> words) => string.Join("|", words.OrderBy(w => w));

    private static List<string> Tokens(string text)
    {
        var upper = text.ToUpperInvariant();
        var sb = new StringBuilder();
        foreach (var c in upper)
            sb.Append(char.IsLetter(c) ? c : ' ');
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    /// <summary>
    /// #Reclamation Project - learning hint. True when the text is a real spell except that at least one word has
    /// the right syllables in the wrong order (e.g. TELVEN for VENTEL). Wrong letters never count, so it only
    /// helps someone who already has the right sounds from the Codex.
    /// </summary>
    public bool IsWrongSyllableOrder(string text)
    {
        EnsureGenerated();
        var tokens = Tokens(text);
        if (tokens.Count is 0 or > 4)
            return false;

        var ids = new List<string>();
        var reordered = false;
        foreach (var token in tokens)
        {
            if (_textWord.TryGetValue(token, out var exact))
            {
                ids.Add(exact);
                continue;
            }

            // Every syllable is 3 letters, so a word splits cleanly into them.
            if (token.Length % 3 != 0)
                return false;
            var chunks = Enumerable.Range(0, token.Length / 3).Select(i => token.Substring(i * 3, 3)).OrderBy(c => c);
            if (!_syllableSets.TryGetValue(string.Join("|", chunks), out var matches) || matches.Count == 0)
                return false;
            ids.Add(matches[0]);
            reordered = true;
        }

        return reordered && _spellsByKey.TryGetValue(Key(ids), out var spells) && spells.Count > 0;
    }

    /// <summary>Turns written text into a spell. False if any word is wrong (misspelled counts as wrong).</summary>
    public bool TryResolve(string text, out ProtoId<MagicSpellPrototype> spell, out bool empowered)
    {
        EnsureGenerated();
        spell = default;
        empowered = false;

        var tokens = Tokens(text);
        if (tokens.Count is 0 or > 4)
            return false;

        var ids = new List<string>();
        foreach (var token in tokens)
        {
            if (!_textWord.TryGetValue(token, out var id))
                return false;
            ids.Add(id);
        }

        if (!_spellsByKey.TryGetValue(Key(ids), out var spells) || spells.Count == 0)
            return false;

        spell = spells[0];
        empowered = ids.Count > 1 && _trueOrder.TryGetValue(spell.Id, out var order) && order.SequenceEqual(ids);
        return true;
    }

    /// <summary>
    /// Like <see cref="TryResolve"/> but forgiving: each word may be up to 2 letters off.
    /// <paramref name="exact"/> is false when any word was misspelled (used for typed-casting misfires).
    /// </summary>
    public bool TryResolveFuzzy(string text, out ProtoId<MagicSpellPrototype> spell, out bool exact)
    {
        EnsureGenerated();
        spell = default;
        exact = true;

        var tokens = Tokens(text);
        if (tokens.Count is 0 or > 4)
            return false;

        var ids = new List<string>();
        foreach (var token in tokens)
        {
            if (_textWord.TryGetValue(token, out var id))
            {
                ids.Add(id);
                continue;
            }

            // Short tokens must be exact: an everyday word ("then", "okay") is easily 1-2 letters from a short rune
            // word, and plain chat must never misfire a spell.
            if (token.Length <= 4)
                return false;

            string? best = null;
            var bestDist = int.MaxValue;
            var bestLength = 0;
            var tie = false;
            foreach (var (written, wordId) in _textWord)
            {
                var d = Distance(token, written);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = wordId;
                    bestLength = written.Length;
                    tie = false;
                }
                else if (d == bestDist)
                    tie = true;
            }

            // Words of up to 6 letters forgive one slip; longer ones two.
            var allowed = bestLength <= 6 ? 1 : 2;
            if (best == null || tie || bestDist > allowed)
                return false;
            ids.Add(best);
            exact = false;
        }

        if (!_spellsByKey.TryGetValue(Key(ids), out var spells) || spells.Count == 0)
            return false;
        spell = spells[0];
        return true;
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    public string GetWordText(ProtoId<MagicWordPrototype> word)
    {
        EnsureGenerated();
        return _wordText.GetValueOrDefault(word.Id, "?");
    }

    /// <summary>The written form of a spell in its true (Empowered) order.</summary>
    public string GetTrueText(MagicSpellPrototype spell)
    {
        EnsureGenerated();
        var order = _trueOrder.GetValueOrDefault(spell.ID) ?? spell.Words.Select(w => w.Id).ToList();
        return string.Join(" ", order.Select(w => _wordText.GetValueOrDefault(w, "?")));
    }

    /// <summary>Codex entries for one reader: hints for words they haven't solved, names and plain words for ones they have.</summary>
    public List<MagicCodexEntry> CodexEntries(EntityUid? reader)
    {
        TryComp<MagicCasterComponent>(reader, out var caster);
        var list = new List<MagicCodexEntry>();
        foreach (var word in _proto.EnumeratePrototypes<MagicWordPrototype>().OrderBy(w => w.ID))
        {
            var plain = GetWordText(word.ID);
            var solved = caster != null && caster.MagicSolvedWords.Contains(word.ID);
            list.Add(new MagicCodexEntry
            {
                Solved = solved,
                Name = solved ? Loc.GetString(word.Name) : string.Empty,
                Plain = solved ? plain : string.Empty,
                Hint = word.Hint is { } hint ? Loc.GetString(hint) : "...",
                Scrambled = GetScrambled(word.ID),
                First = plain.Length > 0 ? plain[0] : '?',
                Class = word.Class,
            });
        }
        return list;
    }

    /// <summary>The word's runes in this round's shuffled order, as shown in the Codex.</summary>
    public string GetScrambled(ProtoId<MagicWordPrototype> word)
    {
        EnsureGenerated();
        return _scrambled.GetValueOrDefault(word.Id, "?");
    }

    /// <summary>Letter-shift cipher (kept for admin tools).</summary>
    public string Encode(string plain)
    {
        EnsureGenerated();
        var sb = new StringBuilder();
        foreach (var c in plain)
            sb.Append(c is >= 'A' and <= 'Z' ? (char) ('A' + (c - 'A' + CipherShift) % 26) : c);
        return sb.ToString();
    }
}
