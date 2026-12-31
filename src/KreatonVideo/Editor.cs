using KreatonVideo.Engine;

namespace KreatonVideo;

/// <summary>The open project, what is selected in it and the way back through the changes.</summary>
public sealed class Editor
{
    readonly Stack<string> _undo = new(), _redo = new();
    string? _before, _mergeKey;
    long _mergeTime;
    List<Guid> _marked = [];
    double _playhead;

    public Project Project { get; private set; } = new();
    /// <summary>A copy that is never changed, for the threads that draw and play.</summary>
    public Project Snapshot { get; private set; } = new();
    public string? FilePath { get; set; }
    public bool Dirty { get; set; }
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
            if (value == null ? _marked.Count == 0 : _marked.Count == 1 && _marked[0] == value.Id) return;
            _marked = value == null ? [] : [value.Id];
            SelectionChanged?.Invoke();
        }
    }

    /// <summary>All selected clips. The first one is Selected.</summary>
    public IReadOnlyList<Clip> Marked => [.. _marked.Select(Project.Find).OfType<Clip>()];

    /// <summary>Adds a clip to the selected ones, or takes it out again.</summary>
    public void ToggleMark(Clip clip)
    {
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

    /// <summary>Lets every selected clip that touches the next one go over into it. False when there are none.</summary>
    public bool Join(TransitionKind kind)
    {
        var joints = Joints;
        if (joints.Count == 0) return false;
        Edit(() =>
        {
            foreach (var c in joints)
            {
                if (!c.TransitionIn.Active) c.TransitionIn.Duration = 1;
                c.TransitionIn.Kind = c is AudioClip ? TransitionKind.Dissolve : kind;
            }
        });
        return true;
    }

    // ---- Keyframes at the playhead ----

    /// <summary>The clip whose keyframes can be changed: the selected one, when it is the only one.</summary>
    VisualClip? Animatable => Marked is [VisualClip v] ? v : null;

    public double ClipTime(Clip c) => Math.Clamp(Playhead - c.Start, 0, c.Duration);
    /// <summary>The keyframe at the playhead, which sits on whole frames while keyframes need not.</summary>
    public double? KeyAtPlayhead(VisualClip c) => c.KeyNear(ClipTime(c), 0.5 / Project.Fps);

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
        _before = Project.ToJson();
        _mergeKey = null;
    }

    /// <summary>Reports a step of a change. The first one after Begin makes it possible to undo.</summary>
    public void Touch()
    {
        if (_before != null)
        {
            _undo.Push(_before);
            _redo.Clear();
            _before = null;
        }
        Dirty = true;
        Snapshot = Project.Clone();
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

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    void Step(Stack<string> from, Stack<string> to)
    {
        if (from.Count == 0) return;
        to.Push(Project.ToJson());
        _before = _mergeKey = null;
        Dirty = true;
        Replace(Project.FromJson(from.Pop()));
    }

    public void Load(Project project, string? path)
    {
        _undo.Clear(); _redo.Clear();
        _before = _mergeKey = null;
        (_marked, FilePath, Dirty) = ([], path, false);
        Replace(project);
        Playhead = 0;
    }

    void Replace(Project project)
    {
        Project = project;
        Snapshot = project.Clone();
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }
}
