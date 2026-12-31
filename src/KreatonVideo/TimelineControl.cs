using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KreatonVideo.Engine;
using Track = KreatonVideo.Engine.Track;

namespace KreatonVideo;

/// <summary>The tracks with their clips, transitions and keyframes over time.</summary>
public sealed class TimelineControl : Control
{
    internal const double Header = 128, Ruler = 26;
    const double RowHeight = 46, Edge = 7, MinScale = 0.2, MaxScale = 1200;
    static readonly Typeface Font = new("Segoe UI");

    readonly Editor _editor;
    double _scale = 60, _scrollX, _scrollY;     // pixels a second, seconds, pixels
    Mode _mode;
    Clip? _clip;
    double _grabTime, _key, _start, _end;
    bool _moved;
    readonly HashSet<string> _waiting = [];

    enum Mode { None, Seek, Move, TrimLeft, TrimRight, Key, Pan }

    public TimelineControl(Editor editor)
    {
        _editor = editor;
        Focusable = true;
        ClipToBounds = true;
        editor.Changed += Moved;
        SizeChanged += (_, _) => Moved();
        editor.SelectionChanged += InvalidateVisual;
        editor.PlayheadChanged += InvalidateVisual;
    }

    // The top track is drawn last, so it is listed first. Sound comes below.
    List<Track> Rows => [.. _editor.Project.Tracks.Where(t => t.Kind == TrackKind.Visual).Reverse(), .. _editor.Project.Tracks.Where(t => t.Kind == TrackKind.Audio)];

    double ToX(double time) => Header + (time - _scrollX) * _scale;
    double ToTime(double x) => (x - Header) / _scale + _scrollX;
    double RowY(int row) => Ruler + row * RowHeight - _scrollY;
    int RowAt(double y) => (int)Math.Floor((y - Ruler + _scrollY) / RowHeight);
    static double KeyY(double rowY) => rowY + RowHeight - 11;

    /// <summary>Another part of the tracks is shown, or there is more or less of them.</summary>
    public event Action? ViewChanged;

