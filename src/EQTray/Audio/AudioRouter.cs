using EQTray.Models;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace EQTray.Audio;

public enum RoutingState
{
    Stopped,
    Starting,
    Running,
    CableMissing,
    Error
}

/// <summary>
/// Sends system audio through VB-Cable: apps play to CABLE Input, this class records
/// CABLE Output through winmm, runs the DSP chain and plays the result to the real
/// speakers. The previous default playback device is restored on exit.
/// </summary>
public sealed class AudioRouter
{
    private const int SampleRate = 48000;
    private const int Channels = 2;
    private const int BitsPerSample = 24;
    private const int BytesPerSample = BitsPerSample / 8;

    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly object _sync = new();
    private readonly object _stateLock = new();
    private SynchronizationContext? _uiContext;

    private WaveInEvent? _capture;
    private WaveOutEvent? _output;
    private BufferedWaveProvider? _buffer;
    private DspChain? _dsp;
    private float[] _samples = Array.Empty<float>();
    private byte[] _bytes = Array.Empty<byte>();

    private Thread? _volumeMonitor;
    private volatile bool _volumeMonitorStop;
    private CancellationTokenSource? _startRetry;

    private RoutingState _state = RoutingState.Stopped;
    private string _statusText = "Starting audio routing...";
    private volatile bool _userStopped;
    private volatile bool _suspendRequested;
    private bool _bypass;
    private bool _exitHandled;


    public AudioRouter(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        _uiContext = SynchronizationContext.Current;
        _bypass = false;

        if (!settings.RoutingEnabled)
        {
            _userStopped = true;
            _state = RoutingState.Stopped;
            _statusText = "DSP Bypassed";
        }
    }

    public event EventHandler? StatusChanged;
    public event EventHandler? BypassChanged;

    public RoutingState State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    public string StatusText
    {
        get
        {
            lock (_stateLock)
            {
                return _statusText;
            }
        }
    }

    public bool IsUserStopped => _userStopped;

    public bool Bypass
    {
        get => _bypass;
        set
        {
            if (_bypass == value)
            {
                return;
            }

            _bypass = value;
            var dsp = _dsp;
            if (dsp is not null)
            {
                dsp.Bypass = value;
            }

            if (State == RoutingState.Running)
            {
                SetState(RoutingState.Running, value ? "DSP Bypassed" : "DSP Active");
            }

            Raise(BypassChanged);
        }
    }

    public void SetSlider(string key, int value)
    {
        _dsp?.SetParameter(key, value);
    }

    public void SetEqBands(double[] bands)
    {
        _dsp?.SetEqGains(bands);
    }

    public bool LevelMatch
    {
        get => _settings.LevelMatch;
        set
        {
            if (_settings.LevelMatch == value)
            {
                return;
            }

            _settings.LevelMatch = value;
            _store.Save(_settings);
            _dsp?.LevelMatch = value;
        }
    }

    /// <summary>
    /// Picks the VB-Cable input that EQ Tray owns, remembers it and gives it the
    /// app name in Windows. Another app may already have named one cable input
    /// (for example Aviqualizer), so that endpoint is left alone.
    /// </summary>
    public string? PrepareCableEndpoint()
    {
        var cableId = PolicyConfig.FindCableInputEndpointId(_settings.CableEndpointId);
        if (string.IsNullOrWhiteSpace(cableId))
        {
            return null;
        }

        if (!string.Equals(_settings.CableEndpointId, cableId, StringComparison.OrdinalIgnoreCase))
        {
            _settings.CableEndpointId = cableId;
            _store.Save(_settings);
        }

        var name = PolicyConfig.GetRenderEndpointName(cableId);
        if (name is null || !name.StartsWith("EQ Tray", StringComparison.OrdinalIgnoreCase))
        {
            PolicyConfig.RenameRenderEndpoint(cableId, PolicyConfig.EqTrayCableName);
        }

        HideUnusedCableEndpoints(cableId);

        return cableId;
    }

