using System.Linq;
using System.Numerics;
using Content.Server.Defusable.Components;
using Content.Server.Defusable.Systems;
using Content.Server.Wires;
using Content.Shared._ReclamationProject.Bombs;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Explosion.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Content.Shared.Wires;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using G = Content.Shared._ReclamationProject.Bombs.BombGeometry;

namespace Content.Server._ReclamationProject.Bombs;

/// <summary>#Reclamation Project - the defusing steps. There is no other way to stop a ticking bomb (user, 2026-12-27).</summary>
public sealed class BombDefuseSystem : EntitySystem
{
    private static readonly SoundSpecifier CutSound = new SoundPathSpecifier("/Audio/Items/wirecutter.ogg");
    private static readonly SoundSpecifier WrongSound = new SoundPathSpecifier("/Audio/Machines/buzz-two.ogg");
    private static readonly SoundSpecifier HatchSound = new SoundPathSpecifier("/Audio/Effects/metal_slam3.ogg");
    private static readonly SoundSpecifier BoltSound = new SoundPathSpecifier("/Audio/Items/screwdriver.ogg");
    private static readonly SoundSpecifier SwitchSound = new SoundPathSpecifier("/Audio/Machines/button.ogg");
    private static readonly SoundSpecifier LiftSound = new SoundPathSpecifier("/Audio/Items/pistol_magin.ogg");
    private static readonly SoundSpecifier StepSound = new SoundPathSpecifier("/Audio/Machines/chime.ogg");

