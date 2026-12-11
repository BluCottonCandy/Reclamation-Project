// #Reclamation Project - augments: Cyberneticist-only augment recipes on the workbenches.
using Content.Server.Popups;
using Content.Shared._ReclamationProject.Cyberware;
using Content.Shared.Lathe;
using Content.Shared.Research.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Cyberware;

public sealed class CyberneticistLatheSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CyberneticistLatheComponent, LatheGetRecipesEvent>(OnGetRecipes);
    }

    private void OnGetRecipes(EntityUid uid, CyberneticistLatheComponent comp, LatheGetRecipesEvent args)
    {
        foreach (var recipe in _proto.EnumeratePrototypes<LatheRecipePrototype>())
        {
            if (recipe.Category is not { } cat || !comp.Categories.Contains(cat))
                continue;
            if (!args.Recipes.Contains(recipe.ID))
                args.Recipes.Add(recipe.ID);
        }
    }

    /// <summary>False (with a popup) when <paramref name="user"/> tries to queue an augment recipe without the trait.</summary>
    public bool CanQueue(EntityUid lathe, EntityUid user, LatheRecipePrototype recipe)
    {
        if (!TryComp<CyberneticistLatheComponent>(lathe, out var comp))
            return true;
        if (recipe.Category is not { } cat || !comp.Categories.Contains(cat))
            return true;
        if (!comp.RequireTrait || HasComp<CyberneticistComponent>(user))
            return true;

        _popup.PopupEntity(Loc.GetString(comp.DeniedPopup), lathe, user);
        return false;
    }
}
