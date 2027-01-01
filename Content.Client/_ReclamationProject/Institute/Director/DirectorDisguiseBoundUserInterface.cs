// #Reclamation Project - the Director's disguise window (user, 2026-12-21): new random look, any name, and back to
// their own look and name, plus a "pick my look" section with a live preview: copy someone close by, or set sex, hair,
// colours, height, width, age, voice and markings yourself.
using Content.Client.UserInterface.Controls;
using System.Linq;
using System.Numerics;
using Content.Client.Humanoid;
using Content.Shared._NC.TTS;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Humanoid.Markings;
using Content.Shared._ReclamationProject.Institute.Director;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._ReclamationProject.Institute.Director;

public sealed class DirectorDisguiseBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private DefaultWindow? _window;
    private Label? _current;
    private Label? _real;
    private LineEdit? _name;
    private Button? _revert;
    private Label? _savedTitle;
    private Button? _save;
    private BoxContainer? _savedList;

    // Pick my look: everything below edits this, and the preview shows it. Nothing changes until "Use this look".
    private HumanoidCharacterProfile? _look;
    private EntityUid _dummy;
    private SpriteView? _preview;
    private BoxContainer? _lookBox;
    private OptionButton? _people;
    private Label? _nobody;
    private LineEdit? _lookName;
    private OptionButton? _sex;
    private OptionButton? _gender;
    private OptionButton? _hair;
    private OptionButton? _facial;
    private OptionButton? _voice;
    private OptionButton? _accent;
    private Slider? _age;
    private Slider? _height;
    private Slider? _width;
    private Label? _ageLabel;
    private Label? _heightLabel;
    private Label? _widthLabel;
    private ColorSelectorSliders? _hairColor;
    private ColorSelectorSliders? _skinColor;
    private ColorSelectorSliders? _eyeColor;
    private MarkingPicker? _markings;
    private bool _filling;
    private List<DirectorDisguisePerson> _nearby = new();
    private static readonly Sex[] Sexes = { Sex.Male, Sex.Female };
    private static readonly Gender[] Genders = { Gender.Male, Gender.Female, Gender.Epicene, Gender.Neuter };
    private readonly List<string> _hairIds = new();
    private readonly List<string> _facialIds = new();
    private readonly List<string> _voiceIds = new();
    private readonly List<DirectorDisguiseChoice> _accents = new();
    private readonly List<DirectorDisguiseChoice> _barks = new();
    private OptionButton? _bark;
    private string? _barkId;
    private bool _pickedBark;
    private string? _accentId;
    /// <summary>They chose an accent in the box themselves, so stop following what they are wearing.</summary>
    private bool _picked;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("director-disguise-title");
        _window.MinSize = new Vector2(420, 260);
        _window.SetSize = new Vector2(520, 430);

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

        // Any accent they like, on its own button: no need to redo the whole look (user, 2026-12-28).
        var accentRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        accentRow.AddChild(new Label { Text = Loc.GetString("director-disguise-accent") });
        _accent = new OptionButton { HorizontalExpand = true };
        _accent.OnItemSelected += args =>
        {
            _accent.SelectId(args.Id);
            if (args.Id < 0 || args.Id >= _accents.Count)
                return;
            _accentId = _accents[args.Id].Id;
            _picked = true;
        };
        accentRow.AddChild(_accent);
        var putOn = new Button { Text = Loc.GetString("director-disguise-accent-apply") };
        putOn.OnPressed += _ => SendMessage(new DirectorDisguiseAccentMessage(_accentId));
        accentRow.AddChild(putOn);
        box.AddChild(accentRow);

        // The Institute's own voices live here too, not in character setup (user, 2026-12-28).
        var barkRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        barkRow.AddChild(new Label { Text = Loc.GetString("director-disguise-bark") });
        _bark = new OptionButton { HorizontalExpand = true };
        _bark.OnItemSelected += args =>
        {
            _bark.SelectId(args.Id);
            if (args.Id < 0 || args.Id >= _barks.Count)
                return;
            _barkId = _barks[args.Id].Id;
            _pickedBark = true;
        };
        barkRow.AddChild(_bark);
        var putOnBark = new Button { Text = Loc.GetString("director-disguise-bark-apply") };
        putOnBark.OnPressed += _ => SendMessage(new DirectorDisguiseBarkMessage(_barkId));
        barkRow.AddChild(putOnBark);
        box.AddChild(barkRow);

        var hint = new RichTextLabel();
        hint.SetMessage(Loc.GetString("director-disguise-hint"));
        box.AddChild(hint);

        // Saved identities: kept between rounds.
        _savedTitle = new Label();
        box.AddChild(_savedTitle);
        _save = new Button { Text = Loc.GetString("director-disguise-save") };
        _save.OnPressed += _ => SendMessage(new DirectorDisguiseSaveMessage());
        box.AddChild(_save);
        _savedList = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2 };
        box.AddChild(_savedList);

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
                SendMessage(new DirectorDisguiseRefreshMessage());
                FillLook();
                _window.SetSize = new Vector2(Math.Max(_window.Size.X, 680), 760);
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

    private IPrototypeManager Proto => IoCManager.Resolve<IPrototypeManager>();

    private OptionButton Options(Action<int> picked)
    {
        var button = new OptionButton();
        button.OnItemSelected += args =>
        {
            button.SelectId(args.Id);
            if (!_filling)
                picked(args.Id);
        };
        return button;
    }

    private Slider AddSlider(BoxContainer box, string label, out Label value, Action<float> changed)
    {
        var slider = new Slider { HorizontalExpand = true };
        slider.OnValueChanged += _ =>
        {
            if (!_filling)
                changed(slider.Value);
        };
        var row = Row(Loc.GetString(label), slider);
        value = new Label { MinWidth = 45 };
        row.AddChild(value);
        box.AddChild(row);
        return slider;
    }

    private ColorSelectorSliders AddColor(BoxContainer box, string label, Func<HumanoidCharacterAppearance, Color, HumanoidCharacterAppearance> set)
    {
        box.AddChild(new Label { Text = Loc.GetString(label) });
        var sliders = new ColorSelectorSliders();
        sliders.OnColorChanged += color =>
        {
            if (!_filling && _look != null)
                Change(_look.WithCharacterAppearance(set(_look.Appearance, color)));
        };
        box.AddChild(sliders);
        return sliders;
    }

    private void BuildLook(BoxContainer look)
    {
        // Copy someone close by.
        _people = Options(_ => { });
        var peopleRow = Row(Loc.GetString("director-disguise-copy"), _people);
        var copy = new Button { Text = Loc.GetString("director-disguise-copy-button") };
        copy.OnPressed += _ => CopyPerson();
        peopleRow.AddChild(copy);
        var refresh = new Button { Text = Loc.GetString("director-killswitch-refresh") };
        refresh.OnPressed += _ => SendMessage(new DirectorDisguiseRefreshMessage());
        peopleRow.AddChild(refresh);
        look.AddChild(peopleRow);
        _nobody = new Label { Text = Loc.GetString("director-disguise-copy-nobody"), FontColorOverride = Color.FromHex("#6f8796") };
        look.AddChild(_nobody);

        // Preview on the left, options on the right.
        var split = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 8 };
        var left = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        left.AddChild(new Label { Text = Loc.GetString("director-disguise-preview"), HorizontalAlignment = Control.HAlignment.Center });
        _preview = new SpriteView { Scale = new Vector2(5, 5), MinSize = new Vector2(170, 200), OverrideDirection = Direction.South };
        left.AddChild(_preview);
        var turn = new Button { Text = Loc.GetString("director-disguise-turn") };
        turn.OnPressed += _ => _preview.OverrideDirection = (Direction) (((int) (_preview.OverrideDirection ?? Direction.South) + 2) % 8);
        left.AddChild(turn);
        split.AddChild(left);

        var right = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, HorizontalExpand = true };
        _lookName = new LineEdit { PlaceHolder = Loc.GetString("director-disguise-look-name") };
        right.AddChild(Row(Loc.GetString("director-disguise-name"), _lookName));

        _sex = Options(id =>
        {
            if (_look == null)
                return;
            _look = _look.WithSex(Sexes[id]);
            _look = _look.WithCharacterAppearance(HumanoidCharacterAppearance.EnsureValid(_look.Appearance, _look.Species, _look.Sex));
            FillControls();
        });
        right.AddChild(Row(Loc.GetString("director-disguise-sex"), _sex));
        _gender = Options(id => Change(_look?.WithGender(Genders[id])));
        right.AddChild(Row(Loc.GetString("director-disguise-gender"), _gender));
        _hair = Options(id => Change(_look?.WithCharacterAppearance(_look.Appearance.WithHairStyleName(_hairIds[id]))));
        right.AddChild(Row(Loc.GetString("director-disguise-hair"), _hair));
        _facial = Options(id => Change(_look?.WithCharacterAppearance(_look.Appearance.WithFacialHairStyleName(_facialIds[id]))));
        right.AddChild(Row(Loc.GetString("director-disguise-facial-hair"), _facial));
        _voice = Options(id => Change(_look?.WithVoice(_voiceIds[id])));
        right.AddChild(Row(Loc.GetString("director-disguise-voice"), _voice));
        _age = AddSlider(right, "director-disguise-age", out _ageLabel, v => Change(_look?.WithAge((int) MathF.Round(v))));
        _height = AddSlider(right, "director-disguise-height", out _heightLabel, v => Change(_look?.WithHeight(v)));
        _width = AddSlider(right, "director-disguise-width", out _widthLabel, v => Change(_look?.WithWidth(v)));
        split.AddChild(right);
        look.AddChild(split);

        var apply = new Button { Text = Loc.GetString("director-disguise-apply-look") };
        apply.OnPressed += _ => SendLook();
        look.AddChild(apply);

        _hairColor = AddColor(look, "director-disguise-hair-color", (a, color) => a.WithHairColor(color).WithFacialHairColor(color));
        _skinColor = AddColor(look, "director-disguise-skin-color", (a, color) => a.WithSkinColor(color));
        _eyeColor = AddColor(look, "director-disguise-eye-color", (a, color) => a.WithEyeColor(color));

        look.AddChild(new Label { Text = Loc.GetString("director-disguise-markings") });
        _markings = new MarkingPicker { IgnoreCategories = "Hair,FacialHair" };
        void Marked(MarkingSet set)
        {
            if (!_filling && _look != null)
                Change(_look.WithCharacterAppearance(_look.Appearance.WithMarkings(set.GetForwardEnumerator().ToList())));
        }
        _markings.OnMarkingAdded += Marked;
        _markings.OnMarkingRemoved += Marked;
        _markings.OnMarkingColorChange += Marked;
        _markings.OnMarkingRankChange += Marked;
        look.AddChild(_markings);
    }

    private void Change(HumanoidCharacterProfile? look)
    {
        if (look == null)
            return;
        _look = look;
        UpdatePreview();
    }

    /// <summary>The look as the server will really use it (skin tone and markings fixed up), on a doll.</summary>
    private void UpdatePreview()
    {
        if (_look == null || _preview == null)
            return;

        if (!EntMan.EntityExists(_dummy))
        {
            _dummy = EntMan.SpawnEntity(Proto.Index<SpeciesPrototype>(_look.Species).DollPrototype, MapCoordinates.Nullspace);
            _preview.SetEntity(_dummy);
        }
        EntMan.System<SharedHumanoidAppearanceSystem>().LoadProfile(_dummy, _look.WithCharacterAppearance(
            HumanoidCharacterAppearance.EnsureValid(_look.Appearance, _look.Species, _look.Sex)));

        if (_ageLabel != null)
            _ageLabel.Text = _look.Age.ToString();
        if (_heightLabel != null)
            _heightLabel.Text = $"{_look.Height * 100:F0}%";
        if (_widthLabel != null)
            _widthLabel.Text = $"{_look.Width * 100:F0}%";
        if (_markings != null)
        {
            _markings.CurrentSkinColor = _look.Appearance.SkinColor;
            _markings.CurrentEyeColor = _look.Appearance.EyeColor;
        }
    }

    /// <summary>Start the pickers from how they look right now.</summary>
    private void FillLook()
    {
        if (!EntMan.TryGetComponent<HumanoidAppearanceComponent>(Owner, out var humanoid))
            return;
        _look = DirectorDisguiseLook.From(humanoid, humanoid.Species, string.Empty);
        if (_lookName != null)
            _lookName.Text = string.Empty;
        FillControls();
    }

    /// <summary>Fill the pickers and the name with someone else's look. It's only used after "Use this look".</summary>
    private void CopyPerson()
    {
        if (_people == null || _people.SelectedId < 0 || _people.SelectedId >= _nearby.Count ||
            !EntMan.TryGetComponent<HumanoidAppearanceComponent>(Owner, out var own))
            return;
        var person = _nearby[_people.SelectedId];
        if (!EntMan.TryGetEntity(person.Entity, out var target) || !EntMan.TryGetComponent<HumanoidAppearanceComponent>(target, out var other))
            return;
        _look = DirectorDisguiseLook.From(other, own.Species, person.Name);
        if (_lookName != null && person.NameKnown)
            _lookName.Text = person.Name;
        FillControls();
    }

    private void FillControls()
    {
        if (_look == null || _sex == null || _gender == null || _hair == null || _facial == null || _voice == null ||
            _age == null || _height == null || _width == null)
            return;

        _filling = true;
        var species = Proto.Index<SpeciesPrototype>(_look.Species);
        _look = _look.WithAge(Math.Clamp(_look.Age, species.MinAge, species.MaxAge))
            .WithHeight(Math.Clamp(_look.Height, species.MinHeight, species.MaxHeight))
            .WithWidth(Math.Clamp(_look.Width, species.MinWidth, species.MaxWidth));

        _sex.Clear();
        for (var i = 0; i < Sexes.Length; i++)
            _sex.AddItem(Loc.GetString($"humanoid-profile-editor-sex-{Sexes[i].ToString().ToLowerInvariant()}-text"), i);
        _sex.SelectId(Math.Max(0, Array.IndexOf(Sexes, _look.Sex)));
        _gender.Clear();
        for (var i = 0; i < Genders.Length; i++)
            _gender.AddItem(Loc.GetString($"humanoid-profile-editor-pronouns-{Genders[i].ToString().ToLowerInvariant()}-text"), i);
        _gender.SelectId(Math.Max(0, Array.IndexOf(Genders, _look.Gender)));

        FillStyles(_hair, _hairIds, MarkingCategories.Hair, HairStyles.DefaultHairStyle, _look.Appearance.HairStyleId);
        FillStyles(_facial, _facialIds, MarkingCategories.FacialHair, HairStyles.DefaultFacialHairStyle, _look.Appearance.FacialHairStyleId);

        _voice.Clear();
        _voiceIds.Clear();
        foreach (var voice in Proto.EnumeratePrototypes<TTSVoicePrototype>()
                     .Where(v => HumanoidCharacterProfile.CanHaveVoice(v, _look.Sex) && (v.RoundStart || v.ID == _look.Voice))
                     .OrderBy(v => Loc.GetString(v.Name)))
        {
            _voice.AddItem(Loc.GetString(voice.Name), _voiceIds.Count);
            _voiceIds.Add(voice.ID);
        }
        if (_voiceIds.Count > 0)
        {
            var index = Math.Max(0, _voiceIds.IndexOf(_look.Voice));
            _voice.SelectId(index);
            _look = _look.WithVoice(_voiceIds[index]);
        }

        SetSlider(_age, species.MinAge, species.MaxAge, _look.Age);
        SetSlider(_height, species.MinHeight, species.MaxHeight, _look.Height);
        SetSlider(_width, species.MinWidth, species.MaxWidth, _look.Width);

        if (_hairColor != null)
            _hairColor.Color = _look.Appearance.HairColor;
        if (_skinColor != null)
            _skinColor.Color = _look.Appearance.SkinColor;
        if (_eyeColor != null)
            _eyeColor.Color = _look.Appearance.EyeColor;
        _markings?.SetData(_look.Appearance.Markings, _look.Species, _look.Sex, _look.Appearance.SkinColor, _look.Appearance.EyeColor);
        _filling = false;
        UpdatePreview();
    }

    private static void SetSlider(Slider slider, float min, float max, float value)
    {
        slider.MinValue = min;
        slider.MaxValue = max;
        slider.Value = value;
    }

    /// <summary>Hair and facial hair styles this race and sex can have.</summary>
    private void FillStyles(OptionButton button, List<string> ids, MarkingCategories category, string none, string current)
    {
        button.Clear();
        ids.Clear();
        button.AddItem(Loc.GetString("director-disguise-none"), 0);
        ids.Add(none);
        foreach (var (id, _) in IoCManager.Resolve<MarkingManager>().MarkingsByCategoryAndSpeciesAndSex(category, _look!.Species, _look.Sex)
                     .OrderBy(m => Loc.GetString($"marking-{m.Key}")))
        {
            if (id == none)
                continue;
            button.AddItem(Loc.GetString($"marking-{id}"), ids.Count);
            ids.Add(id);
        }
        button.SelectId(Math.Max(0, ids.IndexOf(current)));
    }

    private void SendLook()
    {
        if (_look == null)
            return;
        var a = _look.Appearance;
        var name = _lookName?.Text.Trim() ?? string.Empty;
        if (name.Length > HumanoidCharacterProfile.MaxNameLength)
            name = name[..HumanoidCharacterProfile.MaxNameLength];
        SendMessage(new DirectorDisguiseLookMessage(_look.Sex, a.HairStyleId, a.HairColor, a.FacialHairStyleId, a.SkinColor, a.EyeColor)
        {
            FacialHairColor = a.FacialHairColor,
            Markings = a.Markings,
            Gender = _look.Gender,
            Age = _look.Age,
            Height = _look.Height,
            Width = _look.Width,
            Voice = _look.Voice,
            BarkVoice = _look.BarkVoice,
            Name = name,
        });
    }

    private void FillPeople(List<DirectorDisguisePerson> people)
    {
        if (_people == null)
            return;
        var keep = _people.SelectedId >= 0 && _people.SelectedId < _nearby.Count ? _nearby[_people.SelectedId].Entity : (NetEntity?) null;
        _nearby = people;
        _people.Clear();
        for (var i = 0; i < people.Count; i++)
            _people.AddItem(people[i].Name, i);
        if (people.Count > 0)
            _people.SelectId(Math.Max(0, people.FindIndex(p => p.Entity == keep)));
        if (_nobody != null)
            _nobody.Visible = people.Count == 0;
    }

    /// <summary>The accents the server offers, with the one they have on picked out (user, 2026-12-28).</summary>
    private void FillAccents(DirectorDisguiseBoundUiState s)
    {
        if (_accent == null)
            return;

        if (!_accents.Select(a => a.Id).SequenceEqual(s.Accents.Select(a => a.Id)))
        {
            _accent.Clear();
            _accents.Clear();
            foreach (var accent in s.Accents)
            {
                _accent.AddItem(accent.Name, _accents.Count);
                _accents.Add(accent);
            }
        }

        if (_accents.Count == 0)
            return;

        // Follow what they are wearing until they pick something themselves.
        _accentId ??= s.Accent ?? _accents[0].Id;
        if (s.Accent is { } worn && worn != _accentId && !_picked)
            _accentId = worn;
        var index = _accents.FindIndex(a => a.Id == _accentId);
        _accent.SelectId(Math.Max(0, index));
    }

    /// <summary>The Institute voices the server offers, with the one they speak with picked out (user, 2026-12-28).</summary>
    private void FillBarks(DirectorDisguiseBoundUiState s)
    {
        if (_bark == null)
            return;

        if (!_barks.Select(b => b.Id).SequenceEqual(s.Barks.Select(b => b.Id)))
        {
            _bark.Clear();
            _barks.Clear();
            foreach (var bark in s.Barks)
            {
                _bark.AddItem(bark.Name, _barks.Count);
                _barks.Add(bark);
            }
        }

        if (_barks.Count == 0)
            return;

        _barkId ??= s.Bark ?? _barks[0].Id;
        if (!_pickedBark)
            _barkId = s.Bark ?? _barks[0].Id;
        var index = _barks.FindIndex(b => b.Id == _barkId);
        _bark.SelectId(Math.Max(0, index));
    }

    private void FillSaved(DirectorDisguiseBoundUiState s)
    {
        if (_savedTitle == null || _save == null || _savedList == null)
            return;

        _savedTitle.Text = Loc.GetString("director-disguise-saved", ("count", s.Saved.Count), ("max", s.MaxSaved));
        _save.Disabled = !s.Disguised;
        _save.ToolTip = s.Disguised ? null : Loc.GetString("director-disguise-save-own");
        _savedList.RemoveAllChildren();
        foreach (var name in s.Saved)
        {
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
            row.AddChild(new Label { Text = name, HorizontalExpand = true, ClipText = true });
            var use = new Button { Text = Loc.GetString("director-disguise-saved-use") };
            use.OnPressed += _ => SendMessage(new DirectorDisguiseUseSavedMessage(name));
            row.AddChild(use);
            // Asks once before it's gone for good.
            var delete = new ConfirmButton
            {
                Text = Loc.GetString("director-disguise-saved-delete"),
                ConfirmationText = Loc.GetString("director-disguise-saved-delete-sure"),
            };
            delete.OnPressed += _ => SendMessage(new DirectorDisguiseDeleteSavedMessage(name));
            row.AddChild(delete);
            _savedList.AddChild(row);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (EntMan.EntityExists(_dummy))
            EntMan.DeleteEntity(_dummy);
        _dummy = EntityUid.Invalid;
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

        FillPeople(s.People);
        FillSaved(s);
        FillAccents(s);
        FillBarks(s);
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