    void Moved()
    {
        _scrollY = Math.Clamp(_scrollY, 0, MaxScrollY);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    public double VisibleSeconds => Math.Max(1, Bounds.Width - Header) / _scale;
    public double VisibleHeight => Math.Max(1, Bounds.Height - Ruler);
    /// <summary>A little past the end of the project, or as far as it has been scrolled.</summary>
    public double MaxScrollX => Math.Max(_scrollX, _editor.Project.Duration + 40 / _scale - VisibleSeconds);
    public double MaxScrollY => Math.Max(0, Rows.Count * RowHeight - VisibleHeight);
    public double ScrollX { get => _scrollX; set { _scrollX = Math.Max(0, value); Moved(); } }
    public double ScrollY { get => _scrollY; set { _scrollY = value; Moved(); } }

    /// <summary>From 0, the most time in view, to 1, the most detail.</summary>
    public double Zoom
    {
        get => Math.Log(_scale / MinScale) / Math.Log(MaxScale / MinScale);
        set => ZoomBy(MinScale * Math.Pow(MaxScale / MinScale, value) / _scale);
    }

    public void ZoomBy(double factor, double? aroundX = null)
    {
        double x = aroundX ?? Math.Clamp(ToX(_editor.Playhead), Header, Math.Max(Header, Bounds.Width)), time = ToTime(x);
        _scale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        _scrollX = Math.Max(0, time - (x - Header) / _scale);
        Moved();
    }

    public void Fit()
    {
        if (_editor.Project.Duration > 0 && Bounds.Width > Header + 80)
            _scale = Math.Clamp((Bounds.Width - Header - 40) / _editor.Project.Duration, MinScale, 200);
        _scrollX = 0;
        Moved();
    }

    /// <summary>Brings the playhead into view when it is outside, such as during playback.</summary>
    public void Follow()
    {
        double x = ToX(_editor.Playhead);
        if (x > Bounds.Width - 20 || x < Header) { _scrollX = Math.Max(0, _editor.Playhead - Math.Min(0.5, VisibleSeconds / 4)); Moved(); }
    }

    static FormattedText Label(string text, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush);

    public override void Render(DrawingContext ctx)
    {
        var size = Bounds.Size;
        ctx.FillRectangle(Look.Back, new Rect(size));
        var rows = Rows;
        var line = new Pen(Look.Line);

        using (ctx.PushClip(new Rect(0, Ruler, size.Width, Math.Max(0, size.Height - Ruler))))
        {
            for (int i = 0; i < rows.Count; i++)
            {
                double y = RowY(i);
                if (y > size.Height || y + RowHeight < Ruler) continue;
                ctx.FillRectangle(Look.Panel, new Rect(Header, y + 1, size.Width, RowHeight - 2));
                using (ctx.PushClip(new Rect(Header, y, Math.Max(0, size.Width - Header), RowHeight)))
                using (ctx.PushOpacity(rows[i].Off ? 0.35 : 1))
                    foreach (var clip in rows[i].Clips) DrawClip(ctx, clip, y);
                ctx.FillRectangle(Look.Panel, new Rect(0, y + 1, Header - 2, RowHeight - 2));
                ctx.DrawText(Label(rows[i].Name, 12, Look.Text), new Point(10, y + 6));
                string state = rows[i].Kind == TrackKind.Visual ? rows[i].Off ? "hidden" : "visible" : rows[i].Off ? "muted" : "on";
                ctx.DrawText(Label(state, 11, rows[i].Off ? Look.Record : Look.Dim), new Point(10, y + 24));
            }
        }
        if (rows.Count == 0)
            ctx.DrawText(Label("Record the screen, import a file or add a shape to begin. You can also drop files here.", 13, Look.Dim), new Point(Header + 20, Ruler + 24));

        DrawRuler(ctx, size, line);
        double head = ToX(_editor.Playhead);
        if (head >= Header - 0.5)
        {
            ctx.DrawLine(new Pen(Look.Record, 1.5), new(head, 12), new(head, size.Height));
            ctx.DrawEllipse(Look.Record, null, new Point(head, 10), 5, 5);
        }
        ctx.DrawLine(line, new(Header - 1, 0), new(Header - 1, size.Height));
    }

    void DrawRuler(DrawingContext ctx, Size size, Pen line)
    {
        double[] steps = [0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600];
        double step = steps.FirstOrDefault(s => s * _scale >= 64, 1200);
        using var clip = ctx.PushClip(new Rect(Header, 0, Math.Max(0, size.Width - Header), Ruler));
        for (long n = (long)(_scrollX / step); ; n++)
        {
            double t = n * step, x = ToX(t);
            if (x > size.Width) break;
            ctx.DrawLine(line, new(x, 16), new(x, Ruler));
            for (int i = 1; i < 5; i++) ctx.DrawLine(line, new(x + i * step * _scale / 5, 21), new(x + i * step * _scale / 5, Ruler));
            string text = step < 1 ? $"{(int)t / 60}:{t % 60:00.0}" : $"{(int)t / 60}:{(int)Math.Round(t) % 60:00}";
            ctx.DrawText(Label(text, 10.5, Look.Dim), new Point(x + 3, 2));
        }
    }

    void DrawClip(DrawingContext ctx, Clip clip, double y)
    {
        double x = ToX(clip.Start), w = Math.Max(2, clip.Duration * _scale);
        if (x > Bounds.Width || x + w < Header) return;
        var rect = new Rect(x, y + 3, w, RowHeight - 6);
        bool selected = _editor.Marked.Contains(clip);
        var back = Brush.Parse(clip switch { VideoClip => "#2F5D8C", ImageClip => "#3B7A57", AudioClip => "#3A5F5B", _ => "#7A4B8C" });
        ctx.DrawRectangle(back, selected ? new Pen(Brushes.White, 2) : new Pen(Look.Back), rect, 4, 4);

        using (ctx.PushClip(rect.Deflate(1)))
        {
            if (clip is AudioClip audio) DrawWave(ctx, audio, rect);
            foreach (var (tr, left) in new[] { (clip.TransitionIn, true), (clip.TransitionOut, false) })
            {
                if (!tr.Active) continue;
                double len = Math.Min(tr.Duration, clip.Duration) * _scale;
                var area = left ? new Rect(x, rect.Y, len, rect.Height) : new Rect(rect.Right - len, rect.Y, len, rect.Height);
                ctx.FillRectangle(new SolidColorBrush(Colors.White, 0.22), area);
                var pen = new Pen(new SolidColorBrush(Colors.White, 0.8), 1.5);
                if (left) ctx.DrawLine(pen, area.BottomLeft, area.TopRight); else ctx.DrawLine(pen, area.TopLeft, area.BottomRight);
            }
            string name = clip is ShapeClip { Text.Length: > 0 } s ? s.Text.ReplaceLineEndings(" ") : clip.Name;
            // Stays readable while a long clip is scrolled
            ctx.DrawText(Label(name, 12, Look.Text), new Point(Math.Max(x, Header) + 7, rect.Y + 3));
            if (clip is VisualClip visual)
                foreach (double t in visual.KeyTimes) DrawKey(ctx, x + t * _scale, KeyY(y), selected);
        }
    }

    static void DrawKey(DrawingContext ctx, double x, double y, bool strong)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(x, y - 5), true);
            c.LineTo(new(x + 5, y)); c.LineTo(new(x, y + 5)); c.LineTo(new(x - 5, y));
            c.EndFigure(true);
        }
        ctx.DrawGeometry(strong ? Look.Key : Look.Dim, new Pen(Brushes.Black, 0.8), g);
    }

    void DrawWave(DrawingContext ctx, AudioClip clip, Rect rect)
    {
        var load = AudioData.Get(clip.Path);
        if (!load.IsCompleted)
        {
            if (_waiting.Add(clip.Path)) load.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(InvalidateVisual));
            return;
        }
        if (load.Result is not { } data) return;
        var pen = new Pen(new SolidColorBrush(Color.Parse("#7FD1C4")), 1);
        double middle = rect.Center.Y + 5, half = rect.Height / 2 - 6;
        for (double x = Math.Max(rect.X, Header); x < Math.Min(rect.Right, Bounds.Width); x += 2)
        {
            double t = (x - rect.X) / _scale + clip.In;
            int a = (int)(t * AudioData.PeaksPerSecond), b = Math.Max(a + 1, (int)((t + 2 / _scale) * AudioData.PeaksPerSecond));
            float peak = 0;
            for (int i = Math.Max(0, a); i < b && i < data.Peaks.Length; i++) peak = Math.Max(peak, data.Peaks[i]);
            double h = Math.Max(0.5, Math.Min(1, peak * clip.Volume) * half);
            ctx.DrawLine(pen, new(x, middle - h), new(x, middle + h));
        }
    }

    // ---- Mouse ----

    (Mode Mode, Clip? Clip, double Key) Hit(Point p)
    {
        if (p.X < Header) return (Mode.None, null, 0);
        if (p.Y < Ruler) return (Mode.Seek, null, 0);
        var rows = Rows;
        int row = RowAt(p.Y);
        if (row < 0 || row >= rows.Count) return (Mode.Seek, null, 0);
        double t = ToTime(p.X), edge = Edge / _scale;
        // The selected clip comes first, or its neighbour would hide its edge
        foreach (var c in rows[row].Clips.OrderBy(c => c != _editor.Selected))
        {
            if (t < c.Start || t > c.End) continue;
            if (c is VisualClip v && c == _editor.Selected && Math.Abs(p.Y - KeyY(RowY(row))) < 7)
                foreach (double k in v.KeyTimes)
                    if (Math.Abs(ToX(c.Start + k) - p.X) < 6) return (Mode.Key, c, k);
            if (c.Duration * _scale > 24)
            {
                if (t - c.Start < edge) return (Mode.TrimLeft, c, 0);
                if (c.End - t < edge) return (Mode.TrimRight, c, 0);
            }
            return (Mode.Move, c, 0);
        }
        return (Mode.Seek, null, 0);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (p.X < Header && p.Y >= Ruler)
        {
            var rows = Rows;
            int row = RowAt(p.Y);
            if (row >= rows.Count) return;
            if (buttons.IsRightButtonPressed) TrackMenu(rows[row]);
            else if (buttons.IsLeftButtonPressed) _editor.Edit(() => rows[row].Off = !rows[row].Off);
            return;
        }
        if (!buttons.IsLeftButtonPressed) return;
        (_mode, _clip, _key) = Hit(p);
        if (_clip != null && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0)
        {
            _editor.ToggleMark(_clip);
            (_mode, _clip) = (Mode.None, null);
            return;
        }
        _grabTime = ToTime(p.X);
        _moved = false;
        if (_clip != null)
        {
            _editor.Selected = _clip;
            (_start, _end) = (_clip.Start, _clip.End);
            _editor.Begin();
        }
        else if (_mode == Mode.Seek)
        {
            if (p.Y >= Ruler) _editor.Selected = null;
            Seek(p.X);
        }
        e.Pointer.Capture(this);
    }

    void Seek(double x) => _editor.Playhead = Math.Round(Math.Max(0, ToTime(x)) * _editor.Project.Fps) / _editor.Project.Fps;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_mode == Mode.None)
        {
            Cursor = new Cursor(Hit(p).Mode switch
            {
                Mode.TrimLeft or Mode.TrimRight => StandardCursorType.SizeWestEast,
                Mode.Key => StandardCursorType.Hand,
                _ => StandardCursorType.Arrow,
            });
            return;
        }
        if (_mode == Mode.Seek) { Seek(p.X); return; }
        if (_clip is not { } clip || _editor.Project.TrackOf(clip) is not { } track) return;
        double delta = ToTime(p.X) - _grabTime;
        if (!_moved && Math.Abs(delta * _scale) < 4 && (_mode != Mode.Move || Rows.IndexOf(track) == RowAt(p.Y))) return;
        _moved = true;

        switch (_mode)
        {
            case Mode.Move: Move(clip, track, delta, p.Y); break;
            case Mode.TrimLeft:
            {
                double floor = track.Clips.Where(c => c != clip && c.End <= _start + 0.001).Select(c => c.End).DefaultIfEmpty(0).Max();
                double start = Math.Clamp(Snap(_start + delta, clip), Math.Max(floor, clip.Start - clip.MaxExtendLeft), _end - 0.1);
                clip.MoveContent(start - clip.Start);
                (clip.Start, clip.Duration) = (start, _end - start);
                break;
            }
            case Mode.TrimRight:
            {
                double ceiling = track.Clips.Where(c => c != clip && c.Start >= _end - 0.001).Select(c => c.Start).DefaultIfEmpty(double.MaxValue).Min();
                double end = Math.Clamp(Snap(_end + delta, clip), clip.Start + 0.1, Math.Min(ceiling, clip.Start + clip.MaxDuration));
                clip.Duration = end - clip.Start;
                break;
            }
            case Mode.Key when clip is VisualClip v:
            {
                double to = Math.Round(Math.Clamp(ToTime(p.X) - clip.Start, 0, clip.Duration), 3);
                // Not onto another one, which would swallow it
                if (v.KeyTimes.Any(k => Math.Abs(k - _key) > 0.002 && Math.Abs(k - to) < 0.02)) return;
                v.MoveKeyframe(_key, to);
                _key = to;
                break;
            }
        }
        _editor.Touch();
    }

    void Move(Clip clip, Track track, double delta, double y)
    {
        var rows = Rows;
        int row = RowAt(y);
        var target = row >= 0 && row < rows.Count && rows[row].Kind == track.Kind ? rows[row] : track;

        double length = clip.Duration, start = _start + delta;
        double byStart = Snap(start, clip), byEnd = Snap(start + length, clip) - length;
        start = Math.Max(0, Math.Abs(byStart - start) > 0 && (byEnd == start || Math.Abs(byStart - start) <= Math.Abs(byEnd - start)) ? byStart : byEnd);
        if (!target.HasRoom(start, start + length, clip))
        {
            // Goes to the nearest place where it fits, next to another clip
            var places = target.Clips.Where(c => c != clip).SelectMany(c => new[] { c.End, c.Start - length })
                .Where(s => s >= 0 && target.HasRoom(s, s + length, clip)).ToList();
            if (places.Count == 0) return;
            start = places.MinBy(s => Math.Abs(s - start));
        }
        clip.Start = start;
        if (target != track) { track.Clips.Remove(clip); target.Clips.Add(clip); }
        target.Sort();
    }

    /// <summary>Pulls a time to the edge of another clip or the playhead when it is close.</summary>
    double Snap(double time, Clip clip)
    {
        var points = _editor.Project.AllClips.Where(c => c != clip).SelectMany(c => new[] { c.Start, c.End }).Append(0).Append(_editor.Playhead);
        double best = points.MinBy(p => Math.Abs(p - time));
        return Math.Abs(best - time) * _scale < 8 ? best : time;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_mode == Mode.Key && _clip != null) _editor.Playhead = _clip.Start + _key;
        (_mode, _clip) = (Mode.None, null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ZoomBy(Math.Pow(1.2, e.Delta.Y), Math.Max(Header, e.GetPosition(this).X));
        else
        {
            if (MaxScrollY > 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)) ScrollY -= e.Delta.Y * 40;
            else ScrollX -= (e.Delta.Y + e.Delta.X) * 80 / _scale;
        }
        e.Handled = true;
    }

    void TrackMenu(Track track)
    {
        var tracks = _editor.Project.Tracks;
        void Shift(int step) => _editor.Edit(() =>
        {
            var same = tracks.Where(t => t.Kind == track.Kind).ToList();
            int to = same.IndexOf(track) + step;
            if (to < 0 || to >= same.Count) return;
            int a = tracks.IndexOf(track), b = tracks.IndexOf(same[to]);
            (tracks[a], tracks[b]) = (tracks[b], tracks[a]);
        });
        MenuItem Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            return item;
        }
        int up = track.Kind == TrackKind.Visual ? 1 : -1;
        var menu = new ContextMenu
        {
            ItemsSource = new[]
            {
                Item("Move up", () => Shift(up)),
                Item("Move down", () => Shift(-up)),
                Item(track.Clips.Count == 0 ? "Delete track" : $"Delete track with {track.Clips.Count} clip(s)", () => _editor.Edit(() => tracks.Remove(track))),
            },
        };
        menu.Open(this);
    }
}

