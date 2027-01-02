using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using KreatonVideo.Engine;
using Path = Avalonia.Controls.Shapes.Path;

namespace KreatonVideo;

/// <summary>Line icons, drawn on a field of 24 by 24.</summary>
static class Icons
{
    public const string
        Split = "M3,6 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0 M3,18 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0 M20,4 L8.1,15.9 M14.5,14.5 L20,20 M8.1,8.1 L12,12",
        Remove = "M3,6 H21 M19,6 V20 a2,2 0 0 1 -2,2 H7 a2,2 0 0 1 -2,-2 V6 M8,6 V4 a2,2 0 0 1 2,-2 h4 a2,2 0 0 1 2,2 V6 M10,11 V17 M14,11 V17",
        Start = "M5,4 V20 M20,5 L9,12 L20,19 Z",
        PreviousClip = "M11,5 L4,12 L11,19 M20,5 L13,12 L20,19",
        NextClip = "M4,5 L11,12 L4,19 M13,5 L20,12 L13,19",
        Import = "M12,3 V15 M7,10 L12,15 L17,10 M4,17 V21 H20 V17",
        Export = "M12,15 V3 M7,8 L12,3 L17,8 M4,17 V21 H20 V17",
        Open = "M3,19 V5 H10 L12,8 H20 V11 M3,19 L6.5,11 H22 L18.5,19 Z",
        Save = "M4,4 H16 L20,8 V20 H4 Z M8,4 V9 H15 V4 M7,20 V13 H17 V20",
        Info = "M2.5,12 a9.5,9.5 0 1 0 19,0 a9.5,9.5 0 1 0 -19,0 M12,11 V17 M12,7 V7.1",
        Eye = "M1,12 C4,6.5 8,4.5 12,4.5 C16,4.5 20,6.5 23,12 C20,17.5 16,19.5 12,19.5 C8,19.5 4,17.5 1,12 Z M9,12 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0",
        EyeOff = Eye + " M4,3 L20,21",
        Sound = "M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z M15.5,8.5 a5,5 0 0 1 0,7 M18.5,5.5 a9.2,9.2 0 0 1 0,13",
        SoundOff = "M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z M16,9 L22,15 M22,9 L16,15",
        Film = "M3,4 H21 V20 H3 Z M8,4 V20 M16,4 V20 M3,9.3 H8 M3,14.7 H8 M16,9.3 H21 M16,14.7 H21",
        Photo = "M3,5 H21 V19 H3 Z M3,16 L9,10.5 L13,14.5 L15.5,12 L21,17 M15,8.7 V8.8",
        Undo = "M3,7 V13 H9 M21,17 a9,9 0 0 0 -15,-6.7 L3,13",
        Redo = "M21,7 V13 H15 M3,17 a9,9 0 0 1 15,-6.7 L21,13";

    public static string Of(ShapeKind kind) => kind switch
    {
        ShapeKind.Rectangle => "M3,5 H21 V19 H3 Z",
        ShapeKind.Ellipse => "M2,12 a10,8 0 1 0 20,0 a10,8 0 1 0 -20,0",
        ShapeKind.Arrow => "M3,12 H21 M14,5 L21,12 L14,19",
        ShapeKind.Line => "M4,20 L20,4",
        ShapeKind.Star => "M12,2 L15.1,8.3 L22,9.3 L17,14.1 L18.2,21 L12,17.8 L5.8,21 L7,14.1 L2,9.3 L8.9,8.3 Z",
        ShapeKind.Callout => "M3,4 H21 V16 H11 L6,21 V16 H3 Z",
        ShapeKind.Text => "M4,7 V4 H20 V7 M12,4 V20 M9,20 H15",
        ShapeKind.BlockArrow => "M3,9 H12 V4 L21,12 L12,20 V15 H3 Z",
        ShapeKind.Emoji => "M2,12 a10,10 0 1 0 20,0 a10,10 0 1 0 -20,0 M8,14 a4.5,4.5 0 0 0 8,0 M9,9 V9.1 M15,9 V9.1",
        ShapeKind.Highlight => "M7,13 L16,4 L20,8 L11,17 H7 Z M3,21 H21",
        _ => "M12,3 C12,3 5,10.5 5,15 a7,7 0 0 0 14,0 C19,10.5 12,3 12,3 Z",
    };

    public static Control Picture(string icon, double size = 16)
    {
        var path = new Path
        {
            Data = Geometry.Parse(icon), StrokeThickness = 2, Width = 24, Height = 24,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        };
        // Takes the colour of the text, so it turns grey along with it
        path.Bind(Shape.StrokeProperty, path.GetObservable(TextElement.ForegroundProperty));
        return new Viewbox { Width = size, Height = size, Child = path };
    }

    /// <summary>A button with an icon in front of its text, or with only the icon when the text is not to be shown.</summary>
    public static Button Button(string icon, string text, string tip, Action action, bool showText = true)
    {
        var button = new Button
        {
            Margin = new Thickness(2), Focusable = false,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children = { Picture(icon), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, IsVisible = showText } },
            },
        };
        AutomationProperties.SetName(button, text);
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        return button;
    }
}
