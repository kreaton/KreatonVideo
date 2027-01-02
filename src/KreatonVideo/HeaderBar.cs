using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Path = Avalonia.Controls.Shapes.Path;

namespace KreatonVideo;

/// <summary>Our own title bar: the menu, the most used tools, the project's name and the window buttons on one green bar.</summary>
public sealed class HeaderBar : DockPanel
{
    public const double BarHeight = 40;

    const string MinimizeIcon = "M 0,5.5 H 10", MaximizeIcon = "M 0.5,0.5 H 9.5 V 9.5 H 0.5 Z",
        RestoreIcon = "M 0.5,2.5 H 7.5 V 9.5 H 0.5 Z M 2.5,2.5 V 0.5 H 9.5 V 7.5 H 7.5", CloseIcon = "M 0.5,0.5 L 9.5,9.5 M 9.5,0.5 L 0.5,9.5";
    static readonly IBrush Hover = B("#26FFFFFF"), Pressed = B("#40FFFFFF");

    static ImmutableSolidColorBrush B(string c) => new(Color.Parse(c));

    readonly TextBlock _project = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    /// <summary>The name of the project, beside the tools. It is a button for the project's settings.</summary>
    public string? Project { get => _project.Text; set => _project.Text = value; }

    public HeaderBar(Window window, Menu menu, Control[] tools, Action project, Button about)
    {
        Height = BarHeight;
        // Dark behind the text; the brightest end has only the window buttons, which need less contrast
        Background = new ImmutableLinearGradientBrush(
            [new ImmutableGradientStop(0, Color.Parse("#0A2E1A")), new ImmutableGradientStop(0.6, Color.Parse("#17693B")), new ImmutableGradientStop(1, Color.Parse("#22994F"))],
            startPoint: RelativePoint.TopLeft, endPoint: new RelativePoint(1, 0, RelativeUnit.Relative));
        TextElement.SetForeground(this, Brushes.White);
        TextElement.SetFontSize(this, 13);
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);   // drag, double-click and the window menu

        var icon = new Image { Source = new Bitmap(App.Asset("app-256.png")), Width = 22, Height = 22, Margin = new(11, 0, 7, 0) };
        RenderOptions.SetBitmapInterpolationMode(icon, BitmapInterpolationMode.HighQuality);
        Add(icon, Dock.Left);

        menu.VerticalAlignment = VerticalAlignment.Center;
        menu.Background = Brushes.Transparent;
        WindowDecorationProperties.SetElementRole(menu, WindowDecorationsElementRole.User);
        menu.Styles.Add(new Style(x => x.OfType<Menu>().Child().OfType<MenuItem>()) { Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(9, 6)) } });
        menu.Styles.Add(TopItem(null, Brushes.Transparent));
        menu.Styles.Add(TopItem(":pointerover", Hover));
        menu.Styles.Add(TopItem(":selected", Hover));
        menu.Styles.Add(TopItem(":open", Pressed));
        Add(menu, Dock.Left);
        Add(Separator(), Dock.Left);
        foreach (var t in tools) Add(t, Dock.Left);

        var maximize = Caption(MaximizeIcon, "Maximize", () => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        Add(Caption(CloseIcon, "Close", window.Close, close: true), Dock.Right);
        Add(maximize, Dock.Right);
        Add(Caption(MinimizeIcon, "Minimize", () => window.WindowState = WindowState.Minimized), Dock.Right);
        Add(about, Dock.Right);
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property != Window.WindowStateProperty) return;
            bool on = window.WindowState == WindowState.Maximized;
            maximize.Content = Line(on ? RestoreIcon : MaximizeIcon);
            Label(maximize, on ? "Restore" : "Maximize");
        };

        Add(Separator(), Dock.Left);
        var name = Tool(null, null, "Project", "Show the project's settings", project);
        (name.Content, name.HorizontalAlignment) = (_project, HorizontalAlignment.Left);     // the rest of the bar still moves the window
        Children.Add(name);
    }

    void Add(Control c, Dock side) { SetDock(c, side); Children.Add(c); }

    /// <summary>The words of the menu look like the buttons beside them. What drops down keeps its own look.</summary>
    static Style TopItem(string? state, IBrush background) => new(x =>
    {
        var item = x.OfType<Menu>().Child().OfType<MenuItem>();
        return (state == null ? item : item.Class(state)).Template().OfType<Border>().Name("PART_LayoutRoot");
    }) { Setters = { new Setter(Border.BackgroundProperty, background), new Setter(Border.CornerRadiusProperty, new CornerRadius(6)) } };

    public static Control Separator() => new Border { Width = 1, Height = 18, Background = B("#40FFFFFF"), Margin = new(7, 0), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A button of the bar: an icon, a text or both.</summary>
    public static Button Tool(Control? icon, string? text, string name, string tip, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        if (icon != null) content.Children.Add(icon);
        if (text != null) content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Content = content, Padding = new(8, 6), Margin = new(1, 0), Theme = Flat(6, Hover, Pressed) };
        Prepare(b, name, click);
        ToolTip.SetTip(b, tip);
        return b;
    }

    static Path Line(string outline) => new() { Data = Geometry.Parse(outline), Stroke = Brushes.White, StrokeThickness = 1, Width = 10, Height = 10 };

    static Button Caption(string icon, string name, Action click, bool close = false)
    {
        var b = new Button { Content = Line(icon), Width = 46, Height = BarHeight, Theme = Flat(0, close ? B("#E81123") : Hover, close ? B("#F1707A") : Pressed) };
        Prepare(b, name, click);
        return b;
    }

    static void Prepare(Button b, string name, Action click)
    {
        b.Focusable = false;
        b.VerticalAlignment = VerticalAlignment.Center;
        WindowDecorationProperties.SetElementRole(b, WindowDecorationsElementRole.User);      // a click, not a drag of the window
        Label(b, name);
        b.Click += (_, _) => click();
    }

    static void Label(Button b, string name) { ToolTip.SetTip(b, name); AutomationProperties.SetName(b, name); }

    /// <summary>A button that is only its content until the mouse is over it.</summary>
    static ControlTheme Flat(double radius, IBrush hover, IBrush pressed)
    {
        static Style When(string state, AvaloniaProperty property, object value) => new(x => x.Nesting().Class(state)) { Setters = { new Setter(property, value) } };
        return new ControlTheme(typeof(Button))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, Brushes.White),
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((b, scope) => new Border
                {
                    CornerRadius = new(radius),
                    [!Border.BackgroundProperty] = b[!TemplatedControl.BackgroundProperty],
                    [!Decorator.PaddingProperty] = b[!TemplatedControl.PaddingProperty],
                    Child = new ContentPresenter
                    {
                        Name = "PART_ContentPresenter",
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        [!ContentPresenter.ContentProperty] = b[!ContentControl.ContentProperty],
                    }.RegisterInNameScope(scope)
                }))
            },
            Children =
            {
                When(":pointerover", TemplatedControl.BackgroundProperty, hover), When(":pressed", TemplatedControl.BackgroundProperty, pressed),
                When(":disabled", OpacityProperty, 0.45),
            }
        };
    }
}
