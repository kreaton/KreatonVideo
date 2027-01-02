using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using KreatonVideo.Engine;
using Xunit;

namespace KreatonVideo.Tests;

/// <summary>Uses the real window with a simulated mouse and keyboard.</summary>
public sealed class WindowTests : IDisposable
{
    public static AppBuilder BuildAvaloniaApp()
    {
        Recents.FilePath = Path.Combine(Directory.CreateTempSubdirectory("kvrecent").FullName, "sub", "recent.json");    // never the real list
        return AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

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
    public Task Keypresses_can_be_removed_and_erased() => Run(async w =>
    {
        var e = w.Editor;
        string path = Path.Combine(_dir, "keys.json");
        new KeyTrack { Presses = [new(1, ["Ctrl", "S"], false), new(4, ["p"], true), new(4.1, ["w"], true), new(7, ["Enter"], false), new(30, ["F5"], false)] }.Save(path);
        var clip = new VideoClip { Path = "none.mp4", CursorPath = "none.json", KeysPath = path, SourceDuration = 40, Duration = 10, Start = 2 };
        e.Edit(() => e.Project.Place(clip, TrackKind.Visual));
        e.Selected = clip;
        await Settle();
        bool Has(string box) => w.GetVisualDescendants().OfType<CheckBox>().Any(c => c.Content as string == box);
        Assert.False(Has("Show pointer") || Has("Show keypresses"));
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "recording.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Click(w, "Mouse pointer");
        Click(w, "Keypresses");
        await Settle();
        Assert.True(Has("Show pointer") && Has("Show keypresses"));
        Click(w, "Mouse pointer");
        await Settle();
        Assert.False(Has("Show pointer"));
        ListBox List() => w.GetVisualDescendants().OfType<ListBox>().First(l => Avalonia.Automation.AutomationProperties.GetName(l) == "Keypresses");
        string Shown() => string.Join(" ", List().ItemsSource!.Cast<KeyGroup>().Select(g => g.Text));
        Assert.Equal("Ctrl+S pw Enter", Shown());       // F5 is past the end of the clip
        List().BringIntoView();
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "window-keys.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        List().SelectedIndex = 1;
        Assert.Equal(6, e.Playhead, 1);

        var cross = List().GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == "✕").ElementAt(1);
        var p = In(cross, w, cross.Bounds.Width / 2, cross.Bounds.Height / 2);
        w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
        await Settle();
        Assert.Equal("Ctrl+S Enter", Shown());
        e.Undo();
        await Settle();
        Assert.Equal("Ctrl+S pw Enter", Shown());
        e.Redo();
        e.Selected = e.Project.AllClips.First();
        await Settle();
        Assert.Equal(5, KeyTrack.Load(path).Presses.Count);
        Click(w, "Erase from disk…");
        await Settle(300);
        Assert.Equal(5, KeyTrack.Load(path).Presses.Count);        // asks first
        var flyout = (Flyout)w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Erase from disk…").Flyout!;
        ((StackPanel)flyout.Content!).Children.OfType<Button>().Single().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(["Ctrl+S", "Enter", "F5"], KeyTrack.Load(path).Presses.Select(k => k.Text));
    });

