using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KreatonVideo.Engine;
using Track = KreatonVideo.Engine.Track;

namespace KreatonVideo;

/// <summary>The files of the project, whether they are on a track or not. They are dragged from here to the tracks.</summary>
public sealed class ClipList : UserControl
{
    /// <summary>The height of the line with the fold arrow, which the objects beside it share.</summary>
    internal const double HeadHeight = 24;

    readonly Editor _editor;
    readonly TimelineControl _timeline;
    readonly StackPanel _rows = new();
    Project? _project;
    string? _shown;
    LibraryItem? _held;
    Point _from;
    bool _dragging;

    /// <summary>A clip is to be added at a time, on a track when one was pointed at.</summary>
    public event Action<LibraryItem, double, Track?>? Chosen;
    /// <summary>Files are to be added to the list.</summary>
    public event Action? AddAsked;

    public ClipList(Editor editor, TimelineControl timeline)
    {
        (_editor, _timeline, Background) = (editor, timeline, Look.Panel);
        var body = new ScrollViewer { Content = _rows, Width = 190, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var title = new TextBlock { Text = "Clips", FontWeight = FontWeight.SemiBold, Foreground = Look.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
        var add = HeaderBar.Tool(null, "+", "Add to the clip list", "Add files to this list, without putting them on a track", () => AddAsked?.Invoke());
        add.Padding = new Thickness(8, 2);
        var arrow = new TextBlock { Text = "‹", Foreground = Look.Dim };
        var fold = HeaderBar.Tool(arrow, null, "Clips", "Show or hide the clip list", () =>
        {
            body.IsVisible = title.IsVisible = add.IsVisible = !body.IsVisible;
            arrow.Text = body.IsVisible ? "‹" : "›";
        });
        (fold.Padding, fold.Height) = (new Thickness(6, 1), HeadHeight);
        DockPanel.SetDock(fold, Dock.Right);
        DockPanel.SetDock(add, Dock.Right);
        var head = new DockPanel { Margin = new Thickness(2, 2), Height = HeadHeight, Children = { fold, add, title } };
        DockPanel.SetDock(head, Dock.Top);
        Content = new Border { BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = new DockPanel { Children = { head, body } } };
        editor.Changed += Show;
        editor.SelectionChanged += Colour;
        Show();
    }

    void Show()
    {
        var project = _editor.Project;
        // Called for every step of a drag on the tracks, so the rows are only made again when they have to be
        string now = string.Join("|", project.Library.Select(i => $"{i.Name}*{i.Main.Duration}*{i.Paths.FirstOrDefault()}*{i.IsUsed(project)}"));
        if (project == _project && now == _shown) return;
        (_project, _shown) = (project, now);
        _rows.Children.Clear();
        foreach (var item in project.Library) _rows.Children.Add(Row(item, item.IsUsed(project)));
        Colour();
        if (project.Library.Count == 0)
            _rows.Children.Add(new TextBlock
            {
                Text = "Drop files here to have them ready, and drag them to a track when you need them.",
                TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12, Margin = new Thickness(10, 6),
            });
    }

    static readonly IBrush SelectedRow = Brush.Parse("#2F4A6B");

    /// <summary>Shows which file is selected, and which one the mouse is over.</summary>
    void Colour()
    {
        foreach (var row in _rows.Children.OfType<Border>()) row.Background = row.Tag == _editor.Listed ? SelectedRow : row.IsPointerOver ? Look.Line : Brushes.Transparent;
    }

    Border Row(LibraryItem item, bool used)
    {
        var icon = Icons.Picture(item.Main switch { VideoClip => Icons.Film, AudioClip => Icons.Sound, _ => Icons.Photo });
        icon.Margin = new Thickness(2, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        double d = item.Main.Duration;
        string about = item.Main is ImageClip ? "picture" : $"{(int)d / 60}:{(int)d % 60:00}";
        var row = new Border
        {
            Background = Brushes.Transparent, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 4), Margin = new Thickness(4, 0), Tag = item,
            Child = new DockPanel { Children = { icon, new StackPanel { Children = {
                new TextBlock { Text = item.Name, FontSize = 12, Foreground = Look.Text, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = used ? about + "  ·  on a track" : about, FontSize = 11, Foreground = Look.Dim } } } } },
        };
        AutomationProperties.SetName(row, item.Name);
        ToolTip.SetTip(row, $"{item.Paths.FirstOrDefault()}\nClick to see what it is, drag it to a track, or double-click to add it at the playhead");
        row.PointerEntered += (_, _) => Colour();
        row.PointerExited += (_, _) => Colour();
        row.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) { _editor.Listed = item; return; }
            e.Handled = true;
            if (e.ClickCount == 2) { Chosen?.Invoke(item, _editor.Playhead, null); return; }
            (_held, _from, _dragging) = (item, e.GetPosition(this), false);
            e.Pointer.Capture(row);
        };
        row.PointerMoved += (_, e) =>
        {
            if (_held == null) return;
            var moved = e.GetPosition(this) - _from;
            if (!_dragging && Math.Abs(moved.X) < 5 && Math.Abs(moved.Y) < 5) return;
            _dragging = true;
            ToolTip.SetIsOpen(row, false);
            row.Cursor = new Cursor(_timeline.Hover(_held, e.GetPosition(_timeline)) ? StandardCursorType.DragCopy : StandardCursorType.No);
        };
        row.PointerReleased += (_, e) =>
        {
            if (_held is not { } held) return;
            var target = _dragging ? _timeline.TargetAt(held, e.GetPosition(_timeline)) : null;
            if (!_dragging) _editor.Listed = held;
            LetGo(row);
            if (target is { } t) Chosen?.Invoke(held, t.Time, t.Track);
        };
        row.PointerCaptureLost += (_, _) => LetGo(row);

        MenuItem Item(string text, Action action, bool possible = true)
        {
            var m = new MenuItem { Header = text, IsEnabled = possible };
            m.Click += (_, _) => action();
            return m;
        }
        // On the tracks as well, as a file that is in use belongs in the list
        void Remove(bool closeGap) => _editor.Edit(() =>
        {
            _editor.Project.Remove(item.UsedBy(_editor.Project).ToList(), closeGap);
            _editor.Project.Library.Remove(item);
        });
        MenuItem[] remove = used ? [Item("Remove from the list and the tracks", () => Remove(false)), Item("Remove from both and close the gaps", () => Remove(true))]
            : [Item("Remove from the list", () => Remove(false))];
        row.ContextMenu = new ContextMenu
        {
            ItemsSource = (Control[])
            [
                Item("Add at the playhead", () => Chosen?.Invoke(item, _editor.Playhead, null)),
                Item("Show in folder", () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{item.Paths.First()}\"").Dispose(), item.Paths.Any(File.Exists)),
                new Separator(), .. remove,
            ],
        };
        return row;
    }

    void LetGo(Border row)
    {
        (_held, _dragging, row.Cursor) = (null, false, null);
        _timeline.EndHover();
    }
}
