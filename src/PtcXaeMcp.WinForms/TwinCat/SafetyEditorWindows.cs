using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PtcXaeMcp.WinForms.TwinCat;

/// <summary>
/// Win32 access to the TwinSAFE editor's WinForms pages and dialogs inside the XAE process, without foreground,
/// mouse or keyboard: controls are found by their WinForms name (the registered <c>WM_GETCONTROLNAME</c> message,
/// the name the editor's designer gave them, which does not change with the XAE language), read with
/// <c>WM_GETTEXT</c>, and pressed with a posted <c>BM_CLICK</c>. The editor's tree views are plain
/// <c>SysTreeView32</c> controls that UI Automation does not open up; their items are read with
/// <c>TVM_GETITEMW</c> through a buffer in the XAE process and selected with <c>TVM_SELECTITEM</c>, which raises
/// the same selection event as a click. Read-only except for <see cref="PostClick"/>, <see cref="SelectComboIndex"/>
/// and <see cref="SelectTreeItem"/>.
/// </summary>
internal static class SafetyEditorWindows
{
    private const uint WM_GETTEXT = 0x000D;
    private const uint WM_GETTEXTLENGTH = 0x000E;
    private const uint WM_COMMAND = 0x0111;
    private const uint BM_CLICK = 0x00F5;
    private const uint CB_GETCOUNT = 0x0146;
    private const uint CB_GETCURSEL = 0x0147;
    private const uint CB_GETLBTEXT = 0x0148;
    private const uint CB_GETLBTEXTLEN = 0x0149;
    private const uint CB_SETCURSEL = 0x014E;
    private const int CBN_SELCHANGE = 1;
    private const uint TVM_GETNEXTITEM = 0x110A;
    private const uint TVM_SELECTITEM = 0x110B;
    private const uint TVM_GETITEMW = 0x113E;
    private const int TVGN_ROOT = 0, TVGN_NEXT = 1, TVGN_CHILD = 4, TVGN_CARET = 9;
    private const uint TVIF_TEXT = 0x0001;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint PROCESS_VM_OPERATION = 0x0008, PROCESS_VM_READ = 0x0010, PROCESS_VM_WRITE = 0x0020, PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint MEM_COMMIT = 0x1000, MEM_RESERVE = 0x2000, MEM_RELEASE = 0x8000, PAGE_READWRITE = 0x04;
    private const int TextChars = 520;
    private static readonly uint ControlNameMessage = RegisterWindowMessage("WM_GETCONTROLNAME");

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr wp, IntPtr lp, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr SendMessageTimeoutText(IntPtr h, uint msg, IntPtr wp, StringBuilder lp, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr h, EnumProc proc, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFreeEx(IntPtr p, IntPtr a, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, UIntPtr size, out UIntPtr read);
    [DllImport("kernel32.dll")] private static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, UIntPtr size, out UIntPtr written);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    /// <summary>A visible top-level window of the XAE process.</summary>
    internal sealed record TopWindow(IntPtr Handle, string Title, string ClassName);

