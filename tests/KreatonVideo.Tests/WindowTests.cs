using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KreatonVideo.Engine;
using Xunit;

namespace KreatonVideo.Tests;

/// <summary>Uses the real window with a simulated mouse and keyboard.</summary>
public sealed class WindowTests : IDisposable
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
    readonly string _dir = Directory.CreateTempSubdirectory("kvtest").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static Task Run(Func<MainWindow, Task> test) => Session.Dispatch(async () =>
    {
        var w = new MainWindow { Width = 1360, Height = 860 };
        w.Show();
        await Settle();
        await test(w);
        w.Editor.Dirty = false;
        w.Close();
        return 0;
    }, CancellationToken.None);

    static async Task Settle(int ms = 60)
    {
        await Task.Delay(ms);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    static T Get<T>(Window w) where T : Control => w.GetVisualDescendants().OfType<T>().First();
    static Point In(Control c, Window w, double x, double y) => c.TranslatePoint(new Point(x, y), w)!.Value;
    static void Click(Window w, string text)
    {
        var b = w.GetVisualDescendants().OfType<Button>().First(b => (Avalonia.Automation.AutomationProperties.GetName(b) ?? b.Content as string) == text);
        b.BringIntoView();
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var p = In(b, w, b.Bounds.Width / 2, b.Bounds.Height / 2);
        w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
    static void Drag(Window w, Point a, Point b)
    {
        w.MouseMove(a); w.MouseDown(a, MouseButton.Left);
        for (int i = 1; i <= 5; i++) w.MouseMove(a + (b - a) * (i / 5.0));
        w.MouseUp(b, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
    static void Press(Window w, PhysicalKey key, RawInputModifiers m = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, m); w.KeyReleaseQwerty(key, m);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task Dragging_a_shape_between_keyframes_animates_it() => Run(async w =>
    {
        var e = w.Editor;
        Click(w, "Rectangle");
        var shape = Assert.IsType<ShapeClip>(e.Selected);
        await Settle();
        Press(w, PhysicalKey.K);
        e.Playhead = 2;
        var view = Get<PreviewControl>(w);
        var centre = In(view, w, view.Bounds.Width / 2, view.Bounds.Height / 2);
        Drag(w, centre, centre + new Point(150, 60));
        Assert.Equal(2, shape.X.Keys.Count);
        Assert.Equal(960, shape.X.At(0));
        Assert.True(shape.X.At(2) > 1100, $"moved to {shape.X.At(2)}");
        Assert.InRange(shape.X.At(1), 961, shape.X.At(2) - 1);

        // One drag is one step back
        Press(w, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(960, ((ShapeClip)e.Selected!).X.At(2));
    });

    [Fact]
    public Task Line_bends_by_its_middle_and_goes_straight_again() => Run(async w =>
    {
        Click(w, "Line");
        await Settle();
        var s = (ShapeClip)w.Editor.Selected!;
        var view = Get<PreviewControl>(w);
        double zoom = Math.Min((view.Bounds.Width - 24) / 1920, (view.Bounds.Height - 24) / 1080);
        var centre = In(view, w, view.Bounds.Width / 2, view.Bounds.Height / 2);
        Drag(w, centre, centre + new Point(0, -60));
        Assert.True(s.IsCurved);
        Assert.Equal(-60 / zoom, s.CurveMiddle(0).Y * s.Width.Value, 1.0);
        Assert.Equal((960, 540), (s.X.Value, s.Y.Value));

        // The first yellow handle, on its own
        var before = s.CurveAt(0);
        var handle = centre + new Point((before[1].X - 0.5) * s.Width.Value * zoom, before[1].Y * s.Width.Value * zoom);
        Drag(w, handle, handle + new Point(0, 30));
        Assert.True(s.Curve1Y.Value > before[1].Y + 0.05);
        Assert.Equal(before[2].Y, s.Curve2Y.Value);

        var middle = centre + new Point(0, s.CurveMiddle(0).Y * s.Width.Value * zoom);
        Drag(w, middle, new Point(middle.X, centre.Y + 1));
        Assert.False(s.IsCurved);

        // Turned by the knob past its end, until it points down
        double half = s.Width.Value / 2 * zoom + 26;
        Drag(w, centre + new Point(half, 0), centre + new Point(0, half));
        Assert.Equal(90, s.Rotation.Value);
    });

    [Fact]
    public Task Corner_drag_keeps_the_opposite_corner_in_place() => Run(async w =>
    {
        Click(w, "Rectangle");
        await Settle();
        var s = (ShapeClip)w.Editor.Selected!;
        var view = Get<PreviewControl>(w);
        double zoom = Math.Min((view.Bounds.Width - 24) / 1920, (view.Bounds.Height - 24) / 1080);
        var corner = In(view, w, view.Bounds.Width / 2 + 210 * zoom, view.Bounds.Height / 2 + 120 * zoom);
        Drag(w, corner, corner + new Point(50, 30));
        Assert.True(s.Width.Value > 480 && s.Height.Value > 270, $"{s.Width.Value} x {s.Height.Value}");
        Assert.Equal(750, s.X.Value - s.Width.Value / 2, 0.6);
        Assert.Equal(420, s.Y.Value - s.Height.Value / 2, 0.6);
    });

    [Fact]
    public Task Timeline_moves_trims_splits_and_deletes() => Run(async w =>
    {
        var e = w.Editor;
        Click(w, "Star");
        await Settle();
        var line = Get<TimelineControl>(w);
        var clip = e.Selected!;
        double y = 26 + 14;     // first track; the scale starts at 60 pixels a second
        Drag(w, In(line, w, 128 + 120, y), In(line, w, 128 + 240, y));
        Assert.Equal(2, clip.Start, 0.05);
        Drag(w, In(line, w, 128 + 360 - 3, y), In(line, w, 128 + 300 - 3, y));
        Assert.Equal((2, 3), (Math.Round(clip.Start, 1), Math.Round(clip.Duration, 1)));
        e.Playhead = 3;
        Press(w, PhysicalKey.S);
        Assert.Equal(2, e.Project.Tracks[0].Clips.Count);
        Press(w, PhysicalKey.Delete, RawInputModifiers.Shift);
        Assert.Equal(2, Assert.Single(e.Project.Tracks[0].Clips).Start, 0.05);
        for (int i = 0; i < 4; i++) Press(w, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(0, e.Project.AllClips.Single().Start);
    });

    static ShapeClip AddShape(Editor e, Track track, double start, double length)
    {
        var c = ShapeClip.Create(ShapeKind.Star, e.Project, start);
        c.Duration = length;
        track.Add(c);
        return c;
    }

    [Fact]
    public Task Two_clips_are_selected_and_joined_by_a_transition() => Run(async w =>
    {
        var e = w.Editor;
        Clip a = null!, b = null!, far = null!;
        e.Edit(() => { var t = e.Project.AddTrack(TrackKind.Visual); a = AddShape(e, t, 0, 2); b = AddShape(e, t, 2, 2); far = AddShape(e, t, 6, 2); });
        await Settle();
        var line = Get<TimelineControl>(w);
        void ClickAt(double time, RawInputModifiers m = RawInputModifiers.None)
        {
            var p = In(line, w, 128 + time * 60, 26 + 14);
            w.MouseDown(p, MouseButton.Left, m); w.MouseUp(p, MouseButton.Left, m);
            Dispatcher.UIThread.RunJobs();
        }

        ClickAt(1);
        Click(w, "Cross fade");                             // one clip is not enough
        Assert.False(b.TransitionIn.Active);
        ClickAt(7, RawInputModifiers.Control);
        Click(w, "Cross fade");                             // there is a gap between these
        Assert.DoesNotContain(e.Project.AllClips, c => c.TransitionIn.Active);
        ClickAt(7, RawInputModifiers.Control);              // takes it out again
        Assert.Equal([a], e.Marked);
        ClickAt(3, RawInputModifiers.Control);
        Assert.Equal([a, b], e.Marked);

        foreach (var (name, kind) in new[] { ("Cross fade", TransitionKind.Dissolve), ("Through black", TransitionKind.FadeBlack), ("Through white", TransitionKind.FadeWhite) })
        {
            Click(w, name);
            Assert.Equal(kind, b.TransitionIn.Kind);
        }
        Assert.Equal((false, false, 1.0), (a.TransitionIn.Active, far.TransitionIn.Active, b.TransitionIn.Duration));
        e.Playhead = 2.4;
        for (int i = 0; i < 6; i++) await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "joined.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        // Backwards order works as well, a plain click selects one again, and Delete removes all that are selected
        ClickAt(3);
        Assert.Equal([b], e.Marked);
        ClickAt(1, RawInputModifiers.Shift);
        Assert.Equal([b], e.Joints);
        Press(w, PhysicalKey.Delete);
        Assert.Equal([far], e.Project.AllClips);
        Assert.Empty(e.Marked);
    });

    [Fact]
    public Task Buttons_and_keys_go_from_clip_to_clip() => Run(async w =>
    {
        var e = w.Editor;
        Clip a = null!, b = null!, above = null!, late = null!;
        e.Edit(() =>
        {
            var t = e.Project.AddTrack(TrackKind.Visual);
            a = AddShape(e, t, 1, 2); b = AddShape(e, t, 3, 2); late = AddShape(e, t, 100, 2);
            above = AddShape(e, e.Project.AddTrack(TrackKind.Visual), 3, 1);
        });
        Click(w, "Next clip");
        Assert.Equal((a, 1.0), (e.Selected, e.Playhead));
        Press(w, PhysicalKey.PageDown);
        Assert.Equal((b, 3.0), (e.Selected, e.Playhead));   // stays on the track, though another one starts there too
        Click(w, "Next clip");
        Assert.Equal((late, 100.0), (e.Selected, e.Playhead));
        Assert.InRange(Get<TimelineControl>(w).ScrollX, 90, 100);
        Press(w, PhysicalKey.PageDown);
        Assert.Equal(100, e.Playhead);
        e.Selected = null;
        Press(w, PhysicalKey.PageUp);
        Assert.Equal((above, 3.0), (e.Selected, e.Playhead));   // the topmost, when nothing was selected
        Click(w, "Start");
        Assert.Equal((0, 0), (e.Playhead, Get<TimelineControl>(w).ScrollX));
        await Settle();
    });

    [Fact]
    public Task Keyframes_are_removed_and_cleared_with_keys() => Run(async w =>
    {
        var e = w.Editor;
        Click(w, "Star");
        var s = (ShapeClip)e.Selected!;
        Press(w, PhysicalKey.K);
        e.Playhead = 1; Press(w, PhysicalKey.K);
        e.Playhead = 2; Press(w, PhysicalKey.K);
        Assert.Equal([0, 1, 2], s.KeyTimes);
        e.Playhead = 1.01;                                  // less than half a frame off
        Press(w, PhysicalKey.K, RawInputModifiers.Shift);
        Assert.Equal([0, 2], s.KeyTimes);
        e.Playhead = 1.5;
        Press(w, PhysicalKey.K, RawInputModifiers.Shift);   // none here
        Assert.Equal([0, 2], s.KeyTimes);
        Press(w, PhysicalKey.K, RawInputModifiers.Shift | RawInputModifiers.Control);
        Assert.Empty(s.KeyTimes);
        Press(w, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal([0, 2], ((VisualClip)e.Selected!).KeyTimes);
        await Settle();
    });

    [Fact]
    public Task Tracks_are_zoomed_and_scrolled_with_the_sliders() => Run(async w =>
    {
        var e = w.Editor;
        e.Edit(() => { for (int i = 0; i < 8; i++) AddShape(e, e.Project.AddTrack(TrackKind.Visual), i * 5, 60); });
        await Settle();
        var line = Get<TimelineControl>(w);
        var zoom = w.GetVisualDescendants().OfType<Slider>().First(s => s.Maximum == 1 && s.FindAncestorOfType<PropertiesPanel>() == null);
        var bars = Get<TimelineView>(w).Children.OfType<Avalonia.Controls.Primitives.ScrollBar>().ToList();
        double before = line.VisibleSeconds;
        zoom.Value += 0.15;
        Assert.True(line.VisibleSeconds < before / 2);
        Assert.Equal(line.Zoom, zoom.Value, 6);
        bars[0].Value = 20;
        Assert.Equal(20, line.ScrollX);
        bars[1].Value = 100;
        Assert.Equal(100, line.ScrollY);
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "scrolled.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Click(w, "Fit");
        Assert.Equal((0, 0), (line.ScrollX, bars[0].Value));
        Assert.True(line.VisibleSeconds >= e.Project.Duration);
        Assert.Equal(line.Zoom, zoom.Value, 6);
        e.Selected = null;
        Click(w, "+ Audio track");
        Assert.Equal(TrackKind.Audio, e.Project.Tracks[^1].Kind);
    });

    [Fact]
    public Task Title_bar_has_the_menu_and_the_window_buttons() => Run(async w =>
    {
        var e = w.Editor;
        MenuItem Find(string header) => Get<Menu>(w).Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>()).First(m => (string?)m.Header == header);
        void Choose(string header) => Find(header).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));

        Assert.False(Find("_Undo").IsEnabled);
        Assert.False(Find("_Export MP4…").IsEnabled);
        Click(w, "Star");
        Assert.True(Find("_Undo").IsEnabled && Find("_Export MP4…").IsEnabled && Find("Add _keyframe").IsEnabled);
        Assert.False(Find("Remove _all keyframes").IsEnabled);
        Choose("Add _keyframe");
        Assert.True(Find("Remove _all keyframes").IsEnabled);
        Assert.Contains("Untitled *", w.Title);

        // Opened by the mouse; the arrow keys then walk through it and leave the playhead alone
        var edit = Get<Menu>(w).Items.OfType<MenuItem>().ElementAt(1);
        var p = In(edit, w, 10, 10);
        w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
        await Settle();
        Assert.True(edit.IsSubMenuOpen);
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "menu.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Press(w, PhysicalKey.Escape); Press(w, PhysicalKey.Escape);
        Assert.False(edit.IsSubMenuOpen);

        Click(w, "Maximize");
        Assert.Equal(WindowState.Maximized, w.WindowState);
        Click(w, "Restore");
        Assert.Equal(WindowState.Normal, w.WindowState);

        Click(w, "About");
        await Settle();
        var about = Assert.IsType<AboutWindow>(Assert.Single(w.OwnedWindows));
        about.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "about.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        about.Close();

        e.Dirty = false;            // or it would ask
        Press(w, PhysicalKey.N, RawInputModifiers.Control);
        await Settle();
        Assert.Empty(e.Project.AllClips);
        Assert.False(e.CanUndo || e.Dirty);
    });

    [Fact]
    public Task Groups_fold_in_and_out() => Run(async w =>
    {
        Button Star() => w.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Star");
        Assert.True(Star().IsEffectivelyVisible);
        Click(w, "Objects");
        Assert.False(Star().IsEffectivelyVisible);
        Click(w, "Objects");
        Assert.True(Star().IsEffectivelyVisible);
        await Settle();
    });

    [Fact]
    public Task Playing_moves_the_playhead_in_real_time() => Run(async w =>
    {
        Click(w, "Arrow");
        await Settle(200);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Press(w, PhysicalKey.Space);
        while (watch.Elapsed.TotalSeconds < 1.5) await Settle(15);
        double reached = w.Editor.Playhead, passed = watch.Elapsed.TotalSeconds;
        Press(w, PhysicalKey.Space);
        Assert.InRange(reached, passed - 0.6, passed + 0.05);
        await Settle();
        Assert.Equal(w.Editor.Playhead, reached, 0.15);
    });

    [Fact]
    public Task Selecting_a_clip_changes_nothing() => Run(async w =>
    {
        var e = w.Editor;
        e.Edit(() =>
        {
            foreach (var kind in Enum.GetValues<ShapeKind>()) e.Project.Place(ShapeClip.Create(kind, e.Project, 0), TrackKind.Visual);
            e.Project.Place(new VideoClip { Path = "none.mp4", CursorPath = "none.json", SourceDuration = 5 }, TrackKind.Visual);
            e.Project.Place(new AudioClip { Path = "none.wav", SourceDuration = 5 }, TrackKind.Audio);
        });
        string before = e.Project.ToJson();
        var changes = new List<string>();
        e.Changed += () => changes.Add($"{e.Selected?.Name} {Environment.StackTrace}");
        foreach (var clip in e.Project.AllClips.ToList())
        {
            e.Selected = clip;
            await Settle();
            e.Playhead += 0.1;
            await Settle();
        }
        e.Selected = null;
        await Settle();
        Assert.True(changes.Count == 0, $"{changes.Count} changes, first: {changes.FirstOrDefault()}");
        Assert.Equal(before, e.Project.ToJson());
    });

    [Fact]
    public Task Shapes_can_be_scrolled_to_in_a_low_window() => Run(async w =>
    {
        (w.Width, w.Height) = (1000, 560);
        await Settle();
        Click(w, "Blur");       // the last one
        Assert.Equal(ShapeKind.Blur, Assert.IsType<ShapeClip>(w.Editor.Selected).Kind);
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "small.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    });

    [Fact]
    public Task New_objects_side_by_side() => Run(async w =>
    {
        var e = w.Editor;
        void Add(ShapeClip c, double x, double y) { c.X.Value = x; c.Y.Value = y; e.Project.Place(c, TrackKind.Visual); }
        e.Edit(() =>
        {
            string[] emoji = ["😀", "👩‍💻", "❤️", "👍"];
            for (int i = 0; i < emoji.Length; i++) { var c = ShapeClip.Create(ShapeKind.Emoji, e.Project, 0); c.Text = emoji[i]; Add(c, 250 + i * 330, 200); }
            Add(ShapeClip.Create(ShapeKind.BlockArrow, e.Project, 0), 350, 520);
            var half = ShapeClip.Create(ShapeKind.BlockArrow, e.Project, 0); half.Draw.Value = 0.6; Add(half, 900, 520);
            var bent = ShapeClip.Create(ShapeKind.Arrow, e.Project, 0); bent.SetCurve(0, 0.1, -0.6, 0.9, -0.6); Add(bent, 1500, 620);
            var part = ShapeClip.Create(ShapeKind.Arrow, e.Project, 0); part.SetCurve(0, 0.1, 0.6, 0.9, 0.6); part.Draw.Value = 0.6; Add(part, 400, 760);
            var wave = ShapeClip.Create(ShapeKind.Line, e.Project, 0); wave.Width.Value = 700; wave.SetCurve(0, 0.3, -0.4, 0.7, 0.4); Add(wave, 1200, 860);
            e.Selected = wave;
        });
        for (int i = 0; i < 12; i++) await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "objects.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        Click(w, "Emoticon");
        await Settle(300);
        var picker = Assert.IsType<EmojiWindow>(Assert.Single(w.OwnedWindows));
        picker.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "emoji.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Click(picker, "😎");
        Assert.Equal("😎", Assert.IsType<ShapeClip>(e.Selected).Text);
        picker.Close();
    });

    /// <summary>Makes readme.png, the picture for images/screenshot.png.</summary>
    [Fact]
    public Task Scene_for_the_readme() => Run(async w =>
    {
        string[] pictures = [Path.Combine(_dir, "Sunrise.png"), Path.Combine(_dir, "Lake.png")];
        for (int n = 0; n < 2; n++)
        {
            using var b = new SkiaSharp.SKBitmap(1920, 1080);
            using var c = new SkiaSharp.SKCanvas(b);
            string[] sky = n == 0 ? ["#FFB88C", "#DE6262"] : ["#8EC5FC", "#E0C3FC"];
            using var paint = new SkiaSharp.SKPaint { IsAntialias = true };
            paint.Shader = SkiaSharp.SKShader.CreateLinearGradient(new(0, 1000), new(0, 0), [.. sky.Select(SkiaSharp.SKColor.Parse)], SkiaSharp.SKShaderTileMode.Clamp);
            c.DrawRect(0, 0, 1920, 1080, paint);
            paint.Shader = null;
            paint.Color = SkiaSharp.SKColor.Parse("#FFF3D6");
            c.DrawCircle(1350, 420, 120, paint);
            string[] hills = n == 0 ? ["#A4508B", "#6A3578", "#3A1C52"] : ["#6A9BC3", "#3F6F99", "#22405C"];
            for (int h = 0; h < 3; h++)
            {
                using var path = new SkiaSharp.SKPath();
                path.MoveTo(0, 1080);
                for (int x = 0; x <= 1920; x += 10) path.LineTo(x, (float)(620 + h * 130 + Math.Sin(x / (260.0 - h * 40) + h * 2 + n) * (90 - h * 15)));
                path.LineTo(1920, 1080);
                paint.Color = SkiaSharp.SKColor.Parse(hills[h]);
                c.DrawPath(path, paint);
            }
            using var data = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(pictures[n], data.ToArray());
        }
        string sound = Path.Combine(_dir, "Guitar.wav");
        using (var wave = new NAudio.Wave.WaveFileWriter(sound, new NAudio.Wave.WaveFormat(44100, 16, 1)))
            for (int i = 0; i < 44100 * 14; i++) { double t = i / 44100.0; wave.WriteSample((float)(Math.Sin(t * 1400) * Math.Exp(-(t * 2 % 1) * 3) * (0.45 + 0.4 * Math.Sin(t * 0.9)))); }

        var e = w.Editor;
        ShapeClip Shape(ShapeKind kind, double start, double length, double x, double y, Action<ShapeClip>? more = null)
        {
            var c = ShapeClip.Create(kind, e.Project, start);
            c.Duration = length;
            (c.X.Value, c.Y.Value) = (x, y);
            more?.Invoke(c);
            e.Project.Place(c, TrackKind.Visual);
            return c;
        }
        e.Edit(() =>
        {
            Importer.AddFile(e.Project, pictures[0], 0).Duration = 7;
            var second = Importer.AddFile(e.Project, pictures[1], 7);
            second.Duration = 7;
            second.TransitionIn = new Transition { Kind = TransitionKind.Dissolve, Duration = 1.2 };
            Importer.AddFile(e.Project, sound, 0);
            Shape(ShapeKind.Text, 0.5, 5.5, 640, 200, c => { c.Text = "Good morning"; c.FontSize = 130; c.Width.Value = 1000; Presets.Apply(c, AnimationPreset.FadeIn, e.Project, 0); });
            Shape(ShapeKind.Emoji, 7.5, 5, 960, 300);
            Shape(ShapeKind.Callout, 2, 4, 620, 560, c => { c.Text = "The sun is up"; Presets.Apply(c, AnimationPreset.PopIn, e.Project, 0); });
            e.Selected = Shape(ShapeKind.Arrow, 2.5, 4, 1010, 480, c =>
            {
                (c.Width.Value, c.Rotation.Value, c.Stroke, c.Thickness) = (420, -8, "#FFC107", 14);
                c.SetCurve(0, 0.25, -0.35, 0.75, -0.35);
                Presets.Apply(c, AnimationPreset.DrawOn, e.Project, 0);
            });
        });
        await AudioData.Get(sound);
        e.Playhead = 4.5;
        Get<TimelineControl>(w).Fit();
        for (int i = 0; i < 15; i++) await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "readme.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.Equal(4, e.Project.Tracks.Count(t => t.Kind == TrackKind.Visual));
    });

    [Fact]
    public Task Whole_window_with_a_filled_project() => Run(async w =>
    {
        string video = Path.Combine(_dir, "clip.mp4"), sound = Path.Combine(_dir, "music.wav");
        using (var writer = new Mp4Writer(video, 1280, 720, 30, 4_000_000, false))
        using (var b = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(1280, 720, SkiaSharp.SKColorType.Bgra8888)))
        using (var c = new SkiaSharp.SKCanvas(b))
        {
            for (int i = 0; i < 120; i++)
            {
                c.Clear(new SkiaSharp.SKColor((byte)(40 + i), 90, 120));
                c.Flush();
                writer.WriteVideo(b.GetPixels(), b.RowBytes, i / 30.0, 1 / 30.0);
            }
            writer.Finish();
        }
        using (var wave = new NAudio.Wave.WaveFileWriter(sound, new NAudio.Wave.WaveFormat(44100, 16, 1)))
            for (int i = 0; i < 44100 * 7; i++) wave.WriteSample((float)(Math.Sin(i * 0.05) * Math.Abs(Math.Sin(i * 0.00007)) * 0.8));

        var e = w.Editor;
        e.Edit(() =>
        {
            Importer.AddFile(e.Project, video, 0);
            var second = Importer.AddFile(e.Project, video, 4);
            second.TransitionIn = new Transition { Kind = TransitionKind.Circle, Duration = 1 };
            Importer.AddFile(e.Project, sound, 0);
            Importer.AddFile(e.Project, sound, 1);
        });
        await AudioData.Get(sound);
        e.Playhead = 3;
        Click(w, "Callout");
        Click(w, "Pop in");
        e.Edit(() => { var c = (ShapeClip)e.Selected!; c.X.Value = 600; c.Y.Value = 300; });
        e.Playhead = 4.5;
        Click(w, "Arrow");
        Click(w, "Draw on");
        e.Playhead = 5;
        for (int i = 0; i < 15; i++) await Settle();
        string tracks = string.Join(" / ", e.Project.Tracks.Select(t => t.Name + ": " + string.Join(", ", t.Clips.Select(c => $"{c.Name} {c.Start:F4}-{c.End:F4}"))));
        string shot = Path.Combine(AppContext.BaseDirectory, "window.png");
        w.CaptureRenderedFrame()!.Save(shot, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.True(new FileInfo(shot).Length > 20_000);
        Assert.True(e.Project.Tracks.Count == 5, tracks);
    });
}
