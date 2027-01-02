using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using KreatonVideo.Engine;
using Track = KreatonVideo.Engine.Track;

namespace KreatonVideo;

/// <summary>Everything that goes from or to the disk: opening and saving projects, adding files to them and exporting the video.</summary>
/// <param name="pause">Stops the playback.</param>
/// <param name="say">Tells the user something, and whether it is a problem.</param>
sealed class ProjectFiles(Window window, Editor editor, TimelineControl timeline, Action pause, Action<string, bool> say)
{
    static readonly FilePickerFileType ProjectType = new("Kreaton Video project") { Patterns = ["*.kvproj"] };

    CancellationTokenSource? _exporting;

    /// <summary>The project has got another name or was saved, or an export began or ended.</summary>
    public event Action? StateChanged;
    /// <summary>How far the export is, from 0 to 1.</summary>
    public event Action<double>? Progressed;

    public bool Exporting => _exporting != null;
    public void CancelExport() => _exporting?.Cancel();

    void Say(string text, bool problem = false) => say(text, problem);

    // ---- Projects and the files in them ----

    public static bool IsProject(string path) => path.EndsWith(".kvproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens what was dropped on the window or given at the start: a project, and any number of other files to add to it.</summary>
    public async Task OpenOrImport(IReadOnlyList<string> paths)
    {
        var projects = paths.Where(p => IsProject(p)).ToList();
        if (projects.Count > 1) { Say("Only one project can be open at a time.", true); return; }
        if (projects.Count == 1 && (!await MayDiscard() || !OpenFile(projects[0]))) return;
        ImportFiles([.. paths.Except(projects)]);
    }

    /// <summary>Adds files one after another from the playhead on, as one step to undo.</summary>
    void ImportFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var problems = new List<string>();
        var (parts, clips) = Importer.ReadFiles(editor.Project, paths, editor.Playhead, (path, e) => problems.Add($"{Path.GetFileName(path)} could not be added: {e.Message}"));
        if (clips.Count > 0)
        {
            bool first = !editor.Project.AllClips.Any();
            editor.Edit(() => editor.Project.Merge(parts));
            // With the pictures selected, a transition for all of them is one click away
            var seen = clips.Where(c => c is VisualClip).ToList();
            editor.Mark(seen.Count > 0 ? seen : clips);
            if (first) timeline.Fit();
        }
        string added = clips.Count switch { 0 => "", 1 => $"Added {clips[0].Name}. ", _ => $"Added {clips.Count} files. " };
        Say((added + string.Join(" ", problems)).Trim(), problems.Count > 0);
    }

    public async void Import() => ImportFiles(await PickFiles());

    public async void AddToList() => AddToList(await PickFiles());

    /// <summary>Adds files to the clip list only, for later.</summary>
    public void AddToList(IReadOnlyList<string> paths)
    {
        var items = new List<LibraryItem>();
        var problems = new List<string>();
        foreach (string path in paths)
        {
            try { items.Add(Importer.Read(editor.Project, path)); }
            catch (Exception e) { problems.Add($"{Path.GetFileName(path)} could not be added: {e.Message}"); }
        }
        var known = editor.Project.Library.SelectMany(i => i.Paths).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int there = items.RemoveAll(i => i.Paths.Any(known.Contains));
        if (items.Count > 0) editor.Edit(() => items.ForEach(i => editor.Project.Remember(i)));
        string added = items.Count switch { 0 => "", 1 => $"Added {items[0].Name} to the clip list. ", _ => $"Added {items.Count} files to the clip list. " };
        if (there > 0) added += there == 1 ? "One file was there already. " : $"{there} files were there already. ";
        if (paths.Count > 0) Say((added + string.Join(" ", problems)).Trim(), problems.Count > 0);
    }

    public void AddFromList(LibraryItem item, double time, Track? track)
    {
        bool first = !editor.Project.AllClips.Any();
        Clip? clip = null;
        editor.Edit(() => clip = Importer.Add(editor.Project, item, time, track));
        editor.Selected = clip;
        if (first) timeline.Fit();
        Say($"Added {item.Name}");
    }

