using static KreatonVideo.Engine.Native;

namespace KreatonVideo.Engine;

public enum KeyCapture { None, Shortcuts, Everything }

[Flags]
public enum HeldKeys { None = 0, Win = 1, Ctrl = 2, Alt = 4, Shift = 8, AltGr = 16 }

/// <summary>Notes the keys that are pressed in what is being recorded. Keys that are not wanted are never kept, not even for a moment.</summary>
public sealed class KeyRecorder(KeyCapture capture, CaptureTarget target)
{
    static readonly Dictionary<int, string> Special = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x1B] = "Esc", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x23] = "End", [0x24] = "Home", [0x25] = "←", [0x26] = "↑", [0x27] = "→", [0x28] = "↓", [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete", [0x5D] = "Menu",
    };

    readonly Dictionary<int, double> _down = [];

    public KeyTrack Track { get; } = new();

    /// <summary>Called by Windows for every key, which waits for it, so it must be quick.</summary>
    internal void OnKey(int key, bool up, double time)
    {
        if (up) { _down.Remove(key); return; }
        // A key held down comes again and again. Windows can swallow the release, so after a while without it counts as a new press
        bool again = _down.TryGetValue(key, out double last) && time - last < 1.1;
        _down[key] = time;
        if (again || !IsInTarget()) return;
        if (Describe(key, Held(), capture, time) is { } press) Track.Presses.Add(press);
    }

    /// <summary>Keys for other programs are nobody's business: only those for the recorded window, or for a window on the recorded screen.</summary>
    bool IsInTarget()
    {
        nint active = GetForegroundWindow();
        if (active == 0) return false;
        if (target.IsMonitor) return MonitorFromWindow(active, 2) == target.Handle;
        GetWindowThreadProcessId(active, out uint process);
        GetWindowThreadProcessId(target.Handle, out uint wanted);
        return process == wanted;
    }

    static HeldKeys Held()
    {
        static bool Is(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        // Windows reports AltGr as the left Ctrl together with the right Alt
        if (Is(0xA5) && Is(0xA2)) return HeldKeys.AltGr | (Is(0x10) ? HeldKeys.Shift : 0);
        return (Is(0x5B) || Is(0x5C) ? HeldKeys.Win : 0) | (Is(0x11) ? HeldKeys.Ctrl : 0) | (Is(0x12) ? HeldKeys.Alt : 0) | (Is(0x10) ? HeldKeys.Shift : 0);
    }

    /// <summary>What to note for a key, or null for nothing.</summary>
    public static KeyPress? Describe(int key, HeldKeys held, KeyCapture capture, double time)
    {
        if (capture == KeyCapture.None) return null;
        bool numpad = key is >= 0x60 and <= 0x6F;
        string? name = Special.GetValueOrDefault(key) ?? (key is >= 0x70 and <= 0x87 ? $"F{key - 0x6F}" : null);
        // AltGr makes characters such as @, so it is typing. So is Alt with the number pad, which enters characters by their number
        bool shortcut = (held & (HeldKeys.Win | HeldKeys.Ctrl | HeldKeys.Alt)) != 0 && (held & HeldKeys.AltGr) == 0 && !(numpad && held == HeldKeys.Alt);
        if (name == null && !shortcut)
        {
            if (capture != KeyCapture.Everything || numpad && held == HeldKeys.Alt) return null;
            return Character(key, held) is { } typed ? new KeyPress(time, [typed], true) : null;
        }
        name ??= key == 0x20 ? "Space" : NameOf(key);
        if (name == null) return null;
        var keys = new List<string>();
        if ((held & HeldKeys.Win) != 0) keys.Add("Win");
        if ((held & HeldKeys.Ctrl) != 0) keys.Add("Ctrl");
        if ((held & HeldKeys.Alt) != 0) keys.Add("Alt");
        if ((held & HeldKeys.Shift) != 0) keys.Add("Shift");
        keys.Add(name);
        return new KeyPress(time, keys, false);
    }

    static nint Layout => GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));

    /// <summary>What is printed on the key, or null for Shift, Caps Lock, volume and the like.</summary>
    static string? NameOf(int key)
    {
        char c = (char)(MapVirtualKeyExW((uint)key, 2, Layout) & 0xFFFF);
        return c > ' ' ? char.ToUpper(c).ToString() : null;
    }

    static unsafe string? Character(int key, HeldKeys held)
    {
        byte* state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if ((held & HeldKeys.Shift) != 0) state[0x10] = 0x80;
        if ((held & HeldKeys.AltGr) != 0) state[0x11] = state[0x12] = 0x80;
        if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 1;
        char* text = stackalloc char[8];
        // 4: leaves accents that wait for their letter alone, or the user's own typing would go wrong
        int n = ToUnicodeEx((uint)key, MapVirtualKeyExW((uint)key, 0, Layout), state, text, 8, 4, Layout);
        return n > 0 && !char.IsControl(text[0]) ? new string(text, 0, n) : null;
    }
}
