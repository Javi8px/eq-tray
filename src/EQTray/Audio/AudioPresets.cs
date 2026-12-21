namespace EQTray.Audio;

/// <summary>
/// One built-in preset: the hidden ten-band curve. The five visible sliders are
/// independent and stay where the user set them.
/// The ten-band gains match the Aviqualizer presets.
/// </summary>
internal sealed record AudioPreset(string Name, string Glyph, string Description, double[] Bands);

internal static class AudioPresetLibrary
{
    public static readonly AudioPreset[] All =
    {
        new("General", "\uE80F", "Balanced everyday curve with a little of everything.",
            new[] { 1.5, 1.0, 0.5, 0.0, 0.5, 1.0, 1.0, 0.5, 0.5, 0.0 }),
        new("Music", "\uE8D6", "Gentle smile curve with a warm low end.",
            new[] { 2.5, 2.0, 1.0, 0.0, -0.5, 0.0, 0.5, 1.5, 1.5, 1.0 }),
        new("Movies", "\uE714", "Deep bass, wide image, dialogue kept clear.",
            new[] { 4.5, 4.0, 2.5, 1.0, 0.5, 0.5, 1.0, 1.0, 1.0, 0.5 }),
        new("Gaming", "\uE7FC", "Footsteps and cues pushed forward for spatial awareness.",
            new[] { 2.0, 2.0, 1.0, 0.0, 0.5, 1.5, 2.5, 2.5, 2.0, 1.0 }),
        new("Speech", "\uE720", "Cuts rumble, lifts consonants for podcasts and calls.",
            new[] { -6.0, -5.5, -3.0, 0.0, 2.0, 2.5, 2.5, 2.0, 1.0, -1.0 }),
        new("Bass Boost", "\uE767", "Strong sub-bass curve.",
            new[] { 9.0, 8.5, 7.0, 4.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0 }),
        new("Flat", "\uE738", "No colouring at all \u2013 the reference curve.",
            new double[TenBandEq.BandCount])
    };

    public static AudioPreset? Find(string? name)
    {
        return All.FirstOrDefault(preset => string.Equals(preset.Name, name, StringComparison.Ordinal));
    }

    public static double[] CopyBands(AudioPreset preset)
    {
        return (double[])preset.Bands.Clone();
    }

    /// <summary>Finds a built-in preset with the same ten-band curve, or null.</summary>
    public static AudioPreset? FindByBands(double[]? bands)
    {
        var normalized = Models.AppSettings.NormalizeEqBands(bands);
        foreach (var preset in All)
        {
            var same = true;
            for (var i = 0; i < TenBandEq.BandCount; i++)
            {
                if (Math.Abs(preset.Bands[i] - normalized[i]) > 1e-6)
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return preset;
            }
        }

        return null;
    }
}
