// The two windows the macros show, as VBA shows them, so that the C# port looks and answers the same:
// MsgBox is Windows' own message box, and InputBox a standard dialog (#32770) with the prompt, OK
// (IDOK), Cancel (IDCANCEL) and the text field below. A WinForms form would be another kind of window
// with other buttons, and the comparison of a command run through the macro and through the C# would
// see it.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace EasyPDM.SolidWorksAddin.Port
{
    internal static class VbaDialogs
    {
        // VBA's VbMsgBoxStyle and VbMsgBoxResult values, which are Windows' own.
        public const int vbOKOnly = 0, vbOKCancel = 1, vbYesNoCancel = 3, vbYesNo = 4;
        public const int vbDefaultButton1 = 0, vbDefaultButton2 = 256;
        public const int vbCritical = 16, vbQuestion = 32, vbExclamation = 48, vbInformation = 64;
        public const int vbSystemModal = 0x1000;
        public const int vbOK = 1, vbCancel = 2, vbYes = 6, vbNo = 7;

        /// VBA's MsgBox(prompt, buttons, title). VBA shows only the first 1023 characters of the prompt: a long
        /// list in it (Upload's "Assembly detected") loses its end, the question included.
        public static int MsgBox(string prompt, int buttons, string title) =>
            MessageBoxW(Owner(), Left(prompt ?? "", 1023), title ?? "", (uint)buttons);

        private static string Left(string s, int length) => s.Length > length ? s.Substring(0, length) : s;

        /// VBA's InputBox(prompt, title, default): the text typed, "" for Cancel or the close box. Its
        /// Cancel button reads as VBA's unless told otherwise (Ukrainian, which the macros do not have).
        public static string InputBox(string prompt, string title, string defaultText = "", string cancel = "Cancel")
        {
            string result = "";
            DialogProc proc = (hwnd, msg, wParam, lParam) =>
            {
                switch (msg)
                {
                    case WM_INITDIALOG:
                        SetDlgItemTextW(hwnd, IdText, defaultText ?? "");
                        SendDlgItemMessageW(hwnd, IdText, EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
                        Center(hwnd);
                        return (IntPtr)1;
                    case WM_COMMAND:
                        var id = (int)wParam & 0xFFFF;
                        if (id == IDOK)
                        {
                            var sb = new StringBuilder(32768);
                            GetDlgItemTextW(hwnd, IdText, sb, sb.Capacity);
                            result = sb.ToString();
                            EndDialog(hwnd, (IntPtr)IDOK);
                            return (IntPtr)1;
                        }
                        if (id == IDCANCEL)
                        {
                            EndDialog(hwnd, (IntPtr)IDCANCEL);
                            return (IntPtr)1;
                        }
                        break;
                }
                return IntPtr.Zero;
            };
            var template = Template(title ?? "", prompt ?? "", cancel);
            var memory = Marshal.AllocHGlobal(template.Length);
            try
            {
                Marshal.Copy(template, 0, memory, template.Length);
                DialogBoxIndirectParamW(GetModuleHandleW(null), memory, Owner(), proc, IntPtr.Zero);
            }
            finally
            {
                Marshal.FreeHGlobal(memory);
                GC.KeepAlive(proc);
            }
            return result;
        }

        /// VBA's AppActivate "SOLIDWORKS": the macros bring SOLIDWORKS to the front before a message.
        public static void ActivateSolidWorks()
        {
            var main = Owner();
            if (main != IntPtr.Zero) SetForegroundWindow(main);
        }

        /// VBA's AppActivate title: brings to the front the top-level window whose title is `title`, or
        /// else the first one whose title starts with it. Throws, as VBA does, when there is none.
        public static void AppActivate(string title)
        {
            IntPtr exact = IntPtr.Zero, prefix = IntPtr.Zero;
            EnumWindows((w, _) =>
            {
                if (!IsWindowVisible(w)) return true;
                var sb = new StringBuilder(512);
                GetWindowTextW(w, sb, sb.Capacity);
                var text = sb.ToString();
                if (exact == IntPtr.Zero && string.Equals(text, title, StringComparison.OrdinalIgnoreCase)) exact = w;
                if (prefix == IntPtr.Zero && text.StartsWith(title, StringComparison.OrdinalIgnoreCase)) prefix = w;
                return true;
            }, IntPtr.Zero);
            var found = exact != IntPtr.Zero ? exact : prefix;
            if (found == IntPtr.Zero) throw new ArgumentException("Invalid procedure call or argument");
            SetForegroundWindow(found);
        }

        private static IntPtr Owner()
        {
            try { return Process.GetCurrentProcess().MainWindowHandle; }
            catch { return IntPtr.Zero; }
        }

        private static void Center(IntPtr hwnd)
        {
            GetWindowRect(hwnd, out var r);
            var owner = Owner();
            RECT o;
            if (owner == IntPtr.Zero || !GetWindowRect(owner, out o)) return;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            SetWindowPos(hwnd, IntPtr.Zero, o.Left + (o.Right - o.Left - w) / 2, o.Top + (o.Bottom - o.Top - h) / 3, 0, 0, SWP_NOSIZE | SWP_NOZORDER);
        }

        // The dialog in dialog units, laid out like VBA's InputBox: prompt top left, OK and Cancel on the
        // right, the text field across the bottom.
        private const int IdText = 4900;

        private static byte[] Template(string title, string prompt, string cancel)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                const uint DS_SETFONT = 0x40, DS_MODALFRAME = 0x80;
                const uint WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_VISIBLE = 0x10000000;
                const uint WS_CHILD = 0x40000000, WS_TABSTOP = 0x00010000, WS_BORDER = 0x00800000;
                const uint BS_DEFPUSHBUTTON = 1, BS_PUSHBUTTON = 0, ES_AUTOHSCROLL = 0x80, SS_LEFT = 0, SS_NOPREFIX = 0x80;
                w.Write(WS_POPUP | WS_CAPTION | WS_SYSMENU | DS_MODALFRAME | DS_SETFONT);
                w.Write(0u);              // extended style
                w.Write((ushort)4);       // items
                w.Write((short)0); w.Write((short)0); w.Write((short)262); w.Write((short)96);
                w.Write((ushort)0);       // no menu
                w.Write((ushort)0);       // default dialog class
                Str(w, title);
                w.Write((ushort)8);       // font size
                Str(w, "MS Shell Dlg");
                Item(w, WS_CHILD | WS_VISIBLE | SS_LEFT | SS_NOPREFIX, 7, 7, 190, 56, 0xFFFF, 0x0082, prompt);
                Item(w, WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON, 205, 7, 50, 14, IDOK, 0x0080, "OK");
                Item(w, WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON, 205, 25, 50, 14, IDCANCEL, 0x0080, cancel);
                Item(w, WS_CHILD | WS_VISIBLE | WS_TABSTOP | WS_BORDER | ES_AUTOHSCROLL, 7, 74, 248, 13, IdText, 0x0081, "");
                return ms.ToArray();
            }
        }

        private static void Item(BinaryWriter w, uint style, short x, short y, short cx, short cy, int id, ushort atom, string text)
        {
            while (w.BaseStream.Position % 4 != 0) w.Write((byte)0);
            w.Write(style);
            w.Write(0u);
            w.Write(x); w.Write(y); w.Write(cx); w.Write(cy);
            w.Write((ushort)id);
            w.Write((ushort)0xFFFF); w.Write(atom);
            Str(w, text);
            w.Write((ushort)0);       // no creation data
        }

        private static void Str(BinaryWriter w, string s)
        {
            w.Write(Encoding.Unicode.GetBytes(s));
            w.Write((ushort)0);
        }

        // --- Win32 -------------------------------------------------------------------------------
        private const int WM_INITDIALOG = 0x0110, WM_COMMAND = 0x0111, EM_SETSEL = 0x00B1;
        private const int IDOK = 1, IDCANCEL = 2;
        private const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4;

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        private delegate IntPtr DialogProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
        [DllImport("user32.dll")] private static extern IntPtr DialogBoxIndirectParamW(IntPtr instance, IntPtr template, IntPtr owner, DialogProc proc, IntPtr param);
        [DllImport("user32.dll")] private static extern bool EndDialog(IntPtr hwnd, IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetDlgItemTextW(IntPtr hwnd, int id, string text);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetDlgItemTextW(IntPtr hwnd, int id, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern IntPtr SendDlgItemMessageW(IntPtr hwnd, int id, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
    }
}
