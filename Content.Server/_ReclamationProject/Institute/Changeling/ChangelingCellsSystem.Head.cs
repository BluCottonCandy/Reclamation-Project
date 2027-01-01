// #Reclamation Project - a slug can take a body with no head: it grows a new one that matches the body (user, 2026-12-23).
using System.Linq;
using Content.Shared._Misfits.Genetics.Mutations;
using Content.Shared._Shitmed.Body.Part;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>The hair and face markings this body had before it lost its head.</summary>
[RegisterComponent]
public sealed partial class ChangelingLostHeadComponent : Component
{
    [ViewVariables] public Dictionary<MarkingCategories, List<Marking>> Markings = new();
}

public sealed partial class ChangelingCellsSystem
{
    [Dependency] private readonly MutationSystem _mutations = default!;

    /// <summary>The invisibility mutation from the chameleon mutator.</summary>
    public const string Invisibility = "MutationChameleon";

    private void InitializeHead() =>
        SubscribeLocalEvent<HumanoidAppearanceComponent, BodyPartRemovedEvent>(OnHeadLost, before: [typeof(SharedBodySystem)]);

    // Runs before the body forgets its hair, so it still works when the head itself is destroyed.
    private void OnHeadLost(Entity<HumanoidAppearanceComponent> ent, ref BodyPartRemovedEvent args)
    {
        if (args.Part.Comp.PartType != BodyPartType.Head || TerminatingOrDeleted(ent))
            return;
        var lost = EnsureComp<ChangelingLostHeadComponent>(ent);
        lost.Markings.Clear();
        foreach (var category in HeadCategories())
        {
            if (ent.Comp.MarkingSet.Markings.TryGetValue(category, out var list))
                lost.Markings[category] = Copy(list);
        }
    }

    private static HashSet<MarkingCategories> HeadCategories() =>
        HumanoidVisualLayersExtension.Sublayers(HumanoidVisualLayers.Head).Select(MarkingCategoriesConversion.FromHumanoidVisualLayers).ToHashSet();

    private static List<Marking> Copy(List<Marking> list) =>
        list.Select(marking => new Marking(marking.MarkingId, marking.MarkingColors.ToList())).ToList();

    /// <summary>Grows a head with the body's own skin, eyes, hair and face.</summary>
    private bool GrowHead(EntityUid body)
    {
        if (_body.GetBodyChildrenOfType(body, BodyPartType.Head).Any())
            return true;
        if (_body.GetRootPartOrNull(body) is not { } root)
            return false;

        var at = Transform(body).Coordinates;
        var head = Spawn("HeadHuman", at);
        if (!_body.TryCreatePartSlotAndAttach(root.Entity, "head", head, BodyPartType.Head))
        {
            Del(head);
            return false;
        }
        _body.TryCreateOrganSlot(head, "brain", out _);
        _body.TryCreateOrganSlot(head, "eyes", out _);
        var eyes = Spawn("OrganHumanEyes", at);
        if (!_body.InsertOrgan(head, eyes, "eyes"))
            Del(eyes);

        if (!TryComp<HumanoidAppearanceComponent>(body, out var look))
            return true;
        if (TryComp<ChangelingLostHeadComponent>(body, out var lost))
        {
            foreach (var category in HeadCategories())
            {
                look.MarkingSet.Markings.Remove(category);
                if (lost.Markings.TryGetValue(category, out var list))
                    look.MarkingSet.Markings[category] = Copy(list);
            }
            RemComp<ChangelingLostHeadComponent>(body);
        }
        // The new head only learns the body's look when this starts after it is attached.
        RemComp<BodyPartAppearanceComponent>(head);
        EnsureComp<BodyPartAppearanceComponent>(head);
        foreach (var layer in HumanoidVisualLayersExtension.Sublayers(HumanoidVisualLayers.Head))
            _humanoid.SetLayerVisibility(body, layer, true, true, look);
        Dirty(body, look);
        return true;
    }

    /// <summary>Somebody with the invisibility mutation keeps it in a borrowed body.</summary>
    private void CarryInvisibility(EntityUid body, ChangelingState state)
    {
        if (state.Original is not { } original || original == body || TerminatingOrDeleted(original) ||
            !_mutations.HasMutation(original, Invisibility) || _mutations.HasMutation(body, Invisibility))
            return;
        _mutations.EnsureMutatable(body);
        _mutations.AddMutation(body, Invisibility, automatic: true);
    }
}
