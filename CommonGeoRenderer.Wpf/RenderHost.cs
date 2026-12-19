using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace CommonGeoRenderer.Wpf;

public sealed class RenderHost(IGeoMapRenderer renderer) : HwndHost
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int ex, string cls, string title, int style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint handle);

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var hwnd = CreateWindowEx(0, "STATIC", "", 0x50000000, 0, 0, 256, 256, parent.Handle, 0, 0, 0);
        if (hwnd == 0) throw new System.ComponentModel.Win32Exception();
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        try { renderer.Dispose(); }
        finally { DestroyWindow(hwnd.Handle); }
    }
}
