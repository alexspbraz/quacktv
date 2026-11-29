using Avalonia.Controls;
using Avalonia.Platform;

namespace QuackTV.Linux;

/// <summary>An X11 child window for the player to draw into. Avalonia cannot draw over it.</summary>
public sealed class VideoHost : NativeControlHost
{
    private nint _window;

    /// <summary>The X11 window id. Without one the player would open a window of its own, so this refuses instead.</summary>
    public nint Window => _window != 0 ? _window : throw new InvalidOperationException("no X11 window for the video");

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = base.CreateNativeControlCore(parent);
        if (handle.HandleDescriptor == "XID") _window = handle.Handle;
        return handle;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _window = 0;
        base.DestroyNativeControlCore(control);
    }
}
