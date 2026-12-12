using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using PitchTune.Core.Mpv;

namespace PitchTune.App;

/// <summary>Superficie OpenGL di Avalonia su cui libmpv disegna il video (render API: identico su Windows, X11 e Wayland).</summary>
public sealed class MpvVideoControl : OpenGlControlBase
{
    MpvRenderContext? render;
    public PlayerEngine? Engine { get; set; }

    readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Completato quando il contesto di rendering mpv esiste: prima di allora un loadfile perderebbe il video.</summary>
    public Task ContextReady => ready.Task;

    protected override void OnOpenGlInit(GlInterface gl)
    {
        if (Engine == null) return;
        try { render = new MpvRenderContext(Engine, gl.GetProcAddress); }
        catch (Exception ex) { Console.Error.WriteLine("[PitchTune] render context: " + ex); return; }
        Console.Error.WriteLine("[PitchTune] render context OK");
        ready.TrySetResult();
        render.UpdateRequested += () => Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Render);
    }

    protected override void OnOpenGlDeinit(GlInterface gl) { render?.Dispose(); render = null; }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int w = (int)(Bounds.Width * scale), h = (int)(Bounds.Height * scale);
        gl.ClearColor(0, 0, 0, 1);
        gl.Clear(0x00004000);   // GL_COLOR_BUFFER_BIT
        render?.Render(fb, w, h);
    }
}
