using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using KreatonVideo.Engine;

namespace KreatonVideo;

/// <summary>A small panel that says what a clip on the tracks is, when the mouse rests on it.</summary>
public sealed class ClipInfo : Popup
{
    readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly Dictionary<(string Path, double In, double Duration, DateTime Written), Task<FileDetails>> _known = [];
    Clip? _clip;

    public ClipInfo(TimelineControl tracks)
    {
        PlacementTarget = tracks;
        Placement = PlacementMode.AnchorAndGravity;
        (PlacementAnchor, PlacementGravity) = (PopupAnchor.Top, PopupGravity.Top);
        PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.FlipY | PopupPositionerConstraintAdjustment.SlideX;
        // In the window itself, so that it never takes the focus or the mouse from it
        ShouldUseOverlayLayer = true;
        IsLightDismissEnabled = false;
        tracks.Hovered += (clip, place) =>
        {
            if (clip == _clip && (clip == null || IsOpen)) return;
            if (clip != _clip) IsOpen = false;
            _clip = clip;
            _wait.Stop();
            if (clip == null) return;
            PlacementRect = place;
            _wait.Start();
        };
        _wait.Tick += (_, _) =>
        {
            _wait.Stop();
            if (_clip is { } clip) Show(clip);
        };
        DetachedFromVisualTree += (_, _) => { _wait.Stop(); IsOpen = false; };
    }

    static string Clock(double t) => $"{(int)t / 60}:{t % 60:00.0}";

    async void Show(Clip clip)
    {
        var picture = new Image { MaxWidth = 220, MaxHeight = 130, IsVisible = false, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        Avalonia.Automation.AutomationProperties.SetName(picture, "Clip thumbnail");
        var lines = new StackPanel { Spacing = 2, Children = { picture } };
        void Line(string text, IBrush colour, FontWeight weight = FontWeight.Normal) =>
            lines.Children.Add(new TextBlock { Text = text, Foreground = colour, FontWeight = weight, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        Line(clip.Name, Look.Text, FontWeight.SemiBold);
        Line($"{Clock(clip.Start)} to {Clock(clip.End)}  ·  {Clock(clip.Duration)} long", Look.Dim);
        var panel = new Border
        {
            Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8), Margin = new Thickness(0, 4),
            MaxWidth = 238, Child = lines, IsHitTestVisible = false,
        };
        Child = panel;
        IsOpen = true;
        if (LibraryItem.PathOf(clip) is not { } path) return;

        var details = await Details(clip, path);
        if (Child != panel) return;                                 // the mouse is on another clip by now
        string? Get(string name) => details.File.Concat(details.Meta).Where(x => x.Name == name).Select(x => x.Value).FirstOrDefault();
        void Joined(params string?[] parts)
        {
            if (string.Join("  ·  ", parts.Where(p => p != null)) is { Length: > 0 } text) Line(text, Look.Dim);
        }
        if (Get("Problem") is { } problem) Line(problem, Look.Key);
        Joined(Get("File"));
        Joined(Get("Type"), Get("Size"));
        Joined(Get("Picture size"), Get("Length") is { } length ? $"the whole file is {length}" : null);
        if (Get("Taken") is { } taken) Joined($"Taken {taken}");
        if (details.Thumbnail is { } png) (picture.Source, picture.IsVisible) = (new Bitmap(new MemoryStream(png)), true);
    }

    /// <summary>Reads a file once, and again only when it has changed. A video is pictured where the clip begins.</summary>
    Task<FileDetails> Details(Clip clip, string path)
    {
        // A copy, as the reading goes on while the clip can be changed
        Clip part = clip switch
        {
            VideoClip v => new VideoClip { Path = path, In = v.In, Duration = v.Duration, SourceDuration = v.SourceDuration },
            AudioClip a => new AudioClip { Path = path, Duration = a.SourceDuration, SourceDuration = a.SourceDuration },
            _ => new ImageClip { Path = path },
        };
        var key = (path, part is VideoClip p ? p.In : 0, part is VideoClip d ? d.Duration : 0, File.GetLastWriteTimeUtc(path));
        if (_known.TryGetValue(key, out var known) && !(known.IsCompletedSuccessfully && known.Result.File.Any(x => x.Name == "Problem"))) return known;
        if (_known.Count >= 60) _known.Clear();
        return _known[key] = FileDetails.Read(new LibraryItem { Name = clip.Name, Clips = [part] });
    }
}
