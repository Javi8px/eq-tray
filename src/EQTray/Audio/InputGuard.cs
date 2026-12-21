using EQTray.Models;

namespace EQTray.Audio;

/// <summary>
/// VB-Cable takes over the default recording device when its driver installs, so
/// Windows records the cable instead of the microphone. EQ Tray puts the
/// microphone back and remembers it for the next start.
/// </summary>
internal static class InputGuard
{
    public static void EnsureMicrophoneDefault(AppSettings settings, SettingsStore store)
    {
        try
        {
            var endpoints = PolicyConfig.GetCaptureEndpoints();
            if (endpoints.Count == 0)
            {
                return;
            }

            var defaultId = PolicyConfig.GetDefaultCaptureEndpointId();
            var current = endpoints.FirstOrDefault(
                endpoint => string.Equals(endpoint.Id, defaultId, StringComparison.OrdinalIgnoreCase));

            var currentIsCable = !string.IsNullOrEmpty(current.Name)
                                 && DeviceManager.IsVirtualCable(current.Name);

            if (!currentIsCable)
            {
                // Windows already records from a real device. Remember it.
                if (!string.IsNullOrEmpty(current.Name)
                    && !string.Equals(settings.RealInputDeviceName, current.Name, StringComparison.OrdinalIgnoreCase))
                {
                    settings.RealInputDeviceName = current.Name;
                    store.Save(settings);
                    Log.Info($"Input device: default is '{current.Name}'");
                }

                return;
            }

            // Prefer the microphone the user had before, then any real microphone.
            var target = endpoints.FirstOrDefault(
                endpoint => !DeviceManager.IsVirtualCable(endpoint.Name)
                            && !string.IsNullOrEmpty(settings.RealInputDeviceName)
                            && endpoint.Name.Contains(settings.RealInputDeviceName,
                                StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrEmpty(target.Id))
            {
                target = endpoints.FirstOrDefault(endpoint => !DeviceManager.IsVirtualCable(endpoint.Name));
            }

            if (string.IsNullOrEmpty(target.Id))
            {
                Log.Warn("Input device: the cable is the default input and no microphone was found");
                return;
            }

            if (PolicyConfig.SetDefaultCapture(target.Id))
            {
                settings.RealInputDeviceName = target.Name;
                store.Save(settings);
                Log.Info($"Input device: '{target.Name}' set back as default (the cable was default)");
            }
            else
            {
                Log.Warn($"Input device: Windows refused to switch the default input back to '{target.Name}'");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }
}
