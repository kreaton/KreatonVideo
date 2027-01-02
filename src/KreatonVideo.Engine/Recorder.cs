using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using static KreatonVideo.Engine.Native;

namespace KreatonVideo.Engine;

/// <summary>A screen or a window that can be recorded.</summary>
public sealed record CaptureTarget(string Name, nint Handle, bool IsMonitor, int X, int Y, int Width, int Height)
{
    public override string ToString() => IsMonitor ? $"{Name}  ({Width} × {Height})" : Name;

    public static unsafe List<CaptureTarget> Monitors()
    {
        var list = new List<CaptureTarget>();
        nint dpi = SetThreadDpiAwarenessContext(-4);
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MONITORINFOEX { Size = sizeof(MONITORINFOEX) };
            if (GetMonitorInfoW(monitor, ref info))
            {
                var r = info.Monitor;
                bool primary = (info.Flags & 1) != 0;
                list.Add(new($"Screen {list.Count + 1}{(primary ? " (main)" : "")}", monitor, true, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            }
            return true;
        }, 0);
        SetThreadDpiAwarenessContext(dpi);
        return list;
    }

    /// <summary>The open windows of other programs.</summary>
    public static List<CaptureTarget> Windows()
    {
        var list = new List<CaptureTarget>();
        nint dpi = SetThreadDpiAwarenessContext(-4);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint process);
            if (process == Environment.ProcessId) return true;
            DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4);        // hidden store apps count as visible otherwise
            var text = new StringBuilder(256);
            if (cloaked != 0 || GetWindowTextW(hwnd, text, 256) == 0) return true;
            var r = FrameOf(hwnd);
            if (r.Right - r.Left < 100 || r.Bottom - r.Top < 60) return true;
            list.Add(new(text.ToString(), hwnd, false, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            return true;
        }, 0);
        SetThreadDpiAwarenessContext(dpi);
        return list;
    }

    internal static RECT FrameOf(nint hwnd)
    {
        DwmGetWindowAttribute(hwnd, 9, out RECT r, Marshal.SizeOf<RECT>());
        return r;
    }
}

public sealed record RecordingOptions(CaptureTarget Target, string Folder, int Fps = 30, bool SystemSound = true, bool Microphone = false, KeyCapture Keys = KeyCapture.None);

public sealed record RecordingResult(string Folder, string Video, string Cursor, List<(string Name, string Path)> Sounds, double Duration, int Width, int Height, int Frames)
{
    /// <summary>The file with keypresses, when any were recorded.</summary>
    public string? Keys { get; init; }
    /// <summary>What went wrong with a part of the recording, when the rest could be saved.</summary>
    public List<string> Problems { get; } = [];
}

/// <summary>Records a screen or window without the mouse in the picture. The mouse and the sounds go to files of their own.</summary>
public sealed class Recorder
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint window, in Guid iid);
        nint CreateForMonitor(nint monitor, in Guid iid);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDirect3DDxgiInterfaceAccess
    {
        nint GetInterface(in Guid iid);
    }

    static readonly Guid ItemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    readonly RecordingOptions _options;
    readonly Lock _lock = new();
    readonly long _zero;
    readonly int _width, _height;
    readonly byte[] _picture;
    readonly Mp4Writer _writer;
    readonly string _video, _cursorFile;
    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _context;
    readonly IDirect3DDevice _winrtDevice;
    readonly Direct3D11CaptureFramePool _pool;
    readonly GraphicsCaptureSession _session;
    readonly GraphicsCaptureItem _item;
    readonly CursorRecorder _cursor;
    readonly KeyRecorder? _keys;
    readonly List<SoundRecorder> _sounds = [];
    readonly List<string> _problems = [];
    readonly Timer _repeat;
    ID3D11Texture2D? _staging;
    Windows.Graphics.SizeInt32 _poolSize;
    int _pictures, _slot;
    bool _stopped;

    /// <summary>Raised on another thread when the recorded window is closed or recording breaks down.</summary>
    public event Action? Ended;
    public TimeSpan Elapsed => Stopwatch.GetElapsedTime(_zero);

    public Recorder(RecordingOptions options)
    {
        _options = options;
        Directory.CreateDirectory(options.Folder);
        _video = Path.Combine(options.Folder, "screen.mp4");
        _cursorFile = Path.Combine(options.Folder, "mouse.json");

        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, null!, out _device!, out _context!).CheckError();
        using (var threads = _device.QueryInterface<ID3D11Multithread>()) threads.SetMultithreadProtected(true);
        using (var dxgi = _device.QueryInterface<IDXGIDevice>())
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out nint device));
            _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(device);
            Marshal.Release(device);
        }

        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        nint item = options.Target.IsMonitor ? interop.CreateForMonitor(options.Target.Handle, ItemId) : interop.CreateForWindow(options.Target.Handle, ItemId);
        _item = GraphicsCaptureItem.FromAbi(item);
        Marshal.Release(item);

        _poolSize = _item.Size;
        (_width, _height) = (Math.Max(2, _poolSize.Width & ~1), Math.Max(2, _poolSize.Height & ~1));
        _picture = new byte[_width * _height * 4];
        int bitrate = (int)Math.Clamp((long)_width * _height * options.Fps * 16 / 100, 4_000_000, 60_000_000);
        _writer = new Mp4Writer(_video, _width, _height, options.Fps, bitrate, false);

        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, _poolSize);
        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = false;
