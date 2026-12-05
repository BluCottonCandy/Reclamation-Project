using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Chat.Systems;
using Content.Server.Language;
using Content.Server.Radio.Components;
using Content.Shared._NC.CorvaxVars;
using Content.Shared._NC.TTS;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Content.Shared.Language;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;


namespace Content.Server._NC.TTS;

// ReSharper disable once InconsistentNaming
public sealed partial class TTSSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly INetConfigurationManager _netCfg = default!;
    [Dependency] private readonly LanguageSystem _language = default!;
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly TTSManager _ttsManager = default!;
    [Dependency] private readonly SharedTransformSystem _xforms = default!;
    [Dependency] private readonly IRobustRandom _rng = default!;

    private readonly List<string> _sampleText =
        new()
        {
            "War... War never changes.",
            "Scum! Get off my land!",
            "Another settler needs your help. I'll mark it on your map.",
            "A door trap is a lone stalker's best friend.",
            "Smells like something's burning... and not soup.",
            "Who is shooting? I've got enough rounds for everyone!",
            "Find a bottlecap and the day was not wasted.",
            "That robot has clearly seen better days... and more intact gears.",
            "Radiation is just an unpleasant tingling on your skin.",
            "They say there are giant ants in the wasteland... I hope it's just rumors.",
            "My psi-knife needs sharpening... and fresh brains.",
            "Do you see a gopher? It is there! Or maybe it's just radiation hallucinations...",
            "Hey, smoothskin! Got anything to trade for caps?",
            "My brahmin looks thoughtful today... Probably swallowed the wrong lunch.",
            "Those super mutants have gotten out of hand! Someone needs to set things right.",
            "Traveler, greetings. Want to play Caravan?",
            "My energy pistol needs a recharge... and a couple of fresh cells.",
            "They say there are ghosts in these ruins... Probably just ghouls joking.",
            "Another day in the wasteland, another story for the tavern.",
            "These security bots keep getting more pushy... Just like my ex.",
            "Found a new gun? Show me! Just don't point it my way.",
            "The wasteland is beautiful... if you forget about radiation, mutants, and raiders.",
            "My Geiger counter crackles more than Diamond City Radio!",
            "Seen that guy in the blue jumpsuit? Says he's from a vault... Weird fellow.",
            "Hey, stalker! Want to join our caravan? We'll split it fairly... probably."
        };

    private const int MaxMessageChars = 100 * 2; // same as SingleBubbleCharLimit * 2
    private bool _isEnabled = false;

    public override void Initialize()
    {
        _cfg.OnValueChanged(CorvaxVars.TTSEnabled, v => _isEnabled = v, true);

        SubscribeLocalEvent<TransformSpeechEvent>(OnTransformSpeech);
        SubscribeLocalEvent<TTSComponent, EntitySpokeEvent>(OnEntitySpoke);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);

        SubscribeNetworkEvent<RequestPreviewTTSEvent>(OnRequestPreviewTTS);

        RegisterRateLimits();

        // #Reclamation Project - Add: check for the voice server right away. Update() doesn't run
        // while the server is empty (paused), so without this the first lines fell back to barks.
        if (_isEnabled)
            _ttsManager.Probe();
    }

    // #Reclamation Project - Add start: while the voice server is down, check on it every few seconds
    private float _probeTimer;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_isEnabled || _ttsManager.IsAvailable)
            return;

        _probeTimer += frameTime;
        if (_probeTimer < 5f)
            return;

        _probeTimer = 0f;
        _ttsManager.Probe();
    }
    // #Reclamation Project - Add end

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _ttsManager.ResetCache();
    }

    private async void OnRequestPreviewTTS(RequestPreviewTTSEvent ev, EntitySessionEventArgs args)
    {
        if (!_isEnabled ||
            !_prototypeManager.TryIndex<TTSVoicePrototype>(ev.VoiceId, out var protoVoice))
            return;

        if (HandleRateLimit(args.SenderSession) != RateLimitStatus.Allowed)
            return;

        var previewText = _rng.Pick(_sampleText);
        var soundData = await GenerateTTS(previewText, protoVoice.Speaker);
        if (soundData is null)
            return;

        RaiseNetworkEvent(new PlayTTSEvent(soundData), Filter.SinglePlayer(args.SenderSession));
    }

    // #Reclamation Project - Change start: TTS rework (listener-side opt-out, real hearing range,
    // fallback English voice for old saved characters, only build garbled audio when someone needs it)
    private async void OnEntitySpoke(EntityUid uid, TTSComponent component, EntitySpokeEvent args)
    {
        // Sign language and other silent languages make no sound.
        if (!_isEnabled
            || args.Message.Length > MaxMessageChars
            || !args.Language.SpeechOverride.RequireSpeech)
            return;

        if (HasComp<ActiveRadioComponent>(uid))
            await Task.Delay(1000);

        if (TerminatingOrDeleted(uid))
            return;

        var voiceId = component.VoicePrototypeId;
        var voiceEv = new TransformSpeakerVoiceEvent(uid, voiceId ?? string.Empty);
        RaiseLocalEvent(uid, voiceEv);
        if (!string.IsNullOrEmpty(voiceEv.VoiceId))
            voiceId = voiceEv.VoiceId;

        if (!TryGetVoice(uid, voiceId, out var protoVoice))
            return;

        await Handle(uid, args.Message, protoVoice.Speaker, args.IsWhisper, args.Language);
    }

    /// <summary>
    /// Finds the voice to use. Characters saved before the English voices were added still hold an
    /// old voice id, so a humanoid with a missing or unknown voice gets a fixed English voice picked
    /// from its name and sex (the same character always sounds the same).
    /// </summary>
    public bool TryGetVoice(EntityUid uid, string? voiceId, [NotNullWhen(true)] out TTSVoicePrototype? voice)
    {
        if (voiceId != null && _prototypeManager.TryIndex(voiceId, out voice))
            return true;

        voice = null;
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return false;

        var options = _prototypeManager.EnumeratePrototypes<TTSVoicePrototype>()
            .Where(v => v.RoundStart && HumanoidCharacterProfile.CanHaveVoice(v, humanoid.Sex))
            .OrderBy(v => v.ID, StringComparer.Ordinal)
            .ToArray();
        if (options.Length == 0)
            return false;

        // FNV-1a: stable between server restarts, unlike string.GetHashCode().
        var hash = 2166136261u;
        foreach (var c in Name(uid))
            hash = (hash ^ c) * 16777619u;

        voice = options[hash % (uint) options.Length];
        return true;
    }

    private async Task Handle(
        EntityUid uid,
        string message,
        string speaker,
        bool isWhisper,
        LanguagePrototype language)
    {
        // Work out who can hear it before generating anything.
        var hearRange = isWhisper ? ChatSystem.WhisperMuffledRange : ChatSystem.VoiceRange;
        var sourcePos = _xforms.GetMapCoordinates(uid);
        var understands = new List<ICommonSession>();
        var garbled = new List<ICommonSession>();

        foreach (var session in Filter.Pvs(uid).Recipients)
        {
            if (session.AttachedEntity is not { } listener)
                continue;

            // Each player turns TTS off for themselves in Options > Audio.
            if (!_netCfg.GetClientCVar(session.Channel, CorvaxVars.LocalTTSEnabled))
                continue;

            var listenerPos = _xforms.GetMapCoordinates(listener);
            if (listenerPos.MapId != sourcePos.MapId
                || (listenerPos.Position - sourcePos.Position).Length() > hearRange)
                continue;

            if (_language.CanUnderstand(listener, language.ID))
                understands.Add(session);
            else
                garbled.Add(session);
        }

        if (understands.Count > 0)
        {
            var data = await GenerateTTS(message, speaker, isWhisper);
            if (data != null && !TerminatingOrDeleted(uid))
                RaiseNetworkEvent(new PlayTTSEvent(data, GetNetEntity(uid), isWhisper), Filter.Empty().AddPlayers(understands));
        }

        if (garbled.Count > 0)
        {
            var obfuscated = _language.ObfuscateSpeech(message, language);
            var data = await GenerateTTS(obfuscated, speaker, isWhisper);
            if (data != null && !TerminatingOrDeleted(uid))
                RaiseNetworkEvent(new PlayTTSEvent(data, GetNetEntity(uid), isWhisper), Filter.Empty().AddPlayers(garbled));
        }
    }
    // #Reclamation Project - Change end

    // ReSharper disable once InconsistentNaming
    private async Task<byte[]?> GenerateTTS(string text, string speaker, bool isWhisper = false)
    {
        var textSanitized = Sanitize(text);
        if (textSanitized == "") return null;
        if (char.IsLetter(textSanitized[^1]))
            textSanitized += ".";

        var ssmlTraits = SoundTraits.RateFast;
        if (isWhisper)
            ssmlTraits = SoundTraits.PitchVerylow;
        var textSsml = ToSsmlText(textSanitized, ssmlTraits);

        return await _ttsManager.ConvertTextToSpeech(speaker, textSsml);
    }
}
