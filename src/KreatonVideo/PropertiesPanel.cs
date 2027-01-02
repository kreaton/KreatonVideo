using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using KreatonVideo.Engine;

namespace KreatonVideo;

/// <summary>The settings of the selected clip, or of the project when nothing is selected.</summary>
public sealed class PropertiesPanel : UserControl
{
    readonly Editor _editor;
    readonly StackPanel _stack = new() { Spacing = 6, Margin = new Thickness(12) };
    readonly List<Action> _refresh = [];
    /// <summary>The groups that are folded out. They stay so when another clip is selected.</summary>
    readonly HashSet<string> _open = ["Text", "Emoticon"];      // what is typed is wanted right away
    bool _refreshing;

    public PropertiesPanel(Editor editor)
    {
        _editor = editor;
        Background = Look.Panel;
        Content = new ScrollViewer { Content = _stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        editor.SelectionChanged += Build;
        editor.Changed += Refresh;
        editor.PlayheadChanged += Refresh;
        Build();
    }

    void Refresh()
    {
        _refreshing = true;
        try { foreach (var action in _refresh) action(); }
        finally { _refreshing = false; }
    }

    void Build()
    {
        // Sliders report their lowest value when they are put in place, which must not end up in the clip
        _refreshing = true;
        _stack.Children.Clear();
        _refresh.Clear();
        if (_editor.Listed is { } file) BuildFile(file);
        else if (_editor.Marked.Count > 1) BuildSeveral();
        else switch (_editor.Selected)
        {
            case null: BuildProject(); break;
            case AudioClip a: BuildAudio(a); break;
            case VisualClip v: BuildVisual(v); break;
        }
        Refresh();
    }

    // ---- Building blocks ----

    void Title(string text) => _stack.Children.Add(new TextBlock
    {
        Text = text, FontWeight = FontWeight.SemiBold, Foreground = Look.Text, Margin = new Thickness(0, _stack.Children.Count == 0 ? 0 : 12, 0, 2),
    });

    /// <summary>The name of a group that folds in and out. Tells whether it is out, and its settings are to be added.</summary>
    bool Fold(string name)
    {
        bool open = _open.Contains(name);
        var header = HeaderBar.Tool(new TextBlock { Text = open ? "▾" : "▸", Width = 12, Foreground = Look.Dim }, name, name, open ? "Hide these settings" : "Show these settings", () =>
        {
            if (!_open.Remove(name)) _open.Add(name);
            Build();
        });
        (header.HorizontalAlignment, header.Padding, header.Margin, header.FontWeight) = (HorizontalAlignment.Left, new Thickness(4, 4, 10, 4), new Thickness(-4, 4, 0, 0), FontWeight.SemiBold);
        _stack.Children.Add(header);
        return open;
    }

    void Row(string label, Control control)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("104,*") };
        grid.Children.Add(new TextBlock { Text = label, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(control, 1);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        grid.Children.Add(control);
        _stack.Children.Add(grid);
    }

    void Number(string label, Func<double> get, Action<double> set, double min, double max, double step = 1, string format = "0")
    {
        var box = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = format };
        _refresh.Add(() => { if (Math.Abs((double)(box.Value ?? 0) - get()) > step / 1000) box.Value = (decimal)Math.Clamp(get(), min, max); });
        box.ValueChanged += (_, e) =>
        {
            if (!_refreshing && e.NewValue is { } v) _editor.Edit(() => set((double)v), label);
        };
        Row(label, box);
    }

    void Slide(string label, Func<double> get, Action<double> set, double min, double max, Func<double, string>? show = null)
    {
        show ??= v => $"{v * 100:0} %";
        var slider = new Slider { Minimum = min, Maximum = max };
        var text = new TextBlock { Width = 48, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Text };
        _refresh.Add(() => { slider.Value = get(); text.Text = show(get()); });
        slider.ValueChanged += (_, e) => { if (!_refreshing) _editor.Edit(() => set(e.NewValue), label); };
        var dock = new DockPanel();
        DockPanel.SetDock(text, Dock.Right);
        dock.Children.Add(text);
        dock.Children.Add(slider);
        Row(label, dock);
    }

