using System.Text.Json;
using System.Text.Json.Serialization;

namespace KreatonVideo.Engine;

public enum TrackKind { Visual, Audio }
public enum TransitionKind { None, Dissolve, SlideLeft, SlideUp, Push, Wipe, Circle, Zoom, FadeBlack, FadeWhite }
public enum KeyPosition { Bottom, BottomLeft, BottomRight, Top, TopLeft, TopRight }
public enum ShapeKind { Rectangle, Ellipse, Arrow, Line, Star, Callout, Text, Highlight, Blur, BlockArrow, Emoji }

/// <summary>A video project. Visual tracks are drawn from first to last, so the last one is on top.</summary>
public sealed class Project
{
    /// <summary>The version of the file format, described in docs/PROJECT-FORMAT.md.</summary>
    public const int CurrentFormat = 2;

    public int Format { get; set; } = CurrentFormat;
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int Fps { get; set; } = 30;
    public List<Track> Tracks { get; set; } = [];
    /// <summary>The clip list: every file of the project, also those that are on no track.</summary>
    public List<LibraryItem> Library { get; set; } = [];

    [JsonIgnore] public double Duration => Tracks.SelectMany(t => t.Clips).Select(c => c.End).DefaultIfEmpty(0).Max();
    [JsonIgnore] public IEnumerable<Clip> AllClips => Tracks.SelectMany(t => t.Clips);

    public Track? TrackOf(Clip clip) => Tracks.Find(t => t.Clips.Contains(clip));
    public Clip? Find(Guid id) => AllClips.FirstOrDefault(c => c.Id == id);

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson()
    {
        Format = CurrentFormat;     // a project from an older file can hold newer things by now
        return JsonSerializer.Serialize(this, Json);
    }

