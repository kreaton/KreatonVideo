using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using KreatonVideo.Engine;

namespace KreatonVideo;

/// <summary>Shows the picture, with handles to move, resize and turn the selected clip.</summary>
public sealed class PreviewControl : Control
{
    readonly Editor _editor;
    Bitmap? _picture;
    Grip _grip;
    Point _press;
    (double X, double Y)[] _curve = [];
    (double X, double Y, double W, double H, double R) _from;
    bool _moved, _guideX, _guideY;

    enum Grip { None, Move, Rotate, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Bend, Curve1, Curve2 }
    const double RotateArm = 26;

    /// <summary>Asks for a new picture, as the size on the screen changed.</summary>
    public event Action? SizeNeeded;

    public PreviewControl(Editor editor)
    {
        _editor = editor;
        Focusable = true;
        ClipToBounds = true;
        editor.Changed += InvalidateVisual;
        editor.SelectionChanged += InvalidateVisual;
        editor.PlayheadChanged += InvalidateVisual;
        SizeChanged += (_, _) => SizeNeeded?.Invoke();
    }

    public void SetPicture(Bitmap picture)
    {
        _picture = picture;
        InvalidateVisual();
    }

    double Zoom => Math.Max(0.01, Math.Min((Bounds.Width - 24) / _editor.Project.Width, (Bounds.Height - 24) / _editor.Project.Height));

    Rect Frame
    {
        get
        {
            double w = _editor.Project.Width * Zoom, h = _editor.Project.Height * Zoom;
            return new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
        }
    }

    /// <summary>How many pixels the picture takes up. No more than the project has are worth drawing.</summary>
    public PixelSize PictureSize
    {
        get
        {
            double k = Math.Min(1, Zoom * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
            return new PixelSize((int)Math.Round(_editor.Project.Width * k), (int)Math.Round(_editor.Project.Height * k));
        }
    }

    Point ToProject(Point p) => new((p.X - Frame.X) / Zoom, (p.Y - Frame.Y) / Zoom);

    (VisualClip Clip, double Time)? Active =>
        _editor.Selected is VisualClip c && _editor.Playhead >= c.Start && _editor.Playhead <= c.End ? (c, _editor.Playhead - c.Start) : null;

    static Point Rotate(double x, double y, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return new(x * Math.Cos(a) - y * Math.Sin(a), x * Math.Sin(a) + y * Math.Cos(a));
    }

    static readonly (Grip Grip, double X, double Y)[] Handles =
    [
        (Grip.TopLeft, -1, -1), (Grip.Top, 0, -1), (Grip.TopRight, 1, -1), (Grip.Right, 1, 0),
        (Grip.BottomRight, 1, 1), (Grip.Bottom, 0, 1), (Grip.BottomLeft, -1, 1), (Grip.Left, -1, 0),
    ];

    /// <summary>A place on the selected clip in screen coordinates; the edges are at -1 and 1.</summary>
    Point OnClip(VisualClip c, double t, double x, double y, double extraY = 0, double extraX = 0)
    {
        var p = Rotate(x * c.Width.At(t) / 2 * Zoom + extraX, y * c.Height.At(t) / 2 * Zoom + extraY, c.Rotation.At(t));
        return new(Frame.X + c.X.At(t) * Zoom + p.X, Frame.Y + c.Y.At(t) * Zoom + p.Y);
    }

    /// <summary>The handles that bend the selected line. The two bezier handles show once it is bent.</summary>
    List<(Grip Grip, Point P)> CurveHandles(VisualClip c, double t)
    {
        if (c is not ShapeClip { CanCurve: true } s || s.Width.At(t) * Zoom < 48) return [];
        Point On((double X, double Y) p)
        {
            double w = s.Width.At(t) * Zoom;
            var r = Rotate((p.X - 0.5) * w, p.Y * w, s.Rotation.At(t));
            return new(Frame.X + s.X.At(t) * Zoom + r.X, Frame.Y + s.Y.At(t) * Zoom + r.Y);
        }
        var points = s.CurveAt(t);
        return s.IsCurved ? [(Grip.Curve1, On(points[1])), (Grip.Curve2, On(points[2])), (Grip.Bend, On(s.CurveMiddle(t)))] : [(Grip.Bend, On(s.CurveMiddle(t)))];
    }

    /// <summary>The knob that turns the clip, and where its arm begins. A line has it past its end, as bending uses the space above.</summary>
    (Point From, Point Knob) RotateKnob(VisualClip c, double t) => c is ShapeClip { CanCurve: true }
        ? (OnClip(c, t, 1, 0), OnClip(c, t, 1, 0, 0, RotateArm))
        : (OnClip(c, t, 0, -1), OnClip(c, t, 0, -1, -RotateArm));

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Look.Back, new Rect(Bounds.Size));
        var frame = Frame;
        ctx.FillRectangle(Brushes.Black, frame);
        if (_picture != null) ctx.DrawImage(_picture, new Rect(_picture.Size), frame);

