using Avalonia;
using Atari800.NET.Emulator.Native;

namespace Atari800.NET.Emulator;

/// <summary>Mouse-capture state machine: while captured, the OS cursor is pinned to the
/// screen-image centre and its offset from that centre each frame becomes the emulated
/// mouse movement (PointerWarp path). Fallback when the OS gives no pointer warp
/// (Wayland): relative Avalonia deltas accumulated at the window level.
/// shortcut: no re-centring in delta mode, motion clamps at the window edge;
/// upgrade to raw-input portals when Avalonia exposes pointer warp everywhere.</summary>
public static class MouseCapture
{
    public static bool Captured { get; private set; }
    public static bool DeltaMode { get; private set; }

    private static PixelPoint _cursorRestorePos;
    private static PixelPoint _center; // screen-image centre, physical pixels
    private static Point _relLast;
    private static bool _relHasLast;
    private static int _relDx, _relDy;

    /// <summary>Capture on/off. `center` (screen-image centre in physical pixels) is
    /// used only when turning on — compute it on the UI thread before calling.
    /// Returns the status-bar message ("" when nothing changed).</summary>
    public static string Set(bool on, PixelPoint center = default)
    {
        if (Captured == on) return "";
        Captured = on;
        // Core-side gate: input.c drops all mouse state without IS_CAPTURE_MOUSE.
        EmulatorNetCore.SetMouseCapture(on);
        DeltaMode = false; _relHasLast = false; _relDx = _relDy = 0;
        if (on)
        {
            _center = center;
            if (PointerWarp.Available)
            {
                PointerWarp.TryGetPos(out int rx, out int ry);
                _cursorRestorePos = new PixelPoint(rx, ry);
                PointerWarp.Warp(center.X, center.Y);
            }
            else DeltaMode = true; // Wayland etc. — Avalonia relative motion instead
        }
        else
        {
            EmulatorNetCore.MouseButton(0, false);
            EmulatorNetCore.MouseButton(1, false);
            // no pointer capture in Avalonia 12 — delta mode tracks while the pointer is
            // over the window; motion clamps at the edge (see _deltaMode shortcut note)
            if (PointerWarp.Available)
                PointerWarp.Warp(_cursorRestorePos.X, _cursorRestorePos.Y);
        }
        return on
            ? DeltaMode ? "Mouse captured (relative mode) - F12 releases" : "Mouse captured - F12 releases"
            : "Mouse released";
    }

    /// <summary>Window may have moved/resized between frames — keep the centre fresh
    /// (UI thread; the loop reads it from Poll).</summary>
    public static void UpdateCenter(PixelPoint center) => _center = center;

    /// <summary>Frame-loop half of the capture trick: whatever offset the OS
    /// cursor has from the centre is the movement of this frame; re-centre after.</summary>
    public static void Poll()
    {
        if (DeltaMode)
        {
            int ddx = _relDx, ddy = _relDy;
            _relDx = _relDy = 0;
            if (ddx != 0 || ddy != 0) EmulatorNetCore.MouseMove(ddx, ddy);
            return;
        }
        if (!PointerWarp.TryGetPos(out var px, out var py)) return;
        int dx = px - _center.X;
        int dy = py - _center.Y;
        if (dx != 0 || dy != 0)
        {
            EmulatorNetCore.MouseMove(dx, dy);
            PointerWarp.Warp(_center.X, _center.Y);
        }
    }

    /// <summary>Delta mode: accumulate a window-level pointer position (relative to
    /// the screen image) into this frame's movement.</summary>
    public static void AccumulateDelta(Point pos)
    {
        if (_relHasLast) { _relDx += (int)(pos.X - _relLast.X); _relDy += (int)(pos.Y - _relLast.Y); }
        _relLast = pos; _relHasLast = true;
    }

    /// <summary>Sync both mouse-button bits to the current pressed state while
    /// captured (state-sync, not edge — press and release both land here).</summary>
    public static void SyncButtons(bool left, bool right)
    {
        EmulatorNetCore.MouseButton(0, left);
        EmulatorNetCore.MouseButton(1, right);
    }
}