    public static Project FromJson(string json)
    {
        // Looked at first: a newer file can hold things that can't even be read here
        using (var document = JsonDocument.Parse(json))
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(nameof(Format), out var format)
                && format.TryGetInt32(out int version) && version > CurrentFormat)
                throw new InvalidDataException("It was made with a newer version of Kreaton Video.");
        return JsonSerializer.Deserialize<Project>(json, Json) ?? throw new InvalidDataException("The project file is empty.");
    }

    public Project Clone() => FromJson(ToJson());

    /// <summary>The same project with other objects for its clips and files. All plain settings come along by themselves; a new list or object needs a line here.</summary>
    internal Project With(Func<Clip, Clip> clip, Func<LibraryItem, LibraryItem> file)
    {
        var copy = (Project)MemberwiseClone();
        copy.Tracks = [.. Tracks.Select(t => t.With(clip))];
        copy.Library = [.. Library.Select(file)];
        return copy;
    }

    /// <summary>Puts a clip on the first track of the kind with room for it, adding a track when none has.</summary>
    public Track Place(Clip clip, TrackKind kind)
    {
        // A shape belongs above the videos, so only the topmost track will do, and only when it holds shapes
        var top = Tracks.FindLast(t => t.Kind == TrackKind.Visual);
        var track = clip is ShapeClip
            ? top != null && top.Clips.All(c => c is ShapeClip) && top.HasRoom(clip.Start, clip.End) ? top : null
            : Tracks.Find(t => t.Kind == kind && t.HasRoom(clip.Start, clip.End));
        track ??= AddTrack(kind);
        track.Add(clip);
        return track;
    }

    /// <summary>Takes over the clips of another project. Those that share a track there share one here too.</summary>
    public void Merge(Project parts)
    {
        foreach (var part in parts.Tracks.Where(t => t.Clips.Count > 0))
        {
            var track = Tracks.Find(t => t.Kind == part.Kind && part.Clips.All(c => t.HasRoom(c.Start, c.End))) ?? AddTrack(part.Kind);
            foreach (var clip in part.Clips) track.Add(clip);
        }
        foreach (var item in parts.Library) Remember(item);
    }

    /// <summary>Adds a file to the clip list, unless it is there already.</summary>
    public bool Remember(LibraryItem item)
    {
        if (Library.SelectMany(i => i.Paths).Intersect(item.Paths, StringComparer.OrdinalIgnoreCase).Any()) return false;
        Library.Add(item);
        return true;
    }

    /// <summary>Sees to it that the files of all clips on the tracks are in the clip list, which older projects don't have.</summary>
    public void CompleteLibrary()
    {
        Library.RemoveAll(i => i.Clips.Count == 0);
        var known = Library.SelectMany(i => i.Paths).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in AllClips.Where(c => LibraryItem.PathOf(c) is { } path && !known.Contains(path)).GroupBy(c => LibraryItem.PathOf(c)!, StringComparer.OrdinalIgnoreCase).ToList())
            Library.Add(LibraryItem.From(file));
    }

    public Track AddTrack(TrackKind kind)
    {
        int n = Tracks.Count(t => t.Kind == kind) + 1;
        var track = new Track { Kind = kind, Name = kind == TrackKind.Visual ? $"Video {n}" : $"Audio {n}" };
        Tracks.Add(track);
        return track;
    }

    /// <summary>Takes clips off their tracks, and when asked moves what comes after them on the track up to where they began.</summary>
    public void Remove(IEnumerable<Clip> clips, bool closeGap)
    {
        // From the last one, so that closing a gap doesn't move a clip that is still to be removed
        foreach (var clip in clips.OrderByDescending(c => c.Start).ToList())
        {
            if (TrackOf(clip) is not { } track) continue;
            track.Clips.Remove(clip);
            if (closeGap) foreach (var c in track.Clips.Where(c => c.Start >= clip.End - 0.001)) c.Start -= clip.Duration;
        }
    }

    /// <summary>Moves a track to the place of another one. Those in between move up or down by one.</summary>
    public void MoveTrack(Track track, Track to)
    {
        int place = Tracks.IndexOf(to);
        if (place < 0 || !Tracks.Remove(track)) return;
        Tracks.Insert(place, track);
    }

    /// <summary>Cuts a clip in two and returns the second part.</summary>
    public Clip? Split(Clip clip, double time)
    {
        if (TrackOf(clip) is not { } track || time <= clip.Start + 0.02 || time >= clip.End - 0.02) return null;
        double offset = time - clip.Start;
        var second = clip.Copy();
        second.Start = time;
        second.Duration = clip.End - time;
        second.TransitionIn = new Transition();
        second.MoveContent(offset);
        clip.Duration = offset;
        clip.TransitionOut = new Transition();
        track.Add(second);
        return second;
    }
}

public sealed class Track
{
    public TrackKind Kind { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Hides a visual track or silences an audio track.</summary>
    public bool Off { get; set; }
    public double Volume { get; set; } = 1;
    public List<Clip> Clips { get; set; } = [];

    internal Track With(Func<Clip, Clip> clip)
    {
        var copy = (Track)MemberwiseClone();
        copy.Clips = [.. Clips.Select(clip)];
        return copy;
    }

    const double Slack = 0.0005;

    public void Add(Clip clip)
    {
        Clips.Add(clip);
        Sort();
    }

    public void Sort() => Clips.Sort((a, b) => a.Start.CompareTo(b.Start));

    public bool HasRoom(double start, double end, Clip? except = null) =>
        Clips.All(c => c == except || c.End <= start + Slack || c.Start >= end - Slack);

    /// <summary>The start closest to the one asked for where a clip fits, next to another one if need be.</summary>
    public double? Nearest(double start, double length, Clip? except = null)
    {
        if (HasRoom(start, start + length, except)) return start;
        var places = Clips.Where(c => c != except).SelectMany(c => new[] { c.End, c.Start - length }).Where(s => s >= 0 && HasRoom(s, s + length, except)).ToList();
        return places.Count == 0 ? null : places.MinBy(s => Math.Abs(s - start));
    }

    public Clip? At(double time) => Clips.Find(c => time >= c.Start && time < c.End);

    /// <summary>The clip that ends exactly where this one starts.</summary>
    public Clip? Before(Clip clip) => Clips.Find(c => c != clip && Math.Abs(c.End - clip.Start) < 0.005);
    public Clip? After(Clip clip) => Clips.Find(c => c != clip && Math.Abs(c.Start - clip.End) < 0.005);
}

public sealed class Transition
{
    public TransitionKind Kind { get; set; }
    public double Duration { get; set; } = 0.7;
    [JsonIgnore] public bool Active => Kind != TransitionKind.None && Duration > 0;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(VideoClip), "video")]
