using System.Text.Json.Serialization;

namespace KreatonVideo.Engine;

/// <summary>A file or recording in the clip list: the clips it becomes when it is put on the tracks, such as a video and its sound.</summary>
public sealed class LibraryItem
{
    public string Name { get; set; } = "";
    public List<Clip> Clips { get; set; } = [];

    [JsonIgnore] public Clip Main => Clips[0];
    [JsonIgnore] public IEnumerable<string> Paths => Clips.Select(PathOf).OfType<string>();

    public static string? PathOf(Clip clip) => clip is ImageClip i ? i.Path : (clip as IMediaClip)?.Path;
    public static TrackKind KindOf(Clip clip) => clip is AudioClip ? TrackKind.Audio : TrackKind.Visual;

    /// <summary>The clips on the tracks that show or play this.</summary>
    public IEnumerable<Clip> UsedBy(Project project) => project.AllClips.Where(c => PathOf(c) is { } path && Paths.Contains(path, StringComparer.OrdinalIgnoreCase));
    public bool IsUsed(Project project) => UsedBy(project).Any();

    /// <summary>The whole file again, from a clip on a track that may be cut and changed.</summary>
    internal static LibraryItem From(IEnumerable<Clip> clips)
    {
        var whole = clips.DistinctBy(KindOf).OrderBy(KindOf).Select(Clip (c) => c switch
        {
            VideoClip v => new VideoClip { Name = v.Name, Path = v.Path, CursorPath = v.CursorPath, KeysPath = v.KeysPath, SourceDuration = v.SourceDuration, Duration = v.SourceDuration, Width = new(v.Width.At(0)), Height = new(v.Height.At(0)) },
            AudioClip a => new AudioClip { Name = a.Name, Path = a.Path, SourceDuration = a.SourceDuration, Duration = a.SourceDuration },
            _ => new ImageClip { Name = c.Name, Path = ((ImageClip)c).Path, Width = new(((ImageClip)c).Width.At(0)), Height = new(((ImageClip)c).Height.At(0)) },
        }).ToList();
        return new LibraryItem { Name = System.IO.Path.GetFileNameWithoutExtension(PathOf(whole[0]))!, Clips = whole };
    }
}
