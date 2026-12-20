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

    public event Action<int,int,int>? MouseInput;
    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    protected override nint WndProc(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled)
    {
        if(msg==0x84){handled=true;return 1;} // HTCLIENT: STATIC otherwise allows hit testing through the child HWND.
        if(msg is 0x201 or 0x204 or 0x207)SetCapture(hwnd);
        if(msg is 0x202 or 0x205 or 0x208)ReleaseCapture();
        if(msg is 0x200 or 0x201 or 0x202 or 0x204 or 0x205 or 0x207 or 0x208 or 0x20a or 0x215)
        {
            int value=(int)lParam;
            MouseInput?.Invoke(msg,msg==0x20a?(short)((long)wParam>>16):(short)value,(short)(value>>16));
            handled=true;
            return 0;
        }
        return base.WndProc(hwnd,msg,wParam,lParam,ref handled);
    }
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var hwnd = CreateWindowEx(0, "STATIC", "", 0x50000100, 0, 0, 256, 256, parent.Handle, 0, 0, 0);
        if (hwnd == 0) throw new System.ComponentModel.Win32Exception();
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        try { renderer.Dispose(); }
        finally { DestroyWindow(hwnd.Handle); }
    }
}
