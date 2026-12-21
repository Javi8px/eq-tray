using System.Diagnostics;
using NAudio.Wave;

// Measures the delay EQ Tray adds. The same click is played twice:
//   1. straight to the speaker (reference)
//   2. into CABLE Input, so EQ Tray records it, processes it and plays it to the speaker
// A microphone records both. The difference between the two arrival times is the
// delay that EQ Tray adds. The microphone, the speaker and the air are in both
// measurements, so they cancel out.
//
// Usage:
//   dotnet run -- --playback <cableIndex> <speakerIndex> --capture <micIndex>

const int Rate = 48000;
const int Channels = 2;

var cableIndex = 0;
var speakerIndex = 1;
var micIndex = 0;

for (var i = 0; i < args.Length - 1; i++)
{
    switch (args[i])
    {
        case "--playback":
            cableIndex = int.Parse(args[++i]);
            speakerIndex = int.Parse(args[++i]);
            break;
        case "--capture":
            micIndex = int.Parse(args[++i]);
            break;
    }
}

if (args.Contains("--volumes"))
{
    QuietProbe.PrintVolumes();
    return;
}

if (args.Contains("--gaps"))
{
    QuietProbe.RunGaps();
    return;
}

if (args.Contains("--quiet"))
{
    QuietProbe.Run();
    return;
}

var format = new WaveFormat(Rate, 16, Channels);
Console.WriteLine($"Cable playback {cableIndex}, speaker {speakerIndex}, microphone {micIndex}");

var watch = Stopwatch.StartNew();
using var microphone = new Microphone(micIndex, watch);

if (args.Contains("--single"))
{
    // Digital check: the recorder is CABLE Output, so the click goes in and comes
    // out of the cable with no microphone and no speaker in the path.
    Measure(cableIndex, 0.9f, "Cable round trip");
}
else
{
    var direct = Measure(speakerIndex, 0.9f, "Direct to speaker");
    var through = Measure(cableIndex, 0.9f, "Through EQ Tray");

    if (!double.IsNaN(direct) && !double.IsNaN(through))
    {
        Console.WriteLine();
        Console.WriteLine($"EQ Tray adds about {through - direct:F0} ms.");
    }
}

double Measure(int deviceNumber, float amplitude, string label)
{
    var results = new List<double>();
    const int trials = 12;

    for (var trial = 0; trial < trials; trial++)
    {
        microphone.Reset();

        var payload = BuildClick(amplitude);
        var provider = new BufferedWaveProvider(format)
        {
            BufferDuration = TimeSpan.FromSeconds(3),
            DiscardOnBufferOverflow = true,
            ReadFully = true
        };

        using var playback = new WaveOutEvent
        {
            DeviceNumber = deviceNumber,
            DesiredLatency = 60,
            NumberOfBuffers = 3
        };

        playback.Init(provider);
        playback.Play();
        var playedAt = watch.Elapsed.TotalSeconds;
        provider.AddSamples(payload, 0, payload.Length);

        // The click starts 100 ms into the buffer; look for it in the next 600 ms.
        var expected = playedAt + 0.100;
        var hit = microphone.Scan(expected - 0.050, expected + 0.600);

        playback.Stop();

        if (hit.Heard)
        {
            results.Add((hit.Onset - expected) * 1000);
        }
        else if (trial < 2)
        {
            Console.WriteLine($"  miss: peak {hit.Peak:F3}, noise {hit.Noise:F3}");
        }

        Thread.Sleep(500);
    }

    if (results.Count == 0)
    {
        Console.WriteLine($"{label}: no click was heard by the microphone");
        return double.NaN;
    }

    results.Sort();
    var median = results[results.Count / 2];
    Console.WriteLine(
        $"{label}: {results.Count}/{trials} heard, {string.Join(", ", results.Select(r => r.ToString("F0")))} ms, median {median:F0} ms");
    return median;
}

static byte[] BuildClick(float amplitude)
{
    const int leadMs = 100;
    const int clickMs = 80;
    const int tailMs = 700;
    var frames = (leadMs + clickMs + tailMs) * Rate / 1000;
    var data = new byte[frames * 4];
    var lead = leadMs * Rate / 1000;
    var click = clickMs * Rate / 1000;
    var random = new Random(7);

    // A tone burst is easier to hear over room noise than plain noise.
    for (var i = 0; i < click; i++)
    {
        var attack = i < 144 ? i / 144f : 1f;
        var release = i > click - 288 ? (click - i) / 288f : 1f;
        var tone = MathF.Sin(2 * MathF.PI * 1000f * i / Rate);
        var noise = (float)(random.NextDouble() * 0.3 - 0.15);
        var value = (tone + noise) * amplitude * attack * release;
        var sample = (short)Math.Clamp(value * 32000, short.MinValue, short.MaxValue);
        var offset = (lead + i) * 4;
        BitConverter.GetBytes(sample).CopyTo(data, offset);
        BitConverter.GetBytes(sample).CopyTo(data, offset + 2);
    }

    return data;
}

