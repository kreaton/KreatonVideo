using System.Globalization;

namespace KreatonVideo.Engine;

/// <summary>Turns files and recordings into clips on tracks.</summary>
public static class Importer
{
    static readonly string[] Images = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];
    public static readonly string[] Patterns =
        ["*.mp4", "*.mov", "*.m4v", "*.wmv", "*.avi", "*.mkv", "*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.wma", .. Images.Select(e => "*" + e)];

    /// <summary>Reads what a file holds. A video brings its sound along as a clip of its own.</summary>
    public static LibraryItem Read(Project project, string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (Images.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            using var image = SkiaSharp.SKImage.FromEncodedData(path) ?? throw new InvalidDataException("The picture could not be read.");
            var still = new ImageClip { Name = name, Path = path };
            Fit(still, project, image.Width, image.Height, enlarge: false);
            return new LibraryItem { Name = name, Clips = [still] };
        }

        var info = MediaInfo.Read(path);
        if (!info.HasVideo && !info.HasAudio) throw new InvalidDataException("The file holds neither video nor sound.");
        var item = new LibraryItem { Name = name };
        if (info.HasVideo)
        {
            var video = new VideoClip { Name = name, Path = path, Duration = info.Duration, SourceDuration = info.Duration };
            Fit(video, project, info.Width, info.Height, enlarge: true);
            item.Clips.Add(video);
        }
        if (info.HasAudio) item.Clips.Add(new AudioClip { Name = name, Path = path, Duration = info.Duration, SourceDuration = info.Duration });
        return item;
    }

    /// <summary>Adds a file at a time and returns the new clip.</summary>
    public static Clip AddFile(Project project, string path, double start)
    {
        var item = Read(project, path);
        project.Remember(item);
        return Add(project, item, start);
    }

    /// <summary>Where a file from the clip list goes: on the track asked for when it can hold it, as close to the time as there is room. No track means a new one.</summary>
    public static (Track? Track, double Start) Target(Project project, LibraryItem item, double start, Track? wanted)
    {
        if (wanted != null && item.Clips.Find(c => LibraryItem.KindOf(c) == wanted.Kind) is { } fitting && wanted.Nearest(start, fitting.Duration) is { } near) return (wanted, near);
        return (project.Tracks.Find(t => t.Kind == LibraryItem.KindOf(item.Main) && t.HasRoom(start, start + item.Main.Duration)), start);
    }

    /// <summary>Puts a file from the clip list on the tracks and returns the new clip, or the first one of several.</summary>
    public static Clip Add(Project project, LibraryItem item, double start, Track? wanted = null)
    {
        var (track, at) = Target(project, item, start, wanted);
        var clips = item.Clips.Select(c => c.Copy()).ToList();
        foreach (var clip in clips)
        {
            clip.Start = at;
            // The project can have got another size since the file was read
            if (clip is VisualClip v) Fit(v, project, v.Width.Value, v.Height.Value, enlarge: clip is VideoClip);
            if (track != null && track.Kind == LibraryItem.KindOf(clip))
            {
                track.Add(clip);
                track = null;
            }
            else project.Place(clip, LibraryItem.KindOf(clip));
        }
        return clips[0];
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
        var video = new VideoClip { Name = "Recording", Path = r.Video, CursorPath = r.Cursor, KeysPath = r.Keys, Duration = duration, SourceDuration = duration };
        Fit(video, project, r.Width, r.Height, enlarge: true);
        var item = new LibraryItem { Name = Path.GetFileName(r.Folder), Clips = [video] };
        foreach (var (name, path) in r.Sounds)
        {
            double length = Math.Min(duration, MediaInfo.Read(path).Duration);
            item.Clips.Add(new AudioClip { Name = name, Path = path, Duration = length, SourceDuration = length });
        }
        project.Remember(item);
        return Add(project, item, start);
    }

    static void Fit(VisualClip clip, Project project, double width, double height, bool enlarge)
    {
        double k = Math.Min(project.Width / width, project.Height / height);
        if (!enlarge) k = Math.Min(1, k);
        clip.X.Value = project.Width / 2.0;
        clip.Y.Value = project.Height / 2.0;
        clip.Width.Value = Math.Round(width * k);
        clip.Height.Value = Math.Round(height * k);
    }
}
