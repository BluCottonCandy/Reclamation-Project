// #Reclamation Project - the Director's disguise window (user, 2026-12-21): new random look, any name, and back to
// their own look and name, plus a "pick my look" section (sex, hair, facial hair, hair/skin/eye colour).
using System.Linq;
using System.Numerics;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._ReclamationProject.Institute.Director;

public sealed class DirectorDisguiseBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private DefaultWindow? _window;
    private Label? _current;
    private Label? _real;
    private LineEdit? _name;
    private Button? _revert;

    // Pick my look
    private BoxContainer? _lookBox;
    private OptionButton? _sex;
    private OptionButton? _hair;
    private OptionButton? _facial;
    private ColorSelectorSliders? _hairColor;
    private ColorSelectorSliders? _skinColor;
    private ColorSelectorSliders? _eyeColor;
    private readonly List<Sex> _sexes = new();
    private readonly List<string> _hairIds = new();
    private readonly List<string> _facialIds = new();

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("director-disguise-title");
        _window.MinSize = new Vector2(420, 260);
        _window.SetSize = new Vector2(520, 330);

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, Margin = new Thickness(6) };
        _current = new Label { FontColorOverride = Color.FromHex("#9fb8c8") };
        box.AddChild(_current);
        _real = new Label { FontColorOverride = Color.FromHex("#6f8796") };
        box.AddChild(_real);

        var random = new Button { Text = Loc.GetString("director-disguise-random") };
        random.OnPressed += _ => SendMessage(new DirectorDisguiseRandomMessage());
        box.AddChild(random);

        var nameRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        _name = new LineEdit { HorizontalExpand = true, PlaceHolder = Loc.GetString("director-disguise-name-placeholder") };
        _name.OnTextEntered += _ => SendName();
        nameRow.AddChild(_name);
        var setName = new Button { Text = Loc.GetString("director-disguise-set-name") };
        setName.OnPressed += _ => SendName();
        nameRow.AddChild(setName);
        box.AddChild(nameRow);

        _revert = new Button { Text = Loc.GetString("director-disguise-revert") };
        _revert.OnPressed += _ => SendMessage(new DirectorDisguiseRevertMessage());
        box.AddChild(_revert);

        var hint = new RichTextLabel();
        hint.SetMessage(Loc.GetString("director-disguise-hint"));
        box.AddChild(hint);

        // Pick my look: hidden until opened so the window stays small.
        var toggle = new Button { Text = Loc.GetString("director-disguise-pick-look"), ToggleMode = true };
        box.AddChild(toggle);
        _lookBox = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, Visible = false };
        toggle.OnToggled += args =>
        {
            if (_lookBox == null || _window == null)
                return;
            _lookBox.Visible = args.Pressed;
            if (args.Pressed)
            {
                FillLook();
                _window.SetSize = new Vector2(Math.Max(_window.Size.X, 520), 720);
            }
        };
        BuildLook(_lookBox);
        box.AddChild(_lookBox);

        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        scroll.AddChild(box);
        _window.Contents.AddChild(scroll);
    }

    private static BoxContainer Row(string label, Control control)
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        row.AddChild(new Label { Text = label, MinWidth = 110 });
        control.HorizontalExpand = true;
        row.AddChild(control);
        return row;
    }

    private void BuildLook(BoxContainer look)
    {
        _sex = new OptionButton();
        _sex.OnItemSelected += args =>
        {
            _sex.SelectId(args.Id);
            FillStyles();
        };
        look.AddChild(Row(Loc.GetString("director-disguise-sex"), _sex));

        _hair = new OptionButton();
        _hair.OnItemSelected += args => _hair.SelectId(args.Id);
        look.AddChild(Row(Loc.GetString("director-disguise-hair"), _hair));

        _facial = new OptionButton();
        _facial.OnItemSelected += args => _facial.SelectId(args.Id);
        look.AddChild(Row(Loc.GetString("director-disguise-facial-hair"), _facial));

        look.AddChild(new Label { Text = Loc.GetString("director-disguise-hair-color") });
        _hairColor = new ColorSelectorSliders();
        look.AddChild(_hairColor);
        look.AddChild(new Label { Text = Loc.GetString("director-disguise-skin-color") });
        _skinColor = new ColorSelectorSliders();
        look.AddChild(_skinColor);
        look.AddChild(new Label { Text = Loc.GetString("director-disguise-eye-color") });
        _eyeColor = new ColorSelectorSliders();
        look.AddChild(_eyeColor);

        var apply = new Button { Text = Loc.GetString("director-disguise-apply-look") };
        apply.OnPressed += _ => SendLook();
        look.AddChild(apply);
    }

    /// <summary>Start the pickers from how they look right now.</summary>
    private void FillLook()
    {
        if (_sex == null || !EntMan.TryGetComponent<HumanoidAppearanceComponent>(Owner, out var humanoid))
            return;

        _sex.Clear();
        _sexes.Clear();
        foreach (var sex in new[] { Sex.Male, Sex.Female })
        {
            _sex.AddItem(Loc.GetString($"humanoid-profile-editor-sex-{sex.ToString().ToLowerInvariant()}-text"), _sexes.Count);
            _sexes.Add(sex);
        }
        _sex.SelectId(Math.Max(0, _sexes.IndexOf(humanoid.Sex)));

        FillStyles();
        var hair = humanoid.MarkingSet.Markings.TryGetValue(MarkingCategories.Hair, out var hairs) && hairs.Count > 0 ? hairs[0] : null;
        var facial = humanoid.MarkingSet.Markings.TryGetValue(MarkingCategories.FacialHair, out var facials) && facials.Count > 0 ? facials[0] : null;
        if (hair != null && _hairIds.IndexOf(hair.MarkingId) is var h and >= 0)
            _hair?.SelectId(h);
        if (facial != null && _facialIds.IndexOf(facial.MarkingId) is var f and >= 0)
            _facial?.SelectId(f);

        if (_hairColor != null)
            _hairColor.Color = hair?.MarkingColors.FirstOrDefault() ?? Color.Black;
        if (_skinColor != null)
            _skinColor.Color = humanoid.SkinColor;
        if (_eyeColor != null)
            _eyeColor.Color = humanoid.EyeColor;
    }

    /// <summary>Hair and facial hair styles this race and sex can have.</summary>
    private void FillStyles()
    {
        if (_sex == null || _hair == null || _facial == null ||
            !EntMan.TryGetComponent<HumanoidAppearanceComponent>(Owner, out var humanoid))
            return;

        var sex = _sexes.Count > _sex.SelectedId && _sex.SelectedId >= 0 ? _sexes[_sex.SelectedId] : humanoid.Sex;
        var markings = IoCManager.Resolve<MarkingManager>();

        void Fill(OptionButton button, List<string> ids, MarkingCategories category, string none)
        {
            var keep = button.SelectedId >= 0 && button.SelectedId < ids.Count ? ids[button.SelectedId] : null;
            button.Clear();
            ids.Clear();
            button.AddItem(Loc.GetString("director-disguise-none"), 0);
            ids.Add(none);
            foreach (var (id, _) in markings.MarkingsByCategoryAndSpeciesAndSex(category, humanoid.Species, sex)
                         .OrderBy(m => Loc.GetString($"marking-{m.Key}")))
            {
                if (id == none)
                    continue;
                button.AddItem(Loc.GetString($"marking-{id}"), ids.Count);
                ids.Add(id);
            }
            button.SelectId(keep != null && ids.IndexOf(keep) is var i and >= 0 ? i : 0);
        }

        Fill(_hair, _hairIds, MarkingCategories.Hair, HairStyles.DefaultHairStyle);
        Fill(_facial, _facialIds, MarkingCategories.FacialHair, HairStyles.DefaultFacialHairStyle);
    }

    private void SendLook()
    {
        if (_sex == null || _hair == null || _facial == null || _hairColor == null || _skinColor == null || _eyeColor == null)
            return;
        if (_sex.SelectedId < 0 || _sex.SelectedId >= _sexes.Count)
            return;

        var hair = _hair.SelectedId >= 0 && _hair.SelectedId < _hairIds.Count ? _hairIds[_hair.SelectedId] : HairStyles.DefaultHairStyle;
        var facial = _facial.SelectedId >= 0 && _facial.SelectedId < _facialIds.Count ? _facialIds[_facial.SelectedId] : HairStyles.DefaultFacialHairStyle;
        SendMessage(new DirectorDisguiseLookMessage(_sexes[_sex.SelectedId], hair, _hairColor.Color, facial,
            _skinColor.Color, _eyeColor.Color));
    }

    private void SendName()
    {
        if (_name == null)
            return;
        var name = _name.Text.Trim();
        if (name.Length == 0)
            return;
        if (name.Length > HumanoidCharacterProfile.MaxNameLength)
            name = name[..HumanoidCharacterProfile.MaxNameLength];
        SendMessage(new DirectorDisguiseNameMessage(name));
        _name.Text = string.Empty;
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not DirectorDisguiseBoundUiState s)
            return;

        if (_current != null)
            _current.Text = Loc.GetString("director-disguise-current", ("name", s.CurrentName));
        if (_real != null)
            _real.Text = s.OriginalName is { } real && s.Disguised
                ? Loc.GetString("director-disguise-real", ("name", real))
                : Loc.GetString("director-disguise-real-unchanged");
        if (_revert != null)
            _revert.Disabled = s.OriginalName == null || !s.Disguised && s.CurrentName == s.OriginalName;
    }
}
