using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// ======================================================================
// Stutter Pro 2.0 —— 主程序（WinForms / C# 5，无第三方依赖，csc 直接编译）
//
// 本文件：Program + MainForm 的字段/构造/核心状态（Current / ApplyUi / CaptureUi）。
// MainForm 是 partial class，其余区域在：
//   MainForm.Project.cs  项目/图案标签、新建/打开/关闭/保存、状态文件、菜单与命令
//   MainForm.Ui.cs       BuildUi 与各卡片、布局重排、公式/缩放 UI、演示入口
//   MainForm.Table.cs    图表↔表格联动、表格行增删/移动/时间列、方向键/右键菜单
//   MainForm.Logic.cs    撤销、拆分/平滑/粘贴、Recompute/RecomputeMapping、映射解析
//
// 其余模块（按文件）：
//   Ui.cs            Ui 主题色/字体/DPI 缩放、Store 状态文件、InputStyle 统一输入框、InlineEditor、Card / HelpMark
//   Controls.cs      ChartSplitter（两图分隔条）、PatternGrid（数据表：拖动排序、范围条/格内输入框、
//                    Ctrl/Shift 多选、×删除 / +插入、边缘自动滚动、右键菜单、SV 表头批量条）
//   Charts.cs        PreviewCanvas 核心（字段/缩放/滚动/坐标/输出图/标题按钮）
//   Charts.Cycle.cs  单周期图（量程扩展、PaintCycle、距离折线、命中/滚轮）
//   Charts.Input.cs  图内输入（鼠标/键盘/按钮、选中/拖动/刷选、外部预览）
//   SheetTabs.cs     图案/数据表页签（自绘、拖动排序、幽灵 + 让位动画）
//   ProjectTabs.cs   菜单栏里的项目页签（自绘、页签内右侧关闭键、点页签切换项目）
//   OsuChart.cs      osu! 整谱解析（TimingPoints / HitObjects / 拍线查询，纯数据）
//   BeatmapPreview.cs 谱面图形化预览控件（轨道/note/LN/节拍线/判定线/时间轴 + 缩放/细分/滚轮）
//   SheetModel.cs    Formula（=表达式）、PatternTable / Sheet / Doc、ProjectFile（.svproj）、OsuFile
//   Dialogs.cs       PromptForm / SplitCountForm / SplitLengthForm / UndoLimitForm / OsuImportForm
//   MapRules.cs      映射规则（保留 / 掉帧 / 一次函数 / 指数拆分）与注册表
//   MapDialogs.cs    规则选择与各规则的参数对话框
//   MappingGrid.cs   MapRow + 映射数据表控件
//   ClipboardTypes.cs 剪贴板类型识别（数据行 / 映射行 / 源坐标 / 变换规则 / 普通文本）
//   NumUtil.cs       数字文本与解析（NumUtil.Text / Text4 / TryParse）
//   SvEngine.cs      Config / Result / PatternRow / RowKind / 生成与 TimingPoints
//
// 关键约定：
//   · 布局坐标是“设计像素”，运行时统一乘 Ui.Scale（= DPI/96）
//   · 易受缩放时机影响的区域一律用 Dock 布局，不要手算 SetBounds
//   · 引擎（SvEngine.cs）与 UI 解耦；表格从上到下 = 时间顺序
//   · 基本参数是“每张数据表一套”（PatternTable.Base/Offset/Effects/Meter/Hide/KeepAvg），
//     Sheet 上的同名属性只是 Current 那张表的代理
// ======================================================================

