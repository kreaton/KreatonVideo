using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KreatonVideo.Engine;

namespace KreatonVideo;

public sealed class MainWindow : Window
{
    readonly Editor _editor = new();
    readonly PreviewControl _preview;
    readonly TimelineControl _timeline;
    readonly PreviewRenderer _renderer = new();
    readonly AudioPlayer _player;
    readonly DispatcherTimer _clock = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Text, FontFamily = new FontFamily("Consolas") };
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Dim, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly ProgressBar _progress = new() { Width = 180, Maximum = 1, IsVisible = false };
    readonly HeaderBar _header;
    readonly Button _play;
    readonly Commands _commands = new();
    readonly ProjectFiles _files;
    readonly MenuItem _recent = new() { Header = "Recent p_rojects" };
    readonly ClipList _clips;
    bool _closeNow;

    public Editor Editor => _editor;

    public MainWindow() : this([]) { }

    public MainWindow(string[] files)
    {
        Title = "Kreaton Video";
        (Width, Height, MinWidth, MinHeight) = (1360, 860, 1000, 560);
        Background = Look.Panel;
        Icon = App.Icon;
        // HeaderBar is the title bar
        WindowDecorations = WindowDecorations.BorderOnly;
        (ExtendClientAreaToDecorationsHint, ExtendClientAreaTitleBarHeightHint) = (true, HeaderBar.BarHeight);
        _preview = new PreviewControl(_editor);
        _timeline = new TimelineControl(_editor);
        _clips = new ClipList(_editor, _timeline);
        _files = new ProjectFiles(this, _editor, _timeline, Pause, Say);
        _clips.Chosen += _files.AddFromList;
        _clips.AddAsked += _files.AddToList;
        _player = new AudioPlayer(() => _editor.Snapshot);

        _play = Tool("▶", "Play or pause (Space)", TogglePlay);
        _play.Width = 44;
        var undo = Icons.Button(Icons.Undo, "Undo", "Undo (Ctrl+Z)", _editor.Undo);
        var redo = Icons.Button(Icons.Redo, "Redo", "Redo (Ctrl+Y)", _editor.Redo);
        var split = Icons.Button(Icons.Split, "Split", "Cut at the playhead: the selected clips, or all when none is selected (S)", Split);
        var remove = Icons.Button(Icons.Remove, "Remove", "Remove the selected clips from the tracks. Their files stay on the disk (Delete)", () => _editor.RemoveMarked(false));
        var export = HeaderBar.Tool(Icons.Picture(Icons.Export), "Export MP4", "Export MP4", "Save the finished video", _files.Export);
        var cancelExport = Tool("Cancel", "Stop the export", _files.CancelExport);
        cancelExport.IsVisible = false;
        var dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Look.Record, VerticalAlignment = VerticalAlignment.Center };
        _header = new HeaderBar(this, BuildMenu(),
        [
            HeaderBar.Tool(dot, "Record", "Record", "Record the screen or a window", Record),
            HeaderBar.Tool(Icons.Picture(Icons.Import), "Import", "Import", "Add video, sound or pictures at the playhead", _files.Import),
            HeaderBar.Separator(),
            HeaderBar.Tool(Icons.Picture(Icons.Open), null, "Open", "Open a project (Ctrl+O)", _files.Open),
            HeaderBar.Tool(Icons.Picture(Icons.Save), null, "Save", "Save the project (Ctrl+S)", () => _ = _files.Save(false)),
            export,
        ], ShowProject, HeaderBar.Tool(Icons.Picture(Icons.Info), null, "About", "About Kreaton Video (F1)", About));
        static Control Gap() => new Border { Width = 1, Height = 20, Background = Look.Line, Margin = new Thickness(6, 0) };

        // Goes on in a second column when there is no room for all of them below each other
        var objects = new WrapPanel { Orientation = Orientation.Vertical };
        foreach (var kind in new[] { ShapeKind.Rectangle, ShapeKind.Ellipse, ShapeKind.Line, ShapeKind.Arrow, ShapeKind.BlockArrow, ShapeKind.Star,
                     ShapeKind.Callout, ShapeKind.Text, ShapeKind.Emoji, ShapeKind.Highlight, ShapeKind.Blur })
        {
            string what = kind switch
            {
                ShapeKind.Blur => "a blur that hides what is below it", ShapeKind.Text => "text",
                ShapeKind.BlockArrow => "a full arrow", ShapeKind.Emoji => "an emoticon",
                ShapeKind.Line => "a line, which can be bent",
                ShapeKind.Ellipse or ShapeKind.Arrow => $"an {kind.ToString().ToLowerInvariant()}", _ => $"a {kind.ToString().ToLowerInvariant()}",
            };
            string name = kind switch { ShapeKind.BlockArrow => "Block arrow", ShapeKind.Emoji => "Emoticon", _ => kind.ToString() };
            objects.Children.Add(HeaderBar.Tool(Icons.Picture(Icons.Of(kind), size: 20), null, name, $"{name}: add {what} at the playhead", () => { if (kind == ShapeKind.Emoji) PickEmoji(); else AddShape(kind); }));
        }
        var leftPanel = new DockPanel { Background = Look.Panel };
        var arrow = new TextBlock { Text = "‹", Foreground = Look.Dim };
        var fold = HeaderBar.Tool(arrow, null, "Objects", "Show or hide the objects", () => arrow.Text = (objects.IsVisible = !objects.IsVisible) ? "‹" : "›");
        (fold.Padding, fold.HorizontalAlignment, fold.Height, fold.Margin) = (new Thickness(6, 1), HorizontalAlignment.Stretch, ClipList.HeadHeight, new Thickness(1, 2));
        DockPanel.SetDock(fold, Dock.Top);
        leftPanel.Children.AddRange([fold, objects]);

        var zoom = new Slider { Width = 130, Maximum = 1, Value = _timeline.Zoom, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, -12) };
        ToolTip.SetTip(zoom, "Zoom the tracks (Ctrl+wheel)");
        bool zooming = false;
        zoom.ValueChanged += (_, e) => { if (!zooming) _timeline.Zoom = e.NewValue; };
        _timeline.ViewChanged += () => { zooming = true; zoom.Value = _timeline.Zoom; zooming = false; };

        var transport = new DockPanel { Margin = new Thickness(8, 4), Height = 32 };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = {
            Tool("−", "Zoom out", () => _timeline.ZoomBy(1 / 1.4)), zoom, Tool("+", "Zoom in", () => _timeline.ZoomBy(1.4)), Tool("Fit", "Show the whole project", _timeline.Fit) } };
        var moves = new StackPanel { Orientation = Orientation.Horizontal, Children = {
            Icons.Button(Icons.Start, "Start", "Go to the start of the video (Home)", GoToStart, showText: false),
            Icons.Button(Icons.PreviousClip, "Previous clip", "Go to the start of the previous clip (Page Up)", () => GoToClip(false), showText: false),
            _play,
            Icons.Button(Icons.NextClip, "Next clip", "Go to the start of the next clip (Page Down)", () => GoToClip(true), showText: false) } };
        var edits = new StackPanel { Orientation = Orientation.Horizontal, Children = { split, remove, undo, redo } };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { moves, _time, Gap(), edits, Gap(), _progress, cancelExport } };
        DockPanel.SetDock(right, Dock.Right);
        DockPanel.SetDock(left, Dock.Left);
        _status.Margin = new Thickness(12, 0);
        transport.Children.Add(right);
        transport.Children.Add(left);
        transport.Children.Add(_status);

        static GridSplitter Splitter(GridResizeDirection direction) => new() { Background = Look.Line, ResizeDirection = direction, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false };
        static void Put(Grid grid, Control c, int row, int column)
        {
            Grid.SetRow(c, row); Grid.SetColumn(c, column);
            grid.Children.Add(c);
        }
        var top = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) { MinWidth = 300 }, new(5, GridUnitType.Pixel), new(300, GridUnitType.Pixel) { MinWidth = 240, MaxWidth = 620 }] };
        Put(top, _clips, 0, 0);
        Put(top, leftPanel, 0, 1);
        Put(top, _preview, 0, 2);
        Put(top, Splitter(GridResizeDirection.Columns), 0, 3);
        Put(top, new PropertiesPanel(_editor), 0, 4);

        DockPanel.SetDock(transport, Dock.Top);
        var tracks = new DockPanel { Children = { transport, new TimelineView(_timeline) } };

        // The two parts keep their shares when the window changes size
        var grid = new Grid { RowDefinitions = [new(GridLength.Auto), new(1.55, GridUnitType.Star) { MinHeight = 160 }, new(5, GridUnitType.Pixel), new(1, GridUnitType.Star) { MinHeight = 130 }] };
        Put(grid, _header, 0, 0);
        Put(grid, top, 1, 0);
        Put(grid, Splitter(GridResizeDirection.Rows), 2, 0);
        Put(grid, tracks, 3, 0);
        Content = grid;

        _renderer.Ready += _preview.SetPicture;
        _renderer.Failed += m => Say(m, true);
        _preview.SizeNeeded += Draw;
        _editor.Changed += () => { Draw(); UpdateState(); };
        _editor.SelectionChanged += UpdateState;
        _editor.PlayheadChanged += () =>
        {
            // Someone moved the playhead during playback: go on from there
            if (_player.Playing && Math.Abs(_editor.Playhead - _player.Time) > 0.25) _player.Play(_editor.Playhead);
            Draw();
            UpdateState();
        };
        _files.Progressed += v => _progress.Value = v;
        _files.StateChanged += () => { _progress.IsVisible = cancelExport.IsVisible = _files.Exporting; UpdateState(); };
        _commands.When(undo, () => _editor.CanUndo);
        _commands.When(redo, () => _editor.CanRedo);
        _commands.When(remove, () => _editor.Selected != null);
        _commands.When(export, CanExport);
        _clock.Tick += (_, _) => Tick();

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            // Read here, as the files are gone once the drop is over
            var paths = (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (new Rect(_clips.Bounds.Size).Contains(e.GetPosition(_clips)) && !paths.Any(ProjectFiles.IsProject)) _files.AddToList(paths);
            else _ = _files.OpenOrImport(paths);
        });
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        Closed += (_, _) => { Recents.Changed -= ShowRecent; _clock.Stop(); _player.Dispose(); _renderer.Dispose(); };
        Recents.Changed += ShowRecent;
        ShowRecent();
        UpdateState();
        if (files.Length > 0) Opened += (_, _) => _ = _files.OpenOrImport(files);
    }

    bool CanExport() => !_files.Exporting && _editor.Project.Duration > 0;

    /// <summary>The panel at the right is about the project when nothing is selected.</summary>
    void ShowProject() => _editor.Selected = null;

    Menu BuildMenu()
    {
        static KeyGesture On(Key key, KeyModifiers with = KeyModifiers.None) => new(key, with);
        const KeyModifiers ctrl = KeyModifiers.Control, shift = KeyModifiers.Shift;
        MenuItem Item(string text, Action run, KeyGesture? key = null, Func<bool>? possible = null, bool whileTyping = false) => _commands.Item(text, run, key, possible, whileTyping);
        MenuItem Top(string text, params Control[] items) => new() { Header = text, ItemsSource = items };
        bool animated() => _editor.Marked is [_];
        void Page(string url) => _ = Launcher.LaunchUriAsync(new Uri(url));
        // Keys that are in no menu
        void Step(Func<double> seconds) { Pause(); _editor.Playhead += seconds(); }
        _commands.Add(On(Key.Left), () => Step(() => -1.0 / _editor.Project.Fps));
        _commands.Add(On(Key.Right), () => Step(() => 1.0 / _editor.Project.Fps));
        _commands.Add(On(Key.Left, shift), () => Step(() => -1));
        _commands.Add(On(Key.Right, shift), () => Step(() => 1));
        return new Menu { ItemsSource = new[]
        {
            Top("_File",
                Item("_New project", _files.New, On(Key.N, ctrl), whileTyping: true), Item("_Open project…", _files.Open, On(Key.O, ctrl), whileTyping: true), _recent,
                Item("_Save", () => _ = _files.Save(false), On(Key.S, ctrl), whileTyping: true), Item("Save _as…", () => _ = _files.Save(true), On(Key.S, ctrl | shift), whileTyping: true), Item("Pro_ject settings", ShowProject), new Separator(),
                Item("_Record the screen…", Record), Item("_Import…", _files.Import), Item("Add to the clip _list…", _files.AddToList),
                Item("_Export MP4…", _files.Export, possible: CanExport), new Separator(), Item("E_xit", Close)),
            Top("_Edit",
                Item("_Undo", _editor.Undo, On(Key.Z, ctrl), () => _editor.CanUndo), Item("_Redo", _editor.Redo, On(Key.Y, ctrl), () => _editor.CanRedo), new Separator(),
                Item("_Copy", Copy, On(Key.C, ctrl), () => _editor.Selected != null), Item("_Paste at the playhead", Paste, On(Key.V, ctrl), () => _copied != null), new Separator(),
                Item("_Split at the playhead", Split, On(Key.S)), Item("Remo_ve", () => _editor.RemoveMarked(false), On(Key.Delete), () => _editor.Selected != null),
                Item("Remove and close the _gap", () => _editor.RemoveMarked(true), On(Key.Delete, shift), () => _editor.Selected != null), new Separator(),
                Item("Add _keyframe", () => _editor.AddKeyframe(), On(Key.K), animated),
                Item("Re_move keyframe", () => { if (!_editor.RemoveKeyframe()) Say("The selected clip has no keyframe at the playhead."); }, On(Key.K, shift), () => _editor.Marked is [var v] && _editor.KeyAtPlayhead(v) != null),
                Item("Remove _all keyframes", () => { if (!_editor.ClearKeyframes()) Say("The selected clip has no keyframes."); }, On(Key.K, ctrl | shift), () => _editor.Marked is [var v] && v.KeyTimes.Any())),
            Top("_Play",
                Item("_Play or pause", TogglePlay, On(Key.Space)), new Separator(),
                Item("Go to the _start", GoToStart, On(Key.Home)), Item("Go to the _end", GoToEnd, On(Key.End)),
                Item("Pre_vious clip", () => GoToClip(false), On(Key.PageUp)), Item("_Next clip", () => GoToClip(true), On(Key.PageDown))),
            Top("_Help",
                Item("_Project page", () => Page(BuildInfo.RepoUrl)), Item("_What's new", () => Page(BuildInfo.RepoUrl + "/releases")), Item("_Report a problem", () => Page(BuildInfo.RepoUrl + "/issues")),
                new Separator(), Item("_About and updates", About, On(Key.F1), whileTyping: true)),
        } };
    }

    async void About()
    {
        if (OwnedWindows.OfType<AboutWindow>().Any()) return;
        await new AboutWindow(this).ShowDialog(this);
    }

    internal static Button Tool(string text, string tip, Action action)
    {
        var b = new Button { Content = text, Margin = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Center, Focusable = false };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => action();
        return b;
    }

    void Say(string text, bool problem = false)
    {
        _status.Text = text;
        _status.Foreground = problem ? Look.Record : Look.Dim;
        ToolTip.SetTip(_status, text);
    }

    void Draw()
    {
        var size = _preview.PictureSize;
        _renderer.Show(_editor.Snapshot, _editor.Playhead, size.Width, size.Height);
    }

    void UpdateState()
    {
        static string Clock(double t) => $"{(int)t / 60}:{t % 60:00.00}";
        _time.Text = $"{Clock(_editor.Playhead)} / {Clock(_editor.Project.Duration)}";
        _commands.Refresh();
        string name = _editor.FilePath == null ? "Untitled" : Path.GetFileNameWithoutExtension(_editor.FilePath);
        _header.Project = name + (_editor.Dirty ? " *" : "");
        Title = $"{_header.Project} – Kreaton Video";               // for the taskbar
    }

    // ---- Playback ----

    void TogglePlay()
    {
        if (_player.Playing) { Pause(); return; }
        if (_editor.Project.Duration <= 0) return;
        if (_editor.Playhead >= _editor.Project.Duration - 0.05) _editor.Playhead = 0;
        _player.Play(_editor.Playhead);
        _clock.Start();
        _play.Content = "❚❚";
    }

    void Pause()
    {
        _player.Stop();
        _clock.Stop();
        _play.Content = "▶";
    }

    void Tick()
    {
        double t = _player.Time;
        if (t >= _editor.Project.Duration)
        {
            Pause();
            _editor.Playhead = _editor.Project.Duration;
            return;
        }
        _editor.Playhead = t;
        _timeline.Follow();
    }

    void GoToStart()
    {
        _editor.Playhead = 0;
        _timeline.Follow();
    }

    void GoToEnd()
    {
        _editor.Playhead = _editor.Project.Duration;
        _timeline.Follow();
    }

    /// <summary>Goes to the nearest start of a clip before or after the playhead, on any track, and selects that clip.</summary>
    void GoToClip(bool next)
    {
        const double same = 0.001;
        var project = _editor.Project;
        double now = _editor.Playhead;
        var starts = project.AllClips.Select(c => c.Start).Where(s => next ? s > now + same : s < now - same).ToList();
        if (starts.Count == 0) { Say(next ? "There is no clip that starts after the playhead." : "There is no clip that starts before the playhead."); return; }
        double to = next ? starts.Min() : starts.Max();
        // Of clips that start together: the one on the track being worked on, else the topmost picture
        var track = _editor.Selected is { } s ? project.TrackOf(s) : null;
        var clip = project.AllClips.Where(c => Math.Abs(c.Start - to) < same)
            .OrderBy(c => project.TrackOf(c) != track).ThenBy(c => c is AudioClip).ThenByDescending(c => project.Tracks.IndexOf(project.TrackOf(c)!)).First();
        Pause();
        _editor.Selected = clip;
        _editor.Playhead = clip.Start;
        _timeline.Follow();
    }

    // ---- Editing ----

    EmojiWindow? _emoji;

    void PickEmoji()
    {
        if (_emoji != null) { _emoji.Activate(); return; }
        _emoji = new EmojiWindow();
        _emoji.Picked += e => AddShape(ShapeKind.Emoji, e);
        _emoji.Closed += (_, _) => _emoji = null;
        _emoji.Show(this);
    }

    void AddShape(ShapeKind kind, string? text = null)
    {
        var shape = ShapeClip.Create(kind, _editor.Project, _editor.Playhead);
        if (text != null) shape.Text = text;
        _editor.Edit(() => _editor.Project.Place(shape, TrackKind.Visual));
        _editor.Selected = shape;
    }

    void Split()
    {
        double t = _editor.Playhead;
        var clips = _editor.Marked is { Count: > 0 } marked ? marked.ToList() : _editor.Project.AllClips.ToList();
        clips = clips.Where(c => t > c.Start + 0.02 && t < c.End - 0.02).ToList();
        if (clips.Count == 0) { Say("There is nothing to split at the playhead."); return; }
        _editor.Edit(() => { foreach (var c in clips) _editor.Project.Split(c, t); });
    }

    CopiedClips? _copied;

    void Copy()
    {
        if (_editor.Marked is not { Count: > 0 } clips) return;
        _copied = new CopiedClips(_editor.Project, clips);
        Say(clips.Count == 1 ? $"Copied {clips[0].Name}" : $"Copied {clips.Count} clips");
        UpdateState();
    }

    void Paste()
    {
        if (_copied == null) return;
        IReadOnlyList<Clip> clips = [];
        _editor.Edit(() => clips = _copied.Paste(_editor.Project, _editor.Playhead));
        _editor.Mark(clips);
        Say(clips.Count == 1 ? $"Added {clips[0].Name}" : $"Added {clips.Count} copies");
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is MenuItem) return;       // arrows, letters and space belong to an open menu
        // Letters and arrows belong to the field that is being typed in
        if (_commands.Press(e.Key, e.KeyModifiers, typing: FocusManager?.GetFocusedElement() is TextBox)) e.Handled = true;
    }

    // ---- Files ----

    void ShowRecent()
    {
        var items = new List<Control>();
        foreach (string path in Recents.List())
        {
            // An underscore would underline the next letter
            var item = new MenuItem { Header = $"{Path.GetFileNameWithoutExtension(path)}  –  {Path.GetDirectoryName(path)}".Replace("_", "__") };
            item.Click += (_, _) => _files.OpenRecent(path);
            items.Add(item);
        }
        _recent.IsEnabled = items.Count > 0;
        var clear = new MenuItem { Header = "_Clear this list" };
        clear.Click += (_, _) => Recents.Clear();
        if (items.Count > 0) items.AddRange([new Separator(), clear]);
        _recent.ItemsSource = items;
    }

    async void Record()
    {
        Pause();
        if (await new RecordWindow().ShowDialog<RecordingOptions?>(this) is not { } options) return;
        var before = WindowState;
        WindowState = WindowState.Minimized;
        try
        {
            var result = await new RecordingBar(options).Record();
            if (result == null) { Say("Recording cancelled"); return; }
            bool first = !_editor.Project.AllClips.Any();
            Clip? clip = null;
            _editor.Edit(() => clip = Importer.AddRecording(_editor.Project, result, _editor.Playhead));
            _editor.Selected = clip;
            if (first) _timeline.Fit();
            Say(result.Problems.Count > 0 ? string.Join(" ", result.Problems) : $"Recorded {result.Duration:0.0} s to {result.Folder}", result.Problems.Count > 0);
        }
        catch (Exception e) { Say($"The recording failed: {e.Message}", true); }
        finally { WindowState = before; Activate(); }
    }

    // ---- Closing ----

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeNow || !_editor.Dirty && !_files.Exporting) return;
        e.Cancel = true;
        if (!await _files.MayDiscard()) { Updater.CloseCancelled(); return; }
        _files.CancelExport();
        while (_files.Exporting) await Task.Delay(50);     // lets the export clean up its unfinished file
        _closeNow = true;
        Close();
    }
}
