using System.Text.Json;
using SkiaSharp;

namespace KreatonVideo.Engine;

public sealed record CursorSample(double T, float X, float Y, int Shape);
public sealed record CursorClick(double T, float X, float Y, int Button);
public sealed record CursorShape(string Png, int HotX, int HotY);

/// <summary>The mouse during a recording, in pixels of the recorded picture and seconds of the recorded video.</summary>
public sealed class CursorTrack
{
    public List<CursorSample> Samples { get; set; } = [];
    public List<CursorClick> Clicks { get; set; } = [];
    public List<CursorShape> Shapes { get; set; } = [];

    SKImage?[]? _images;

    public static CursorTrack Load(string path) =>
        JsonSerializer.Deserialize<CursorTrack>(File.ReadAllText(path)) ?? throw new InvalidDataException("The mouse file is empty.");

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));

    public SKImage? Image(int shape)
    {
        if (shape < 0 || shape >= Shapes.Count) return null;
        _images ??= new SKImage?[Shapes.Count];
        return _images[shape] ??= SKImage.FromEncodedData(Convert.FromBase64String(Shapes[shape].Png));
    }

    /// <summary>The last sample at or before a time, or -1.</summary>
    int IndexAt(double t)
    {
        int lo = 0, hi = Samples.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Samples[mid].T <= t) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    public CursorSample? At(double t)
    {
        if (Samples.Count == 0) return null;
        int i = IndexAt(t);
        if (i < 0) return Samples[0];
        if (i == Samples.Count - 1) return Samples[i];
        CursorSample a = Samples[i], b = Samples[i + 1];
        double span = b.T - a.T;
        // A mouse at rest gives no samples, so a long gap means it stood still until just before the next one
        double p = span <= 0 ? 0 : span > 0.05 ? Math.Max(0, (t - (b.T - 0.02)) / 0.02) : (t - a.T) / span;
        return a with { T = t, X = a.X + (b.X - a.X) * (float)p, Y = a.Y + (b.Y - a.Y) * (float)p };
    }

    /// <summary>The position with hand tremor evened out, but exact around clicks so that they hit what was clicked.</summary>
    public CursorSample? SmoothAt(double t)
    {
        if (At(t) is not { } raw) return null;
        const double window = 0.12;
        double x = 0, y = 0, sum = 0;
        for (int i = -6; i <= 6; i++)
        {
            double w = Math.Exp(-i * i / 12.0);
            var s = At(t + i * window / 6)!;
            x += s.X * w; y += s.Y * w; sum += w;
        }
        double nearest = double.MaxValue;
        foreach (var c in Clicks) nearest = Math.Min(nearest, Math.Abs(c.T - t));
        double k = Math.Clamp(nearest / 0.25, 0, 1);
        return raw with { X = (float)(raw.X + (x / sum - raw.X) * k), Y = (float)(raw.Y + (y / sum - raw.Y) * k) };
    }

    /// <summary>1 while the mouse is in use, falling to 0 when it has been still for two seconds.</summary>
    public double Activity(double t)
    {
        int i = IndexAt(t);
        double last = i < 0 ? double.MinValue : Samples[i].T;
        foreach (var c in Clicks) if (c.T <= t) last = Math.Max(last, c.T);
        double next = i + 1 < Samples.Count ? Samples[i + 1].T : double.MaxValue;
        return Math.Max(Math.Clamp((2.3 - (t - last)) / 0.3, 0, 1), Math.Clamp((0.2 - (next - t)) / 0.2, 0, 1));
    }
}
