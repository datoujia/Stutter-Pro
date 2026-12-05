using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

// ======================================================================
// Stutter Pro 2.0 —— 软件级全局设置（阶段 4 第四步 T24；第六步 T35 增项）
//
// 设计：
//   · 全部全局设置统一记录在**一个设置文件**：`Store.Dir()\settings.ini`
//     （默认 %AppData%\StutterPro\settings.ini；测试/绿色版用 SP_DATA 覆盖目录）。
//   · 纯文本 key=value，UTF-8（无 BOM）。启动时 Load() 读一次；每次修改立即 Save()。
//   · 现有项：
//       keeppitch=1|0         倍速播放时保持音高（默认 1）
//       undolimit=3..50       撤销次数上限（默认 20）
//       volume=0..100         播放音量（默认 100，B 的音频实时生效：订阅 VolumeChanged）
//       timeformat=clock|ms   时间显示格式 01:01.001 / 61001（默认 clock，B 的单击时间切换）
//       specialdivision=1|0   特殊节拍细分（默认 0；开启后细分条 1/1–1/16，B 的 T33 消费）
//       targetfps=60|120|144|180|240|480   目标播放帧率（默认 240；T56 新增，T70/T74 调整档位）
//       chartsidebar=A1;order=...;h=...;c=...   谱面侧栏布局
//       toolshortcut.<stable tool name>=KeyData   八个工具的自定义键（默认 0=未绑定）
// ======================================================================
namespace StutterPro
{
    /// <summary>时间显示格式：分:秒.毫秒（01:01.001）或毫秒数（61001）。</summary>
    enum TimeDisplayFormat
    {
        Clock = 0,
        Milliseconds = 1
    }

    /// <summary>
    /// 软件级全局设置（唯一设置文件 settings.ini；启动读取、修改即写）。
    /// UI 在「全局设置」菜单；播放层（B 的音频）读取 KeepPitchOnSpeed / VolumePercent / TimeFormat，
    /// 谱面预览（B 的 T33）读取 SpecialBeatDivision。
    /// </summary>
    static class GlobalSettings
    {
        public const int UndoLimitMin = 3;
        public const int UndoLimitMax = 50;
        public const int UndoLimitDefault = 20;
        public const int VolumeMin = 0;
        public const int VolumeMax = 100;
        public const int VolumeDefault = 100;

        /// <summary>音量百分比变了（B 的音频播放实时应用；0~100）。</summary>
        public static event Action VolumeChanged;
        /// <summary>时间显示格式变了（B 的时间轴/单击切换实时刷新）。</summary>
        public static event Action TimeFormatChanged;
        /// <summary>「特殊节拍细分」变了（B 的细分条按它切换 1/1–1/16 与标准集合，T35）。</summary>
        public static event Action SpecialBeatDivisionChanged;
        /// <summary>目标播放帧率变了（预览按 60/120/144/180/240/480 驱动动画刷新）。</summary>
        public static event Action TargetFrameRateChanged;
        /// <summary>工具键位实际改变或重载后通知工具栏刷新；无参数。</summary>
        public static event Action ToolShortcutsChanged;

        // ---- T42：预览效果（4 组 × 可见性 + 不透明度 0~100）----
        /// <summary>预览效果层数（0=note和面头，1=面身，2=面尾，3=节拍细分格线）。</summary>
        public const int PreviewLayerCount = 4;
        public const int PreviewLayerNotesAndHeads = 0;
        public const int PreviewLayerHoldBodies = 1;
        public const int PreviewLayerHoldTails = 2;
        public const int PreviewLayerBeatGrid = 3;
        /// <summary>谱面预览效果按固定索引保存。</summary>
        public const int PreviewEffectCount = 15;
        public const int PreviewLayerLeftSv = 6;
        public const int PreviewLayerRightSv = 7;
        public const int PreviewLayerAverageSpeed = 8;
        public const int PreviewLayerOverview = 9;
        public const int PreviewLayerBottomCover = 10;
        public const int PreviewLayerBookmarks = 11;
        public const int PreviewLayerNoteAlignment = 12;
        public const int PreviewLayerBackgroundImage = 13;
        public const int PreviewLayerHoldShortening = 14;
        public const int PreviewLayerNoteLines = 4;      // note线（第5项）
        public const int PreviewLayerNoteTailLines = 5;  // 面尾线（note线附属项/第6项）
        public const int PreviewOpacityMin = 0;
        public const int PreviewOpacityMax = 100;
        public const int PreviewOpacityDefault = 100;

