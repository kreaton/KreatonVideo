using KreatonVideo.Engine;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace KreatonVideo.Tests;

public sealed class MediaTests(ITestOutputHelper output) : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("kvtest").FullName;
    string At(string name) => Path.Combine(_dir, name);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>A video whose frames carry their number as 8 black or white squares, over a colour.</summary>
    static void MakeVideo(string path, double[] times, SKColor top, SKColor bottom, int w = 1280, int h = 720, int rotation = 0)
    {
        using var writer = new Mp4Writer(path, w, h, 30, 6_000_000, false, rotation);
        using var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(b);
        for (int i = 0; i < times.Length; i++)
        {
            c.Clear(top);
            using var p = new SKPaint { Color = bottom };
            c.DrawRect(0, h / 2, w, h / 2, p);
            for (int bit = 0; bit < 8; bit++)
            {
                p.Color = (i >> bit & 1) != 0 ? SKColors.White : SKColors.Black;
                c.DrawRect(bit * 40, 0, 40, 40, p);
            }
            c.Flush();
            writer.WriteVideo(b.GetPixels(), b.RowBytes, times[i], (i + 1 < times.Length ? times[i + 1] : times[i] + 1 / 30.0) - times[i]);
        }
        writer.Finish();
    }

    static int Number(SKImage image)
    {
        using var b = SKBitmap.FromImage(image);
        int n = 0;
        for (int bit = 0; bit < 8; bit++) if (b.GetPixel(bit * 40 + 20, 20).Green > 128) n |= 1 << bit;
        return n;
    }

    static double[] Even(int n) => Enumerable.Range(0, n).Select(i => i / 30.0).ToArray();

    static void Near(SKColor expected, SKColor actual, int tolerance)
    {
        Assert.True(Math.Abs(expected.Red - actual.Red) <= tolerance && Math.Abs(expected.Green - actual.Green) <= tolerance
                    && Math.Abs(expected.Blue - actual.Blue) <= tolerance, $"expected {expected}, got {actual}");
    }

    static SKColor Pixel(string video, double time, int x, int y)
    {
        using var r = new VideoReader(video);
        using var b = SKBitmap.FromImage(r.FrameAt(time)!);
        return b.GetPixel(x, y);
    }

    [Fact]
    public void Decoder_finds_the_exact_frame_in_any_order()
    {
        MakeVideo(At("a.mp4"), Even(150), new SKColor(200, 60, 30), new SKColor(20, 90, 180));
        using var r = new VideoReader(At("a.mp4"));
        foreach (int i in new[] { 0, 1, 2, 40, 41, 10, 149, 75, 74, 73, 100, 0, 148 })
            Assert.Equal(i, Number(r.FrameAt(i / 30.0 + 0.004)!));
        Assert.Equal(149, Number(r.FrameAt(60)!));
    }

    [Fact]
    public void Colours_and_orientation_survive_encoding()
    {
        var top = new SKColor(200, 60, 30); var bottom = new SKColor(20, 90, 180);
        MakeVideo(At("a.mp4"), Even(30), top, bottom, 1920, 1080);
        using var r = new VideoReader(At("a.mp4"));
        using var b = SKBitmap.FromImage(r.FrameAt(0.5)!);
        output.WriteLine($"{b.Width}x{b.Height} top {b.GetPixel(900, 300)} bottom {b.GetPixel(900, 900)} last row {b.GetPixel(900, 1079)}");
        Assert.Equal((1920, 1080), (b.Width, b.Height));
        Near(top, b.GetPixel(900, 300), 6);
        Near(bottom, b.GetPixel(900, 900), 6);
        Near(bottom, b.GetPixel(900, 1079), 8);
    }

    [Theory]
    [InlineData(90)] [InlineData(180)] [InlineData(270)]
    public void Video_filmed_with_a_turned_phone_stands_upright(int rotation)
    {
        // The numbered squares are in the top left corner of what the camera stored
        MakeVideo(At("p.mp4"), Even(30), new SKColor(200, 60, 30), new SKColor(20, 90, 180), 640, 360, rotation);
        var info = MediaInfo.Read(At("p.mp4"));
        using var r = new VideoReader(At("p.mp4"));
        using var b = SKBitmap.FromImage(r.FrameAt(0.5)!);
        output.WriteLine($"{rotation}: info {info.Width}x{info.Height}, reader rotation {r.Rotation}, picture {b.Width}x{b.Height}, "
            + $"left {b.GetPixel(30, b.Height / 2)} right {b.GetPixel(b.Width - 30, b.Height / 2)} top {b.GetPixel(b.Width / 2, 60)} bottom {b.GetPixel(b.Width / 2, b.Height - 60)}");
        Assert.Equal((info.Width, info.Height), (b.Width, b.Height));
        Assert.Equal(rotation != 180, b.Height > b.Width);
    }

    [Fact]
    public void Uneven_frame_times_are_kept()
    {
        double[] times = [0, 0.1, 0.13, 0.9, 1.4, 1.43, 2.5, 2.6];
        MakeVideo(At("v.mp4"), times, SKColors.Gray, SKColors.Gray);
        using var r = new VideoReader(At("v.mp4"));
        for (int i = 0; i < times.Length; i++) Assert.Equal(i, Number(r.FrameAt(times[i] + 0.01)!));
        Assert.Equal(3, Number(r.FrameAt(1.35)!));
        Assert.Equal(5, Number(r.FrameAt(2.45)!));
    }

    Project Two(TransitionKind kind)
    {
        if (!File.Exists(At("r.mp4")))
        {
            MakeVideo(At("r.mp4"), Even(90), new SKColor(200, 0, 0), new SKColor(200, 0, 0), 640, 360);
            MakeVideo(At("b.mp4"), Even(90), new SKColor(0, 0, 200), new SKColor(0, 0, 200), 640, 360);
        }
        var p = new Project { Width = 640, Height = 360 };
        Importer.AddFile(p, At("r.mp4"), 0).Duration = 1;
        var second = Importer.AddFile(p, At("b.mp4"), 1);
        second.Duration = 1;
        second.TransitionIn = new Transition { Kind = kind, Duration = 0.5 };
        Assert.Single(p.Tracks);
        return p;
    }

    SKBitmap Draw(Project p, double time)
    {
        using var library = new MediaLibrary();
        library.NextPass();
        var b = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(b);
        new Compositor(library).Render(c, p, time);
        c.Flush();
        Assert.Empty(library.Errors);
        return b;
    }

    [Fact]
    public void Dissolve_mixes_both_clips_without_darkening()
    {
        using var b = Draw(Two(TransitionKind.Dissolve), 1.25);
        Near(new SKColor(100, 0, 100), b.GetPixel(500, 200), 8);
    }

    [Fact]
    public void Fades_go_through_their_colour_and_leave_the_surroundings_alone()
    {
        foreach (var (kind, middle) in new[] { (TransitionKind.FadeBlack, SKColors.Black), (TransitionKind.FadeWhite, SKColors.White) })
        {
            var p = Two(kind);
            using (var b = Draw(p, 1.25)) Near(middle, b.GetPixel(320, 200), 8);
            // Eased, an eighth of the way in time is 4.3 % of the way, and the colour comes in twice as fast
            using (var b = Draw(p, 1.0625)) { Assert.True(b.GetPixel(320, 200).Red > 170); Assert.True(b.GetPixel(320, 200).Blue < 40); }
            using (var b = Draw(p, 1.4375)) { Assert.True(b.GetPixel(320, 200).Blue > 170); Assert.True(b.GetPixel(320, 200).Red < 40); }

            foreach (var c in p.AllClips.Cast<VisualClip>()) c.Width.Value = 320;
            p.Tracks.Insert(0, new Track { Clips = { new ShapeClip { Kind = ShapeKind.Rectangle, Fill = "#00C800", Thickness = 0, CornerRadius = 0, Shadow = false, X = new(320), Y = new(180), Width = new(640), Height = new(360) } } });
            using (var b = Draw(p, 1.25)) { Near(middle, b.GetPixel(320, 180), 8); Near(new SKColor(0, 200, 0), b.GetPixel(20, 180), 8); }

            // Without another clip it leads to and from the colour
            p = Two(kind);
            p.Tracks[0].Clips[1].TransitionOut = new Transition { Kind = kind, Duration = 0.5 };
            using (var b = Draw(p, 1.999)) Near(middle, b.GetPixel(320, 200), 8);
        }
    }

    [Fact]
    public void Wipe_push_and_circle_show_each_clip_on_its_side()
    {
        var red = new SKColor(200, 0, 0); var blue = new SKColor(0, 0, 200);
        using (var b = Draw(Two(TransitionKind.Wipe), 1.25)) { Near(blue, b.GetPixel(100, 200), 8); Near(red, b.GetPixel(540, 200), 8); }
        using (var b = Draw(Two(TransitionKind.Push), 1.25)) { Near(red, b.GetPixel(100, 200), 8); Near(blue, b.GetPixel(540, 200), 8); }
        using (var b = Draw(Two(TransitionKind.Circle), 1.25)) { Near(blue, b.GetPixel(320, 200), 8); Near(red, b.GetPixel(8, 350), 8); }
        foreach (TransitionKind k in Enum.GetValues<TransitionKind>())
        {
            using var after = Draw(Two(k), 1.6);
            Near(blue, after.GetPixel(500, 200), 8);
        }
    }

    [Fact]
    public void Blur_softens_only_what_is_under_it()
    {
        var p = new Project { Width = 640, Height = 360 };
        var edge = ShapeClip.Create(ShapeKind.Rectangle, p, 0);
        edge.Fill = "#FFFFFF"; edge.Thickness = 0; edge.Shadow = false; edge.CornerRadius = 0;
        (edge.X.Value, edge.Width.Value, edge.Height.Value) = (160, 320, 360);     // left half white
        p.Place(edge, TrackKind.Visual);
        var blur = ShapeClip.Create(ShapeKind.Blur, p, 0);
        (blur.Y.Value, blur.Width.Value, blur.Height.Value) = (90, 200, 100);
        p.Place(blur, TrackKind.Visual);
        using var b = Draw(p, 1);
        Assert.InRange(b.GetPixel(312, 90).Red, 120, 230);
        Assert.InRange(b.GetPixel(328, 90).Red, 30, 130);
        Assert.Equal(255, b.GetPixel(312, 300).Red);
        Assert.Equal(0, b.GetPixel(328, 300).Red);
    }

    static void MakeTone(string path, double seconds, double frequency, float level)
    {
        using var w = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(44100, 16, 1));
        for (int i = 0; i < seconds * 44100; i++) w.WriteSample(level * (float)Math.Sin(2 * Math.PI * frequency * i / 44100));
    }

    static double Loudness(AudioData d, double from, double to)
    {
        var s = new short[(int)((to - from) * AudioData.Rate) * 2];
        int n = d.Read((long)(from * AudioData.Rate), s, s.Length / 2);
        return Math.Sqrt(s.Take(n * 2).Average(v => (double)v * v)) / 32768;
    }

    [Fact]
    public async Task Export_keeps_every_frame_and_mixes_the_sound_in_time()
    {
        MakeVideo(At("a.mp4"), Even(90), SKColors.DarkGreen, SKColors.DarkGreen, 640, 360);
        MakeTone(At("t.wav"), 5, 440, 0.4f);
        var p = new Project { Width = 640, Height = 360 };
        Importer.AddFile(p, At("a.mp4"), 0);
        var tone = Importer.AddFile(p, At("t.wav"), 1);     // silence, then a tone from 1 to 2, on one of two sound tracks
        tone.Duration = 1;
        p.Place(new AudioClip { Path = At("t.wav"), Start = 1.2, Duration = 0.2, SourceDuration = 5, Volume = 0 }, TrackKind.Audio);
        Assert.Equal(2, p.Tracks.Count(t => t.Kind == TrackKind.Audio));

        double last = 0;
        await Exporter.Export(p, At("out.mp4"), new Progress<double>(v => last = v));
        var info = MediaInfo.Read(At("out.mp4"));
        output.WriteLine(info.ToString());
        Assert.True(info.HasAudio);
        Assert.Equal(3, info.Duration, 0.06);
        using (var r = new VideoReader(At("out.mp4")))
            for (int i = 0; i < 90; i++) Assert.Equal(i, Number(r.FrameAt(i / 30.0 + 0.01)!));

        var sound = (await AudioData.Get(At("out.mp4")))!;
        int first = Array.FindIndex(sound.Peaks, v => v > 0.1f), end = Array.FindLastIndex(sound.Peaks, v => v > 0.1f);
        output.WriteLine($"tone from {first / 100.0} to {end / 100.0}, level {Loudness(sound, 1.3, 1.7):F3}");
        Assert.InRange(first / 100.0, 0.96, 1.04);
        Assert.InRange(end / 100.0, 1.95, 2.04);
        Assert.InRange(Loudness(sound, 1.3, 1.7), 0.25, 0.31);
        Assert.Single(Directory.GetFiles(_dir, "out*"));
        Assert.Empty(Directory.GetFiles(_dir, "~*"));
    }

    [Fact]
    public async Task Sound_crossfade_lets_the_first_clip_run_on()
    {
        MakeTone(At("t.wav"), 5, 440, 0.4f);
        var p = new Project();
        p.Place(new AudioClip { Path = At("t.wav"), Duration = 1, SourceDuration = 5 }, TrackKind.Audio);
        p.Place(new AudioClip { Path = At("t.wav"), Start = 1, Duration = 1, SourceDuration = 5, Volume = 0, TransitionIn = new() { Kind = TransitionKind.Dissolve, Duration = 0.5 } }, TrackKind.Audio);
        await Mixer.Prepare(p);
        float Peak(double t) { var m = new float[960]; Mixer.Mix(p, (long)(t * 48000), m); return m.Max(); }
        Assert.InRange(Peak(0.5), 0.38, 0.42);
        Assert.InRange(Peak(1.25), 0.25, 0.32);
        Assert.InRange(Peak(1.6), 0, 0.001);
    }

    [Fact]
    public async Task Volume_follows_its_keyframes()
    {
        MakeTone(At("t.wav"), 5, 440, 0.4f);
        var p = new Project();
        var clip = new AudioClip { Path = At("t.wav"), Duration = 4, SourceDuration = 5 };
        var track = p.Place(clip, TrackKind.Audio);
        clip.Level.SetKey(1, 1, Easing.Linear);
        clip.Level.SetKey(3, 0);
        await Mixer.Prepare(p);
        float Peak(double t) { var m = new float[960]; Mixer.Mix(p, (long)(t * 48000), m); return m.Max(); }
        void Check()
        {
            Assert.InRange(Peak(0.5), 0.38, 0.42);
            Assert.InRange(Peak(2), 0.18, 0.22);
            Assert.InRange(Peak(3.2), 0, 0.001);
        }
        Check();
        p.Split(clip, 2.3);                     // sounds the same when it is cut in two, or read from a file
        Check();
        p = Project.FromJson(p.ToJson());
        Check();
        p.Tracks[0].Volume = 0.5;
        Assert.InRange(Peak(0.5), 0.19, 0.21);
        p.Tracks[0].Off = true;
        Assert.Equal(0, Peak(0.5));
    }

    [Fact]
    public async Task Cancelled_export_leaves_nothing_behind()
    {
        var p = new Project { Width = 640, Height = 360 };
        p.Place(ShapeClip.Create(ShapeKind.Star, p, 0), TrackKind.Visual);
        var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Exporter.Export(p, At("x.mp4"), new Now(cancel), cancel.Token));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    sealed class Now(CancellationTokenSource c) : IProgress<double> { public void Report(double v) { if (v > 0.2) c.Cancel(); } }

    [Fact]
    public void Keypresses_are_drawn_while_they_are_fresh()
    {
        MakeVideo(At("k.mp4"), Even(240), SKColors.SteelBlue, SKColors.SteelBlue, 1920, 1080);
        new KeyTrack { Presses = [new(1, ["Ctrl", "Shift", "S"], false), .. "Good morning".Select((ch, i) => new KeyPress(1.6 + i * 0.02, [ch.ToString()], true)), new(2, ["Backspace"], false), new(2.1, ["Backspace"], false)] }.Save(At("keys.json"));
        var p = new Project();
        var clip = (VideoClip)Importer.AddFile(p, At("k.mp4"), 0);
        clip.KeysPath = At("keys.json");
        using var library = new MediaLibrary();
        var compositor = new Compositor(library);
        using var b = new SKBitmap(new SKImageInfo(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Premul));
        // How much of the top or bottom of the picture differs from the video
        int Changed(double time, bool top = false, string? save = null)
        {
            using (var c = new SKCanvas(b)) { library.NextPass(); compositor.Render(c, p, time); }
            if (save != null) { using var data = b.Encode(SKEncodedImageFormat.Png, 90); File.WriteAllBytes(save, data.ToArray()); }
            int n = 0;
            for (int y = top ? 50 : 900; y < (top ? 180 : 1070); y += 4)
                for (int x = 400; x < 1900; x += 4)
                    if (Math.Abs(b.GetPixel(x, y).Blue - SKColors.SteelBlue.Blue) > 40) n++;
            return n;
        }
        Assert.Equal(0, Changed(0.9));
        int one = Changed(1.1), all = Changed(2.2, save: Path.Combine(AppContext.BaseDirectory, "keypresses.png"));
        Assert.True(one > 200, $"{one}");
        Assert.True(all > one * 2, $"{one} {all}");
        Assert.Equal(0, Changed(5));

        // Zoomed in, they stay in the picture
        (clip.Width.Value, clip.Height.Value) = (3840, 2160);
        Assert.InRange(Changed(2.2), all * 0.9, all * 1.1);
        clip.Keys.Position = KeyPosition.TopRight;
        Assert.Equal(0, Changed(2.2));
        Assert.True(Changed(2.2, top: true) > 200);
        clip.Keys.Removed.AddRange(KeyTrack.Load(At("keys.json")).Presses.Select(k => k.T));
        Assert.Equal(0, Changed(2.2, top: true));
    }

    [Fact]
    public void All_shapes_draw_something()
    {
        foreach (var kind in Enum.GetValues<ShapeKind>())
        {
            if (kind == ShapeKind.Blur) continue;
            var p = new Project { Width = 640, Height = 360 };
            p.Place(ShapeClip.Create(kind, p, 0), TrackKind.Visual);
            using var b = Draw(p, 1);
            Assert.Contains(b.Pixels, c => c.Red + c.Green + c.Blue > 60);
        }
    }
}
