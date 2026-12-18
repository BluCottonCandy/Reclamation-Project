using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Cryptids;

[Serializable, NetSerializable]
public enum BestiaryUiKey : byte
{
    Read
}

public static class HuntJournal
{
    public static readonly IReadOnlyList<(string Suffix, string Entry)> Cases = new (string Suffix, string Entry)[]
    {
        ("Swan", "swan"), ("Salem", "shroud"), ("Queen", "mirelurk"), ("Razorclaw", "razorclaw"),
        ("Mythic", "deathclaw"), ("Maypole", "maypole"), ("Wendigo", "wendigo"), ("Zetan", "alien"),
        ("Gatorclaw", "gatorclaw"), ("BloodwormQueen", "bloodworm"),
        ("NukalurkQueen", "nukalurk"), ("GrandchesterEcho", "lucy"),
    };
}

[Serializable, NetSerializable]
public sealed class HuntJournalRequest(int hunt = 0, int guess = -1) : BoundUserInterfaceMessage
{
    public readonly int Hunt = hunt;
    public readonly int Guess = guess;
}

[Serializable, NetSerializable]
public sealed class HuntJournalPage : BoundUserInterfaceMessage
{
    public int Hunt;
    public string Status = string.Empty;
    public string[] Notes = Array.Empty<string>();
    public bool CanGuess;
}

[Serializable, NetSerializable]
public enum HunterBadgeUiKey : byte { Rename }

[Serializable, NetSerializable]
public sealed class HunterBadgeRename(string name) : BoundUserInterfaceMessage
{
    public readonly string NewName = name;
}

[RegisterComponent]
public sealed partial class UndertakerFeedComponent : Component { }

public sealed class UndertakerFeedSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UndertakerFeedComponent, ComponentInit>((EntityUid uid, UndertakerFeedComponent _, ComponentInit args) =>
        {
            // Bunker displays intentionally lose their ammo provider. Older saves still have
            // UndertakerFeed, so leave those items inert instead of aborting the entire load.
            if (!TryComp<Content.Shared.Weapons.Ranged.Components.BallisticAmmoProviderComponent>(uid, out var provider))
                return;

            provider.Whitelist =
                new Content.Shared.Whitelist.EntityWhitelist { Tags = new() { "UndertakerCartridge" } };
        });
    }
}
