using Robust.Shared.Configuration;

namespace Content.Shared._NC.CorvaxVars;

/// <summary>
///     Corvax modules console variables
/// </summary>
[CVarDefs]
// ReSharper disable once InconsistentNaming
public sealed class CorvaxVars
{
    /// <summary>
    /// Responsible for turning on and off the bark system.
    /// </summary>
    public static readonly CVarDef<bool> BarksEnabled =
        CVarDef.Create("voice.barks_enabled", true, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Default volume setting of Barks sound
    /// </summary>
    public static readonly CVarDef<float> BarksVolume =
        CVarDef.Create("voice.barks_volume", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> MinPlayersRequirement =
        CVarDef.Create("game.min_players_req", true, CVar.SERVER | CVar.REPLICATED);
    
    /**
     * TTS (Text-To-Speech)
     */
    
    public static readonly CVarDef<bool> TTSEnabled =
        CVarDef.Create("tts.enabled", true, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE); // #Reclamation Project - Change: on by default
    
    public static readonly CVarDef<bool> LocalTTSEnabled =
        CVarDef.Create("tts.local_enabled", true, CVar.CLIENT | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// URL of the TTS server API.
    /// </summary>
    public static readonly CVarDef<string> TTSApiUrl =
        CVarDef.Create("tts.api_url", "http://127.0.0.1:5050/tts", CVar.SERVERONLY | CVar.CONFIDENTIAL | CVar.ARCHIVE); // #Reclamation Project - Change: local voice server (Tools/reclamation/tts-server)

    // #Reclamation Project - Add start
    /// <summary>
    /// Set by the server: true while the voice server is answering. Clients only swap the
    /// typing sounds (barks) for TTS while this is true, so if the voice server goes down
    /// players hear the typing sounds again instead of nothing.
    /// </summary>
    public static readonly CVarDef<bool> TTSAvailable =
        CVarDef.Create("tts.available", false, CVar.SERVER | CVar.REPLICATED);
    // #Reclamation Project - Add end

    /// <summary>
    /// Auth token of the TTS server API.
    /// </summary>
    public static readonly CVarDef<string> TTSApiToken =
        CVarDef.Create("tts.api_token", "", CVar.SERVERONLY | CVar.CONFIDENTIAL);

    /// <summary>
    /// Amount of seconds before timeout for API
    /// </summary>
    public static readonly CVarDef<int> TTSApiTimeout =
        CVarDef.Create("tts.api_timeout", 5, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Default volume setting of TTS sound
    /// </summary>
    public static readonly CVarDef<float> TTSVolume =
        CVarDef.Create("tts.volume", 2f, CVar.CLIENTONLY | CVar.ARCHIVE); // #Reclamation Project - Change: 1 -> 2 (-10 dB -> -4 dB, slider 33% -> 67%); voices were too quiet to follow in a noisy round

    /// <summary>
    /// Count of in-memory cached tts voice lines.
    /// </summary>
    public static readonly CVarDef<int> TTSMaxCache =
        CVarDef.Create("tts.max_cache", 250, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Tts rate limit values are accounted in periods of this size (seconds).
    /// After the period has passed, the count resets.
    /// </summary>
    public static readonly CVarDef<float> TTSRateLimitPeriod =
        CVarDef.Create("tts.rate_limit_period", 2f, CVar.SERVERONLY);

    /// <summary>
    /// How many tts preview messages are allowed in a single rate limit period.
    /// </summary>
    public static readonly CVarDef<int> TTSRateLimitCount =
        CVarDef.Create("tts.rate_limit_count", 3, CVar.SERVERONLY);
}
