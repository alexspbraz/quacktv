using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace QuackTV.App.Controls;

/// <summary>A black native child window that mpv renders into. WPF content can never be drawn on top of it.</summary>
public sealed class VideoHost : HwndHost
{
    private const int WmPaint = 0xF, WmEraseBackground = 0x14, BlackBrush = 4;
    // Disabled, so mouse messages over the video (mpv's window included) go to the WPF window underneath.
    private const int WsChild = 0x40000000, WsVisible = 0x10000000, WsClipChildren = 0x02000000, WsDisabled = 0x08000000;

    public nint WindowHandle { get; private set; }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        WindowHandle = CreateWindowEx(0, "static", "", WsChild | WsVisible | WsClipChildren | WsDisabled,
            0, 0, 0, 0, parent.Handle, 0, 0, 0);
        return new HandleRef(this, WindowHandle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
        WindowHandle = 0;
    }

    // The system "static" class has no black style (SS_BLACKRECT is theme grey), so paint it ourselves.
    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmEraseBackground)
        {
            GetClientRect(hwnd, out var client);
            FillRect(wParam, in client, GetStockObject(BlackBrush));
            handled = true;
            return 1;
        }
        if (msg != WmPaint) return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        var dc = BeginPaint(hwnd, out var paint);
        FillRect(dc, in paint.Area, GetStockObject(BlackBrush));
        EndPaint(hwnd, in paint);
        handled = true;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PaintStruct
    {
        public nint Dc;
        public int Erase;
        public Rect Area;
        public int Restore, IncUpdate;
        public fixed byte Reserved[32];
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern nint BeginPaint(nint hwnd, out PaintStruct paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(nint hwnd, in PaintStruct paint);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, in Rect area, nint brush);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string className, string name, int style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);
}
