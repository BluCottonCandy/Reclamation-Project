using Content.Shared._ReclamationProject.Magic;

namespace Content.Client._ReclamationProject.Magic;

/// <summary>#Reclamation Project - remembers whether the server says this player is on the magic whitelist.</summary>
public sealed class MagicWhitelistSystem : SharedMagicWhitelistSystem
{
    private bool _whitelisted;

    public override bool LocalWhitelisted => _whitelisted;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<MagicWhitelistStatusEvent>(ev => _whitelisted = ev.Whitelisted);
    }
}
