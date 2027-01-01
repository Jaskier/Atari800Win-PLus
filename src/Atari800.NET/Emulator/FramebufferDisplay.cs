using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Atari800.NET.Emulator;

/// <summary>The Avalonia mirror of the native framebuffer: owns the WriteableBitmap
/// the screen Image displays and copies BGRA frames into it. Avalonia 12 removed
/// <c>WritePixels</c>; <c>Lock()</c> + <see cref="Marshal.Copy(byte[],int,IntPtr,int)"/>
/// is the write path. Handles a stride mismatch (Avalonia may pad rows) by copying
/// row-by-row.</summary>
public sealed class FramebufferDisplay
{
    public WriteableBitmap Bitmap { get; }
    public int Width { get; }
    public int Height { get; }
    private int Stride => EmulatorNetCore.FramebufferStride;

    /// <summary>Must be created after EmulatorNetCore.Init (reads the core geometry).</summary>
    public FramebufferDisplay()
    {
        Width = EmulatorNetCore.FramebufferWidth;
        Height = EmulatorNetCore.FramebufferHeight;
        Bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Bgra8888);
    }

    /// <summary>Copy the native framebuffer straight into the bitmap (pre-start frame).</summary>
    public void CopyFromCore()
    {
        var buf = EmulatorNetCore.CopyFramebuffer();
        if (buf != null) Blit(buf);
    }

    /// <summary>Copy one BGRA buffer into the bitmap. UI thread only.</summary>
    public void Blit(byte[] buf)
    {
        using var fb = Bitmap.Lock();
        if (Stride == fb.RowBytes)
            Marshal.Copy(buf, 0, fb.Address, fb.RowBytes * Height);
        else
            for (int y = 0; y < Height; y++)
                Marshal.Copy(buf, y * Stride, fb.Address + y * fb.RowBytes, Width * 4);
    }
}