    /// <summary>
    /// Disables the spare VB-Cable playback endpoints so only the EQ Tray cable shows
    /// up in the Windows speaker list. The ids are saved so the uninstaller can put
    /// the endpoints back.
    /// </summary>
    private void HideUnusedCableEndpoints(string cableId)
    {
        var hidden = PolicyConfig.HideUnusedCableEndpoints(cableId);
        if (hidden.Count == 0)
        {
            return;
        }

        foreach (var id in hidden)
        {
            if (!_settings.HiddenCableEndpointIds.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                _settings.HiddenCableEndpointIds.Add(id);
            }
        }

        _store.Save(_settings);
        Log.Info($"Hid unused cable endpoint(s): {string.Join(", ", hidden)}");
    }

    public void RecoverPreviousDefault()
    {
        if (!_settings.HasSavedDefaultDevice)
        {
            return;
        }

        try
        {
            // Only recover when Windows is still on a virtual cable. If the user
            // picked another speaker while EQ Tray was closed, keep that choice.
            var currentId = PolicyConfig.GetDefaultRenderEndpointId();
            var currentName = currentId is null ? null : PolicyConfig.GetRenderEndpointName(currentId);
            if (currentName is not null && !DeviceManager.IsVirtualCable(currentName))
            {
                return;
            }

            if (!PolicyConfig.SetDefaultRender(_settings.OriginalDefaultDeviceId!))
            {
                return;
            }

            _settings.OriginalDefaultDeviceId = null;
            _settings.OriginalDefaultDeviceName = null;
            _store.Save(_settings);
        }
        catch
        {
            // Best effort; routing will try again.
        }
    }

    public async Task StartAsync()
    {
        var state = State;
        if (state is RoutingState.Running or RoutingState.Starting)
        {
            return;
        }

        _suspendRequested = false;
        _userStopped = false;
        _exitHandled = false;
        SetState(RoutingState.Starting, "Starting audio routing...");

        try
        {
            await Task.Run(StartCore).ConfigureAwait(false);
        }
        catch (CableMissingException)
        {
            SetState(RoutingState.CableMissing, "VB-Cable not found. Install it, then restart EQ Tray.");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Cleanup(restoreDefault: true);
            SetState(RoutingState.Error, ex.Message);
        }
    }

    /// <summary>
    /// Moves the audio path to another real speaker and restarts routing.
    /// </summary>
    public async Task ChangeOutputAsync(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return;
        }

        if (string.Equals(_settings.RealOutputDeviceName, deviceName, StringComparison.OrdinalIgnoreCase)
            && State == RoutingState.Running)
        {
            return;
        }

        _settings.RealOutputDeviceName = deviceName;
        _settings.RoutingEnabled = true;
        _store.Save(_settings);

        if (State is RoutingState.Running or RoutingState.Starting)
        {
            Cleanup(restoreDefault: true);
            SetState(RoutingState.Stopped, "Switching speaker...");
        }

