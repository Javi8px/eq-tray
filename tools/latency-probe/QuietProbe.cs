using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

/// <summary>
/// Measures the delay EQ Tray adds with a quiet tone and a digital loopback
/// recording of the speaker. The speaker is set to 1% for the test and put back
/// afterwards. The tone is detected by its frequency, so other sounds do not
/// confuse the result.
/// </summary>
internal static class QuietProbe
{
    private const int Rate = 48000;
    private const int Channels = 2;
    private const int ToneHz = 4000;
    private const float Amplitude = 0.10f;

    public static void Run()
    {
        var speakerDevice = FindSpeaker();
        var cableDevice = FindCable();
        Console.WriteLine($"Speaker: {speakerDevice.Name} (WaveOut {speakerDevice.Index})");
        Console.WriteLine($"Cable:   {cableDevice.Name} (WaveOut {cableDevice.Index})");

        using var enumerator = new MMDeviceEnumerator();
        using var speaker = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .FirstOrDefault(d => !IsCable(d.FriendlyName))
            ?? throw new InvalidOperationException("No speaker found.");
        using var cable = FindCableEndpoint(enumerator)
            ?? throw new InvalidOperationException("No cable endpoint found.");

        var speakerVolume = speaker.AudioEndpointVolume;
        var cableVolume = cable.AudioEndpointVolume;
        var oldSpeakerLevel = speakerVolume.MasterVolumeLevelScalar;
        var oldSpeakerMute = speakerVolume.Mute;
        var oldCableLevel = cableVolume.MasterVolumeLevelScalar;
        var oldCableMute = cableVolume.Mute;

        try
        {
            speakerVolume.Mute = false;
            speakerVolume.MasterVolumeLevelScalar = 0.01f;
            cableVolume.Mute = false;
            cableVolume.MasterVolumeLevelScalar = 1f;

            var testLevel = speakerVolume.MasterVolumeLevelScalar;
            Console.WriteLine($"Speaker volume for the test: {testLevel:P0}");
            if (testLevel > 0.05f)
            {
                Console.WriteLine("The speaker volume did not go down. Test cancelled.");
                return;
            }

            var watch = Stopwatch.StartNew();
            using var recorder = new LoopbackRecorder(speaker, watch);
            recorder.Start();
            Thread.Sleep(300);
            Console.WriteLine($"Loopback: {speaker.FriendlyName} ({recorder.Format})");

            var format = new WaveFormat(Rate, 16, Channels);
            var direct = Measure(recorder, watch, format, speakerDevice.Index, "Direct to speaker");
            var through = Measure(recorder, watch, format, cableDevice.Index, "Through EQ Tray");

            if (!double.IsNaN(direct) && !double.IsNaN(through))
            {
                Console.WriteLine();
                Console.WriteLine($"EQ Tray adds about {through - direct:F0} ms.");
            }
        }
        finally
        {
            try
            {
                speakerVolume.MasterVolumeLevelScalar = oldSpeakerLevel;
                speakerVolume.Mute = oldSpeakerMute;
                cableVolume.MasterVolumeLevelScalar = oldCableLevel;
                cableVolume.Mute = oldCableMute;
            }
            catch
            {
                // Put back what Windows allows.
            }
        }
    }

    /// <summary>
    /// Plays a steady, quiet tone through the cable for 20 seconds and counts
    /// gaps in the speaker loopback. A gap means the audio queue ran empty.
    /// </summary>
    public static void RunGaps()
    {
        using var enumerator = new MMDeviceEnumerator();
        using var speaker = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .FirstOrDefault(d => !IsCable(d.FriendlyName))
            ?? throw new InvalidOperationException("No speaker found.");
        using var cable = FindCableEndpoint(enumerator)
            ?? throw new InvalidOperationException("No cable endpoint found.");

        var speakerVolume = speaker.AudioEndpointVolume;
        var cableVolume = cable.AudioEndpointVolume;
        var oldSpeakerLevel = speakerVolume.MasterVolumeLevelScalar;
        var oldSpeakerMute = speakerVolume.Mute;
        var oldCableLevel = cableVolume.MasterVolumeLevelScalar;
        var oldCableMute = cableVolume.Mute;

        try
        {
            speakerVolume.Mute = false;
            speakerVolume.MasterVolumeLevelScalar = 0.01f;

            if (speakerVolume.MasterVolumeLevelScalar > 0.05f)
            {
                Console.WriteLine("The speaker volume did not go down. Test cancelled.");
                return;
            }

            Console.WriteLine($"Speaker volume for the test: {speakerVolume.MasterVolumeLevelScalar:P0}, cable volume stays at {cableVolume.MasterVolumeLevelScalar:P0}");

            var watch = Stopwatch.StartNew();
            using var recorder = new LoopbackRecorder(speaker, watch);
            recorder.Start();
            Thread.Sleep(300);

            var format = new WaveFormat(Rate, 16, Channels);
            PlayGaps(recorder, format, FindSpeaker().Index, "Direct to speaker");
            PlayGaps(recorder, format, FindCable().Index, "Through EQ Tray");
        }
        finally
        {
            try
            {
                speakerVolume.MasterVolumeLevelScalar = oldSpeakerLevel;
                speakerVolume.Mute = oldSpeakerMute;
                cableVolume.MasterVolumeLevelScalar = oldCableLevel;
                cableVolume.Mute = oldCableMute;
            }
            catch
            {
                // Put back what Windows allows.
            }
        }
    }