        public const int TargetFrameRateDefault = 240;
        /// <summary>允许的目标播放帧率（升序）。</summary>
        public static readonly int[] TargetFrameRateOptions = { 60, 120, 144, 180, 240, 480 };
        static string _chartSidebarLayout = "";   // T135：谱面控件顺序/高度/折叠（软件级，settings.ini）
        internal static WorkspaceLayout Workspace = new WorkspaceLayout();
        internal static bool ShowMappingSourcePlot = true;

        internal static bool English { get; set; }
        static bool _keepPitch = true;
        static int _undoLimit = UndoLimitDefault;
        static int _audioAdvanceMs;
        public static int AudioAdvanceMs
        {
            get { return _audioAdvanceMs; }
            internal set { _audioAdvanceMs = Math.Max(-1000, Math.Min(1000, value)); Save(); }
        }
        static int _volume = VolumeDefault;
        static TimeDisplayFormat _timeFormat = TimeDisplayFormat.Clock;
        static bool _specialDivision;
        static int _targetFrameRate = TargetFrameRateDefault;
        static bool _loaded;
        static string _lastSaveError = "";
        static string _lastSavePath = "";
        static string _lastLoadPath = "";
        static readonly Dictionary<MappingToolMode, Keys> _toolShortcuts = new Dictionary<MappingToolMode, Keys>();

        public static Keys ToolShortcutFor(MappingToolMode mode)
        {
            Keys key;
            return _toolShortcuts.TryGetValue(mode, out key) ? key : Keys.None;
        }

        public static bool TryGetToolForShortcut(Keys key, out MappingToolMode mode)
        {
            mode = MappingToolMode.SelectEdit;
            if (!ToolShortcutKeys.IsAllowed(key)) return false;
            foreach (var item in _toolShortcuts)
                if (item.Value == key) { mode = item.Key; return true; }
            return false;
        }

        public static bool TrySetToolShortcut(MappingToolMode mode, Keys key, out string error)
        {
            error = "";
            if (ToolShortcutKeys.StableName(mode).Length == 0) { error = L.T("未知的编辑工具。", "Unknown tool."); return false; }
            if (key != Keys.None && !ToolShortcutKeys.IsAllowed(key))
            {
                error = L.T("请使用字母、数字、标点或小键盘按键；Shift 仅可用于上档标点，不支持 Ctrl/Alt 组合。", "Use a letter, digit, punctuation mark or numpad key. Shift is allowed for punctuation only. Ctrl and Alt are unavailable.");
                return false;
            }
            MappingToolMode occupied;
            if (key != Keys.None && TryGetToolForShortcut(key, out occupied) && occupied != mode)
            {
                error = L.T("按键 “", "Key “") + ToolShortcutKeys.Display(key) + L.T("” 已分配给 “", "” is already assigned to “") + ToolShortcutKeys.ToolName(occupied) + L.T("”。", "”.");
                return false;
            }
            Keys previous = ToolShortcutFor(mode);
            if (previous == key) return true;
            if (key == Keys.None) _toolShortcuts.Remove(mode); else _toolShortcuts[mode] = key;
            Save();
            if (_lastSaveError.Length != 0)
            {
                if (previous == Keys.None) _toolShortcuts.Remove(mode); else _toolShortcuts[mode] = previous;
                error = L.T("快捷键未能保存：", "Could not save the shortcut: ") + _lastSaveError;
                return false;
            }
            if (ToolShortcutsChanged != null) ToolShortcutsChanged();
            return true;
        }

        static string ToolShortcutSignature()
        {
            var result = new StringBuilder();
            foreach (var mode in ToolShortcutKeys.AllModes) result.Append((int)ToolShortcutFor(mode)).Append(',');
            return result.ToString();
        }

        /// <summary>
        /// T135：左侧「谱面控件」各子控件的顺序/高度/折叠状态（软件级信息，存 settings.ini，
        /// **不属于谱面项目文件**）。每次变化立即写文件；格式 A1;order=...;h=...;c=...。
        /// 读取时校验前缀/长度并去掉换行，损坏值回退空（默认布局）；读写失败不抛异常（Save 内部兜底）。
        /// </summary>
        public static string ChartSidebarLayout
        {
            get { return _chartSidebarLayout; }
            set
            {
                string v = SanitizeChartSidebarLayout(value);
                if (string.Equals(v, _chartSidebarLayout, StringComparison.Ordinal)) return;
                _chartSidebarLayout = v;
                Save();   // 即时持久化（软件级设置，非项目文件）
            }
        }

