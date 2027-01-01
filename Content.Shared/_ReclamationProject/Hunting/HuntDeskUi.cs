using Robust.Shared.Serialization;

namespace Content.Shared._ReclamationProject.Hunting;

[Serializable, NetSerializable]
public enum HuntDeskKey { Board, Buyer, Snare }

[Serializable, NetSerializable]
public sealed class HuntRequest(int choice) : BoundUserInterfaceMessage
{
    public int Choice { get; } = choice;
}

public static class HuntOffers
{
    public static readonly (string Id, string Name, int Count, int Reward)[] List =
    [
        ("N14MobRadroach", "Radroach", 3, 30),
        ("N14MobMolerat", "Mole rat", 2, 40),
        ("N14MobGecko", "Gecko", 2, 50),
        ("N14MobYaoguai", "Yao guai", 1, 90),
    ];
}
