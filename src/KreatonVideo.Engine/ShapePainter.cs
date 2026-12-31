using SkiaSharp;

namespace KreatonVideo.Engine;

static class ShapePainter
{
    static SKColor Parse(string color) => SKColor.TryParse(color, out var c) ? c : SKColors.Red;

    public static void Draw(SKCanvas canvas, ShapeClip s, SKRect b, float draw, double time)
    {
        if (draw <= 0) return;
        using var shadow = s.Shadow ? SKImageFilter.CreateDropShadow(0, 4, 6, 6, new SKColor(0, 0, 0, 130)) : null;
        if (shadow != null)
        {
            using var paint = new SKPaint { ImageFilter = shadow };
            // Without limits the shadow would be worked out for the whole picture, which is very slow
            var area = s.Kind == ShapeKind.Text ? SKRect.Union(b, TextArea(s, b)) : b;
            if (s.CanCurve)
            {
                using var curve = Curve(s, time, b.Left, b.Right);
                area = SKRect.Union(area, curve.Bounds);
            }
            area.Inflate(30 + (float)s.Thickness, 30 + (float)s.Thickness);
            canvas.SaveLayer(area, paint);
        }

        switch (s.Kind)
        {
            case ShapeKind.Arrow: DrawArrow(canvas, s, b, draw, time); break;
            case ShapeKind.Emoji: DrawEmoji(canvas, s, b, draw); break;
            case ShapeKind.Text: DrawText(canvas, s, b, draw); break;
            case ShapeKind.Highlight:
                // Drawn on from left to right, like a marker pen
                canvas.Save();
                canvas.ClipRect(new SKRect(b.Left, b.Top, b.Left + b.Width * draw, b.Bottom));
                using (var paint = new SKPaint { Color = Parse(s.Fill), IsAntialias = true })
                    canvas.DrawRoundRect(b, (float)s.CornerRadius, (float)s.CornerRadius, paint);
                canvas.Restore();
                break;
            default: DrawOutlined(canvas, s, b, draw, time); break;
        }
        if (shadow != null) canvas.Restore();
    }

    static void DrawOutlined(SKCanvas canvas, ShapeClip s, SKRect b, float draw, double time)
    {
        float t = (float)s.Thickness;
        var r = b;
        r.Inflate(-Math.Min(t, b.Width) / 2, -Math.Min(t, b.Height) / 2);
        if (s.Kind == ShapeKind.BlockArrow)
        {
            // Grows from its tail instead of having its outline drawn
            r.Right = r.Left + Math.Max(1, r.Width * draw);
            draw = 1;
        }
        using var path = s.Kind == ShapeKind.Line ? Curve(s, time, r.Left, r.Right) : new SKPath();
        switch (s.Kind)
        {
            case ShapeKind.Ellipse: path.AddOval(r); break;
            case ShapeKind.Line: break;
            case ShapeKind.BlockArrow: AddBlockArrow(path, r); break;
            case ShapeKind.Star: AddStar(path, r); break;
            case ShapeKind.Callout: AddCallout(path, r, (float)s.CornerRadius); break;
            default: path.AddRoundRect(r, (float)s.CornerRadius, (float)s.CornerRadius); break;
        }

        var fill = Parse(s.Fill);
        if (s.Kind != ShapeKind.Line && fill.Alpha > 0)
        {
            using var paint = new SKPaint { Color = fill.WithAlpha((byte)(fill.Alpha * draw)), IsAntialias = true };
            canvas.DrawPath(path, paint);
        }
        if (t > 0)
        {
            using var paint = Stroke(s);
            StrokePart(canvas, path, paint, draw);
        }
        if (s.Kind == ShapeKind.Callout)
            DrawText(canvas, s, new SKRect(b.Left + 16, b.Top + 8, b.Right - 16, b.Top + b.Height * 0.78f), draw);
    }

    static SKPaint Stroke(ShapeClip s) => new()
    {
        Color = Parse(s.Stroke), IsAntialias = true, Style = SKPaintStyle.Stroke,
        StrokeWidth = (float)s.Thickness, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
    };

