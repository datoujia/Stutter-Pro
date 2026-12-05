using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>简易四则运算（+ − × ÷、括号、十进制数；全角符号先归一化）；失败返回 false。</summary>
    static class Formula
    {
        public static bool TryEval(string src, out double value)
        {
            value = 0;
            if (src == null) return false;
            try
            {
                string s = Normalize(src);
                int i = 0;
                double v = ParseExpr(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length) return false;
                if (double.IsNaN(v) || double.IsInfinity(v)) return false;
                value = v;
                return true;
            }
            catch { return false; }
        }

        static string Normalize(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '＋': sb.Append('+'); break;
                    case '－': case '—': case '–': sb.Append('-'); break;
                    case '×': case '＊': case '·': sb.Append('*'); break;
                    case '÷': case '／': sb.Append('/'); break;
                    case '（': sb.Append('('); break;
                    case '）': sb.Append(')'); break;
                    case '，': sb.Append('.'); break;
                    case '。': sb.Append('.'); break;
                    case '．': sb.Append('.'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        static double ParseExpr(string s, ref int i)
        {
            double v = ParseTerm(s, ref i);
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) return v;
                char c = s[i];
                if (c != '+' && c != '-') return v;
                i++;
                double r = ParseTerm(s, ref i);
                v = c == '+' ? v + r : v - r;
            }
        }

        static double ParseTerm(string s, ref int i)
        {
            double v = ParseFactor(s, ref i);
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) return v;
                char c = s[i];
                if (c != '*' && c != '/') return v;
                i++;
                double r = ParseFactor(s, ref i);
                if (c == '*') v *= r;
                else
                {
                    if (Math.Abs(r) < 1e-12) throw new DivideByZeroException();
                    v /= r;
                }
            }
        }

        static double ParseFactor(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException();

            char c = s[i];
            if (c == '+') { i++; return ParseFactor(s, ref i); }
            if (c == '-') { i++; return -ParseFactor(s, ref i); }
            if (c == '(')
            {
                i++;
                double v = ParseExpr(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ')') throw new FormatException();
                i++;
                return v;
            }

            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
            if (i == start) throw new FormatException();

            double d;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float,
                                 CultureInfo.InvariantCulture, out d)) throw new FormatException();
            return d;
        }
    }

    /// <summary>数据表类型：普通数据表 / 映射数据表（2026-10-22 加）。</summary>
    enum TableKind { Normal, Mapping }

    /// <summary>
    /// 数据表里的一行。普通表用 <see cref="NormalRow"/>（长度/SV/第二补齐标记），
    /// 映射表用 <see cref="MappingRow"/>（源坐标 + 规则 + 参数）。
    /// 只描述“行结构”，长度/SV 仍存字符串（保留用户原始输入、公式、空值语义）。
    /// </summary>
    abstract class TableRow
    {
        public abstract TableRow Clone();
    }

    /// <summary>普通表的一行：长度占比 + SV；<see cref="Second"/> = 第二补齐行（序列化第三段写 "2"）。</summary>
    sealed class NormalRow : TableRow
    {
        public string Length = "";
        public string Sv = "";
        public bool Second;

        public NormalRow() { }
        public NormalRow(string length, string sv) { Length = length ?? ""; Sv = sv ?? ""; }
        public NormalRow(string length, string sv, bool second) : this(length, sv) { Second = second; }

        public override TableRow Clone() { return new NormalRow(Length, Sv, Second); }
    }

    /// <summary>映射表的一行：源数据表名 + 源行序（1 起）+ 规则 id + 规则参数。</summary>
    sealed class MappingRow : TableRow
    {
        public string SourceTable = "";
        public string SourceRow = "";
        public string RuleId = "keep";
        public string Params = "";

        public MappingRow() { }
        public MappingRow(string sourceTable, string sourceRow, string ruleId, string parms)
        {
            SourceTable = sourceTable ?? "";
            SourceRow = sourceRow ?? "";
            RuleId = string.IsNullOrEmpty(ruleId) ? "keep" : ruleId;
            Params = parms ?? "";
        }

        public override TableRow Clone()
        {
            return new MappingRow(SourceTable, SourceRow, RuleId, Params);
        }
    }

    /// <summary>一张数据表：普通表存“长度/SV”行，映射表存“源坐标 + 规则”；基本参数每张表一套。</summary>
    class PatternTable
    {
        public string Name = L.T("数据表 1", "Data Table 1");
        public TableKind Kind = TableKind.Normal;
        /// <summary>
        /// 行数据：<see cref="NormalRow"/> 或 <see cref="MappingRow"/>（按 <see cref="Kind"/> 区分）。
        /// 读取时用 `as` 判断类型；写入时按 Kind 构造对应行。
        /// </summary>
        public List<TableRow> Rows = new List<TableRow>();
        /// <summary>自动补齐行插在第几条（0 起）；-1 = 没有，按末尾算。</summary>
        public int AutoPos = -1;
        /// <summary>本表自动行的给定 SV。关闭维持平均速度或使用第二补齐格时参与求值；0 表示尚无给定值。</summary>
        public double LastAutoSv;

        // 基本参数：每张表独立一套（普通表 / 映射表都有）
        public double Base = 1, Offset = 0;
        public int Effects = 0, Meter = 4, Hide = 0;
        public bool KeepAvg = true;
        // 逆向图案保留取样边界的精度，普通手填表仍按原长度精度计算。
        public bool PreserveLengthPrecision;

        public PatternTable() { }
        public PatternTable(string name) { Name = name; }

        public PatternTable Clone(string newName)
        {
            PatternTable t = new PatternTable(newName);
            t.Kind = Kind;
            t.AutoPos = AutoPos;
            t.LastAutoSv = LastAutoSv;
            t.PreserveLengthPrecision = PreserveLengthPrecision;
            t.CopyParams(this);
            foreach (TableRow r in Rows)
                t.Rows.Add(r.Clone());
            return t;
        }

        /// <summary>把另一张表的基本参数复制过来（新建表 / 副本 / 生成的表默认继承当前表）。</summary>
        public void CopyParams(PatternTable from)
        {
            if (from == null) return;
            Base = from.Base;
            Offset = from.Offset;
            Effects = from.Effects;
            Meter = from.Meter;
            Hide = from.Hide;
            KeepAvg = from.KeepAvg;
        }
    }

    /// <summary>一个图案：多张数据表（当前表由 ActiveTable 指定）+ note 文本 + 两块区域的布局。</summary>
    class Sheet
    {
        /// <summary>一个图案最多几张数据表（“+”菜单里的上限）。</summary>
        public const int MaxTables = 5;

        /// <summary>稳定图案身份（S1.1-02）：改名不变；复制/导入新 Id；undo/普通 Clone 保留。</summary>
        public string Id = Guid.NewGuid().ToString("N");

        public string Name = L.T("图案", "Pattern");
        public List<PatternTable> Tables = new List<PatternTable>();
        public int ActiveTable;
        public string Notes = "";

        // 布局（图案级）：上下两块的比例、基本参数是否收起
        public float SplitRatio = 0.5f;
        public bool ParamsCollapsed = true;

        // 基本参数现在挂在每张表上（见 PatternTable）；这里保留图案级写法，只是转发到 Current，
        // 不单独保存、也不是独立字段
        public double Base { get { return Current.Base; } set { Current.Base = value; } }
        public double Offset { get { return Current.Offset; } set { Current.Offset = value; } }
        public int Effects { get { return Current.Effects; } set { Current.Effects = value; } }
        public int Meter { get { return Current.Meter; } set { Current.Meter = value; } }
        public int Hide { get { return Current.Hide; } set { Current.Hide = value; } }
        public bool KeepAvg { get { return Current.KeepAvg; } set { Current.KeepAvg = value; } }

        public Sheet() { }
        public Sheet(string name) { Name = name; }

        /// <summary>
        /// 当前选中的数据表（至少保证有一个）。
        /// **注意**：界面永远只显示 ActiveTable 这一张，`Rows` / `AutoPos` 都是它的代理；
        /// 以后做“跨表引用”时不要用代理读写别的表，直接用 `Tables[i]`（或用 `TableAt(i)` 做越界保护）。
        /// </summary>
        public PatternTable Current
        {
            get
            {
                if (Tables.Count == 0) Tables.Add(new PatternTable(L.T("数据表 1", "Data Table 1")));
                if (ActiveTable < 0 || ActiveTable >= Tables.Count) ActiveTable = 0;
                return Tables[ActiveTable];
            }
        }


        /// <summary>安全取某张数据表（越界返回 null）。跨表功能请走这个入口。</summary>
        public PatternTable TableAt(int index)
        {
            if (index < 0 || index >= Tables.Count) return null;
            return Tables[index];
        }

        // 便捷代理：读写“当前数据表”（只代表 ActiveTable，跨表场景别用）
        public List<TableRow> Rows { get { return Current.Rows; } }
        public int AutoPos { get { return Current.AutoPos; } set { Current.AutoPos = value; } }

        /// <summary>新建一个图案：一张空表，基本参数沿用当前表。</summary>
        public Sheet NewLikeCurrent(string newName)
        {
            Sheet s = new Sheet(newName);
            PatternTable t = new PatternTable(L.T("数据表 1", "Data Table 1"));
            t.CopyParams(Current);
            s.Tables.Add(t);
            return s;
        }

        /// <summary>整张复制：参数 + 所有数据表 + note + 布局。</summary>
        public Sheet Clone(string newName)
        {
            Sheet s = new Sheet(newName);
            s.Id = Id;
            s.Notes = Notes;
            s.ActiveTable = ActiveTable;
            s.SplitRatio = SplitRatio;
            s.ParamsCollapsed = ParamsCollapsed;
            foreach (PatternTable t in Tables)
                s.Tables.Add(t.Clone(t.Name));
            return s;
        }

        /// <summary>复制/导入图案：内容复制但生成新的稳定 Id（不能沿用源身份）。</summary>
        public Sheet CloneForCopy(string newName)
        {
            Sheet s = Clone(newName);
            s.Id = Guid.NewGuid().ToString("N");
            return s;
        }
    }

    /// <summary>
    /// 谱面页签的来源、编辑数据与预览状态。项目按谱面页签保存这些数据。
    /// ProjectFile 严格校验已知的 bmp 字段，SV 记录另有版本和原始行保全规则。
    /// </summary>
    class BeatmapDoc
    {
        /// <summary>节拍细分的默认值：4 = 1/4。</summary>
        public const int DefaultBeatDivisor = 4;
        /// <summary>当前播放位置的默认值（ms）。</summary>
        public const int DefaultPositionMs = 0;
        /// <summary>播放倍速的默认值。</summary>
        public const double DefaultPlaybackSpeed = 1.0;
        /// <summary>播放倍速下限（T16 规格 0.2x–1x，步进 0.1）。</summary>
        public const double MinPlaybackSpeed = 0.2;
        /// <summary>播放倍速上限（T16 规格 0.2x–1x，步进 0.1）。</summary>
        public const double MaxPlaybackSpeed = 1.0;

        /// <summary>页签名（默认取 .osu 的 Version/文件名）。</summary>
        public string Name = L.T("谱面", "Beatmap");
        /// <summary>.osu 文件路径（绝对路径；未打开时为空）。</summary>
        public string ChartPath = "";
        /// <summary>当前 .osu 的完整文本。旧项目只有外部路径时为空。</summary>
        public string ChartText;
        /// <summary>[General] AudioFilename 原值（便于排错；实际播放按 .osu 所在目录解析，见 OsuChart.AudioPath）。</summary>
        public string AudioFilename = "";
        /// <summary>
        /// 预览缩放：显示区域的时间跨度（毫秒），取 21 级对数梯级之一（见 <see cref="BeatmapZoom"/>）。
        /// 推荐用 <see cref="SetZoomSpan"/> / <see cref="SetZoomLevel"/> 赋值；直接赋值会在存盘/读盘时吸附到最近一级。
        /// </summary>
        public double ZoomSpanMs = BeatmapZoom.DefaultSpanMs;
        public bool DistanceMode;
        public SvMappingTool EditorTool = SvMappingTool.SelectEdit;
        /// <summary>当前缩放级别（0..20，由 <see cref="ZoomSpanMs"/> 推导，只读）。</summary>
        public int ZoomLevel { get { return BeatmapZoom.LevelOfSpan(ZoomSpanMs); } }
        /// <summary>
        /// 节拍细分：0 为小节，1..16 为每拍分成几份（4 = 1/4，含特殊细分 1/5、1/7、1/16 等），
        /// 默认 <see cref="DefaultBeatDivisor"/> = 4。“未开特殊细分时向下取有效细分（{1,2,3,4,6,8}）”
        /// 属 UI/全局设置语义，由 B 的预览控件与 A 的接线处理，数据层只负责原样存取。
        /// </summary>
        public int BeatDivisor = DefaultBeatDivisor;
        /// <summary>当前播放位置（毫秒，≥0；默认 0 = 0:00.000）。判定线/播放头停在的时间。</summary>
        public int PositionMs = DefaultPositionMs;
        /// <summary>
        /// 播放倍速（默认 1.0；当前规格 0.2–1.0、步进 0.1）。推荐用 <see cref="SetPlaybackSpeed"/> 赋值；
        /// 直接赋值会在存盘/读盘时夹紧并吸附 0.1 步。
        /// </summary>
        public double PlaybackSpeed = DefaultPlaybackSpeed;
        /// <summary>
        /// 基准 BPM（T96）：**0 = 自动/未指定**（UI 可用 <see cref="OsuChart.ComputeDefaultBaseBpm"/> 取默认值）；
        /// 用户显式设置后为具体值。清洗范围 (0, 10000]：NaN/∞/≤0 → 0，&gt;10000 → 10000（见 <see cref="ClampBaseBpm"/>）。
        /// 有谱面时每次保存写入 `.svproj bmpbpm`（0=自动）；旧项目缺省 0。
        /// </summary>
        public double BaseBpm = 0;
        /// <summary>基准 BPM 清洗上限（范围 (0, 10000]）。</summary>
        public const double MaxBaseBpm = 10000.0;
        /// <summary>
        /// 谱面级的预览效果状态。界面解析其内容，项目存储支持读取旧项目中的侧栏布局记录。
        /// 当前侧栏布局由软件级设置保存。空串使用默认效果。
        /// 含换行、回车、NUL 或超过 <see cref="MaxControlLayoutLength"/> 字符时使用空串。
        /// </summary>
        public string ControlLayout = "";
        internal double[] Bookmarks = new double[0];
        internal const int MaxBookmarks = 2048;
        /// <summary>ControlLayout 序列化串的长度上限（字符）；越界视为损坏、回默认空串。</summary>
        public const int MaxControlLayoutLength = 2048;

        public BeatmapDoc() { Id = Guid.NewGuid().ToString("N"); }
        public BeatmapDoc(string name) { Id = Guid.NewGuid().ToString("N"); Name = name ?? ""; }

        /// <summary>稳定谱面页身份（S1.1-02）：普通 clone/undo 保留；复制页签用 CloneForTabCopy 生成新 Id。</summary>
        public string Id = Guid.NewGuid().ToString("N");

        /// <summary>谱面级 SV 图层和长条。</summary>
        public List<SvLayerData> SvLayers = new List<SvLayerData>();
        public List<SvMappingGroupData> SvMappingGroups = new List<SvMappingGroupData>();
        public List<SvFilterData> SvFilters = new List<SvFilterData>();
        /// <summary>
        /// 只读 osu 原谱 base SV 轨是否可见（S1.5/CR-095）。默认可见。
        /// 隐藏时合成不读原谱 SV（中性 1×），保存仅在 false 时写 bmpsvbase=0。
        /// </summary>
        public bool SvBaseVisible = true;

        /// <summary>无法识别/损坏的新格式原始行；保存时原样写回，避免静默丢数据。</summary>
        public List<string> UnknownSvLines = new List<string>();

        /// <summary>无法安全解析整个 SV 块时为 true，保存时原样回写 SvRawLines。</summary>
        public bool SvUnsupported;

        /// <summary>谱面的 SV 原始行，供加载验证与原样保全使用。</summary>
        public List<string> SvRawLines = new List<string>();

        /// <summary>加载诊断（不持久化）。</summary>
        public List<string> SvDiagnostics = new List<string>();

        /// <summary>按时间跨度设置缩放（吸附到 21 级梯级）。</summary>
        public void SetZoomSpan(double spanMs) { ZoomSpanMs = BeatmapZoom.SnapSpan(spanMs); }
        /// <summary>按级别设置缩放（越界夹到 0..20）。</summary>
        public void SetZoomLevel(int level) { ZoomSpanMs = BeatmapZoom.SpanOfLevel(level); }
        /// <summary>0 为小节；其余节拍细分夹到 1..16（1/1..1/16）。</summary>
        public void SetBeatDivisor(int divisor)
        {
            if (divisor < 0) divisor = 1;
            if (divisor > 16) divisor = 16;
            BeatDivisor = divisor;
        }
        /// <summary>播放位置夹到 ≥0。</summary>
        public void SetPositionMs(int ms) { PositionMs = ms < 0 ? 0 : ms; }
        /// <summary>播放倍速夹到 [0.2, 1.0] 并吸附到 0.1 步（T16 规格）；非法值回默认 1.0。</summary>
        public void SetPlaybackSpeed(double speed)
        {
            PlaybackSpeed = ClampPlaybackSpeed(speed);
        }

        /// <summary>设置左侧栏/预览效果状态串（空=默认);非法（换行/超长）→ 回默认空串。</summary>
        public void SetControlLayout(string layout)
        {
            ControlLayout = SanitizeControlLayout(layout);
        }

        /// <summary>设置基准 BPM（0=自动；清洗规则见 <see cref="ClampBaseBpm"/>）。</summary>
        public void SetBaseBpm(double bpm)
        {
            BaseBpm = ClampBaseBpm(bpm);
        }

        /// <summary>
        /// 基准 BPM 清洗：NaN/∞/≤0 → 0（自动/未指定）；&gt; <see cref="MaxBaseBpm"/> → 10000；其余原样。
        /// 保存/读取 `.svproj bmpbpm` 都走这一规则。
        /// </summary>
        public static double ClampBaseBpm(double bpm)
        {
            if (double.IsNaN(bpm) || double.IsInfinity(bpm) || bpm <= 0) return 0;
            if (bpm > MaxBaseBpm) return MaxBaseBpm;
            return bpm;
        }

        /// <summary>
        /// 存储层清洗：null/空白 → ""；含 \r/\n/\0 或长度 &gt; <see cref="MaxControlLayoutLength"/> → ""（损坏容错）。
        /// 不解析内容语义（格式由 UI/A 负责），只保证能安全写回 .svproj 的 key=value 行。
        /// </summary>
        public static string SanitizeControlLayout(string layout)
        {
            if (layout == null) return "";
            // 先查禁用字符（换行会破坏 key=value 行；含行尾换行也算损坏，不能靠 Trim 吞掉）
            for (int i = 0; i < layout.Length; i++)
            {
                char c = layout[i];
                if (c == '\r' || c == '\n' || c == '\0') return "";
            }
            string s = layout.Trim();
            if (s.Length == 0) return "";
            if (s.Length > MaxControlLayoutLength) return "";
            return s;
        }

        /// <summary>把倍速夹紧/吸附到 0.1 步（NaN/Inf 回默认 1.0）。</summary>
        public static double ClampPlaybackSpeed(double speed)
        {
            if (double.IsNaN(speed) || double.IsInfinity(speed) || speed <= 0) return DefaultPlaybackSpeed;
            double s = Math.Round(speed * 10.0, MidpointRounding.AwayFromZero) / 10.0;
            if (s < MinPlaybackSpeed) s = MinPlaybackSpeed;
            if (s > MaxPlaybackSpeed) s = MaxPlaybackSpeed;
            return s;
        }

        public BeatmapDoc Clone(string newName)
        {
            BeatmapDoc m = new BeatmapDoc(newName);
            m.Id = Id;
            m.ChartPath = ChartPath;
            m.ChartText = ChartText;
            m.AudioFilename = AudioFilename;
            m.ZoomSpanMs = ZoomSpanMs;
            m.BeatDivisor = BeatDivisor;
            m.PositionMs = PositionMs;
            m.PlaybackSpeed = PlaybackSpeed;
            m.ControlLayout = ControlLayout;
            m.Bookmarks = Bookmarks; // Arrays are replaced, never edited in place.
            m.BaseBpm = BaseBpm;
            m.DistanceMode = DistanceMode;
            m.EditorTool = EditorTool;
            m.SvBaseVisible = SvBaseVisible;
            foreach (SvLayerData layer in SvLayers)
                m.SvLayers.Add(layer == null ? null : layer.Clone());
            m.SvMappingGroups = SvMappingGroupData.CloneList(SvMappingGroups);
            m.SvFilters = new List<SvFilterData>(SvFilters);
            m.UnknownSvLines.AddRange(UnknownSvLines);
            m.SvUnsupported = SvUnsupported;
            m.SvRawLines.AddRange(SvRawLines);
            m.SvDiagnostics.AddRange(SvDiagnostics);
            return m;
        }

        /// <summary>复制谱面页签：新 BeatmapDoc 身份 + 独立层/条深拷贝；源 SheetId 原样保留。</summary>
        public BeatmapDoc CloneForTabCopy(string newName)
        {
            BeatmapDoc m = Clone(newName);
            m.Id = Guid.NewGuid().ToString("N");
            m.EditorTool = SvMappingTool.SelectEdit;
            return m;
        }
    }

    /// <summary>一个 .svproj 文档：多个图案 + 谱面标签页 + 当前图案/谱面索引；Path = null 表示还没保存过。</summary>
    class Doc
    {
        public string Path;                 // null = 还没保存过
        internal string RecoveryTitle;       // 恢复后保存前使用的标题，不写入项目文件
        public bool Dirty;
        public List<Sheet> Sheets = new List<Sheet>();
        public int Active = 0;
        /// <summary>谱面标签页（可以为 0 个 = 没打开过谱面；与图案列表互相独立）。</summary>
        public List<BeatmapDoc> Beatmaps = new List<BeatmapDoc>();
        /// <summary>当前谱面页签索引（Beatmaps 为空时不使用）。</summary>
        public int ActiveBeatmap = 0;

        /// <summary>页签持久化引用（顺序即页签顺序；BeatmapId 为唯一键）。</summary>
        public List<BeatmapTabRef> BeatmapTabs = new List<BeatmapTabRef>();
        public int ActiveBeatmapTab = 0;

        /// <summary>按稳定 Sheet.Id 查源图案；不回退 Name（CR-051/S1.1-03）。</summary>
        public Sheet FindSheetById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (Sheet s in Sheets)
                if (s != null && string.Equals(s.Id, id, StringComparison.Ordinal)) return s;
            return null;
        }

        /// <summary>按稳定 BeatmapDoc.Id 查谱面页；不以 .osu 路径作唯一键。</summary>
        public BeatmapDoc FindBeatmapById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (BeatmapDoc b in Beatmaps)
                if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) return b;
            return null;
        }

        public string Title
        {
            get { return Path == null ? RecoveryTitle ?? L.T("未命名", "Untitled") : System.IO.Path.GetFileName(Path); }
        }

        public Sheet Current
        {
            get
            {
                if (Sheets.Count == 0) Sheets.Add(new Sheet(L.T("图案 1", "Pattern 1")));
                if (Active < 0 || Active >= Sheets.Count) Active = 0;
                return Sheets[Active];
            }
        }

        /// <summary>安全取某个谱面页（越界返回 null；注意谱面可以为 0 个）。</summary>
        public BeatmapDoc BeatmapAt(int index)
        {
            if (index < 0 || index >= Beatmaps.Count) return null;
            return Beatmaps[index];
        }

        /// <summary>当前谱面页；没有谱面时返回 null（调用方要显示“未打开谱面”空状态）。</summary>
        public BeatmapDoc CurrentBeatmap
        {
            get
            {
                if (Beatmaps.Count == 0) return null;
                if (ActiveBeatmap < 0 || ActiveBeatmap >= Beatmaps.Count) ActiveBeatmap = 0;
                return Beatmaps[ActiveBeatmap];
            }
        }
    }

    /// <summary>
    /// .svproj 读写。格式：首行 <c>svproj 1</c>，之后是 <c>key=value</c> 行；
    /// 项目级先写 <c>active</c>；有谱面时写页签顺序和每个谱面的 ID、原谱文本及预览状态。
    /// 每张表以 <c>table=</c> 开始，写 <c>kind/tbase/toffset/teffects/tmeter/thide/tkeepavg/rows</c>
    /// （普通表另写 <c>autopos</c>，有给定自动 SV 时写 <c>tautosv</c>）；图案再写 <c>tableactive/notes/split/collapsed</c>。
    /// 映射行的表名/参数做 Base64，段之间用 <c>|</c>；普通行用 <c>长度|SV[|2]</c>。
    /// 未知项目结构拒绝加载，无法安全解析的 SV 块保存时原样写回。
    /// </summary>
    static class ProjectFile
    {
        public const string Ext = ".svproj";
        const string Header = "svproj 1";
        const int SvDataVersion = 6;
        const int MaxBeatmapTabs = 10000;
        // Older releases ignore unknown entries within the per-page view settings.
        const string ToolSetting = ";edittool=";

        static void ReadBeatmapControls(BeatmapDoc page, string value)
        {
            int suffix = value.LastIndexOf(ToolSetting, StringComparison.Ordinal);
            if (suffix >= 0 && value.IndexOf(';', suffix + 1) < 0)
            {
                string stored = value.Substring(suffix + ToolSetting.Length);
                SvMappingTool tool;
                page.EditorTool = Enum.TryParse(stored, out tool) && Enum.IsDefined(typeof(SvMappingTool), tool)
                    ? tool : SvMappingTool.SelectEdit;
                value = value.Substring(0, suffix);
            }
            page.SetControlLayout(value);
        }

        // 仅测试用故障注入；生产路径为 null 时走真实文件 API。
        internal static Action<string> SaveTestAfterTempWrite { get; set; }
        internal static Action<string> SaveTestDuringWrite { get; set; }
        internal static Action<string, string, string> SaveTestBeforeCommit { get; set; }
        internal static Func<string, string, string, Exception> SaveTestReplaceOverride { get; set; }

        static string B64(string s)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(s == null ? "" : s));
        }

        static bool TryUnB64(string s, out string value)
        {
            value = "";
            try
            {
                value = Encoding.UTF8.GetString(Convert.FromBase64String(s));
                return true;
            }
            catch { return false; }
        }

        static string R(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        static bool TryD(string s, out double v)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        /// <summary>逐字段 Base64 编码；字段内部的 |、冒号、换行、中文均不参与分隔。</summary>
        static string Pack(params string[] fields)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < fields.Length; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(B64(fields[i]));
            }
            return sb.ToString();
        }

        static string[] Unpack(string v, int count)
        {
            if (v == null) return null;
            string[] parts = v.Split('|');
            if (parts.Length != count) return null;
            string[] r = new string[count];
            for (int i = 0; i < count; i++)
            {
                string decoded;
                if (!TryUnB64(parts[i], out decoded)) return null; // 损坏 B64 不得静默变空
                r[i] = decoded;
            }
            return r;
        }

        public static void Save(Doc d, string path)
        {
            SaveAtomic(d, path, Serialize(d));
        }

        internal static string Serialize(Doc d)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(Header);
            sb.AppendLine("active=" + d.Active.ToString(CultureInfo.InvariantCulture));

            WriteBeatmapTabs(sb, d);
            if (d.Beatmaps.Count > 0)
            {
                sb.AppendLine("beatmapactive=" + d.ActiveBeatmap.ToString(CultureInfo.InvariantCulture));
                foreach (BeatmapDoc m in d.Beatmaps)
                {
                    if (m == null) continue;
                    sb.AppendLine("beatmap=" + m.Name);
                    sb.AppendLine("beatmapid=" + m.Id);
                    sb.AppendLine("bmpchart=" + m.ChartPath);
                    if (!string.IsNullOrEmpty(m.ChartText)) sb.AppendLine("bmpcharttext=" + B64(m.ChartText));
                    sb.AppendLine("bmpaudio=" + m.AudioFilename);
                    // 缩放写入 21 级梯级中的毫秒值。
                    double span = BeatmapZoom.SnapSpan(m.ZoomSpanMs);
                    sb.AppendLine("bmpzoom=" + span.ToString("0.####", CultureInfo.InvariantCulture));
                    if (m.DistanceMode) sb.AppendLine("bmpdistance=1");
                    // 节拍细分 / 播放位置 / 播放倍速（协议 v6 §4.2：谱面级信息每次保存都写入）
                    int sub = m.BeatDivisor;
                    if (sub < 0) sub = 1;
                    if (sub > 16) sub = 16;
                    sb.AppendLine("bmpsub=" + sub.ToString(CultureInfo.InvariantCulture));
                    int pos = m.PositionMs < 0 ? 0 : m.PositionMs;
                    sb.AppendLine("bmppos=" + pos.ToString(CultureInfo.InvariantCulture));
                    if (m.Bookmarks.Length != 0)
                        sb.AppendLine("bmpbookmarks=" + string.Join(",", Array.ConvertAll(m.Bookmarks, time => time.ToString("R", CultureInfo.InvariantCulture))));
                    sb.AppendLine("bmpspeed=" + BeatmapDoc.ClampPlaybackSpeed(m.PlaybackSpeed)
                        .ToString("0.###", CultureInfo.InvariantCulture));
                    // T96：基准 BPM（0=自动/未指定）；有谱面每次保存都写，清洗 (0,10000]
                    sb.AppendLine("bmpbpm=" + BeatmapDoc.ClampBaseBpm(m.BaseBpm)
                        .ToString("0.####", CultureInfo.InvariantCulture));
                    // 谱面级预览效果状态。
                    string view = BeatmapDoc.SanitizeControlLayout(m.ControlLayout);
                    if (m.EditorTool != SvMappingTool.SelectEdit) view += ToolSetting + m.EditorTool;
                    sb.AppendLine("bmpctl=" + view);
                    if (m.SvUnsupported)
                    {
                        foreach (string raw in m.SvRawLines)
                            if (!string.IsNullOrEmpty(raw)) sb.AppendLine(raw);
                    }
                    else
                    {
                        if (m.SvLayers.Count > 0 || m.SvMappingGroups.Count > 0 || m.SvFilters.Count > 0
                            || !m.SvBaseVisible || m.UnknownSvLines.Count > 0)
                            WriteSvData(sb, m);
                    }
                }
            }

            foreach (Sheet sh in d.Sheets)
            {
                sb.AppendLine("sheet=" + sh.Name);
                sb.AppendLine("sheetid=" + sh.Id);

                // 一个图案里可以有多个数据表：每个写成一段 table=
                foreach (PatternTable t in sh.Tables)
                {
                    if (t == null) continue;
                    sb.AppendLine("table=" + t.Name);
                    sb.AppendLine("kind=" + (t.Kind == TableKind.Mapping ? "map" : "normal"));
                    sb.AppendLine("tbase=" + t.Base.ToString(t.PreserveLengthPrecision ? "R" : "0.####", CultureInfo.InvariantCulture));
                    if (t.PreserveLengthPrecision) sb.AppendLine("tprecise=1");
                    sb.AppendLine("toffset=" + t.Offset.ToString("0.####", CultureInfo.InvariantCulture));
                    sb.AppendLine("teffects=" + t.Effects.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("tmeter=" + t.Meter.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("thide=" + t.Hide.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("tkeepavg=" + (t.KeepAvg ? "1" : "0"));
                    StringBuilder rows = new StringBuilder();
                    for (int i = 0; i < t.Rows.Count; i++)
                    {
                        if (i > 0) rows.Append(';');
                        if (t.Kind == TableKind.Mapping)
                        {
                            // 映射行：源表名/参数做 Base64（名字里可能有 | ; 等字符）+ 行序 + 规则 id
                            MappingRow r = t.Rows[i] as MappingRow;
                            if (r == null) continue;
                            rows.Append(B64(r.SourceTable))
                                .Append('|').Append(r.SourceRow)
                                .Append('|').Append(r.RuleId)
                                .Append('|').Append(B64(r.Params));
                        }
                        else
                        {
                            NormalRow r = t.Rows[i] as NormalRow;
                            if (r == null) continue;
                            rows.Append(r.Length).Append('|').Append(r.Sv);
                            if (r.Second) rows.Append("|2");
                        }
                    }
                    sb.AppendLine("rows=" + rows);
                    if (t.Kind == TableKind.Normal)
                    {
                        sb.AppendLine("autopos=" + t.AutoPos.ToString(CultureInfo.InvariantCulture));
                        if (t.LastAutoSv != 0)
                        {
                            if (!Finite(t.LastAutoSv) || t.LastAutoSv < 0)
                                throw new InvalidDataException(L.T("自动补齐行的给定 SV 必须是有限正数。", "The fill row's SV must be a finite positive number."));
                            sb.AppendLine("tautosv=" + R(t.LastAutoSv));
                        }
                    }
                }
                sb.AppendLine("tableactive=" + sh.ActiveTable.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("notes=" + B64(sh.Notes));
                sb.AppendLine("split=" + sh.SplitRatio.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("collapsed=" + (sh.ParamsCollapsed ? "1" : "0"));
            }

            return sb.ToString();
        }

        static void SaveAtomic(Doc d, string path, string text)
        {
            string full = System.IO.Path.GetFullPath(path);
            string dir = System.IO.Path.GetDirectoryName(full);
            string name = System.IO.Path.GetFileName(full);
            string temp = System.IO.Path.Combine(dir, name + "." + Guid.NewGuid().ToString("N") + ".tmp");
            string backup = System.IO.Path.Combine(dir, name + "." + Guid.NewGuid().ToString("N") + ".bak");
            bool targetExists = System.IO.File.Exists(full);
            byte[] oldBytes = null;
            FileAttributes oldAttrs = FileAttributes.Normal;
            string oldDacl = null;
            bool tempMade = false;
            try
            {
                if (targetExists)
                {
                    oldAttrs = System.IO.File.GetAttributes(full);
                    if ((oldAttrs & (FileAttributes.ReadOnly | FileAttributes.System |
                                  FileAttributes.Encrypted | FileAttributes.ReparsePoint |
                                  FileAttributes.Compressed | FileAttributes.Offline |
                                  FileAttributes.SparseFile | FileAttributes.Temporary)) != 0)
                        throw new IOException(L.T("目标文件属性不支持安全保存（只读/系统/加密/重解析点/压缩/脱机/稀疏/临时）：", "File attributes prevent a safe save (read-only, system, encrypted, reparse point, compressed, offline, sparse or temporary): ") + full);
                    oldBytes = System.IO.File.ReadAllBytes(full);
                    // MoveFileEx 不保证保留 DACL；捕获明确 Access SDDL（含 protected 状态）。
                    oldDacl = GetDaclSddl(full);
                }

                byte[] bytes = new UTF8Encoding(false).GetBytes(text);
                using (FileStream fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    tempMade = true;
                    fs.Write(bytes, 0, bytes.Length);
                    if (SaveTestDuringWrite != null) SaveTestDuringWrite(temp);
                    fs.Flush(true);
                }
                if (targetExists)
                {
                    EnsureDaclSddl(temp, oldDacl, "temp");
                    FileAttributes copyAttrs = oldAttrs & ~(FileAttributes.ReadOnly | FileAttributes.System |
                        FileAttributes.Encrypted | FileAttributes.ReparsePoint | FileAttributes.Compressed |
                        FileAttributes.Offline | FileAttributes.SparseFile | FileAttributes.Temporary | FileAttributes.Directory);
                    if (copyAttrs != 0) System.IO.File.SetAttributes(temp, copyAttrs);
                }
                if (SaveTestAfterTempWrite != null) SaveTestAfterTempWrite(temp);
                if (SaveTestBeforeCommit != null) SaveTestBeforeCommit(temp, full, backup);

                if (!targetExists)
                {
                    System.IO.File.Move(temp, full);
                }
                else
                {
                    // 事务备份：先复制旧目标（不删除/不移动原文件），再原子替换。
                    System.IO.File.Copy(full, backup, true);
                    EnsureDaclSddl(backup, oldDacl, "backup");
                    FileAttributes backupAttrs = oldAttrs & ~(FileAttributes.ReadOnly | FileAttributes.System |
                        FileAttributes.Encrypted | FileAttributes.ReparsePoint | FileAttributes.Compressed |
                        FileAttributes.Offline | FileAttributes.SparseFile | FileAttributes.Temporary | FileAttributes.Directory);
                    if (backupAttrs != 0) System.IO.File.SetAttributes(backup, backupAttrs);
                    Exception commitError = null;
                    if (SaveTestReplaceOverride != null)
                        commitError = SaveTestReplaceOverride(temp, full, backup);
                    else if (!NativeReplace(temp, full))
                    {
                        int code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                        commitError = new IOException(L.T("原子替换失败，Win32=", "Atomic replacement failed. Win32 error ") + code);
                    }
                    if (commitError != null)
                    {
                        string recovery;
                        bool ok = RecoverAfterCommitFailure(full, backup, oldBytes, out recovery);
                        if (!ok)
                            throw new IOException(L.T("保存提交失败，且无法确认原文件完整；已保留备份：", "Save failed and the original file could not be verified. Backup retained: ") + backup + L.T("；", "; ") + recovery, commitError);
                        throw commitError;
                    }
                    TryDelete(backup);
                }

                d.Path = path;
                d.Dirty = false;
            }
            catch
            {
                if (tempMade) TryDelete(temp);
                throw;
            }
        }

        static string GetDaclSddl(string path)
        {
            System.Security.AccessControl.FileSecurity sec = System.IO.File.GetAccessControl(path,
                System.Security.AccessControl.AccessControlSections.Access);
            return sec.GetSecurityDescriptorSddlForm(
                System.Security.AccessControl.AccessControlSections.Access) ?? "";
        }

        static void EnsureDaclSddl(string target, string sddl, string label)
        {
            if (string.IsNullOrEmpty(sddl))
                throw new IOException(L.T("目标 DACL 为空，无法安全复制（", "The destination has no DACL to copy safely (") + label + L.T("）", ")"));
            string current = GetDaclSddl(target);
            if (string.Equals(current, sddl, StringComparison.Ordinal)) return;

            // 关键：复用 GetAccessControl 返回的对象在 .NET Framework 可能因未标脏而 no-op；
            // 每次都用新 FileSecurity 从明确 SDDL 重新设置，保留 protected 状态。
            System.Security.AccessControl.FileSecurity sec =
                new System.Security.AccessControl.FileSecurity();
            sec.SetSecurityDescriptorSddlForm(sddl,
                System.Security.AccessControl.AccessControlSections.Access);
            System.IO.File.SetAccessControl(target, sec);
            string after = GetDaclSddl(target);
            if (!string.Equals(after, sddl, StringComparison.Ordinal))
                throw new IOException(L.T("DACL 复制后不一致（", "The copied DACL does not match (") + label + L.T("）", ")"));
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            SetLastError = true)]
        static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

        static bool NativeReplace(string temp, string target)
        {
            // MOVEFILE_REPLACE_EXISTING (1) | MOVEFILE_WRITE_THROUGH (8)
            return MoveFileEx(temp, target, 1 | 8);
        }

        static bool RecoverAfterCommitFailure(string target, string backup, byte[] oldBytes, out string diagnostic)
        {
            diagnostic = "";
            try
            {
                bool targetExists = System.IO.File.Exists(target);
                bool backupExists = System.IO.File.Exists(backup);
                if (!targetExists)
                {
                    if (!backupExists || oldBytes == null ||
                        !SameBytes(System.IO.File.ReadAllBytes(backup), oldBytes))
                    {
                        diagnostic = L.T("目标缺失且没有可验证的事务备份；需人工恢复，备份保留：", "Destination missing and no verified transaction backup. Check manually. Backup path: ") + (backupExists ? backup : L.T("(不存在)", "(missing)"));
                        return false;
                    }
                    try
                    {
                        System.IO.File.Move(backup, target);
                        if (!SameBytes(System.IO.File.ReadAllBytes(target), oldBytes))
                        {
                            diagnostic = L.T("备份已移回但内容与旧内容不一致；需人工核对", "The restored backup differs from the original. Check the file manually.");
                            return false;
                        }
                        return true;
                    }
                    catch (Exception ex)
                    {
                        diagnostic = L.T("备份移回失败（目标可能被并发重建）；备份保留：", "Could not restore the backup. Another process may have recreated the file. Backup retained: ") + backup + L.T("；", "; ") + ex.Message;
                        return false;
                    }
                }

                if (oldBytes != null && SameBytes(System.IO.File.ReadAllBytes(target), oldBytes))
                {
                    if (backupExists) TryDelete(backup);
                    return true;
                }

                // 目标存在但已不是启动时旧内容：可能是另一实例成功保存的新内容。
                // 不自动用 backup 覆盖未知来源的更新；保留 target 与 backup，报告冲突。
                diagnostic = L.T("目标已被其他实例更新；保留当前 target 和事务备份，未自动回滚：", "Another instance updated the destination. Current file and backup retained: ")
                    + (backupExists ? backup : L.T("(备份不存在)", "(backup missing)"));
                return false;
            }
            catch (Exception ex)
            {
                diagnostic = L.T("恢复异常：", "Recovery failed: ") + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static void TryDelete(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return;
                FileAttributes a = System.IO.File.GetAttributes(path);
                if ((a & FileAttributes.ReadOnly) != 0)
                    System.IO.File.SetAttributes(path, a & ~FileAttributes.ReadOnly);
                System.IO.File.Delete(path);
            }
            catch { /* cleanup best-effort, never mask original error */ }
        }

        static double[] ReadBookmarks(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > BeatmapDoc.MaxBookmarks * 32) return new double[0];
            var sorted = new SortedSet<double>();
            foreach (string token in value.Split(','))
            {
                double time;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out time) &&
                    time >= 0 && time <= int.MaxValue) sorted.Add(time);
                if (sorted.Count >= BeatmapDoc.MaxBookmarks) break;
            }
            var times = new double[sorted.Count];
            sorted.CopyTo(times);
            return times;
        }

        static List<BeatmapTabRef> CreateBeatmapTabs(Doc d)
        {
            return d.Beatmaps.Where(bm => bm != null)
                .Select(bm => new BeatmapTabRef(bm.Id, bm.Name, bm.ChartPath)).ToList();
        }

        static void ValidateBeatmapTabs(Doc d, List<BeatmapTabRef> tabs)
        {
            if (tabs.Count > MaxBeatmapTabs)
                throw new InvalidDataException(L.T("谱面页签数量超出项目格式上限。", "Too many beatmap tabs for this project format."));
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (BeatmapTabRef tab in tabs)
            {
                if (tab == null || !ids.Add(tab.BeatmapId) || d.FindBeatmapById(tab.BeatmapId) == null)
                    throw new InvalidDataException(L.T("谱面页签引用重复或对应的谱面不存在。", "A beatmap tab reference is duplicated or points to a missing beatmap."));
            }
        }

        static int ClampTabIndex(int index, int count)
        {
            return Math.Max(0, Math.Min(count - 1, index));
        }

        static void WriteBeatmapTabs(StringBuilder sb, Doc d)
        {
            bool hasTabs = d.BeatmapTabs.Count > 0;
            List<BeatmapTabRef> tabs = hasTabs ? d.BeatmapTabs : CreateBeatmapTabs(d);
            if (tabs.Count == 0) return;
            ValidateBeatmapTabs(d, tabs);
            int active = ClampTabIndex(hasTabs ? d.ActiveBeatmapTab : d.ActiveBeatmap, tabs.Count);
            List<string> fields = new List<string>
            {
                "1", tabs.Count.ToString(CultureInfo.InvariantCulture), active.ToString(CultureInfo.InvariantCulture)
            };
            foreach (BeatmapTabRef tab in tabs)
            {
                fields.Add(tab.BeatmapId);
                fields.Add(tab.Name);
                fields.Add(tab.Path);
            }
            sb.AppendLine("beatmaptabs=" + Pack(fields.ToArray()));
        }

        static void ReadBeatmapTabs(Doc d, string value)
        {
            string[] fields = value.Split('|');
            string version, countText, activeText;
            int count, active;
            if (fields.Length < 3 || !TryUnB64(fields[0], out version) || version != "1"
                || !TryUnB64(fields[1], out countText)
                || !int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out count)
                || count > MaxBeatmapTabs || fields.Length != 3 + count * 3
                || !TryUnB64(fields[2], out activeText)
                || !int.TryParse(activeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out active))
                throw new InvalidDataException(L.T("谱面页签记录损坏或版本不支持。", "Invalid or unsupported beatmap tab record."));
            for (int i = 3; i < fields.Length; i += 3)
            {
                string id, name, path;
                if (!TryUnB64(fields[i], out id) || string.IsNullOrEmpty(id)
                    || !TryUnB64(fields[i + 1], out name) || !TryUnB64(fields[i + 2], out path))
                    throw new InvalidDataException(L.T("谱面页签记录损坏。", "Invalid beatmap tab record."));
                d.BeatmapTabs.Add(new BeatmapTabRef(id, name, path));
            }
            d.ActiveBeatmapTab = ClampTabIndex(active, count);
        }

        static void WriteSvData(StringBuilder sb, BeatmapDoc m)
        {
            sb.AppendLine("bmpsv=" + SvDataVersion.ToString(CultureInfo.InvariantCulture));
            if (!m.SvBaseVisible) sb.AppendLine("bmpsvbase=0");
            foreach (SvFilterData filter in m.SvFilters)
            {
                SvFilterSettings settings = filter.Settings;
                sb.AppendLine("bmpsvfilter=" + Pack(filter.Id, R(filter.StartMs), R(filter.EndMs),
                    R(settings.Multiplier), FilterInt(settings.SampleSet), FilterInt(settings.SampleIndex),
                    FilterInt(settings.Volume),
                    !settings.Kiai.HasValue ? "" : settings.Kiai.Value ? "1" : "0",
                    settings.IncludeLnTail ? "1" : "0"));
            }
            foreach (SvMappingGroupData group in m.SvMappingGroups)
            {
                if (group == null) continue;
                string row = group.Kind == SvMappingGroupKind.Source
                    ? Pack(group.Id, group.SourceSheetId, group.Name)
                    : Pack(group.Id, "", group.Name, group.Kind == SvMappingGroupKind.Composite ? "composite" : "missing");
                sb.AppendLine("bmpsvgroup=" + row);
            }
            foreach (SvLayerTrack track in SvLayerTrack.Collect(m.SvLayers))
            {
                if (!track.IsGroup) continue;
                var fields = new string[track.Count + 2];
                fields[0] = track.Id;
                fields[1] = m.SvLayers[track.Start].TrackGroupName;
                for (int i = 0; i < track.Count; i++) fields[i + 2] = m.SvLayers[track.Start + i].Id;
                sb.AppendLine("bmpsvtrackgroup=" + Pack(fields));
            }
            foreach (SvLayerData layer in m.SvLayers)
            {
                if (layer == null) continue;
                sb.AppendLine("bmpsvl=" + Pack(layer.Id, layer.Name,
                    layer.Order.ToString(CultureInfo.InvariantCulture),
                    layer.Visible ? "1" : "0",
                    ((int)layer.DefaultRule).ToString(CultureInfo.InvariantCulture)));
                foreach (SvBarData bar in layer.Bars)
                {
                    if (bar == null) continue;
                    sb.AppendLine("bmpsvb=" + Pack(bar.Id, bar.LayerId, bar.SourceSheetId,
                        R(bar.StartMs), R(bar.EndMs), bar.Detached ? "1" : "0",
                        bar.RuleOverride.HasValue ? ((int)bar.RuleOverride.Value).ToString(CultureInfo.InvariantCulture) : "",
                        bar.Detached && bar.Snapshot != null ? R(bar.Snapshot.BaseSpeed) : ""));
                    // 先写当前值，避免保全的损坏行覆盖编辑后的值。
                    sb.AppendLine("bmpsvmap=" + Pack(bar.Id, bar.MappingGroupId, bar.RemarkName,
                        bar.Participates ? "1" : "0"));
                    if (bar.Detached && bar.Snapshot != null)
                    {
                        for (int i = 0; i < bar.Snapshot.Segments.Count; i++)
                        {
                            SvSegmentData s = bar.Snapshot.Segments[i];
                            if (s == null) continue;
                            sb.AppendLine("bmpsvseg=" + Pack(bar.Id, i.ToString(CultureInfo.InvariantCulture),
                                R(s.Ratio), R(s.Sv),
                                ((int)s.Kind).ToString(CultureInfo.InvariantCulture),
                                s.Order.ToString(CultureInfo.InvariantCulture)));
                        }
                    }
                }
                foreach (SvBatchMappingData batch in layer.Batches)
                {
                    if (batch == null) continue;
                    sb.AppendLine((batch.IsCompound ? "bmpsvcompound=" : "bmpsvbatch=") + Pack(batch.Id, layer.Id, batch.SourceSheetId, batch.MappingGroupId,
                        batch.Name, R(batch.StartMs), R(batch.EndMs), batch.Participates ? "1" : "0",
                        batch.Members.Count.ToString(CultureInfo.InvariantCulture)));
                    sb.AppendLine("bmpsvbatchsettings=" + PackSvBatchSettings(batch.Id, batch.Settings));
                    if (batch.IsCompound)
                    {
                        SvGradientSettings gradient = batch.Gradient;
                        sb.AppendLine("bmpsvgradient=" + Pack(batch.Id, "1", R(gradient.Power),
                            ((int)gradient.Before).ToString(CultureInfo.InvariantCulture),
                            ((int)gradient.After).ToString(CultureInfo.InvariantCulture),
                            gradient.Keys.Count.ToString(CultureInfo.InvariantCulture)));
                        foreach (SvGradientKey key in gradient.Keys)
                            sb.AppendLine("bmpsvgradientkey=" + Pack(batch.Id,
                                key.Index.ToString(CultureInfo.InvariantCulture), key.SourceSheetId));
                    }
                    foreach (SvBarData member in batch.Members)
                    {
                        if (member == null) continue;
                        sb.AppendLine("bmpsvbatchmember=" + Pack(batch.Id, member.Id, R(member.StartMs), R(member.EndMs),
                            member.RuleOverride.HasValue
                                ? ((int)member.RuleOverride.Value).ToString(CultureInfo.InvariantCulture) : ""));
                    }
                }
            }
            foreach (string raw in m.UnknownSvLines)
                if (!string.IsNullOrEmpty(raw)) sb.AppendLine(raw);
        }

        static bool TryReadSvData(BeatmapDoc m, out string error)
        {
            int version = 0;
            foreach (string line in m.SvRawLines)
            {
                const string prefix = "bmpsv=";
                if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (version != 0 || !int.TryParse(line.Substring(prefix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out version) || version < 1 || version > SvDataVersion)
                {
                    error = L.T("不支持的 SV 版本记录：", "Unsupported SV version record: ") + line;
                    return false;
                }
            }

            // P068 按功能选择版本号。用版本验证字段，所有合法字段走同一解析路径。
            foreach (string line in m.SvRawLines)
            {
                int separator = line.IndexOf('=');
                string key = line.Substring(0, separator);
                string value = line.Substring(separator + 1);
                if (key == "bmpsv") continue;
                if (RequiredSvVersion(key, value) > version)
                {
                    error = L.T("SV 记录与版本不匹配：", "SV record does not match the declared version: ") + key;
                    return false;
                }
                LoadSvData(m, key, value, line);
            }
            LoadSvMappingData(m);
            LoadSvTrackGroups(m);
            return TryLoadSvBatchData(m, out error) && TryLoadSvFilters(m, out error);
        }

        static int RequiredSvVersion(string key, string value)
        {
            switch (key)
            {
                case "bmpsvl":
                case "bmpsvb":
                case "bmpsvseg":
                case "bmpsvtrackgroup": return 1;
                case "bmpsvgroup": return value.Count(c => c == '|') == 3 ? 5 : 2;
                case "bmpsvmap": return 2;
                case "bmpsvbatch":
                case "bmpsvbatchmember":
                case "bmpsvbatchsettings": return 3;
                case "bmpsvcompound":
                case "bmpsvgradient":
                case "bmpsvgradientkey": return 4;
                case "bmpsvfilter": return 6;
                default: return 0;
            }
        }

        static void LoadSvData(BeatmapDoc m, string k, string v, string rawLine)
        {
            if (k == "bmpsvgroup" || k == "bmpsvmap" || k == "bmpsvtrackgroup" || k == "bmpsvfilter"
                || k == "bmpsvbatch" || k == "bmpsvbatchmember" || k == "bmpsvbatchsettings"
                || k == "bmpsvcompound" || k == "bmpsvgradient" || k == "bmpsvgradientkey")
            {
                // 读完整个谱面块后按组、条顺序解析，保留无法归属的原行。
                m.UnknownSvLines.Add(rawLine);
                return;
            }
            if (k == "bmpsvbase")
            {
                // 仅隐藏状态写 0。
                m.SvBaseVisible = v.Trim() != "0";
                return;
            }
            if (k == "bmpsvl")
            {
                string[] f = Unpack(v, 5);
                int order, rule;
                SvLayerData layer;
                if (f == null || f[0].Length == 0
                    || !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out order) || order < 0
                    || (f[3] != "0" && f[3] != "1")
                    || !int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out rule)
                    || (rule != 0 && rule != 1 && rule != 2))
                {
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("损坏的 bmpsvl 已保留原行", "Invalid bmpsvl record; original line retained"));
                    return;
                }
                layer = new SvLayerData(f[0], f[1], order, f[3] == "1", (SvRuleKind)rule);
                m.SvLayers.Add(layer);
                return;
            }
            if (k == "bmpsvb")
            {
                string[] f = Unpack(v, 8);
                SvLayerData layer = null;
                double start, end, baseSpeed;
                if (f == null || f[0].Length == 0 || f[1].Length == 0 || f[2].Length == 0
                    || (f[5] != "0" && f[5] != "1")
                    || !TryD(f[3], out start) || !TryD(f[4], out end)
                    || !Finite(start) || !Finite(end) || start < 0 || !(end > start))
                {
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("损坏的 bmpsvb 已保留原行", "Invalid bmpsvb record; original line retained"));
                    return;
                }
                for (int i = m.SvLayers.Count - 1; i >= 0; i--)
                    if (m.SvLayers[i] != null && m.SvLayers[i].Id == f[1]) { layer = m.SvLayers[i]; break; }
                if (layer == null)
                {
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("bmpsvb 的 layerId 不存在，已保留原行", "Missing bmpsvb layer ID; original line retained"));
                    return;
                }
                SvBarData bar = new SvBarData(f[0], f[1], f[2], start, end);
                bar.Detached = f[5] == "1";
                if (!bar.Detached && f[7].Length > 0)
                {
                    // 非脱离条不应带 baseR（否则保存时不会写 seg，重存会静默丢段）。
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("非 Detached bmpsvb 携带 baseR，已保留原行且不建条", "Linked bmpsvb unexpectedly specifies baseR; original line retained, mapping omitted"));
                    return;
                }
                int rule;
                if (f[6].Length > 0)
                {
                    if (!int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out rule)
                        || rule < 0 || rule > 2)
                    {
                        m.UnknownSvLines.Add(rawLine);
                        m.SvDiagnostics.Add(L.T("bmpsvb 的 ruleOverride 非法，已保留原行", "Invalid ruleOverride in bmpsvb; original line retained"));
                        return;
                    }
                    bar.RuleOverride = (SvRuleKind)rule;
                }
                if (f[7].Length > 0 && TryD(f[7], out baseSpeed) && Finite(baseSpeed) && baseSpeed > 0)
                    bar.Snapshot = new SvDetachedSnapshot(baseSpeed, new List<SvSegmentData>());
                else if (bar.Detached)
                {
                    // Detached 必须有合法 base；缺失/非法时保留原行诊断，不伪造 0。
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("Detached bmpsvb 缺少/非法 baseR，已保留原行", "Missing or invalid baseR in detached bmpsvb; original line retained"));
                    return;
                }
                layer.Bars.Add(bar);
                return;
            }
            if (k == "bmpsvseg")
            {
                string[] f = Unpack(v, 6);
                double ratio, sv;
                int seq, kind, order;
                if (f == null || f[0].Length == 0 || !TryD(f[2], out ratio) || !TryD(f[3], out sv)
                    || !Finite(ratio) || !Finite(sv) || ratio <= 0 || sv <= 0
                    || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq) || seq < 0
                    || !int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out kind)
                    || (kind != 0 && kind != 1 && kind != 2)
                    || !int.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out order) || order < 1)
                {
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("损坏的 bmpsvseg 已保留原行", "Invalid bmpsvseg; original line retained"));
                    return;
                }
                SvBarData bar = null;
                for (int li = 0; li < m.SvLayers.Count && bar == null; li++)
                    if (m.SvLayers[li] != null)
                        for (int bi = 0; bi < m.SvLayers[li].Bars.Count; bi++)
                            if (m.SvLayers[li].Bars[bi] != null && m.SvLayers[li].Bars[bi].Id == f[0])
                            { bar = m.SvLayers[li].Bars[bi]; break; }
                if (bar == null || bar.Snapshot == null)
                {
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("bmpsvseg 找不到 bar/快照，已保留原行", "Could not find mapping or snapshot for bmpsvseg; original line retained"));
                    return;
                }
                if (!bar.Detached)
                {
                    m.UnknownSvLines.Add(rawLine);
                    m.SvDiagnostics.Add(L.T("非 Detached bar 的 bmpsvseg，已保留原行且不建快照", "Segment on a linked mapping; original line retained, snapshot omitted"));
                    return;
                }
                bar.Snapshot = new SvDetachedSnapshot(bar.Snapshot.BaseSpeed, AppendSegment(bar.Snapshot, new SvSegmentData(ratio, sv, (RowKind)kind, order)));
                return;
            }
            m.UnknownSvLines.Add(rawLine);
            m.SvDiagnostics.Add(L.T("未知 SV 扩展键已保留：", "Unknown SV extension key retained: ") + k);
        }

        static bool TryLoadSvFilters(BeatmapDoc map, out string error)
        {
            error = "";
            const string key = "bmpsvfilter=";
            var filters = new List<SvFilterData>();
            var remaining = new List<string>();
            foreach (string line in map.UnknownSvLines)
            {
                if (!line.StartsWith(key, StringComparison.Ordinal))
                { remaining.Add(line); continue; }
                string[] fields = Unpack(line.Substring(key.Length), 9);
                double start, end, multiplier;
                int? set, index, volume;
                if (fields == null || !TryD(fields[1], out start) || !TryD(fields[2], out end)
                    || !TryD(fields[3], out multiplier) || !TryFilterInt(fields[4], out set)
                    || !TryFilterInt(fields[5], out index) || !TryFilterInt(fields[6], out volume)
                    || (fields[7] != "" && fields[7] != "0" && fields[7] != "1")
                    || (fields[8] != "0" && fields[8] != "1"))
                { error = L.T("滤镜记录损坏", "Invalid filter record"); return false; }
                bool? kiai = fields[7].Length == 0 ? (bool?)null : fields[7] == "1";
                filters.Add(new SvFilterData(fields[0], start, end,
                    new SvFilterSettings(multiplier, set, index, volume, kiai, fields[8] == "1")));
            }
            List<SvFilterData> ordered;
            if (!SvFilterData.TryOrder(filters, out ordered, out error)) return false;
            map.SvFilters = ordered;
            map.UnknownSvLines = remaining;
            return true;
        }

        static bool TryFilterInt(string field, out int? value)
        {
            value = null;
            if (field.Length == 0) return true;
            int number;
            if (!int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out number)) return false;
            value = number;
            return true;
        }

        static string FilterInt(int? value)
        {
            return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "";
        }

        static void LoadSvMappingData(BeatmapDoc m)
        {
            if (m.UnknownSvLines.Count == 0) return;
            Dictionary<string, SvMappingGroupData> groups =
                new Dictionary<string, SvMappingGroupData>(StringComparer.Ordinal);
            List<string> remaining = new List<string>();
            foreach (string line in m.UnknownSvLines)
            {
                const string prefix = "bmpsvgroup=";
                if (!line.StartsWith(prefix, StringComparison.Ordinal))
                { remaining.Add(line); continue; }
                string value = line.Substring(prefix.Length);
                string[] f = Unpack(value, 3);
                SvMappingGroupKind kind = SvMappingGroupKind.Source;
                if (f == null)
                {
                    f = Unpack(value, 4);
                    if (f != null && f[1].Length == 0 && f[3] == "composite") kind = SvMappingGroupKind.Composite;
                    else if (f != null && f[1].Length == 0 && f[3] == "missing") kind = SvMappingGroupKind.Missing;
                    else f = null;
                }
                if (f == null || f[0].Length == 0 || string.IsNullOrWhiteSpace(f[2]) || groups.ContainsKey(f[0]))
                {
                    remaining.Add(line);
                    m.SvDiagnostics.Add(L.T("损坏或重复的 bmpsvgroup 已保留原行", "Invalid or duplicate bmpsvgroup; original line retained"));
                    continue;
                }
                SvMappingGroupData group = new SvMappingGroupData(f[0], f[1], f[2]) { Kind = kind };
                groups.Add(group.Id, group);
                m.SvMappingGroups.Add(group);
            }

            Dictionary<string, SvBarData> bars = null;
            HashSet<string> mapped = new HashSet<string>(StringComparer.Ordinal);
            m.UnknownSvLines.Clear();
            foreach (string line in remaining)
            {
                const string prefix = "bmpsvmap=";
                if (!line.StartsWith(prefix, StringComparison.Ordinal))
                {
                    m.UnknownSvLines.Add(line);
                    continue;
                }
                if (bars == null) bars = IndexSvBars(m.SvLayers);
                string[] f = Unpack(line.Substring(prefix.Length), 4);
                SvBarData bar;
                SvMappingGroupData group;
                if (f == null || (f[3] != "0" && f[3] != "1")
                    || !bars.TryGetValue(f[0], out bar) || bar == null
                    || !mapped.Add(f[0]))
                {
                    m.UnknownSvLines.Add(line);
                    m.SvDiagnostics.Add(L.T("损坏、重复或找不到长条的 bmpsvmap 已保留原行", "Invalid, duplicate or orphan bmpsvmap; original line retained"));
                    continue;
                }
                bar.RemarkName = f[2];
                bar.Participates = f[3] == "1";
                if (f[1].Length == 0) continue;
                if (groups.TryGetValue(f[1], out group) && group.Accepts(bar))
                    bar.MappingGroupId = group.Id;
                else
                {
                    m.UnknownSvLines.Add(line);
                    m.SvDiagnostics.Add(L.T("bmpsvmap 的映射子组不存在或来源不一致，已保留原行", "Missing mapping subgroup or mismatched source in bmpsvmap; original line retained"));
                }
            }
        }

        sealed class PendingSvBatch
        {
            public SvLayerData Layer;
            public string[] Fields;
            public double Start;
            public double End;
            public int MemberCount;
            public SvBatchSettings Settings;
            public bool IsCompound;
            public double Power;
            public SvGradientEdgeMode Before, After;
            public int GradientKeyCount;
            public readonly List<SvGradientKey> GradientKeys = new List<SvGradientKey>();
            public readonly List<SvBarData> Members = new List<SvBarData>();
        }

        static void LoadSvTrackGroups(BeatmapDoc m)
        {
            const string prefix = "bmpsvtrackgroup=";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (SvLayerData layer in m.SvLayers) ids.Add(layer.Id);
            m.UnknownSvLines.RemoveAll(line =>
            {
                if (!line.StartsWith(prefix, StringComparison.Ordinal)) return false;
                string value = line.Substring(prefix.Length);
                int count = 1;
                foreach (char c in value) if (c == '|') count++;
                string[] fields = count >= 4 && count - 2 <= m.SvLayers.Count ? Unpack(value, count) : null;
                if (fields != null && fields[0].StartsWith("layergroup:", StringComparison.Ordinal)
                    && fields[1].Trim().Length > 0 && !ids.Contains(fields[0]))
                {
                    int start = m.SvLayers.FindIndex(layer => layer.Id == fields[2]);
                    int size = count - 2;
                    bool valid = start >= 0 && size <= m.SvLayers.Count - start;
                    for (int i = 0; valid && i < size; i++)
                        valid = m.SvLayers[start + i].Id == fields[i + 2] && m.SvLayers[start + i].TrackGroupId.Length == 0;
                    if (valid)
                    {
                        for (int i = 0; i < size; i++)
                        {
                            m.SvLayers[start + i].TrackGroupId = fields[0];
                            m.SvLayers[start + i].TrackGroupName = fields[1];
                        }
                        ids.Add(fields[0]);
                        return true;
                    }
                }
                m.SvDiagnostics.Add(L.T("图层组记录无效，保留原行并显示原图层", "Invalid layer group; original record retained and original layers shown"));
                return false;
            });
        }

        static bool TryLoadSvBatchData(BeatmapDoc m, out string error)
        {
            error = "";
            if (m.UnknownSvLines.Count == 0) return true;
            const string batchKey = "bmpsvbatch=";
            const string compoundKey = "bmpsvcompound=";
            const string memberKey = "bmpsvbatchmember=";
            const string settingsKey = "bmpsvbatchsettings=";
            const string gradientKey = "bmpsvgradient=";
            const string gradientRow = "bmpsvgradientkey=";
            Dictionary<string, SvLayerData> layers = new Dictionary<string, SvLayerData>(StringComparer.Ordinal);
            foreach (SvLayerData layer in m.SvLayers)
                layers[layer.Id] = layers.ContainsKey(layer.Id) ? null : layer;
            Dictionary<string, PendingSvBatch> batches = new Dictionary<string, PendingSvBatch>(StringComparer.Ordinal);
            List<PendingSvBatch> ordered = new List<PendingSvBatch>();
            foreach (string line in m.UnknownSvLines)
            {
                bool compound = line.StartsWith(compoundKey, StringComparison.Ordinal);
                if (!compound && !line.StartsWith(batchKey, StringComparison.Ordinal)) continue;
                string[] f = Unpack(line.Substring(compound ? compoundKey.Length : batchKey.Length), 9);
                SvLayerData layer;
                double start, end;
                int count;
                if (f == null || f[0].Length == 0 || batches.ContainsKey(f[0])
                    || !layers.TryGetValue(f[1], out layer) || layer == null
                    || !TryD(f[5], out start) || !TryD(f[6], out end)
                    || (f[7] != "0" && f[7] != "1")
                    || !int.TryParse(f[8], NumberStyles.None, CultureInfo.InvariantCulture, out count))
                { error = L.T("批量父条记录损坏、重复或所属图层不明确", "Invalid or duplicate batch mapping, or ambiguous parent layer"); return false; }
                var batch = new PendingSvBatch { Layer = layer, Fields = f, Start = start, End = end, MemberCount = count, IsCompound = compound };
                batches.Add(f[0], batch);
                ordered.Add(batch);
            }

            List<string> remaining = new List<string>();
            foreach (string line in m.UnknownSvLines)
            {
                if (line.StartsWith(batchKey, StringComparison.Ordinal)) continue;
                if (line.StartsWith(compoundKey, StringComparison.Ordinal)) continue;
                if (line.StartsWith(gradientKey, StringComparison.Ordinal))
                {
                    if (!TryLoadGradient(line.Substring(gradientKey.Length), batches, out error)) return false;
                    continue;
                }
                if (line.StartsWith(gradientRow, StringComparison.Ordinal))
                {
                    string[] keyFields = Unpack(line.Substring(gradientRow.Length), 3);
                    PendingSvBatch owner;
                    int index;
                    if (keyFields == null || !batches.TryGetValue(keyFields[0], out owner) || !owner.IsCompound
                        || !int.TryParse(keyFields[1], NumberStyles.None, CultureInfo.InvariantCulture, out index)
                        || index >= owner.MemberCount || owner.GradientKeys.Count >= owner.MemberCount)
                    { error = L.T("关键 SV 数据损坏或父条不存在", "Invalid key SV or missing parent"); return false; }
                    owner.GradientKeys.Add(new SvGradientKey(index, keyFields[2]));
                    continue;
                }
                if (line.StartsWith(settingsKey, StringComparison.Ordinal))
                {
                    if (!TryLoadSvBatchSettings(line.Substring(settingsKey.Length), batches, out error)) return false;
                    continue;
                }
                if (!line.StartsWith(memberKey, StringComparison.Ordinal)) { remaining.Add(line); continue; }
                string[] f = Unpack(line.Substring(memberKey.Length), 5);
                PendingSvBatch batch;
                double start, end;
                int rule = -1;
                if (f == null || !batches.TryGetValue(f[0], out batch)
                    || batch.Members.Count >= batch.MemberCount
                    || !TryD(f[2], out start) || !TryD(f[3], out end)
                    || (f[4].Length > 0 && (!int.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out rule)
                        || rule > 2)))
                { error = L.T("批量成员记录损坏、超量或父条不存在", "Invalid batch member, too many members, or missing parent"); return false; }
                var member = new SvBarData(f[1], batch.Layer.Id, batch.Fields[2], start, end);
                if (rule >= 0) member.RuleOverride = (SvRuleKind)rule;
                batch.Members.Add(member);
            }
            foreach (PendingSvBatch pending in ordered)
            {
                string[] f = pending.Fields;
                if (pending.MemberCount != pending.Members.Count)
                { error = L.T("批量父条成员数量不一致：", "Batch member count mismatch: ") + f[0]; return false; }
                if (pending.Settings == null)
                { error = L.T("生成映射缺少配方：", "Generated mapping is missing its recipe: ") + f[0]; return false; }
                SvGradientSettings gradient = null;
                if (pending.IsCompound)
                {
                    if (pending.GradientKeyCount < 2 || pending.GradientKeyCount != pending.GradientKeys.Count)
                    { error = L.T("复合条渐变配方缺失或关键 SV 数量不一致：", "Missing composite gradient recipe or mismatched key SV count: ") + f[0]; return false; }
                    gradient = new SvGradientSettings(pending.Power, pending.Before, pending.After, pending.GradientKeys);
                }
                pending.Layer.Batches.Add(new SvBatchMappingData(f[0], f[4], f[2], f[3],
                    pending.Start, pending.End, f[7] == "1", pending.Members, pending.Settings, gradient));
            }
            if (ordered.Count > 0)
            {
                SvModelValidation validation = SvDocumentValidation.Validate(m.SvLayers);
                SvDocumentValidation.ValidateMappingGroups(m.SvLayers, m.SvMappingGroups, validation);
                if (!validation.IsValid) { error = validation.ToString(); return false; }
            }
            m.UnknownSvLines = remaining;
            return true;
        }

        static bool TryLoadGradient(string value, Dictionary<string, PendingSvBatch> batches, out string error)
        {
            error = "";
            string[] fields = Unpack(value, 6);
            PendingSvBatch batch;
            double power;
            int before, after, count;
            if (fields == null || fields[1] != "1" || !batches.TryGetValue(fields[0], out batch)
                || !batch.IsCompound || batch.GradientKeyCount != 0 || !TryD(fields[2], out power)
                || !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out before) || before > 1
                || !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out after) || after > 1
                || !int.TryParse(fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out count)
                || count < 2 || count > batch.MemberCount)
            { error = L.T("复合条渐变配方损坏、重复或版本未知", "Invalid, duplicate or unsupported composite gradient recipe"); return false; }
            batch.Power = power;
            batch.Before = (SvGradientEdgeMode)before;
            batch.After = (SvGradientEdgeMode)after;
            batch.GradientKeyCount = count;
            return true;
        }
        static string PackSvBatchSettings(string id, SvBatchSettings settings)
        {
            return Pack(id, "4",
                settings.UseNotes ? "1" : "0", settings.UseBeatGrid ? "1" : "0", settings.IncludeLnEnds ? "1" : "0",
                "0",
                ((int)settings.Mode).ToString(CultureInfo.InvariantCulture),
                ((int)settings.LengthUnit).ToString(CultureInfo.InvariantCulture), R(settings.Length),
                settings.BeatGridMask.ToString(CultureInfo.InvariantCulture),
                settings.HeadPeriodPoints.ToString(CultureInfo.InvariantCulture),
                settings.UseMillisecondPeriod ? "1" : "0", R(settings.HeadPeriodMs),
                settings.SnapToNote ? "1" : "0", R(settings.SnapToleranceMs),
                settings.TailCandidateOffset.ToString(CultureInfo.InvariantCulture), R(settings.TailCorrection),
                settings.InactiveLength.HasValue ? R(settings.InactiveLength.Value) : "",
                settings.UseBookmarks ? "1" : "0", settings.NoteChordMask.HasValue
                    ? settings.NoteChordMask.Value.ToString(CultureInfo.InvariantCulture) : "");
        }

        static bool TryLoadSvBatchSettings(string value, Dictionary<string, PendingSvBatch> batches, out string error)
        {
            error = "";
            string[] f = Unpack(value, 20) ?? Unpack(value, 18) ?? Unpack(value, 17);
            PendingSvBatch batch;
            int mode, unit;
            double length;
            if (f == null || f[1] != (f.Length == 20 ? "4" : f.Length == 18 ? "3" : "2")
                || !batches.TryGetValue(f[0], out batch) || batch.Settings != null
                || (f[2] != "0" && f[2] != "1") || (f[3] != "0" && f[3] != "1") || (f[4] != "0" && f[4] != "1")
                || f[5] != "0"
                || !int.TryParse(f[6], NumberStyles.None, CultureInfo.InvariantCulture, out mode)
                || !int.TryParse(f[7], NumberStyles.None, CultureInfo.InvariantCulture, out unit)
                || !TryD(f[8], out length))
            { error = L.T("批量设置记录损坏、重复或版本未知", "Invalid, duplicate or unsupported batch settings"); return false; }
            var settings = new SvBatchSettings
            {
                UseNotes = f[2] == "1",
                IncludeLnEnds = f[4] == "1",
                Mode = (SvBatchRuleMode)mode,
                LengthUnit = (SvBatchLengthUnit)unit,
                Length = length,
                UseMillisecondPeriod = f[11] == "1",
                SnapToNote = f[13] == "1"
            };
            if (!int.TryParse(f[9], NumberStyles.None, CultureInfo.InvariantCulture, out settings.BeatGridMask)
                || settings.UseBeatGrid != (f[3] == "1")
                || !int.TryParse(f[10], NumberStyles.None, CultureInfo.InvariantCulture, out settings.HeadPeriodPoints)
                || (f[11] != "0" && f[11] != "1") || !TryD(f[12], out settings.HeadPeriodMs)
                || (f[13] != "0" && f[13] != "1") || !TryD(f[14], out settings.SnapToleranceMs)
                || !int.TryParse(f[15], NumberStyles.None, CultureInfo.InvariantCulture, out settings.TailCandidateOffset)
                || !TryD(f[16], out settings.TailCorrection))
            { error = L.T("周期批量设置记录损坏", "Invalid periodic batch settings"); return false; }
            if (f.Length == 18 || (f.Length == 20 && f[17].Length > 0))
            {
                double inactiveLength;
                if (!TryD(f[17], out inactiveLength)) { error = L.T("另一单位的固定长度记录损坏", "Invalid fixed length in the other unit"); return false; }
                settings.InactiveLength = inactiveLength;
            }
            if (f.Length == 20)
            {
                int mask;
                if (f[18] != "0" && f[18] != "1")
                { error = L.T("书签候选设置记录损坏", "Invalid bookmark candidate settings"); return false; }
                settings.UseBookmarks = f[18] == "1";
                if (f[19].Length > 0)
                {
                    if (!int.TryParse(f[19], NumberStyles.None, CultureInfo.InvariantCulture, out mask))
                    { error = L.T("同刻押数候选设置记录损坏", "Invalid chord size settings"); return false; }
                    settings.NoteChordMask = mask;
                }
            }
            if (!settings.TryValidate(out error)) return false;
            batch.Settings = settings;
            return true;
        }

        static Dictionary<string, SvBarData> IndexSvBars(List<SvLayerData> layers)
        {
            Dictionary<string, SvBarData> bars = new Dictionary<string, SvBarData>(StringComparer.Ordinal);
            foreach (SvLayerData layer in layers)
                foreach (SvBarData bar in layer.Bars)
                    bars[bar.Id] = bars.ContainsKey(bar.Id) ? null : bar; // 歧义 ID 不接收元数据
            return bars;
        }

        static bool Finite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        static List<SvSegmentData> AppendSegment(SvDetachedSnapshot snapshot, SvSegmentData add)
        {
            List<SvSegmentData> list = new List<SvSegmentData>();
            foreach (SvSegmentData s in snapshot.Segments) if (s != null) list.Add(s);
            list.Add(add);
            return list;
        }

        public static Doc Load(string path)
        {
            using (var reader = new StreamReader(path, Encoding.UTF8))
                return Load(reader, path);
        }

        internal static Doc Load(TextReader reader, string path)
        {
            if (reader.ReadLine() != Header)
                throw new InvalidDataException(L.T("不支持的 Stutter Pro 项目格式。", "Unsupported Stutter Pro project format."));

            Doc d = new Doc();
            Sheet cur = null;
            PatternTable tab = null;
            BeatmapDoc curBm = null;
            bool tabsSeen = false;

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) throw new InvalidDataException(L.T("项目记录缺少字段名或等号。", "Missing project field name or equals sign."));
                string k = line.Substring(0, eq);
                string v = line.Substring(eq + 1);

                if (k == "active") { d.Active = (int)Num(v, 0); continue; }
                if (k == "beatmaptabs")
                {
                    if (tabsSeen) throw new InvalidDataException(L.T("项目包含重复的谱面页签记录。", "Duplicate beatmap tab record in the project."));
                    tabsSeen = true;
                    ReadBeatmapTabs(d, v);
                    continue;
                }

                if (k == "beatmapactive") { d.ActiveBeatmap = (int)Num(v, 0); continue; }
                if (k == "beatmap")
                {
                    curBm = new BeatmapDoc(v);
                    d.Beatmaps.Add(curBm);
                    cur = null;
                    tab = null;
                    continue;
                }
                if (curBm != null && k == "beatmapid") { curBm.Id = ReadId(v); continue; }
                if (curBm != null && k.StartsWith("bmpsv", StringComparison.Ordinal))
                {
                    curBm.SvRawLines.Add(line);
                    continue;
                }
                if (curBm != null && k.Length > 3 && k.StartsWith("bmp", StringComparison.Ordinal))
                {
                    if (k == "bmpchart") curBm.ChartPath = v;
                    else if (k == "bmpcharttext") curBm.ChartText = ReadProjectText(k, v);
                    else if (k == "bmpaudio") curBm.AudioFilename = v;
                    else if (k == "bmpzoom") curBm.SetZoomSpan(Num(v, BeatmapZoom.DefaultSpanMs));
                    else if (k == "bmplevel") continue;  // P068 同时写入级号；缩放取 bmpzoom。
                    else if (k == "bmpsub") curBm.SetBeatDivisor((int)Num(v, BeatmapDoc.DefaultBeatDivisor));
                    else if (k == "bmppos") curBm.SetPositionMs((int)Num(v, BeatmapDoc.DefaultPositionMs));
                    else if (k == "bmpbookmarks") curBm.Bookmarks = ReadBookmarks(v);
                    else if (k == "bmpspeed") curBm.SetPlaybackSpeed(Num(v, BeatmapDoc.DefaultPlaybackSpeed));
                    else if (k == "bmpdistance") curBm.DistanceMode = v == "1";
                    else if (k == "bmpbpm") curBm.SetBaseBpm(Num(v, 0));
                    else if (k == "bmpctl") ReadBeatmapControls(curBm, v);
                    else throw new InvalidDataException(L.T("不支持的谱面项目字段：", "Unsupported beatmap project field: ") + k);
                    continue;
                }

                if (k == "sheet")
                {
                    cur = new Sheet(v);
                    d.Sheets.Add(cur);
                    curBm = null;
                    tab = null;
                    continue;
                }
                if (cur == null) throw new InvalidDataException(L.T("不支持的项目字段：", "Unsupported project field: ") + k);

                if (k == "sheetid") { cur.Id = ReadId(v); continue; }
                if (k == "table")
                {
                    tab = new PatternTable(v);
                    cur.Tables.Add(tab);
                    continue;
                }

                if (k == "tbase" || k == "toffset" || k == "teffects" || k == "tmeter" || k == "thide" || k == "tkeepavg")
                {
                    RequireTable(tab, k);
                    if (k == "tbase") tab.Base = Num(v, 1);
                    else if (k == "toffset") tab.Offset = Num(v, 0);
                    else if (k == "teffects") tab.Effects = (int)Num(v, 0);
                    else if (k == "tmeter") tab.Meter = (int)Num(v, 4);
                    else if (k == "thide") tab.Hide = (int)Num(v, 0);
                    else tab.KeepAvg = v.Trim() != "0";
                }
                else if (k == "tprecise")
                {
                    RequireTable(tab, k);
                    tab.PreserveLengthPrecision = v.Trim() == "1";
                }
                else if (k == "tableactive") cur.ActiveTable = (int)Num(v, 0);
                else if (k == "notes") cur.Notes = ReadProjectText(k, v);
                else if (k == "split") cur.SplitRatio = (float)Num(v, 0.5);
                else if (k == "collapsed") cur.ParamsCollapsed = v.Trim() != "0";
                else if (k == "kind")
                {
                    RequireTable(tab, k);
                    if (v != "normal" && v != "map") throw new InvalidDataException(L.T("不支持的数据表类型：", "Unsupported data table type: ") + v);
                    tab.Kind = v == "map" ? TableKind.Mapping : TableKind.Normal;
                }
                else if (k == "autopos")
                {
                    RequireTable(tab, k);
                    tab.AutoPos = (int)Num(v, -1);
                }
                else if (k == "tautosv")
                {
                    RequireTable(tab, k);
                    double sv;
                    if (tab.Kind != TableKind.Normal || !TryD(v, out sv) || !Finite(sv) || sv <= 0)
                        throw new InvalidDataException(L.T("tautosv 必须是普通数据表中有限的正数。", "tautosv must be a finite positive number for a standard data table."));
                    tab.LastAutoSv = sv;
                }
                else if (k == "rows")
                {
                    RequireTable(tab, k);
                    if (v.Length == 0) continue;
                    foreach (string seg in v.Split(';'))
                    {
                        int bar = seg.IndexOf('|');
                        if (seg.Length == 0) continue;
                        if (bar < 0) throw new InvalidDataException(L.T("数据表行缺少分隔符。", "Missing data row separator."));
                        if (tab.Kind == TableKind.Mapping)
                        {
                            string[] fields = seg.Split('|');
                            if (fields.Length != 4) throw new InvalidDataException(L.T("不支持的图案映射行格式。", "Unsupported pattern mapping row format."));
                            tab.Rows.Add(new MappingRow(ReadProjectText(k, fields[0]), fields[1], fields[2],
                                ReadProjectText(k, fields[3])));
                            continue;
                        }
                        string len = seg.Substring(0, bar);
                        string restNormal = seg.Substring(bar + 1);
                        int bar3 = restNormal.IndexOf('|');
                        if (bar3 >= 0 && restNormal.Substring(bar3 + 1).Trim() == "2")
                            tab.Rows.Add(new NormalRow(len, restNormal.Substring(0, bar3), true));
                        else
                            tab.Rows.Add(new NormalRow(len, restNormal));
                    }
                }
                else if (k == "base" || k == "offset" || k == "effects" || k == "meter" || k == "hide" || k == "keepavg")
                    throw new InvalidDataException(L.T("该项目使用旧版图案格式，当前版本无法打开。", "This legacy pattern format cannot be opened."));
                else throw new InvalidDataException(L.T("不支持的项目字段：", "Unsupported project field: ") + k);
            }

            if (d.Sheets.Count == 0) d.Sheets.Add(new Sheet(L.T("图案 1", "Pattern 1")));
            if (d.Active < 0 || d.Active >= d.Sheets.Count) d.Active = 0;
            // 谱面页索引归一：0 个谱面时固定 0；越界回第 0 个
            if (d.Beatmaps.Count == 0) d.ActiveBeatmap = 0;
            else if (d.ActiveBeatmap < 0 || d.ActiveBeatmap >= d.Beatmaps.Count) d.ActiveBeatmap = 0;
            if (!tabsSeen)
            {
                d.BeatmapTabs = CreateBeatmapTabs(d);
                d.ActiveBeatmapTab = ClampTabIndex(d.ActiveBeatmap, d.BeatmapTabs.Count);
            }
            ValidateBeatmapTabs(d, d.BeatmapTabs);
            foreach (BeatmapDoc bm in d.Beatmaps)
            {
                if (bm.SvRawLines.Count == 0) continue;
                string error;
                if (!TryReadSvData(bm, out error))
                {
                    bm.SvUnsupported = true;
                    bm.SvLayers.Clear();
                    bm.SvMappingGroups.Clear();
                    bm.SvFilters.Clear();
                    bm.UnknownSvLines.Clear();
                    bm.SvBaseVisible = true;
                    bm.SvDiagnostics.Add(L.T("无法读取谱面 SV 数据，已保留原始记录：", "Could not read beatmap SV data. Original records retained: ") + error);
                    continue;
                }
                SvModelValidation mv = SvDocumentValidation.Validate(bm.SvLayers);
                if (!mv.IsValid)
                    foreach (string err in mv.Errors) bm.SvDiagnostics.Add(L.T("SV 数据校验：", "SV validation: ") + err);
            }
            d.Path = path;
            d.Dirty = false;
            return d;
        }

        static string ReadId(string value)
        {
            if (string.IsNullOrEmpty(value)) throw new InvalidDataException(L.T("项目包含空的对象标识。", "Empty object identifier in project."));
            return value;
        }

        static string ReadProjectText(string key, string value)
        {
            string text;
            if (!TryUnB64(value, out text)) throw new InvalidDataException(L.T("项目文本编码无效：", "Invalid project text encoding: ") + key);
            return text;
        }

        static void RequireTable(PatternTable table, string key)
        {
            if (table != null) return;
            if (key == "rows" || key == "autopos")
                throw new InvalidDataException(L.T("该项目使用旧版图案格式，当前版本无法打开。", "This legacy pattern format cannot be opened."));
            throw new InvalidDataException(L.T("数据表字段缺少对应的数据表：", "Table field has no matching data table: ") + key);
        }

        static double Num(string s, double def)
        {
            double v;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return def;
            return v;
        }
    }

    static class OsuFile
    {
        /// <summary>
        /// 读 .osu：键数取 [Difficulty] CircleSize（四舍五入，读不到按 4），
        /// 列号 = floor(x × keys / 512)，夹到 0..keys-1；只取 [HitObjects] 每行的 x 和时间（长条取开头）。
        /// </summary>
        public static List<NoteInfo> ReadNotes(string path, out int keys, out string version, out string title)
        {
            keys = 4;
            version = "";
            title = "";
            List<NoteInfo> notes = new List<NoteInfo>();
            string section = "";
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);

            foreach (string raw in lines)
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (s.StartsWith("//")) continue;
                if (s.StartsWith("[") && s.EndsWith("]"))
                {
                    section = s.ToLowerInvariant();
                    continue;
                }
                if (section == "[metadata]")
                {
                    if (s.StartsWith("Version:", StringComparison.OrdinalIgnoreCase)) version = s.Substring(8).Trim();
                    if (s.StartsWith("Title:", StringComparison.OrdinalIgnoreCase)) title = s.Substring(6).Trim();
                }
                else if (section == "[difficulty]")
                {
                    if (s.StartsWith("CircleSize:", StringComparison.OrdinalIgnoreCase))
                    {
                        double cs;
                        if (double.TryParse(s.Substring(11).Trim(), NumberStyles.Float,
                                CultureInfo.InvariantCulture, out cs))
                            keys = (int)Math.Round(cs);
                    }
                }
                else if (section == "[hitobjects]")
                {
                    string[] f = s.Split(',');
                    if (f.Length < 5) continue;
                    int x, t;
                    if (!int.TryParse(f[0].Trim(), out x)) continue;
                    if (!int.TryParse(f[2].Trim(), out t)) continue;
                    NoteInfo n = new NoteInfo();
                    n.Time = t;
                    int col = (int)Math.Floor(x * keys / 512.0);
                    if (col < 0) col = 0;
                    if (col >= keys) col = keys - 1;
                    n.Column = col;
                    notes.Add(n);
                }
            }
            if (keys < 1) keys = 4;
            notes.Sort(delegate (NoteInfo a, NoteInfo b) { return a.Time.CompareTo(b.Time); });
            return notes;
        }

        /// <summary>转成 osu! 编辑器复制出来的格式：<c>mm:ss:fff (t|c,t|c,…) - </c>；空列表返回空串。</summary>
        public static string ToEditorText(List<NoteInfo> notes)
        {
            if (notes == null || notes.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append(FormatTime(notes[0].Time));
            sb.Append(" (");
            for (int i = 0; i < notes.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(notes[i].Time.ToString(CultureInfo.InvariantCulture));
                sb.Append('|');
                sb.Append(notes[i].Column.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(") - ");
            return sb.ToString();
        }

        static string FormatTime(int ms)
        {
            int m = ms / 60000;
            int s = (ms / 1000) % 60;
            int f = ms % 1000;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:000}", m, s, f);
        }
    }
}