        if (Active is not { } a) return;
        var (c, t) = a;
        var pen = new Pen(Look.Accent, 1.5);
        Point tl = OnClip(c, t, -1, -1), tr = OnClip(c, t, 1, -1), br = OnClip(c, t, 1, 1), bl = OnClip(c, t, -1, 1);
        ctx.DrawLine(pen, tl, tr); ctx.DrawLine(pen, tr, br); ctx.DrawLine(pen, br, bl); ctx.DrawLine(pen, bl, tl);
        var (arm, knob) = RotateKnob(c, t);
        ctx.DrawLine(pen, arm, knob);
        ctx.DrawEllipse(Brushes.White, pen, knob, 5, 5);
        foreach (var (_, x, y) in Handles)
        {
            var p = OnClip(c, t, x, y);
            ctx.DrawRectangle(Brushes.White, pen, new Rect(p.X - 4, p.Y - 4, 8, 8));
        }
        foreach (var (grip, p) in CurveHandles(c, t))
        {
            if (grip != Grip.Bend) ctx.DrawLine(new Pen(Look.Key, 1), OnClip(c, t, grip == Grip.Curve1 ? -1 : 1, 0), p);
            ctx.DrawEllipse(grip == Grip.Bend ? Brushes.White : Look.Key, pen, p, 5, 5);
        }
        var guide = new Pen(Look.Key, 1, DashStyle.Dash);
        if (_guideX) ctx.DrawLine(guide, new(frame.Center.X, frame.Top), new(frame.Center.X, frame.Bottom));
        if (_guideY) ctx.DrawLine(guide, new(frame.Left, frame.Center.Y), new(frame.Right, frame.Center.Y));
    }

    Grip GripAt(Point p)
    {
        if (Active is not { } a) return Grip.None;
        static bool Near(Point a, Point b) => Math.Abs(a.X - b.X) <= 8 && Math.Abs(a.Y - b.Y) <= 8;
        if (Near(p, RotateKnob(a.Clip, a.Time).Knob)) return Grip.Rotate;
        foreach (var (grip, at) in CurveHandles(a.Clip, a.Time))
            if (Near(p, at)) return grip;
        foreach (var (grip, x, y) in Handles)
            if (Near(p, OnClip(a.Clip, a.Time, x, y))) return grip;
        return Contains(a.Clip, a.Time, ToProject(p)) ? Grip.Move : Grip.None;
    }

    bool Contains(VisualClip c, double t, Point p)
    {
        var local = Rotate(p.X - c.X.At(t), p.Y - c.Y.At(t), -c.Rotation.At(t));
        double slack = 4 / Zoom;
        if (c is ShapeClip { IsCurved: true } s)
        {
            // A bent line can lie outside its box
            var q = s.CurveAt(t);
            double w = s.Width.At(t), reach = Math.Max(6 / Zoom, s.Thickness);
            for (int i = 0; i <= 40; i++)
            {
                double k = i / 40.0, m = 1 - k, k1 = 3 * m * m * k, k2 = 3 * m * k * k, k3 = k * k * k;
                double x = (k1 * q[1].X + k2 * q[2].X + k3 - 0.5) * w, y = (k1 * q[1].Y + k2 * q[2].Y) * w;
                if (Math.Abs(local.X - x) <= Math.Max(reach, w / 40) && Math.Abs(local.Y - y) <= reach) return true;
            }
        }
        return Math.Abs(local.X) <= c.Width.At(t) / 2 + slack && Math.Abs(local.Y) <= c.Height.At(t) / 2 + slack;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        _press = e.GetPosition(this);
        var grip = GripAt(_press);
        if (grip is Grip.None or Grip.Move)
        {
            // The topmost clip under the mouse
            var point = ToProject(_press);
            double now = _editor.Playhead;
            var hit = _editor.Project.Tracks.Where(t => t is { Kind: TrackKind.Visual, Off: false }).Reverse()
                .Select(t => t.At(now)).OfType<VisualClip>().FirstOrDefault(c => Contains(c, now - c.Start, point));
            _editor.Selected = hit;
            grip = hit != null ? Grip.Move : Grip.None;
        }
        if (grip == Grip.None || Active is not { } a) return;
        var (clip, time) = a;
        _from = (clip.X.At(time), clip.Y.At(time), clip.Width.At(time), clip.Height.At(time), clip.Rotation.At(time));
        if (grip == Grip.Bend && e.ClickCount == 2)
        {
            _editor.Edit(() => ((ShapeClip)clip).Straighten());
            return;
        }
        if (clip is ShapeClip { CanCurve: true } line) _curve = line.CurveAt(time);
        (_grip, _moved) = (grip, false);
        _editor.Begin();
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_grip == Grip.None)
        {
            Cursor = new Cursor(GripAt(p) switch
            {
                Grip.Move => StandardCursorType.SizeAll,
                Grip.Rotate or Grip.Bend or Grip.Curve1 or Grip.Curve2 => StandardCursorType.Hand,
                Grip.None => StandardCursorType.Arrow,
                _ => StandardCursorType.Cross,
            });
            return;
        }
        if (Active is not { } a) return;
        if (!_moved && Math.Abs(p.X - _press.X) + Math.Abs(p.Y - _press.Y) < 3) return;
        _moved = true;
        var (c, t) = a;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        double dx = (p.X - _press.X) / Zoom, dy = (p.Y - _press.Y) / Zoom;

        if (_grip == Grip.Move)
        {
            double x = _from.X + dx, y = _from.Y + dy, snap = 7 / Zoom;
            _guideX = Math.Abs(x - _editor.Project.Width / 2.0) < snap;
            _guideY = Math.Abs(y - _editor.Project.Height / 2.0) < snap;
            c.X.Set(t, _guideX ? _editor.Project.Width / 2.0 : Math.Round(x));
            c.Y.Set(t, _guideY ? _editor.Project.Height / 2.0 : Math.Round(y));
        }
        else if (_grip == Grip.Rotate)
        {
            var at = ToProject(p);
            double angle = Math.Atan2(at.Y - _from.Y, at.X - _from.X) * 180 / Math.PI + (c is ShapeClip { CanCurve: true } ? 0 : 90);
            // Takes the shortest way from where it was, so that a clip can be turned round more than once
            angle += 360 * Math.Round((c.Rotation.At(t) - angle) / 360);
            c.Rotation.Set(t, shift ? Math.Round(angle / 15) * 15 : Math.Round(angle));
        }
        else if (_grip is Grip.Bend or Grip.Curve1 or Grip.Curve2)
        {
            var s = (ShapeClip)c;
            var by = Rotate(dx, dy, -_from.R);
            double bx = by.X / _from.W, bv = by.Y / _from.W;
            var (one, two) = (_curve[1], _curve[2]);
            if (_grip == Grip.Bend)
            {
                // Moving both handles by 4/3 makes the middle follow the mouse exactly
                one = (one.X + bx * 4 / 3, one.Y + bv * 4 / 3);
                two = (two.X + bx * 4 / 3, two.Y + bv * 4 / 3);
                // Close to straight means straight, which is hard to hit by hand
                if (Math.Abs(3 * (one.Y + two.Y) / 8) * _from.W * Zoom < 4) (one, two) = ((1 / 3.0, 0), (2 / 3.0, 0));
            }
            else if (_grip == Grip.Curve1) one = (one.X + bx, one.Y + bv);
            else two = (two.X + bx, two.Y + bv);
            s.SetCurve(t, one.X, one.Y, two.X, two.Y);
        }
        else
        {
            var (_, hx, hy) = Handles.First(h => h.Grip == _grip);
            var local = Rotate(dx, dy, -_from.R);
            double w = hx == 0 ? _from.W : Math.Max(4, _from.W + local.X * hx);
            double h = hy == 0 ? _from.H : Math.Max(4, _from.H + local.Y * hy);
            // Pictures keep their proportions at the corners, shapes are free; Shift swaps that
            if (hx != 0 && hy != 0 && (c is ShapeClip { Kind: not ShapeKind.Emoji }) == shift)
            {
                double k = Math.Max(w / _from.W, h / _from.H);
                (w, h) = (_from.W * k, _from.H * k);
            }
            (w, h) = (Math.Round(w), Math.Round(h));
            // The opposite side stays where it is
            var move = Rotate((w - _from.W) / 2 * hx, (h - _from.H) / 2 * hy, _from.R);
            c.Width.Set(t, w); c.Height.Set(t, h);
            c.X.Set(t, _from.X + move.X); c.Y.Set(t, _from.Y + move.Y);
        }
        _editor.Touch();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _grip = Grip.None;
        _guideX = _guideY = false;
        InvalidateVisual();
    }
}
