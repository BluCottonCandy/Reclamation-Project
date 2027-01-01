using Content.Shared._ReclamationProject.Institute.Cloak;

namespace Content.Client.PDA;

/// <summary>#Reclamation Project - the tablet's "Stealth" tab: how long the invisibility chip has left (user, 2026-12-29).</summary>
public sealed partial class PdaMenu
{
    private const int LowSeconds = 60;
    private static readonly Color StealthSoft = Color.FromHex("#9fb8c8");
    private static readonly Color StealthGood = Color.FromHex("#7CFC9A");
    private static readonly Color StealthLow = Color.FromHex("#FF6B5E");

    private bool _hasStealth;

    public void UpdateStealth(InstituteCloakStatusMessage status)
    {
        _hasStealth = status.Chip;
        // An open program takes the whole bar, the other tabs are hidden then too.
        StealthButton.Visible = status.Chip && !ProgramTitle.Visible;
        if (!status.Chip && _currentView == StealthView)
            ToHomeScreen();

        StealthStatus.Text = Loc.GetString(status.On ? "institute-cloak-tab-on" : "institute-cloak-tab-off");
        StealthStatus.FontColorOverride = status.On ? StealthGood : StealthSoft;
        StealthLeft.Text = Loc.GetString("institute-cloak-tab-left", ("minutes", status.SecondsLeft / 60), ("seconds", status.SecondsLeft % 60));
        StealthLeft.FontColorOverride = status.SecondsLeft < LowSeconds ? StealthLow : Color.White;
        StealthBar.Value = status.Charge ?? 0f;
        StealthCell.Text = status.Charge is { } charge
            ? Loc.GetString("institute-cloak-tab-cell", ("percent", (int) (charge * 100)))
            : Loc.GetString("institute-cloak-tab-no-cell");
        StealthJammer.Visible = status.Jamming;
    }
}