        internal static string SanitizeChartSidebarLayout(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Replace("\r", "").Replace("\n", "").Replace("\0", "").Trim();
            if (s.Length == 0 || s.Length > 2048) return "";
            if (!s.StartsWith("A1;", StringComparison.Ordinal)) return "";
            return s;
        }

        /// <summary>倍速播放时保持音高（默认 true，对应菜单勾选项）。B 播放时读取。</summary>
        public static bool KeepPitchOnSpeed
        {
            get { return _keepPitch; }
            internal set
            {
                if (_keepPitch == value) return;
                _keepPitch = value;
                Save();
            }
        }

        /// <summary>撤销次数上限（3~50，默认 20）。超范围会夹紧；修改即写。</summary>
        public static int UndoLimit
        {
            get { return _undoLimit; }
            internal set
            {
                int v = value < UndoLimitMin ? UndoLimitMin : (value > UndoLimitMax ? UndoLimitMax : value);
                if (_undoLimit == v) return;
                _undoLimit = v;
                Save();
            }
        }

        /// <summary>播放音量（0~100，默认 100）。修改即写，并触发 VolumeChanged 供音频实时应用。</summary>
        public static int VolumePercent
        {
            get { return _volume; }
            internal set
            {
                int v = value < VolumeMin ? VolumeMin : (value > VolumeMax ? VolumeMax : value);
                if (_volume == v) return;
                _volume = v;
                Save();
                if (VolumeChanged != null) VolumeChanged();
            }
        }

        /// <summary>时间显示格式（默认 分:秒.毫秒）。修改即写并触发 TimeFormatChanged。</summary>
        public static TimeDisplayFormat TimeFormat
        {
            get { return _timeFormat; }
            internal set
            {
                if (_timeFormat == value) return;
                _timeFormat = value;
                Save();
                if (TimeFormatChanged != null) TimeFormatChanged();
            }
        }

        /// <summary>
        /// 特殊节拍细分（默认 false = 不勾选）。勾选后 B 的细分条扩展为 1/1–1/16 共 16 级；
        /// 不勾选时只用标准集合 {1/1,1/2,1/3,1/4,1/6,1/8}。修改即写并触发 SpecialBeatDivisionChanged（T35）。
        /// </summary>
        public static bool SpecialBeatDivision
        {
            get { return _specialDivision; }
            internal set
            {
                if (_specialDivision == value) return;
                _specialDivision = value;
                Save();
                if (SpecialBeatDivisionChanged != null) SpecialBeatDivisionChanged();
            }
        }

        /// <summary>目标播放帧率（60/120/144/180/240/480）。非法值使用默认 240；修改即写并触发事件。</summary>
        public static int TargetFrameRate
        {
            get { return _targetFrameRate; }
            internal set
            {
                int v = NormalizeFrameRate(value);
                if (_targetFrameRate == v) return;
                _targetFrameRate = v;
                Save();
                if (TargetFrameRateChanged != null) TargetFrameRateChanged();
            }
        }

        /// <summary>T56/T70：把任意帧率夹到允许集合（60/120/144/180/240/480），非法值回退默认 240。</summary>
        public static int NormalizeFrameRate(int fps)
        {
            for (int i = 0; i < TargetFrameRateOptions.Length; i++)
                if (TargetFrameRateOptions[i] == fps) return fps;
            return TargetFrameRateDefault;
        }

        /// <summary>T56 诊断：最近一次写设置的错误（成功时为空串）。用于排查“重启恢复默认”的用户环境问题。</summary>
        public static string LastSaveError { get { return _lastSaveError; } }

        /// <summary>T56 诊断：最近一次实际写入的设置文件路径（成功时非空）。</summary>
        public static string LastSavePath { get { return _lastSavePath; } }

        /// <summary>T56 诊断：最近一次成功读取的设置文件路径（没有文件时为空串）。</summary>
        public static string LastLoadPath { get { return _lastLoadPath; } }

        /// <summary>按当前「时间显示格式」把毫秒数格式化成文字：01:01.001 或 61001。</summary>
        public static string FormatTime(int ms)
        {
            if (_timeFormat == TimeDisplayFormat.Milliseconds)
                return ms.ToString(CultureInfo.InvariantCulture);

            long v = ms;
            bool neg = v < 0;
            if (neg) v = -v;
            long minutes = v / 60000;
            long seconds = (v / 1000) % 60;
            long millis = v % 1000;
            return (neg ? "-" : "") + minutes.ToString("00", CultureInfo.InvariantCulture) + ":" +
                   seconds.ToString("00", CultureInfo.InvariantCulture) + "." +
                   millis.ToString("000", CultureInfo.InvariantCulture);
        }