    static void StrokePart(SKCanvas canvas, SKPath path, SKPaint paint, float draw)
    {
        if (draw >= 1) { canvas.DrawPath(path, paint); return; }
        using var measure = new SKPathMeasure(path, false);
        using var part = new SKPath();
        measure.GetSegment(0, measure.Length * draw, part, true);
        canvas.DrawPath(part, paint);
    }

    /// <summary>The line of a line or arrow: straight, or bent by its two handles.</summary>
    static SKPath Curve(ShapeClip s, double time, float left, float right)
    {
        var p = s.CurveAt(time);
        SKPoint At(int i) => new(left + (float)p[i].X * (right - left), (float)p[i].Y * (right - left));
        var path = new SKPath();
        path.MoveTo(At(0));
        path.CubicTo(At(1), At(2), At(3));
        return path;
    }

    /// <summary>The head follows the tip as the arrow is drawn, and points along the curve.</summary>
    static void DrawArrow(SKCanvas canvas, ShapeClip s, SKRect b, float draw, double time)
    {
        float t = Math.Max(1, (float)s.Thickness);
        float size = Math.Min(Math.Min(b.Height / 2, b.Width / 2), t * 4) * Math.Min(1, draw * 4);
        using var path = Curve(s, time, b.Left + t / 2, b.Right);
        using var measure = new SKPathMeasure(path, false, 4);
        float length = measure.Length * draw;
        if (length <= 0 || !measure.GetPosition(length, out var tip)) return;
        using var line = Stroke(s);
        float neck = length - size * 1.4f;
        if (neck > 0)
        {
            using var part = new SKPath();
            measure.GetSegment(0, neck, part, true);
            canvas.DrawPath(part, line);
        }
        // From the neck to the tip rather than the direction at the very tip, or the head would stand askew on a tight curve
        measure.GetPositionAndTangent(Math.Max(0, length - size * 1.25f), out var back, out var tangent);
        var d = tip - back;
        double angle = d.Length > 0.01f ? Math.Atan2(d.Y, d.X) : Math.Atan2(tangent.Y, tangent.X);
        canvas.Save();
        canvas.Translate(tip.X, tip.Y);
        canvas.RotateRadians((float)angle);
        using var head = new SKPath();
        head.MoveTo(0, 0);
        head.LineTo(-size * 1.6f, -size);
        head.LineTo(-size * 1.25f, 0);
        head.LineTo(-size * 1.6f, size);
        head.Close();
        using var fill = new SKPaint { Color = Parse(s.Stroke), IsAntialias = true };
        canvas.DrawPath(head, fill);
        canvas.Restore();
    }

