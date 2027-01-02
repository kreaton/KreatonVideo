using System.Collections.Concurrent;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Text;
using NAudio.Wave;

namespace KreatonVideo.Engine;

/// <summary>The sound of a file, decoded to 48 kHz stereo in a temporary file so that any moment can be read at once.</summary>
public sealed class AudioData : IDisposable
{
    public const int Rate = Mp4Writer.SampleRate;
    public const int PeaksPerSecond = 100;

    readonly MemoryMappedFile? _map;
    readonly MemoryMappedViewAccessor? _view;
    public long Frames { get; }
    /// <summary>The loudest sample of each hundredth of a second, for drawing.</summary>
    public float[] Peaks { get; }

    static readonly ConcurrentDictionary<string, Task<AudioData?>> Cache = new(StringComparer.OrdinalIgnoreCase);
    public static string CacheFolder { get; } = Path.Combine(Path.GetTempPath(), "KreatonVideo", "audio");

    /// <summary>Starts decoding a file, or returns the sound when that has been done. Null when it cannot be read.</summary>
    public static Task<AudioData?> Get(string path) => Cache.GetOrAdd(path, p => Task.Run(() =>
    {
        try { return Decode(p); }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine($"No sound from {p}: {e.Message}");
            Problems[p] = e.Message;
            return null;
        }
    }));

    static readonly ConcurrentDictionary<string, string> Problems = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the sound, trying again when it could not be read before. Returns what is wrong when it still can't.</summary>
    internal static async Task<string?> Require(string path)
    {
        var loading = Get(path);
        if (await loading != null) return null;
        Cache.TryRemove(KeyValuePair.Create(path, loading));        // the file may be back by now
        return await Get(path) != null ? null : $"{Path.GetFileName(path)}: {Problems.GetValueOrDefault(path, "The sound could not be read.")}";
    }

    static AudioData Decode(string path)
    {
        Directory.CreateDirectory(CacheFolder);
        foreach (var old in new DirectoryInfo(CacheFolder).GetFiles())
            if (old.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7)) try { old.Delete(); } catch (IOException) { /* in use */ }

        var file = new FileInfo(path);
        string key = $"{file.FullName.ToLowerInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";
        string pcm = Path.Combine(CacheFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32] + ".pcm");
        if (!File.Exists(pcm))
        {
            string part = pcm + "." + Guid.NewGuid().ToString("N") + ".part";
            using (var reader = new MediaFoundationReader(path))
            using (var resampler = new MediaFoundationResampler(reader, new WaveFormat(Rate, 16, 2)))
            using (var output = File.Create(part))
            {
                var buffer = new byte[Rate * 4];
                for (int n; (n = resampler.Read(buffer)) > 0;) output.Write(buffer, 0, n);
            }
            File.Move(part, pcm, true);
        }
        return new AudioData(pcm);
    }

    AudioData(string pcm)
    {
        Frames = new FileInfo(pcm).Length / 4;
        Peaks = new float[(int)(Frames * PeaksPerSecond / Rate) + 1];
        if (Frames == 0) return;
        _map = MemoryMappedFile.CreateFromFile(pcm, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        var block = new short[Rate / PeaksPerSecond * 2];
        for (int i = 0; i < Peaks.Length; i++)
        {
            int n = Read((long)i * Rate / PeaksPerSecond, block, block.Length / 2);
            int max = 0;
            for (int k = 0; k < n * 2; k++) max = Math.Max(max, Math.Abs((int)block[k]));
            Peaks[i] = max / 32768f;
        }
    }

    /// <summary>Reads stereo samples from a frame on and returns how many frames there were.</summary>
    public int Read(long frame, short[] target, int count)
    {
        if (_view == null || frame < 0 || frame >= Frames) return 0;
        count = (int)Math.Min(count, Frames - frame);
        return _view.ReadArray(frame * 4, target, 0, count * 2) / 2;
    }

    public void Dispose() { _view?.Dispose(); _map?.Dispose(); }
}

/// <summary>Adds up the sound of all tracks.</summary>
public static class Mixer
{
    /// <summary>Loads the sound of all clips that are heard, so that a mix is complete. Throws when one can't be read, as it would be missing from the mix.</summary>
    public static async Task Prepare(Project project)
    {
        var heard = project.Tracks.Where(t => t is { Kind: TrackKind.Audio, Off: false }).SelectMany(t => t.Clips).OfType<AudioClip>();
        var problems = await Task.WhenAll(heard.Select(c => c.Path).Distinct(StringComparer.OrdinalIgnoreCase).Select(AudioData.Require));
        if (problems.OfType<string>().ToList() is { Count: > 0 } found) throw new IOException(string.Join("\n", found));
    }

