using System.Runtime.InteropServices;

namespace QuackTV.Core.Playback;

/// <summary>The subset of the libmpv client API (client.h) the app uses.</summary>
internal static class MpvNative
{
    private const string Lib = "libmpv-2";

    // The Windows build ships libmpv-2.dll; Linux distributions install the same API as libmpv.so.2.
    static MpvNative()
    {
        if (!OperatingSystem.IsWindows())
            NativeLibrary.SetDllImportResolver(typeof(MpvNative).Assembly, (name, assembly, search) =>
                name == Lib ? NativeLibrary.Load("libmpv.so.2", assembly, search) : 0);
    }

    public const int FormatString = 1;
    public const int EventLogMessage = 2, EventShutdown = 1, EventEndFile = 7, EventFileLoaded = 8, EventPropertyChange = 22;
    public const int EndFileEof = 0, EndFileError = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event { public int Id; public int Error; public ulong ReplyUserdata; public nint Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty { public nint Name; public int Format; public nint Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventEndFileData { public int Reason; public int Error; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventLog { public nint Prefix; public nint Level; public nint Text; public int LogLevel; }

    [DllImport(Lib)] public static extern int mpv_request_log_messages(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string minLevel);
    [DllImport(Lib)] public static extern nint mpv_get_property_string(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern void mpv_free(nint data);
    [DllImport(Lib)] public static extern nint mpv_create();
    [DllImport(Lib)] public static extern uint mpv_client_api_version();
    [DllImport(Lib)] public static extern int mpv_initialize(nint ctx);
    [DllImport(Lib)] public static extern void mpv_terminate_destroy(nint ctx);
    [DllImport(Lib)] public static extern int mpv_set_option_string(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Lib)] public static extern int mpv_set_property_string(nint ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Lib)] public static extern int mpv_command_async(nint ctx, ulong replyUserdata, nint[] args);
    [DllImport(Lib)] public static extern int mpv_observe_property(nint ctx, ulong replyUserdata, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format);
    [DllImport(Lib)] public static extern nint mpv_wait_event(nint ctx, double timeout);
    [DllImport(Lib)] public static extern void mpv_wakeup(nint ctx);
    [DllImport(Lib)] public static extern nint mpv_error_string(int error);
}