    /// <summary>A full arrow with an outline. The head keeps its proportions when the arrow is made longer.</summary>
    static void AddBlockArrow(SKPath path, SKRect r)
    {
        float head = Math.Min(r.Height * 0.75f, r.Width), shaft = r.Height * 0.25f, neck = r.Right - head;
        path.MoveTo(r.Left, r.MidY - shaft);
        path.LineTo(neck, r.MidY - shaft);
        path.LineTo(neck, r.Top);
        path.LineTo(r.Right, r.MidY);
        path.LineTo(neck, r.Bottom);
        path.LineTo(neck, r.MidY + shaft);
        path.LineTo(r.Left, r.MidY + shaft);
        path.Close();
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (SKTextBlob? Blob, SKRect Bounds)> EmojiCache = new();

    /// <summary>Some emoji are made of several characters, which have to be joined into one picture.</summary>
    static (SKTextBlob? Blob, SKRect Bounds) ShapeEmoji(string text)
    {
        using var typeface = SKTypeface.FromFamilyName("Segoe UI Emoji");
        using var font = new SKFont(typeface, 200) { Subpixel = true, Hinting = SKFontHinting.None };
        using var shaper = new SkiaSharp.HarfBuzz.SKShaper(typeface);
        var result = shaper.Shape(text, font);
        var glyphs = result.Codepoints.Select(c => (ushort)c).ToArray();
        if (glyphs.Length == 0) return (null, SKRect.Empty);
        font.GetGlyphWidths(glyphs, out var boxes);
        var bounds = SKRect.Empty;
        for (int i = 0; i < glyphs.Length; i++)
        {
            boxes[i].Offset(result.Points[i]);
            if (boxes[i].Width > 0) bounds = bounds.IsEmpty ? boxes[i] : SKRect.Union(bounds, boxes[i]);
        }
        using var builder = new SKTextBlobBuilder();
        builder.AddPositionedRun(glyphs, font, result.Points);
        return (builder.Build(), bounds);
    }

    static void DrawEmoji(SKCanvas canvas, ShapeClip s, SKRect b, float draw)
    {
        if (string.IsNullOrWhiteSpace(s.Text)) return;
        var (blob, bounds) = EmojiCache.GetOrAdd(s.Text, ShapeEmoji);
        if (blob == null || bounds.IsEmpty) return;
        canvas.Save();
        if (draw < 1) canvas.ClipRect(new SKRect(b.Left, b.Top, b.Left + b.Width * draw, b.Bottom));
        float k = Math.Min(b.Width / bounds.Width, b.Height / bounds.Height);
        canvas.Translate(b.MidX, b.MidY);
        canvas.Scale(k);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        canvas.DrawText(blob, -bounds.MidX, -bounds.MidY, paint);
        canvas.Restore();
    }

    static void AddStar(SKPath path, SKRect r)
    {
        for (int i = 0; i < 10; i++)
        {
            double a = -Math.PI / 2 + i * Math.PI / 5;
            float k = i % 2 == 0 ? 0.5f : 0.21f;
            var p = new SKPoint(r.MidX + (float)Math.Cos(a) * r.Width * k, r.MidY + (float)Math.Sin(a) * r.Height * k);
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        path.Close();
    }

    static void AddCallout(SKPath path, SKRect r, float radius)
    {
        float bottom = r.Top + r.Height * 0.78f;
        using var body = new SKPath();
        body.AddRoundRect(new SKRect(r.Left, r.Top, r.Right, bottom), radius, radius);
        using var tail = new SKPath();
        tail.MoveTo(r.Left + r.Width * 0.2f, bottom - 1);
        tail.LineTo(r.Left + r.Width * 0.16f, r.Bottom);
        tail.LineTo(r.Left + r.Width * 0.38f, bottom - 1);
        tail.Close();
        using var both = body.Op(tail, SKPathOp.Union);
        path.AddPath(both ?? body);
    }

    static SKRect TextArea(ShapeClip s, SKRect b)
    {
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, (float)s.FontSize);
        var lines = Wrap(s.Text ?? "", font, b.Width);
        float w = lines.Max(l => font.MeasureText(l)) + font.Size / 2, h = lines.Count * font.Spacing;
        return SKRect.Create(b.MidX - w / 2, b.MidY - h / 2, w, h);
    }

    static void DrawText(SKCanvas canvas, ShapeClip s, SKRect b, float draw)
    {
        if (string.IsNullOrEmpty(s.Text)) return;
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, (float)s.FontSize) { Subpixel = true };
        using var paint = new SKPaint { Color = Parse(s.TextColor), IsAntialias = true };
        var lines = Wrap(s.Text, font, b.Width);
        int left = (int)Math.Ceiling(lines.Sum(l => l.Length) * draw);
        float step = font.Spacing, y = b.MidY - step * lines.Count / 2 - font.Metrics.Ascent;
        foreach (var line in lines)
        {
            if (left <= 0) break;
            // Typed out from where the finished line will start, so the text doesn't move while it appears
            float x = b.MidX - font.MeasureText(line) / 2;
            int n = Math.Min(left, line.Length);
            if (n < line.Length && n > 0 && char.IsHighSurrogate(line[n - 1])) n++;
            canvas.DrawText(line[..n], x, y, font, paint);
            left -= line.Length;
            y += step;
        }
    }

    static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = "";
            foreach (var word in paragraph.Split(' '))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && font.MeasureText(longer) > width) { lines.Add(line); line = word; }
                else line = longer;
            }
            lines.Add(line);
        }
        return lines;
    }
}
