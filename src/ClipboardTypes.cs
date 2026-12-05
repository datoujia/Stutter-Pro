using System;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    // ======================================================================
    // 剪贴板上属于本程序的几种数据类型（普通文本之外）：
    //   · 数据行   —— 普通数据表里“长度|SV”的一行或多行
    //   · 映射行   —— 源数据表 + 源行序 + 变换规则 + 参数
    //   · 源坐标   —— 只有 源数据表 + 源行序
    //   · 变换规则 —— 规则 id + 参数
    // 每种都同时放一份纯文本（别的程序仍能当文本粘贴）。
    // 2026-10-22
    // ======================================================================
    static class ClipFormats
    {
        public const string DataRow = "StutterPro.DataRow";
        public const string MapRow = "StutterPro.MapRow";
        public const string SourceRef = "StutterPro.SourceRef";
        public const string MapRule = "StutterPro.MapRule";
        public const string Note = "StutterPro.NoteObjects.v1";
        public const string Mapping = "StutterPro.MappingItems.v1";
        public const string Filter = "StutterPro.SvFilter.v1";

        public enum Kind { None, Text, DataRow, MapRow, SourceRef, MapRule, Other, Note, Mapping, Filter }

        /// <summary>本程序写过剪贴板之后触发（顶部菜单栏的类型提示跟着刷新）。</summary>
        public static event Action Changed;

        /// <summary>最近一次写剪贴板失败的原因（排查用）。</summary>
        public static string LastError = "";

        public static void RaiseChanged()
        {
            if (Changed != null) Changed();
        }

        public static Kind Detect()
        {
            try
            {
                return Detect(Clipboard.GetDataObject());
            }
            catch { }
            return Kind.None;
        }

        internal static Kind Detect(IDataObject data)
        {
            if (data == null) return Kind.None;
            if (data.GetDataPresent(Mapping, false)) return Kind.Mapping;
            if (data.GetDataPresent(Filter, false)) return Kind.Filter;
            if (data.GetDataPresent(Note, false)) return Kind.Note;
            if (data.GetDataPresent(MapRow)) return Kind.MapRow;
            if (data.GetDataPresent(SourceRef)) return Kind.SourceRef;
            if (data.GetDataPresent(MapRule)) return Kind.MapRule;
            if (data.GetDataPresent(DataRow)) return Kind.DataRow;
            return data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text) ? Kind.Text : Kind.Other;
        }

        public static string Name(Kind k)
        {
            switch (k)
            {
                case Kind.DataRow: return L.T("数据行", "Data rows");
                case Kind.MapRow: return L.T("映射行", "Mapping rows");
                case Kind.SourceRef: return L.T("源坐标", "Source reference");
                case Kind.MapRule: return L.T("变换规则", "Transform rule");
                case Kind.Note: return "Note";
                case Kind.Mapping: return L.T("映射条", "Mapping");
                case Kind.Filter: return L.T("滤镜条", "Filter");
                case Kind.Text: return L.T("普通文本", "Plain text");
                case Kind.Other: return L.T("其他", "Other");
                default: return L.T("空", "Empty");
            }
        }

        /// <summary>放自定义格式；有纯文本时同时放一份（别的程序仍能当文本粘贴）。返回是否成功。</summary>
        public static bool Set(string format, string payload, string text)
        {
            try
            {
                DataObject data = new DataObject();
                if (!string.IsNullOrEmpty(text)) data.SetData(DataFormats.UnicodeText, text);
                data.SetData(format, payload);
                Clipboard.SetDataObject(data, true);
                RaiseChanged();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        public static string Get(string format)
        {
            try
            {
                if (Clipboard.ContainsData(format)) return Clipboard.GetData(format) as string;
            }
            catch { }
            return null;
        }

        // ---- 编码：自由文本一律 Base64，分隔符只用 '|' 和换行 ----
        public static string B64(string s)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        }

        public static string UnB64(string s)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(s ?? "")); }
            catch { return ""; }
        }

        public static string EncodeSource(string table, string row)
        {
            return B64(table) + "|" + B64(row);
        }

        public static bool DecodeSource(string s, out string table, out string row)
        {
            table = "";
            row = "";
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split('|');
            if (p.Length < 2) return false;
            table = UnB64(p[0]);
            row = UnB64(p[1]);
            return true;
        }

        public static string EncodeRule(string id, string prm)
        {
            return (id ?? "keep") + "|" + B64(prm);
        }

        public static bool DecodeRule(string s, out string id, out string prm)
        {
            id = "";
            prm = "";
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split('|');
            if (p.Length < 2) return false;
            id = p[0];
            prm = UnB64(p[1]);
            return true;
        }

        public static string EncodeMapRow(string table, string row, string id, string prm)
        {
            return B64(table) + "|" + B64(row) + "|" + (id ?? "keep") + "|" + B64(prm);
        }

        public static bool DecodeMapRow(string s, out string table, out string row, out string id, out string prm)
        {
            table = "";
            row = "";
            id = "keep";
            prm = "";
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split('|');
            if (p.Length < 4) return false;
            table = UnB64(p[0]);
            row = UnB64(p[1]);
            id = string.IsNullOrEmpty(p[2]) ? "keep" : p[2];
            prm = UnB64(p[3]);
            return true;
        }
    }
}