    [Fact]
    public Task Recording_keypresses_is_off_until_asked_for() => Run(async w =>
    {
        var record = new RecordWindow();
        record.Show();
        await Settle();
        var box = record.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Keypresses");
        Assert.False(box.IsChecked);
        box.IsChecked = true;
        await Settle();
        var which = record.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemCount == 2 && c.Items[0] as string == "Shortcuts and special keys");
        Assert.True(which.IsVisible && which.SelectedIndex == 0);
        which.SelectedIndex = 1;
        await Settle();
        Assert.Contains(record.GetVisualDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Text?.Contains("passwords too") == true);
        // The list shows the real windows of this PC, so it is emptied before the picture is taken
        record.GetVisualDescendants().OfType<ListBox>().First().ItemsSource = null;
        await Settle();
        record.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "window-record.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        record.Close();
    });

    [Fact]
    public Task Dropped_files_are_lined_up_by_name_as_one_step() => Run(async w =>
    {
        var e = w.Editor;
        var paths = new List<string>();
        foreach (string name in new[] { "Picture 10.png", "Picture 2.png", "broken.png", "Picture 1.png" })
        {
            paths.Add(Path.Combine(_dir, name));
            using var b = new SkiaSharp.SKBitmap(64, 36);
            using var data = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(paths[^1], name == "broken.png" ? [1, 2, 3] : data.ToArray());
        }
        foreach (string name in new[] { "b.wav", "a.wav" })
        {
            paths.Add(Path.Combine(_dir, name));
            using var wave = new NAudio.Wave.WaveFileWriter(paths[^1], new NAudio.Wave.WaveFormat(44100, 16, 1));
            for (int i = 0; i < 44100; i++) wave.WriteSample(0);
        }
        // Something in the way a little later: the row of files must stay together on one track all the same
        e.Edit(() => Importer.AddFile(e.Project, paths[0], 9));
        e.Playhead = 1;

        async Task Drop(params string[] files)
        {
            var data = new DataTransfer();
            foreach (string f in files) data.Add(DataTransferItem.CreateFile((await w.StorageProvider.TryGetFileFromPathAsync(new Uri(f)))!));
            var p = new Point(600, 300);
            w.DragDrop(p, Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
            w.DragDrop(p, Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
            await Settle();
        }
        await Drop([.. paths]);

        Assert.Equal(["Picture 1", "Picture 2", "Picture 10"], e.Marked.Select(c => c.Name));
        Assert.Equal(1, e.Marked[0].Start, 3);
        Assert.Equal(e.Marked[0].End, e.Marked[1].Start, 3);
        Assert.Equal(e.Marked[1].End, e.Marked[2].Start, 3);
        Assert.Single(e.Marked.Select(e.Project.TrackOf).Distinct());
        Assert.Equal(2, e.Joints.Count);
        var sounds = e.Project.AllClips.OfType<AudioClip>().OrderBy(c => c.Start).ToList();
        Assert.Equal(["a", "b"], sounds.Select(c => c.Name));
        Assert.Equal((1, 2), (Math.Round(sounds[0].Start, 3), Math.Round(sounds[1].Start, 3)));
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Added 5 files. broken.png could not be added") == true);
        e.Undo();
        Assert.Single(e.Project.AllClips);

        // A project is opened, and the files dropped with it are added to it
        e.Dirty = false;
        string project = Path.Combine(_dir, "p.kvproj");
        File.WriteAllText(project, new Project { Width = 640, Height = 360 }.ToJson());
        await Drop(paths[1], project, paths[3]);
        Assert.Equal((project, 640, 2), (e.FilePath, e.Project.Width, e.Project.AllClips.Count()));
    });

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
        ComboBox? Kinds() => Get<PropertiesPanel>(w).GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => c.Items.Contains("Through black"));
        Assert.False(b.TransitionIn.Active);
        ClickAt(7, RawInputModifiers.Control);
        await Settle();
        Assert.Null(Kinds());                               // there is a gap between these
        Assert.DoesNotContain(e.Project.AllClips, c => c.TransitionIn.Active);
        ClickAt(7, RawInputModifiers.Control);              // takes it out again
        Assert.Equal([a], e.Marked);
        ClickAt(3, RawInputModifiers.Control);
        Assert.Equal([a, b], e.Marked);

        foreach (var (name, kind) in new[] { ("Cross fade", TransitionKind.Dissolve), ("Through black", TransitionKind.FadeBlack), ("Through white", TransitionKind.FadeWhite) })
        {
            await Settle();
            Kinds()!.SelectedItem = name;
            Assert.Equal(kind, b.TransitionIn.Kind);
        }
        Assert.Equal((false, false, 0.7), (a.TransitionIn.Active, far.TransitionIn.Active, b.TransitionIn.Duration));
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
        line.ScrollX = 20;
        var pan = Get<PanBar>(w);
        await Settle();
        double length = pan.Thumb.To - pan.Thumb.From, held = (pan.Thumb.From + pan.Thumb.To) / 2;
        Drag(w, In(pan, w, held, 6), In(pan, w, held + 200, 6));
        Assert.True(line.ScrollX > 25);
        Assert.Equal(held + 200, (pan.Thumb.From + pan.Thumb.To) / 2, 1.0);
        Drag(w, In(pan, w, held + 200, 6), In(pan, w, held - 3000, 6));
        Assert.Equal((0, 0), (line.ScrollX, pan.Thumb.From));
        Drag(w, In(pan, w, pan.Bounds.Width - 2, 6), In(pan, w, pan.Bounds.Width + 900, 6));    // beside the handle
        Assert.Equal(e.Project.Duration, line.ScrollX + line.VisibleSeconds / 2, 0.01);
        Assert.Equal(length, pan.Thumb.To - pan.Thumb.From, 1.0);
        line.ScrollX = 20;
        bars[0].Value = 100;
        Assert.Equal(100, line.ScrollY);
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "scrolled.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Click(w, "Fit");
        Assert.Equal((0, 0), (line.ScrollX, pan.Thumb.From));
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
        Assert.Equal("Untitled *", Get<HeaderBar>(w).Project);

        // The name and the menu both show the settings of the project
        bool Shown() => Get<PropertiesPanel>(w).GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Picture size");
        var star = e.Selected;
        Assert.False(Shown());
        Click(w, "Project");
        await Settle();
        Assert.True(e.Selected == null && Shown());
        e.Selected = star;
        await Settle();
        Choose("Pro_ject settings");
        await Settle();
        Assert.True(e.Selected == null && Shown());
        e.Selected = star;
        await Settle();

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
    public Task Splitters_share_out_the_window() => Run(async w =>
    {
        var (preview, tracks, panel) = (Get<PreviewControl>(w), Get<TimelineView>(w), Get<PropertiesPanel>(w));
        var bars = w.GetVisualDescendants().OfType<GridSplitter>().ToList();
        var rows = bars.Single(b => b.ResizeDirection == GridResizeDirection.Rows);
        var columns = bars.Single(b => b.ResizeDirection == GridResizeDirection.Columns);
        var play = w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "▶");
        void Pull(GridSplitter bar, double x, double y)
        {
            var p = In(bar, w, bar.Bounds.Width / 2, bar.Bounds.Height / 2);
            Drag(w, p, p + new Point(x, y));
            w.UpdateLayout();
        }
        Assert.True(In(play, w, 0, 0).Y > In(rows, w, 0, 0).Y);     // the playback bar belongs to the tracks
        var (high, low, bar) = (preview.Bounds.Height, tracks.Bounds.Height, ((Control)play.Parent!.Parent!.Parent!).Bounds.Height);
        Pull(rows, 0, -100);
        Assert.Equal((high - 100, low + 100), (Math.Round(preview.Bounds.Height, 1), Math.Round(tracks.Bounds.Height, 1)), new Near(2));
        Assert.Equal(bar, ((Control)play.Parent!.Parent!.Parent!).Bounds.Height);
        Pull(rows, 0, 150);
        Assert.Equal((high + 50, low - 50), (preview.Bounds.Height, tracks.Bounds.Height), new Near(2));
        Pull(rows, 0, 900);
        Assert.InRange(tracks.Bounds.Height, 60, 130);              // never quite gone

        double wide = panel.Bounds.Width, picture = preview.Bounds.Width;
        Pull(columns, -120, 0);
        Assert.Equal((wide + 120, picture - 120), (panel.Bounds.Width, preview.Bounds.Width), new Near(2));
        Pull(columns, 900, 0);
        Assert.Equal(240, panel.Bounds.Width, 1);
        Click(w, "Star");
        Pull(rows, 0, -250);
        Pull(columns, -200, 0);
        for (int i = 0; i < 5; i++) await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "split.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    });

    sealed class Near(double within) : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= within && Math.Abs(a.Item2 - b.Item2) <= within;
        public int GetHashCode((double, double) a) => 0;
    }

    [Fact]
    public Task Tracks_are_renamed_moved_and_switched_off() => Run(async w =>
    {
        var e = w.Editor;
        e.Edit(() =>
        {
            foreach (var kind in new[] { TrackKind.Visual, TrackKind.Audio, TrackKind.Visual, TrackKind.Audio, TrackKind.Visual }) e.Project.AddTrack(kind);
            AddShape(e, e.Project.Tracks[0], 0, 2);
        });
        await Settle();
        var line = Get<TimelineControl>(w);
        Point Row(int row, double x) => In(line, w, x, 26 + 46 * row + 23);
        string Order() => string.Join(", ", e.Project.Tracks.Where(t => t.Kind == TrackKind.Visual).Reverse().Concat(e.Project.Tracks.Where(t => t.Kind == TrackKind.Audio)).Select(t => t.Name));
        void Twice(Point p) { for (int i = 0; i < 2; i++) { w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left); } Dispatcher.UIThread.RunJobs(); }
        Assert.Equal("Video 3, Video 2, Video 1, Audio 1, Audio 2", Order());

        // A click on the name does nothing, and dragging stays among the tracks of the same kind
        w.MouseDown(Row(0, 50), MouseButton.Left); w.MouseUp(Row(0, 50), MouseButton.Left);
        Assert.DoesNotContain(e.Project.Tracks, t => t.Off);
        await Settle(600);
        Drag(w, Row(0, 50), Row(1, 50));
        Assert.Equal("Video 2, Video 3, Video 1, Audio 1, Audio 2", Order());
        e.Undo();
        Assert.Equal("Video 3, Video 2, Video 1, Audio 1, Audio 2", Order());
        Drag(w, Row(2, 50), Row(0, 50));
        Assert.Equal("Video 1, Video 3, Video 2, Audio 1, Audio 2", Order());
        Assert.Single(e.Project.Tracks[^1].Clips);                  // last in the file is on top
        Drag(w, Row(3, 8), Row(0, 8));
        Assert.Equal("Video 1, Video 3, Video 2, Audio 1, Audio 2", Order());
        await Settle(600);                                          // or it counts as a double-click
        Drag(w, Row(3, 8), Row(4, 8) + new Point(0, 200));
        Assert.Equal("Video 1, Video 3, Video 2, Audio 2, Audio 1", Order());

        // The eye and the loudspeaker
        foreach (int row in new[] { 0, 3 }) { w.MouseDown(Row(row, 110), MouseButton.Left); w.MouseUp(Row(row, 110), MouseButton.Left); }
        Assert.Equal(["Video 1", "Audio 2"], e.Project.Tracks.Where(t => t.Off).Select(t => t.Name).Order().Reverse());

        await Settle(600);
        var box = Get<TimelineView>(w).Children.OfType<TextBox>().Single();
        Twice(Row(0, 50));
        Assert.True(box.IsVisible && box.IsFocused);
        Assert.Equal("Video 1", box.Text);
        await Settle();
        w.KeyTextInput("Arrows and a very long name");
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "rename.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Press(w, PhysicalKey.Enter);
        Assert.False(box.IsVisible);
        Assert.Equal("Arrows and a very long name", e.Project.Tracks[^1].Name);
        await Settle(600);
        Twice(Row(1, 50));
        w.KeyTextInput("Nothing");
        Press(w, PhysicalKey.Escape);
        await Settle(600);
        Twice(Row(1, 50));
        w.KeyTextInput("Left");
        w.MouseDown(In(line, w, 600, 10), MouseButton.Left); w.MouseUp(In(line, w, 600, 10), MouseButton.Left);      // a click elsewhere keeps it
        Assert.Equal("Arrows and a very long name, Left, Video 2, Audio 2, Audio 1", Order());
        e.Undo();
        Assert.Equal("Arrows and a very long name, Video 3, Video 2, Audio 2, Audio 1", Order());
        e.Undo();
        Assert.Equal("Video 1, Video 3, Video 2, Audio 2, Audio 1", Order());
    });

    [Fact]
    public Task Volume_keyframes_are_set_and_dragged() => Run(async w =>
    {
        var e = w.Editor;
        var a = new AudioClip { Path = "none.wav", Name = "Music", SourceDuration = 20, Duration = 10 };
        e.Edit(() => e.Project.Place(a, TrackKind.Audio));
        e.Selected = a;
        e.Playhead = 2; Press(w, PhysicalKey.K);
        Click(w, "Volume");
        e.Playhead = 4; Click(w, "◆ Add keyframe");
        Assert.Equal([2, 4], a.KeyTimes);
        await Settle();
        var volume = w.GetVisualDescendants().OfType<Slider>().First(s => s.FindAncestorOfType<PropertiesPanel>() != null);
        volume.Value = 0.5;
        Assert.Equal([1, 0.5], a.VolumeKeys.Select(k => k.Value));
        e.Playhead = 3;
        Assert.Equal(0.75, volume.Value, 0.001);

        var line = Get<TimelineControl>(w);
        // 100 % is halfway up the clip, which is 60 pixels for each second; 15 pixels are 100 %
        Point Key(double time, double level) => In(line, w, 128 + time * 60, 26 + 38 - level * 15);
        Drag(w, Key(2, 1), Key(3, 1));
        Assert.Equal((3.0, 1.0), (Math.Round(a.VolumeKeys[0].Time, 2), a.VolumeKeys[0].Value));
        Drag(w, Key(4, 0.5), Key(4, 1.5));
        Assert.Equal((4.0, 1.5), (Math.Round(a.VolumeKeys[1].Time, 2), a.VolumeKeys[1].Value));
        Drag(w, Key(4, 1.5), Key(7, 0) + new Point(0, 30));
        Assert.Equal((7.0, 0.0), (Math.Round(a.VolumeKeys[1].Time, 2), a.VolumeKeys[1].Value));
        for (int i = 0; i < 4; i++) await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "volume.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        e.Undo();
        Assert.Equal(1.5, ((AudioClip)e.Project.AllClips.Single()).VolumeKeys[1].Value);
        Press(w, PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Empty(e.Project.AllClips.Single().KeyTimes);
    });

    [Fact]
    public Task Settings_fold_out_with_transitions_first() => Run(async w =>
    {
        var e = w.Editor;
        var a = new AudioClip { Path = "none.wav", SourceDuration = 20, Duration = 10, TransitionIn = new() { Kind = TransitionKind.Dissolve, Duration = 1.3 } };
        e.Edit(() => e.Project.Place(a, TrackKind.Audio));
        Click(w, "Star");
        var star = (ShapeClip)e.Selected!;
        var panel = Get<PropertiesPanel>(w);
        string[] groups = ["Transitions", "Appearance", "Animation", "Position and size"];
        double Top(string name) => panel.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name).TranslatePoint(default, panel)!.Value.Y;
        int Fields() => panel.GetVisualDescendants().Count(v => v is NumericUpDown or ComboBox);
        bool Has(string text) => panel.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
        await Settle();
        Assert.Equal(0, Fields());
        Assert.Equal(groups, groups.OrderBy(Top));
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "folded.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        string before = e.Project.ToJson();
        foreach (string g in groups) { Click(w, g); await Settle(); }
        Assert.Equal(5 + 3, Fields());
        e.Selected = a;
        await Settle();
        Assert.True(Has("1,3 s") || Has("1.3 s"));          // transitions are still out
        Assert.False(Has("This clip") || Has("Whole track") || Has("Fade in"));
        Click(w, "Volume"); Click(w, "Fades");
        await Settle();
        Assert.True(Has("This clip") && Has("Whole track") && Has("Fade in"));
        Click(w, "Transitions");
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "sound.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Click(w, "Transitions");
        e.Selected = star;
        await Settle();
        Assert.Equal(5 + 3, Fields());
        Assert.Equal(before, e.Project.ToJson());           // folding changes nothing in the project
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "unfolded.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        foreach (string g in groups) Click(w, g);
        Assert.Equal(0, Fields());

        // Every kind of object has the groups it needs, and text can be typed right away
        string[] Groups() => [.. panel.GetVisualDescendants().OfType<Button>().Select(Avalonia.Automation.AutomationProperties.GetName).OfType<string>().Where(n => n is "Text" or "Emoticon" or "Appearance" or "Curve" || groups.Contains(n))];
        foreach (var kind in Enum.GetValues<ShapeKind>())
        {
            ShapeClip c = null!;
            e.Edit(() => e.Project.Place(c = ShapeClip.Create(kind, e.Project, 0), TrackKind.Visual));
            e.Selected = c;
            await Settle();
            string[] own = kind switch
            {
                ShapeKind.Text => ["Text"], ShapeKind.Callout => ["Text", "Appearance"], ShapeKind.Emoji => ["Emoticon"],
                ShapeKind.Line or ShapeKind.Arrow => ["Appearance", "Curve"], _ => ["Appearance"],
            };
            Assert.Equal(["Transitions", .. own, "Animation", "Position and size"], Groups());
            Assert.Equal(kind is ShapeKind.Text or ShapeKind.Callout or ShapeKind.Emoji, panel.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text == c.Text && c.Text != ""));
            if (kind != ShapeKind.Callout) continue;
            Click(w, "Appearance");
            await Settle();
            w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "callout.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            Click(w, "Appearance");
        }
    });

    [Fact]
    public Task Clips_are_copied_and_pasted_with_numbers() => Run(async w =>
    {
        var e = w.Editor;
        const RawInputModifiers ctrl = RawInputModifiers.Control;
        Press(w, PhysicalKey.V, ctrl);                              // nothing copied yet
        Assert.Empty(e.Project.AllClips);
        Click(w, "Star");
        ((ShapeClip)e.Selected!).Fill = "#123456";
        Press(w, PhysicalKey.C, ctrl);
        ((ShapeClip)e.Selected!).Fill = "#FFFFFF";                  // too late for the copy
        e.Playhead = 5;
        Press(w, PhysicalKey.V, ctrl);
        var first = Assert.IsType<ShapeClip>(e.Selected);
        Assert.Equal(("Star-1", 5.0, "#123456"), (first.Name, first.Start, first.Fill));
        Assert.Single(e.Project.Tracks);
        Press(w, PhysicalKey.C, ctrl);
        Press(w, PhysicalKey.V, ctrl);                              // no room there any more
        Assert.Equal(("Star-2", 5.0, 2), (e.Selected!.Name, e.Selected.Start, e.Project.Tracks.Count));
        Press(w, PhysicalKey.Z, ctrl);
        Assert.Equal(["Star", "Star-1"], e.Project.AllClips.Select(c => c.Name));

        // Typed text goes by what it says, and keeps its text in the video
        e.Playhead = 0;
        Click(w, "Text");
        Press(w, PhysicalKey.C, ctrl);
        e.Playhead = 10;
        Press(w, PhysicalKey.V, ctrl);
        Assert.Equal(("Text-1", "Text"), (e.Selected!.Name, ((ShapeClip)e.Selected).Text));
        for (int i = 0; i < 4; i++) await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "pasted.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        // In a field, the keys belong to the text
        var box = Get<PropertiesPanel>(w).GetVisualDescendants().OfType<TextBox>().First(t => t.Text == "Text");
        box.Focus();
        int clips = e.Project.AllClips.Count();
        Press(w, PhysicalKey.V, ctrl);
        Assert.Equal(clips, e.Project.AllClips.Count());
    });

    [Fact]
    public Task Files_wait_in_the_clip_list_and_are_dragged_to_a_track() => Run(async w =>
    {
        var e = w.Editor;
        var list = Get<ClipList>(w);
        string picture = Path.Combine(_dir, "Lake.png"), sound = Path.Combine(_dir, "Guitar.wav");
        using (var b = new SkiaSharp.SKBitmap(64, 36))
        using (var png = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90)) File.WriteAllBytes(picture, png.ToArray());
        using (var wave = new NAudio.Wave.WaveFileWriter(sound, new NAudio.Wave.WaveFormat(44100, 16, 1)))
            for (int i = 0; i < 44100 * 3; i++) wave.WriteSample(0);
        async Task Drop(params string[] files)
        {
            var data = new DataTransfer();
            foreach (string f in files) data.Add(DataTransferItem.CreateFile((await w.StorageProvider.TryGetFileFromPathAsync(new Uri(f)))!));
            var p = In(list, w, 80, 200);
            w.DragDrop(p, Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
            w.DragDrop(p, Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
            await Settle();
        }
        Border Row(string name) => list.GetVisualDescendants().OfType<Border>().First(b => b.Tag is LibraryItem i && i.Name == name);
        Point Middle(Control c) => In(c, w, c.Bounds.Width / 2, c.Bounds.Height / 2);

        await Drop(picture, sound);
        await Drop(picture);                                        // there already
        Assert.Equal(["Lake", "Guitar"], e.Project.Library.Select(i => i.Name));
        Assert.Empty(e.Project.AllClips);
        Assert.Equal(["Lake", "Guitar"], Project.FromJson(e.Project.ToJson()).Library.Select(i => i.Name));

        Track low = null!, high = null!, audio = null!;
        e.Edit(() => { low = e.Project.AddTrack(TrackKind.Visual); high = e.Project.AddTrack(TrackKind.Visual); audio = e.Project.AddTrack(TrackKind.Audio); });
        await Settle();
        var line = Get<TimelineControl>(w);
        Point At(double time, int row) => In(line, w, 128 + time * 60, 26 + 46 * row + 23);

        w.MouseMove(Middle(Row("Lake"))); w.MouseDown(Middle(Row("Lake")), MouseButton.Left);
        w.MouseMove(At(2, 0)); w.MouseMove(At(4, 1));
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "cliplist.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.Empty(e.Project.AllClips);
        w.MouseUp(At(4, 1), MouseButton.Left);
        await Settle();
        var lake = Assert.IsType<ImageClip>(e.Selected);
        Assert.Equal((4.0, low), (Math.Round(lake.Start, 2), e.Project.TrackOf(lake)));

        line.ScrollX = 0;
        line.ZoomBy(60 / (line.Bounds.Width - 128) * line.VisibleSeconds);      // as it was before it was fitted
        line.ScrollX = 0;
        await Settle();
        Drag(w, Middle(Row("Guitar")), At(3, 2));
        Assert.Equal((3.0, audio), (Math.Round(e.Selected!.Start, 2), e.Project.TrackOf(e.Selected)));
        await Settle(600);                                          // or it counts as a double-click
        Drag(w, Middle(Row("Guitar")), At(10, 0));                  // not a track for sound, so it goes to one that is
        Assert.Equal((10.0, audio), (Math.Round(e.Selected!.Start, 2), e.Project.TrackOf(e.Selected)));
        int count = e.Project.AllClips.Count();
        Drag(w, Middle(Row("Lake")), new Point(700, 200));          // dropped beside the tracks
        Assert.Equal(count, e.Project.AllClips.Count());

        // Deleted from the tracks, it is still in the list, and can be added again at the playhead
        e.Selected = e.Project.AllClips.OfType<ImageClip>().Single();
        Press(w, PhysicalKey.Delete);
        Assert.Equal(2, e.Project.Library.Count);
        e.Playhead = 7;
        await Settle(600);
        for (int i = 0; i < 2; i++) { w.MouseDown(Middle(Row("Lake")), MouseButton.Left); w.MouseUp(Middle(Row("Lake")), MouseButton.Left); }
        Assert.Equal(7, Assert.IsType<ImageClip>(e.Selected).Start);

        double width = list.Bounds.Width;
        double Arrow(string name) => Middle(w.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name)
            .GetVisualDescendants().OfType<TextBlock>().First(t => t.Text is "‹" or "›")).Y;
        Assert.Equal(Arrow("Objects"), Arrow("Clips"), 0.1);
        Click(w, "Clips");
        await Settle();
        Assert.Equal(Arrow("Objects"), Arrow("Clips"), 0.1);
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "listfolded.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.True(list.Bounds.Width < 40 && width > 180);
        Click(w, "Clips");
        w.UpdateLayout();
        Assert.Equal(width, list.Bounds.Width);
    });

    [Fact]
    public Task Clips_are_removed_with_the_right_button() => Run(async w =>
    {
        var e = w.Editor;
        string path = Path.Combine(_dir, "a.wav");
        using (var wave = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(44100, 16, 1))) for (int i = 0; i < 44100 * 2; i++) wave.WriteSample(0);
        e.Edit(() => { for (int i = 0; i < 4; i++) Importer.AddFile(e.Project, path, i * 2); });
        await Settle();
        var line = Get<TimelineControl>(w);
        double[] Starts() => [.. e.Project.AllClips.Select(c => Math.Round(c.Start, 2))];
        string[] Names(ContextMenu m) => [.. m.Items.OfType<MenuItem>().Select(i => (string)i.Header!)];
        async Task Choose(ContextMenu m, string name)
        {
            m.Items.OfType<MenuItem>().First(i => (string?)i.Header == name).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            m.Close();
            await Settle();
        }
        async Task<ContextMenu> RightClick(double time)
        {
            var p = In(line, w, 128 + time * 60, 26 + 23);
            w.MouseDown(p, MouseButton.Right); w.MouseUp(p, MouseButton.Right);
            await Settle();
            return line.Menu!;
        }

        var menu = await RightClick(3);
        Assert.Equal(["Remove", "Remove and close the gap"], Names(menu));
        Assert.Equal(2, e.Selected!.Start, 2);
        await Choose(menu, "Remove");
        Assert.Equal([0, 4, 6], Starts());
        e.Undo();
        await Choose(await RightClick(3), "Remove and close the gap");
        Assert.Equal([0, 2, 4], Starts());
        e.Mark(e.Project.AllClips.Take(2));
        menu = await RightClick(1);
        Assert.Equal("Remove 2 clips and close the gaps", Names(menu)[1]);
        await Choose(menu, Names(menu)[1]);
        Assert.Equal([0], Starts());

        // From the clip list it goes from the tracks as well, and the file stays on the disk
        ContextMenu Listed() => Get<ClipList>(w).GetVisualDescendants().OfType<Border>().First(b => b.Tag is LibraryItem).ContextMenu!;
        Assert.Contains("Remove from both and close the gaps", Names(Listed()));
        await Choose(Listed(), "Remove from the list and the tracks");
        Assert.Empty(e.Project.AllClips);
        Assert.Empty(e.Project.Library);
        e.Undo();
        await Settle();
        Assert.Single(e.Project.AllClips);
        Assert.Single(e.Project.Library);
        e.Selected = e.Project.AllClips.Single();
        Click(w, "Remove");
        await Settle();
        Assert.Equal(["Add at the playhead", "Show in folder", "Remove from the list"], Names(Listed()));
        await Choose(Listed(), "Remove from the list");
        Assert.Empty(e.Project.Library);
        Assert.True(File.Exists(path));
    });

    [Fact]
    public Task Clicking_a_file_in_the_list_shows_what_it_is() => Run(async w =>
    {
        var e = w.Editor;
        string photo = Path.Combine(_dir, "Sunset.jpg");
        MediaTests.MakePhoto(photo);
        e.Edit(() => Importer.AddFile(e.Project, photo, 0));
        e.Selected = e.Project.AllClips.Single();
        await Settle();
        var panel = Get<PropertiesPanel>(w);
        bool Has(string text) => panel.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
        var row = Get<ClipList>(w).GetVisualDescendants().OfType<Border>().First(b => b.Tag is LibraryItem);
        var p = In(row, w, 60, 15);
        w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
        Assert.Empty(e.Marked);
        for (int i = 0; i < 40 && !Has("Canon EOS R6"); i++) await Settle();
        Assert.True(Has("Sunset.jpg") && Has("1600 × 1000") && Has("Canon EOS R6") && !Has("Reading…"));
        Assert.NotNull(panel.GetVisualDescendants().OfType<Image>().Single().Source);
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "details.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        e.Selected = e.Project.AllClips.Single();                   // back to the clip on the track
        await Settle();
        Assert.True(Has("Picture") && !Has("Canon EOS R6"));
        e.Listed = e.Project.Library[0];                            // left before it has been read
        e.Selected = null;
        await Settle(400);
        Assert.True(Has("Project") && !Has("Canon EOS R6"));
        e.Listed = e.Project.Library[0];
        e.Undo();
        Assert.Null(e.Listed);
    });

    [Fact]
    public Task Resting_the_mouse_on_a_clip_shows_what_it_is() => Run(async w =>
    {
        var e = w.Editor;
        string photo = Path.Combine(_dir, "Sunset.jpg");
        MediaTests.MakePhoto(photo);
        e.Edit(() =>
        {
            Importer.AddFile(e.Project, photo, 0);
            e.Project.Place(new ShapeClip { Name = "Star", Kind = ShapeKind.Star, Start = 6, Duration = 2 }, TrackKind.Visual);
        });
        await Settle();
        var line = Get<TimelineControl>(w);
        var info = w.GetVisualDescendants().OfType<TimelineView>().Single().Children.OfType<ClipInfo>().Single();
        string[] Lines() => info.Child is { } c ? [.. c.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text!)] : [];
        int row = e.Project.Tracks.Count(t => t.Kind == TrackKind.Visual) - 1;
        Point At(double time, int r) => In(line, w, 128 + time * 60, 26 + 46 * r + 15);

        w.MouseMove(At(2, row));
        await Settle(100);
        Assert.False(info.IsOpen);                                  // passing over it is not enough
        await Settle(700);
        Assert.True(info.IsOpen);
        for (int i = 0; i < 40 && !Lines().Contains("Sunset.jpg"); i++) await Settle();
        Assert.Contains(Lines(), l => l.Contains("18 KB"));
        Assert.Contains(Lines(), l => l.Contains("1600 × 1000"));
        Assert.NotNull(info.Child!.GetLogicalDescendants().OfType<Image>().Single().Source);
        await Settle();
        w.CaptureRenderedFrame()!.Save(Path.Combine(AppContext.BaseDirectory, "hover.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        w.MouseMove(At(2.5, row));
        Assert.True(info.IsOpen);

        w.MouseDown(At(2.5, row), MouseButton.Left);                // it is out of the way while working
        Assert.False(info.IsOpen);
        w.MouseUp(At(2.5, row), MouseButton.Left);
        Assert.Equal(photo, ((ImageClip)e.Selected!).Path);

        var star = e.Project.AllClips.OfType<ShapeClip>().Single();
        int starRow = e.Project.Tracks.Where(t => t.Kind == TrackKind.Visual).Reverse().ToList().FindIndex(t => t.Clips.Contains(star));
        w.MouseMove(At(7, starRow));
        await Settle(800);
        Assert.True(info.IsOpen);
        Assert.Equal(2, Lines().Length);                            // an object has no file
        Assert.Equal("Star", Lines()[0]);
        w.MouseMove(In(line, w, 128 + 60 * 9, 26 + 15));
        Assert.False(info.IsOpen);
    });

    [Fact]
    public Task Every_key_in_the_menu_runs_its_command() => Run(async w =>
    {
        var e = w.Editor;
        string Status() => w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => t?.StartsWith("The selected clip has") == true) ?? "";
        Click(w, "Star");
        var star = e.Selected!;
        // Greyed out in the menu, but the key says why nothing happens
        Press(w, PhysicalKey.K, RawInputModifiers.Shift);
        Assert.Contains("no keyframe at the playhead", Status());
        Press(w, PhysicalKey.K, RawInputModifiers.Shift | RawInputModifiers.Control);
        Assert.Contains("no keyframes", Status());
        Press(w, PhysicalKey.K);
        Assert.Single(star.KeyTimes);
        Press(w, PhysicalKey.K, RawInputModifiers.Shift);
        Assert.Empty(star.KeyTimes);

        Press(w, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Press(w, PhysicalKey.ArrowRight);
        Assert.Equal(1 + 1.0 / 30, e.Playhead, 6);
        Press(w, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Press(w, PhysicalKey.ArrowLeft);
        Assert.Equal(0, e.Playhead, 6);
        Press(w, PhysicalKey.End);
        Assert.Equal(4, e.Playhead, 6);
        Press(w, PhysicalKey.PageUp);
        Assert.Equal(0, e.Playhead, 6);
        Press(w, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Press(w, PhysicalKey.S);
        Assert.Equal(2, e.Project.AllClips.Count());
        Press(w, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Single(e.Project.AllClips);
        Press(w, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(2, e.Project.AllClips.Count());
        e.Selected = e.Project.AllClips.First();
        Press(w, PhysicalKey.C, RawInputModifiers.Control);
        Press(w, PhysicalKey.End);
        Press(w, PhysicalKey.V, RawInputModifiers.Control);
        Assert.Equal(3, e.Project.AllClips.Count());
        Press(w, PhysicalKey.Delete);
        Assert.Equal(2, e.Project.AllClips.Count());
        Press(w, PhysicalKey.Home);
        Assert.Equal(0, e.Playhead, 6);
        e.Dirty = false;            // or it would ask
        Press(w, PhysicalKey.N, RawInputModifiers.Control);
        await Settle();
        Assert.Empty(e.Project.AllClips);

        // Only what has no use in a text field goes on while typing
        var commands = new Commands();
        string ran = "";
        commands.Add(new KeyGesture(Key.S), () => ran += "split ");
        commands.Add(new KeyGesture(Key.S, KeyModifiers.Control), () => ran += "save ", whileTyping: true);
        Assert.False(commands.Press(Key.S, KeyModifiers.None, typing: true));
        Assert.True(commands.Press(Key.S, KeyModifiers.Control, typing: true));
        Assert.True(commands.Press(Key.S, KeyModifiers.None, typing: false));
        Assert.False(commands.Press(Key.S, KeyModifiers.Alt, typing: false));
        Assert.Equal("save split ", ran);
        Assert.Throws<ArgumentException>(() => commands.Add(new KeyGesture(Key.S), () => { }));     // no key does two things
    });

    [Fact]
    public void Undo_and_redo_lead_through_exactly_the_same_states()
    {
        var e = new Editor();
        var random = new Random(7);
        var states = new List<string> { e.Project.ToJson() };
        for (int i = 0; i < 150; i++)
        {
            var clips = e.Project.AllClips.ToList();
            void Any(Action<Clip> change) { if (clips.Count > 0) change(clips[random.Next(clips.Count)]); }
            switch (random.Next(8))
            {
                case 0 or 1: e.Edit(() => e.Project.Place(ShapeClip.Create((ShapeKind)random.Next(11), e.Project, random.Next(60)), TrackKind.Visual)); break;
                case 2: e.Edit(() => e.Project.Place(new AudioClip { Path = $"{random.Next(5)}.wav", Start = random.Next(60), SourceDuration = 5 }, TrackKind.Audio)); break;
                case 3: e.Edit(() => Any(c => c.SetKeyframe(random.NextDouble() * 3))); break;
                case 4: e.Edit(() => Any(c => e.Project.Split(c, c.Start + 1))); break;
                case 5: e.Edit(() => Any(c => e.Project.Remove([c], true))); break;
                case 6: e.Edit(() => e.Project.Tracks.ForEach(t => t.Off = !t.Off)); break;
                default:                                            // a drag: several steps that are undone as one
                    e.Begin();
                    for (int k = 0; k < 3; k++) { Any(c => c.Duration += 0.01); e.Touch(); }
                    break;
            }
            Assert.Equal(e.Project.ToJson(), e.Snapshot.ToJson());
            states.Add(e.Project.ToJson());
        }
        for (int round = 0; round < 2; round++)
        {
            for (int i = states.Count - 2; i >= 0; i--) { e.Undo(); Assert.Equal(states[i], e.Project.ToJson()); Assert.Equal(states[i], e.Snapshot.ToJson()); }
            Assert.False(e.CanUndo);
            for (int i = 1; i < states.Count; i++) { e.Redo(); Assert.Equal(states[i], e.Project.ToJson()); }
            Assert.False(e.CanRedo);
        }

        // A change after going back ends the way forward, and the oldest steps are dropped in the end
        e.Undo();
        e.Edit(() => e.Project.Fps = 50);
        Assert.False(e.CanRedo);
        for (int i = 0; i < Editor.MaxUndo + 20; i++) e.Edit(() => e.Project.Width = 1000 + i);
        int steps = 0;
        for (; e.CanUndo; steps++) e.Undo();
        Assert.Equal((Editor.MaxUndo, 1019), (steps, e.Project.Width));
    }

    [Fact]
    public void Changes_made_while_saving_are_still_to_be_saved()
    {
        var e = new Editor();
        e.Edit(() => e.Project.Fps = 25);
        int revision = e.Revision;
        e.Saved("a.kvproj", revision);
        Assert.False(e.Dirty);
        e.Edit(() => e.Project.Fps = 50);
        e.Saved("a.kvproj", revision);
        Assert.True(e.Dirty);
        e.Saved("a.kvproj", e.Revision);
        e.Undo();
        Assert.True(e.Dirty);
    }

    [Fact]
    public Task Recent_projects_are_listed_and_opened() => Run(async w =>
    {
        Recents.Clear();
        MenuItem Menu() => Get<Menu>(w).Items.OfType<MenuItem>().First().Items.OfType<MenuItem>().First(m => (string?)m.Header == "Recent p_rojects");
        void Choose(MenuItem m) { m.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
        Assert.False(Menu().IsEnabled);
        string a = Path.Combine(_dir, "my_film.kvproj"), b = Path.Combine(_dir, "b.kvproj");
        foreach (string path in new[] { a, b }) File.WriteAllText(path, new Project { Width = path == a ? 640 : 320 }.ToJson());
        Recents.Add(a); Recents.Add(b); Recents.Add(a.ToUpperInvariant()); Recents.Add(a);
        Assert.Equal([a, b], Recents.List());
        Assert.True(Menu().IsEnabled);
        Assert.StartsWith("my__film  –", (string)Menu().Items.OfType<MenuItem>().First().Header!);
        Choose(Menu().Items.OfType<MenuItem>().ElementAt(1));
        Assert.Equal((b, 320), (w.Editor.FilePath, w.Editor.Project.Width));
        Assert.Equal([b, a], Recents.List());
        File.Delete(a);
        Choose(Menu().Items.OfType<MenuItem>().ElementAt(1));       // gone, so it is taken off the list
        Assert.Equal(b, w.Editor.FilePath);
        Assert.Equal([b], Recents.List());
        for (int i = 0; i < 12; i++) Recents.Add(Path.Combine(_dir, $"{i}.kvproj"));
        Assert.Equal(10, Recents.List().Count);
        await Settle();
        Choose(Menu().Items.OfType<MenuItem>().Last());
        Assert.False(Menu().IsEnabled);
    });

    [Fact]
    public Task Objects_fold_in_and_out() => Run(async w =>
    {
        Button Star() => w.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Star");
        Assert.True(Star().IsEffectivelyVisible);
        double picture = Get<PreviewControl>(w).Bounds.Width;
        Click(w, "Objects");
        Assert.False(Star().IsEffectivelyVisible);
        w.UpdateLayout();
        Assert.True(Get<PreviewControl>(w).Bounds.Width > picture + 15);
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
        // Not with Press: that waits for the window to stop changing first, which it doesn't while playing
        double asked = watch.Elapsed.TotalSeconds, passed = 0, reached = 0;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            (reached, passed) = (w.Editor.Playhead, watch.Elapsed.TotalSeconds);
            w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        }, DispatcherPriority.Input);
        Assert.InRange(passed - asked, 0, 0.15);        // playing leaves the window time to react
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
            e.Project.Place(new VideoClip { Path = "none.mp4", CursorPath = "none.json", KeysPath = "none.json", SourceDuration = 5 }, TrackKind.Visual);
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
        Click(w, "Animation");                              // stays folded out for the next clip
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
