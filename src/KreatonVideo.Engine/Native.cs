using System.Runtime.InteropServices;
using System.Text;

namespace KreatonVideo.Engine;

static unsafe partial class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public int Size, Flags; public nint Cursor; public POINT Position; }
    [StructLayout(LayoutKind.Sequential)] public struct ICONINFO { public int IsIcon, HotX, HotY; public nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public POINT Point; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT Point; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public int Key, Scan, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX { public int Size; public RECT Monitor, Work; public uint Flags; public fixed char Device[32]; }

    public delegate nint HookProc(int code, nint w, nint l);
    public delegate bool EnumWindowsProc(nint hwnd, nint l);
    public delegate bool EnumMonitorsProc(nint monitor, nint dc, RECT* rect, nint l);

    [DllImport("user32")] public static extern int GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32")] public static extern nint CopyIcon(nint icon);
    [DllImport("user32")] public static extern int DestroyIcon(nint icon);
    [DllImport("user32")] public static extern int GetIconInfo(nint icon, out ICONINFO info);
    [DllImport("user32")] public static extern int DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, int step, nint brush, int flags);
    [DllImport("gdi32")] public static extern int GetObjectW(nint obj, int size, out BITMAP bitmap);
    [DllImport("gdi32")] public static extern int DeleteObject(nint obj);
    [DllImport("gdi32")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] public static extern int DeleteDC(nint dc);
    [DllImport("gdi32")] public static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] public static extern int GdiFlush();
    [DllImport("gdi32")] public static extern nint CreateDIBSection(nint dc, in BITMAPINFOHEADER info, int usage, out nint bits, nint section, int offset);

    [DllImport("user32", SetLastError = true)] public static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32")] public static extern int UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] public static extern short GetKeyState(int key);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32")] public static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32")] public static extern uint MapVirtualKeyExW(uint code, uint kind, nint layout);
    [DllImport("user32")] public static extern int ToUnicodeEx(uint key, uint scan, byte* state, char* text, int size, uint flags, nint layout);
    [DllImport("user32")] public static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);
    [DllImport("user32")] public static extern int PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32")] public static extern uint MsgWaitForMultipleObjectsEx(uint count, nint handles, uint ms, uint mask, uint flags);
    [DllImport("user32")] public static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("winmm")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm")] public static extern uint timeEndPeriod(uint ms);

    [DllImport("user32")] public static extern bool EnumWindows(EnumWindowsProc proc, nint l);
    [DllImport("user32")] public static extern bool EnumDisplayMonitors(nint dc, nint clip, EnumMonitorsProc proc, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFOEX info);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("d3d11")] public static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
}
