using System.Text.Json.Serialization;

namespace EQTray.Models;

public sealed class AppSettings
{
    public static readonly string[] SliderKeys =
    {
        "Clarity", "Ambience", "Surround Sound", "Dynamic Boost", "Bass Boost"
    };

    public Dictionary<string, int> Sliders { get; set; } = new()
    {
        ["Clarity"] = 0,
        ["Ambience"] = 0,
        ["Surround Sound"] = 0,
        ["Dynamic Boost"] = 0,
        ["Bass Boost"] = 0
    };

    /// <summary>The ten hidden equalizer band gains in dB, set by the preset tiles.</summary>
    public const int EqBandCount = 10;

    public double[] EqBands { get; set; } = new double[EqBandCount];

    /// <summary>
    /// Name of the active EQ preset tile, or empty when the saved curve does not
    /// match a preset tile. The sliders are separate.
    /// </summary>
    public string ActivePreset { get; set; } = "Flat";

    public bool Bypass { get; set; }

    /// <summary>Keeps the DSP output at the average level of the dry input. Off in a new installation.</summary>
    public bool LevelMatch { get; set; }

    /// <summary>False when the user chose "Turn off EQ Tray" in the gear menu.</summary>
    public bool RoutingEnabled { get; set; } = true;

    public string? RealOutputDeviceName { get; set; }

    /// <summary>The microphone Windows should keep as the default input device.</summary>
    public string? RealInputDeviceName { get; set; }

    /// <summary>The VB-Cable playback endpoint that EQ Tray owns.</summary>
    public string? CableEndpointId { get; set; }

    /// <summary>
    /// Spare VB-Cable playback endpoints that EQ Tray disabled (for example
    /// "CABLE In 16ch"), so the uninstaller can enable them again.
    /// </summary>
    public List<string> HiddenCableEndpointIds { get; set; } = new();

    /// <summary>Default playback endpoint before EQ Tray switched it to CABLE Input.</summary>
    public string? OriginalDefaultDeviceId { get; set; }

    public string? OriginalDefaultDeviceName { get; set; }

    /// <summary>
    /// The speaker level before EQ Tray set it to 100%. The cable starts at this
    /// level, and turning routing off gives it back to the speaker.
    /// </summary>
    public float? SpeakerLevelBeforeBoost { get; set; }

    [JsonIgnore]
    public bool HasSavedDefaultDevice => !string.IsNullOrWhiteSpace(OriginalDefaultDeviceId);

    public int GetValue(string key)
    {
        return Sliders.TryGetValue(key, out var value) ? Math.Clamp(value, 0, 10) : 0;
    }

    public void SetValue(string key, int value)
    {
        Sliders[key] = Math.Clamp(value, 0, 10);
    }

    public static double[] NormalizeEqBands(double[]? bands)
    {
        var result = new double[EqBandCount];
        if (bands is null)
        {
            return result;
        }

        var count = Math.Min(EqBandCount, bands.Length);
        for (var i = 0; i < count; i++)
        {
            var value = bands[i];
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                value = 0;
            }

            result[i] = Math.Clamp(value, -12, 12);
        }

        return result;
    }
}