/// <summary>The tracks with scroll bars below and beside them.</summary>
public sealed class TimelineView : Grid
{
    bool _following;

    public TimelineView(TimelineControl tracks)
    {
        RowDefinitions = new RowDefinitions("*,Auto");
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        Background = Look.Back;
        var across = new ScrollBar { Orientation = Orientation.Horizontal, Visibility = ScrollBarVisibility.Visible, AllowAutoHide = false, Margin = new Thickness(TimelineControl.Header, 0, 0, 0) };
        var down = new ScrollBar { Orientation = Orientation.Vertical, Visibility = ScrollBarVisibility.Visible, AllowAutoHide = false, Margin = new Thickness(0, TimelineControl.Ruler, 0, 0) };
        SetRow(across, 1);
        SetColumn(down, 1);
        Children.AddRange([tracks, across, down]);

        across.ValueChanged += (_, e) => { if (!_following) tracks.ScrollX = e.NewValue; };
        down.ValueChanged += (_, e) => { if (!_following) tracks.ScrollY = e.NewValue; };
        void Follow()
        {
            // Setting the ends of a bar can move its value, which must not scroll the tracks
            bool before = _following;
            _following = true;
            Set(across, tracks.ScrollX, tracks.MaxScrollX, tracks.VisibleSeconds);
            Set(down, tracks.ScrollY, tracks.MaxScrollY, tracks.VisibleHeight);
            _following = before;
        }
        static void Set(ScrollBar bar, double value, double max, double page)
        {
            (bar.Maximum, bar.ViewportSize, bar.LargeChange, bar.SmallChange) = (Math.Max(0, max), page, page * 0.9, page * 0.1);
            bar.Value = value;
            bar.IsEnabled = max > 0;
        }
        tracks.ViewChanged += Follow;
        Follow();
    }
}
