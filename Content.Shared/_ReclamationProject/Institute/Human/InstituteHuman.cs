// #Reclamation Project - Institute Humans carry a relay in their head and can use it and the Institute radio, but only
// after the Director or a Division Head says yes (user, 2026-12-23). They ask with two buttons, saying why.
using Content.Shared.Actions;

namespace Content.Shared._ReclamationProject.Institute.Human;

/// <summary>On the Institute Human race: the locked relay, the two ask buttons, and what an approval gave this body.</summary>
[RegisterComponent]
public sealed partial class InstituteHumanComponent : Component
{
    [DataField] public string RelayOrgan = "InstituteRelayImplant";
    [DataField] public string RadioImplant = "InstituteRadioImplant";
    [DataField] public string AskRadioAction = "ActionInstituteAskRadio";
    [DataField] public string AskRelayAction = "ActionInstituteAskRelay";

    [ViewVariables] public EntityUid? AskRadio;
    [ViewVariables] public EntityUid? AskRelay;

    /// <summary>The relay is only put in once: cut it out and it stays out.</summary>
    [ViewVariables] public bool RelayGiven;

    [ViewVariables] public EntityUid? GivenRadio;
    [ViewVariables] public bool GivenRelayUse;
}

public sealed partial class InstituteAskRadioEvent : InstantActionEvent;

public sealed partial class InstituteAskRelayEvent : InstantActionEvent;