        /// <summary>设置文件路径（Store.Dir()\settings.ini）。</summary>
        public static string SettingsPath()
        {
            return Path.Combine(Store.Dir(), "settings.ini");
        }

        /// <summary>T56：可能写设置的路径（主路径失败时依次尝试 LOCALAPPDATA 与 exe 目录）。
        /// 主要针对 %APPDATA%\StutterPro 不可写（权限/安全软件/漫游配置）导致“重启恢复默认”的环境；
        /// Load 也按同一顺序找文件，保证用户能读回自己上次保存的位置。</summary>
        public static string[] SettingsPathsForUse()
        {
            // 便携/测试模式（SP_DATA 显式指定目录）只用该目录，不做跨目录回退：
            // 否则测试/绿色版会读到 exe 目录或用户目录里的旧文件，造成“重启恢复默认/旧值遮蔽”的假象。
            string overrideDir = Environment.GetEnvironmentVariable("SP_DATA");
            if (!string.IsNullOrEmpty(overrideDir))
            {
                try { return new string[] { SettingsPath() }; } catch { }
            }
            List<string> list = new List<string>();
            try { list.Add(SettingsPath()); } catch { }
            try
            {
                string local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "StutterPro", "settings.ini");
                if (!list.Contains(local)) list.Add(local);
            }
            catch { }
            try
            {
                string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");
                if (!list.Contains(exe)) list.Add(exe);
            }
            catch { }
            return list.ToArray();
        }

        /// <summary>
        /// 启动时读设置文件（主路径 → LOCALAPPDATA → exe 目录）。文件损坏/不可读时尝试改名为 .bad
        /// 并继续找下一个；没有可读取的设置文件时使用默认值。
        /// </summary>
        public static void Load()
        {
            string previousShortcuts = ToolShortcutSignature();
            _toolShortcuts.Clear();
            English = false;
            _keepPitch = true;
            _undoLimit = UndoLimitDefault;
            _audioAdvanceMs = 0;
            _volume = VolumeDefault;
            _timeFormat = TimeDisplayFormat.Clock;
            _specialDivision = false;
            _targetFrameRate = TargetFrameRateDefault;
            _chartSidebarLayout = "";
            Workspace = new WorkspaceLayout();
            ShowMappingSourcePlot = true;
            _lastLoadPath = "";
            _lastSaveError = "";
            _lastSavePath = "";
            _loaded = true;

            try
            {
                foreach (string p in SettingsPathsForUse())
                {
                    if (!File.Exists(p)) continue;
                    try
                    {
                        ParseInto(ReadKeyValues(p));
                        _lastLoadPath = p;
                        return;
                    }
                    catch
                    {
                        // 损坏/无权限读：把坏文件挪开（尽力而为），再试下一个候选位置
                        try { File.Move(p, p + ".bad"); } catch { }
                    }
                }

            }
            catch { }
            finally
            {
                if (previousShortcuts != ToolShortcutSignature() && ToolShortcutsChanged != null) ToolShortcutsChanged();
            }
        }

        /// <summary>
        /// 把当前设置写回 settings.ini（key=value，UTF-8 无 BOM）。**直接写文件（File.WriteAllText）**
        /// 并最多重试 3 次（不使用临时文件/File.Replace 原子替换）；主路径失败时依次尝试
        /// LOCALAPPDATA、exe 目录（T56：防止某路径不可写时静默丢设置）。全部失败时把原因记到
        /// <see cref="LastSaveError"/>，不抛异常。
        /// </summary>
        public static void Save()
        {
            string text;
            try { text = BuildSettingsText(); }
            catch (Exception ex) { _lastSaveError = "build: " + ex.Message; return; }

            string lastErr = "";
            foreach (string p in SettingsPathsForUse())
            {
                try
                {
                    string dir = Path.GetDirectoryName(p);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    WriteSettingsWithRetry(p, text);
                    _lastSaveError = "";
                    _lastSavePath = p;
                    return;
                }
                catch (Exception ex)
                {
                    lastErr = p + ": " + ex.Message + (lastErr.Length == 0 ? "" : " | " + lastErr);
                }
            }
            _lastSaveError = lastErr.Length == 0 ? "no writable path" : lastErr;
            _lastSavePath = "";
        }