[JsonDerivedType(typeof(ImageClip), "image")]
[JsonDerivedType(typeof(ShapeClip), "shape")]
[JsonDerivedType(typeof(AudioClip), "audio")]
public abstract class Clip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public double Start { get; set; }
    public double Duration { get; set; } = 5;
    /// <summary>Leads in from the clip right before this one on the track, or from nothing when there is none.</summary>
    public Transition TransitionIn { get; set; } = new();
    /// <summary>Leads out to nothing. Not used when another clip follows directly with its own transition in.</summary>
    public Transition TransitionOut { get; set; } = new();

    [JsonIgnore] public double End => Start + Duration;

    /// <summary>The longest the clip can be from its current start, or infinity when it has no end of its own.</summary>
    [JsonIgnore] public virtual double MaxDuration => double.PositiveInfinity;
    /// <summary>How far the start can be pulled to the left.</summary>
    [JsonIgnore] public virtual double MaxExtendLeft => double.PositiveInfinity;

    /// <summary>Makes the clip begin later (or, when negative, earlier) in its own content.</summary>
    public virtual void MoveContent(double seconds) { }

    /// <summary>Everything that can change over time through keyframes.</summary>
    [JsonIgnore] public virtual IEnumerable<Animated> Properties => [];
    [JsonIgnore] public IEnumerable<double> KeyTimes =>
        Properties.SelectMany(p => p.Keys).Select(k => Math.Round(k.Time, 3)).Distinct().Order();

    /// <summary>The keyframe closest to a time, when there is one within the distance.</summary>
    public double? KeyNear(double time, double within)
    {
        var near = KeyTimes.Where(k => Math.Abs(k - time) <= within).ToList();
        return near.Count == 0 ? null : near.MinBy(k => Math.Abs(k - time));
    }

    public void SetKeyframe(double time)
    {
        foreach (var p in Properties) p.SetKey(time, p.At(time));
    }

    public void RemoveKeyframe(double time)
    {
        foreach (var p in Properties) p.RemoveKey(time);
    }

    public void MoveKeyframe(double from, double to)
    {
        foreach (var p in Properties)
        {
            if (p.Keys.Find(k => Math.Abs(k.Time - from) < Animated.SameTime) is not { } key) continue;
            p.Keys.RemoveAll(k => k != key && Math.Abs(k.Time - to) < Animated.SameTime);
            key.Time = to;
            p.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
    }

    public void SetEasing(double time, Easing easing)
    {
        foreach (var k in Properties.SelectMany(p => p.Keys))
            if (Math.Abs(k.Time - time) < Animated.SameTime) k.Easing = easing;
    }

    public void ClearAnimation(double time)
    {
        foreach (var p in Properties)
        {
            p.Value = p.At(time);
            p.Keys.Clear();
        }
    }

    public Clip Copy()
    {
        var copy = JsonSerializer.Deserialize<Clip>(JsonSerializer.Serialize(this))!;
        copy.Id = Guid.NewGuid();
        return copy;
    }
}

public interface IMediaClip
{
    string Path { get; set; }
    /// <summary>Where in the file the clip begins, in seconds.</summary>
    double In { get; set; }
    double SourceDuration { get; set; }
}

/// <summary>Something that is drawn. Position and size are in project pixels; X and Y are the centre.</summary>
public abstract class VisualClip : Clip
{
    public Animated X { get; set; } = new();
    public Animated Y { get; set; } = new();
    public Animated Width { get; set; } = new(100);
    public Animated Height { get; set; } = new(100);
    public Animated Rotation { get; set; } = new();
    public Animated Opacity { get; set; } = new(1);
    /// <summary>How much of a shape is drawn, from 0 to 1. Text is typed out.</summary>
    public Animated Draw { get; set; } = new(1);