    void Check(string label, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = label };
        _refresh.Add(() => box.IsChecked = get());
        box.IsCheckedChanged += (_, _) => { if (!_refreshing) _editor.Edit(() => set(box.IsChecked == true)); };
        _stack.Children.Add(box);
    }

    void Choice<T>(string label, (T Value, string Name)[] options, Func<T> get, Action<T> set)
    {
        var box = new ComboBox { ItemsSource = options.Select(o => o.Name).ToArray() };
        _refresh.Add(() => box.SelectedIndex = Array.FindIndex(options, o => Equals(o.Value, get())));
        box.SelectionChanged += (_, _) => { if (!_refreshing && box.SelectedIndex >= 0) _editor.Edit(() => set(options[box.SelectedIndex].Value)); };
        Row(label, box);
    }

    static readonly string[] Swatches =
    [
        "#E53935", "#FB8C00", "#FFC107", "#43A047", "#00ACC1", "#1E88E5", "#8E24AA", "#EC407A",
        "#FFFFFF", "#BDBDBD", "#616161", "#000000", "#66FFEB3B", "#6643A047", "#661E88E5", "#00000000",
    ];

    void Colour(string label, Func<string> get, Action<string> set)
    {
        var swatch = new Border { Width = 26, Height = 16, BorderBrush = Look.Dim, BorderThickness = new Thickness(1) };
        var name = new TextBlock { Foreground = Look.Text, Margin = new Thickness(8, 0, 0, 0) };
        var button = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, name } },
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        static bool None(string c) => Color.TryParse(c, out var v) && v.A == 0;
        _refresh.Add(() =>
        {
            swatch.Background = Color.TryParse(get(), out var c) ? new SolidColorBrush(c) : null;
            name.Text = None(get()) ? "none" : get();
        });
        var flyout = new Flyout();
        var grid = new UniformGrid { Columns = 8 };
        foreach (var colour in Swatches)
        {
            var pick = new Button
            {
                Width = 26, Height = 26, Margin = new Thickness(2), Background = Brush.Parse(colour), BorderBrush = Look.Dim,
                BorderThickness = new Thickness(1), Padding = new Thickness(0), Content = None(colour) ? "∅" : null,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            ToolTip.SetTip(pick, None(colour) ? "None" : colour);
            pick.Click += (_, _) => { _editor.Edit(() => set(colour)); flyout.Hide(); };
            grid.Children.Add(pick);
        }
        var hex = new TextBox { PlaceholderText = "#RRGGBB or #AARRGGBB" };
        hex.TextChanged += (_, _) =>
        {
            if (hex.Text?.Length is 7 or 9 && Color.TryParse(hex.Text, out _) && hex.Text != get()) _editor.Edit(() => set(hex.Text), label);
        };
        flyout.Opened += (_, _) => hex.Text = get();
        flyout.Content = new StackPanel { Spacing = 8, Children = { grid, hex } };
        button.Flyout = flyout;
        Row(label, button);
    }

    static Button Push(string text, string tip, Action action)
    {
        var b = new Button { Content = text };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => action();
        return b;
    }

    static WrapPanel Buttons(params Control[] items)
    {
        var panel = new WrapPanel();
        foreach (var i in items) { i.Margin = new Thickness(0, 0, 6, 6); panel.Children.Add(i); }
        return panel;
    }

    // ---- What there is to set ----

    static readonly (TransitionKind, string)[] TransitionNames =
    [
        (TransitionKind.None, "None"), (TransitionKind.Dissolve, "Cross fade"), (TransitionKind.FadeBlack, "Through black"), (TransitionKind.FadeWhite, "Through white"), (TransitionKind.SlideLeft, "Slide left"), (TransitionKind.SlideUp, "Slide up"),
        (TransitionKind.Push, "Push"), (TransitionKind.Wipe, "Wipe"), (TransitionKind.Circle, "Circle"), (TransitionKind.Zoom, "Zoom"),
    ];

    static readonly (TransitionKind, string)[] SoundTransitionNames = [(TransitionKind.None, "None"), (TransitionKind.Dissolve, "Cross fade")];

    void BuildTransitions(Clip clip, (TransitionKind, string)[] names, string about)
    {
        if (!Fold("Transitions")) return;
        _stack.Children.Add(new TextBlock { Text = about, TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12 });
        foreach (var (label, t) in new[] { ("At start", clip.TransitionIn), ("At end", clip.TransitionOut) })
        {
            Choice(label, names, () => t.Kind, v => t.Kind = v);
            Slide(label == "At start" ? "Start length" : "End length", () => t.Duration, v => t.Duration = Math.Round(v, 2), 0.1, 3, v => $"{v:0.0} s");
        }
    }

    void BuildSeveral()
    {
        Title($"{_editor.Marked.Count} clips");
        var joints = _editor.Joints;
        _stack.Children.Add(new TextBlock
        {
            Text = joints.Count > 0 ? "The transition from each clip to the next one."
                : "A transition needs two clips that touch, on the same track. Drag them together first.",
            TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12,
        });
        if (joints.Count == 0) return;
        var names = joints.All(c => c is AudioClip) ? SoundTransitionNames : TransitionNames;
        var first = joints.FirstOrDefault(c => c is not AudioClip) ?? joints[0];
        Choice("Transition", names, () => first.TransitionIn.Kind, kind =>
        {
            foreach (var c in joints) c.TransitionIn.Kind = c is AudioClip && kind != TransitionKind.None ? TransitionKind.Dissolve : kind;
        });
        Slide("Length", () => first.TransitionIn.Duration, v => { foreach (var c in joints) c.TransitionIn.Duration = Math.Round(v, 2); }, 0.1, 3, v => $"{v:0.0} s");
    }

    void BuildTiming(Clip c)
    {
        Title(c switch { VideoClip => "Video", ImageClip => "Picture", AudioClip => "Sound", ShapeClip { Kind: ShapeKind.BlockArrow } => "Block arrow", ShapeClip { Kind: ShapeKind.Emoji } => "Emoticon", ShapeClip s => s.Kind.ToString(), _ => "Clip" });
        var time = new TextBlock { Foreground = Look.Dim, FontSize = 12 };
        _refresh.Add(() => time.Text = $"{c.Start:0.00} s to {c.End:0.00} s  ·  {c.Duration:0.00} s long");
        _stack.Children.Add(time);
    }

    void BuildVisual(VisualClip c)
    {
        double Now() => _editor.ClipTime(c);
        BuildTiming(c);
        BuildTransitions(c, TransitionNames, "At the start, the clip right before it on the track is led over into this one.");

        if (c is ShapeClip s) BuildShape(s);
        if (c is VideoClip { CursorPath: not null } video) BuildCursor(video.Cursor);
        if (c is VideoClip { KeysPath: { } keysPath } withKeys) BuildKeys(withKeys, keysPath);

        if (Fold("Animation"))
        {
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12 };
            _refresh.Add(() => hint.Text = c.KeyTimes.Any()
                ? "Move the playhead and change the clip: a keyframe is set there."
                : "Pick a ready-made animation, or add a keyframe, move the playhead and change the clip.");
            _stack.Children.Add(hint);
            KeyButtons(c, "Fix how the clip looks at the playhead (K)");

            var names = new Dictionary<AnimationPreset, string>
            {
                [AnimationPreset.FadeIn] = "Fade in", [AnimationPreset.FadeOut] = "Fade out", [AnimationPreset.PopIn] = "Pop in",
                [AnimationPreset.SlideInLeft] = "Slide in", [AnimationPreset.SlideInBottom] = "Rise", [AnimationPreset.DropIn] = "Drop in",
                [AnimationPreset.Pulse] = "Pulse", [AnimationPreset.Spin] = "Spin",
            };
            if (c is ShapeClip { Kind: not ShapeKind.Blur }) names[AnimationPreset.DrawOn] = "Draw on";
            _stack.Children.Add(Buttons([.. names.Select(n => Push(n.Value, "Add this animation", () => _editor.Edit(() => Presets.Apply(c, n.Key, _editor.Project, Now()))))]));

            EasingRow(c);
        }

        if (Fold("Position and size"))
        {
            Number("X", () => c.X.At(Now()), v => c.X.Set(Now(), v), -20000, 20000, 10);
            Number("Y", () => c.Y.At(Now()), v => c.Y.Set(Now(), v), -20000, 20000, 10);
            Number("Width", () => c.Width.At(Now()), v => c.Width.Set(Now(), v), 0, 20000, 10);
            Number("Height", () => c.Height.At(Now()), v => c.Height.Set(Now(), v), 0, 20000, 10);
            Number("Rotation", () => c.Rotation.At(Now()), v => c.Rotation.Set(Now(), v), -3600, 3600, 5);
            Slide("Opacity", () => c.Opacity.At(Now()), v => c.Opacity.Set(Now(), v), 0, 1);
            if (c is ShapeClip { Kind: not ShapeKind.Blur }) Slide("Drawn", () => c.Draw.At(Now()), v => c.Draw.Set(Now(), v), 0, 1);
        }
    }

    void BuildShape(ShapeClip s)
    {
        double Now() => _editor.ClipTime(s);
        void Shadow() => Check("Shadow", () => s.Shadow, v => s.Shadow = v);

        if ((s.Kind is ShapeKind.Text or ShapeKind.Callout) && Fold("Text"))
        {
            var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
            _refresh.Add(() => { if (text.Text != s.Text) text.Text = s.Text; });
            text.TextChanged += (_, _) => { if (!_refreshing && text.Text != s.Text) _editor.Edit(() => s.Text = text.Text ?? "", "text"); };
            _stack.Children.Add(text);
            Number("Text size", () => s.FontSize, v => s.FontSize = v, 8, 600, 2);
            Colour("Text colour", () => s.TextColor, v => s.TextColor = v);
            if (s.Kind == ShapeKind.Text) Shadow();
        }
        if (s.Kind == ShapeKind.Emoji && Fold("Emoticon"))
        {
            var emoji = new TextBox { FontSize = 20 };
            _refresh.Add(() => { if (emoji.Text != s.Text) emoji.Text = s.Text; });
            emoji.TextChanged += (_, _) => { if (!_refreshing && emoji.Text != s.Text) _editor.Edit(() => s.Text = emoji.Text ?? "", "text"); };
            Row("Emoticon", emoji);
            Shadow();
        }
        if (s.Kind is not (ShapeKind.Text or ShapeKind.Emoji) && Fold("Appearance"))
        {
            if (s.Kind == ShapeKind.Blur) Slide("Strength", () => s.BlurAmount, v => s.BlurAmount = v, 2, 60, v => $"{v:0}");
            else
            {
                if (s.Kind is not (ShapeKind.Arrow or ShapeKind.Line)) Colour("Fill", () => s.Fill, v => s.Fill = v);
                if (s.Kind != ShapeKind.Highlight)
                {
                    Colour("Line", () => s.Stroke, v => s.Stroke = v);
                    Slide("Thickness", () => s.Thickness, v => s.Thickness = Math.Round(v), 0, 40, v => $"{v:0}");
                }
            }
            if (s.Kind is ShapeKind.Rectangle or ShapeKind.Callout or ShapeKind.Highlight or ShapeKind.Blur)
                Slide("Round corners", () => s.CornerRadius, v => s.CornerRadius = Math.Round(v), 0, 80, v => $"{v:0}");
            if (s.Kind is not (ShapeKind.Blur or ShapeKind.Highlight)) Shadow();
        }
        if (s.CanCurve && Fold("Curve"))
        {
            Check("Bezier curve", () => s.IsCurved, on =>
            {
                if (on) s.SetCurve(Now(), 0.25, -0.25, 0.75, -0.25);
                else s.Straighten();
            });
            _stack.Children.Add(new TextBlock
            {
                Text = "Drag the round handle in the middle to bend the line, and the yellow ones to shape the curve. Double-click the middle to make it straight.",
                TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12,
            });
        }
    }

    void BuildCursor(CursorSettings m)
    {
        if (!Fold("Mouse pointer")) return;
        Check("Show pointer", () => m.Visible, v => m.Visible = v);
        Slide("Size", () => m.Scale, v => m.Scale = Math.Round(v, 1), 0.5, 5, v => $"{v:0.0}×");
        Check("Rings on clicks", () => m.ClickRings, v => m.ClickRings = v);
        Check("Highlight", () => m.Highlight, v => m.Highlight = v);
        Check("Smooth movement", () => m.Smooth, v => m.Smooth = v);
        Check("Hide when still", () => m.HideWhenIdle, v => m.HideWhenIdle = v);
        Colour("Colour", () => m.Color, v => m.Color = v);
    }

    void BuildKeys(VideoClip c, string path)
    {
        if (!Fold("Keypresses")) return;
        var k = c.Keys;
        Check("Show keypresses", () => k.Visible, v => k.Visible = v);
        Choice("Place", [(KeyPosition.Bottom, "Bottom"), (KeyPosition.BottomLeft, "Bottom left"), (KeyPosition.BottomRight, "Bottom right"),
            (KeyPosition.Top, "Top"), (KeyPosition.TopLeft, "Top left"), (KeyPosition.TopRight, "Top right")], () => k.Position, v => k.Position = v);
        Slide("Size", () => k.Scale, v => k.Scale = Math.Round(v, 1), 0.5, 3, v => $"{v:0.0}×");
        Slide("Shown for", () => k.Seconds, v => k.Seconds = Math.Round(v, 1), 0.5, 5, v => $"{v:0.0} s");
        Colour("Colour", () => k.Color, v => k.Color = v);

        KeyTrack track;
        try { track = KeyTrack.Load(path); }
        catch (Exception e)
        {
            _stack.Children.Add(new TextBlock { Text = "The keypresses could not be read: " + e.Message, TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12 });
            return;
        }
        var list = new ListBox { MaxHeight = 170, Background = Look.Back };
        Avalonia.Automation.AutomationProperties.SetName(list, "Keypresses");
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<KeyGroup>((g, _) =>
        {
            if (g == null) return null;
            var remove = Push("✕", "Remove this from the video", () => _editor.Edit(() => k.Removed.AddRange(g.Presses.Select(p => p.T))));
            DockPanel.SetDock(remove, Dock.Right);
            double at = g.Start - c.In;
            var time = new TextBlock { Text = $"{(int)at / 60}:{at % 60:00.0}", Width = 46, Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center };
            return new DockPanel { Children = { remove, time, new TextBlock { Text = g.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } };
        });
        list.SelectionChanged += (_, _) => { if (!_refreshing && list.SelectedItem is KeyGroup g) _editor.Playhead = c.Start + g.Start - c.In + 0.01; };
        _stack.Children.Add(list);

        var back = Push("Bring back removed", "Show the removed keypresses again", () => _editor.Edit(k.Removed.Clear));
        var forGood = new Button { Content = "Erase", HorizontalAlignment = HorizontalAlignment.Right };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 10, MaxWidth = 260,
                Children = { new TextBlock { Text = "Erase the removed keypresses from the recording's file? This can't be undone.", TextWrapping = TextWrapping.Wrap }, forGood },
            },
        };
        var erase = Push("Erase from disk…", "Take the removed keypresses out of the recording's file too", () => { });
        erase.Flyout = flyout;
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12 };
        forGood.Click += (_, _) =>
        {
            flyout.Hide();
            try { KeyTrack.Erase(path, k); note.Text = "The removed keypresses are erased from disk."; }
            catch (Exception e) { note.Text = "They could not be erased: " + e.Message; }
        };
        _stack.Children.Add(Buttons(back, erase));
        _stack.Children.Add(note);

        string shown = "?";
        _refresh.Add(() =>
        {
            back.IsVisible = erase.IsVisible = k.Removed.Count > 0;
            // Called all the time during playback, so the list is only made again when it has to be
            string now = $"{k.Removed.Count} {k.Seconds} {c.In} {c.Duration}";
            if (now == shown) return;
            shown = now;
            list.ItemsSource = track.Groups(k, c.In, c.In + c.Duration);
        });
    }

    void KeyButtons(Clip c, string tip)
    {
        var remove = Push("Remove", "Remove the keyframe at the playhead (Shift+K)", () => _editor.RemoveKeyframe());
        var clear = Push("Clear all", "Remove all keyframes and keep the clip as it is now (Ctrl+Shift+K)", () => _editor.ClearKeyframes());
        _refresh.Add(() => { remove.IsEnabled = _editor.KeyAtPlayhead(c) != null; clear.IsEnabled = c.KeyTimes.Any(); });
        _stack.Children.Add(Buttons(Push("◆ Add keyframe", tip, () => _editor.AddKeyframe()), remove, clear));
    }

    /// <summary>How the values go on from the keyframe at the playhead.</summary>
    void EasingRow(Clip c)
    {
        var easing = new ComboBox { ItemsSource = new[] { "Steady", "Smooth", "Speeds up", "Slows down", "Bounce", "Jump at next" } };
        _refresh.Add(() =>
        {
            var key = _editor.KeyAtPlayhead(c) is { } k ? c.Properties.SelectMany(p => p.Keys).FirstOrDefault(x => Math.Abs(x.Time - k) < Animated.SameTime) : null;
            easing.IsEnabled = key != null;
            easing.SelectedIndex = key == null ? -1 : (int)key.Easing;
        });
        easing.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && easing.SelectedIndex >= 0 && _editor.KeyAtPlayhead(c) is { } k) _editor.Edit(() => c.SetEasing(k, (Easing)easing.SelectedIndex));
        };
        Row("From this key", easing);
    }

    void BuildAudio(AudioClip a)
    {
        BuildTiming(a);
        BuildTransitions(a, SoundTransitionNames,
            "At the start, the sound right before it on the track fades over into this one.");
        double Now() => _editor.ClipTime(a);
        void Hint(Func<string> text)
        {
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12 };
            _refresh.Add(() => hint.Text = text());
            _stack.Children.Add(hint);
        }

        if (Fold("Volume"))
        {
            Slide("This clip", () => a.Level.At(Now()), v => a.Level.Set(Now(), Math.Round(v, 2)), 0, 2);
            Hint(() => a.Level.IsAnimated
                ? "Move the playhead and change the volume: a keyframe is set there. You can also drag the points on the clip, sideways in time and up or down in volume."
                : "To change the volume along the way, add a keyframe, move the playhead and change the volume.");
            KeyButtons(a, "Fix the volume at the playhead (K)");
            EasingRow(a);

            // Said in words, as it reaches further than the clip that is selected
            Slide("Whole track", () => _editor.Project.TrackOf(a)?.Volume ?? 1, v => { if (_editor.Project.TrackOf(a) is { } t) t.Volume = Math.Round(v, 2); }, 0, 2);
            Hint(() => _editor.Project.TrackOf(a) is not { } t ? "" : t.Off ? $"{t.Name} is muted. Click its loudspeaker to hear it."
                : $"Turns all sounds on {t.Name} up or down together, on top of the volume of each clip.");
        }
        if (Fold("Fades"))
        {
            Slide("Fade in", () => a.FadeIn, v => a.FadeIn = Math.Round(v, 1), 0, 5, v => $"{v:0.0} s");
            Slide("Fade out", () => a.FadeOut, v => a.FadeOut = Math.Round(v, 1), 0, 5, v => $"{v:0.0} s");
        }
    }

    /// <summary>What a file in the clip list is. It is read in the background and filled in when it is there.</summary>
    async void BuildFile(LibraryItem item)
    {
        Title(item.Name);
        var picture = new Image { MaxHeight = 220, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = item.Main is not AudioClip };
        Avalonia.Automation.AutomationProperties.SetName(picture, "Thumbnail");
        _stack.Children.Add(picture);
        var reading = new TextBlock { Text = "Reading…", Foreground = Look.Dim, FontSize = 12 };
        _stack.Children.Add(reading);

        var details = await FileDetails.Read(item);
        // Something else was selected meanwhile, and the panel is no longer about this file
        if (!_stack.Children.Remove(reading)) return;
        if (details.Thumbnail is { } png) picture.Source = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(png));
        else picture.IsVisible = false;
        void Rows(string title, IReadOnlyList<(string Name, string Value)> rows)
        {
            if (rows.Count == 0) return;
            Title(title);
            foreach (var (name, value) in rows) Row(name, new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = Look.Text, FontSize = 12 });
        }
        Rows("File", details.File);
        Rows(item.Main switch { ImageClip => "About the picture", VideoClip => "About the video", _ => "About the sound" }, details.Meta);
        if (item.Main is ImageClip && details.Meta.Count == 0)
            _stack.Children.Add(new TextBlock { Text = "The picture holds nothing about when or how it was taken.", TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) });
    }

    void BuildProject()
    {
        Title("Project");
        var sizes = new List<((int, int), string)>
        {
            ((1920, 1080), "1920 × 1080 (Full HD)"), ((1280, 720), "1280 × 720 (HD)"), ((2560, 1440), "2560 × 1440"),
            ((3840, 2160), "3840 × 2160 (4K)"), ((1080, 1920), "1080 × 1920 (upright)"), ((1080, 1080), "1080 × 1080 (square)"),
        };
        var p = _editor.Project;
        if (!sizes.Any(s => s.Item1 == (p.Width, p.Height))) sizes.Insert(0, ((p.Width, p.Height), $"{p.Width} × {p.Height}"));
        Choice("Picture size", [.. sizes], () => (_editor.Project.Width, _editor.Project.Height), v => (_editor.Project.Width, _editor.Project.Height) = v);
        Choice("Frames / second", [(24, "24"), (25, "25"), (30, "30"), (50, "50"), (60, "60")], () => _editor.Project.Fps, v => _editor.Project.Fps = v);
        Title("Tracks");
        _stack.Children.Add(Buttons(
            Push("+ Video track", "Add an empty track on top", () => _editor.Edit(() => _editor.Project.AddTrack(TrackKind.Visual))),
            Push("+ Audio track", "Add an empty track for sound", () => _editor.Edit(() => _editor.Project.AddTrack(TrackKind.Audio)))));
        Title("Keys");
        _stack.Children.Add(new TextBlock
        {
            Foreground = Look.Dim, FontSize = 12, LineHeight = 19, TextWrapping = TextWrapping.Wrap,
            Text = "Space  play or pause\nS  split at the playhead\nK  add keyframe\nShift+K  remove keyframe\nCtrl+Shift+K  remove all keyframes\nDelete  remove clip\nShift+Delete  remove and close the gap\n← →  one frame, with Shift one second\n"
                + "Page Up, Page Down  previous, next clip\nHome, End  start and end\nCtrl+click  select several clips\nCtrl+C, Ctrl+V  copy, paste at the playhead\nCtrl+Z, Ctrl+Y  undo, redo\nCtrl+N, Ctrl+O, Ctrl+S  new, open, save\nCtrl+wheel  zoom the timeline\n\nDrag a track's name to move the track, double-click it to rename it, and right-click it to remove the track.",
        });
    }
}
