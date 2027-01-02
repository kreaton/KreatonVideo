using System.Text.Json;
using SkiaSharp;

namespace KreatonVideo.Engine;

/// <summary>A key that was pressed, with the ones held down. Typed tells plain text from shortcuts and special keys.</summary>
public sealed record KeyPress(double T, List<string> Keys, bool Typed)
{
    public string Text => Typed ? Keys[^1] : string.Join("+", Keys);
}

/// <summary>Keypresses that belong together: a shortcut, used once or several times in a row, or a piece of typed text.</summary>
public sealed record KeyGroup(List<KeyPress> Presses)
{
    public double Start => Presses[0].T;
    public double End => Presses[^1].T;
    public bool Typed => Presses[0].Typed;
    public string Text => Typed ? string.Concat(Presses.Select(p => p.Text)) : Presses.Count > 1 ? $"{Presses[0].Text} ×{Presses.Count}" : Presses[0].Text;
}

/// <summary>The keypresses during a recording, in seconds of the recorded video.</summary>
public sealed class KeyTrack
{
    public List<KeyPress> Presses { get; set; } = [];

    public static KeyTrack Load(string path)
    {
        var track = JsonSerializer.Deserialize<KeyTrack>(File.ReadAllText(path)) ?? throw new InvalidDataException("The file with keypresses is empty.");
        track.Presses.RemoveAll(p => p.Keys is not { Count: > 0 });
        return track;
    }

    public void Save(string path)
    {
        // Written next to it first, so that a full disk can't spoil the file that is there
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, true);
    }

    /// <summary>Takes keypresses out of the file for good.</summary>
    public static void Erase(string path, KeySettings settings)
    {
        var track = Load(path);
        if (track.Presses.RemoveAll(settings.IsRemoved) > 0) track.Save(path);
    }

    /// <summary>What is to be shown, as groups. A pause longer than the time they are shown starts a new one.</summary>
    public List<KeyGroup> Groups(KeySettings settings, double from = double.MinValue, double to = double.MaxValue)
    {
        var groups = new List<KeyGroup>();
        foreach (var p in Presses)
        {
            if (p.T < from || p.T > to || settings.IsRemoved(p)) continue;
            if (groups.LastOrDefault() is { } last && p.T - last.End <= settings.Seconds && last.Typed == p.Typed && (p.Typed || last.Presses[^1].Text == p.Text))
                last.Presses.Add(p);
            else groups.Add(new KeyGroup([p]));
        }
        return groups;
    }
}

/// <summary>Draws the keys that were pressed just before a moment.</summary>
static class KeyPainter
{
    const double FadeOut = 0.3;
    const int MostGroups = 3, MostLetters = 32;

    public static void Draw(SKCanvas canvas, KeyTrack track, KeySettings settings, double t, SKRect area)
    {
        // Only what has happened by now, so that a text grows while it is typed. Older groups can't be in view any more
        var groups = track.Groups(settings, t - 60, t).Where(g => t - g.End < settings.Seconds + FadeOut).TakeLast(MostGroups).ToList();
        if (groups.Count == 0 || area.Width < 1 || area.Height < 1) return;

        float cap = area.Height * 0.065f * (float)settings.Scale, gap = cap * 0.14f, between = cap * 0.55f, margin = area.Height * 0.05f;
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface, cap * 0.5f) { Subpixel = true };
        float Wide(string s) => font.MeasureText(s);

        // A group is a row of key caps; typed text is one wide cap
        var rows = groups.Select(g =>
        {
            var caps = new List<(string Text, float Width, bool Cap)>();
            if (g.Typed)
            {
                string text = g.Text;
                if (text.Length > MostLetters) text = "…" + text[^MostLetters..];
                caps.Add((text, Math.Max(cap, Wide(text) + cap * 0.7f), true));
            }
            else
            {
                foreach (string key in g.Presses[0].Keys) caps.Add((key, Math.Max(cap, Wide(key) + cap * 0.7f), true));
                if (g.Presses.Count > 1) caps.Add(($"×{g.Presses.Count}", Wide($"×{g.Presses.Count}") + cap * 0.2f, false));
            }
            return (Group: g, Caps: caps, Width: caps.Sum(c => c.Width) + gap * (caps.Count - 1));
        }).ToList();

        float total = rows.Sum(r => r.Width) + between * (rows.Count - 1);
        float shrink = Math.Min(1, (area.Width - 2 * margin) / total);
        if (shrink <= 0) return;
        bool top = settings.Position is KeyPosition.TopLeft or KeyPosition.Top or KeyPosition.TopRight;
        float x = settings.Position switch
        {
            KeyPosition.TopLeft or KeyPosition.BottomLeft => area.Left + margin,
            KeyPosition.TopRight or KeyPosition.BottomRight => area.Right - margin - total * shrink,
            _ => area.MidX - total * shrink / 2,
        };
        SKColor back = SKColor.TryParse(settings.Color, out var parsed) ? parsed : SKColors.Black;
        var ink = back.Red * 0.299 + back.Green * 0.587 + back.Blue * 0.114 > 150 ? new SKColor(0x1E, 0x1F, 0x22) : SKColors.White;

        canvas.Save();
        canvas.Translate(x, top ? area.Top + margin : area.Bottom - margin - cap * shrink);
        canvas.Scale(shrink);
        float left = 0, baseline = cap / 2 - (font.Metrics.Ascent + font.Metrics.Descent) / 2;
        foreach (var (group, caps, width) in rows)
        {
            double alpha = Math.Clamp((settings.Seconds + FadeOut - (t - group.End)) / FadeOut, 0, 1);
            using (var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(alpha * 255)) })
                canvas.SaveLayer(new SKRect(left - cap, -cap, left + width + cap, cap * 2), paint);
            float at = left;
            foreach (var (text, wide, isCap) in caps)
            {
                if (isCap)
                {
                    var box = SKRect.Create(at, 0, wide, cap);
                    float round = cap * 0.18f;
                    using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 120), IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(cap * 0.05f, cap * 0.05f) };
                    canvas.DrawRoundRect(SKRect.Create(at, cap * 0.06f, wide, cap), round, round, shadow);
                    using var fill = new SKPaint { Color = back, IsAntialias = true };
                    canvas.DrawRoundRect(box, round, round, fill);
                    using var edge = new SKPaint { Color = ink.WithAlpha(90), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = cap * 0.03f };
                    box.Inflate(-cap * 0.03f, -cap * 0.03f);
                    canvas.DrawRoundRect(box, round, round, edge);
                }
                using var letters = new SKPaint { Color = isCap ? ink : SKColors.White, IsAntialias = true };
                if (!isCap)
                {
                    using var outline = new SKPaint { Color = new SKColor(0, 0, 0, 170), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = cap * 0.09f, StrokeJoin = SKStrokeJoin.Round };
                    canvas.DrawText(text, at + wide / 2, baseline, SKTextAlign.Center, font, outline);
                }
                canvas.DrawText(text, at + wide / 2, baseline, SKTextAlign.Center, font, letters);
                at += wide + gap;
            }
            canvas.Restore();
            left += width + between;
        }
        canvas.Restore();
    }
}
