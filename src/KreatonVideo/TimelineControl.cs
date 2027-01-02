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
    Track? _track;                              // the one that is being moved
    double _grabY, _level;
    readonly HashSet<string> _waiting = [];

    enum Mode { None, Seek, Move, TrimLeft, TrimRight, Key, Track }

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
    /// <summary>The height of a keyframe. Those of a sound sit on the line that shows its volume.</summary>
    static double KeyY(Clip clip, double key, double rowY) => clip is AudioClip a ? LevelY(a.Level.At(key), rowY) : rowY + RowHeight - 11;
    const double LevelLow = RowHeight - 8, LevelHigh = 8, MaxLevel = 2;
    static double LevelY(double level, double rowY) => rowY + LevelLow - Math.Clamp(level / MaxLevel, 0, 1) * (LevelLow - LevelHigh);

    /// <summary>Where a track is now, for the field its name is typed in. Null when it is gone.</summary>
    internal double? RowTop(Track track) => Rows.IndexOf(track) is >= 0 and var row ? RowY(row) : null;
    internal event Action<Track>? RenameAsked;
    /// <summary>The mouse is over a clip, which is shown at this place, or over none.</summary>
    internal event Action<Clip?, Rect>? Hovered;

    /// <summary>Another part of the tracks is shown, or there is more or less of them.</summary>
    public event Action? ViewChanged;

    void Moved()
    {
        _scrollY = Math.Clamp(_scrollY, 0, MaxScrollY);
        Hovered?.Invoke(null, default);
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    public double VisibleSeconds => Math.Max(1, Bounds.Width - Header) / _scale;
    public double VisibleHeight => Math.Max(1, Bounds.Height - Ruler);
    /// <summary>Far enough to have the end of the project in the middle, or as far as it has been scrolled.</summary>
    public double MaxScrollX => Math.Max(_scrollX, _editor.Project.Duration - Math.Min(VisibleSeconds, _editor.Project.Duration) / 2);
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
                DrawHeader(ctx, rows[i], y);
            }
        }
        DrawGuest(ctx, rows);
        if (rows.Count == 0 && _guest == null)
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

    static readonly Geometry Eye = Geometry.Parse(Icons.Eye), EyeOff = Geometry.Parse(Icons.EyeOff), Sound = Geometry.Parse(Icons.Sound), SoundOff = Geometry.Parse(Icons.SoundOff);

    void DrawHeader(DrawingContext ctx, Track track, double y)
    {
        ctx.FillRectangle(track == _track && _moved ? Look.Line : Look.Panel, new Rect(0, y + 1, Header - 2, RowHeight - 2));
        for (int i = 0; i < 6; i++) ctx.DrawEllipse(Look.Dim, null, new Point(7 + i % 2 * 4, y + RowHeight / 2 - 5 + i / 2 * 5), 1, 1);
        var name = Label(track.Name, 12, track.Off ? Look.Dim : Look.Text);
        (name.MaxTextWidth, name.MaxLineCount, name.Trimming) = (SwitchX - NameX - 4, 1, TextTrimming.CharacterEllipsis);
        ctx.DrawText(name, new Point(NameX, y + (RowHeight - name.Height) / 2));
        var icon = track.Kind == TrackKind.Visual ? track.Off ? EyeOff : Eye : track.Off ? SoundOff : Sound;
        using (ctx.PushTransform(Matrix.CreateScale(0.7, 0.7) * Matrix.CreateTranslation(SwitchX + 5, y + RowHeight / 2 - 8.4)))
            ctx.DrawGeometry(null, new Pen(track.Off ? Look.Record : Look.Text, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), icon);
    }

    // From left to right: dots to drag by, the name, and the eye or loudspeaker
    internal const double NameX = 18, SwitchX = 98;

    static string SwitchName(Track t) => t.Kind == TrackKind.Visual ? t.Off ? "Show" : "Hide" : t.Off ? "Unmute" : "Mute";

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
            string name = clip is ShapeClip { Text.Length: > 0 } s ? s.Text.ReplaceLineEndings(" ") + CopiedClips.NumberOf(s.Name) : clip.Name;
            // Stays readable while a long clip is scrolled
            ctx.DrawText(Label(name, 12, Look.Text), new Point(Math.Max(x, Header) + 7, rect.Y + 3));
            if (clip is AudioClip sound && (selected || sound.Level.IsAnimated)) DrawLevel(ctx, sound, x, y);
            foreach (double t in clip.KeyTimes) DrawKey(ctx, x + t * _scale, KeyY(clip, t, y), selected);
        }
    }

    void DrawLevel(DrawingContext ctx, AudioClip clip, double x, double y)
    {
        double from = Math.Max(x, Header), to = Math.Min(x + clip.Duration * _scale, Bounds.Width);
        var line = new StreamGeometry();
        using (var c = line.Open())
        {
            Point At(double px) => new(px, LevelY(clip.Level.At((px - x) / _scale), y));
            c.BeginFigure(At(from), false);
            if (clip.Level.IsAnimated) for (double px = from + 2; px < to; px += 2) c.LineTo(At(px));
            c.LineTo(At(Math.Max(from, to)));
            c.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(Look.Key, 1.2), line);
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
            double h = Math.Max(0.5, Math.Min(1, peak * clip.Level.At(t - clip.In)) * half);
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
            if (c == _editor.Selected)
                foreach (double k in c.KeyTimes)
                    if (Math.Abs(ToX(c.Start + k) - p.X) < 6 && Math.Abs(p.Y - KeyY(c, k, RowY(row))) < 7) return (Mode.Key, c, k);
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
        Hovered?.Invoke(null, default);
        Focus();
        var p = e.GetPosition(this);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (p.X < Header && p.Y >= Ruler)
        {
            var rows = Rows;
            int row = RowAt(p.Y);
            if (row >= rows.Count) return;
            if (buttons.IsRightButtonPressed) TrackMenu(rows[row]);
            else if (!buttons.IsLeftButtonPressed) return;
            else if (p.X >= SwitchX) Switch(rows[row]);
            else if (e.ClickCount == 2) AskName(rows[row]);
            else
            {
                (_mode, _track, _moved) = (Mode.Track, rows[row], false);
                _editor.Begin();
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }
        if (buttons.IsRightButtonPressed && Hit(p).Clip is { } under)
        {
            // One of several selected clips stands for all of them
            if (!_editor.Marked.Contains(under)) _editor.Selected = under;
            ClipMenu();
            e.Handled = true;
        }
        if (!buttons.IsLeftButtonPressed) return;
        (_mode, _clip, _key) = Hit(p);
        if (_clip != null && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0)
        {
            _editor.ToggleMark(_clip);
            (_mode, _clip) = (Mode.None, null);
            return;
        }
        (_grabTime, _grabY) = (ToTime(p.X), p.Y);
        if (_mode == Mode.Key && _clip is AudioClip sound) _level = sound.Level.At(_key);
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

    internal void Rename(Track track, string name) => _editor.Edit(() => track.Name = name);
    void Switch(Track track) => _editor.Edit(() => track.Off = !track.Off);

    /// <summary>The track that is dragged takes the place of the one below the mouse, among those of its kind.</summary>
    void MoveTrack(double y)
    {
        var rows = Rows;
        int from = _track == null ? -1 : rows.IndexOf(_track);
        if (from < 0) return;
        int to = Math.Clamp(RowAt(Math.Clamp(y, Ruler, Math.Max(Ruler, Bounds.Height - 1))), rows.FindIndex(t => t.Kind == _track!.Kind), rows.FindLastIndex(t => t.Kind == _track!.Kind));
        if (to == from) return;
        _moved = true;
        _editor.Project.MoveTrack(_track!, rows[to]);
        _editor.Touch();
        ShowRow(to);        // goes along when it is dragged past the tracks in view
    }

    void ShowRow(int row)
    {
        if (RowY(row) < Ruler) ScrollY -= Ruler - RowY(row);
        else if (RowY(row) + RowHeight > Bounds.Height) ScrollY += RowY(row) + RowHeight - Bounds.Height;
    }

    void AskName(Track track)
    {
        ShowRow(Rows.IndexOf(track));
        RenameAsked?.Invoke(track);
    }

    // ---- From the clip list ----

    (LibraryItem Item, Track? Track, double Start)? _guest;

    /// <summary>The place in the project below the mouse, or null when it isn't over the tracks.</summary>
    public (Track? Track, double Time)? TargetAt(LibraryItem item, Point p)
    {
        if (!new Rect(Bounds.Size).Contains(p)) return null;
        var rows = Rows;
        int row = p.Y < Ruler ? -1 : RowAt(p.Y);
        return (row >= 0 && row < rows.Count ? rows[row] : null, Snap(Math.Max(0, ToTime(Math.Max(Header, p.X))), null));
    }

    /// <summary>Shows where a file from the clip list would go. Tells whether it can be dropped there.</summary>
    public bool Hover(LibraryItem item, Point p)
    {
        _guest = null;
        if (TargetAt(item, p) is { } target)
        {
            var (track, start) = Importer.Target(_editor.Project, item, target.Time, target.Track);
            _guest = (item, track, start);
        }
        InvalidateVisual();
        return _guest != null;
    }

    public void EndHover()
    {
        _guest = null;
        InvalidateVisual();
    }

    void DrawGuest(DrawingContext ctx, List<Track> rows)
    {
        if (_guest is not { } g) return;
        var clip = g.Track == null ? g.Item.Main : g.Item.Clips.First(c => LibraryItem.KindOf(c) == g.Track.Kind);
        // A new track has no row yet, so it is shown in the free space below the others
        var rect = new Rect(ToX(g.Start), RowY(g.Track == null ? rows.Count : rows.IndexOf(g.Track)) + 3, Math.Max(4, clip.Duration * _scale), RowHeight - 6);
        using (ctx.PushClip(new Rect(Header, Ruler, Math.Max(0, Bounds.Width - Header), Math.Max(0, Bounds.Height - Ruler))))
        {
            ctx.DrawRectangle(new SolidColorBrush(Colors.White, 0.18), new Pen(Brushes.White, 1.5, DashStyle.Dash), rect, 4, 4);
            ctx.DrawText(Label(g.Track == null ? g.Item.Name + "  (new track)" : g.Item.Name, 12, Look.Text), new Point(Math.Max(rect.X, Header) + 7, rect.Y + 3));
        }
    }

    void Seek(double x) => _editor.Playhead = Math.Round(Math.Max(0, ToTime(x)) * _editor.Project.Fps) / _editor.Project.Fps;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_mode == Mode.Track) { MoveTrack(p.Y); return; }
        if (_mode == Mode.None)
        {
            var over = p.X < Header && p.Y >= Ruler && RowAt(p.Y) is var at && at < Rows.Count ? Rows[at] : null;
            string? tip = over == null ? null : p.X >= SwitchX ? $"{SwitchName(over)} this track" : $"{over.Name}: drag to move the track, double-click to rename it";
            if (!Equals(ToolTip.GetTip(this), tip)) ToolTip.SetTip(this, tip);
            var (mode, under, _) = Hit(p);
            Hovered?.Invoke(under, new Rect(p.X, RowY(RowAt(p.Y)), 1, RowHeight));
            if (over != null)
            {
                Cursor = new Cursor(p.X >= SwitchX ? StandardCursorType.Hand : p.X < NameX ? StandardCursorType.SizeNorthSouth : StandardCursorType.Arrow);
                return;
            }
            Cursor = new Cursor(mode switch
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
        if (!_moved && Math.Abs(delta * _scale) < 4 && (_mode != Mode.Key || clip is not AudioClip || Math.Abs(p.Y - _grabY) < 4) && (_mode != Mode.Move || Rows.IndexOf(track) == RowAt(p.Y))) return;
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
            case Mode.Key:
            {
                // Sideways changes only the time, until the mouse goes up or down as well
                if (clip is AudioClip sound && (Math.Abs(p.Y - _grabY) >= 4 || sound.Level.At(_key) != _level))
                    sound.Level.SetKey(_key, Math.Round(Math.Clamp(_level + (_grabY - p.Y) / (LevelLow - LevelHigh) * MaxLevel, 0, MaxLevel), 2));
                double to = Math.Round(Math.Clamp(ToTime(p.X) - clip.Start, 0, clip.Duration), 3);
                // Not onto another one, which would swallow it
                if (clip.KeyTimes.Any(k => Math.Abs(k - _key) > 0.002 && Math.Abs(k - to) < 0.02)) break;
                clip.MoveKeyframe(_key, to);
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
        if (target.Nearest(start, length, clip) is not { } place) return;
        start = place;
        clip.Start = start;
        if (target != track) { track.Clips.Remove(clip); target.Clips.Add(clip); }
        target.Sort();
    }

    /// <summary>Pulls a time to the edge of another clip or the playhead when it is close.</summary>
    double Snap(double time, Clip? clip)
    {
        var points = _editor.Project.AllClips.Where(c => c != clip).SelectMany(c => new[] { c.Start, c.End }).Append(0).Append(_editor.Playhead);
        double best = points.MinBy(p => Math.Abs(p - time));
        return Math.Abs(best - time) * _scale < 8 ? best : time;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_mode == Mode.Key && _clip != null) _editor.Playhead = _clip.Start + _key;
        (_mode, _clip, _track) = (Mode.None, null, null);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hovered?.Invoke(null, default);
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

    /// <summary>The menu that was opened last with the right button.</summary>
    public ContextMenu? Menu { get; private set; }

    static MenuItem Item(string text, Action action)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => action();
        return item;
    }

    void ClipMenu()
    {
        string what = _editor.Marked.Count == 1 ? "Remove" : $"Remove {_editor.Marked.Count} clips";
        Menu = new ContextMenu { ItemsSource = new[] { Item(what, () => _editor.RemoveMarked(false)), Item(what + (_editor.Marked.Count == 1 ? " and close the gap" : " and close the gaps"), () => _editor.RemoveMarked(true)) } };
        Menu.Open(this);
    }

    void TrackMenu(Track track)
    {
        var tracks = _editor.Project.Tracks;
        void Shift(int step) => _editor.Edit(() =>
        {
            var same = tracks.Where(t => t.Kind == track.Kind).ToList();
            int to = same.IndexOf(track) + step;
            if (to < 0 || to >= same.Count) return;
            _editor.Project.MoveTrack(track, same[to]);
        });
        int up = track.Kind == TrackKind.Visual ? 1 : -1;
        Menu = new ContextMenu
        {
            ItemsSource = new[]
            {
                Item("Rename…", () => AskName(track)),
                Item(SwitchName(track), () => Switch(track)),
                Item("Move up", () => Shift(up)),
                Item("Move down", () => Shift(-up)),
                Item(track.Clips.Count == 0 ? "Remove track" : $"Remove track with {track.Clips.Count} clip(s)", () => _editor.Edit(() => tracks.Remove(track))),
            },
        };
        Menu.Open(this);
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
        var across = new PanBar { Margin = new Thickness(TimelineControl.Header, 3, 4, 4) };
        var down = new ScrollBar { Orientation = Orientation.Vertical, Visibility = ScrollBarVisibility.Visible, AllowAutoHide = false, Margin = new Thickness(0, TimelineControl.Ruler, 0, 0) };
        SetRow(across, 1);
        SetColumn(down, 1);
        Children.AddRange([tracks, across, down, new ClipInfo(tracks)]);

        // The name of a track is typed right where it stands
        Track? renamed = null;
        var name = new TextBox
        {
            IsVisible = false, Width = TimelineControl.SwitchX - TimelineControl.NameX + 22, MinHeight = 0, Height = 26, Padding = new Thickness(4, 3), FontSize = 12, MaxLength = 60,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Avalonia.Automation.AutomationProperties.SetName(name, "Track name");
        Children.Add(name);
        void Place()
        {
            if (renamed == null) return;
            if (tracks.RowTop(renamed) is { } top && top > TimelineControl.Ruler - 10 && top < tracks.Bounds.Height - 20) name.Margin = new Thickness(TimelineControl.NameX - 6, top + 10, 0, 0);
            else End(true);
        }
        void End(bool keep)
        {
            if (renamed is not { } track) return;
            renamed = null;
            name.IsVisible = false;
            string text = name.Text?.Trim() ?? "";
            if (keep && text.Length > 0 && text != track.Name && tracks.RowTop(track) != null) tracks.Rename(track, text);
        }
        tracks.RenameAsked += track =>
        {
            End(true);
            (renamed, name.Text, name.IsVisible) = (track, track.Name, true);
            Place();
            name.Focus();
            name.SelectAll();
        };
        name.LostFocus += (_, _) => End(true);
        name.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            End(e.Key == Key.Enter);
            tracks.Focus();
            e.Handled = true;
        };
        tracks.ViewChanged += Place;

        across.Panned += v => tracks.ScrollX = v;
        down.ValueChanged += (_, e) => { if (!_following) tracks.ScrollY = e.NewValue; };
        void Follow()
        {
            // Setting the ends of a bar can move its value, which must not scroll the tracks
            bool before = _following;
            _following = true;
            across.Show(tracks.ScrollX, tracks.MaxScrollX, tracks.VisibleSeconds);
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

/// <summary>A slider that pans the tracks. The length of its handle shows how much of the time is in view.</summary>
public sealed class PanBar : Control
{
    static readonly IBrush Handle = Brush.Parse("#6F757E"), HandleOver = Brush.Parse("#9DA1A8");
    double _value, _max, _page = 1;
    double? _grab;      // how far into the handle it is held

    public PanBar()
    {
        Height = 12;
        ToolTip.SetTip(this, "Drag to pan the tracks (Shift+wheel)");
        Avalonia.Automation.AutomationProperties.SetName(this, "Pan the tracks");
    }

    public event Action<double>? Panned;

    public void Show(double value, double max, double page)
    {
        (_value, _max, _page) = (value, Math.Max(0, max), page);
        InvalidateVisual();
    }

    double Length => Math.Min(Bounds.Width, Math.Max(36, Bounds.Width * _page / (_max + _page)));
    double Room => Bounds.Width - Length;
    /// <summary>The handle, from its left to its right end.</summary>
    public (double From, double To) Thumb => (_max > 0 ? Room * Math.Min(1, _value / _max) : 0) is var x ? (x, x + Length) : default;

    public override void Render(DrawingContext ctx)
    {
        double round = Bounds.Height / 2;
        ctx.DrawRectangle(Look.Line, null, new Rect(Bounds.Size), round, round);
        ctx.DrawRectangle(_grab != null || IsPointerOver ? HandleOver : Handle, null, new Rect(Thumb.From, 0, Length, Bounds.Height), round, round);
    }

    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); InvalidateVisual(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        double x = e.GetPosition(this).X;
        // Beside the handle, it jumps to the mouse
        _grab = x >= Thumb.From && x <= Thumb.To ? x - Thumb.From : Length / 2;
        e.Pointer.Capture(this);
        e.Handled = true;
        Pan(x);
    }

    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); Pan(e.GetPosition(this).X); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); _grab = null; InvalidateVisual(); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _grab = null; InvalidateVisual(); }

    void Pan(double x)
    {
        if (_grab is { } grab && Room > 0 && _max > 0) Panned?.Invoke(Math.Clamp((x - grab) / Room, 0, 1) * _max);
    }
}