    public static void Mix(Project project, long startFrame, Span<float> stereo)
    {
        stereo.Clear();
        int frames = stereo.Length / 2;
        double from = (double)startFrame / AudioData.Rate, to = from + (double)frames / AudioData.Rate;
        short[]? scratch = null;
        foreach (var track in project.Tracks)
        {
            if (track.Kind != TrackKind.Audio || track.Off) continue;
            foreach (var clip in track.Clips.OfType<AudioClip>())
            {
                // A crossfade lets the sound go on past the end of the clip, as far as the file has more
                var after = track.After(clip);
                double tail = after is { TransitionIn.Active: true } ? Math.Min(after.TransitionIn.Duration, after.Duration) : 0;
                if (clip.Start >= to || clip.End + tail <= from) continue;
                var loading = AudioData.Get(clip.Path);
                if (!loading.IsCompletedSuccessfully || loading.Result is not { } data) continue;

                long clipStart = (long)Math.Round(clip.Start * AudioData.Rate);
                long clipEnd = (long)Math.Round((clip.End + tail) * AudioData.Rate);
                int first = (int)Math.Max(0, clipStart - startFrame);
                int last = (int)Math.Min(frames, clipEnd - startFrame);
                if (last <= first) continue;
                scratch ??= new short[frames * 2];
                long source = (long)Math.Round(clip.In * AudioData.Rate) + startFrame + first - clipStart;
                int got = data.Read(source, scratch, last - first);
                float volume = (float)(track.Volume * (clip.Level.IsAnimated ? 1 : clip.Volume));
                for (int i = 0; i < got; i++)
                {
                    double t = (double)(startFrame + first + i) / AudioData.Rate - clip.Start;
                    float g = volume * Gain(clip, t, tail) / 32768f;
                    if (clip.Level.IsAnimated) g *= (float)clip.Level.At(t);
                    stereo[(first + i) * 2] += scratch[i * 2] * g;
                    stereo[(first + i) * 2 + 1] += scratch[i * 2 + 1] * g;
                }
            }
        }
        foreach (ref float s in stereo) s = Math.Clamp(s, -1, 1);
    }

    static float Gain(AudioClip c, double t, double tail)
    {
        double g = 1;
        if (c.FadeIn > 0 && t < c.FadeIn) g *= t / c.FadeIn;
        if (c.FadeOut > 0 && t > c.Duration - c.FadeOut) g *= Math.Max(0, (c.Duration - t) / c.FadeOut);
        // Sine curves keep the loudness steady while one sound takes over from another
        if (c.TransitionIn.Active)
        {
            double len = Math.Min(c.TransitionIn.Duration, c.Duration);
            if (t < len) g *= Math.Sin(t / len * Math.PI / 2);
        }
        if (tail > 0)
        {
            if (t > c.Duration) g *= Math.Cos(Math.Min(1, (t - c.Duration) / tail) * Math.PI / 2);
        }
        else if (c.TransitionOut.Active)
        {
            double len = Math.Min(c.TransitionOut.Duration, c.Duration);
            if (t > c.Duration - len) g *= Math.Sin(Math.Max(0, (c.Duration - t) / len) * Math.PI / 2);
        }
        return (float)Math.Max(0, g);
    }
}

/// <summary>Plays the mix and tells what is being heard, which the picture follows.</summary>
public sealed class AudioPlayer : ISampleProvider, IDisposable
{
    readonly Func<Project> _project;
    readonly System.Diagnostics.Stopwatch _watch = new();
    WasapiOutHolder? _output;
    long _frame;
    double _start;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioData.Rate, 2);
    public bool Playing { get; private set; }

    public AudioPlayer(Func<Project> project) => _project = project;

    public double Time
    {
        get
        {
            if (!Playing) return _start;
            double run = _watch.Elapsed.TotalSeconds;
            if (_output?.Position is { } heard) run = heard;
            return _start + run;
        }
    }

    public void Play(double from)
    {
        Stop();
        _start = from;
        _frame = (long)(from * AudioData.Rate);
        try { _output = new WasapiOutHolder(this); }
        catch (Exception e)     // no sound device: play the picture by the clock
        {
            System.Diagnostics.Trace.WriteLine("No sound output: " + e.Message);
            _output = null;
        }
        _watch.Restart();
        Playing = true;
    }

    public void Stop()
    {
        if (!Playing) return;
        _start = Time;
        Playing = false;
        _output?.Dispose();
        _output = null;
    }

    public int Read(Span<float> buffer)
    {
        Mixer.Mix(_project(), _frame, buffer);
        _frame += buffer.Length / 2;
        return buffer.Length;
    }

    public void Dispose() => Stop();

#pragma warning disable CS0618 // NAudio 3 has a newer class for this, but the old one works the same
    sealed class WasapiOutHolder : IDisposable
    {
        readonly WasapiOut _out;
        readonly System.Diagnostics.Stopwatch _since = new();
        double _last;

        public WasapiOutHolder(ISampleProvider source)
        {
            _out = new WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared, 60);
            _out.Init(new NAudio.Wave.SampleProviders.SampleToWaveProvider(source));
            _out.Play();
        }

        /// <summary>Seconds heard so far. The device reports in steps, so the time in between is filled in with the clock.</summary>
        public double? Position
        {
            get
            {
                if (_out.PlaybackState != PlaybackState.Playing) return null;
                double device = (double)_out.GetPosition() / _out.OutputWaveFormat.AverageBytesPerSecond;
                if (device != _last) { _last = device; _since.Restart(); }
                return _last + (_last > 0 ? Math.Min(0.05, _since.Elapsed.TotalSeconds) : 0);
            }
        }

        public void Dispose() => _out.Dispose();
    }
#pragma warning restore CS0618
}
