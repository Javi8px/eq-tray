using System.IO;
using System.Text.Json;
using EQTray.Audio;

namespace EQTray.Models;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string DirectoryPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EQTray");

    public string FilePath => Path.Combine(DirectoryPath, "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(FilePath);
            var hasEqBands = false;
            var hasActivePreset = false;
            using (var document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = document.RootElement;
                    hasEqBands = root.TryGetProperty("EqBands", out var eqBands)
                        && eqBands.ValueKind == JsonValueKind.Array;
                    hasActivePreset = root.TryGetProperty("ActivePreset", out var activePreset)
                        && activePreset.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(activePreset.GetString());
                }
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null)
            {
                return new AppSettings();
            }

            settings.Sliders ??= new Dictionary<string, int>();
            foreach (var key in AppSettings.SliderKeys)
            {
                settings.Sliders.TryAdd(key, 0);
            }

            settings.EqBands = hasEqBands
                ? AppSettings.NormalizeEqBands(settings.EqBands)
                : new double[AppSettings.EqBandCount];

            // The sliders no longer select a preset, and the old Custom tile is gone,
            // so an old or unknown preset name is matched by its ten-band curve.
            if (!hasActivePreset || AudioPresetLibrary.Find(settings.ActivePreset) is null)
            {
                settings.ActivePreset = AudioPresetLibrary.FindByBands(settings.EqBands)?.Name ?? "";
            }

            if (!hasEqBands)
            {
                var preset = AudioPresetLibrary.Find(settings.ActivePreset);
                if (preset is not null)
                {
                    settings.EqBands = AudioPresetLibrary.CopyBands(preset);
                }
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            System.IO.Directory.CreateDirectory(DirectoryPath);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, FilePath, true);
        }
        catch
        {
            // Settings are best effort; audio routing must not fail because of disk issues.
        }
    }
}
