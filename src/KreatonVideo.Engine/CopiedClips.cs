using System.Text.RegularExpressions;

namespace KreatonVideo.Engine;

/// <summary>Clips as they were when they were copied, to be pasted any number of times, also into another project.</summary>
public sealed partial class CopiedClips
{
    /// <summary>Clips that came from the same track, and the originals they were copied from.</summary>
    sealed record Group(TrackKind Kind, string Track, List<(Clip Clip, Guid Original)> Clips);

    readonly List<Group> _groups;
    readonly double _start;

    public CopiedClips(Project project, IReadOnlyCollection<Clip> clips)
    {
        _groups = [.. project.Tracks.Select(t => new Group(t.Kind, t.Name, [.. t.Clips.Where(clips.Contains).Select(c => (c.Copy(), c.Id))])).Where(g => g.Clips.Count > 0)];
        _start = _groups.SelectMany(g => g.Clips).Select(c => c.Clip.Start).DefaultIfEmpty(0).Min();
    }

    public int Count => _groups.Sum(g => g.Clips.Count);

    /// <summary>Puts new copies into a project, the first one at the time and the others as far from it as they were.</summary>
    public IReadOnlyList<Clip> Paste(Project project, double time)
    {
        var all = new List<Clip>();
        foreach (var group in _groups)
        {
            // The track they came from, or else the next one above it, so that they aren't hidden behind what is there
            var same = project.Tracks.Where(t => t.Kind == group.Kind).ToList();
            int from = same.FindIndex(t => t.Clips.Exists(c => group.Clips.Exists(g => g.Original == c.Id)));
            if (from < 0) from = same.FindIndex(t => t.Name == group.Track);
            if (from < 0) from = group.Kind == TrackKind.Audio ? 0 : Math.Max(0, same.Count - 1);
            var copies = group.Clips.Select(c => c.Clip.Copy()).ToList();
            foreach (var c in copies) c.Start = time + c.Start - _start;
            var track = same.Skip(from).Concat(group.Kind == TrackKind.Audio ? same.Take(from) : [])
                .FirstOrDefault(t => copies.All(c => t.HasRoom(c.Start, c.End))) ?? project.AddTrack(group.Kind);
            foreach (var c in copies)
            {
                c.Name = NewName(project, c.Name);
                track.Add(c);
            }
            all.AddRange(copies);
        }
        return all;
    }

    /// <summary>The name with the first free number behind it: Star-1, Star-2. A copy of Star-1 is numbered as one of Star.</summary>
    static string NewName(Project project, string name)
    {
        var taken = project.AllClips.Select(c => c.Name).ToHashSet();
        // Only when there is a Star, as a file can have such a name of its own
        if (Number().Match(name) is { Success: true } number && taken.Contains(name[..number.Index])) name = name[..number.Index];
        for (int n = 1; ; n++)
            if (!taken.Contains($"{name}-{n}")) return $"{name}-{n}";
    }

    /// <summary>The number of a copy with its dash, or nothing.</summary>
    public static string NumberOf(string name) => Number().Match(name).Value;

    [GeneratedRegex(@"(?<=.)-\d+$")]
    private static partial Regex Number();
}
