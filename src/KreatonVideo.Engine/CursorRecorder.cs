using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SkiaSharp;
using static KreatonVideo.Engine.Native;

namespace KreatonVideo.Engine;

/// <summary>Follows the mouse on its own thread: where it is, what it looks like and when a button is pressed.</summary>
sealed class CursorRecorder : IDisposable
{
    readonly Func<(int X, int Y)> _origin;
    readonly long _zero;
    readonly Thread _thread;
    readonly CursorTrack _track = new();
    readonly Dictionary<nint, int> _handles = [];
    readonly Dictionary<string, int> _hashes = [];
    volatile bool _stop;
    HookProc? _proc;    // kept here, or it would be collected while Windows still calls it
    nint _hook, _keyHook;
    HookProc? _keyProc;
    readonly KeyRecorder? _keys;
    (int X, int Y) _lastOrigin;

    /// <param name="origin">The top left corner of what is recorded, in screen pixels.</param>
    /// <param name="zero">The Stopwatch time at which the recording began.</param>
    /// <param name="keys">Is told of every key, when keypresses are recorded too.</param>
    public CursorRecorder(Func<(int X, int Y)> origin, long zero, KeyRecorder? keys = null)
    {
        (_origin, _zero, _keys) = (origin, zero, keys);
        _lastOrigin = origin();
        _thread = new Thread(Run) { IsBackground = true, Name = "Mouse recorder", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    double Now => (Stopwatch.GetTimestamp() - _zero) / (double)Stopwatch.Frequency;

    void Run()
    {
        SetThreadDpiAwarenessContext(-4);       // per monitor v2: real pixels
        timeBeginPeriod(1);
        _proc = OnMouse;
        _hook = SetWindowsHookExW(14, _proc, GetModuleHandleW(null), 0);
        if (_keys != null)
        {
            _keyProc = OnKey;
            _keyHook = SetWindowsHookExW(13, _keyProc, GetModuleHandleW(null), 0);
        }
        try
        {
            while (!_stop)
            {
                while (PeekMessageW(out _, 0, 0, 0, 1) != 0) { }
                Sample();
                MsgWaitForMultipleObjectsEx(0, 0, 8, 0x04FF, 4);
            }
        }
        finally
        {
            if (_hook != 0) UnhookWindowsHookEx(_hook);
            if (_keyHook != 0) UnhookWindowsHookEx(_keyHook);
            timeEndPeriod(1);
        }
    }

    // Windows waits for this, so it does no more than note the click
    nint OnMouse(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            int button = (int)w switch { 0x201 => 1, 0x204 => 2, 0x207 => 3, _ => 0 };
            if (button != 0)
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(l);
                _track.Clicks.Add(new CursorClick(Now, data.Point.X - _lastOrigin.X, data.Point.Y - _lastOrigin.Y, button));
            }
        }
        return CallNextHookEx(_hook, code, w, l);
    }

    nint OnKey(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
            _keys!.OnKey(data.Key, (data.Flags & 0x80) != 0, Now);
        }
        return CallNextHookEx(_keyHook, code, w, l);
    }

    void Sample()
    {
        var info = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        if (GetCursorInfo(ref info) == 0) return;
        double now = Now;
        _lastOrigin = _origin();
        int shape = (info.Flags & 1) != 0 && info.Cursor != 0 ? ShapeOf(info.Cursor) : -1;
        float x = info.Position.X - _lastOrigin.X, y = info.Position.Y - _lastOrigin.Y;
        if (_track.Samples.Count > 0 && _track.Samples[^1] is var last && last.X == x && last.Y == y && last.Shape == shape) return;
        _track.Samples.Add(new CursorSample(now, x, y, shape));
    }

    int ShapeOf(nint cursor)
    {
        if (_handles.TryGetValue(cursor, out int known)) return known;
        int index = -1;
        nint copy = CopyIcon(cursor);
        if (copy != 0)
        {
            try
            {
                if (Capture(copy) is { } shape)
                {
                    // Some programs make a new cursor each time, which looks the same
                    string hash = Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(shape.Png))) + shape.HotX + "," + shape.HotY;
                    if (!_hashes.TryGetValue(hash, out index))
                    {
                        index = _track.Shapes.Count;
                        _track.Shapes.Add(shape);
                        _hashes[hash] = index;
                    }
                }
            }
            finally { DestroyIcon(copy); }
        }
        return _handles[cursor] = index;
    }

    /// <summary>Draws the cursor on black and on white. The difference tells how see-through each pixel is, for every kind of cursor.</summary>
    static unsafe CursorShape? Capture(nint icon)
    {
        if (GetIconInfo(icon, out var info) == 0) return null;
        int w, h;
        try
        {
            if (GetObjectW(info.Color != 0 ? info.Color : info.Mask, Marshal.SizeOf<BITMAP>(), out var bitmap) == 0) return null;
            w = bitmap.Width;
            h = info.Color != 0 ? bitmap.Height : bitmap.Height / 2;     // black and white cursors keep two masks in one picture
        }
        finally
        {
            if (info.Color != 0) DeleteObject(info.Color);
            if (info.Mask != 0) DeleteObject(info.Mask);
        }
        if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;

        var header = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
        nint dc = CreateCompatibleDC(0);
        nint dib = CreateDIBSection(dc, header, 0, out nint bits, 0, 0);
        nint before = SelectObject(dc, dib);
        try
        {
            var pixels = new Span<uint>((void*)bits, w * h);
            uint[] Draw(uint background)
            {
                var p = new Span<uint>((void*)bits, w * h);
                p.Fill(background);
                DrawIconEx(dc, 0, 0, icon, w, h, 0, 0, 3);
                GdiFlush();
                return p.ToArray();
            }
            uint[] onBlack = Draw(0), onWhite = Draw(0xFFFFFF);

            using var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul));
            var inverted = new bool[w * h];
            for (int i = 0; i < w * h; i++)
            {
                int Channel(uint c, int shift) => (int)(c >> shift & 255);
                int g0 = Channel(onBlack[i], 8), g1 = Channel(onWhite[i], 8);
                if (g0 > g1 + 128)
                {
                    // It inverts what is below it, like the text cursor. Black with a white rim shows on anything.
                    inverted[i] = true;
                    result.SetPixel(i % w, i / w, SKColors.Black);
                    continue;
                }
                int alpha = Math.Clamp(255 - (g1 - g0), 0, 255);
                byte Full(int shift) => alpha == 0 ? (byte)0 : (byte)Math.Min(255, Channel(onBlack[i], shift) * 255 / alpha);
                result.SetPixel(i % w, i / w, new SKColor(Full(16), Full(8), Full(0), (byte)alpha));
            }
            for (int i = 0; i < w * h; i++)
            {
                if (inverted[i] || result.GetPixel(i % w, i / w).Alpha != 0) continue;
                bool rim = false;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = i % w + dx, y = i / w + dy;
                        rim |= x >= 0 && y >= 0 && x < w && y < h && inverted[y * w + x];
                    }
                if (rim) result.SetPixel(i % w, i / w, SKColors.White);
            }
            using var data = result.Encode(SKEncodedImageFormat.Png, 100);
            return new CursorShape(Convert.ToBase64String(data.ToArray()), info.HotX, info.HotY);
        }
        finally
        {
            SelectObject(dc, before);
            DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    public CursorTrack Finish()
    {
        _stop = true;
        _thread.Join();
        return _track;
    }

    public void Dispose() => Finish();
}
