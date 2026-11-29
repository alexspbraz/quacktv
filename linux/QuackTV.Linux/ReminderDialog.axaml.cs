using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;

namespace QuackTV.Linux;

public sealed partial class ReminderDialog : Window
{
    public ReminderDialog() : this("", () => { }) { }

    public ReminderDialog(string message, Action watch)
    {
        InitializeComponent();
        Message.Text = message;
        WatchButton.Click += (_, _) =>
        {
            Close();
            watch();
        };
        DismissButton.Click += (_, _) => Close();
        Opened += (_, _) => DismissButton.Focus(NavigationMethod.Tab);
    }

    /// <summary>
    /// Asks the window manager to mark the window in the task bar until it is brought to the front. Avalonia has no call
    /// for it, so the standard X11 request is sent directly.
    /// </summary>
    public static void DemandAttention(Window window)
    {
        if (window.TryGetPlatformHandle() is not { HandleDescriptor: "XID", Handle: var id }) return;
        var display = XOpenDisplay(0);
        if (display == 0) return;
        var message = new ClientMessage
        {
            Type = 33, Window = id, MessageType = XInternAtom(display, "_NET_WM_STATE", false), Format = 32,
            Action = 1 /* add */, State = XInternAtom(display, "_NET_WM_STATE_DEMANDS_ATTENTION", false), Source = 1 /* an application */,
        };
        XSendEvent(display, XDefaultRootWindow(display), false, 1 << 19 | 1 << 20, ref message);
        XFlush(display);
        XCloseDisplay(display);
    }

    // XClientMessageEvent, padded to the size of an XEvent, which XSendEvent reads.
    [StructLayout(LayoutKind.Sequential, Size = 192)]
    private struct ClientMessage
    {
        public int Type;
        public nint Serial;
        public int SendEvent;
        public nint Display, Window, MessageType;
        public int Format;
        public nint Action, State, Second, Source, Unused;
    }

    private const string X11 = "libX11.so.6";
    [DllImport(X11)] private static extern nint XOpenDisplay(nint name);
    [DllImport(X11)] private static extern nint XDefaultRootWindow(nint display);
    [DllImport(X11)] private static extern nint XInternAtom(nint display, string name, bool onlyIfExists);
    [DllImport(X11)] private static extern int XSendEvent(nint display, nint window, bool propagate, nint mask, ref ClientMessage message);
    [DllImport(X11)] private static extern int XFlush(nint display);
    [DllImport(X11)] private static extern int XCloseDisplay(nint display);
}
