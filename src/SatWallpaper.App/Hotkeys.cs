using System.Runtime.InteropServices;

namespace SatWallpaper.App;

/// <summary>Global hotkeys: Ctrl+Alt+→ next, ← previous, H keep, F favourite, B on/off, P menu.</summary>
sealed class Hotkeys : NativeWindow, IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    readonly Dictionary<int, Action> _actions = new();
    bool _registered;

    public Hotkeys() => CreateHandle(new CreateParams());

    public void Enable(Action next, Action toggle, Action menu, Action prev, Action hold, Action fav)
    {
        if (_registered) return;
        Register(1, Keys.Right, next, "Ctrl+Alt+Right");
        Register(2, Keys.B, toggle, "Ctrl+Alt+B");
        Register(3, Keys.P, menu, "Ctrl+Alt+P");
        Register(4, Keys.Left, prev, "Ctrl+Alt+Left");
        Register(5, Keys.H, hold, "Ctrl+Alt+H");
        Register(6, Keys.F, fav, "Ctrl+Alt+F");
        _registered = true;
    }

    public void Disable()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(Handle, id);
        _actions.Clear();
        _registered = false;
    }

    void Register(int id, Keys key, Action a, string name)
    {
        if (RegisterHotKey(Handle, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)key)) _actions[id] = a;
        else Log.Write("hotkey in use: " + name);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && _actions.TryGetValue(m.WParam.ToInt32(), out var a)) a();
        base.WndProc(ref m);
    }

    public void Dispose() { Disable(); DestroyHandle(); }
}