        await StartAsync();
    }

    /// <summary>
    /// Starts routing and tries again for a while when Windows is still loading
    /// the audio devices at startup or after wake.
    /// </summary>
    public async Task StartWithRetryAsync()
    {
        CancelStartRetry();
        var retry = new CancellationTokenSource();
        _startRetry = retry;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        try
        {
            while (!retry.IsCancellationRequested)
            {
                await StartAsync();
                if (State == RoutingState.Running || _userStopped || retry.IsCancellationRequested)
                {
                    break;
                }

                if (DateTime.UtcNow >= deadline)
                {
                    Log.Warn("Audio routing did not start; stopped trying until the next click.");
                    break;
                }

                Log.Info("Audio routing not ready yet; trying again in 2 seconds.");
                try
                {
                    await Task.Delay(2000, retry.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            if (ReferenceEquals(_startRetry, retry))
            {
                _startRetry = null;
            }

            retry.Dispose();
        }
    }

    /// <summary>
    /// Stops the audio streams when Windows goes to sleep. The user's on/off choice
    /// stays as it is, so routing starts again after wake.
    /// </summary>
    public void PauseForSystemSuspend()
    {
        if (_userStopped || !_settings.RoutingEnabled)
        {
            return;
        }

        CancelStartRetry();
        try
        {
            Cleanup(restoreDefault: true);
        }
        catch
        {
            // Going to sleep; best effort.
        }

        SetState(RoutingState.Stopped, "Waiting for wake...");
    }

    /// <summary>
    /// Rebuilds the audio streams after wake. Windows resets the streams and often
    /// the default playback device on resume, so routing has to start again.
    /// </summary>
    public async Task ResumeFromSystemSuspendAsync()
    {
        if (_userStopped || !_settings.RoutingEnabled)
        {
            return;
        }

        CancelStartRetry();
        if (State is RoutingState.Running or RoutingState.Starting)
        {
            Cleanup(restoreDefault: true);
            SetState(RoutingState.Stopped, "Waiting for audio devices...");
        }

        await StartWithRetryAsync();
    }

    private void CancelStartRetry()
    {
        var retry = _startRetry;
        _startRetry = null;
        if (retry is null)
        {
            return;
        }

        try
        {
            retry.Cancel();
        }
        catch
        {
            // Already cancelled or disposed.
        }
    }

    public void Suspend()
    {
        CancelStartRetry();
        _suspendRequested = true;
        Cleanup(restoreDefault: true);
        _settings.RoutingEnabled = false;
        _store.Save(_settings);
        _userStopped = true;
        SetState(RoutingState.Stopped, "DSP Bypassed");
    }

    public void StopForExit()
    {
        if (_exitHandled)
        {
            return;
        }

        _exitHandled = true;
        CancelStartRetry();
        _suspendRequested = true;
        try
        {
            Cleanup(restoreDefault: true);
        }
        catch
        {
            // Closing must never throw.
        }
    }

    private void StartCore()
    {
        var cableInputDevice = DeviceManager.FindRecordingDeviceContaining("CABLE Output");
        if (cableInputDevice < 0)
        {
            throw new CableMissingException();
        }

        // The app only records the virtual cable, never the microphone; the log
        // shows this so a bug report can rule the mic out.
        Log.Info($"Capture device: '{DeviceManager.GetRecordingDevices().FirstOrDefault(d => d.Index == cableInputDevice)?.Name ?? "unknown"}' (index {cableInputDevice})");

        var defaultName = DeviceManager.GetDefaultPlaybackName();
        var realOutput = DeviceManager.ResolvePlaybackDevice(_settings.RealOutputDeviceName, defaultName)
                         ?? throw new InvalidOperationException("No playback device found.");
        if (DeviceManager.IsVirtualCable(realOutput.Name))
        {
            throw new InvalidOperationException("No real speakers found. Select another playback device.");
        }

        var format = new WaveFormat(SampleRate, BitsPerSample, Channels);
        var buffer = new BufferedWaveProvider(format)
        {
            BufferDuration = TimeSpan.FromMilliseconds(500),
            DiscardOnBufferOverflow = true,
            ReadFully = true
        };

        // Short blocks keep the delay low. Four blocks still leave one block
        // of spare time in the queue, so a late callback does not make a click.
        var output = new WaveOutEvent
        {
            DeviceNumber = realOutput.Index,
            DesiredLatency = 30,
            NumberOfBuffers = 4
        };
        output.Init(buffer);

        var dsp = new DspChain(SampleRate);
        foreach (var key in AppSettings.SliderKeys)
        {
            dsp.SetParameter(key, _settings.GetValue(key));
        }
        dsp.SetEqGains(_settings.EqBands);

        dsp.Bypass = false;
        dsp.LevelMatch = _settings.LevelMatch;
        dsp.Reset();

        var capture = new WaveInEvent
        {
            DeviceNumber = cableInputDevice,
            WaveFormat = format,
            BufferMilliseconds = 5,
            NumberOfBuffers = 4
        };
        capture.DataAvailable += OnDataAvailable;

        lock (_sync)
        {
            _dsp = dsp;
            _buffer = buffer;
            _output = output;
            _capture = capture;
        }

        try
        {
            output.Play();
            capture.StartRecording();
        }
        catch (Exception ex)
        {
            Cleanup(restoreDefault: false);
            throw new InvalidOperationException(
                "Could not start audio. Set CABLE Output and the playback device to 48 kHz, 24-bit stereo. " + ex.Message,
                ex);
        }

        if (_suspendRequested)
        {
            Cleanup(restoreDefault: false);
            return;
        }

        var previousId = PolicyConfig.GetDefaultRenderEndpointId();
        if (string.IsNullOrWhiteSpace(previousId))
        {
            Cleanup(restoreDefault: false);
            throw new InvalidOperationException("Could not read the current playback device.");
        }

        var previousName = PolicyConfig.GetRenderEndpointName(previousId);
        var cableId = PrepareCableEndpoint();
        if (string.IsNullOrWhiteSpace(cableId))
        {
            Cleanup(restoreDefault: false);
            throw new InvalidOperationException("The VB-Cable Input playback device was not found.");
        }

        // Restore the speaker EQ Tray uses, not a stale previous default. Turning
        // EQ Tray off then brings sound back on the speaker the user picked.
        var previousIsReal = !string.IsNullOrWhiteSpace(previousId)
                             && previousName is not null
                             && !DeviceManager.IsVirtualCable(previousName);
        var restoreId = PolicyConfig.FindRenderEndpointId(realOutput.Name);
        var restoreName = realOutput.Name;
        if (string.IsNullOrWhiteSpace(restoreId))
        {
            restoreId = previousIsReal ? previousId : null;
            restoreName = previousIsReal ? previousName : null;
        }

        Log.Info($"Routing speaker '{realOutput.Name}' through cable '{cableId}'");

        _settings.OriginalDefaultDeviceId = restoreId;
        _settings.OriginalDefaultDeviceName = restoreName;
        _settings.RealOutputDeviceName = realOutput.Name;
        _settings.RoutingEnabled = true;
        _store.Save(_settings);

        if (!string.Equals(previousId, cableId, StringComparison.OrdinalIgnoreCase))
        {
            if (!PolicyConfig.SetDefaultRender(cableId))
            {
                _settings.OriginalDefaultDeviceId = null;
                _settings.OriginalDefaultDeviceName = null;
                _store.Save(_settings);
                Cleanup(restoreDefault: false);
                throw new InvalidOperationException("Windows did not allow switching the default playback device.");
            }
        }

        if (_suspendRequested)
        {
            Cleanup(restoreDefault: true);
            return;
        }

        // The cable is now the default device. Boost the speaker to 100% and set
        // the cable to the level the user normally uses. The cable slider is then
        // the single volume control, and turning off copies its level back.
        StartVolumeSync(cableId, realOutput.Name, dsp);

        SetState(RoutingState.Running, "DSP Active");
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0)
        {
            return;
        }

        lock (_sync)
        {
            var buffer = _buffer;
            var dsp = _dsp;
            if (buffer is null || dsp is null)
            {
                return;
            }

            var frameSize = BytesPerSample * Channels;
            var sampleCount = e.BytesRecorded / frameSize * Channels;
            if (sampleCount == 0)
            {
                return;
            }

            var byteCount = sampleCount * BytesPerSample;
            if (_bytes.Length < byteCount)
            {
                _bytes = new byte[byteCount];
            }

            if (_samples.Length < sampleCount)
            {
                _samples = new float[sampleCount];
            }

            var input = e.Buffer;
            for (var i = 0; i < sampleCount; i++)
            {
                var offset = i * BytesPerSample;
                var value = input[offset]
                            | (input[offset + 1] << 8)
                            | ((sbyte)input[offset + 2] << 16);
                _samples[i] = value * (1f / 8388608f);
            }

            dsp.Process(_samples, sampleCount / Channels);

            for (var i = 0; i < sampleCount; i++)
            {
                var value = (int)MathF.Round(_samples[i] * 8388608f);
                value = Math.Clamp(value, -8388608, 8388607);
                var offset = i * BytesPerSample;
                _bytes[offset] = (byte)value;
                _bytes[offset + 1] = (byte)(value >> 8);
                _bytes[offset + 2] = (byte)(value >> 16);
            }

            buffer.AddSamples(_bytes, 0, byteCount);
        }
    }

    /// <summary>
    /// The Windows volume slider moves the cable, but VB-Cable does not attenuate
    /// its stream, so the level has to be applied in the DSP. The speaker stays at
    /// 100% and the cable level becomes the master gain. Turning routing off copies
    /// the cable level to the speaker, so the percentage matches.
    /// </summary>
    private void StartVolumeSync(string cableId, string speakerName, DspChain dsp)
    {
        MMDeviceEnumerator? enumerator = null;
        MMDevice? cable = null;
        MMDevice? speaker = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            cable = enumerator.GetDevice(cableId);
            speaker = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                .FirstOrDefault(device => !DeviceManager.IsVirtualCable(device.FriendlyName)
                    && (string.Equals(device.FriendlyName, speakerName, StringComparison.OrdinalIgnoreCase)
                        || device.FriendlyName.Contains(speakerName, StringComparison.OrdinalIgnoreCase)
                        || speakerName.Contains(device.FriendlyName, StringComparison.OrdinalIgnoreCase)));

            var cableVolume = cable.AudioEndpointVolume;
            var speakerVolume = speaker?.AudioEndpointVolume;
            var speakerLevel = speakerVolume?.MasterVolumeLevelScalar;

            var level = _settings.SpeakerLevelBeforeBoost
                        ?? speakerLevel
                        ?? cableVolume.MasterVolumeLevelScalar;
            level = Math.Clamp(level, 0f, 1f);

            var boosted = false;
            if (speakerVolume is not null)
            {
                try
                {
                    speakerVolume.Mute = false;
                    speakerVolume.MasterVolumeLevelScalar = 1f;
                    boosted = Math.Abs(speakerVolume.MasterVolumeLevelScalar - 1f) < 0.02f;
                }
                catch
                {
                    // Leave the speaker level alone if Windows refuses.
                }
            }

            try
            {
                cableVolume.MasterVolumeLevelScalar = level;
            }
            catch
            {
                // Keep the cable's current level.
            }

            // When the speaker could not be raised to 100%, make up its own level
            // so the cable percentage still means the same loudness.
            var makeup = boosted
                ? 1f
                : Math.Clamp(1f / Math.Max(speakerLevel ?? level, 0.05f), 1f, 8f);

            _settings.SpeakerLevelBeforeBoost = level;
            _store.Save(_settings);
            dsp.SetMasterGain(Math.Clamp(level * makeup, 0f, 8f));
            StartVolumeMonitor(cableId, dsp, makeup);
        }
        catch
        {
            // Volume setup is best effort; audio must keep working.
        }
        finally
        {
            speaker?.Dispose();
            cable?.Dispose();
            enumerator?.Dispose();
        }
    }

    /// <summary>
    /// VB-Cable ignores its own endpoint volume and mute, so watch the Windows
    /// volume of the cable and turn it into the DSP master gain. This makes the
    /// volume keys and the taskbar slider work while EQ Tray is on.
    /// </summary>
    private void StartVolumeMonitor(string cableId, DspChain dsp, float makeup)
    {
        StopVolumeMonitor();

        var monitor = new Thread(() => VolumeMonitorLoop(cableId, dsp, makeup))
        {
            IsBackground = true,
            Name = "EQTray.VolumeMonitor"
        };
        _volumeMonitor = monitor;
        monitor.Start();
    }

    private void VolumeMonitorLoop(string cableId, DspChain dsp, float makeup)
    {
        MMDeviceEnumerator? enumerator = null;
        MMDevice? cable = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            cable = enumerator.GetDevice(cableId);
            var volume = cable.AudioEndpointVolume;
            var savedLevel = _settings.SpeakerLevelBeforeBoost ?? 1f;
            var lastSave = DateTime.MinValue;

            while (!_volumeMonitorStop)
            {
                float level;
                bool mute;
                try
                {
                    level = volume.MasterVolumeLevelScalar;
                    mute = volume.Mute;
                }
                catch
                {
                    return;
                }

                dsp.SetMasterGain(mute ? 0f : Math.Clamp(level * makeup, 0f, 8f));

                if (Math.Abs(level - savedLevel) > 0.005f
                    && (DateTime.UtcNow - lastSave).TotalMilliseconds > 700)
                {
                    savedLevel = level;
                    lastSave = DateTime.UtcNow;
                    _settings.SpeakerLevelBeforeBoost = level;
                    _store.Save(_settings);
                }

                Thread.Sleep(150);
            }
        }
        catch
        {
            // The cable may disappear; routing reports that on its own.
        }
        finally
        {
            cable?.Dispose();
            enumerator?.Dispose();
        }
    }

    private void StopVolumeMonitor()
    {
        _volumeMonitorStop = true;
        var monitor = _volumeMonitor;
        _volumeMonitor = null;
        if (monitor is not null)
        {
            monitor.Join(400);
        }

        _volumeMonitorStop = false;
    }

    private void Cleanup(bool restoreDefault)
    {
        StopVolumeMonitor();

        WaveInEvent? capture;
        WaveOutEvent? output;

        lock (_sync)
        {
            capture = _capture;
            output = _output;
            _capture = null;
            _output = null;
            _buffer = null;
            _dsp = null;
        }

        if (capture is not null)
        {
            capture.DataAvailable -= OnDataAvailable;
            try
            {
                capture.StopRecording();
            }
            catch
            {
                // Already stopped.
            }

            capture.Dispose();
        }

        if (output is not null)
        {
            try
            {
                output.Stop();
            }
            catch
            {
                // Already stopped.
            }

            output.Dispose();
        }

        if (restoreDefault)
        {
            RestoreDefaultPlayback();
        }
    }

    private void RestoreDefaultPlayback()
    {
        var savedId = _settings.OriginalDefaultDeviceId;
        var cableLevel = TryReadCableLevel(out var cableMute);

        if (!string.IsNullOrWhiteSpace(savedId) && TryRestoreDefault(savedId, cableLevel, cableMute))
        {
            return;
        }

        // The saved speaker may be gone (unplugged or powered off). Fall back to
        // the speaker EQ Tray used, so sound always comes back.
        var fallbackId = !string.IsNullOrWhiteSpace(_settings.RealOutputDeviceName)
            ? PolicyConfig.FindRenderEndpointId(_settings.RealOutputDeviceName)
            : null;
        fallbackId ??= PolicyConfig.GetRenderEndpoints()
            .FirstOrDefault(endpoint => !DeviceManager.IsVirtualCable(endpoint.Name))
            .Id;

        if (!string.IsNullOrWhiteSpace(fallbackId)
            && !string.Equals(fallbackId, savedId, StringComparison.OrdinalIgnoreCase))
        {
            TryRestoreDefault(fallbackId, cableLevel, cableMute);
        }
    }

    private static float? TryReadCableLevel(out bool mute)
    {
        mute = false;
        try
        {
            var id = PolicyConfig.GetDefaultRenderEndpointId();
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(id);
            var volume = device.AudioEndpointVolume;
            mute = volume.Mute;
            return volume.MasterVolumeLevelScalar;
        }
        catch
        {
            return null;
        }
    }

    private bool TryRestoreDefault(string endpointId, float? level, bool mute)
    {
        // The Windows volume moved to the cable while EQ Tray was on. Give the
        // same percentage to the normal speaker before making it the default.
        if (level.HasValue)
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var device = enumerator.GetDevice(endpointId);
                var volume = device.AudioEndpointVolume;
                volume.Mute = false;
                volume.MasterVolumeLevelScalar = Math.Clamp(level.Value, 0f, 1f);
                volume.Mute = mute;
            }
            catch
            {
                // The endpoint may not expose a volume; restore the default anyway.
            }
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            PolicyConfig.SetDefaultRender(endpointId);
            Thread.Sleep(150);

            var currentId = PolicyConfig.GetDefaultRenderEndpointId();
            var currentName = currentId is null ? null : PolicyConfig.GetRenderEndpointName(currentId);
            if (currentName is not null && !DeviceManager.IsVirtualCable(currentName))
            {
                _settings.OriginalDefaultDeviceId = null;
                _settings.OriginalDefaultDeviceName = null;
                _settings.SpeakerLevelBeforeBoost = null;
                _store.Save(_settings);
                return true;
            }
        }

        return false;
    }

    private void SetState(RoutingState state, string text)
    {
        lock (_stateLock)
        {
            _state = state;
            _statusText = text;
        }

        Log.Info($"Routing {state}: {text}");
        Raise(StatusChanged);
    }

    private void Raise(EventHandler? handler)
    {
        if (handler is null)
        {
            return;
        }

        var context = _uiContext;
        if (context is not null)
        {
            context.Post(_ => handler(this, EventArgs.Empty), null);
        }
        else
        {
            handler(this, EventArgs.Empty);
        }
    }

    private sealed class CableMissingException : Exception
    {
    }
}