        /// <summary>T56：设置文件全文（Save/SaveAs 共用）。</summary>
        static string BuildSettingsText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Stutter Pro 2.0 global settings (key=value, UTF-8)");
            sb.AppendLine("language=" + (English ? "en" : "zh-CN"));
            sb.AppendLine("keeppitch=" + (_keepPitch ? "1" : "0"));
            sb.AppendLine("undolimit=" + _undoLimit.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("audioadvancems=" + _audioAdvanceMs.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("volume=" + _volume.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("timeformat=" + (_timeFormat == TimeDisplayFormat.Milliseconds ? "ms" : "clock"));
            sb.AppendLine("specialdivision=" + (_specialDivision ? "1" : "0"));
            sb.AppendLine("targetfps=" + _targetFrameRate.ToString(CultureInfo.InvariantCulture));
            // T135：谱面控件（左侧栏）顺序/高度/折叠属软件级设置，即时写入；不含预览 layers（谱面级）
            sb.AppendLine("chartsidebar=" + SanitizeChartSidebarLayout(_chartSidebarLayout));
            sb.AppendLine("workspace=" + Workspace.Encode());
            sb.AppendLine("showmappingsourceplot=" + (ShowMappingSourcePlot ? "1" : "0"));
            foreach (var mode in ToolShortcutKeys.AllModes)
                sb.AppendLine("toolshortcut." + ToolShortcutKeys.StableName(mode) + "=" + ((int)ToolShortcutFor(mode)).ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>重试 3 次应对安全软件或云同步瞬时占用。</summary>
        static void WriteSettingsWithRetry(string path, string text)
        {
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    File.WriteAllText(path, text, new UTF8Encoding(false));
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    try { System.Threading.Thread.Sleep(15); } catch { }
                }
            }
            if (last != null) throw last;
        }

        /// <summary>测试/诊断：是否已经 Load 过。</summary>
        internal static bool Loaded { get { return _loaded; } }

        static void ParseInto(Dictionary<string, string> kv)
        {
            string v;
            English = kv.TryGetValue("language", out v) && string.Equals(v.Trim(), "en", StringComparison.OrdinalIgnoreCase);
            if (kv.TryGetValue("keeppitch", out v)) _keepPitch = v.Trim() != "0";
            if (kv.TryGetValue("undolimit", out v))
            {
                int n;
                if (int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    _undoLimit = n < UndoLimitMin ? UndoLimitMin : (n > UndoLimitMax ? UndoLimitMax : n);
            }
            int advance;
            if (kv.TryGetValue("audioadvancems", out v) && int.TryParse(v, out advance)) _audioAdvanceMs = Math.Max(-1000, Math.Min(1000, advance));
            if (kv.TryGetValue("volume", out v))
            {
                int n;
                if (int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    _volume = n < VolumeMin ? VolumeMin : (n > VolumeMax ? VolumeMax : n);
            }
            if (kv.TryGetValue("timeformat", out v))
                _timeFormat = v.Trim().Equals("ms", StringComparison.OrdinalIgnoreCase)
                    ? TimeDisplayFormat.Milliseconds : TimeDisplayFormat.Clock;
            if (kv.TryGetValue("specialdivision", out v))
                _specialDivision = v.Trim() == "1";
            if (kv.TryGetValue("targetfps", out v))
            {
                int n;
                if (int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    _targetFrameRate = NormalizeFrameRate(n);
            }
            // 缺失或损坏时由 MainForm 使用默认布局。
            if (kv.TryGetValue("chartsidebar", out v))
                _chartSidebarLayout = SanitizeChartSidebarLayout(v);
            if (kv.TryGetValue("workspace", out v)) Workspace = WorkspaceLayout.Decode(v);
            if (kv.TryGetValue("showmappingsourceplot", out v)) ShowMappingSourcePlot = v.Trim() != "0";
            // Stable priority, independent of file order or future enum values.
            // Keep the first valid use of a key and leave conflicting entries empty.
            var used = new HashSet<Keys>();
            foreach (var mode in ToolShortcutKeys.AllModes)
            {
                int raw;
                if (kv.TryGetValue("toolshortcut." + ToolShortcutKeys.StableName(mode), out v) &&
                    int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out raw))
                {
                    Keys key = (Keys)raw;
                    if (ToolShortcutKeys.IsAllowed(key) && used.Add(key)) _toolShortcuts[mode] = key;
                }
            }
        }

        static Dictionary<string, string> ReadKeyValues(string path)
        {
            Dictionary<string, string> kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return kv;
        }
    }
}
