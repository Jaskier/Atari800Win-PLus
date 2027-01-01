using System;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using SkiaSharp;

namespace Atari800.NET.Emulator;

/// <summary>
/// Draws the emulator framebuffer through a GPU fragment shader (Skia runtime
/// effect, see avaloniaui.net/blog/avalonia-with-fragment-shaders). The frame
/// is sampled with nearest-neighbour into a letterboxed quad and the shader
/// post-processes every output pixel. Replaces the plain Image control for
/// "Scanlines" (and later HQx) scaling modes.
/// </summary>
public sealed class ScreenShader : Control
{
    /// <summary>
    /// Port of CrossVR/emulator-shaders assets/scanlines.shader (GLES2 GLSL)
    /// to SkSL. Every second output row is dimmed: a cheap CRT scanline mask.
    /// </summary>
    public const string ScanlinesSkSl = """
        uniform shader image;
        uniform float2 srcSize;
        uniform float2 dstSize;
        float4 main(float2 c)
        {
            float4 col = image.eval(c * srcSize / dstSize);
            float row = fract(c.y * 0.5);
            float k = row < 0.5 ? 1.0 : 0.55;
            return float4(col.rgb * k, 1.0);
        }
        """;

    private sealed record FramePayload(SKImage Image, int W, int H);
    private static readonly object ResizeTag = new();
    private static readonly object DisposeTag = new();

    private CompositionCustomVisual? _visual;
    private bool _active; // desired state; the visual only exists while in the tree
    private string _code = ScanlinesSkSl; // last SetEffect; sent when the visual (re)spawns

    /// <summary>Swaps the SkSL program (e.g. a user file from Shaders/). Safe while active or not.</summary>
    public void SetEffect(string sksl)
    {
        _code = sksl;
        _visual?.SendHandlerMessage(sksl);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_active) CreateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DestroyVisual();
    }

    /// <summary>Turns shader rendering on/off; safe at any lifecycle point.</summary>
    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (active) CreateVisual();
        else DestroyVisual();
    }

    /// <summary>Copies the newest BGRA frame and schedules a repaint (no-op while inactive).</summary>
    public void PushFrame(byte[] bgra, int width, int height, int stride)
    {
        if (_visual is null) return;
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        // FromPixelCopy snapshots the buffer, so the grab thread may recycle it.
        var image = SKImage.FromPixelCopy(info, bgra, stride);
        _visual.SendHandlerMessage(new FramePayload(image, width, height));
    }

    private void CreateVisual()
    {
        if (_visual != null) return;
        var compositor = ElementComposition.GetElementVisual(this)?.Compositor;
        if (compositor is null) return; // not in the tree yet; OnAttachedToVisualTree retries
        _visual = compositor.CreateCustomVisual(new ShaderHandler());
        ElementComposition.SetElementChildVisual(this, _visual);
        _visual.Size = new Vector2((float)Bounds.Width, (float)Bounds.Height);
        LayoutUpdated += OnLayoutUpdated;
        _visual.SendHandlerMessage(_code);
    }

    private void DestroyVisual()
    {
        if (_visual is null) return;
        LayoutUpdated -= OnLayoutUpdated;
        _visual.SendHandlerMessage(DisposeTag);
        ElementComposition.SetElementChildVisual(this, null);
        _visual = null;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (_visual is null) return;
        var size = new Vector2((float)Bounds.Width, (float)Bounds.Height);
        if (_visual.Size != size)
        {
            _visual.Size = size;
            _visual.SendHandlerMessage(ResizeTag);
        }
    }

    private sealed class ShaderHandler : CompositionCustomVisualHandler
    {
        private readonly object _sync = new();
        private SKRuntimeEffect? _effect;
        private SKImage? _frame;
        private int _fw, _fh;
        private bool _disposed;

        public override void OnMessage(object message)
        {
            lock (_sync)
            {
                switch (message)
                {
                    case string code when !_disposed:
                        _effect?.Dispose();
                        _effect = SKRuntimeEffect.CreateShader(code, out var error);
                        if (_effect is null)
                            Console.WriteLine($"ScreenShader compile error: {error}");
                        break;
                    case FramePayload frame when !_disposed:
                        _frame?.Dispose();
                        _frame = frame.Image;
                        _fw = frame.W;
                        _fh = frame.H;
                        Invalidate();
                        break;
                    case var o when ReferenceEquals(o, ResizeTag):
                        Invalidate();
                        break;
                    case var o when ReferenceEquals(o, DisposeTag):
                        _disposed = true;
                        _frame?.Dispose(); _frame = null;
                        _effect?.Dispose(); _effect = null;
                        break;
                }
            }
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            lock (_sync)
            {
                if (_disposed || _effect is null || _frame is null || _fw <= 0 || _fh <= 0)
                    return;

                var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (leaseFeature is null) return; // software renderer: no Skia lease

                // Letterbox the framebuffer inside the visual bounds (Stretch.Uniform).
                var rb = GetRenderBounds();
                float bw = (float)rb.Size.Width, bh = (float)rb.Size.Height;
                float scale = Math.Min(bw / _fw, bh / _fh);
                if (scale <= 0f) return;
                float dw = _fw * scale, dh = _fh * scale;

                using var paint = new SKPaint();
                using var uniforms = new SKRuntimeEffectUniforms(_effect);
                if (System.Linq.Enumerable.Contains(_effect.Uniforms, "srcSize"))
                    uniforms["srcSize"] = new[] { (float)_fw, (float)_fh };
                if (System.Linq.Enumerable.Contains(_effect.Uniforms, "dstSize"))
                    uniforms["dstSize"] = new[] { dw, dh };
                // Provide every declared child: same frame, nearest or linear by name
                // (child names containing "Linear" get bilinear taps, cf. quilez.sksl).
                using var nearest = SKShader.CreateImage(_frame, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
                using var linear = SKShader.CreateImage(_frame, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp,
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                using var children = new SKRuntimeEffectChildren(_effect);
                foreach (var child in _effect.Children)
                    children[child] = child.Contains("Linear", StringComparison.OrdinalIgnoreCase) ? linear : nearest;
                using var shader = _effect.ToShader(uniforms, children);
                paint.Shader = shader;

                using var lease = leaseFeature.Lease();
                var canvas = lease.SkCanvas;
                canvas.Save();
                canvas.Translate((bw - dw) / 2f, (bh - dh) / 2f);
                canvas.DrawRect(0, 0, dw, dh, paint);
                canvas.Restore();
            }
        }
    }
}
