using System.Text.Json.Serialization;

namespace SnapHook.Models;

/// <summary>
/// One key pairing. When <see cref="FirstKey"/> and <see cref="SecondKey"/> are held
/// at the same time the later press wins, which is what snap tap does.
/// </summary>
public sealed record KeyPairPreset(string FirstKey, string SecondKey)
{
    public override string ToString() => $"{FirstKey} : {SecondKey}";
}

/// <summary>
/// A game the engine is armed for. A profile carries its own key presets, so
/// counter-strike style movement (WASD) and driving games (arrows) can coexist.
/// </summary>
public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New Profile";
    public string ProcessName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// How events reach this game. Per profile, because the right choice depends
    /// on what the game reads.
    /// </summary>
    public EngineMode Mode { get; set; } = EngineMode.Release;

    /// <summary>
    /// Timing options belong to this game only. Nullable solely to recognise an
    /// older settings file, where these options were stored globally.
    /// </summary>
    public TimingOptions? Timing { get; set; }

    /// <summary>
    /// Which key pairs apply to this game.
    ///
    /// Every game keeps its own list: a movement shooter and a driving game do
    /// not share pairs, so profiles do not inherit a global set. The flag exists
    /// only so an older settings file can still be read.
    /// </summary>
    public bool UseGlobalPresets { get; set; }

    public List<KeyPairPreset> Presets { get; set; } = [];

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? ProcessName : Title;

    public override string ToString() => DisplayName;
}

public sealed class AppSettings
{
    /// <summary>
    /// Master switch. The worker process is alive exactly when this is true.
    /// </summary>
    [JsonPropertyName("SnapHookEnabled")]
    public bool SnapHookEnabled { get; set; }

    /// <summary>
    /// Pairs kept from the retired "Apply to any application" mode.
    ///
    /// Left in place so an existing settings file still loads: removing the field would
    /// make the whole file unreadable for the previous build, and the pairs are useful
    /// as a source to copy from when setting up a new game.
    /// </summary>
    public List<KeyPairPreset> Presets { get; set; } =
    [
        new("A", "D"),
        new("W", "S"),
        new("Q", "E")
    ];

    public List<GameProfile> Profiles { get; set; } = [];

    /// <summary>
    /// When true the application is registered to launch with Windows.
    /// </summary>
    public bool StartWithWindows { get; set; }

    /// <summary>
    /// Global exceptions for Window input. A selected key, and any managed key
    /// pressed while that selected modifier is held, stay on the native stream.
    /// </summary>
    public WindowInputOptions WindowInput { get; set; } = new();

    /// <summary>
    /// Legacy location for timing options. On load its values are copied into
    /// profiles that predate per-profile timing settings; new profiles never use it.
    /// </summary>
    public TimingOptions? Timing { get; set; }

    public string SelectedProfileId { get; set; } = string.Empty;

    /// <summary>
    /// Returns every profile that should be armed. Each profile carries its own
    /// operation and its own key pairs.
    /// </summary>
    public IEnumerable<GameProfile> ActiveTargets()
    {
        foreach (var profile in Profiles)
        {
            if (!profile.Enabled || string.IsNullOrWhiteSpace(profile.ProcessName))
            {
                continue;
            }

            if (profile.Presets.Count > 0)
            {
                yield return profile;
            }
        }
    }
}

public sealed class TimingOptions
{
    public bool Cadence { get; set; }
    public bool Overlap { get; set; }
    public bool Gap { get; set; }

    // Gap: percentage of new presses that create an empty interval, then the
    // inclusive minimum/maximum length of that interval.
    public int GapChancePercent { get; set; } = 50;
    public int GapDelayMinMs { get; set; } = 5;
    public int GapDelayMaxMs { get; set; } = 15;

    // Overlap: apply to each Nth eligible direction switch and retain the old
    // direction for a random duration in this inclusive range.
    public int OverlapEverySwitches { get; set; } = 5;
    public int OverlapDelayMinMs { get; set; } = 15;
    public int OverlapDelayMaxMs { get; set; } = 35;

    public int CadenceDelayMinMs { get; set; } = 15;
    public int CadenceDelayMaxMs { get; set; } = 30;

    [JsonIgnore]
    public bool AnyEnabled => Cadence || Overlap || Gap;
}

public sealed class WindowInputOptions
{
    public bool Tab { get; set; }
    public bool CapsLock { get; set; }
    public bool LShift { get; set; }
    public bool RShift { get; set; }
    public bool LCtrl { get; set; }
    public bool RCtrl { get; set; }
    public bool LAlt { get; set; }
    public bool RAlt { get; set; }
    public bool Win { get; set; }
}

public sealed record OpenAppInfo(string ProcessName, string? ExecutablePath, string? WindowTitle, bool IsRunning)
{
    public string DisplayName => ProcessName;

    public string SelectionKey => ProcessName;
}

/// <summary>
/// How the engine feeds a game. Games differ in what they actually read, so this
/// is chosen per profile.
/// </summary>
public enum EngineMode
{
    /// <summary>
    /// The physical key is never swallowed; the engine only adds a release when
    /// opposing directions overlap. Correct for games that read the input stream
    /// (raw input, DirectInput, window messages). Movement can never break,
    /// because the native event still arrives.
    /// </summary>
    Release,

    /// <summary>
    /// Reads physical keys through Raw Input instead of a global low-level keyboard
    /// hook. This keeps other macro and accessibility tools out of a hook chain.
    /// It is the preferred fallback when Release works in the game but an external
    /// macro tool becomes unreliable while the engine is armed.
    /// </summary>
    Hybrid,

    /// <summary>
    /// The physical press is swallowed and delivered to the selected game's window
    /// as a window-message transition. This is useful for programs that consume
    /// keyboard messages instead of the normal input stream.
    /// </summary>
    Random,
}

/// <summary>
/// Human readable names for <see cref="EngineMode"/>, used in the interface and
/// on the worker command line.
/// </summary>
public static class EngineModes
{
    public static string ToToken(EngineMode mode) => mode switch
    {
        EngineMode.Random => "window",
        EngineMode.Hybrid => "hybrid",
        _ => "release"
    };

    public static string ToLabel(EngineMode mode) => mode switch
    {
        EngineMode.Random => "Window",
        EngineMode.Hybrid => "Hybrid",
        _ => "Release"
    };

    public static EngineMode Parse(string? token) => token?.Trim().ToLowerInvariant() switch
    {
        // Preserve profiles created under either retired name.
        "blocking" or "random" or "window" => EngineMode.Random,
        "compatibility" or "hybrid" => EngineMode.Hybrid,
        _ => EngineMode.Release
    };
}

public enum WorkerState
{
    Stopped,
    Running,
    Failed
}
