using System.Linq;
using NAudio.CoreAudioApi;
using EQTray.Audio;
using EQTray.Models;

namespace EQTray;

public static class RestoreHelper
{
    /// <summary>
    /// Enables the spare VB-Cable playback endpoints that EQ Tray disabled, so Windows
    /// lists them again after EQ Tray is removed.
    /// </summary>
    public static void RestoreHiddenCableEndpoints()
    {
        var store = new SettingsStore();
        var settings = store.Load();
        if (settings.HiddenCableEndpointIds.Count == 0)
        {
            return;
        }

        foreach (var id in settings.HiddenCableEndpointIds.ToList())
        {
            PolicyConfig.SetEndpointVisible(id, true);
        }

        settings.HiddenCableEndpointIds.Clear();
        store.Save(settings);
    }

    /// <summary>Puts the playback device back that EQ Tray switched away from, even after a crash.</summary>
    public static void RestoreSavedDefaultDevice()
    {
        var store = new SettingsStore();
        var settings = store.Load();

        var currentId = PolicyConfig.GetDefaultRenderEndpointId();
        var currentName = currentId is not null
            ? PolicyConfig.GetRenderEndpointName(currentId)
            : DeviceManager.GetDefaultPlaybackName();
        var onCable = currentName is not null && DeviceManager.IsVirtualCable(currentName);

        if (!onCable && !settings.HasSavedDefaultDevice)
        {
            return;
        }

        var targetId = settings.OriginalDefaultDeviceId;
        if (string.IsNullOrWhiteSpace(targetId) && !string.IsNullOrWhiteSpace(settings.RealOutputDeviceName))
        {
            targetId = PolicyConfig.FindRenderEndpointId(settings.RealOutputDeviceName);
        }

        if (string.IsNullOrWhiteSpace(targetId))
        {
            targetId = PolicyConfig.GetRenderEndpoints()
                .FirstOrDefault(endpoint => !DeviceManager.IsVirtualCable(endpoint.Name))
                .Id;
        }

        if (string.IsNullOrWhiteSpace(targetId))
        {
            return;
        }

        // Give the normal speaker the volume the user set on the cable, so the
        // percentage stays the same after EQ Tray goes away.
        if (onCable && !string.IsNullOrWhiteSpace(currentId))
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var cable = enumerator.GetDevice(currentId);
                using var target = enumerator.GetDevice(targetId);
                var cableVolume = cable.AudioEndpointVolume;
                var targetVolume = target.AudioEndpointVolume;
                targetVolume.Mute = false;
                targetVolume.MasterVolumeLevelScalar = cableVolume.MasterVolumeLevelScalar;
                targetVolume.Mute = cableVolume.Mute;
            }
            catch
            {
                // The endpoint may not expose a volume; restore the default anyway.
            }
        }

        if (!PolicyConfig.SetDefaultRender(targetId))
        {
            // Try again on the next start.
            return;
        }

        var afterId = PolicyConfig.GetDefaultRenderEndpointId();
        var afterName = afterId is null ? null : PolicyConfig.GetRenderEndpointName(afterId);
        if (afterName is not null && DeviceManager.IsVirtualCable(afterName))
        {
            // Something put a virtual cable back; keep the saved speaker for next time.
            return;
        }

        settings.OriginalDefaultDeviceId = null;
        settings.OriginalDefaultDeviceName = null;
        settings.SpeakerLevelBeforeBoost = null;
        store.Save(settings);
    }
}
