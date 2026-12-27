// #Reclamation Project - the Institute bio-lab: every medicine machine in one.
// Chem dispenser + ChemMaster (same beaker), heater/cooler, mixer for the Institute-only FEV recipes,
// a recipe book that writes down what you make, a recipe helper, and auto-make for INT 10.
using System.Linq;
using System.Text;
using Content.Server.Chat.Managers;
using Content.Server.Paper;
using Content.Shared._Misfits.Special;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._ReclamationProject.FEV;

[RegisterComponent]
public sealed partial class FEVBioLabComponent : Component
{
    /// <summary>The temperature it holds the beaker at, or null when the heater/cooler is off.</summary>
    [DataField]
    public float? Target;

    /// <summary>The one beaker slot shared by the dispenser, ChemMaster, heater and mixer.</summary>
    [DataField]
    public string ContainerId = "beakerSlot";

    /// <summary>Slot for the recipe book (any book or paper).</summary>
    [DataField]
    public string RecipeSlot = "recipeBook";

    [DataField]
    public List<float> Settings = new() { 240f, 350f, 370f, 380f, 390f, 400f, 420f };

    /// <summary>Intelligence needed to use auto-make.</summary>
    [DataField]
    public int AutoMakeIntelligence = 10;

    /// <summary>Seconds between auto-make steps.</summary>
    [DataField]
    public float StepSeconds = 4f;

    public float Accumulator;

    /// <summary>What was in the beaker last tick, to spot reactions for the recipe book.</summary>
    public Dictionary<string, FixedPoint2> LastContents = new();

    /// <summary>Auto-make: reactions still to run, in order.</summary>
    public Queue<string> AutoSteps = new();
    public int AutoTotal;
    public TimeSpan NextAutoStep;
    public EntityUid? AutoUser;
}