    public static void PrintVolumes()
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            try
            {
                Console.WriteLine($"{device.FriendlyName}: {device.AudioEndpointVolume.MasterVolumeLevelScalar:P0}, mute {device.AudioEndpointVolume.Mute}");
            }
            finally
            {
                device.Dispose();
            }
        }
    }

    private static void PlayGaps(LoopbackRecorder recorder, WaveFormat format, int device, string label)
    {
        var payload = BuildSteadyTone(20, 0.3f);
        var provider = new BufferedWaveProvider(format)
        {
            BufferDuration = TimeSpan.FromSeconds(22),
            DiscardOnBufferOverflow = true,
            ReadFully = true
        };
        provider.AddSamples(payload, 0, payload.Length);

        using var playback = new WaveOutEvent
        {
            DeviceNumber = device,
            DesiredLatency = 60,
            NumberOfBuffers = 3
        };
        playback.Init(provider);
        playback.Play();
        Console.WriteLine($"{label}: quiet 1 kHz tone for 20 seconds...");
        Thread.Sleep(20000);
        playback.Stop();

        recorder.CountGaps(19, out var gaps, out var longestMs, out var blocksLow, out var amplitude);
        Console.WriteLine($"  level {amplitude:F5}, gaps {gaps}, longest {longestMs:F0} ms, low blocks {blocksLow}");
        Thread.Sleep(400);
    }

    private static MMDevice? FindCableEndpoint(MMDeviceEnumerator enumerator)
    {
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        return devices.FirstOrDefault(d => d.FriendlyName.Contains("EQ Tray", StringComparison.OrdinalIgnoreCase))
               ?? devices.FirstOrDefault(d => d.FriendlyName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)
                                             || d.FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase));
    }

    private static double Measure(LoopbackRecorder recorder, Stopwatch watch, WaveFormat format, int device, string label)
    {
        var results = new List<double>();
        const int trials = 10;

        for (var trial = 0; trial < trials; trial++)
        {
            var payload = BuildBurst();
            var provider = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromSeconds(3),
                DiscardOnBufferOverflow = true,
                ReadFully = true
            };
            provider.AddSamples(payload, 0, payload.Length);

            using var playback = new WaveOutEvent
            {
                DeviceNumber = device,
                DesiredLatency = 60,
                NumberOfBuffers = 3
            };

            playback.Init(provider);
            var mark = recorder.TotalSamples;
            var start = watch.Elapsed.TotalSeconds;
            playback.Play();
            Thread.Sleep(1400);
            playback.Stop();

            var onset = recorder.FindOnset(mark, 1.3, out var peak, out var noise);
            if (onset.HasValue)
            {
                results.Add((onset.Value - start) * 1000);
            }
            else if (trial < 3)
            {
                Console.WriteLine($"  {label} miss: peak {peak:F5}, noise {noise:F5}");
            }

            Thread.Sleep(200);
        }

        if (results.Count == 0)
        {
            Console.WriteLine($"{label}: no tone found");
            return double.NaN;
        }

        results.Sort();
        var median = results[results.Count / 2];
        var list = string.Join(", ", results.Select(r => r.ToString("F0")));
        Console.WriteLine($"{label}: {results.Count}/{trials} found, {list} ms, median {median:F0} ms");
        return median;
    }

    private static byte[] BuildBurst()
    {
        const int leadMs = 100;
        const int toneMs = 150;
        const int tailMs = 900;
        var frames = (leadMs + toneMs + tailMs) * Rate / 1000;
        var data = new byte[frames * Channels * 2];
        var lead = leadMs * Rate / 1000;
        var tone = toneMs * Rate / 1000;

        for (var i = 0; i < tone; i++)
        {
            var ramp = i < 480 ? i / 480f : i > tone - 480 ? (tone - i) / 480f : 1f;
            var value = MathF.Sin(2 * MathF.PI * ToneHz * i / Rate) * Amplitude * ramp;
            var sample = (short)Math.Clamp(value * 32767f, short.MinValue, short.MaxValue);
            var offset = (lead + i) * Channels * 2;
            BitConverter.GetBytes(sample).CopyTo(data, offset);
            BitConverter.GetBytes(sample).CopyTo(data, offset + 2);
        }

        return data;
    }

    private static byte[] BuildSteadyTone(int seconds, float amplitude)
    {
        var frames = seconds * Rate;
        var data = new byte[frames * Channels * 2];
        for (var i = 0; i < frames; i++)
        {
            var ramp = i < 480 ? i / 480f : 1f;
            var value = MathF.Sin(2 * MathF.PI * 1000f * i / Rate) * amplitude * ramp;
            var sample = (short)Math.Clamp(value * 32767f, short.MinValue, short.MaxValue);
            var offset = i * Channels * 2;
            BitConverter.GetBytes(sample).CopyTo(data, offset);
            BitConverter.GetBytes(sample).CopyTo(data, offset + 2);
        }

        return data;
    }

    private static (int Index, string Name) FindSpeaker()
    {
        for (var i = 0; i < WaveOut.DeviceCount; i++)
        {
            var name = WaveOut.GetCapabilities(i).ProductName;
            if (!IsCable(name) && name.Contains("EDIFIER", StringComparison.OrdinalIgnoreCase))
            {
                return (i, name);
            }
        }

        for (var i = 0; i < WaveOut.DeviceCount; i++)
        {
            var name = WaveOut.GetCapabilities(i).ProductName;
            if (!IsCable(name))
            {
                return (i, name);
            }
        }

        throw new InvalidOperationException("No speaker found.");
    }

    private static (int Index, string Name) FindCable()
    {
        for (var i = 0; i < WaveOut.DeviceCount; i++)
        {
            var name = WaveOut.GetCapabilities(i).ProductName;
            if (IsCable(name))
            {
                return (i, name);
            }
        }

        throw new InvalidOperationException("No cable found.");
    }

    private static bool IsCable(string name) =>
        name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)
        || name.Contains("CABLE", StringComparison.OrdinalIgnoreCase)
        || name.Contains("EQ Tray", StringComparison.OrdinalIgnoreCase);

    private sealed class LoopbackRecorder : IDisposable
    {
        private readonly WasapiLoopbackCapture _capture;
        private readonly Stopwatch _watch;
        private readonly object _gate = new();
        private readonly List<float> _samples = new();
        private readonly List<(long End, double Time)> _chunks = new();
        private long _total;
        private int _bytesPerSample;
        private int _channels;
        private bool _isFloat;

        public LoopbackRecorder(MMDevice device, Stopwatch watch)
        {
            _watch = watch;
            _capture = new WasapiLoopbackCapture(device);
            _channels = _capture.WaveFormat.Channels;
            _bytesPerSample = _capture.WaveFormat.BitsPerSample / 8;
            _isFloat = _capture.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
            _capture.DataAvailable += OnData;
        }

        public string Format => $"{_capture.WaveFormat.SampleRate} Hz, {_channels} ch, {_bytesPerSample * 8}-bit";

        public long TotalSamples
        {
            get
            {
                lock (_gate)
                {
                    return _total;
                }
            }
        }

        public void Start() => _capture.StartRecording();

        /// <summary>
        /// Finds the start of the 4 kHz tone with a short block scan. The tone is
        /// looked for by frequency, so speech and music do not hide it.
        /// </summary>
        public double? FindOnset(long mark, double windowSeconds, out float peak, out float noise)
        {
            peak = 0;
            noise = 0;

            lock (_gate)
            {
                var rate = _capture.WaveFormat.SampleRate;
                var from = (int)Math.Min(mark, _samples.Count);
                var to = (int)Math.Min(_samples.Count, from + (long)(windowSeconds * rate));
                var block = rate / 200; // 5 ms

                if (to - from < block * 8)
                {
                    return null;
                }

                for (var i = from; i < to; i++)
                {
                    var value = MathF.Abs(_samples[i]);
                    if (value > peak)
                    {
                        peak = value;
                    }
                }

                var blocks = new List<(int Start, double Tone)>();
                for (var start = from; start + block <= to; start += block)
                {
                    blocks.Add((start, ToneAmplitude(_samples, start, block, rate, ToneHz)));
                }

                var magnitudes = blocks.Select(b => b.Tone).OrderBy(v => v).ToList();
                var floor = magnitudes[(int)(magnitudes.Count * 0.2)];
                var max = magnitudes[^1];
                noise = (float)floor;
                var threshold = Math.Max(max * 0.2, floor * 6);

                var run = 0;
                var found = -1;
                for (var i = 0; i < blocks.Count; i++)
                {
                    if (blocks[i].Tone > threshold)
                    {
                        if (++run >= 2)
                        {
                            found = blocks[i - 1].Start;
                            break;
                        }
                    }
                    else
                    {
                        run = 0;
                    }
                }

                if (found < 0 || max < 1e-5)
                {
                    return null;
                }

                // Step back to the first quiet sample before the tone.
                var rawThreshold = Math.Max(peak * 0.2f, noise * 3f);
                var onsetIndex = found;
                var searchFrom = Math.Max(from, found - block * 2);
                for (var i = searchFrom; i < to; i++)
                {
                    if (MathF.Abs(_samples[i]) > rawThreshold)
                    {
                        onsetIndex = i;
                        break;
                    }
                }

                foreach (var chunk in _chunks)
                {
                    if (chunk.End > onsetIndex)
                    {
                        return chunk.Time - (chunk.End - onsetIndex) / (double)rate;
                    }
                }

                return null;
            }
        }

        public void CountGaps(double seconds, out int gaps, out double longestMs, out int lowBlocks, out double amplitude)
        {
            gaps = 0;
            longestMs = 0;
            lowBlocks = 0;
            amplitude = 0;

            lock (_gate)
            {
                var rate = _capture.WaveFormat.SampleRate;
                var block = rate / 200; // 5 ms
                var count = Math.Min(_samples.Count, (int)(seconds * rate));
                var from = Math.Max(0, _samples.Count - count);

                var levels = new List<double>();
                for (var start = from; start + block <= _samples.Count; start += block)
                {
                    levels.Add(ToneAmplitude(_samples, start, block, rate, 1000));
                }

                if (levels.Count < 10)
                {
                    return;
                }

                amplitude = levels.Max();
                if (amplitude < 1e-6)
                {
                    return;
                }

                var threshold = amplitude * 0.15;
                var first = levels.FindIndex(level => level > threshold);
                var last = levels.FindLastIndex(level => level > threshold);
                if (first < 0 || last <= first)
                {
                    return;
                }

                var run = 0;
                var longestRun = 0;
                for (var i = first; i <= last; i++)
                {
                    if (levels[i] <= threshold)
                    {
                        run++;
                    }
                    else
                    {
                        if (run >= 2)
                        {
                            gaps++;
                            longestRun = Math.Max(longestRun, run);
                        }

                        run = 0;
                    }
                }

                if (run >= 2)
                {
                    gaps++;
                    longestRun = Math.Max(longestRun, run);
                }

                for (var i = first; i <= last; i++)
                {
                    if (levels[i] <= threshold)
                    {
                        lowBlocks++;
                    }
                }

                longestMs = longestRun * 5.0;
            }
        }

        private static double ToneAmplitude(List<float> samples, int start, int count, int rate, int frequency)
        {
            double real = 0;
            double imaginary = 0;
            for (var i = 0; i < count; i++)
            {
                var angle = 2 * Math.PI * frequency * (start + i) / rate;
                var value = samples[start + i];
                real += value * Math.Cos(angle);
                imaginary += value * Math.Sin(angle);
            }

            return 2.0 / count * Math.Sqrt(real * real + imaginary * imaginary);
        }

        private void OnData(object? sender, WaveInEventArgs e)
        {
            var frames = e.BytesRecorded / (_bytesPerSample * _channels);
            lock (_gate)
            {
                for (var f = 0; f < frames; f++)
                {
                    float sum = 0;
                    for (var c = 0; c < _channels; c++)
                    {
                        var offset = (f * _channels + c) * _bytesPerSample;
                        sum += _bytesPerSample switch
                        {
                            4 when _isFloat => BitConverter.ToSingle(e.Buffer, offset),
                            4 => BitConverter.ToInt32(e.Buffer, offset) / 2147483648f,
                            3 => ((e.Buffer[offset] | (e.Buffer[offset + 1] << 8) | ((sbyte)e.Buffer[offset + 2] << 16)) / 8388608f),
                            2 => BitConverter.ToInt16(e.Buffer, offset) / 32768f,
                            _ => 0f
                        };
                    }

                    _samples.Add(sum / _channels);
                }

                _total += frames;
                _chunks.Add((_total, _watch.Elapsed.TotalSeconds));
                if (_chunks.Count > 240)
                {
                    _chunks.RemoveAt(0);
                }
            }
        }

        public void Dispose()
        {
            _capture.DataAvailable -= OnData;
            try
            {
                _capture.StopRecording();
            }
            catch
            {
                // Already stopped.
            }

            _capture.Dispose();
        }
    }
}
