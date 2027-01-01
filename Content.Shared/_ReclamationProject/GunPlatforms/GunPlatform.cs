// #Reclamation Project - gun platforms: one receiver that other guns are built from.
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Content.Shared.Damage;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;

namespace Content.Shared._ReclamationProject.GunPlatforms;

/// <summary>Where a ballistic part goes on a receiver.</summary>
[Serializable, NetSerializable]
public enum BallisticPartSlot : byte
{
    Barrel,
    Action,
    Stock,
    Feed,
    Furniture,
    Optic,
    Chamber,
}

/// <summary>What a ballistic part changes. All values are multipliers; 1 changes nothing.</summary>
[Serializable, NetSerializable]
public enum BallisticStat : byte
{
    Damage,
    FireRate,
    Spread,
    Recoil,
    Capacity,
    Range,
    Reload,
}

/// <summary>How well the part was fitted. Only ever softens the part's bad side.</summary>
[Serializable, NetSerializable]
public enum FitGrade : byte
{
    Rough,
    Fitted,
    Tuned,
}

/// <summary>A part that can be fitted to a receiver.</summary>
[Prototype]
public sealed partial class BallisticPartPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public LocId Name;

    [DataField(required: true)]
    public BallisticPartSlot Slot;

    /// <summary>Which platforms will take it, by platform id.</summary>
    [DataField(required: true)]
    public HashSet<string> Platforms = new();

    [DataField(required: true)]
    public Dictionary<BallisticStat, float> Stats = new();

    /// <summary>What it does beyond the numbers, shown on the gun and at the bench.</summary>
    [DataField]
    public LocId? EffectText;

    /// <summary>Its bad side in words. Fitting it well softens this.</summary>
    [DataField]
    public LocId? CatchText;

    /// <summary>How long it takes to fit, in seconds, before skill.</summary>
    [DataField]
    public float FitTime = 6f;

    /// <summary>
    ///     A part that is pinned, pressed or headspaced into the gun. It needs a bench, a press
    ///     and a gauge, so nobody fits one of these by hand out in the open.
    /// </summary>
    [DataField]
    public bool BenchOnly;

    /// <summary>Replaces the magazine the gun takes, when the part is a feed.</summary>
    [DataField]
    public EntProtoId? Magazine;

    /// <summary>Extra tag the gun's magazine slot will accept while this feed is fitted.</summary>
    [DataField]
    public string? MagazineTag;

    /// <summary>
    ///     The round this barrel or chamber is cut for, by tag. Empty means the gun's own round.
    ///     A barrel and a chamber cut for different rounds will not fire.
    /// </summary>
    [DataField]
    public string? Cartridge;

    /// <summary>
    ///     What this chamber makes of each round's own damage. The rounds are the server's, so other guns
    ///     that fire them keep theirs. It is what the gun is, not something the part adds, so it is not listed on it.
    /// </summary>
    [DataField]
    public float RoundDamage = 1f;

    /// <summary>With a chamber cut for another round, the only magazines that still fit.</summary>
    [DataField]
    public List<string> Magazines = new();

    /// <summary>The only fire modes left while this is fitted.</summary>
    [DataField]
    public SelectiveFire? FireModes;

    /// <summary>What the gun sounds like while this is fitted.</summary>
    [DataField]
    public SoundSpecifier? Gunshot;

    /// <summary>
    ///     What it looks like on the gun, laid over the gun's own picture: "rail" is "cover-rail". A gun with another shape
    ///     has its own, "cover-rail-rpd". Not used when the gun already has a whole picture for this part.
    /// </summary>
    [DataField]
    public string? Picture;

    /// <summary>Glass to look through: the gun can zoom while this is on it.</summary>
    [DataField]
    public bool Scoped;

    [DataField(required: true)]
    public EntProtoId Item;
}