/// <summary>
/// Put a beaker in. Click to open the dispenser; right-click for the ChemMaster, temperature, mixing,
/// the recipe helper and auto-make. Institute-only recipes need the InstituteBioLab mixing category,
/// which only this machine has.
/// </summary>
public sealed class FEVBioLabSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly SharedSpecialSystem _special = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedSolutionContainerMixerSystem _mixer = default!;
    [Dependency] private readonly IChatManager _chat = default!;

    private static readonly VerbCategory TemperatureCategory = new("fev-biolab-verb-category");
    private static readonly VerbCategory AutoCategory = new("fev-biolab-auto-category");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FEVBioLabComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<FEVBioLabComponent, ExaminedEvent>(OnExamined);
    }

    public void SetTarget(Entity<FEVBioLabComponent> ent, float? target)
    {
        ent.Comp.Target = target;
        HoldTemperature(ent);
    }

    #region Verbs

    private void OnVerbs(Entity<FEVBioLabComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        var priority = 0;
        foreach (var setting in ent.Comp.Settings)
        {
            var temperature = setting;
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("fev-biolab-set", ("temp", (int) temperature)),
                Category = TemperatureCategory,
                Priority = priority--,
                Act = () =>
                {
                    SetTarget(ent, temperature);
                    _popup.PopupEntity(Loc.GetString("fev-biolab-set-popup", ("temp", (int) temperature)), ent, user);
                },
            });
        }

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("fev-biolab-off"),
            Category = TemperatureCategory,
            Priority = priority - 1,
            Act = () =>
            {
                SetTarget(ent, null);
                _popup.PopupEntity(Loc.GetString("fev-biolab-off-popup"), ent, user);
            },
        });

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("fev-biolab-mix"),
            Priority = 5,
            Act = () =>
            {
                if (TryComp<SolutionContainerMixerComponent>(ent, out var mixer))
                    _mixer.TryStartMix((ent, mixer), user);
            },
        });

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("fev-biolab-chemmaster"),
            Priority = 4,
            Act = () =>
            {
                if (TryComp<ActorComponent>(user, out var actor))
                    _ui.OpenUi(ent.Owner, ChemMasterUiKey.Key, actor.PlayerSession);
            },
        });

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("fev-biolab-helper"),
            Priority = 3,
            Act = () => ShowHelper(ent, user),
        });

        // Auto-make: one entry per recipe in the book.
        var auto = 0;
        foreach (var reaction in KnownRecipes(ent))
        {
            var id = reaction.ID;
            args.Verbs.Add(new AlternativeVerb
            {
                Text = RecipeName(reaction),
                Category = AutoCategory,
                Priority = auto--,
                Act = () => TryAutoMake(ent, user, id),
            });
        }
    }

    private void OnExamined(Entity<FEVBioLabComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(ent.Comp.Target is { } target
            ? Loc.GetString("fev-biolab-examine-set", ("temp", (int) target))
            : Loc.GetString("fev-biolab-examine-off"));

        args.PushMarkup(Loc.GetString(RecipeBook(ent) != null ? "fev-biolab-examine-book" : "fev-biolab-examine-no-book",
            ("count", KnownRecipes(ent).Count)));

        if (ent.Comp.AutoSteps.Count > 0)
            args.PushMarkup(Loc.GetString("fev-biolab-examine-auto", ("left", ent.Comp.AutoSteps.Count)));
    }

    #endregion

    #region Beaker + reactions

    public Entity<SolutionComponent>? Beaker(Entity<FEVBioLabComponent> ent)
    {
        if (_slots.GetItemOrNull(ent, ent.Comp.ContainerId) is not { } beaker
            || !_solution.TryGetFitsInDispenser(beaker, out var solution, out _))
            return null;
        return solution;
    }

    public EntityUid? RecipeBook(Entity<FEVBioLabComponent> ent) => _slots.GetItemOrNull(ent, ent.Comp.RecipeSlot);

    /// <summary>Reactions this machine can run: no mixer needed, or one this machine has.</summary>
    private bool CanRunHere(EntityUid lab, ReactionPrototype reaction)
    {
        if (reaction.MixingCategories == null || reaction.MixingCategories.Count == 0)
            return true;
        if (!TryComp<ReactionMixerComponent>(lab, out var mixer))
            return false;
        return reaction.MixingCategories.All(c => mixer.ReactionTypes.Contains(c));
    }

    private string ReagentName(string id) =>
        _proto.TryIndex<ReagentPrototype>(id, out var reagent) ? reagent.LocalizedName : id;

    public string RecipeName(ReactionPrototype reaction) =>
        string.Join(" + ", reaction.Products.Keys.Select(ReagentName));

    /// <summary>One line written into the recipe book.</summary>
    public string RecipeLine(ReactionPrototype reaction)
    {
        var sb = new StringBuilder();
        sb.Append(RecipeName(reaction)).Append(": ");
        sb.Append(string.Join(", ", reaction.Reactants.Select(r =>
            $"{r.Value.Amount} {ReagentName(r.Key)}{(r.Value.Catalyst ? " (catalyst)" : string.Empty)}")));
        if (reaction.MinimumTemperature > 0f)
            sb.Append($", heat to {(int) reaction.MinimumTemperature} K");
        if (!float.IsPositiveInfinity(reaction.MaximumTemperature))
            sb.Append($", keep under {(int) reaction.MaximumTemperature} K");
        sb.Append(" -> ").Append(string.Join(", ", reaction.Products.Select(p => $"{p.Value} {ReagentName(p.Key)}")));
        return sb.ToString();
    }

    /// <summary>
    /// Recipes written in the book (or paper) in the slot. A recipe counts when the text names what it makes and
    /// every ingredient, so correct hand-written recipes work as well as the ones the machine wrote.
    /// </summary>
    public List<ReactionPrototype> KnownRecipes(Entity<FEVBioLabComponent> ent)
    {
        var list = new List<ReactionPrototype>();
        if (RecipeBook(ent) is not { } book || !TryComp<PaperComponent>(book, out var paper))
            return list;

        var text = paper.PaperContent.ToLowerInvariant();
        if (text.Length == 0)
            return list;

        foreach (var reaction in _proto.EnumeratePrototypes<ReactionPrototype>())
        {
            if (reaction.Products.Count == 0 || !CanRunHere(ent, reaction))
                continue;
            if (!reaction.Products.Keys.All(p => text.Contains(ReagentName(p).ToLowerInvariant())))
                continue;
            if (!reaction.Reactants.Keys.All(r => text.Contains(ReagentName(r).ToLowerInvariant())))
                continue;
            list.Add(reaction);
        }

        return list.OrderBy(RecipeName).ToList();
    }

    /// <summary>Writes a recipe into the book, unless it's already in there.</summary>
    public void WriteRecipe(Entity<FEVBioLabComponent> ent, ReactionPrototype reaction)
    {
        if (RecipeBook(ent) is not { } book || !TryComp<PaperComponent>(book, out var paper))
            return;
        if (KnownRecipes(ent).Any(r => r.ID == reaction.ID))
            return;

        var line = RecipeLine(reaction);
        var content = paper.PaperContent.Length == 0 ? line : paper.PaperContent.TrimEnd() + "\n" + line;
        if (content.Length > paper.ContentSize)
            return;
        _paper.SetContent(book, content, paper);
    }

    /// <summary>
    /// Spots reactions that just happened in the beaker: every product went up and an ingredient went down.
    /// Those get written into the recipe book.
    /// </summary>
    public void TrackReactions(Entity<FEVBioLabComponent> ent)
    {
        var beaker = Beaker(ent);
        var now = new Dictionary<string, FixedPoint2>();
        if (beaker is { } b)
        {
            foreach (var r in b.Comp.Solution.Contents)
                now[r.Reagent.Prototype] = now.GetValueOrDefault(r.Reagent.Prototype) + r.Quantity;
        }

        var before = ent.Comp.LastContents;
        ent.Comp.LastContents = now;
        if (beaker == null || before.Count == 0 || RecipeBook(ent) == null)
            return;

        foreach (var reaction in _proto.EnumeratePrototypes<ReactionPrototype>())
        {
            if (reaction.Products.Count == 0 || !CanRunHere(ent, reaction))
                continue;
            if (!reaction.Products.Keys.All(p => now.GetValueOrDefault(p) > before.GetValueOrDefault(p)))
                continue;
            if (!reaction.Reactants.Any(r => !r.Value.Catalyst && now.GetValueOrDefault(r.Key) < before.GetValueOrDefault(r.Key)))
                continue;
            WriteRecipe(ent, reaction);
        }
    }

    #endregion

    #region Recipe helper

    /// <summary>What can be made right now from what's in the beaker.</summary>
    public List<ReactionPrototype> Makeable(Entity<FEVBioLabComponent> ent)
    {
        var list = new List<ReactionPrototype>();
        if (Beaker(ent) is not { } beaker)
            return list;

        // Everything the machine is holding counts, not just the beaker (user, 2026-12-27).
        var have = Stock(ent);
        foreach (var r in beaker.Comp.Solution.Contents)
            have[r.Reagent.Prototype] = have.GetValueOrDefault(r.Reagent.Prototype) + r.Quantity;

        foreach (var reaction in _proto.EnumeratePrototypes<ReactionPrototype>())
        {
            if (reaction.Products.Count == 0 || reaction.Reactants.Count == 0 || !CanRunHere(ent, reaction))
                continue;
            if (reaction.Reactants.All(r => have.GetValueOrDefault(r.Key) >= r.Value.Amount))
                list.Add(reaction);
        }

        return list;
    }

    private void ShowHelper(Entity<FEVBioLabComponent> ent, EntityUid user)
    {
        if (Beaker(ent) == null)
        {
            _popup.PopupEntity(Loc.GetString("fev-biolab-no-beaker"), ent, user);
            return;
        }

        var makeable = Makeable(ent);
        if (makeable.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("fev-biolab-helper-none"), ent, user);
            return;
        }

        if (!TryComp<ActorComponent>(user, out var actor))
            return;

        var text = Loc.GetString("fev-biolab-helper-header") + "\n" +
                   string.Join("\n", makeable.Select(r => "- " + RecipeLine(r)));
        _chat.DispatchServerMessage(actor.PlayerSession, text);
        _popup.PopupEntity(Loc.GetString("fev-biolab-helper-popup", ("count", makeable.Count)), ent, user);
    }

    #endregion

    #region Auto-make

    /// <summary>
    /// Every container the machine is holding apart from the beaker: the dispenser's jugs, a bottle in the output
    /// slot, anything else someone left in it. Auto-make pours from these (user, 2026-12-27).
    /// </summary>
    public List<Entity<SolutionComponent>> StockSolutions(Entity<FEVBioLabComponent> ent)
    {
        var found = new List<Entity<SolutionComponent>>();
        var beaker = _slots.GetItemOrNull(ent, ent.Comp.ContainerId);
        foreach (var container in _containers.GetAllContainers(ent))
        {
            foreach (var held in container.ContainedEntities)
            {
                if (held == beaker || !TryComp<SolutionContainerManagerComponent>(held, out var manager))
                    continue;
                foreach (var (_, soln) in _solution.EnumerateSolutions((held, manager)))
                    found.Add(soln);
            }
        }
        return found;
    }

    /// <summary>What the machine is holding, by reagent.</summary>
    public Dictionary<string, FixedPoint2> Stock(Entity<FEVBioLabComponent> ent)
    {
        var stock = new Dictionary<string, FixedPoint2>();
        foreach (var soln in StockSolutions(ent))
        {
            foreach (var r in soln.Comp.Solution.Contents)
                stock[r.Reagent.Prototype] = stock.GetValueOrDefault(r.Reagent.Prototype) + r.Quantity;
        }
        return stock;
    }

    /// <summary>
    /// Pours what a recipe is short of out of the machine's own stock and into the beaker, as many batches as the
    /// stock and the beaker allow. Returns false when there isn't enough of something.
    /// </summary>
    public bool Pour(Entity<FEVBioLabComponent> ent, ReactionPrototype reaction)
    {
        if (Beaker(ent) is not { } beaker)
            return false;

        var have = new Dictionary<string, FixedPoint2>();
        foreach (var r in beaker.Comp.Solution.Contents)
            have[r.Reagent.Prototype] = have.GetValueOrDefault(r.Reagent.Prototype) + r.Quantity;
        var stock = Stock(ent);

        // How many batches we can manage: what the stock holds, and what still fits in the beaker.
        var batches = int.MaxValue;
        FixedPoint2 perBatch = 0;
        foreach (var (reagent, reactant) in reaction.Reactants)
        {
            var short_ = reactant.Amount - have.GetValueOrDefault(reagent);
            if (short_ > 0)
                perBatch += reactant.Amount;
            var total = have.GetValueOrDefault(reagent) + stock.GetValueOrDefault(reagent);
            batches = Math.Min(batches, (int) (total / reactant.Amount).Int());
        }
        if (batches <= 0)
            return false;
        if (perBatch > 0)
            batches = Math.Min(batches, Math.Max(1, (int) (beaker.Comp.Solution.AvailableVolume / perBatch).Int()));
        if (batches == int.MaxValue)
            return true; // everything was already in the beaker

        foreach (var (reagent, reactant) in reaction.Reactants)
        {
            var want = reactant.Amount * batches - have.GetValueOrDefault(reagent);
            if (want <= 0)
                continue;
            foreach (var soln in StockSolutions(ent))
            {
                if (want <= 0)
                    break;
                var there = soln.Comp.Solution.GetTotalPrototypeQuantity(reagent);
                if (there <= 0)
                    continue;
                var take = FixedPoint2.Min(want, there);
                if (!_solution.RemoveReagent(soln, reagent, take))
                    continue;
                var moved = new Solution();
                moved.AddReagent(reagent, take);
                _solution.TryAddSolution(beaker, moved);
                want -= take;
            }
            if (want > 0)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Plans the steps for a recipe: anything missing that another known recipe makes is made first (up to 3 deep).
    /// </summary>
    public List<string> PlanSteps(Entity<FEVBioLabComponent> ent, string reactionId)
    {
        var known = KnownRecipes(ent);
        var steps = new List<string>();
        var have = Stock(ent); // everything in the machine counts, not just the beaker (user, 2026-12-27)
        if (Beaker(ent) is { } beaker)
        {
            foreach (var r in beaker.Comp.Solution.Contents)
                have[r.Reagent.Prototype] = have.GetValueOrDefault(r.Reagent.Prototype) + r.Quantity;
        }

        void Plan(string id, int depth)
        {
            if (depth > 3 || steps.Contains(id) || !_proto.TryIndex<ReactionPrototype>(id, out var reaction))
                return;

            foreach (var (reagent, reactant) in reaction.Reactants)
            {
                if (reactant.Catalyst || have.GetValueOrDefault(reagent) >= reactant.Amount)
                    continue;
                var maker = known.FirstOrDefault(k => k.Products.ContainsKey(reagent) && !steps.Contains(k.ID));
                if (maker != null)
                    Plan(maker.ID, depth + 1);
            }

            steps.Add(id);
        }

        Plan(reactionId, 0);
        return steps;
    }

    public bool TryAutoMake(Entity<FEVBioLabComponent> ent, EntityUid user, string reactionId)
    {
        if (!_special.UsesSpecialStats(user)
            || _special.GetEffective(user, SpecialStat.Intelligence) < ent.Comp.AutoMakeIntelligence)
        {
            _popup.PopupEntity(Loc.GetString("fev-biolab-auto-need-int", ("int", ent.Comp.AutoMakeIntelligence)), ent, user, PopupType.SmallCaution);
            return false;
        }

        if (!KnownRecipes(ent).Any(r => r.ID == reactionId))
        {
            _popup.PopupEntity(Loc.GetString("fev-biolab-auto-not-in-book"), ent, user);
            return false;
        }

        if (Beaker(ent) == null)
        {
            _popup.PopupEntity(Loc.GetString("fev-biolab-no-beaker"), ent, user);
            return false;
        }

        StartAutoMake(ent, user, reactionId);
        return true;
    }

    /// <summary>Starts auto-make without the Intelligence check (tests, admin).</summary>
    public void StartAutoMake(Entity<FEVBioLabComponent> ent, EntityUid? user, string reactionId)
    {
        ent.Comp.AutoSteps.Clear();
        foreach (var step in PlanSteps(ent, reactionId))
            ent.Comp.AutoSteps.Enqueue(step);
        ent.Comp.AutoTotal = ent.Comp.AutoSteps.Count;
        ent.Comp.AutoUser = user;
        ent.Comp.NextAutoStep = _timing.CurTime;

        if (user is { } u)
            _popup.PopupEntity(Loc.GetString("fev-biolab-auto-start", ("steps", ent.Comp.AutoTotal)), ent, u);
    }

    /// <summary>Runs the next auto-make step: sets the right temperature, then mixes.</summary>
    public void RunAutoStep(Entity<FEVBioLabComponent> ent)
    {
        if (!ent.Comp.AutoSteps.TryDequeue(out var id) || !_proto.TryIndex<ReactionPrototype>(id, out var reaction))
            return;

        if (Beaker(ent) is not { } beaker)
        {
            ent.Comp.AutoSteps.Clear();
            return;
        }

        float target;
        if (reaction.MinimumTemperature > 0f)
            target = reaction.MinimumTemperature + 5f;
        else if (!float.IsPositiveInfinity(reaction.MaximumTemperature))
            target = MathF.Max(1f, reaction.MaximumTemperature - 10f);
        else
            target = beaker.Comp.Solution.Temperature;

        // Load the ingredients out of the machine's own stock first, then bring the lot up to temperature:
        // heating an empty beaker and then pouring cold reagents in would never react (user, 2026-12-27).
        if (!Pour(ent, reaction) && ent.Comp.AutoUser is { } missing && !Deleted(missing))
            _popup.PopupEntity(Loc.GetString("fev-biolab-auto-short", ("name", RecipeName(reaction))), ent, missing, PopupType.SmallCaution);
        SetTarget(ent, target);
        TryComp<ReactionMixerComponent>(ent, out var mixer);
        _solution.UpdateChemicals(beaker, true, mixer);

        var step = ent.Comp.AutoTotal - ent.Comp.AutoSteps.Count;
        if (ent.Comp.AutoUser is { } user && !Deleted(user))
        {
            _popup.PopupEntity(Loc.GetString(ent.Comp.AutoSteps.Count == 0 ? "fev-biolab-auto-done" : "fev-biolab-auto-step",
                ("step", step), ("steps", ent.Comp.AutoTotal), ("name", RecipeName(reaction))), ent, user);
        }

        if (ent.Comp.AutoSteps.Count == 0)
            ent.Comp.AutoUser = null;
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<FEVBioLabComponent>();
        while (query.MoveNext(out var uid, out var lab))
        {
            if (lab.AutoSteps.Count > 0 && now >= lab.NextAutoStep)
            {
                lab.NextAutoStep = now + TimeSpan.FromSeconds(lab.StepSeconds);
                RunAutoStep((uid, lab));
            }

            lab.Accumulator += frameTime;
            if (lab.Accumulator < 0.5f)
                continue;
            lab.Accumulator = 0f;
            HoldTemperature((uid, lab));
            TrackReactions((uid, lab));
        }
    }

    private void HoldTemperature(Entity<FEVBioLabComponent> ent)
    {
        if (ent.Comp.Target is not { } target || Beaker(ent) is not { } solution)
            return;

        _solution.SetTemperature(solution, target);
    }
}
