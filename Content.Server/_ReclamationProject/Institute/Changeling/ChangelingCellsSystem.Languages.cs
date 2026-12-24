// #Reclamation Project - what a changeling understands in another shape (user, 2026-12-24). The slug understands every
// language. Creatures and borrowed bodies understand what their own body knows; a borrowed body can speak it too.
using System.Linq;
using Content.Server.Language;
using Content.Shared.Language;
using Content.Shared.Language.Events;
using Robust.Shared.Prototypes;

namespace Content.Server._ReclamationProject.Institute.Changeling;

/// <summary>Languages a changeling brought along from their own body.</summary>
[RegisterComponent]
public sealed partial class ChangelingKeptLanguagesComponent : Component
{
    [ViewVariables] public HashSet<ProtoId<LanguagePrototype>> Understood = new();
    [ViewVariables] public HashSet<ProtoId<LanguagePrototype>> Spoken = new();
}

public sealed partial class ChangelingCellsSystem
{
    [Dependency] private readonly LanguageSystem _languages = default!;

    private void InitializeLanguages()
    {
        SubscribeLocalEvent<ChangelingSlugComponent, DetermineEntityLanguagesEvent>(OnSlugLanguages);
        SubscribeLocalEvent<ChangelingKeptLanguagesComponent, DetermineEntityLanguagesEvent>(OnKeptLanguages);
    }

    private void OnSlugLanguages(Entity<ChangelingSlugComponent> ent, ref DetermineEntityLanguagesEvent args)
    {
        foreach (var language in _proto.EnumeratePrototypes<LanguagePrototype>())
            args.UnderstoodLanguages.Add(language.ID);
    }

    private void OnKeptLanguages(Entity<ChangelingKeptLanguagesComponent> ent, ref DetermineEntityLanguagesEvent args)
    {
        args.UnderstoodLanguages.UnionWith(ent.Comp.Understood);
        args.SpokenLanguages.UnionWith(ent.Comp.Spoken);
    }

    /// <summary>What their own body knows, for the bodies they borrow later.</summary>
    private void RememberLanguages(EntityUid body, ChangelingState state)
    {
        state.Understood = _languages.GetUnderstoodLanguages(body).ToHashSet();
        state.Spoken = _languages.GetSpokenLanguages(body).ToHashSet();
    }

    private void KeepLanguages(EntityUid form, IEnumerable<ProtoId<LanguagePrototype>> understood, IEnumerable<ProtoId<LanguagePrototype>> spoken)
    {
        var kept = EnsureComp<ChangelingKeptLanguagesComponent>(form);
        kept.Understood = understood.ToHashSet();
        kept.Spoken = spoken.ToHashSet();
        _languages.UpdateEntityLanguages(form);
    }

    private void ForgetLanguages(EntityUid body)
    {
        if (RemComp<ChangelingKeptLanguagesComponent>(body))
            _languages.UpdateEntityLanguages(body);
    }
}
