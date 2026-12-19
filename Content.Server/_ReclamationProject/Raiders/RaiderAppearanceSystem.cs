using System.Linq;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ReclamationProject.Raiders;

[RegisterComponent]
public sealed partial class RaiderAppearanceComponent : Component
{
}

public sealed class RaiderAppearanceSystem : EntitySystem
{
    [Dependency] private readonly MarkingManager _markings = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    private readonly Dictionary<(string Species, Sex Sex), string[]> _styles = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RaiderAppearanceComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(_ => _styles.Clear());
    }

    private void OnMapInit(EntityUid uid, RaiderAppearanceComponent component, MapInitEvent args)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) ||
            humanoid.LastProfileLoaded is not { } profile)
            return;

        var sex = _random.Next(2) == 0 ? Sex.Female : Sex.Male;
        var key = (profile.Species, sex);
        if (!_styles.TryGetValue(key, out var styles))
        {
            styles = _markings.MarkingsByCategoryAndSpeciesAndSex(MarkingCategories.Hair, profile.Species, sex)
                .Keys.Where(id => id != HairStyles.DefaultHairStyle).ToArray();
            _styles.Add(key, styles);
        }

        var appearance = profile.Appearance;
        if (styles.Length > 0)
            appearance = appearance.WithHairStyleName(styles[_random.Next(styles.Length)]);

        _appearance.LoadProfile(uid, profile.WithSex(sex)
            .WithGender(sex == Sex.Female ? Gender.Female : Gender.Male)
            .WithCharacterAppearance(appearance), humanoid);
    }
}
