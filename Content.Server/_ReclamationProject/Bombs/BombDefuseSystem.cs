using System.Linq;
using System.Numerics;
using Content.Server.Defusable.Components;
using Content.Server.Defusable.Systems;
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

/// <summary>#Reclamation Project - the three defusing steps. There is no other way to stop a ticking bomb (user, 2026-12-27).</summary>
public sealed class BombDefuseSystem : EntitySystem
{
    private static readonly SoundSpecifier CutSound = new SoundPathSpecifier("/Audio/Items/wirecutter.ogg");
    private static readonly SoundSpecifier WrongSound = new SoundPathSpecifier("/Audio/Machines/buzz-two.ogg");
    private static readonly SoundSpecifier StepSound = new SoundPathSpecifier("/Audio/Machines/chime.ogg");

    [Dependency] private readonly DefusableSystem _defusable = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedToolSystem _tools = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<BombDefuseComponent, BombArmedEvent>((uid, comp, _) => Reset((uid, comp)));
        SubscribeLocalEvent<BombDefuseComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<BombDefuseComponent, InteractHandEvent>(OnHand);
        Subs.BuiEvents<BombDefuseComponent>(BombDefuseUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>((uid, comp, _) => Refresh((uid, comp)));
            subs.Event<BombWireMessage>((Entity<BombDefuseComponent> ent, ref BombWireMessage args) => OnWire(ent, args));
            subs.Event<BombCodeMessage>((Entity<BombDefuseComponent> ent, ref BombCodeMessage args) => TryCode(ent, args.Digits, args.Actor));
            subs.Event<BombHandsMessage>((Entity<BombDefuseComponent> ent, ref BombHandsMessage args) => OnHands(ent, args));
        });
    }

    // After a mistake the clock runs faster than real time.
    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<BombDefuseComponent, ActiveTimerTriggerComponent>();
        while (query.MoveNext(out _, out var comp, out var timer))
        {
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
        if (!PanelOpen(ent))
        {
            _popup.PopupEntity(Loc.GetString("bomb-defuse-panel"), ent, user);
            return true;
        }

        return _ui.TryOpenUi(ent.Owner, BombDefuseUiKey.Key, user);
    }

    private bool PanelOpen(EntityUid uid) => TryComp<WiresPanelComponent>(uid, out var panel) && panel.Open;

    /// <summary>Is this step the one being done, on a ticking bomb with its panel open?</summary>
    private bool Working(Entity<BombDefuseComponent> ent, int step)
        => ent.Comp.Step == step && PanelOpen(ent) && HasComp<ActiveTimerTriggerComponent>(ent)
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
            Mistakes = comp.Mistakes,
            Remaining = timer.TimeRemaining,
            Speed = comp.Speed,
            Message = comp.Message,
            Wires = comp.Step == 1 ? comp.Wires : new(),
            Tested = comp.Tested,
            Guesses = comp.Step == 2 ? comp.Guesses : new(),
            TriesLeft = Math.Max(0, comp.CodeTries - comp.CodeUsed),
            Path = comp.Step == 3 ? comp.Path : new(),
            Contacts = comp.Step == 3 ? comp.Contacts : new(),
        });
    }

    #endregion

    #region Steps

    /// <summary>
    /// A freshly armed bomb: new wires, new code. Mistakes and used guesses only start at zero the first time
    /// (user, 2026-12-27): three mistakes cover all three steps, and nothing you spend comes back.
    /// </summary>
    public void Reset(Entity<BombDefuseComponent> ent)
    {
        if (!ent.Comp.Played)
        {
            ent.Comp.Mistakes = 0;
            ent.Comp.CodeUsed = 0;
            ent.Comp.Speed = 1f;
        }
        StartStep(ent, 1);
    }

    private void StartStep(Entity<BombDefuseComponent> ent, int step)
    {
        var comp = ent.Comp;
        comp.Step = step;
        comp.StepStart = _timing.CurTime;
        comp.Tested = -1;
        switch (step)
        {
            case 1:
                MakeWires(comp);
                break;
            case 2:
                MakeCode(comp);
                break;
            case 3:
                MakePath(comp);
                break;
        }

        comp.Message = Loc.GetString(step switch { 1 => "bomb-defuse-wires", 2 => "bomb-defuse-code", _ => "bomb-defuse-hands" },
            ("order", string.Join(", ", comp.Order.Select(PartName))));
        Refresh(ent);
    }

    private void StepDone(Entity<BombDefuseComponent> ent, EntityUid user)
    {
        if (ent.Comp.Step < BombDefuseComponent.Steps)
        {
            _audio.PlayPvs(StepSound, ent);
            StartStep(ent, ent.Comp.Step + 1);
            return;
        }

        _log.Add(LogType.Explosion, LogImpact.High, $"{ToPrettyString(user):user} has defused {ToPrettyString(ent):entity}!");
        _ui.CloseUi(ent.Owner, BombDefuseUiKey.Key);
        _defusable.TryDefuseBomb(ent, Comp<DefusableComponent>(ent));
    }

    /// <summary>Counts a mistake. False when it was the last one.</summary>
    private bool Mistake(Entity<BombDefuseComponent> ent, EntityUid user, string what)
    {
        var comp = ent.Comp;
        comp.Played = true;
        comp.Mistakes++;
        _log.Add(LogType.Explosion, LogImpact.High, $"{ToPrettyString(user):user} made mistake {comp.Mistakes} defusing {ToPrettyString(ent):entity}");
        if (comp.Mistakes >= comp.MaxMistakes)
        {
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
        comp.Message = $"{what} {Loc.GetString("bomb-defuse-penalty")}";
        return true;
    }

    private string PartName(BombPart part) => Loc.GetString($"bomb-defuse-part-{part.ToString().ToLowerInvariant()}");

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
        var rows = new[] { Shuffled(G.WireCount), Shuffled(G.WireCount), Shuffled(G.WireCount), Shuffled(G.WireCount) };
        comp.Wires = new();
        for (var i = 0; i < G.WireCount; i++)
        {
            comp.Wires.Add(new BombWire
            {
                Color = colors[i] / 2,
                Part = (BombPart) parts[i],
                Rows = new[] { i, rows[0][i], rows[1][i], rows[2][i], rows[3][i] },
            });
        }

        comp.CutCount = 0;
        comp.Order = parts.Select(p => (BombPart) p).Where(p => p != BombPart.Spare).ToList();
        _random.Shuffle(comp.Order);
        comp.Order.RemoveRange(3, comp.Order.Count - 3);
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

        comp.Message = Loc.GetString("bomb-defuse-wires-next", ("part", PartName(comp.Order[comp.CutCount])));
        Refresh(ent);
    }

    #endregion

    #region Code

    private void MakeCode(BombDefuseComponent comp)
    {
        comp.Code = Shuffled(10).Take(G.CodeLength).ToArray();
        comp.Guesses = new();
    }

    public void TryCode(Entity<BombDefuseComponent> ent, int[] digits, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, 2) || digits.Length != G.CodeLength || digits.Any(d => d is < 0 or > 9) || digits.Distinct().Count() != digits.Length)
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

    #region Steady hands

    private void MakePath(BombDefuseComponent comp)
    {
        float High() => _random.NextFloat(50, 110);
        float Low() => _random.NextFloat(200, 250);
        var a = High();
        var b = Low();
        var c = High();
        var d = Low();
        var e = _random.NextFloat(50, 250);
        comp.Path = new()
        {
            new(50, 150), new(120, 150), new(120, a), new(220, a), new(220, b), new(330, b),
            new(330, c), new(430, c), new(430, d), new(530, d), new(530, e), new(600, e),
        };
        comp.Contacts = new()
        {
            new BombContact { Pos = new Vector2(220, (a + b) / 2), Vertical = true },
            new BombContact { Pos = new Vector2(380, c), Offset = 0.7f },
            new BombContact { Pos = new Vector2(430, (c + d) / 2), Vertical = true, Offset = 1.3f },
        };
    }

    private void OnHands(Entity<BombDefuseComponent> ent, BombHandsMessage args) => TryHands(ent, args.Done, args.Actor);

    public void TryHands(Entity<BombDefuseComponent> ent, bool done, EntityUid user)
    {
        var comp = ent.Comp;
        if (!Working(ent, 3))
            return;

        if (done)
        {
            if (_timing.CurTime >= comp.StepStart + comp.MinHandsTime)
                StepDone(ent, user);
            else
                Refresh(ent);
            return;
        }

        if (_timing.CurTime < comp.NextHit)
            return;
        comp.NextHit = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        if (Mistake(ent, user, Loc.GetString("bomb-defuse-hands-hit")))
            Refresh(ent);
    }

    #endregion
}