#pragma warning disable CA1416 // asked for at run time
        // Leaves out the yellow frame around what is recorded, where Windows allows it
        if (global::Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
            try { _session.IsBorderRequired = false; } catch (Exception) { /* not permitted: the frame stays */ }
#pragma warning restore CA1416

        _pool.FrameArrived += OnFrame;
        _item.Closed += (_, _) => Ended?.Invoke();

        // Pictures, mouse and sound all count from here, on the same clock
        _zero = Stopwatch.GetTimestamp();
        if (options.Keys != KeyCapture.None) _keys = new KeyRecorder(options.Keys, options.Target);
        _cursor = new CursorRecorder(Origin, _zero, _keys);
        if (options.SystemSound) AddSound("System sound", "system.wav", b => b.WithLoopbackCapture());
        if (options.Microphone) AddSound("Microphone", "microphone.wav", b => b);
        _session.StartCapture();
        _repeat = new Timer(_ => Repeat(), null, 250, 250);
    }

    void AddSound(string name, string file, Func<WasapiRecorderBuilder, WasapiRecorderBuilder> source)
    {
        try { _sounds.Add(new SoundRecorder(name, Path.Combine(_options.Folder, file), source(new WasapiRecorderBuilder()).Build(), _zero)); }
        catch (Exception e) { _problems.Add($"{name} was not recorded: {e.Message}"); }
    }

    (int X, int Y) Origin()
    {
        if (_options.Target.IsMonitor) return (_options.Target.X, _options.Target.Y);
        var r = CaptureTarget.FrameOf(_options.Target.Handle);
        return (r.Left, r.Top);
    }

    unsafe void OnFrame(Direct3D11CaptureFramePool pool, object args)
    {
        lock (_lock)
        {
            if (_stopped) return;
            try
            {
                using var frame = pool.TryGetNextFrame();
                if (frame == null) return;
                // When Windows put the picture together, on the clock that Stopwatch uses too
                double time = frame.SystemRelativeTime.TotalSeconds - _zero / (double)Stopwatch.Frequency;
                // Until now the previous picture was on the screen
                if (_pictures > 0) FillTo((int)Math.Round(time * _options.Fps));

                nint texturePointer = frame.Surface.As<IDirect3DDxgiInterfaceAccess>().GetInterface(typeof(ID3D11Texture2D).GUID);
                using var texture = new ID3D11Texture2D(texturePointer);
                var d = texture.Description;
                if (_staging == null || _staging.Description.Width != d.Width || _staging.Description.Height != d.Height)
                {
                    _staging?.Dispose();
                    _staging = _device.CreateTexture2D(new Texture2DDescription
                    {
                        Width = d.Width, Height = d.Height, MipLevels = 1, ArraySize = 1, Format = d.Format,
                        SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
                    });
                }
                _context.CopyResource(_staging, texture);
                var map = _context.Map(_staging, 0, MapMode.Read);
                try
                {
                    var size = frame.ContentSize;
                    int w = Math.Min(_width, Math.Min(size.Width, (int)d.Width)), h = Math.Min(_height, Math.Min(size.Height, (int)d.Height));
                    if (w < _width || h < _height) Array.Clear(_picture);       // a window made smaller leaves black around it
                    for (int y = 0; y < h; y++)
                        new ReadOnlySpan<byte>((byte*)map.DataPointer + y * (long)map.RowPitch, w * 4).CopyTo(_picture.AsSpan(y * _width * 4));
                    if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
                    {
                        _poolSize = size;
                        if (size.Width > 0 && size.Height > 0) pool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
                    }
                }
                finally { _context.Unmap(_staging, 0); }
                _pictures++;
            }
            catch (Exception e) { Fail(e); }
        }
    }

    /// <summary>Writes the current picture for every moment before a slot. The file has a steady rate: left to itself, the encoder
    /// fills gaps with the picture that comes after them, which shows changes too early.</summary>
    unsafe void FillTo(int slot)
    {
        fixed (byte* p = _picture)
            for (; _slot < slot; _slot++) _writer.WriteVideo((nint)p, _width * 4, (double)_slot / _options.Fps, 1.0 / _options.Fps);
    }

    /// <summary>Windows sends no pictures while nothing changes, so the last one is written on until a new one comes.</summary>
    void Repeat()
    {
        lock (_lock)
        {
            // Stays a little behind, as a picture for a moment just past can still be on its way
            if (_stopped || _pictures == 0) return;
            try { FillTo((int)((Elapsed.TotalSeconds - 0.15) * _options.Fps)); }
            catch (Exception e) { Fail(e); }
        }
    }

    void Fail(Exception e)
    {
        if (_problems.Count == 0) _problems.Add("The recording stopped early: " + e.Message);
        ThreadPool.QueueUserWorkItem(_ => Ended?.Invoke());
    }

    /// <summary>Ends the recording and saves everything. To be called once.</summary>
    public RecordingResult Stop()
    {
        double duration;
        _session.Dispose();
        _pool.Dispose();
        lock (_lock)
        {
            duration = Elapsed.TotalSeconds;
            if (_pictures > 0) try { FillTo(Math.Max(1, (int)(duration * _options.Fps))); } catch (Exception e) { Fail(e); }
            _stopped = true;
        }
        _repeat.Dispose();
        foreach (var s in _sounds) s.Stop();
        _cursor.Finish().Save(_cursorFile);
        string? keys = _keys?.Track.Presses.Count > 0 ? Path.Combine(_options.Folder, "keys.json") : null;
        if (keys != null) _keys!.Track.Save(keys);
        try
        {
            if (_pictures == 0) throw new InvalidOperationException("Windows delivered no pictures of what was to be recorded.");
            _writer.Finish();
        }
        finally
        {
            _writer.Dispose(); _staging?.Dispose(); _context.Dispose(); _device.Dispose();
        }
        var result = new RecordingResult(_options.Folder, _video, _cursorFile,
            _sounds.Where(s => s.HasSound).Select(s => (s.Name, s.File)).ToList(), duration, _width, _height, _slot) { Keys = keys };
        result.Problems.AddRange(_problems);
        return result;
    }

    /// <summary>Records one sound source to a WAV file that starts when the recording starts.</summary>
    sealed class SoundRecorder
    {
        readonly WasapiRecorder _input;
        readonly WaveFileWriter _writer;
        readonly long _zero;
        readonly Lock _lock = new();
        readonly ManualResetEventSlim _done = new();
        bool _stopping;

        public string Name { get; }
        public string File { get; }
        public bool HasSound { get; private set; }

        public SoundRecorder(string name, string file, WasapiRecorder input, long zero)
        {
            (Name, File, _input, _zero) = (name, file, input, zero);
            _writer = new WaveFileWriter(file, input.WaveFormat);
            input.DataAvailable += OnData;
            input.RecordingStopped += (_, _) => _done.Set();
            try { input.StartRecording(); }
            catch { _writer.Dispose(); input.Dispose(); throw; }
        }

        void OnData(ReadOnlySpan<byte> sound, AudioClientBufferFlags flags, long devicePosition, long clock)
        {
            lock (_lock)
            {
                if (_stopping || sound.IsEmpty) return;
                // When the sound was heard, on the clock that Stopwatch uses too. Packets come late and several at once, so their arrival says little
                double time = clock > 0 && (flags & AudioClientBufferFlags.TimestampError) == 0
                    ? clock / 1e7 - _zero / (double)Stopwatch.Frequency
                    : Stopwatch.GetElapsedTime(_zero).TotalSeconds - (double)sound.Length / _input.WaveFormat.AverageBytesPerSecond;
                // System sound sends nothing during silence, so the gap is filled in to keep the rest in time
                FillTo(time, HasSound ? 0.04 : 0);
                if ((flags & AudioClientBufferFlags.Silent) != 0) _writer.Write(new byte[sound.Length], 0, sound.Length);
                else _writer.Write(sound);
                HasSound = true;
            }
        }

        void FillTo(double time, double tolerance)
        {
            var f = _input.WaveFormat;
            double missing = time - (double)_writer.Length / f.AverageBytesPerSecond;
            if (missing <= tolerance) return;
            long bytes = (long)(missing * f.SampleRate) * f.BlockAlign;
            var silence = new byte[f.BlockAlign * 4096];
            for (; bytes > 0; bytes -= silence.Length) _writer.Write(silence, 0, (int)Math.Min(bytes, silence.Length));
        }

        public void Stop()
        {
            lock (_lock)
            {
                FillTo(Stopwatch.GetElapsedTime(_zero).TotalSeconds, 0.08);
                _stopping = true;
            }
            _input.StopRecording();
            _done.Wait(2000);
            _input.Dispose();
            _writer.Dispose();
        }
    }
}