    async Task<IReadOnlyList<string>> PickFiles()
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add video, sound or pictures", AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Video, sound and pictures") { Patterns = Importer.Patterns }, FilePickerFileTypes.All],
        });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public async void New()
    {
        if (!await MayDiscard()) return;
        pause();
        editor.Load(new Project(), null);
        timeline.Fit();
        StateChanged?.Invoke();
        Say("");
    }

    public async void Open()
    {
        if (!await MayDiscard()) return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open project", FileTypeFilter = [ProjectType] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) OpenFile(path);
    }

    /// <summary>Opens a project from the list of recent ones, or takes it off the list when it is gone.</summary>
    public async void OpenRecent(string path)
    {
        if (!File.Exists(path)) { Recents.Remove(path); Say($"{path} is no longer there.", true); }
        else if (await MayDiscard()) OpenFile(path);
    }

    bool OpenFile(string path)
    {
        try
        {
            pause();
            editor.Load(Project.FromJson(File.ReadAllText(path)), path);
            timeline.Fit();
            StateChanged?.Invoke();
            Recents.Add(path);
            var missing = editor.Project.Library.SelectMany(i => i.Paths).Where(p => !File.Exists(p)).Distinct().Select(Path.GetFileName).ToList();
            Say(missing.Count == 0 ? "" : "Files not found: " + string.Join(", ", missing), missing.Count > 0);
            return true;
        }
        catch (Exception e) { Say($"The project could not be opened: {e.Message}", true); return false; }
    }

    public async Task<bool> Save(bool asNew)
    {
        string? path = asNew ? null : editor.FilePath;
        if (path == null)
        {
            var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save project", DefaultExtension = "kvproj", FileTypeChoices = [ProjectType], SuggestedFileName = "My video",
            });
            path = file?.TryGetLocalPath();
            if (path == null) return false;
        }
        try
        {
            // Written next to it first, so that a full disk can't spoil the project that is there
            string temporary = path + ".tmp";
            int revision = editor.Revision;
            await File.WriteAllTextAsync(temporary, editor.Project.ToJson());
            File.Move(temporary, path, true);
            editor.Saved(path, revision);
            Recents.Add(path);
            StateChanged?.Invoke();
            Say("Saved");
            return true;
        }
        catch (Exception e) { Say($"The project could not be saved: {e.Message}", true); return false; }
    }

    public async void Export()
    {
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export video", DefaultExtension = "mp4", FileTypeChoices = [new FilePickerFileType("MP4 video") { Patterns = ["*.mp4"] }],
            SuggestedFileName = editor.FilePath == null ? "My video" : Path.GetFileNameWithoutExtension(editor.FilePath),
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (editor.Project.Library.SelectMany(i => i.Paths).Any(used => string.Equals(Path.GetFullPath(used), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)))
        {
            Say("That file is used in the project. Choose another name for the export.", true);
            return;
        }
        pause();
        _exporting = new CancellationTokenSource();
        Progressed?.Invoke(0);
        StateChanged?.Invoke();
        Say("Exporting…");
        try
        {
            await Exporter.Export(editor.Project, path, new Progress<double>(v => Progressed?.Invoke(v)), _exporting.Token);
            Say($"Exported to {path}");
        }
        catch (OperationCanceledException) { Say("Export cancelled"); }
        catch (Exception e) { Say($"The export failed: {e.Message}", true); }
        _exporting.Dispose();
        _exporting = null;
        StateChanged?.Invoke();
    }

    // ---- Before the project is closed ----

    /// <summary>Asks whether changes are to be saved, if there are any. Tells whether the project may be closed.</summary>
    public async Task<bool> MayDiscard()
    {
        if (!editor.Dirty) return true;
        var ask = new Window
        {
            Title = "Kreaton Video", Icon = App.Icon, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, Background = Look.Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        Button Answer(string text, bool? value) => MainWindow.Tool(text, text, () => ask.Close(value));
        ask.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = "Save the changes to the project?" },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Answer("Save", true), Answer("Don't save", false), Answer("Cancel", null) } },
            },
        };
        return await ask.ShowDialog<bool?>(window) switch { true => await Save(false) && !editor.Dirty, false => true, _ => false };
    }
}
