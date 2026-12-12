using System.Runtime.InteropServices;
using static PitchTune.Core.Mpv.MpvNative;

namespace PitchTune.Core.Mpv;

/// <summary>
/// Render API di libmpv su OpenGL: mpv disegna il fotogramma nel framebuffer fornito dalla GUI (Avalonia).
/// Il motore va creato con l'opzione <c>vo=libmpv</c>. Va creato/usato/liberato con il contesto GL corrente.
/// </summary>
public sealed class MpvRenderContext : IDisposable
{
    IntPtr rc;
    readonly GetProcAddressFn getProc;   // tenuti vivi: li usa codice nativo
    readonly UpdateFn updateCb;
    readonly IntPtr apiType;

    /// <summary>Segnala (da un thread di mpv) che c'è un nuovo fotogramma da disegnare.</summary>
    public event Action? UpdateRequested;

    public MpvRenderContext(PlayerEngine engine, Func<string, IntPtr> getProcAddress)
    {
        getProc = (_, name) => getProcAddress(name);
        updateCb = _ => UpdateRequested?.Invoke();
        apiType = Marshal.StringToCoTaskMemUTF8("opengl");
        var init = new OpenGLInitParams { GetProcAddress = Marshal.GetFunctionPointerForDelegate(getProc), Ctx = IntPtr.Zero };
        var pInit = Marshal.AllocHGlobal(Marshal.SizeOf<OpenGLInitParams>());
        try
        {
            Marshal.StructureToPtr(init, pInit, false);
            var prm = new[]
            {
                new RenderParam { Type = RP_ApiType, Data = apiType },
                new RenderParam { Type = RP_OpenGLInitParams, Data = pInit },
                new RenderParam()
            };
            int rcode = mpv_render_context_create(out rc, engine.Handle, prm);
            if (rcode < 0) throw new MpvException("mpv_render_context_create", rcode);
        }
        finally { Marshal.FreeHGlobal(pInit); }
        mpv_render_context_set_update_callback(rc, updateCb, IntPtr.Zero);
    }

    /// <summary>Disegna il fotogramma corrente nel framebuffer <paramref name="fbo"/> (dimensioni in pixel fisici).</summary>
    public void Render(int fbo, int width, int height)
    {
        if (rc == IntPtr.Zero || width <= 0 || height <= 0) return;
        var f = new OpenGLFbo { Fbo = fbo, W = width, H = height, InternalFormat = 0 };
        var pF = Marshal.AllocHGlobal(Marshal.SizeOf<OpenGLFbo>());
        var pFlip = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.StructureToPtr(f, pF, false);
            Marshal.WriteInt32(pFlip, 1);   // il framebuffer di Avalonia ha origine in basso a sinistra
            mpv_render_context_render(rc, new[]
            {
                new RenderParam { Type = RP_OpenGLFbo, Data = pF },
                new RenderParam { Type = RP_FlipY, Data = pFlip },
                new RenderParam()
            });
        }
        finally { Marshal.FreeHGlobal(pF); Marshal.FreeHGlobal(pFlip); }
    }

    public void Dispose()
    {
        if (rc == IntPtr.Zero) return;
        mpv_render_context_set_update_callback(rc, null, IntPtr.Zero);
        mpv_render_context_free(rc); rc = IntPtr.Zero;
        Marshal.FreeCoTaskMem(apiType);
    }
}