/// <summary>Sits on the loose part item.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class BallisticPartComponent : Component
{
    [DataField(required: true)]
    public ProtoId<BallisticPartPrototype> Part;

    /// <summary>Made to a higher standard, so its catch is almost gone.</summary>
    [DataField]
    public bool Match;
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class FittedBallisticPart
{
    [DataField(required: true)]
    public ProtoId<BallisticPartPrototype> Part;

    [DataField]
    public bool Match;

    [DataField]
    public FitGrade Grade = FitGrade.Fitted;
}

/// <summary>One look the receiver can wear, picked by what is fitted.</summary>
[DataDefinition]
public sealed partial class GunPlatformLook
{
    /// <summary>The sprite state and held prefix, e.g. "aksu".</summary>
    [DataField(required: true)]
    public string State = default!;

    /// <summary>What it is called while it wears this look.</summary>
    [DataField(required: true)]
    public LocId Name;

    [DataField]
    public LocId? Description;

    /// <summary>The stock this build comes with, when nothing else is in the stock slot.</summary>
    [DataField]
    public EntProtoId? Stock;

    /// <summary>How big the gun is with its stock folded, if folding it makes a difference.</summary>
    [DataField]
    public ProtoId<ItemSizePrototype>? FoldedSize;

    /// <summary>This build comes with a scope of its own, so it can always zoom.</summary>
    [DataField]
    public bool Scoped;

    /// <summary>Put after the magazine's picture name, for a build whose magazine sits somewhere else.</summary>
    [DataField]
    public string? MagazineSuffix;

    /// <summary>
    ///     The set of pictures it uses, when it has its own: "vss" is vss.rsi, vss_held.rsi and vss_equipped.rsi.
    ///     Empty means the ones named after the platform.
    /// </summary>
    [DataField]
    public string? Folder;

    /// <summary>How big the attachments are drawn on it in the hands, when that is not the gun's own size.</summary>
    [DataField]
    public float? HeldScale;

    /// <summary>The end of the barrel is a silencer already, so nothing goes on it.</summary>
    [DataField]
    public bool NoMuzzle;

    /// <summary>What it is called with one of these stocks on it.</summary>
    [DataField]
    public Dictionary<EntProtoId, LocId> StockNames = new();

    /// <summary>Every one of these parts must be fitted for the look to apply.</summary>
    [DataField]
    public List<ProtoId<BallisticPartPrototype>> Needs = new();
}

/// <summary>A receiver that parts are fitted to.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class GunPlatformComponent : Component
{
    /// <summary>Which parts fit it.</summary>
    [DataField(required: true)]
    public string Platform = default!;

    /// <summary>Looks are tried in order; the first whose parts are all fitted wins.</summary>
    [DataField]
    public List<GunPlatformLook> Looks = new();

    /// <summary>The look worn with nothing fitted.</summary>
    [DataField(required: true)]
    public GunPlatformLook Bare = default!;

    [DataField, AutoNetworkedField]
    public Dictionary<BallisticPartSlot, FittedBallisticPart> Fitted = new();

    /// <summary>What a scoped part or build adds to the gun. Empty for a gun that has its own scope anyway.</summary>
    [DataField]
    public ComponentRegistry Scope = new();

    /// <summary>The state it is wearing now.</summary>
    [DataField, AutoNetworkedField]
    public string Look = string.Empty;

    /// <summary>The same as a chamber's, for the round the gun fires with no other chamber fitted.</summary>
    [DataField]
    public float RoundDamage = 1f;

    // The receiver's own numbers, read once so parts multiply a fixed base.
    [DataField] public bool StockRead;
    [DataField] public DamageSpecifier? StockDamage;
    [DataField] public float StockFireRate;
    [DataField] public Angle StockMinAngle;
    [DataField] public Angle StockMaxAngle;
    [DataField] public Angle StockAngleIncrease;
    [DataField] public Angle StockAngleDecay;
    [DataField] public float StockVelocity;
    [DataField] public int StockCapacity;

    /// <summary>The magazine tags the receiver took before any feed was fitted.</summary>
    [DataField] public List<string>? StockMagTags;
    [DataField] public List<string>? StockChamberTags;
    [DataField] public SelectiveFire StockModes;

    /// <summary>The set of pictures the client has put on it.</summary>
    [ViewVariables] public string? Dressed;

    /// <summary>So holding the trigger on a mismatched gun does not fill the screen.</summary>
    public TimeSpan NextRefusal;
}

[Serializable, NetSerializable]
public enum GunPlatformVisuals : byte
{
    State,
    Magazine,
}

/// <summary>Numbers a platform gun is showing right now.</summary>
[Serializable, NetSerializable]
public struct GunPlatformStats
{
    public float Damage;
    public float FireRate;
    public float Spread;
    public float Recoil;
    public int Capacity;
    public float Range;
}