    [JsonIgnore] public override IEnumerable<Animated> Properties => [X, Y, Width, Height, Rotation, Opacity, Draw];
    public override void MoveContent(double seconds)
    {
        foreach (var p in Properties) p.Shift(-seconds);
    }
}

public sealed class CursorSettings
{
    public bool Visible { get; set; } = true;
    public double Scale { get; set; } = 1.5;
    public bool Smooth { get; set; } = true;
    public bool ClickRings { get; set; } = true;
    public bool Highlight { get; set; }
    public bool HideWhenIdle { get; set; }
    public string Color { get; set; } = "#FFC107";
}

/// <summary>How recorded keypresses are shown.</summary>
public sealed class KeySettings
{
    public bool Visible { get; set; } = true;
    public double Scale { get; set; } = 1;
    public KeyPosition Position { get; set; } = KeyPosition.Bottom;
    /// <summary>How long a key stays in view.</summary>
    public double Seconds { get; set; } = 1.5;
    public string Color { get; set; } = "#26282C";
    /// <summary>The times of keypresses that are left out.</summary>
    public List<double> Removed { get; set; } = [];

    public bool IsRemoved(KeyPress press) => Removed.Exists(t => Math.Abs(t - press.T) < 1e-6);
}

public sealed class VideoClip : VisualClip, IMediaClip
{
    public string Path { get; set; } = "";
    public double In { get; set; }
    public double SourceDuration { get; set; }
    /// <summary>The recorded mouse, for screen recordings made with this app.</summary>
    public string? CursorPath { get; set; }
    public CursorSettings Cursor { get; set; } = new();
    /// <summary>The recorded keypresses, for screen recordings that have them.</summary>
    public string? KeysPath { get; set; }
    public KeySettings Keys { get; set; } = new();

    [JsonIgnore] public override double MaxDuration => SourceDuration - In;
    [JsonIgnore] public override double MaxExtendLeft => In;
    public override void MoveContent(double seconds)
    {
        base.MoveContent(seconds);
        In = Math.Max(0, In + seconds);
    }
}

public sealed class ImageClip : VisualClip
{
    public string Path { get; set; } = "";
}

public sealed class ShapeClip : VisualClip
{
    public ShapeKind Kind { get; set; }
    public string Stroke { get; set; } = "#E53935";
    public string Fill { get; set; } = "#00000000";
    public double Thickness { get; set; } = 8;
    public double CornerRadius { get; set; } = 12;
    public bool Shadow { get; set; } = true;
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 64;
    public string TextColor { get; set; } = "#FFFFFF";
    /// <summary>Strength of a blur, in project pixels.</summary>
    public double BlurAmount { get; set; } = 14;

    /// <summary>
    /// The two bezier handles of a line or arrow. X goes along the line, from 0 at its start to 1 at its end, and Y goes off to the side;
    /// both are in lengths of the line. With the handles at a third and two thirds the line is straight.
    /// </summary>
    public Animated Curve1X { get; set; } = new(1 / 3.0);
    public Animated Curve1Y { get; set; } = new();
    public Animated Curve2X { get; set; } = new(2 / 3.0);
    public Animated Curve2Y { get; set; } = new();

    [JsonIgnore] public bool CanCurve => Kind is ShapeKind.Line or ShapeKind.Arrow;
    [JsonIgnore] public bool IsCurved => CanCurve && (new[] { Curve1Y, Curve2Y }.Any(c => c.Value != 0 || c.IsAnimated)
        || Curve1X.IsAnimated || Curve2X.IsAnimated || Math.Abs(Curve1X.Value - 1 / 3.0) > 1e-6 || Math.Abs(Curve2X.Value - 2 / 3.0) > 1e-6);

