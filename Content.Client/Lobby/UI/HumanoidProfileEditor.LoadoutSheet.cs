using Content.Shared._ReclamationProject.TriesteCompany;
// #Cythisiax Added - The Loadout tab is the loadout sheet now. A dropdown on top lists the roles this
// character has turned on in the Jobs tab, picking one shows that role's sheet with its faction gear and
// point purchases. Both types of choice are saved on the same character profile.

using System.Linq;
using Content.Client._Misfits.LoadoutKit;
using Content.Client.Stylesheets;
using Content.Shared._Misfits.LoadoutKit;
using Content.Shared._Misfits.Supporter;
using Content.Shared.Clothing.Loadouts.Prototypes;
using Content.Shared.Clothing.Loadouts.Systems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Lobby.UI
{
    public sealed partial class HumanoidProfileEditor
    {
        private OptionButton? _sheetRoleButton;
        private BoxContainer? _sheetHost;
        private LoadoutSheet? _sheet;
        private readonly List<string> _sheetRoles = new();
        private string? _sheetRole;
        private Button? _sheetSaveState;

        // a role asked for from outside, listed even when it's not turned on in the Jobs tab
        private string? _sheetForcedRole;

        private void SetupLoadoutSheet()
        {
            var roleButton = new OptionButton { MinWidth = 260 };
            _sheetRoleButton = roleButton;
            roleButton.OnItemSelected += args =>
            {
                roleButton.SelectId(args.Id);
                if (args.Id < 0 || args.Id >= _sheetRoles.Count)
                    return;

                _sheetRole = _sheetRoles[args.Id];
                BuildLoadoutSheet();
            };

            _sheetHost = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                VerticalExpand = true,
                HorizontalExpand = true,
            };

            LoadoutsTab.AddChild(new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                SeparationOverride = 8,
                Margin = new Thickness(0f, 0f, 0f, 8f),
                Children =
                {
                    new Label { Text = Loc.GetString("loadout-sheet-role") },
                    roleButton,
                    BuildSheetSaveState(),
                },
            });
            LoadoutsTab.AddChild(_sheetHost);

            // rebuilt every time the tab is opened so job and stat changes made in other tabs show up
            // the sheet has its own character, so the big preview on the right hides while this tab is open
            LoadoutsTab.OnVisibilityChanged += tab =>
            {
                if (SpriteView.Parent is { } preview)
                    preview.Visible = !tab.Visible;

                if (tab.Visible)
                    RefreshLoadoutSheet();
            };


        }

        private Button BuildSheetSaveState()
        {
            _sheetSaveState = new Button { MinWidth = 150 };
            _sheetSaveState.OnPressed += _ =>
            {
                if (Profile == null || _sheetRole == null || SheetRoleSaved())
                    return;

                if (!Profile.HasRoleLoadout(_sheetRole))
                {
                    var picks = _sheet?.LoadoutPicks() ?? Profile.RoleLoadouts(_sheetRole, _prototypeManager);
                    Profile = Profile.WithRoleLoadout(_sheetRole, picks, _prototypeManager);
                }

                Save?.Invoke();
                UpdateSheetSaveState();
            };
            return _sheetSaveState;
        }

        // saved means the stored character has this role set up and nothing is waiting to be saved
        private bool SheetRoleSaved()
        {
            if (_sheetRole == null || IsDirty || CharacterSlot is not { } slot
                || _preferencesManager.Preferences?.Characters.GetValueOrDefault(slot) is not HumanoidCharacterProfile stored)
                return false;

            return stored.HasRoleLoadout(_sheetRole);
        }

        private void UpdateSheetSaveState()
        {
            if (_sheetSaveState == null)
                return;

            var saved = SheetRoleSaved();
            _sheetSaveState.Text = Loc.GetString(saved ? "loadout-sheet-saved" : "loadout-sheet-not-saved");
            _sheetSaveState.StyleClasses.Remove(StyleNano.StyleClassButtonColorRed);
            _sheetSaveState.StyleClasses.Remove(StyleNano.StyleClassButtonColorGreen);
            _sheetSaveState.StyleClasses.Add(saved ? StyleNano.StyleClassButtonColorGreen : StyleNano.StyleClassButtonColorRed);
            _sheetSaveState.Visible = Profile != null && _sheetRole != null;
        }

        // Opens the Loadout tab on one role, for the join reminder's Customize
        public void OpenLoadoutFor(string job)
        {
            _sheetForcedRole = job;
            _sheetRole = job;
            CTabContainer.SelectTab(LoadoutsTab);
            RefreshLoadoutSheet();
        }

        private void ShutdownLoadoutSheet()
        {

            _sheet?.Orphan();
            _sheet = null;
        }

        // a different character or a reset throws away faction gear edits that weren't saved
        public void ResetLoadoutSheet()
        {
            // the picked role stays when it's still on the list, so saving doesn't flip to another role
            if (LoadoutsTab.Visible)
                RefreshLoadoutSheet();
        }

        private void RefreshLoadoutSheet()
        {
            if (_sheetRoleButton == null)
                return;

            _sheetRoles.Clear();
            _sheetRoleButton.Clear();

            if (Profile != null)
            {
                foreach (var (job, _) in Profile.JobPriorities
                    .Where(p => p.Value != JobPriority.Never && _prototypeManager.HasIndex<JobPrototype>(p.Key))
                    .OrderByDescending(p => p.Value))
                {
                    _sheetRoles.Add(job);
                }

                // nothing turned on yet, show the role the preview uses so the tab isn't empty
                if (_sheetRoles.Count == 0)
                    _sheetRoles.Add(_controller.GetPreferredJob(Profile).ID);

                if (_sheetForcedRole != null && !_sheetRoles.Contains(_sheetForcedRole)
                    && _prototypeManager.HasIndex<JobPrototype>(_sheetForcedRole))
                    _sheetRoles.Add(_sheetForcedRole);
            }

            _sheetRoles.RemoveAll(id => TriesteJobs.Contains(id) && !_requirements.IsJobWhitelisted(id));

            for (var i = 0; i < _sheetRoles.Count; i++)
                _sheetRoleButton.AddItem(_prototypeManager.Index<JobPrototype>(_sheetRoles[i]).LocalizedName, i);

            if (_sheetRole == null || !_sheetRoles.Contains(_sheetRole))
                _sheetRole = _sheetRoles.FirstOrDefault();

            if (_sheetRole != null)
                _sheetRoleButton.SelectId(_sheetRoles.IndexOf(_sheetRole));

            BuildLoadoutSheet();
        }

        private void BuildLoadoutSheet()
        {
            _sheet?.Orphan();
            _sheet = null;
            UpdateSheetSaveState();
            if (_sheetHost == null)
                return;

            _sheetHost.RemoveAllChildren();

            if (Profile == null || _sheetRole == null
                || !_prototypeManager.TryIndex<JobPrototype>(_sheetRole, out var job)
                || LoadoutKitPrototype.LayoutFor(_prototypeManager, job.ID) is not { } layout)
            {
                _sheetHost.AddChild(new Label { Text = Loc.GetString("loadout-sheet-no-roles") });
                return;
            }

            var kit = LoadoutKitPrototype.ForJob(_prototypeManager, job.ID);
            var role = job.ID;

            var includePersonalGear = !TriesteJobs.Contains(role);
            var personalGear = includePersonalGear
                ? Profile.RoleLoadouts(role, _prototypeManager).Where(p => p.Selected && !IsSupporterPick(p))
                : Enumerable.Empty<LoadoutPreference>();
            _sheet = new LoadoutSheet(job, Profile, layout, kit, includePersonalGear, LoadoutPointBudget,
                personalGear, Profile.RoleGear(role));
            _sheet.LoadoutChanged += SavePicks;
            _sheet.KitChanged += SavePicks;
            _sheetHost.AddChild(_sheet);

            void SavePicks()
            {
                if (Profile == null || _sheet == null)
                    return;

                Profile = Profile.WithRoleLoadout(role, _sheet.LoadoutPicks(), _prototypeManager)
                    .WithRoleGear(role, _sheet.KitPicks());
                SetDirty();
                UpdateSheetSaveState();
            }
        }

        private bool IsSupporterPick(LoadoutPreference pick)
        {
            return _prototypeManager.TryIndex<LoadoutPrototype>(pick.LoadoutName, out var proto)
                && proto.SupporterTier != SupporterTier.None;
        }
    }
}