namespace StutterPro
{
    // ======================================================================
    // 入口
    // ======================================================================
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("gdi32.dll")]
        static extern int GetDeviceCaps(IntPtr hdc, int index);

        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

        static float DetectScale()
        {
            float scale = 1f;
            try
            {
                IntPtr dc = GetDC(IntPtr.Zero);
                if (dc != IntPtr.Zero)
                {
                    scale = GetDeviceCaps(dc, 88) / 96f;
                    ReleaseDC(IntPtr.Zero, dc);
                }
            }
            catch { }
            if (scale < 1f) scale = 1f;
            return scale;
        }

        internal static void InitializeDisplay()
        {
            try { SetProcessDPIAware(); }
            catch { }
            Ui.Scale = DetectScale();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
        }

        [STAThread]
        static void Main(string[] args)
        {
            CrashLog.Install();
            InitializeDisplay();
            GlobalSettings.Load();

            if (args != null && args.Length > 0 && args[0] == "--import")
            {
                string p = args.Length > 1 ? args[1] : null;
                Application.Run(new OsuImportForm(p));
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--zoom")
            {
                MainForm mfZoom = new MainForm();
                mfZoom.Shown += delegate { mfZoom.ZoomDemo(); };
                Application.Run(mfZoom);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--svedit")
            {
                MainForm mfSv = new MainForm();
                mfSv.Shown += delegate { mfSv.SvEditDemo(); };
                Application.Run(mfSv);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--scrolltest")
            {
                MainForm mfSc = new MainForm();
                mfSc.Shown += delegate { mfSc.ScrollTestDemo(); };
                Application.Run(mfSc);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--rows")
            {
                MainForm mfRows = new MainForm();
                mfRows.Shown += delegate { mfRows.ManyRowsDemo(); };
                Application.Run(mfRows);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--blank")
            {
                MainForm mfB = new MainForm();
                mfB.Shown += delegate { mfB.BlankDemo(); };
                Application.Run(mfB);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--nokeep")
            {
                MainForm mfNk = new MainForm();
                mfNk.Shown += delegate { mfNk.NoKeepDemo(); };
                Application.Run(mfNk);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--drag")
            {
                MainForm mfDrag = new MainForm();
                mfDrag.Shown += delegate { mfDrag.DragDemo(); };
                Application.Run(mfDrag);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--inline")
            {
                MainForm mfInline = new MainForm();
                mfInline.Shown += delegate { mfInline.OpenInlineDemo(); };
                Application.Run(mfInline);
                return;
            }

            // 阶段 4：直接打开「谱面」视图并可选载入一张谱面（截图/演示用）
            //   Stutter Pro 2.0.exe --beatmap [谱面路径]
            if (args != null && args.Length > 0 && args[0] == "--beatmap")
            {
                MainForm.TraceStartup("before MainForm");
                MainForm mfMap = new MainForm();
                MainForm.TraceStartup("after MainForm");
                string chart = args.Length > 1 ? args[1] : null;
                mfMap.Shown += delegate
                {
                    MainForm.TraceStartup("shown before SwitchView");
                    mfMap.SwitchView(MainForm.EditorView.Beatmap);
                    MainForm.TraceStartup("before LoadBeatmapFile");
                    if (!string.IsNullOrEmpty(chart)) mfMap.LoadBeatmapFile(chart);
                    MainForm.TraceStartup("after LoadBeatmapFile");
                    mfMap.StartPlaybackTraceIfRequested();
                };
                Application.Run(mfMap);
                return;
            }

            if (args != null && args.Length > 0 && args[0] == "--prompt")
            {
                try
                {
                    Application.Run(new PromptForm(L.T("输入名字", "Enter a name"), L.T("名字：", "Name:"), L.T("示例", "Example")));
                }
                catch (Exception ex)
                {
                    CrashLog.Write("PromptForm", ex, false);
                }
                return;
            }

            var form = new MainForm(true, false);
            if (args != null && args.Length > 0)
            {
                string[] projects = Array.FindAll(args, arg => arg.EndsWith(ProjectFile.Ext, StringComparison.OrdinalIgnoreCase));
                if (projects.Length > 0) form.Shown += delegate { form.OpenProjectPaths(projects); };
                foreach (string path in args)
                    if (path.EndsWith(".osz", StringComparison.OrdinalIgnoreCase))
                        form.Shown += delegate { form.OpenPackage(path); };
            }
            using (var context = new EditorApplicationContext(form)) Application.Run(context);
        }
    }

    // ======================================================================
    // 主窗体
    //
    // 布局（BuildUi，全部设计像素；root 五行 = 菜单(内嵌项目页签) / 图案·谱面切换按钮 /
    //   主内容 / 图案标签 / 状态栏）：
    //   第 0 行的项目页签是 MenuStrip 的同级控件、叠在菜单条「设置」右侧的空白区（MainForm.LayoutTopBar）；
    //   第 1 行是「图案」「谱面」两个单选状态按钮，切换第 2 行显示图案编辑器（_charts）还是
    //   谱面编辑器容器（_beatmapHost）；谱面视图时第 3 行的图案标签行高度收成 0。
    //   主内容 _charts 是“两列 × 三行”：
    //     列 0（固定 556）：行 0 基本参数卡 + 数据表卡；行 2 单周期折线图
    //     列 1（Percent）：行 0 NOTE 卡（固定 150 高）+ 输出绿线卡；行 2 输出折线图
    //     行 1：横跨两列的 ChartSplitter（拖动改“上半区 / 下半区”的高度占比）
    //
    // 数据流：
    //   界面 ←→ Sheet/Doc：CaptureUi() 把界面收进当前图案，ApplySheet() 把图案铺回界面
    //   Recompute()：读表格 → 组装 SvEngine.Config → Generate() → 写回自动行/第二补齐行、
    //   上色（溢出红、SV 出界红）、刷新统计与两张折线图；当前表是映射表时走 RecomputeMapping()
    //
    // 数据表约定（列索引 ≠ 显示顺序，详见 Controls.cs 的 PatternGrid）：
    //   Cells[1] = 长度、Cells[2] = SV（文本）、Cells[5] = 行序（DisplayIndex 0）、Cells[6] = 时间；
    //   行身份看 Tag：AutoTag = 自动补齐行、SecondTag = 第二补齐行，其余是普通行
    //
    // 状态：_docs/_docIndex（项目）、_undoStack（撤销快照）、_busy（防止事件回声）、
    //       _autoRowIndex（自动行的物理行号，随插入删除维护）、_result（主表输出）、
    //       _cycleRes（当前表结果）、_chartRows（单周期图行 → 表格物理行）、
    //       _chartSelSync（图↔表选中同步的防回声标记）、_keepAvg 等参数控件
    // ======================================================================
    partial class MainForm : Form
    {
        const string SampleNotes =
            "02:22:948 (142948|3,142948|2,142948|1,143055|0,143162|1,143269|2,143376|0,143376|1," +
            "143376|3,143483|2,143590|0,143590|3,143590|1,143698|2,143805|1,143805|0,143912|3," +
            "144019|2,144019|1,144019|0) - ";

        TextBox _base, _meter, _offset, _hide;
        CheckBox _kiai;
        CheckBox _keepAvg;
        PatternGrid _grid;
        MappingGrid _mapGrid;          // 映射数据表（和 _grid 同一位置，二选一显示）
        Card _patternCard;             // 数据表卡片（标题随表类型变）
        SheetTabs _tableTabs;          // 数据表页签（一个图案最多 5 个）
        List<DataGridViewRow> _droppedRowsMarked = new List<DataGridViewRow>();   // 溢出被标红的行
        ContextMenuStrip _tableMenu;
        int _ctxTable = -1;
        int _autoRowIndex = -1;
        Label _statsLenPrefix, _statsLenUsed, _statsLenRest, _statsSv, _statsAvg, _status;
        TextBox _notes, _output;
        Button _copy;
        PreviewCanvas _canvas;
        PreviewCanvas _cycle;
        TableLayoutPanel _charts;
        ChartSplitter _chartSplit;
        float _chartRatio = 0.5f;   // 上半区占内容高度的比例（0.18~0.82），每个图案独立保存
        ToolTip _tip;                // 参数旁“?”的悬停说明（InitialDelay = 500ms）
        bool _sanitizing;            // DigitsOnly() 正在回写文本，防止 TextChanged 递归

        // ---- 基本参数卡：收起 / 展开 ----------------------------------
        const int ExpandedParamsHeight = 106;   // 展开时卡片高度（设计像素）
        const int CollapsedParamsHeight = 42;   // 收起时只剩标题 + 第一行（同一行）
        Label _collapseBtn;
        readonly List<Control> _paramExtra = new List<Control>();   // 第二、三行的控件
        RowStyle _paramsRowStyle;
        TableLayoutPanel _leftPanel;
        bool _paramsCollapsed = true;   // 基本参数默认收起（每个图案各自记住）
        readonly List<Action> _afterUiApply = new List<Action>();   // Ui.Apply 缩放完要重算的手工布局

        Timer _debounce;
        Result _result;          // 输出绿线 / 输出折线图（主数据表）
        Result _cycleRes;        // 单周期折线图（当前选中的数据表）
        List<int> _chartRows = new List<int>();   // 单周期图的行 → 数据表物理行（-1 = 找不到；只有普通表才建）
        int _chartMapMissing;                     // 上次 MapChartRows 没找到表格行的数量（正常 0，>0 说明表格与引擎不同步）
        bool _chartSelSync;                       // 防止“图↔表”选中互相触发（任一边改选中时置位）
        Config _cfg = new Config();               // 当前表生成用的配置（Recompute 里写入）
        bool _busy;                               // 程序在改界面时置位：压住 TextChanged / SelectionChanged 的回声

        // 菜单栏最右侧的剪贴板类型提示
        ToolStripLabel _clipLabel;
        Timer _clipTimer;
        Action _clipRefresh;

        // ---- 项目 / 图案 ----------------------------------------------
        List<Doc> _docs = new List<Doc>();
        int _docIndex = 0;
        MenuStrip _menu;
        ProjectTabs _docTabs;          // 项目页签（菜单栏「设置」右侧；页签内自带关闭键）

        // ---- 图案编辑器 / 谱面编辑器两个视图（阶段 4）---------------------
        /// <summary>当前活动编辑器。「同时显示」沿用谱面宿主。</summary>
        internal enum EditorView { Pattern, Beatmap }
        EditorView _view = EditorView.Pattern;
        Panel _topBar;                 // 菜单 + 项目页签所在的那一行
        Panel _beatmapHost;            // 谱面编辑器的内容容器（和 _charts 同一格，二选一显示）
        Panel _beatmapBody;            // 谱面编辑器的正文区：左侧「谱面控件」栏 + B 预览控件
        BeatmapPreview _beatmapPreview; // 谱面预览控件（B 的 BeatmapPreview，只读渲染）
        SvTrackHost _svTrackHost;        // 04A：旧右侧 sibling（保留 provider/菜单，不再作可见视觉）
        MainFormPatternPainter _patternPainter; // T265：生产 BP 同画布 pattern painter
        Button _svTrackCollapseButton;   // 04A：极窄窗折叠/恢复按钮
        bool _svTrackForceOpen;          // 04A：极窄窗临时打开（覆盖预览右缘，不改数据）
        string _beatmapPath;           // 最近打开的谱面路径（显示用 + 下次对话框初始目录）
        bool _beatmapSpanSync;         // 正在把项目里的缩放值铺到预览控件（避免事件回写造成回声）

        // ---- T57：谱面级左侧栏「谱面控件」 ---------------------------------
        SidebarHost _chartSidebar;          // 左侧栏容器（子控件顺序/高度/折叠按谱面 doc 持久化）
        SidebarChild _fileOptionsChild;     // 文件刷新与同目录谱面列表
        SidebarChild _previewEffectsChild;  // 子控件：预览效果（4 层可见性/不透明度，谱面级状态）
        SidebarChild _tempoChild;           // 子控件：变速设置（基准BPM + 选取红线，T94/T102；谱面级 BaseBpm）
        Label _baseBpmLabel;                // 变速设置：基准BPM 标签（窄时缩为 BPM）
        TextBox _baseBpmBox;                // 变速设置：基准BPM 输入（支持小数）
        Button _pickRedLineButton;          // 变速设置：选取红线（T102：与输入框同一行）
        bool _tempoSync;                    // 正在把 doc 的 BaseBpm 铺到输入框（抑制回写）
        bool _tempoDirty;                   // 用户实际改过基准BPM 输入（未改时切页签/保存不把“自动默认”写成显式值）
        Button _fileNoChartButton;          // 文件选项：无谱面时的“打开谱面...”按钮
        Button[] _fileButtons;              // 已打开谱面时的刷新 note、刷新 SV 和 TXT 按钮
        Label _fileListHeader;              // 文件选项：目录列表子标题（可折叠）
        List<Label> _fileLabels;            // 文件选项：同目录其它 .osu 行
        List<string> _fileRowPaths;         // 文件选项：与 _fileLabels 对应的完整路径
        string _fileSelectedPath;           // 文件选项：当前选中的 .osu（点“打开”切换）
        bool _fileListExpanded = true;      // 文件选项：目录列表是否展开
        bool[] _previewLayerVisible = new bool[GlobalSettings.PreviewLayerCount]; // 预览效果 4 层可见性（谱面级）
        int[] _previewLayerOpacity = new int[GlobalSettings.PreviewLayerCount];   // 4 层不透明度 0~100（谱面级）
        CheckBox _noteLinesCheck;          // T123/T129：预览效果第 5 项「note线」复选框（谱面级，默认不勾选）
        TrackBar _noteLinesOpacitySlider;  // T129：note线不透明度 0~100（谱面级）
        CheckBox _noteTailLinesCheck;      // T129：第 6 项「面尾线」（note线附属项，默认不勾选）
        TrackBar _noteTailLinesOpacitySlider; // T129：面尾线不透明度 0~100（谱面级）
        bool _noteLinesVisible;            // note线可见性（ControlLayout layers 第 5 对）
        int _noteLinesOpacity = 100;       // note线不透明度（默认100：保持 alpha200 观感）
        bool _noteTailLinesVisible;        // 面尾线可见性（默认不勾选，R-0270；layers 第 6 对）
        int _noteTailLinesOpacity = 100;   // 面尾线不透明度（默认100）
        const int BottomCoverEffect = GlobalSettings.PreviewLayerBottomCover - GlobalSettings.PreviewLayerLeftSv;
        const int BookmarkEffect = GlobalSettings.PreviewLayerBookmarks - GlobalSettings.PreviewLayerLeftSv;
        const int NoteAlignmentEffect = GlobalSettings.PreviewLayerNoteAlignment - GlobalSettings.PreviewLayerLeftSv;
        const int BackgroundImageEffect = GlobalSettings.PreviewLayerBackgroundImage - GlobalSettings.PreviewLayerLeftSv;
        const int HoldShorteningEffect = GlobalSettings.PreviewLayerHoldShortening - GlobalSettings.PreviewLayerLeftSv;
        readonly CheckBox[] _svEffectChecks = new CheckBox[HoldShorteningEffect + 1];
        readonly TrackBar[] _svEffectSliders = new TrackBar[HoldShorteningEffect + 1];
        readonly bool[] _svEffectVisible = { true, true, false, true, false, true, false, false, false };
        readonly int[] _svEffectOpacity = { 100, 100, 100, 100, 100, 100, 100, 100, 0 };

        // ---- 谱面编辑器底部页签（阶段 4 第二步 T14）------------------------
        // 复用图案页签的 SheetTabs 控件与交互（点选/拖动排序/双击重命名/+新建/右键菜单），
        // 但数据独立：每个页签 = 一个“谱面档位”，记住名字和对应 .osu 路径（null = 空白档位）。
        SheetTabs _beatmapTabs;                 // 谱面编辑器底部页签条
        readonly List<string> _beatmapTabNames = new List<string>();   // 页签显示名（与页签顺序一致）
        readonly List<string> _beatmapTabPaths = new List<string>();   // 每个页签的 .osu 路径（null = 空）
        readonly List<string> _beatmapTabIds = new List<string>();     // 每个页签的 BeatmapDoc.Id（身份键）
        Doc _beatmapTabsOwner;                  // 当前页签数组所属项目，用于项目切换时恢复
        BeatmapEditUndo _beatmapEditUndo = new BeatmapEditUndo(); // 谱面编辑撤销（project+doc 隔离）
        int _beatmapTabActive;                  // 当前谱面页签下标
        ContextMenuStrip _beatmapTabMenu;       // 页签右键菜单（重命名/副本/删除；T14 不做导入导出）
        int _ctxBeatmapTab = -1;

        Button _viewPatternBtn;        // 「图案」状态按钮（当前视图：白底 + 强调色边框）
        Button _viewBeatmapBtn;        // 「谱面」状态按钮
        RowStyle _sheetTabsRow;        // 底部谱面页签行
        TableLayoutPanel _rootPanel;   // BuildUi 的根布局（切视图时重排行高）
        bool _layoutBusy;              // LayoutTopBar 正在排版（防止 menu.Layout 同步重入）
        bool _uiApplyDone;             // T123：Ui.Apply 已完成（侧栏自适应宽度在缩放完成后才可写实际像素）
        bool _applyingSidebarLayout;   // T135：正在套用侧栏布局（抑制 LayoutChanged 回写 settings 的中间态）
        ToolStripMenuItem _keepPitchItem;   // 「全局设置」→「倍速播放时保持音高」勾选项
        ToolStripMenuItem _specialDivisionItem;   // 「全局设置」→「特殊节拍细分」勾选项（T35）
        ToolStripMenuItem[] _fpsItems;    // 「全局设置」→「目标播放帧率」子项 60/120/144/180/240/480（默认 240）
        bool _beatmapStateSync;          // 正在 ApplyState 铺谱面级状态（抑制回写，防回声，T35）
        CheckBox[] _previewChecks;       // T57：预览效果 4 行可见性复选框（子控件内）
        TrackBar[] _previewSliders;      // T57：预览效果 4 行不透明度拖动条（0–100）
        bool _previewEffectsSync;        // T57：正按谱面 doc 铺面板（抑制 ValueChanged 回写）

        // Demonstration and editor tests can enter the editor directly.
        public MainForm() : this(false) { }

        internal MainForm(bool startInNavigation) : this(startInNavigation, true) { }

        internal MainForm(bool startInNavigation, bool loadSettings)
        {
            if (loadSettings) GlobalSettings.Load();
            Text = L.T("Stutter Pro 2.0  ·  osu!mania 变速生成器", "Stutter Pro 2.0  ·  osu!mania SV Editor");
            ClientSize = new Size(Ui.S(1280), Ui.S(790));
            MinimumSize = new Size(Ui.S(1090), Ui.S(690));

            // 全局设置（T24）：软件级、统一 settings.ini；必须在 BuildUi 之前读，
            // 这样「全局设置」菜单的勾选/数值一出来就是已保存的值。
            // （「时间显示格式」不占菜单项，只存 settings.ini + GlobalSettings API，由 B 的单击时间切换）

            // 别让窗口比屏幕还大：否则右边和下边的边框、控件都会被屏幕切掉
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int maxW = wa.Width - Ui.S(10);
            int maxH = wa.Height - Ui.S(52);
            if (maxW > Ui.S(300) && Width > maxW) Width = maxW;
            if (maxH > Ui.S(240) && Height > maxH) Height = maxH;
            if (MinimumSize.Width > Width) MinimumSize = new Size(Width, MinimumSize.Height);
            if (MinimumSize.Height > Height) MinimumSize = new Size(MinimumSize.Width, Height);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ui.Bg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;

            if (!startInNavigation) _docs.Add(MakeDoc());
            BuildUi();
            if (startInNavigation) BuildProjectNavigation();
            Ui.Apply(this);
            StyleNumberBoxes();
            RunAfterUiApply();

            _debounce = new Timer();
            _debounce.Interval = 160;
            _debounce.Tick += delegate
            {
                _debounce.Stop();
                // 窗体已经 Dispose（测试里会显式 Dispose；退出时也可能还有一次挂起的 Tick）：
                // 绝不能再进 Recompute——控件已释放、映射表连列都没了，会抛线程异常。
                if (IsDisposed || Disposing || _docs.Count == 0) return;
                Recompute();
            };

            // 剪贴板类型提示：本程序写入时立刻刷新，别处复制的靠定时器轮询
            RefreshClipLabel();
            _clipRefresh = delegate { RefreshClipLabel(); };
            ClipFormats.Changed += _clipRefresh;
            _clipTimer = new Timer();
            _clipTimer.Interval = 700;
            _clipTimer.Tick += delegate { RefreshClipLabel(); };
            _clipTimer.Start();

            KeyPreview = true;
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (_docs.Count > 0 && e.Control && e.KeyCode == Keys.Enter)
                {
                    CopyOutput();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
            // C9/C10：关窗时若还有未保存的项目，问“保存 / 不保存 / 取消”
            FormClosing += delegate (object s, FormClosingEventArgs e2)
            {
                if (!ConfirmExit(e2)) e2.Cancel = true;
            };

            if (startInNavigation)
            {
                RestoreProjectNavigation();
                StartProjectRecovery();
            }
            else
            {
                bool recoveredDraft = RestoreSession();
                foreach (Doc d in _docs) d.Dirty = false;
                if (recoveredDraft) MarkDirty();
            }

            _grid.SliderMode = _keepAvg.Checked;
        }

    }
}