    public static uint ProcessOf(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out uint pid); return pid; }

    public static bool Exists(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd);

    public static bool IsEnabled(IntPtr hwnd) => IsWindowEnabled(hwnd);

    public static string ClassOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Visible top-level windows of process <paramref name="pid"/>.</summary>
    public static IReadOnlyList<TopWindow> TopWindows(uint pid)
    {
        var list = new List<TopWindow>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && ProcessOf(h) == pid) list.Add(new TopWindow(h, Text(h), ClassOf(h)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Text of a window or control (<c>WM_GETTEXT</c>, marshalled by the system across processes).</summary>
    public static string Text(IntPtr hwnd)
    {
        SendMessageTimeout(hwnd, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out IntPtr len);
        var sb = new StringBuilder(Math.Max(16, (int)len + 2));
        SendMessageTimeoutText(hwnd, WM_GETTEXT, (IntPtr)sb.Capacity, sb, SMTO_ABORTIFHUNG, 2000, out _);
        return sb.ToString();
    }

    /// <summary>Texts of all child controls of <paramref name="dialog"/> (static texts, buttons).</summary>
    public static IReadOnlyList<string> ChildTexts(IntPtr dialog)
    {
        var texts = new List<string>();
        EnumChildWindows(dialog, (h, _) => { texts.Add(Text(h)); return true; }, IntPtr.Zero);
        return texts;
    }

    /// <summary>All descendants of <paramref name="root"/> whose WinForms control name is <paramref name="controlName"/>.</summary>
    public static IReadOnlyList<IntPtr> FindByControlName(IntPtr root, string controlName)
    {
        var hits = new List<IntPtr>();
        using var buffer = RemoteBuffer.Open(root, 1024);
        EnumChildWindows(root, (h, _) =>
        {
            if (ClassOf(h).StartsWith("WindowsForms10.", StringComparison.Ordinal)
                && string.Equals(ControlName(h, buffer), controlName, StringComparison.Ordinal))
                hits.Add(h);
            return true;
        }, IntPtr.Zero);
        return hits;
    }

    /// <summary>The single descendant named <paramref name="controlName"/>, or <see cref="IntPtr.Zero"/>.</summary>
    public static IntPtr FindSingle(IntPtr root, string controlName)
    {
        var hits = FindByControlName(root, controlName);
        return hits.Count == 1 ? hits[0] : IntPtr.Zero;
    }

    /// <summary>The descendant with dialog id <paramref name="id"/> of a native dialog, or <see cref="IntPtr.Zero"/>.</summary>
    public static IntPtr DialogItem(IntPtr dialog, int id) => GetDlgItem(dialog, id);

    public static void PostClick(IntPtr button) => PostMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero);

    // ---- combo box ---------------------------------------------------------------------------------------------

    public static IReadOnlyList<string> ComboItems(IntPtr combo)
    {
        var items = new List<string>();
        SendMessageTimeout(combo, CB_GETCOUNT, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out IntPtr count);
        for (int i = 0; i < (int)count; i++)
        {
            SendMessageTimeout(combo, CB_GETLBTEXTLEN, (IntPtr)i, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out IntPtr len);
            var sb = new StringBuilder(Math.Max(16, (int)len + 2));
            SendMessageTimeoutText(combo, CB_GETLBTEXT, (IntPtr)i, sb, SMTO_ABORTIFHUNG, 2000, out _);
            items.Add(sb.ToString());
        }
        return items;
    }

    public static int ComboIndex(IntPtr combo)
    {
        SendMessageTimeout(combo, CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out IntPtr index);
        return (int)index;
    }

    /// <summary>Selects item <paramref name="index"/> and tells the owner, as a selection by the user does (CBN_SELCHANGE).</summary>
    public static void SelectComboIndex(IntPtr combo, int index)
    {
        SendMessageTimeout(combo, CB_SETCURSEL, (IntPtr)index, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out _);
        int id = GetDlgCtrlID(combo);
        PostMessage(GetParent(combo), WM_COMMAND, (IntPtr)((CBN_SELCHANGE << 16) | (id & 0xFFFF)), combo);
    }

    // ---- tree view -----------------------------------------------------------------------------------------------

    /// <summary>Every item of a <c>SysTreeView32</c> with its path of item texts, root first.</summary>
    public static IReadOnlyList<(SafetyDialogNode Node, IntPtr Item)> TreeItems(IntPtr tree)
    {
        var list = new List<(SafetyDialogNode, IntPtr)>();
        using var buffer = RemoteBuffer.Open(tree, 64 + TextChars * 2);
        IntPtr root = Send(tree, TVM_GETNEXTITEM, TVGN_ROOT, IntPtr.Zero);
        Walk(tree, buffer, root, [], list, depth: 0);
        return list;
    }

    private static void Walk(IntPtr tree, RemoteBuffer buffer, IntPtr item, List<string> prefix,
        List<(SafetyDialogNode, IntPtr)> list, int depth)
    {
        while (item != IntPtr.Zero && depth < 32 && list.Count < 5000)
        {
            var path = new List<string>(prefix) { ItemText(tree, buffer, item) };
            list.Add((new SafetyDialogNode(path), item));
            Walk(tree, buffer, Send(tree, TVM_GETNEXTITEM, TVGN_CHILD, item), path, list, depth + 1);
            item = Send(tree, TVM_GETNEXTITEM, TVGN_NEXT, item);
        }
    }

    public static IntPtr SelectedTreeItem(IntPtr tree) => Send(tree, TVM_GETNEXTITEM, TVGN_CARET, IntPtr.Zero);

    /// <summary>Selects <paramref name="item"/> like a click (the tree sends its selection-changed notification).</summary>
    public static bool SelectTreeItem(IntPtr tree, IntPtr item)
    {
        Send(tree, TVM_SELECTITEM, TVGN_CARET, item);
        return SelectedTreeItem(tree) == item;
    }

    // TVITEMW on x64: mask(4) pad(4) hItem(8) state(4) stateMask(4) pszText(8) cchTextMax(4) ...; text after it.
    private static string ItemText(IntPtr tree, RemoteBuffer buffer, IntPtr item)
    {
        var tv = new byte[64];
        BitConverter.GetBytes(TVIF_TEXT).CopyTo(tv, 0);
        BitConverter.GetBytes(item.ToInt64()).CopyTo(tv, 8);
        BitConverter.GetBytes((buffer.Address + 64).ToInt64()).CopyTo(tv, 24);
        BitConverter.GetBytes(TextChars).CopyTo(tv, 32);
        buffer.Write(tv);
        Send(tree, TVM_GETITEMW, 0, buffer.Address);
        return buffer.ReadString(64, TextChars);
    }

    private static IntPtr Send(IntPtr h, uint msg, int wp, IntPtr lp)
    {
        SendMessageTimeout(h, msg, (IntPtr)wp, lp, SMTO_ABORTIFHUNG, 5000, out IntPtr result);
        return result;
    }

    private static string ControlName(IntPtr hwnd, RemoteBuffer buffer)
    {
        buffer.Write(new byte[2]);
        SendMessageTimeout(hwnd, ControlNameMessage, (IntPtr)500, buffer.Address, SMTO_ABORTIFHUNG, 2000, out _);
        return buffer.ReadString(0, 500);
    }

    /// <summary>Waits until <paramref name="probe"/> returns non-null or the time is up.</summary>
    public static T? WaitFor<T>(Func<T?> probe, TimeSpan timeout) where T : class
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            T? value = probe();
            if (value is not null || clock.Elapsed > timeout) return value;
            Thread.Sleep(250);
        }
    }

    public static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > timeout) return false;
            Thread.Sleep(250);
        }
        return true;
    }

    // A buffer in the process that owns a window, for messages whose pointers must point into that process.
    private sealed class RemoteBuffer : IDisposable
    {
        private readonly IntPtr _process;
        private readonly int _size;
        public IntPtr Address { get; }

        private RemoteBuffer(IntPtr process, IntPtr address, int size) { _process = process; Address = address; _size = size; }

        public static RemoteBuffer Open(IntPtr window, int size)
        {
            uint pid = ProcessOf(window);
            IntPtr process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION, false, pid);
            if (process == IntPtr.Zero)
                throw new InvalidOperationException($"the XAE process (pid {pid}) cannot be opened to read its controls (error {Marshal.GetLastWin32Error()})");
            IntPtr address = VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (address == IntPtr.Zero)
            {
                CloseHandle(process);
                throw new InvalidOperationException("no buffer could be reserved in the XAE process to read its controls");
            }
            return new RemoteBuffer(process, address, size);
        }

        public void Write(byte[] data) => WriteProcessMemory(_process, Address, data, (UIntPtr)Math.Min(data.Length, _size), out _);

        public string ReadString(int offset, int maxChars)
        {
            var bytes = new byte[maxChars * 2];
            ReadProcessMemory(_process, Address + offset, bytes, (UIntPtr)bytes.Length, out _);
            string s = Encoding.Unicode.GetString(bytes);
            int end = s.IndexOf('\0', StringComparison.Ordinal);
            return end >= 0 ? s[..end] : s;
        }

        public void Dispose()
        {
            VirtualFreeEx(_process, Address, UIntPtr.Zero, MEM_RELEASE);
            CloseHandle(_process);
        }
    }
}
