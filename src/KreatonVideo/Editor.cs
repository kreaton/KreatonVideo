using KreatonVideo.Engine;

namespace KreatonVideo;

/// <summary>The open project, what is selected in it and the way back through the changes.</summary>
public sealed class Editor
{
    /// <summary>How many changes can be undone.</summary>
    public const int MaxUndo = 500;

    readonly List<Project> _undo = [], _redo = [];      // snapshots, the last one first to go back to
    readonly Snapshots _snapshots = new();
    Project? _before;
    string? _mergeKey;
    long _mergeTime;
    List<Guid> _marked = [];
    double _playhead;

    public Project Project { get; private set; } = new();
    /// <summary>A copy that is never changed, for the threads that draw and play.</summary>
    public Project Snapshot { get; private set; } = new();
    public string? FilePath { get; set; }
    public bool Dirty { get; set; }
    /// <summary>Goes up with every change.</summary>
    public int Revision { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The project's content changed.</summary>
    public event Action? Changed;
    /// <summary>Another clip was selected, or the project was replaced: anything built from the old objects is out of date.</summary>
    public event Action? SelectionChanged;
    public event Action? PlayheadChanged;

    public Clip? Selected
    {
        get => Marked.FirstOrDefault();
        set
        {
            if (_listed == null && (value == null ? _marked.Count == 0 : _marked.Count == 1 && _marked[0] == value.Id)) return;
            _listed = null;
            _marked = value == null ? [] : [value.Id];
            SelectionChanged?.Invoke();
        }
    }

    /// <summary>All selected clips. The first one is Selected.</summary>
    public IReadOnlyList<Clip> Marked => [.. _marked.Select(Project.Find).OfType<Clip>()];

    LibraryItem? _listed;
    /// <summary>The file that is selected in the clip list. Then no clip on the tracks is.</summary>
    public LibraryItem? Listed
    {
        get => _listed;
        set
        {
            if (value == _listed) return;
            (_listed, _marked) = (value, []);
            SelectionChanged?.Invoke();
        }
    }

    /// <summary>Selects these clips and no others.</summary>
    public void Mark(IEnumerable<Clip> clips)
    {
        _listed = null;
        _marked = [.. clips.Select(c => c.Id)];
        SelectionChanged?.Invoke();
    }

    /// <summary>Adds a clip to the selected ones, or takes it out again.</summary>
    public void ToggleMark(Clip clip)
    {
        _listed = null;
        if (!_marked.Remove(clip.Id)) _marked.Add(clip.Id);
        SelectionChanged?.Invoke();
    }

    /// <summary>The selected clips that start right where another selected clip ends, so that a transition can lead from one to the other.</summary>
    public IReadOnlyList<Clip> Joints
    {
        get
        {
            var marked = Marked;
            return [.. marked.Where(c => Project.TrackOf(c)?.Before(c) is { } before && marked.Contains(before))];
        }
    }

    // ---- Keyframes at the playhead ----

    /// <summary>The clip whose keyframes can be changed: the selected one, when it is the only one.</summary>
    Clip? Animatable => Marked is [var c] ? c : null;

    public double ClipTime(Clip c) => Math.Clamp(Playhead - c.Start, 0, c.Duration);
    /// <summary>The keyframe at the playhead, which sits on whole frames while keyframes need not.</summary>
    public double? KeyAtPlayhead(Clip c) => c.KeyNear(ClipTime(c), 0.5 / Project.Fps);

    public bool AddKeyframe()
    {
        if (Animatable is not { } c) return false;
        Edit(() => c.SetKeyframe(ClipTime(c)));
        return true;
    }

    public bool RemoveKeyframe()
    {
        if (Animatable is not { } c || KeyAtPlayhead(c) is not { } key) return false;
        Edit(() => c.RemoveKeyframe(key));
        return true;
    }

    public bool ClearKeyframes()
    {
        if (Animatable is not { } c || !c.KeyTimes.Any()) return false;
        Edit(() => c.ClearAnimation(ClipTime(c)));
        return true;
    }

    public double Playhead
    {
        get => _playhead;
        set
        {
            value = Math.Max(0, value);
            if (value == _playhead) return;
            _playhead = value;
            PlayheadChanged?.Invoke();
        }
    }

    /// <summary>Remembers the project before a change that is made in steps, such as a drag.</summary>
    public void Begin()
    {
        _before = Snapshot;
        _mergeKey = null;
    }

    /// <summary>Reports a step of a change. The first one after Begin makes it possible to undo.</summary>
    public void Touch()
    {
        if (_before != null)
        {
            _undo.Add(_before);
            if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
            _redo.Clear();
            _before = null;
        }
        Dirty = true;
        Revision++;
        Project.CompleteLibrary();
        Snapshot = _snapshots.Take(Project);
        if (_listed != null && !Project.Library.Contains(_listed)) Listed = null;
        Changed?.Invoke();
    }

    /// <summary>Makes a change. Changes with the same key shortly after each other are undone together.</summary>
    public void Edit(Action change, string? mergeKey = null)
    {
        long now = Environment.TickCount64;
        if (mergeKey == null || mergeKey != _mergeKey || now - _mergeTime > 1000) Begin();
        (_mergeKey, _mergeTime) = (mergeKey, now);
        change();
        Touch();
    }

    /// <summary>Takes the selected clips off the tracks. Their files stay on the disk, and in the clip list.</summary>
    public void RemoveMarked(bool closeGap)
    {
        if (Marked is not { Count: > 0 } clips) return;
        Edit(() => Project.Remove(clips, closeGap));
        Selected = null;
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    void Step(List<Project> from, List<Project> to)
    {
        if (from.Count == 0) return;
        to.Add(Snapshot);
        var snapshot = from[^1];
        from.RemoveAt(from.Count - 1);
        (_before, _mergeKey) = (null, null);
        Dirty = true;
        Revision++;
        Replace(_snapshots.Restore(snapshot), snapshot);
    }

    /// <summary>The project was written to a file as it was at a revision. What was changed while it was being written is still to be saved.</summary>
    public void Saved(string path, int revision) => (FilePath, Dirty) = (path, Revision != revision);

    public void Load(Project project, string? path)
    {
        _undo.Clear(); _redo.Clear();
        (_before, _mergeKey) = (null, null);
        (_marked, FilePath, Dirty) = ([], path, false);
        project.CompleteLibrary();
        Replace(project, _snapshots.Take(project));
        Playhead = 0;
    }

    void Replace(Project project, Project snapshot)
    {
        // The same file in the other project, when it is there
        if (_listed != null) _listed = project.Library.Find(i => i.Paths.Intersect(_listed.Paths, StringComparer.OrdinalIgnoreCase).Any());
        Project = project;
        Snapshot = snapshot;
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }
}