internal readonly record struct Hit(bool Heard, double Onset, float Peak, float Noise);

internal sealed class Microphone : IDisposable
{
    private readonly WaveInEvent _recorder;
    private readonly List<short> _samples = new();
    private readonly object _gate = new();
    private readonly int _channels;
    private readonly int _rate;
    private readonly Stopwatch _watch;
    private double _resetAt;

    public Microphone(int device, Stopwatch watch)
    {
        _watch = watch;

        var candidates = new[]
        {
            new WaveFormat(48000, 16, 1),
            new WaveFormat(44100, 16, 1),
            new WaveFormat(48000, 16, 2),
            new WaveFormat(44100, 16, 2)
        };

        WaveInEvent? recorder = null;
        WaveFormat? chosen = null;
        foreach (var candidate in candidates)
        {
            var probe = new WaveInEvent
            {
                DeviceNumber = device,
                WaveFormat = candidate,
                BufferMilliseconds = 30,
                NumberOfBuffers = 2
            };

            try
            {
                probe.StartRecording();
                Thread.Sleep(150);
                probe.StopRecording();
                probe.Dispose();

                recorder = new WaveInEvent
                {
                    DeviceNumber = device,
                    WaveFormat = candidate,
                    BufferMilliseconds = 30,
                    NumberOfBuffers = 2
                };
                chosen = candidate;
                break;
            }
            catch
            {
                probe.Dispose();
            }
        }

        if (recorder is null || chosen is null)
        {
            throw new InvalidOperationException("The microphone accepted none of the usual formats.");
        }

        _recorder = recorder;
        _rate = chosen.SampleRate;
        _channels = chosen.Channels;
        Console.WriteLine($"Microphone: {_rate} Hz, {_channels} channel(s)");

        _recorder.DataAvailable += OnData;
        _recorder.StartRecording();
        Thread.Sleep(300);
    }

    public void Reset()
    {
        lock (_gate)
        {
            _samples.Clear();
            // Sample 0 of the new recording is at this point on the clock.
            _resetAt = _watch.Elapsed.TotalSeconds;
        }
    }

    /// <summary>Finds the click between two points in time.</summary>
    public Hit Scan(double fromSeconds, double toSeconds)
    {
        var from = (int)Math.Max(0, (fromSeconds - _resetAt) * _rate);
        var to = (int)Math.Max(0, (toSeconds - _resetAt) * _rate);

        // Wait until the window has been recorded.
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
            {
                if (_samples.Count >= to)
                {
                    break;
                }
            }

            Thread.Sleep(5);
        }

        lock (_gate)
        {
            if (_samples.Count < from + 100)
            {
                return new Hit(false, 0, 0, 0);
            }

            var end = Math.Min(to, _samples.Count);
            var block = _rate / 200; // 5 ms

            if (end - from < block * 4)
            {
                return new Hit(false, 0, 0, 0);
            }

            // The part before the click gives the noise floor.
            double noiseSum = 0;
            var noiseBlocks = 0;
            for (var start = from; start + block <= Math.Min(from + _rate / 20, end); start += block)
            {
                noiseSum += Rms(_samples, start, block);
                noiseBlocks++;
            }

            var noise = noiseBlocks > 0 ? (float)(noiseSum / noiseBlocks) : 0f;
            var peak = 0f;
            for (var i = from; i < end; i++)
            {
                var value = Math.Abs(_samples[i]) / 32768f;
                if (value > peak)
                {
                    peak = value;
                }
            }

            var threshold = Math.Max(0.012f, noise * 5f);

            // Three loud blocks in a row: a click, not a pop.
            var run = 0;
            for (var start = from; start + block <= end; start += block)
            {
                if (Rms(_samples, start, block) > threshold)
                {
                    if (++run >= 3)
                    {
                        var onset = _resetAt + (start - block * 2) / (double)_rate;
                        return new Hit(true, onset, peak, noise);
                    }
                }
                else
                {
                    run = 0;
                }
            }

            return new Hit(false, 0, peak, noise);
        }
    }

    private static double Rms(List<short> samples, int start, int count)
    {
        double sum = 0;
        for (var i = start; i < start + count; i++)
        {
            var value = samples[i] / 32768.0;
            sum += value * value;
        }

        return Math.Sqrt(sum / count);
    }

    public void Dispose()
    {
        try
        {
            _recorder.StopRecording();
        }
        catch
        {
            // Already stopped.
        }

        _recorder.Dispose();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var count = e.BytesRecorded / 2;
        lock (_gate)
        {
            for (var i = 0; i < count; i++)
            {
                if (_channels == 1 || i % _channels == 0)
                {
                    _samples.Add(BitConverter.ToInt16(e.Buffer, i * 2));
                }
            }
        }
    }
}
