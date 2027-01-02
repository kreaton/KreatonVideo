using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KreatonVideo.Engine;

namespace KreatonVideo;

/// <summary>Asks what to record. The dialog's result is the options, or null.</summary>
public sealed class RecordWindow : Window
{
    readonly ListBox _list = new() { Height = 260, Background = Look.Back };
    readonly CheckBox _system = new() { Content = "Computer sound", IsChecked = true }, _microphone = new() { Content = "Microphone" };
    readonly CheckBox _keys = new() { Content = "Keypresses" };
    readonly ComboBox _which = new() { ItemsSource = new[] { "Shortcuts and special keys", "Everything that is typed" }, SelectedIndex = 0, IsVisible = false };
    readonly ComboBox _rate = new() { ItemsSource = new[] { "30 frames a second", "60 frames a second" }, SelectedIndex = 0 };

    public static string RecordingsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "KreatonVideo");

    public RecordWindow()
    {
        Title = "Record the screen";
        Icon = App.Icon;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Panel;

        _list.ItemsSource = CaptureTarget.Monitors().Concat(CaptureTarget.Windows()).ToList();
        _list.SelectedIndex = 0;
        var start = new Button { Content = "Start recording", Background = Look.Record, Foreground = Brushes.White, IsDefault = true };
        start.Click += (_, _) =>
        {
            if (_list.SelectedItem is not CaptureTarget target) return;
            string folder = Path.Combine(RecordingsFolder, DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"));
            Close(new RecordingOptions(target, folder, _rate.SelectedIndex == 1 ? 60 : 30, _system.IsChecked == true, _microphone.IsChecked == true,
                _keys.IsChecked != true ? KeyCapture.None : _which.SelectedIndex == 1 ? KeyCapture.Everything : KeyCapture.Shortcuts));
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close(null);

        var keysNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        void ShowKeys()
        {
            _which.IsVisible = keysNote.IsVisible = _keys.IsChecked == true;
            bool all = _which.SelectedIndex == 1;
            keysNote.Foreground = all ? Look.Key : Look.Dim;
            keysNote.Text = all ? "Everything you type in what you record is saved in a readable file, passwords too."
                : "Saves keys such as Ctrl+S, Enter and F5 in what you record, but not ordinary typing.";
        }
        _keys.IsCheckedChanged += (_, _) => ShowKeys();
        _which.SelectionChanged += (_, _) => ShowKeys();

        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Choose a screen or a window", FontWeight = FontWeight.SemiBold },
                _list,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _system, _microphone, _rate } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _keys, _which } },
                keysNote,
                new TextBlock
                {
                    Text = $"The mouse is recorded separately, so its size and effects can be changed afterwards. Recordings are kept in {RecordingsFolder}.",
                    TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12,
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, start } },
            },
        };
    }
}

/// <summary>Counts down, records and offers a stop button that itself stays out of the recording.</summary>
public sealed class RecordingBar : Window
{
    [DllImport("user32")] static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    readonly TextBlock _text = new() { FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Width = 130 };
    readonly Button _stop = new() { Content = "Cancel" };
    readonly TaskCompletionSource<RecordingResult?> _result = new();
    readonly RecordingOptions _options;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    Recorder? _recorder;
    bool _cancelled, _stopping;

    public RecordingBar(RecordingOptions options)
    {
        _options = options;
        Title = "Recording";
        Icon = App.Icon;
        WindowDecorations = WindowDecorations.None;
        Topmost = true;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Look.Panel;
        _stop.Click += (_, _) => Stop();
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(14, 10),
            Children = { new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Look.Record, VerticalAlignment = VerticalAlignment.Center }, _text,
                new TextBlock { Text = "Keys are recorded", Foreground = Look.Key, VerticalAlignment = VerticalAlignment.Center, IsVisible = options.Keys != KeyCapture.None }, _stop },
        };
        PointerPressed += (_, e) => BeginMoveDrag(e);
        _timer.Tick += (_, _) => { if (_recorder != null) _text.Text = _recorder.Elapsed.ToString(@"h\:mm\:ss"); };
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is { } handle) SetWindowDisplayAffinity(handle.Handle, 0x11);
            if (Screens.Primary is { } screen)
                Position = new PixelPoint(screen.WorkingArea.Right - (int)(Bounds.Width * RenderScaling) - 24, screen.WorkingArea.Bottom - (int)(Bounds.Height * RenderScaling) - 24);
        };
        Closing += (_, e) => { if (!_result.Task.IsCompleted) { e.Cancel = true; Stop(); } };
    }

    /// <summary>Records until the user stops. Null when cancelled during the countdown.</summary>
    public async Task<RecordingResult?> Record()
    {
        Show();
        try
        {
            for (int n = 3; n > 0 && !_cancelled; n--)
            {
                _text.Text = $"Starts in {n}…";
                await Task.Delay(1000);
            }
            if (_cancelled) { _result.TrySetResult(null); return null; }
            var recorder = await Task.Run(() => new Recorder(_options));
            recorder.Ended += () => Dispatcher.UIThread.Post(Stop);
            _recorder = recorder;
            _stop.Content = "Stop";
            _timer.Start();
            return await _result.Task;
        }
        finally
        {
            _timer.Stop();
            _result.TrySetResult(null);
            Close();
        }
    }

    async void Stop()
    {
        if (_recorder == null) { _cancelled = true; return; }
        if (_stopping) return;
        _stopping = true;
        _timer.Stop();
        _stop.IsEnabled = false;
        _text.Text = "Saving…";
        try { _result.TrySetResult(await Task.Run(_recorder.Stop)); }
        catch (Exception e) { _result.TrySetException(e); }
    }
}
