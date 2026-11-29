using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace QuackTV.App.Views;

public partial class ReminderDialog : Window
{
    private readonly Action _watch;

    public ReminderDialog(string message, Action watch)
    {
        InitializeComponent();
        _watch = watch;
        Message.Text = message;
        Loaded += (_, _) => Keyboard.Focus(DismissButton);
    }

    private void OnWatch(object sender, RoutedEventArgs e)
    {
        Close();
        _watch();
    }

    // IsCancel alone only closes a modal window.
    private void OnDismiss(object sender, RoutedEventArgs e) => Close();

    /// <summary>Flashes the taskbar button until the window is brought to the front.</summary>
    public static void Flash(Window window)
    {
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = new WindowInteropHelper(window).Handle,
            Flags = 0x2 /* taskbar button */ | 0xC /* until in front */, Count = uint.MaxValue,
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);
}
