using System.Collections.Concurrent;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// XAE dialogs that a running tool opened itself and is filling in (e.g. a device-selection dialog of the TwinSAFE
/// editor). While registered they are not reported as dialogs that hold the call (<see cref="XaeModalProbe"/>), so
/// the call is not answered [Blocked] while it works in its own dialog. The scope removes the entry again.
/// </summary>
internal static class OwnedXaeDialogs
{
    private static readonly ConcurrentDictionary<IntPtr, byte> Owned = new();

    public static bool Contains(IntPtr hwnd) => hwnd != IntPtr.Zero && Owned.ContainsKey(hwnd);

    public static IDisposable Own(IntPtr hwnd)
    {
        Owned[hwnd] = 0;
        return new Scope(hwnd);
    }

    private sealed class Scope(IntPtr hwnd) : IDisposable
    {
        public void Dispose() => Owned.TryRemove(hwnd, out _);
    }
}
