using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    // Store physical WinForms KeyData, including Shift. Both the recording UI
    // and tool legends use these names; enum/OEM identifiers never become caps.
    static class ToolShortcutKeys
    {
        [DllImport("user32.dll")]
        static extern short GetKeyState(int virtualKey);

        internal static bool WindowsKeyPressed
        {
            get { return GetKeyState((int)Keys.LWin) < 0 || GetKeyState((int)Keys.RWin) < 0; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct VersionInfo
        {
            public uint Size, Major, Minor, Build, Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string ServicePack;
        }
        [DllImport("ntdll.dll", CharSet = CharSet.Unicode)] static extern int RtlGetVersion(ref VersionInfo version);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint MapVirtualKeyEx(uint key, uint map, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint key, uint scan,
            byte[] state, StringBuilder text, int capacity, uint flags, IntPtr layout);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetKeyNameTextW")]
        static extern int GetKeyNameText(int scan, StringBuilder text, int capacity);
        static readonly bool ReadOnlyTranslationSupported = CanTranslateWithoutStateChange();
        static readonly Dictionary<IntPtr, Dictionary<Keys,string>> Caps = new Dictionary<IntPtr, Dictionary<Keys,string>>();

        static bool CanTranslateWithoutStateChange()
        {
            try
            {
                var version = new VersionInfo { Size = (uint)Marshal.SizeOf(typeof(VersionInfo)) };
                return RtlGetVersion(ref version) == 0 && (version.Major > 10 || version.Major == 10 && version.Build >= 14393);
            }
            catch { return false; }
        }
        static readonly MappingToolMode[] Modes = {
            MappingToolMode.SelectEdit, MappingToolMode.Ordinary, MappingToolMode.Batch, MappingToolMode.Composite,
            MappingToolMode.Note, MappingToolMode.Reverse, MappingToolMode.Filter, MappingToolMode.LayoutAdjustment
        };
        internal static MappingToolMode[] AllModes { get { return (MappingToolMode[])Modes.Clone(); } }

        internal static string StableName(MappingToolMode mode)
        {
            switch (mode)
            {
                case MappingToolMode.SelectEdit: return "SelectEdit";
                case MappingToolMode.Ordinary: return "Ordinary";
                case MappingToolMode.Batch: return "Batch";
                case MappingToolMode.Composite: return "Composite";
                case MappingToolMode.Note: return "Note";
                case MappingToolMode.Reverse: return "Reverse";
                case MappingToolMode.Filter: return "Filter";
                case MappingToolMode.LayoutAdjustment: return "LayoutAdjustment";
                default: return "";
            }
        }

        internal static string ToolName(MappingToolMode mode)
        {
            switch (mode)
            {
                case MappingToolMode.SelectEdit: return L.T("选择与编辑", "Select & Edit");
                case MappingToolMode.Ordinary: return L.T("普通映射", "Standard Mapping");
                case MappingToolMode.Batch: return L.T("批量映射", "Batch Mapping");
                case MappingToolMode.Composite: return L.T("复合映射", "Composite Mapping");
                case MappingToolMode.Note: return "Note";
                case MappingToolMode.Reverse: return L.T("逆向", "Reverse");
                case MappingToolMode.Filter: return L.T("滤镜", "Filter");
                case MappingToolMode.LayoutAdjustment: return L.T("界面调整", "Layout Adjustment");
                default: return L.T("未知工具", "Unknown tool");
            }
        }

        public static bool IsAllowed(Keys key)
        {
            if ((key & ~(Keys.KeyCode | Keys.Shift)) != Keys.None) return false;
            Keys code = key & Keys.KeyCode;
            bool shift = (key & Keys.Shift) != 0;
            if (code >= Keys.A && code <= Keys.Z) return !shift;
            if (code >= Keys.D0 && code <= Keys.D9) return true;
            if (code >= Keys.NumPad0 && code <= Keys.NumPad9) return !shift;
            switch (code)
            {
                case Keys.OemSemicolon: case Keys.Oemplus: case Keys.Oemcomma: case Keys.OemMinus:
                case Keys.OemPeriod: case Keys.OemQuestion: case Keys.Oemtilde: case Keys.OemOpenBrackets:
                case Keys.OemPipe: case Keys.OemCloseBrackets: case Keys.OemQuotes: case Keys.OemBackslash:
                    return true;
                case Keys.Add: case Keys.Subtract: case Keys.Multiply: case Keys.Divide: case Keys.Decimal: case Keys.Separator:
                    return !shift;
                default: return false;
            }
        }

        public static string Display(Keys key)
        {
            if (!IsAllowed(key)) return "";
            IntPtr layout;
            try { layout = GetKeyboardLayout(0); } catch { layout = IntPtr.Zero; }
            return DisplayForLayout(key, layout);
        }

        internal static string DisplayForLayout(Keys key, IntPtr layout)
        {
            if (!IsAllowed(key)) return "";
            Keys code = key & Keys.KeyCode;
            bool shift = (key & Keys.Shift) != 0;
            if (code >= Keys.A && code <= Keys.Z) return ((char)(int)code).ToString();
            if (code >= Keys.NumPad0 && code <= Keys.NumPad9) return "Num " + (char)('0'+(int)code-(int)Keys.NumPad0);
            string printable;
            if (TryPrintableCap(key, layout, out printable))
                return code >= Keys.Multiply && code <= Keys.Divide ? "Num " + printable : printable;
            // Dead keys/unsupported systems use a physical name; no second
            // translation is issued to flush a pending accent or keyboard state.
            if (layout != IntPtr.Zero && code >= Keys.OemSemicolon)
            {
                try
                {
                    var name = new StringBuilder(64);
                    uint scan = MapVirtualKeyEx((uint)code, 0, layout);
                    if (scan != 0 && GetKeyNameText((int)(scan << 16), name, name.Capacity) > 0)
                        return (shift ? "Shift + " : "") + name;
                }
                catch { }
            }
            return CommonCap(key);
        }

        static bool TryPrintableCap(Keys key, IntPtr layout, out string cap)
        {
            cap = "";
            if (!ReadOnlyTranslationSupported || layout == IntPtr.Zero) return false;
            lock (Caps)
            {
                Dictionary<Keys,string> table;
                if (Caps.TryGetValue(layout, out table) && table.TryGetValue(key,out cap)) return true;
                try
                {
                    uint code = (uint)(key & Keys.KeyCode);
                    var state = new byte[256];
                    state[code] = 0x80;
                    if ((key & Keys.Shift) != 0) state[(int)Keys.ShiftKey] = state[(int)Keys.LShiftKey] = 0x80;
                    var text = new StringBuilder(16);
                    // Microsoft documents bit 2 (4) as read-only since 1607.
                    // A separate OS check avoids the old, stateful interpretation.
                    int count = ToUnicodeEx(code, MapVirtualKeyEx(code,0,layout),state,text,text.Capacity,4,layout);
                    if (count != 1 || text.Length == 0 || char.IsControl(text[0]) || char.IsWhiteSpace(text[0])) return false;
                    cap = text[0].ToString();
                    if (table == null) Caps[layout] = table = new Dictionary<Keys,string>();
                    table[key] = cap;
                    return true;
                }
                catch { return false; }
            }
        }

        static string CommonCap(Keys key)
        {
            Keys code = key & Keys.KeyCode;
            bool shift = (key & Keys.Shift) != 0;
            if (code >= Keys.D0 && code <= Keys.D9)
            {
                int n = (int)code-(int)Keys.D0;
                return (shift ? ")!@#$%^&*("[n] : (char)('0'+n)).ToString();
            }
            switch (code)
            {
                case Keys.OemSemicolon: return shift ? ":" : ";";
                case Keys.Oemplus: return shift ? "+" : "=";
                case Keys.Oemcomma: return shift ? "<" : ",";
                case Keys.OemMinus: return shift ? "_" : "-";
                case Keys.OemPeriod: return shift ? ">" : ".";
                case Keys.OemQuestion: return shift ? "?" : "/";
                case Keys.Oemtilde: return shift ? "~" : "`";
                case Keys.OemOpenBrackets: return shift ? "{" : "[";
                case Keys.OemPipe: return shift ? "|" : "\\";
                case Keys.OemCloseBrackets: return shift ? "}" : "]";
                case Keys.OemQuotes: return shift ? "\"" : "'";
                case Keys.OemBackslash: return shift ? "| (102)" : "\\ (102)";
                case Keys.Add: return "Num +";
                case Keys.Subtract: return "Num -";
                case Keys.Multiply: return "Num *";
                case Keys.Divide: return "Num /";
                case Keys.Decimal: return "Num .";
                case Keys.Separator: return "Num ,";
                default: return "";
            }
        }
    }
}