    [JsonIgnore] public override IEnumerable<Animated> Properties =>
        CanCurve ? base.Properties.Concat([Curve1X, Curve1Y, Curve2X, Curve2Y]) : base.Properties;

    /// <summary>The four points of the line's bezier curve in lengths of the line, from its start.</summary>
    public (double X, double Y)[] CurveAt(double time) =>
        [(0, 0), (Curve1X.At(time), Curve1Y.At(time)), (Curve2X.At(time), Curve2Y.At(time)), (1, 0)];

    /// <summary>The place halfway along the curve, where it can be pulled to bend it.</summary>
    public (double X, double Y) CurveMiddle(double time)
    {
        var p = CurveAt(time);
        return ((3 * (p[1].X + p[2].X) + 1) / 8, 3 * (p[1].Y + p[2].Y) / 8);
    }

    public void SetCurve(double time, double x1, double y1, double x2, double y2)
    {
        Curve1X.Set(time, x1); Curve1Y.Set(time, y1); Curve2X.Set(time, x2); Curve2Y.Set(time, y2);
    }

    /// <summary>Makes the line straight for its whole length in time.</summary>
    public void Straighten()
    {
        foreach (var c in new[] { Curve1X, Curve1Y, Curve2X, Curve2Y }) c.Keys.Clear();
        SetCurve(0, 1 / 3.0, 0, 2 / 3.0, 0);
    }

    public static ShapeClip Create(ShapeKind kind, Project project, double start)
    {
        var c = new ShapeClip { Kind = kind, Name = kind.ToString(), Start = start, Duration = 4 };
        c.X.Value = project.Width / 2.0;
        c.Y.Value = project.Height / 2.0;
        (c.Width.Value, c.Height.Value) = kind switch
        {
            ShapeKind.Arrow or ShapeKind.Line => (420.0, 80.0),
            ShapeKind.Ellipse or ShapeKind.Star => (300.0, 300.0),
            ShapeKind.Text => (800.0, 120.0),
            ShapeKind.Callout => (460.0, 220.0),
            ShapeKind.BlockArrow => (420.0, 200.0),
            ShapeKind.Emoji => (260.0, 260.0),
            _ => (420.0, 240.0),
        };
        switch (kind)
        {
            case ShapeKind.Text: c.Text = "Text"; break;
            case ShapeKind.Callout:
                c.Text = "Callout"; c.Fill = "#1E88E5"; c.Stroke = "#FFFFFF"; c.Thickness = 4; c.FontSize = 48; break;
            case ShapeKind.Highlight: c.Fill = "#66FFEB3B"; c.Thickness = 0; c.CornerRadius = 4; c.Shadow = false; break;
            case ShapeKind.Blur: c.Thickness = 0; c.Shadow = false; break;
            case ShapeKind.BlockArrow: c.Name = "Block arrow"; c.Fill = "#E53935"; c.Stroke = "#FFFFFF"; c.Thickness = 6; break;
            case ShapeKind.Emoji: c.Name = "Emoticon"; c.Text = "😀"; break;
            case ShapeKind.Star: c.Fill = "#FFC107"; c.Stroke = "#FFFFFF"; c.Thickness = 6; break;
        }
        return c;
    }
}

public sealed class AudioClip : Clip, IMediaClip
{
    public string Path { get; set; } = "";
    public double In { get; set; }
    public double SourceDuration { get; set; }
    /// <summary>The volume over time. In the file it is a plain number with a list of keyframes beside it, which older programs skip.</summary>
    [JsonIgnore] public Animated Level { get; } = new(1);
    public double Volume { get => Level.Value; set => Level.Value = value; }
    public List<Keyframe> VolumeKeys { get => Level.Keys; set => Level.Keys = value; }
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }

    [JsonIgnore] public override double MaxDuration => SourceDuration - In;
    [JsonIgnore] public override double MaxExtendLeft => In;
    [JsonIgnore] public override IEnumerable<Animated> Properties => [Level];
    public override void MoveContent(double seconds)
    {
        Level.Shift(-seconds);
        In = Math.Max(0, In + seconds);
    }
}