    [Dependency] private readonly FissionChargeSystem _charge = default!;
    [Dependency] private readonly DefusableSystem _defusable = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedToolSystem _tools = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly WiresSystem _wires = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BombDefuseComponent, BombArmedEvent>((uid, comp, _) => Reset((uid, comp)));
        SubscribeLocalEvent<BombDefuseComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<BombDefuseComponent, InteractHandEvent>(OnHand);
        SubscribeLocalEvent<BombDefuseComponent, AttemptChangePanelEvent>(OnPanel);
        Subs.BuiEvents<BombDefuseComponent>(BombDefuseUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>((uid, comp, _) => Refresh((uid, comp)));
            subs.Event<BombBoltMessage>((Entity<BombDefuseComponent> ent, ref BombBoltMessage args) => TryBolt(ent, args.Bolt, args.Actor));
            subs.Event<BombWireMessage>((Entity<BombDefuseComponent> ent, ref BombWireMessage args) => OnWire(ent, args));
            subs.Event<BombCodeMessage>((Entity<BombDefuseComponent> ent, ref BombCodeMessage args) => TryCode(ent, args.Digits, args.Actor));
            subs.Event<BombPartMessage>((Entity<BombDefuseComponent> ent, ref BombPartMessage args) => OnPart(ent, args));
            subs.Event<BombSwitchMessage>((Entity<BombDefuseComponent> ent, ref BombSwitchMessage args) => TrySwitch(ent, args.Index));
            subs.Event<BombCoreMessage>((Entity<BombDefuseComponent> ent, ref BombCoreMessage args) => OnCore(ent, args));
        });
    }

    // After a mistake the clock runs faster than real time.
    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<BombDefuseComponent, ActiveTimerTriggerComponent>();
        while (query.MoveNext(out var uid, out var comp, out var timer))
        {
            if (comp.FakeUntil is { } until)
            {
                // The hatch is shut for good: it is going off, so no more games.
                if (comp.LockedUntil > _timing.CurTime)
                    comp.FakeUntil = null;
                else if (_timing.CurTime >= until)
                    StartFailsafe((uid, comp));
                else
                {
                    // The clock stands still and stops beeping, like it really is over.
                    timer.TimeRemaining += frameTime;
                    timer.TimeUntilBeep += frameTime;
                    if (!comp.Kidding && _timing.CurTime >= until - comp.KiddingTime)
                    {
                        comp.Kidding = true;
                        comp.Message = Loc.GetString("bomb-defuse-fake-kidding");
                        _charge.Say(uid, "bomb-defuse-fake-kidding");
                        Refresh((uid, comp));
                    }

                    continue;
                }
            }

            if (comp.Speed > 1f)
                timer.TimeRemaining -= frameTime * (comp.Speed - 1f);
        }
    }

    #region Opening

    private void OnActivate(Entity<BombDefuseComponent> ent, ref ActivateInWorldEvent args)
    {
        if (!args.Handled && args.Complex)
            args.Handled = TryOpen(ent, args.User);
    }

    private void OnHand(Entity<BombDefuseComponent> ent, ref InteractHandEvent args)
    {
        if (!args.Handled)
            args.Handled = TryOpen(ent, args.User);
    }

    private bool TryOpen(Entity<BombDefuseComponent> ent, EntityUid user)
    {
        if (!TryComp<DefusableComponent>(ent, out var bomb) || !bomb.Usable)
            return false;
        if (!bomb.Activated)
            return HasComp<BombTimerComponent>(ent) && _ui.TryOpenUi(ent.Owner, BombTimerUiKey.Key, user);
        return _ui.TryOpenUi(ent.Owner, BombDefuseUiKey.Key, user);
    }

    /// <summary>A screwdriver doesn't pop a ticking bomb's panel in one go: the bolts come out one by one (user, 2026-12-28).</summary>
    private void OnPanel(Entity<BombDefuseComponent> ent, ref AttemptChangePanelEvent args)
    {
        if (args.User is not { } user || !TryComp<DefusableComponent>(ent, out var bomb) || !bomb.Activated)
            return;
        args.Cancelled = true;
        TryOpen(ent, user);
    }

    private bool PanelOpen(EntityUid uid) => TryComp<WiresPanelComponent>(uid, out var panel) && panel.Open;

    /// <summary>
    /// Is this step the one being done, on a ticking bomb with its panel off and the failsafe hatch out of the way, and
    /// not while it pretends to be defused?
    /// </summary>
    private bool Working(Entity<BombDefuseComponent> ent, int step)
        => ent.Comp.Step == step && ent.Comp.FakeUntil == null && _timing.CurTime >= ent.Comp.LockedUntil
           && (step == BombDefuseComponent.PanelStep || PanelOpen(ent)) && HasComp<ActiveTimerTriggerComponent>(ent)
           && TryComp<DefusableComponent>(ent, out var bomb) && bomb.Activated;

    private void Refresh(Entity<BombDefuseComponent> ent)
    {
        var comp = ent.Comp;
        if (!TryComp<ActiveTimerTriggerComponent>(ent, out var timer))
        {
            _ui.CloseUi(ent.Owner, BombDefuseUiKey.Key);
            return;
        }

        _ui.SetUiState(ent.Owner, BombDefuseUiKey.Key, new BombDefuseBuiState
        {
            Step = comp.Step,
            Number = comp.StepIndex + 1,
            Locked = Math.Max(0f, (float) (comp.LockedUntil - _timing.CurTime).TotalSeconds),
            Fake = comp.FakeUntil is { } until ? Math.Max(0f, (float) (until - _timing.CurTime).TotalSeconds) : 0f,
            Kidding = comp.FakeUntil != null && comp.Kidding,
            Mistakes = comp.Mistakes,
            Remaining = timer.TimeRemaining,
            Speed = comp.Speed,
            Message = comp.Message,
            Bolts = comp.Step == BombDefuseComponent.PanelStep ? comp.Bolts : Array.Empty<bool>(),
            Wires = comp.Step == 1 ? comp.Wires : new(),
            Tested = comp.Tested,
            Guesses = comp.Step == 2 ? comp.Guesses : new(),
            TriesLeft = Math.Max(0, comp.CodeTries - comp.CodeUsed),
            Parts = comp.Step == BombDefuseComponent.PartsStep ? comp.Parts : new(),
            Lamp = comp.Lamp,
            Serial = comp.Serial,
            Switches = comp.Switches,
            Manual = comp.Step == BombDefuseComponent.PartsStep ? comp.Manual : new(),
            CoreWires = comp.Step == BombDefuseComponent.CoreStep ? comp.CoreWires : new(),
            CoreOrder = comp.Step == BombDefuseComponent.CoreStep ? comp.CoreOrder : new(),
            CoreCut = comp.CoreCut,
        });
    }

    #endregion

    #region Steps

    /// <summary>
    /// A freshly armed bomb: the panel is back on, then the core, then the rest in an order of its own
    /// (user, 2026-12-28), with new wires and a new code. Mistakes and used guesses only start at zero the first time (user, 2026-12-27): three mistakes
    /// cover all the steps, and nothing you spend comes back.
    /// </summary>
    public void Reset(Entity<BombDefuseComponent> ent)
    {
        if (!ent.Comp.Played)
        {
            ent.Comp.Mistakes = 0;
            ent.Comp.CodeUsed = 0;
            ent.Comp.Speed = 1f;
        }

        var order = new List<int> { 1, 2, 3 };
        _random.Shuffle(order);
        order.InsertRange(0, new[] { BombDefuseComponent.PanelStep, BombDefuseComponent.CoreStep });
        ent.Comp.StepOrder = order;
        ent.Comp.StepIndex = 0;
        ent.Comp.LockedUntil = TimeSpan.Zero;
        ent.Comp.FakeUntil = null;
        StartStep(ent, order[0]);
    }

    public void StartStep(Entity<BombDefuseComponent> ent, int step)
    {
        var comp = ent.Comp;
        comp.Step = step;
        comp.StepStart = _timing.CurTime;
        comp.Tested = -1;
        switch (step)
        {
            case BombDefuseComponent.PanelStep:
                comp.Bolts = new bool[G.BoltCount];
                break;
            case 1:
                MakeWires(comp);
                break;
            case 2:
                MakeCode(comp);
                break;
            case BombDefuseComponent.PartsStep:
                MakeParts(comp);
                break;
            case BombDefuseComponent.CoreStep:
                MakeCore(comp);
                break;
        }

        comp.Message = Loc.GetString(step switch { 1 => "bomb-defuse-wires", 2 => "bomb-defuse-code", BombDefuseComponent.PartsStep => "bomb-defuse-loose", BombDefuseComponent.PanelStep => "bomb-defuse-bolts", _ => "bomb-defuse-core" },
            ("part", NextPart(comp)), ("cuts", G.WireCuts - comp.CutCount), ("tries", Math.Max(0, comp.CodeTries - comp.CodeUsed)));
        Refresh(ent);
    }

    private void StepDone(Entity<BombDefuseComponent> ent, EntityUid user)
    {
        if (ent.Comp.StepIndex + 1 < ent.Comp.StepOrder.Count)
        {
            _audio.PlayPvs(StepSound, ent);
            if (ent.Comp.Step == BombDefuseComponent.CoreStep)
            {
                // Like the show (user, 2026-12-28): it says it is defused, and it isn't.
                ent.Comp.Kidding = false;
                ent.Comp.FakeUntil = _timing.CurTime + ent.Comp.FakeTime;
                ent.Comp.Message = Loc.GetString("bomb-defuse-fake");
                _charge.Say(ent, "bomb-defuse-fake");
                Refresh(ent);
                return;
            }

            StartStep(ent, ent.Comp.StepOrder[++ent.Comp.StepIndex]);
            return;
        }

        _log.Add(LogType.Explosion, LogImpact.High, $"{ToPrettyString(user):user} has defused {ToPrettyString(ent):entity}!");
        _ui.CloseUi(ent.Owner, BombDefuseUiKey.Key);
        _defusable.TryDefuseBomb(ent, Comp<DefusableComponent>(ent));
    }

    /// <summary>It wasn't defused at all: the hatch slams shut over the hole the core left, and the rest begins.</summary>
    private void StartFailsafe(Entity<BombDefuseComponent> ent)
    {
        var comp = ent.Comp;
        comp.FakeUntil = null;
        _audio.PlayPvs(WrongSound, ent);
        _audio.PlayPvs(HatchSound, ent);
        _charge.Say(ent, "bomb-defuse-fake-over");
        StartStep(ent, comp.StepOrder[++comp.StepIndex]);
        comp.LockedUntil = _timing.CurTime + comp.FailsafeTime;
        comp.StepStart = comp.LockedUntil;
        comp.Message = $"{Loc.GetString("bomb-defuse-fake-trick")} {comp.Message}";
        Refresh(ent);
    }

    /// <summary>
    /// Counts a mistake and trips the failsafe: the hatch shuts for a moment, and what's behind it has moved by the
    /// time it opens (user, 2026-12-28). False when it was the last one.
    /// </summary>
    private bool Mistake(Entity<BombDefuseComponent> ent, EntityUid user, string what)
    {
        var comp = ent.Comp;
        comp.Played = true;
        comp.Mistakes++;
        _log.Add(LogType.Explosion, LogImpact.High, $"{ToPrettyString(user):user} made mistake {comp.Mistakes} defusing {ToPrettyString(ent):entity}");
        if (comp.Mistakes >= comp.MaxMistakes)
        {
            // A fission charge has the last word first (user, 2026-12-28): the hatch shuts for good and it says goodbye.
            if (TryComp<FissionChargeComponent>(ent, out var charge))
            {
                _audio.PlayPvs(HatchSound, ent);
                _charge.Doom((ent.Owner, charge), user);
                comp.Message = Loc.GetString(charge.Farewell);
                Refresh(ent);
                return false;
            }

            _ui.CloseUi(ent.Owner, BombDefuseUiKey.Key);
            _defusable.TryDetonateBomb(ent, user, Comp<DefusableComponent>(ent));
            return false;
        }

        comp.Speed += comp.SpeedUp;
        if (TryComp<ActiveTimerTriggerComponent>(ent, out var timer))
        {
            timer.TimeRemaining *= comp.TimeKept;
            timer.BeepInterval = 1f / comp.Speed;
        }

        _audio.PlayPvs(WrongSound, ent);
        _audio.PlayPvs(HatchSound, ent);
        comp.LockedUntil = _timing.CurTime + comp.FailsafeTime;
        comp.StepStart = comp.LockedUntil;
        comp.Message = $"{what} {Loc.GetString("bomb-defuse-penalty")} {Mix(comp)}".TrimEnd();
        return true;
    }

    /// <summary>Moves things around behind the hatch, and says what to do now. The code never changes (user, 2026-12-27).</summary>
    private string Mix(BombDefuseComponent comp)
    {
        switch (comp.Step)
        {
            case 1:
                MixWires(comp);
                return Loc.GetString("bomb-defuse-wires-mixed", ("part", NextPart(comp)));
            case BombDefuseComponent.PartsStep:
                MakeParts(comp);
                return Loc.GetString("bomb-defuse-loose-mixed");
            case BombDefuseComponent.CoreStep:
                MixCore(comp);
                return Loc.GetString("bomb-defuse-core-mixed");
            default:
                return string.Empty;
        }
    }

    /// <summary>Where the next wire to cut goes. The bomb only ever says one at a time.</summary>
    private string NextPart(BombDefuseComponent comp) => comp.CutCount < comp.Order.Count ? PartName(comp.Order[comp.CutCount]) : string.Empty;

    private string PartName(BombPart part) => Loc.GetString($"bomb-defuse-part-{part.ToString().ToLowerInvariant()}");

    #endregion

    #region Panel

    public void TryBolt(Entity<BombDefuseComponent> ent, int bolt, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, BombDefuseComponent.PanelStep) || bolt < 0 || bolt >= comp.Bolts.Length || comp.Bolts[bolt])
            return;
        if (!Holds(user, "Screwing"))
        {
            _popup.PopupEntity(Loc.GetString("bomb-defuse-need-screwdriver"), ent, user);
            Refresh(ent); // the bolt goes back in on their screen
            return;
        }

        if (_timing.CurTime < comp.LastBolt + comp.MinBoltTime)
        {
            Refresh(ent);
            return;
        }

        comp.LastBolt = _timing.CurTime;
        comp.Bolts[bolt] = true;
        _audio.PlayPvs(BoltSound, ent);
        var left = comp.Bolts.Count(b => !b);
        if (left == 0)
        {
            if (TryComp<WiresPanelComponent>(ent, out var panel))
                _wires.TogglePanel(ent, panel, true);
            StepDone(ent, user);
            return;
        }

        comp.Message = Loc.GetString("bomb-defuse-bolts-left", ("bolts", left));
        Refresh(ent);
    }

    #endregion

    #region Wires

    private List<int> Shuffled(int count)
    {
        var list = Enumerable.Range(0, count).ToList();
        _random.Shuffle(list);
        return list;
    }

    private void MakeWires(BombDefuseComponent comp)
    {
        var parts = Shuffled(G.WireCount);
        var colors = Shuffled(G.WireCount);
        var pair = Shuffled(4);
        var rows = new[] { Shuffled(G.WireCount), Shuffled(G.WireCount), Shuffled(G.WireCount), Shuffled(G.WireCount) };
        comp.Wires = new();
        for (var i = 0; i < G.WireCount; i++)
        {
            comp.Wires.Add(new BombWire
            {
                Color = pair[colors[i] % 2],
                Part = (BombPart) parts[i],
                Rows = new[] { i, rows[0][i], rows[1][i], rows[2][i], rows[3][i] },
            });
        }

        comp.CutCount = 0;
        comp.Order = parts.Select(p => (BombPart) p).Where(p => p != BombPart.Spare).ToList();
        _random.Shuffle(comp.Order);
        comp.Order.RemoveRange(G.WireCuts, comp.Order.Count - G.WireCuts);
    }

    /// <summary>
    /// The wires that aren't cut yet swap places, and the ones left to cut are picked again (user, 2026-12-28).
    /// Good cuts stay cut.
    /// </summary>
    private void MixWires(BombDefuseComponent comp)
    {
        comp.Tested = -1;
        var left = Enumerable.Range(0, comp.Wires.Count).Where(i => !comp.Wires[i].Cut).ToList();
        var before = left.Select(i => comp.Wires[i].Part).ToList();

        // Every column keeps the same rows in use, so the wires still never share one.
        for (var column = 1; column < comp.Wires[0].Rows.Length; column++)
        {
            var rows = left.Select(i => comp.Wires[i].Rows[column]).ToList();
            _random.Shuffle(rows);
            for (var k = 0; k < left.Count; k++)
                comp.Wires[left[k]].Rows[column] = rows[k];
        }

        var parts = before.ToList();
        do
            _random.Shuffle(parts);
        while (parts.SequenceEqual(before));
        for (var k = 0; k < left.Count; k++)
            comp.Wires[left[k]].Part = parts[k];

        var need = comp.Order.Count - comp.CutCount;
        var old = comp.Order.Skip(comp.CutCount).ToList();
        var choices = parts.Where(p => p != BombPart.Spare).ToList();
        List<BombPart> picked;
        do
        {
            _random.Shuffle(choices);
            picked = choices.Take(need).ToList();
        }
        while (picked.SequenceEqual(old));
        comp.Order = comp.Order.Take(comp.CutCount).Concat(picked).ToList();
    }

    private bool Holds(EntityUid user, string quality)
        => _hands.EnumerateHeld(user).Any(item => _tools.HasQuality(item, quality));

    private void OnWire(Entity<BombDefuseComponent> ent, BombWireMessage args)
    {
        if (args.Test)
            TryTest(ent, args.Wire, args.Actor);
        else
            TryCut(ent, args.Wire, args.Actor);
    }

    public void TryTest(Entity<BombDefuseComponent> ent, int index, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, 1) || index < 0 || index >= comp.Wires.Count || comp.Wires[index].Cut)
            return;
        if (!Holds(user, "Pulsing"))
        {
            _popup.PopupEntity(Loc.GetString("bomb-defuse-need-tester"), ent, user);
            return;
        }

        Comp<ActiveTimerTriggerComponent>(ent).TimeRemaining -= comp.TestCost;
        comp.Tested = index;
        comp.Message = Loc.GetString("bomb-defuse-tested", ("part", PartName(comp.Wires[index].Part)));
        Refresh(ent);
    }

    public void TryCut(Entity<BombDefuseComponent> ent, int index, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, 1) || index < 0 || index >= comp.Wires.Count || comp.Wires[index].Cut)
            return;
        if (!Holds(user, "Cutting"))
        {
            _popup.PopupEntity(Loc.GetString("bomb-defuse-need-cutter"), ent, user);
            return;
        }

        comp.Tested = -1;
        var wire = comp.Wires[index];
        if (wire.Part != comp.Order[comp.CutCount])
        {
            if (Mistake(ent, user, Loc.GetString("bomb-defuse-wires-wrong", ("part", PartName(wire.Part)))))
                Refresh(ent);
            return;
        }

        wire.Cut = true;
        comp.CutCount++;
        _audio.PlayPvs(CutSound, ent);
        if (comp.CutCount >= comp.Order.Count)
        {
            StepDone(ent, user);
            return;
        }

        // The rest move after every good cut, so nobody can work it all out up front (user, 2026-12-28).
        MixWires(comp);
        comp.Message = Loc.GetString("bomb-defuse-wires-next", ("part", NextPart(comp)));
        Refresh(ent);
    }

    #endregion

    #region Code

    private void MakeCode(BombDefuseComponent comp)
    {
        comp.Code = Shuffled(G.CodeDigits).Take(G.CodeLength).Select(d => d + 1).ToArray();
        comp.Guesses = new();
    }

    public void TryCode(Entity<BombDefuseComponent> ent, int[] digits, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, 2) || digits.Length != G.CodeLength || digits.Any(d => d is < 1 or > G.CodeDigits) || digits.Distinct().Count() != digits.Length)
            return;

        var marks = G.Mark(comp.Code, digits);
        comp.Guesses.Add(new BombGuess { Digits = digits, Marks = marks });
        comp.CodeUsed++;
        comp.Played = true;
        if (marks.All(m => m == BombMark.Right))
        {
            StepDone(ent, user);
            return;
        }

        // The guesses are the bomb's, not the code's: once they're gone, every wrong code is a mistake.
        if (comp.CodeUsed < comp.CodeTries)
            comp.Message = Loc.GetString("bomb-defuse-code-left", ("tries", comp.CodeTries - comp.CodeUsed));
        else if (!Mistake(ent, user, Loc.GetString("bomb-defuse-code-out")))
            return;
        Refresh(ent);
    }

    #endregion

    #region Taking it apart

    private string LooseName(BombLoose kind) => Loc.GetString($"bomb-defuse-loose-{kind.ToString().ToLowerInvariant()}");
    private string ColorName(BombColor color) => Loc.GetString($"bomb-defuse-color-{color.ToString().ToLowerInvariant()}");

    /// <summary>
    /// Neatly mounted parts around a steel core with the igniter in it, and a manual that says how to take them out
    /// (user, 2026-12-28). The manual is written from an order that works, so it can always be done.
    /// </summary>
    private void MakeParts(BombDefuseComponent comp)
    {
        do
            PlaceParts(comp);
        while (!WriteManual(comp));
        comp.Switches = new bool[G.SwitchCount];
    }

    private void PlaceParts(BombDefuseComponent comp)
    {
        // The middle: the igniter, a board over it, and something small on the board.
        var board = _random.Pick(new[] { BombLoose.Board, BombLoose.PlugBoard });
        var small = _random.Pick(new[] { BombLoose.Battery, BombLoose.Timer, BombLoose.Coil });
        var rest = Enum.GetValues<BombLoose>().Where(k => k is not (BombLoose.Igniter or BombLoose.Battery) && k != board && k != small).ToList();
        _random.Shuffle(rest);
        rest = rest.Take(small == BombLoose.Battery ? 4 : 3).ToList();
        if (small != BombLoose.Battery)
            rest.Add(BombLoose.Battery);
        _random.Shuffle(rest);

        comp.Parts = new() { Middle(BombLoose.Igniter), Middle(board) };
        Side(15, 28, rest[0], rest[1]);
        Side(65, 51, rest[2], rest[3]);
        comp.Parts.Add(Middle(small));
        comp.Parts[1].WireX = 40;
        comp.Parts[1].WireY = 47;
        comp.Parts[^1].WireX = 40;
        comp.Parts[^1].WireY = 12;

        BombLoosePart Middle(BombLoose kind)
        {
            var (w, h) = G.PartSize(kind);
            return new BombLoosePart { Kind = kind, X = 40 - w / 2, Y = 29 - h / 2 };
        }

        // Two above each other, and one of them clamped over the edge of the other.
        void Side(int middle, int lane, BombLoose top, BombLoose bottom)
        {
            const int overlap = 3;
            var (topW, topH) = G.PartSize(top);
            var (bottomW, bottomH) = G.PartSize(bottom);
            var y = 29 - (topH + bottomH - overlap) / 2;
            var first = new BombLoosePart { Kind = top, X = middle - topW / 2, Y = y, WireX = lane, WireY = 12 };
            var second = new BombLoosePart { Kind = bottom, X = middle - bottomW / 2, Y = y + topH - overlap, WireX = lane, WireY = 47 };
            comp.Parts.AddRange(_random.Prob(0.5f) ? new[] { first, second } : new[] { second, first });
        }
    }

    /// <summary>False when these parts don't leave enough to write about.</summary>
    private bool WriteManual(BombDefuseComponent comp)
    {
        var parts = comp.Parts;
        comp.Lamp = (BombColor) _random.Next(4);
        comp.Serial = $"RC-{_random.Next(10, 100)}{_random.Pick(new[] { 'A', 'B', 'K', 'X' })}{_random.Next(10)}";

        // Which wires are safe goes by the lamp. The rest are live until the battery is out.
        var lamps = Enum.GetValues<BombColor>().ToList();
        _random.Shuffle(lamps);
        var colors = new List<BombColor> { BombColor.Red, BombColor.Blue, BombColor.Yellow };
        _random.Shuffle(colors);
        comp.SafeWire = lamps.IndexOf(comp.Lamp) < 2 ? colors[0] : colors[1];
        foreach (var part in parts)
            part.Wire = null;
        var wired = Enumerable.Range(1, parts.Count - 1).Where(i => parts[i].Kind != BombLoose.Battery).ToList();
        _random.Shuffle(wired);
        for (var i = 0; i < 4; i++)
            parts[wired[i]].Wire = i == 0 ? comp.SafeWire : i == 1 ? colors.First(c => c != comp.SafeWire) : _random.Pick(colors);

        // An order that works, picked at random. The rules about the order are read off it.
        var order = new List<BombLoose>();
        while (order.Count < parts.Count - 1)
        {
            var free = Enumerable.Range(1, parts.Count - 1).Where(i => !parts[i].Out && !G.Covered(parts, i)
                && (parts[i].Wire == null || parts[i].Wire == comp.SafeWire || order.Contains(BombLoose.Battery))).ToList();
            if (free.Count == 0)
                break;
            var next = parts[_random.Pick(free)];
            next.Out = true;
            order.Add(next.Kind);
        }

        foreach (var part in parts)
            part.Out = false;
        if (order.Count < parts.Count - 1)
            return false;

        // Two pairs with nobody in both. Not two that lie on each other: those speak for themselves.
        var pairs = new List<(BombLoose First, BombLoose Then)>();
        for (var i = 0; i < order.Count; i++)
        {
            for (var k = i + 1; k < order.Count; k++)
            {
                var both = parts.Where(p => p.Kind == order[i] || p.Kind == order[k]).ToList();
                if (!G.Covered(both, 0))
                    pairs.Add((order[i], order[k]));
            }
        }

        _random.Shuffle(pairs);
        var one = pairs[0];
        var two = pairs.FirstOrDefault(p => p.First != one.First && p.First != one.Then && p.Then != one.First && p.Then != one.Then);
        if (two == default)
            return false;
        comp.TakeOrder = new() { one, two };

        var even = (comp.Serial[^1] - '0') % 2 == 0;
        var radio = parts.Any(p => p.Kind == BombLoose.Radio);
        var letters = _random.Pick(new[] { "AB", "AK", "BX" });
        var letter = letters.Contains(comp.Serial[5]);
        var same = _random.Prob(0.5f);
        comp.SwitchAnswer = new[] { radio, letter, radio == letter == same };

        comp.Manual = new()
        {
            Page("wires",
                Loc.GetString("bomb-manual-wires-lamp", ("one", ColorName(lamps[0])), ("two", ColorName(lamps[1])), ("wire", ColorName(colors[0]))),
                Loc.GetString("bomb-manual-wires-other", ("wire", ColorName(colors[1]))),
                Loc.GetString("bomb-manual-wires-live")),
            Page("order",
                Order("bomb-manual-order-even", one, even), Order("bomb-manual-order-odd", one, !even),
                Order("bomb-manual-order-radio", two, radio), Order("bomb-manual-order-no-radio", two, !radio)),
            Page("switches",
                Loc.GetString("bomb-manual-switch-radio"),
                Loc.GetString("bomb-manual-switch-letter", ("one", letters[..1]), ("two", letters[1..])),
                Loc.GetString(same ? "bomb-manual-switch-same" : "bomb-manual-switch-different")),
        };
        return true;

        BombManualPage Page(string title, params string[] lines)
            => new() { Title = Loc.GetString($"bomb-manual-{title}"), Lines = lines.ToList() };

        // The line that goes for this bomb is the true one, and the other says the opposite.
        string Order(string line, (BombLoose First, BombLoose Then) pair, bool goes)
            => Loc.GetString(line, ("first", LooseName(goes ? pair.First : pair.Then)), ("then", LooseName(goes ? pair.Then : pair.First)));
    }

    private void OnPart(Entity<BombDefuseComponent> ent, BombPartMessage args)
    {
        if (args.Cut)
            TryCutLoose(ent, args.Part, args.Actor);
        else
            TryLift(ent, args.Part, args.Actor);
    }

    public void TrySwitch(Entity<BombDefuseComponent> ent, int index)
    {
        if (!Working(ent, BombDefuseComponent.PartsStep) || index < 0 || index >= ent.Comp.Switches.Length)
            return;
        ent.Comp.Switches[index] = !ent.Comp.Switches[index];
        _audio.PlayPvs(SwitchSound, ent);
        Refresh(ent);
    }

    public void TryCutLoose(Entity<BombDefuseComponent> ent, int index, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, BombDefuseComponent.PartsStep) || index < 0 || index >= comp.Parts.Count
            || comp.Parts[index] is not { Out: false, WireCut: false, Wire: { } color } part)
            return;
        if (!Holds(user, "Cutting"))
        {
            _popup.PopupEntity(Loc.GetString("bomb-defuse-need-cutter"), ent, user);
            return;
        }

        if (color != comp.SafeWire && comp.Parts.Any(p => p is { Kind: BombLoose.Battery, Out: false }))
        {
            if (Mistake(ent, user, Loc.GetString("bomb-defuse-loose-live", ("color", ColorName(color)))))
                Refresh(ent);
            return;
        }

        part.WireCut = true;
        _audio.PlayPvs(CutSound, ent);
        comp.Message = Loc.GetString("bomb-defuse-loose-cut");
        Refresh(ent);
    }

    public void TryLift(Entity<BombDefuseComponent> ent, int index, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, BombDefuseComponent.PartsStep) || index < 0 || index >= comp.Parts.Count || comp.Parts[index].Out)
            return;

        var part = comp.Parts[index];
        if (G.Covered(comp.Parts, index))
        {
            comp.Message = Loc.GetString("bomb-defuse-loose-stuck", ("part", LooseName(part.Kind)));
            Refresh(ent);
            return;
        }

        string? wrong = null;
        if (part is { Wire: not null, WireCut: false })
            wrong = Loc.GetString("bomb-defuse-loose-wired", ("part", LooseName(part.Kind)));
        foreach (var (first, then) in comp.TakeOrder)
        {
            if (then == part.Kind && comp.Parts.Any(p => p.Kind == first && !p.Out))
                wrong ??= Loc.GetString("bomb-defuse-loose-order", ("part", LooseName(first)));
        }

        // The igniter comes last, whatever is on top of it: every part around it is wired to notice.
        if (index == 0 && comp.Parts.Skip(1).Any(p => !p.Out))
            wrong ??= Loc.GetString("bomb-defuse-loose-early");
        if (index == 0 && !comp.Switches.SequenceEqual(comp.SwitchAnswer))
            wrong ??= Loc.GetString("bomb-defuse-loose-switches");
        if (wrong != null)
        {
            if (Mistake(ent, user, wrong))
                Refresh(ent);
            return;
        }

        part.Out = true;
        _audio.PlayPvs(LiftSound, ent);
        if (index == 0)
        {
            StepDone(ent, user);
            return;
        }

        var left = comp.Parts.Count(p => !p.Out) - 1;
        comp.Message = part.Kind == BombLoose.Battery && left > 0
            ? Loc.GetString("bomb-defuse-loose-battery-out")
            : Loc.GetString("bomb-defuse-loose-left", ("parts", left));
        Refresh(ent);
    }

    #endregion

    #region Core

    private void MakeCore(BombDefuseComponent comp)
    {
        var colors = Enum.GetValues<BombCoreColor>().ToList();
        _random.Shuffle(colors);
        comp.CoreWires = colors.Take(G.CoreWireCount).Select(c => new BombCoreWire { Color = c }).ToList();
        comp.CoreCut = 0;
        comp.CoreOrder = colors.Take(G.CoreWireCount).ToList();
        _random.Shuffle(comp.CoreOrder);
        comp.CoreOrder.RemoveRange(G.CoreCuts, comp.CoreOrder.Count - G.CoreCuts);
    }

    /// <summary>The core's wires swap places, and the screen asks for the ones left in a new order. Good cuts stay cut.</summary>
    private void MixCore(BombDefuseComponent comp)
    {
        var before = comp.CoreWires.Select(w => w.Color).ToList();
        do
            _random.Shuffle(comp.CoreWires);
        while (comp.CoreWires.Select(w => w.Color).SequenceEqual(before));

        var old = comp.CoreOrder.Skip(comp.CoreCut).ToList();
        var choices = comp.CoreWires.Where(w => !w.Cut).Select(w => w.Color).ToList();
        List<BombCoreColor> picked;
        do
        {
            _random.Shuffle(choices);
            picked = choices.Take(old.Count).ToList();
        }
        while (picked.SequenceEqual(old));
        comp.CoreOrder = comp.CoreOrder.Take(comp.CoreCut).Concat(picked).ToList();
    }

    private void OnCore(Entity<BombDefuseComponent> ent, BombCoreMessage args)
    {
        if (args.Wire == BombCoreMessage.Dropped)
            TryDropCore(ent, args.Actor);
        else
            TryCutCore(ent, args.Wire, args.Actor);
    }

    public void TryCutCore(Entity<BombDefuseComponent> ent, int index, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, BombDefuseComponent.CoreStep) || index < 0 || index >= comp.CoreWires.Count || comp.CoreWires[index].Cut
            || _timing.CurTime < comp.StepStart + comp.MinCoreTime)
            return;
        if (!Holds(user, "Cutting"))
        {
            _popup.PopupEntity(Loc.GetString("bomb-defuse-need-cutter"), ent, user);
            return;
        }

        var wire = comp.CoreWires[index];
        if (wire.Color != comp.CoreOrder[comp.CoreCut])
        {
            if (Mistake(ent, user, Loc.GetString("bomb-defuse-core-wrong")))
                Refresh(ent);
            return;
        }

        wire.Cut = true;
        comp.CoreCut++;
        _audio.PlayPvs(CutSound, ent);
        if (comp.CoreCut >= comp.CoreOrder.Count)
        {
            StepDone(ent, user);
            return;
        }

        comp.Message = Loc.GetString("bomb-defuse-core-next");
        Refresh(ent);
    }

    public void TryDropCore(Entity<BombDefuseComponent> ent, EntityUid user)
    {
        if (Working(ent, BombDefuseComponent.CoreStep) && Mistake(ent, user, Loc.GetString("bomb-defuse-core-dropped")))
            Refresh(ent);
    }

    #endregion
}
