using System.Reflection;
using System.Runtime.InteropServices;

namespace NudgeTune.Core.Mpv;

/// <summary>Binding minimale della client API di libmpv (mpv-2.dll / libmpv.so.2).</summary>
internal static class MpvNative
{
    const string Lib = "mpv";

    static MpvNative() => NativeLibrary.SetDllImportResolver(typeof(MpvNative).Assembly, Resolve);

    static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        string[] candidates = OperatingSystem.IsWindows()
            ? new[] { "mpv-2.dll", "libmpv-2.dll" }
            : OperatingSystem.IsMacOS() ? new[] { "libmpv.2.dylib", "libmpv.dylib" } : new[] { "libmpv.so.2", "libmpv.so.1", "libmpv.so" };
        foreach (var c in candidates)
        {
            var local = Path.Combine(AppContext.BaseDirectory, c);   // cartella portabile
            if (File.Exists(local) && NativeLibrary.TryLoad(local, out var h)) return h;
            if (NativeLibrary.TryLoad(c, asm, path, out h)) return h;
        }
        return IntPtr.Zero;
    }

    [DllImport("libc", EntryPoint = "setlocale")] static extern IntPtr setlocale(int category, string locale);
    /// <summary>mpv pretende LC_NUMERIC = "C" (altrimenti rifiuta di partire con locale italiano).</summary>
    public static void EnsureCLocale() { if (!OperatingSystem.IsWindows()) { try { setlocale(1, "C"); } catch { } } }

    public enum EventId { None = 0, Shutdown = 1, EndFile = 7, FileLoaded = 8, AudioReconfig = 18 }

    [StructLayout(LayoutKind.Sequential)]
    public struct Event { public int EventId; public int Error; public ulong ReplyUserdata; public IntPtr Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct EndFile { public int Reason; public int Error; }

    [DllImport(Lib)] public static extern IntPtr mpv_create();
    [DllImport(Lib)] public static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Lib)] public static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Lib)] public static extern int mpv_set_option_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
    [DllImport(Lib)] public static extern int mpv_set_property_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
    [DllImport(Lib)] public static extern IntPtr mpv_get_property_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern void mpv_free(IntPtr data);
    [DllImport(Lib, EntryPoint = "mpv_command")] static extern int mpv_command_raw(IntPtr ctx, IntPtr[] args);

    /// <summary>mpv_command con argomenti UTF-8 (array terminato da NULL, marshalling manuale).</summary>
    public static int mpv_command(IntPtr ctx, string?[] args)
    {
        var ptrs = new IntPtr[args.Length];
        try
        {
            for (int i = 0; i < args.Length; i++) ptrs[i] = args[i] is null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(args[i]);
            return mpv_command_raw(ctx, ptrs);
        }
        finally { foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
    }
    [DllImport(Lib)] public static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);
    [DllImport(Lib)] public static extern IntPtr mpv_error_string(int error);

    // ---- render API (video su contesto OpenGL del chiamante) ----
    public const int RP_ApiType = 1, RP_OpenGLInitParams = 2, RP_OpenGLFbo = 3, RP_FlipY = 4;

    [StructLayout(LayoutKind.Sequential)] public struct RenderParam { public int Type; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] public struct OpenGLInitParams { public IntPtr GetProcAddress; public IntPtr Ctx; }
    [StructLayout(LayoutKind.Sequential)] public struct OpenGLFbo { public int Fbo; public int W; public int H; public int InternalFormat; }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr GetProcAddressFn(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void UpdateFn(IntPtr ctx);

    [DllImport(Lib)] public static extern int mpv_render_context_create(out IntPtr res, IntPtr mpv, RenderParam[] parameters);
    [DllImport(Lib)] public static extern int mpv_render_context_render(IntPtr ctx, RenderParam[] parameters);
    [DllImport(Lib)] public static extern void mpv_render_context_set_update_callback(IntPtr ctx, UpdateFn? cb, IntPtr cbCtx);
    [DllImport(Lib)] public static extern ulong mpv_render_context_update(IntPtr ctx);
    [DllImport(Lib)] public static extern void mpv_render_context_free(IntPtr ctx);
}
