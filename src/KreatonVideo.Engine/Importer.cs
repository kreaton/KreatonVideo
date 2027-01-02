using System.Globalization;

namespace KreatonVideo.Engine;

/// <summary>Turns files and recordings into clips on tracks.</summary>
public static class Importer
{
    static readonly string[] Images = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];
    public static readonly string[] Patterns =
        ["*.mp4", "*.mov", "*.m4v", "*.wmv", "*.avi", "*.mkv", "*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.wma", .. Images.Select(e => "*" + e)];

    /// <summary>Adds a file at a time and returns the new clip. A video brings its sound along as a clip of its own.</summary>
    public static Clip AddFile(Project project, string path, double start)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (Images.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            using var image = SkiaSharp.SKImage.FromEncodedData(path) ?? throw new InvalidDataException("The picture could not be read.");
            var still = new ImageClip { Name = name, Path = path, Start = start };
            Fit(still, project, image.Width, image.Height, enlarge: false);
            project.Place(still, TrackKind.Visual);
            return still;
        }

        var info = MediaInfo.Read(path);
        if (!info.HasVideo && !info.HasAudio) throw new InvalidDataException("The file holds neither video nor sound.");
        AudioClip? sound = info.HasAudio
            ? new AudioClip { Name = name, Path = path, Start = start, Duration = info.Duration, SourceDuration = info.Duration } : null;
        Clip? main = null;
        if (info.HasVideo)
        {
            var video = new VideoClip { Name = name, Path = path, Start = start, Duration = info.Duration, SourceDuration = info.Duration };
            Fit(video, project, info.Width, info.Height, enlarge: true);
            project.Place(video, TrackKind.Visual);
            main = video;
        }
        if (sound != null) project.Place(sound, TrackKind.Audio);
        return main ?? sound!;
    }

    /// <summary>
    /// Reads several files and lines them up from a time on: videos and pictures one after another, and sound files likewise below them.
    /// The result is a project of its own, for <see cref="Project.Merge"/>, so that nothing has changed when no file can be read.
    /// </summary>
    public static (Project Parts, List<Clip> Clips) ReadFiles(Project project, IEnumerable<string> paths, double start, Action<string, Exception> failed)
    {
        var parts = new Project { Width = project.Width, Height = project.Height, Fps = project.Fps };
        var clips = new List<Clip>();
        double picture = start, sound = start;
        // By name as Explorer does it, 2 before 10: the order Windows hands them over in depends on which one was clicked
        foreach (string path in paths.OrderBy(p => Path.GetFileName(p), StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering)))
        {
            try
            {
                // Where it goes depends on what it is, which shows when it has been read
                bool audio = !Images.Contains(Path.GetExtension(path).ToLowerInvariant()) && !MediaInfo.Read(path).HasVideo;
                var clip = AddFile(parts, path, audio ? sound : picture);
                if (audio) sound = clip.End; else picture = clip.End;
                clips.Add(clip);
            }
            catch (Exception e) { failed(path, e); }
        }
        return (parts, clips);
    }

    public static Clip AddRecording(Project project, RecordingResult r, double start)
    {
        // An empty project takes the size of the recording, so that text on the screen stays sharp
        if (!project.AllClips.Any()) (project.Width, project.Height) = (r.Width, r.Height);
        double duration = MediaInfo.Read(r.Video).Duration;
        var video = new VideoClip
        {
            Name = "Recording", Path = r.Video, CursorPath = r.Cursor, KeysPath = r.Keys, Start = start, Duration = duration, SourceDuration = duration,
        };
        Fit(video, project, r.Width, r.Height, enlarge: true);
        project.Place(video, TrackKind.Visual);
        foreach (var (name, path) in r.Sounds)
        {
            double length = Math.Min(duration, MediaInfo.Read(path).Duration);
            project.Place(new AudioClip { Name = name, Path = path, Start = start, Duration = length, SourceDuration = length }, TrackKind.Audio);
        }
        return video;
    }

    static void Fit(VisualClip clip, Project project, int width, int height, bool enlarge)
    {
        double k = Math.Min((double)project.Width / width, (double)project.Height / height);
        if (!enlarge) k = Math.Min(1, k);
        clip.X.Value = project.Width / 2.0;
        clip.Y.Value = project.Height / 2.0;
        clip.Width.Value = Math.Round(width * k);
        clip.Height.Value = Math.Round(height * k);
    }
}
