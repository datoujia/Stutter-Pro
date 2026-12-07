using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// ======================================================================
// 谱面图形化预览控件（阶段4；T2 建立，T15/T16 改造，2026-10-27）
//
// 渲染（T15）：
//   · 竖向轨道（无分隔线）、白色长方形 note、白色 LN、节拍细分格线；
//   · **竖直方向倒置：更晚的时间在上、更早的时间在下**；
//   · 判定线在轨道区域**底部 20%**（顶部往下 80%，见 JudgeBottomRatio），
//     判定线对应时间 = 当前播放/浏览时间（TimeAtJudgeLine）；
//   · 底部时间轴（T16）：左侧“当前时间（1ms）”、右侧“播放/暂停”键、其右“倍速拖动条”。
// 缩放（T15）：
//   · 显示区域时间跨度决定缩放：200ms（最大）~ 20000ms（最小），默认 2000ms；
//   · 共 21 级**对数**梯度：以 2000ms 为桥（级 10），每级 ×10^(1/10)；
//   · 右侧 +/− 按钮逐级缩放，「适应」键已删除；缩放值由主窗体接项目文件谱面级
//     （BeatmapDoc.ZoomSpanMs，C/T18 提供），通过 PreviewSpanMs 读写。
// 播放（T16）：
//   · 播放/暂停 + 倍速 0.2x~1.0x（0.1 步进，默认 1.0x），无音频时用内部时钟；
//   · 播放中判定线时间随播放前进（更晚的 note 从上方移向判定线）；
//   · 定时器只在播放中运行，控件隐藏/窗口最小化时自动暂停（防止后台自激）。
// 数据：C 的 src/OsuChart.cs（整谱解析 + 纯数据 + 拍线查询）。
// 集成（A）：new BeatmapPreview(); Dock = Fill; LoadBeatmap(path);
// ======================================================================
namespace StutterPro
{
    /// <summary>
    /// 谱面图形化预览控件（只读渲染 + 播放时钟；不改谱面数据）。
    /// 坐标：竖向是时间，**更晚在上、更早在下**；判定线固定在轨道区域底部 20% 处。
    /// </summary>
    partial class BeatmapPreview : Control
    {
        // ---- 视觉/行为常量（设计像素，绘制时过 Ui.S/Ui.Sf 乘 DPI 缩放）----
        /// <summary>判定线距轨道**底部**的比例（0.20 = 底部 20% 处，即顶部往下 80%）。</summary>
        internal const double JudgeBottomRatio = 0.20;

        /// <summary>缩放区间：显示区域上下边界的时间差（ms）。</summary>
        internal const double SpanMinMs = 200.0;
        internal const double SpanMaxMs = 20000.0;
        internal const double SpanDefaultMs = 2000.0;

        /// <summary>缩放级数：0..20 共 21 级，级 10 = 2000ms；每级 ×10^(1/10)。</summary>
        internal const int ZoomLevelCount = 21;
        internal const int ZoomDefaultLevel = 10;

        /// <summary>播放倍速：0.2x ~ 1.0x，步进 0.1x（内部用档位 0..8）。</summary>
        internal const double SpeedMin = 0.2;
        internal const double SpeedMax = 1.0;
        internal const double SpeedStep = 0.1;
        internal const int SpeedStepCount = 9;          // 0.2,0.3,...,1.0

        /// <summary>T38：标准节拍细分集合（全局“特殊节拍细分”未勾选时可用；含 1/12、1/16）。</summary>
        internal static readonly int[] StandardDivisors = new int[] { 0, 1, 2, 3, 4, 6, 8, 12, 16 };
        /// <summary>T38：特殊节拍细分集合（勾选后 1/1–1/16 共 16 级，含 1/5、1/7、1/9 等）。</summary>
        internal static readonly int[] SpecialDivisors = new int[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        /// <summary>T33：默认节拍细分 1/4。</summary>
        internal const int DefaultDivisor = 4;

        /// <summary>
        /// 空状态提示（P3 文案去重）：整个预览只在轨道中央显示这一处；
        /// 顶栏空状态整行留空（A 的工具条文件名标签隐藏、状态栏保留一处操作提示）。
        /// </summary>
        internal static string EmptyHint { get { return L.T("还没有打开谱面", "No beatmap open"); } }

        static readonly Color CBg = Color.FromArgb(20, 23, 28);          // 控件底色
        static readonly Color CStage = Color.FromArgb(28, 33, 41);       // 轨道底
        static readonly Color CStageEdge = Color.FromArgb(48, 56, 68);   // 轨道边框
        static readonly Color CPastShade = Color.FromArgb(26, 0, 0, 0);  // 判定线下方（已过去）压暗
        // ---- 节拍细分线配色（T26，取自用户参考图；见回报记录）--------------
        static readonly Color CLineMeasure = Color.FromArgb(189, 189, 189); // 小节交界：粗白
        static readonly Color CLineBeat = Color.FromArgb(189, 189, 189);    // 1/1：白
        static readonly Color CLineHalf = Color.FromArgb(255, 165, 0);        // 1/2：橙（T101；原红 198,0,0）
        static readonly Color CLineThird = Color.FromArgb(155, 0, 155);     // 1/3：亮紫
        static readonly Color CLineQuarter = Color.FromArgb(39, 99, 198);   // 1/4：蓝
        static readonly Color CLineSixth = Color.FromArgb(112, 50, 112);    // 1/6：暗紫
        static readonly Color CLineEighth = Color.FromArgb(198, 198, 0);    // 1/8：黄
        static readonly Color CLineOther = Color.FromArgb(124, 124, 124);   // 其它：灰
        static readonly Color CJudge = Color.FromArgb(173, 255, 47);        // 判定线：黄绿（参考图取色）
        static readonly Color CNote = Color.White;                       // note / LN 本体
        static readonly Color CLnBody = Color.FromArgb(150, 255, 255, 255);
        static readonly Color CAxisBg = Color.FromArgb(16, 19, 24);
        static readonly Color CAxisText = Color.FromArgb(126, 135, 148);
        static readonly Color CTimeText = Color.FromArgb(226, 232, 240); // 当前时间（时间轴左侧）
        static readonly Color CText = Color.FromArgb(154, 164, 178);
        static readonly Color CBtnBg = Color.FromArgb(38, 44, 53);
        static readonly Color CBtnHot = Color.FromArgb(50, 58, 70);
        static readonly Color CBtnEdge = Color.FromArgb(62, 71, 85);
        static readonly Color CBtnText = Color.FromArgb(206, 214, 224);
        static readonly Color CDisabled = Color.FromArgb(96, 104, 116);
        static readonly Color CSliderTrack = Color.FromArgb(42, 49, 59);
        static readonly Color CSliderFill = Ui.Accent;
        static readonly Color CSliderKnob = Color.FromArgb(221, 227, 234);
        // T97：变速预览区红线折线图取色（用户参考截图 红线颜色.png）
        static readonly Color CTempoRed = Color.FromArgb(180, 20, 20);
        // T97：绿线列本轮预留色（暂不绘制内容）
        static readonly Color CTempoGreen = Color.FromArgb(155, 254, 1);
        // T122：note 线青绿色（用户 R-0263，色号 #00FFCC）；绘制 alpha 200 与节拍细分线自然叠色
        static readonly Color CNoteLine = Color.FromArgb(0, 255, 204);
        static readonly Color CNoteLineDraw = Color.FromArgb(200, 0, 255, 204);
        // T130：面尾线同青色，点断虚线区分；alpha=round(200*opacity)
        static readonly Color CNoteTailLine = Color.FromArgb(0, 255, 204);
        // T122：进度区视口框（灰色=小节线色；白色 25% 填充）
        static readonly Color CProgressViewportFill = Color.FromArgb(64, 255, 255, 255);

        // ---- 谱面数据（C 的 OsuChart，只读）--------------------------------
        /// <summary>T122：note 线数据（按时间合并的押数；测试可见）。</summary>
        internal struct NoteLineInfo
        {
            public double Time;
            public int Count;
        }

        OsuChart _chart;
        int _keys = 4;
        string _title = "", _version = "";
        int _first, _last;              // 谱面第一个 / 最后一个（含 LN 尾）时间
        double _refBeat = 500;          // 第一根红线的拍长（拍线密度兜底用）
        int _maxHold;                   // 最长 LN 时长 + 1s（可见 note 二分用）
        bool _has;
        string _lastError = "";
        double _audioDurationMs;        // T38：音频结束时间（音频缺失/读取失败为 0）

        // ---- T41 预览效果（4 组可见性/不透明度；默认全 true/1.0，渲染与旧版一致）----
        bool _notesHeadsVisible = true;
        double _notesHeadsOpacity = 1.0;
        bool _holdBodiesVisible = true;
        double _holdBodiesOpacity = 1.0;
        bool _holdTailsVisible = true;
        double _holdTailsOpacity = 1.0;
        bool _beatGridVisible = true;
        double _beatGridOpacity = 1.0;
        // T122/T130：note 线/面尾线图层（默认关；与节拍细分线同绘制阶段，不改变原 4 层语义）
        bool _noteLinesVisible;
        double _noteLinesOpacity = 1.0;   // T130：默认1.0，alpha=round(200*opacity)
        bool _noteTailLinesVisible;       // T130：面尾线默认false（用户 R-0270）
        double _noteTailLinesOpacity = 1.0;
        List<NoteLineInfo> _noteLines;
        int _noteLinesChartGeneration = -1;
        List<NoteLineInfo> _noteTailLines;
        int _noteTailLinesChartGeneration = -1;
        Dictionary<long, Pen> _noteLinePens;
        Dictionary<long, Pen> _noteTailLinePens;
        // T122：进度区视口框（可上下拖动；边界=当前 note 预览可见时间窗口）
        bool _dragProgress;
        int _lastProgressDragY;

        // ---- 视图状态 -----------------------------------------------------
        double _judgeTime;              // 判定线对应时间 = 当前播放/浏览时间（ms，可为小数）
        int _zoomLevel = ZoomDefaultLevel;   // 21 级对数缩放（0..20）
        int _divisor = DefaultDivisor;  // 每拍细分（4 = 1/4 拍）
        bool _specialSubdivisions;      // T33：全局“特殊节拍细分”是否开启（A 的 GlobalSettings 接线）
        bool _suppressStateEvent;       // T33：ApplyState 期间抑制 ViewStateChanged（避免保存回环）

        // ---- 播放状态（T16；T17 起有音频时以音频时钟为准，无音频走内部时钟）----
        bool _playing;
        int _speedStep = SpeedStepCount - 1;   // 0..8，默认 1.0x
        Timer _clock;                   // 只在播放中运行；Dispose/隐藏/最小化时停
        System.Threading.Timer _hiResTick; // T58/T67：回退用补充 tick（系统 Timer 分辨率不足时）
        System.Threading.Thread _hiResThread; // T67：高精度 waitable timer 等待线程
        IntPtr _hiResTimerHandle;
        volatile bool _hiResThreadStop;
        int _hiResTickQueued;
        long _hiResTickFires;           // T67 诊断：补充 tick 回调次数
        long _hiResPostCount;           // T67 诊断：成功投递到 UI 线程次数
        int _hiResPeriodMs = 17;        // T67：补充 tick 周期
        volatile bool _hiResTimerHighRes;  // T67：当前补充 tick 是否使用高精度 waitable timer
        long _uiBusySkippedPosts;       // T78/T81：UI 交互期间被限频合并掉的帧回调次数
        long _lastBusyUiPostTicks;      // T81：Busy 限频窗口内上次投递时间
        int _busyPreviewFrameRate = 60; // T81：仅诊断/测试内部用——UI 交互期间预览保底重绘帧率（30–60，默认 60）
        long _tickPostStamp;            // T78：最近一次 BeginInvoke 投递时间（测 UI 回调延迟）
        long _uiTickLatencySum;         // T78：UI 回调延迟累计 ticks
        int _uiTickLatencyCount;
        double _uiTickLatencyLastMs, _uiTickLatencyMaxMs;
        static System.Reflection.FieldInfo _uiActivityBusyField;
        static bool _uiActivityFieldSearched;
        static Func<bool> _uiActivityBusyProviderForTest;
        /// <summary>T78：测试钩子——模拟 A 的 UiActivity.Busy（生产环境读 UiActivity.Busy）。</summary>
        internal static void SetUiActivityBusyProviderForTest(Func<bool> provider)
        {
            _uiActivityBusyProviderForTest = provider;
        }
        long _lastClockTicks;
        int _targetFrameRate = GlobalSettings.TargetFrameRateDefault;
        long _framePeriodTicks;         // T58：目标帧间隔（Stopwatch ticks）
        long _lastFramePaintTicks;      // T58：上次请求重绘时间（节流）
        long _lastViewChangedTicks;     // T58：UI 状态事件节流（≤60Hz，减少高帧率下的 UI 负载）
        int _framePaintCount;           // T58/T67：请求重绘帧数（RequestFrame 调度，非 OnPaint 实际次数；测试/诊断）
        bool _timerResolution1Ms;       // T58：高帧率时是否已 timeBeginPeriod(1)
        BeatmapAudio _audio;            // 当前谱面的音频（懒加载；无音频/失败时为 null）
        string _audioPath = "";         // 当前谱面解析出的音频绝对路径（"" = 无音频）
        string _audioError = "";        // 音频加载/播放失败原因（即使 _audio 被释放也要保留给 UI）
        string _audioFileMissing = "";  // AudioFilename 指向的文件不存在时的文件名
        bool _audioLoaded;              // 是否已尝试创建解码器
        bool _audioActive;              // 本次播放是否在用音频时钟
        bool _audioPaused;              // T25：音频流暂停但设备/缓冲保留（恢复无静音）
        bool _hasPendingAudioSeek;      // T48：播放中滚轮 seek 合并（下一次 ClockTick 应用，避免连续换渲染器）
        double _pendingAudioSeekMs;
        int _volumePercent = 100;       // T25：音量 0–100，跟随 GlobalSettings.VolumePercent（A 的 VolumeChanged 实时应用，已接线非 stub）
        bool _timeRawDisplay;           // T26：时间显示格式（false="01:01.001"，true="61001"）

        // ---- 布局缓存（实际像素）------------------------------------------
        Rectangle _header, _stage, _axis;
        Rectangle _tempo;                          // T97：变速预览区（note 区左侧）
        Rectangle _progress;                       // T101：进度预览区（变速区右侧、note 区左侧）
        Rectangle _redColumn, _greenColumn;        // T97：红线列 / 绿线列（无间隔）
        int _defaultLaneWidth;                     // T97：新默认单轨宽（旧默认宽×80%）
        float _noteHeightPx;                       // T101：固定 note 高 = 当前4K note高×1.2（所有K一致）
        double _baseBpm;                           // T97：A 传入的基准 BPM（0=自动，用最长红线区间）
        Rectangle _toolbar;                       // T58：右上角横向控件条（缩放 + / −、细分滑条）
        Rectangle _btnZoomIn, _btnZoomOut;
        Rectangle _sliderTrack, _sliderKnob;      // T58：节拍细分拖动条（横）
        Rectangle _zoomLabelRect, _divLabelRect, _divValueRect;
        Rectangle _timeText, _playBtn;             // 时间轴：左侧当前时间 / 右侧播放键
        Rectangle _timeline;                       // 时间轴主体：整谱概览条（T21，无刻度）
        Rectangle _speedTrack, _speedKnob, _speedLabel;  // 时间轴：倍速拖动条
        int _judgeY;
        double _pxPerMs = 0.1;

        // ---- T67 P0：静态 UI 层缓存 / 帧时间遥测 ---------------------------
        Bitmap _staticCache;                  // Header + Controls + AxisStatic + StageStatic 合成位图
        int _staticCacheSignature;            // 静态像素签名（状态变化才重建）
        int _staticCacheBuildCount;           // 诊断：缓存重建次数
        double _staticCacheBuildLastMs;       // 诊断：最近一次重建耗时
        long _paintCount;                     // 诊断：OnPaint 次数
        long _dynamicPaintCount;              // 诊断：实际重画动态层的次数（无变化不重绘验证）
        long _paintTicksTotal;                // 诊断：OnPaint 累计 Stopwatch ticks
        double _paintLastMs, _paintMaxMs;     // 诊断：最近/最大单帧 ms
        int _telemetryFramesUntilLog;         // T67：可选帧时间日志（env SP_FRAME_TELEMETRY=1）

        // ---- G1sync 受限接口（不接生产 pattern 区；仅同画布 hook/快照/输入）----
        ISvPatternPainter _patternPainter;
        Rectangle _patternRect;
        PreviewPatternViewState _patternViewState = new PreviewPatternViewState();
        bool _patternFocus;
        bool _patternPointerInside;
        bool _patternCapture;
        long _actualPaintId;
        long _buildGridLinesCalls;
        long _patternGeometryRevision;
        bool _patternChartSeen;
        long _patternChartGeneration;
        bool _patternForceDynamic;
        int _patternTrackCountForTest = -1;
        bool _hostPatternEnabled;
        PatternBoundaryReason _patternBoundaryReason;
        int _patternMinOperableViewport;
        string[] _hostPatternTrackIds;
        string[] _hostPatternTrackTitles;
        bool[] _hostPatternTrackVisible;
        string[] _hostPatternTrackStatus;
        int _patternBarBuildCount;
        bool _releasingPatternCapture;
        long _buildGridLinesCallsThisFrame;
        long _lineSnapshotBuildCount;
        long _linePrimitiveBuildCount;
        int _patternGeometrySignature;
        PreviewGridSnapshot _lastGridSnapshot;
        PreviewLineSnapshot _lastLineSnapshot;
        PreviewPaintFrame _lastPaintFrame;
        Form _patternForm;
        List<GridLine> _currentPaintLines;
        double _currentPaintFromMs, _currentPaintToMs;
        int _currentPaintDivisor;
        PreviewEmptyReason _currentPaintGridReason;
        // 常用 GDI+ 资源缓存（避免每帧创建/销毁）
        SolidBrush _brushStage, _brushPast, _brushJudge;
        Pen _penStageEdge, _penFrameEdge;
        Pen[] _gridPens; double _gridPensOpacity = -1;
        SolidBrush _noteBrush, _bodyBrush, _tailBrush;
        double _noteBrushOp = -1, _bodyBrushOp = -1, _tailBrushOp = -1;
        SolidBrush _brushTimelineFill, _brushTimelineBase, _axisBgBrush;
        Pen _penTimelineBaseEdge;
        SolidBrush _tempoRedFill;              // T97：红线填充（#B41414 20%）
        Pen _tempoRedLine;                     // T97：红线折线
        Pen _tempoBaseLine;                    // T97：基准BPM 红色点断虚线
        Pen _tempoConnectorPen;                // T101：红线变化点→右边缘连接线（1px #B41414）
        Pen _progressRedPen;                   // T101：进度区红线折线（1px 半透明）
        Pen _progressGreenPen;                 // T101：进度区绿线横线（1px 半透明）
        Bitmap _progressCache;                 // T101：进度区内容缓存（与 judge 无关，仅 base/chart/几何变化时重建）
        int _progressCacheKey;
        int _progressCacheBuildCount;
        SolidBrush _progressViewportFill;      // T122：进度区视口框白色 25% 填充
        Pen _penProgressViewport;              // T122：进度区视口框灰色边（粗细同小节线）
        long _lastDynamicSignature = long.MinValue;  // 动态层签名（无变化不重绘）
        bool _lastDynamicHas;
        int _chartGeneration;                  // T68：谱面身份/世代（切谱/重载强制缓存失效）
        bool _frameTelemetryLogEnabled;         // T68：env 开关只读一次（避免每帧 GetEnvironmentVariable）

        // ---- 交互状态 -----------------------------------------------------
        const int HotNone = 0, HotZoomIn = 1, HotZoomOut = 2, HotSlider = 3, HotPlay = 4, HotSpeed = 5, HotTimeline = 6, HotTime = 7, HotProgress = 8;
        const int HotTimeMode = 9, HotDistanceMode = 10;
        int _hot = HotNone;
        bool _dragSlider, _dragSpeed;
        bool _dragTimeline;                        // 正在拖动整谱概览条（T21）
        bool _resumeAfterScrub;                    // 拖动前正在播放 → 松开后恢复播放（音频同步 seek）

        /// <summary>视图变了（滚动/缩放/细分/播放推进）：A 可以接到状态栏。</summary>
        public event EventHandler ViewChanged;
        /// <summary>缩放区间变了（用户点 +/− 或程序设置 PreviewSpanMs）：A 写回 BeatmapDoc.ZoomSpanMs。</summary>
        public event EventHandler PreviewSpanChanged;
        /// <summary>播放/暂停状态变了。</summary>
        public event EventHandler PlaybackStateChanged;
        /// <summary>T26：用户单击时间区域切换了显示格式（A 写回全局设置）。</summary>
        public event EventHandler TimeDisplayModeChanged;
        /// <summary>T33：谱面级视图状态（位置/倍速/细分/缩放）被用户或程序改变时触发；
        /// 连续播放 tick 不触发（只在暂停/seek/改倍速/改细分/改缩放时）。供 A 自动保存可选。</summary>
        public event EventHandler ViewStateChanged;
        /// <summary>T58：目标帧率变化（由 GlobalSettings 事件或程序设置触发）。</summary>
        public event EventHandler TargetFrameRateChanged;

        // ---- 目标播放帧率（60/120/144/180/240/480，默认 240）----
        /// <summary>目标播放帧率（60/120/144/180/240/480；非法值回退 240）。</summary>
        public int TargetFrameRate
        {
            get { return _targetFrameRate; }
            set
            {
                int v = GlobalSettings.NormalizeFrameRate(value);
                if (v == _targetFrameRate) return;
                _targetFrameRate = v;
                ApplyTargetFrameRate();
                if (TargetFrameRateChanged != null) TargetFrameRateChanged(this, EventArgs.Empty);
            }
        }

        // ---- T97：变速预览基准 BPM（A 的「变速设置」调用）------------------
        /// <summary>T97：A 在载谱/切页签/修改基准后调用；effective≤0/NaN/∞ 视为自动（最长红线区间）。</summary>
        public void SetBaseBpm(double effectiveBpm)
        {
            double v = SanitizeBaseBpm(effectiveBpm);
            if (Math.Abs(v - _baseBpm) < 1e-9) return;
            _baseBpm = v;
            RebuildDistanceMap();
            InvalidateAverageSpeedMap();
            Invalidate();   // 红线轨/基准线/缓存失效重绘
        }

        /// <summary>T97：当前生效基准 BPM（显式值优先；0=自动取最长红线区间，无红线回退 120）。</summary>
        public double BaseBpm { get { return EffectiveBaseBpm; } }

        static double SanitizeBaseBpm(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return 0;
            return v > 10000 ? 10000 : v;
        }

        /// <summary>T97：显式基准（A 传入）；0=自动。</summary>
        internal double ExplicitBaseBpm { get { return _baseBpm; } }

        /// <summary>T97：当前生效基准 BPM（0 时用 C 的默认算法，再回退 120）。</summary>
        internal double EffectiveBaseBpm
        {
            get
            {
                if (_baseBpm > 0) return _baseBpm;
                double fallback = 0;
                try { if (_chart != null) fallback = _chart.ComputeDefaultBaseBpm(); }
                catch { fallback = 0; }
                return fallback > 0 ? fallback : 120.0;
            }
        }

        /// <summary>T97：谱面最大红线 BPM（无红线返回 0）。</summary>
        internal double MaxRedBpm
        {
            get
            {
                if (_chart == null) return 0;
                double max = 0;
                List<OsuTimingPoint> reds = _chart.UninheritedPoints;
                for (int i = 0; i < reds.Count; i++)
                {
                    if (reds[i].Uninherited && reds[i].Bpm > max) max = reds[i].Bpm;
                }
                return max;
            }
        }

        /// <summary>红线轨的可见范围从右向左递增。</summary>
        internal int TempoXForBpm(double bpm)
        {
            EnsureLeftTrackScales();
            return LeftTrackX(0, bpm, _redColumn);
        }

        /// <summary>T97/T101：BPM → 指定列/进度区横坐标（同一映射规则）。</summary>
        int BpmToX(Rectangle rc, double bpm)
        {
            if (rc.Width < 2) return rc.Right;
            if (double.IsNaN(bpm) || double.IsInfinity(bpm) || bpm < 0) bpm = 0;
            double baseB = EffectiveBaseBpm;
            if (baseB <= 0) baseB = 120;
            double maxB = MaxRedBpm;
            double left = rc.Left;
            double right = rc.Right;
            double half = rc.Width / 2.0;
            double center = left + half;
            double x;
            bool logLeft = maxB > baseB * 2.0;
            if (bpm <= baseB)
            {
                // 中线→右边缘：线性，base→center，0→right
                x = right - (bpm / baseB) * half;
            }
            else if (logLeft && maxB > baseB)
            {
                // 中线→左边缘：对数，base→center，maxB→left
                double t = Math.Log(bpm / baseB) / Math.Log(maxB / baseB);
                if (t < 0) t = 0;
                if (t > 1) t = 1;
                x = center - t * half;
            }
            else
            {
                // 常规线性：中线→左边缘 = base→2×base
                x = right - (bpm / (2.0 * baseB)) * rc.Width;
            }
            if (x < left) x = left;
            if (x > right) x = right;
            return (int)Math.Round(x);
        }

        /// <summary>T101 诊断：进度区缓存重建次数。</summary>
        internal int ProgressCacheBuildCount { get { return _progressCacheBuildCount; } }

        /// <summary>T97：参考截图红线色 #B41414（RGB 180,20,20）。</summary>
        internal static Color TempoRedColor { get { return CTempoRed; } }
        /// <summary>T97：绿线列预留色 #9BFE01（本轮不绘制内容）。</summary>
        internal static Color TempoGreenColor { get { return CTempoGreen; } }
        internal static Color PreviewBarGreenFillColorForTest { get { return WithLayerOpacity(CTempoGreen, 0.20); } }
        internal static Color BaseOneXLineColorForTest { get { return CTempoGreen; } }

        /// <summary>T58：请求重绘帧数（RequestFrame 调度次数，非 OnPaint 实际次数；测试/诊断用）。</summary>
        internal int FramePaintCount { get { return _framePaintCount; } }

        // ---- G1sync 受限接口（只给同画布 painter/测试；不接生产 pattern UI）----
        internal long ActualPaintId { get { return _actualPaintId; } }
        internal ISvPatternPainter PatternPainter { get { return _patternPainter; } }
        internal long BuildGridLinesCallsForTest { get { return _buildGridLinesCalls; } }
        internal long LineSnapshotBuildCallsForTest { get { return _lineSnapshotBuildCount; } }
        internal long LinePrimitiveBuildCountForTest { get { return _linePrimitiveBuildCount; } }
        internal PreviewGridSnapshot LastGridSnapshotForTest { get { return _lastGridSnapshot; } }
        internal PreviewLineSnapshot LastLineSnapshotForTest { get { return _lastLineSnapshot; } }
        internal PreviewPaintFrame LastPaintFrameForTest { get { return _lastPaintFrame; } }
        internal bool PatternFocusForTest { get { return _patternFocus; } }
        internal bool PatternCaptureForTest { get { return _patternCapture; } }
        internal long PatternChartGeneration { get { return _chartGeneration; } }
        internal Rectangle PatternDropBounds { get { return _patternRect; } }
        internal PreviewPatternViewState PatternViewStateForTest { get { return _patternViewState; } }
        internal void RequestFrameForTest(long nowTicks)
        {
            _lastFramePaintTicks = 0;
            RequestFrame(nowTicks);
        }
        bool[] _hostPatternTrackMixed;
        internal void SetPatternTracksForHost(string[] ids, string[] titles, bool[] visible, string[] status, bool[] mixed = null)
        {
            _hostPatternTrackIds = ids;
            IndexPatternTracks(ids);
            _hostPatternTrackTitles = titles;
            _hostPatternTrackVisible = visible;
            _hostPatternTrackMixed = mixed;
            _hostPatternTrackStatus = status;
            _hostPatternEnabled = ids != null && ids.Length > 0;
            if (!_hostPatternEnabled)
            {
                _patternRect = Rectangle.Empty;
                _patternBoundaryReason = PatternBoundaryReason.None;
            }
            _patternGeometryRevision++;
            RecalcLayout();
            Invalidate();
        }
        internal void InvalidatePatternForHost()
        {
            if (!_patternRect.IsEmpty) Invalidate(_patternRect);
        }
        internal Rectangle PatternBoundsForHost { get { return _patternRect; } }
        int _patternLayoutLeft;
        internal int MinimumPatternHostWidth
        {
            get { return _patternLayoutLeft + _patternMinOperableViewport + PreviewLayoutPixel(8); }
        }

        internal bool TryGetMappingTrackOffset(string trackId, int currentOffset, out int offset)
        {
            offset = currentOffset;
            if (_hostPatternTrackIds == null || _patternRect.Width <= 0) return false;
            int index = Array.IndexOf(_hostPatternTrackIds, trackId);
            if (index < 1) return false;
            int width = LayoutTrackWidth(index);
            int left = LayoutTrackStart(index);
            int right = left + width;
            if (left < offset || width > _patternRect.Width) offset = left;
            else if (right > offset + _patternRect.Width) offset = right - _patternRect.Width;
            offset = Math.Max(0, Math.Min(offset, LayoutTrackStart(_hostPatternTrackIds.Length) - _patternRect.Width));
            return true;
        }

        internal void SeekMappingTime(double time) { SeekJudgeTime(time, true); }
        internal int HostTrackCountForTest { get { return _hostPatternTrackIds == null ? -1 : _hostPatternTrackIds.Length; } }
        internal int PatternBarBuildCountForTest { get { return _patternBarBuildCount; } }

        internal void SetPatternBarsForHost(PreviewBarSnapshot[] bars)
        {
            IndexPatternBars(bars);
            _patternGeometryRevision++;
            RecalcLayout();
            Invalidate();
        }
        internal PatternBoundaryReason PatternBoundaryReasonForHost { get { return _patternBoundaryReason; } }
        internal void RefreshHostPatternLayout()
        {
            RecalcLayout();
            InvalidatePatternForHost();
        }
        internal int PatternTrackCountForTest
        {
            get { return _patternTrackCountForTest; }
            set { _patternTrackCountForTest = value; Invalidate(); }
        }
        internal Rectangle PatternBoundsForTest
        {
            get { return _patternRect; }
            set
            {
                _patternRect = value;
                _patternGeometryRevision++;
                if (!_patternRect.IsEmpty) Invalidate(_patternRect);
            }
        }
        internal void AttachPatternPainter(ISvPatternPainter painter)
        {
            if (object.ReferenceEquals(_patternPainter, painter)) return;
            DetachPatternPainter();
            _patternPainter = painter;
            _patternFocus = false;
            _patternCapture = false;
            _patternChartSeen = false;
            _patternChartGeneration = -1;
            if (!_patternRect.IsEmpty) Invalidate(_patternRect);   // 新 painter 首帧覆盖
        }
        internal void DetachPatternPainter()
        {
            ISvPatternPainter old = _patternPainter;
            if (old != null || _patternCapture)
            {
                try { ClearPatternTransient(); } catch { }
            }
            _patternPainter = null;
            _patternFocus = false;
            _patternCapture = false;
            _patternPointerInside = false;
            if (_patternViewState != null) _patternViewState.ClearAll();
            if (old != null) { try { old.OnPatternDetached(); } catch { } }
            if (!_patternRect.IsEmpty) Invalidate(_patternRect);   // 静态背景覆盖旧 pattern
        }
        internal void SetPatternBoundsForTest(Rectangle r) { PatternBoundsForTest = r; }

        /// <summary>T58：目标帧间隔（Stopwatch ticks；测试用）。</summary>
        internal long FramePeriodTicks { get { return _framePeriodTicks; } }

        /// <summary>T58：当前时钟定时器间隔 ms（测试用；未运行返回 0）。</summary>
        internal int ClockIntervalMs { get { return _clock == null ? 0 : _clock.Interval; } }

        /// <summary>T58/T67：补充 tick 是否在运行（测试用）。</summary>
        internal bool HiResTickActive { get { return _hiResThread != null || _hiResTick != null; } }
        /// <summary>T67 诊断：是否已启用高精度 waitable timer（false=退回系统 Timer）。</summary>
        internal bool HiResTimerHighResolution { get { return _hiResTimerHighRes; } }

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string name, uint flags, uint access);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr routine, IntPtr arg, bool resume);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr h);
        const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002;
        const uint TIMER_ALL_ACCESS = 0x1F0003;

        /// <summary>T58：根据目标帧率设置时钟间隔/高分辨率定时器（不改变播放逻辑）。</summary>
        void ApplyTargetFrameRate()
        {
            _framePeriodTicks = Math.Max(1, Stopwatch.Frequency / Math.Max(1, _targetFrameRate));
            if (_clock != null)
            {
                // WinForms Timer 分辨率约 15.6ms，所有档位主要由 _hiResTick 驱动；重绘按目标周期节流。
                try { _clock.Interval = 15; } catch { }
                if (_clock.Enabled)
                {
                    // 播放期间使用 1ms 系统定时器分辨率，确保 60/120/144/180/240/480 的补充 tick 精度；
                    // 暂停/释放时恢复（不影响播放逻辑，仅刷新精度）。
                    BeginHighResTimerIfNeeded();
                    if (_playing) RestartHiResTick();
                }
            }
        }

        /// <summary>T58/T67：启动补充 tick（所有目标帧率；回调统一投递到 UI 线程）。
        /// 优先使用 Win10 1803+ 高精度 waitable timer（2/4/8/17ms 均可达）；
        /// 不可用时退回 System.Threading.Timer（受系统 15.6ms 分辨率限制，优雅降级）。</summary>
        void RestartHiResTick()
        {
            StopHiResTick();
            if (!_playing || _targetFrameRate < 60) return;
            _hiResPeriodMs = Math.Max(1, (int)Math.Floor(1000.0 / _targetFrameRate));
            IntPtr h = IntPtr.Zero;
            try
            {
                h = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
                if (h != IntPtr.Zero && !TryPrepareGpuQpcTimer(h))
                {
                    long due = -((long)_hiResPeriodMs * 10000L);   // 相对 100ns
                    if (!SetWaitableTimer(h, ref due, _hiResPeriodMs, IntPtr.Zero, IntPtr.Zero, false))
                    {
                        try { CloseHandle(h); } catch { }
                        h = IntPtr.Zero;
                    }
                }
            }
            catch { if (h != IntPtr.Zero) { try { CloseHandle(h); } catch { } } h = IntPtr.Zero; }

            if (h != IntPtr.Zero)
            {
                _hiResTimerHandle = h;
                _hiResTimerHighRes = true;
                _hiResThreadStop = false;
                var wait = _gpuQpcScheduleActive ? (System.Threading.ThreadStart)GpuQpcWaitLoop : (System.Threading.ThreadStart)HiResWaitLoop;
                _hiResThread = new System.Threading.Thread(wait);
                _hiResThread.IsBackground = true;
                _hiResThread.Name = "SP-HiResTick";
                _hiResThread.Start();
            }
            else
            {
                _hiResTimerHighRes = false;
                try { _hiResTick = new System.Threading.Timer(OnHiResTick, null, 0, _hiResPeriodMs); }
                catch { _hiResTick = null; }
            }
        }

        /// <summary>T67：高精度 waitable timer 等待线程——到点投递一次 ClockTick 到 UI 线程。</summary>
        void HiResWaitLoop()
        {
            while (!_hiResThreadStop)
            {
                uint r = WaitForSingleObject(_hiResTimerHandle, 50);
                if (_hiResThreadStop) break;
                if (r == 0) OnHiResTick(null);
            }
        }

        void StopHiResTick()
        {
            _hiResThreadStop = true;
            _gpuQpcScheduleActive = false;
            System.Threading.Thread th = _hiResThread;
            if (th != null)
            {
                try { th.Join(120); } catch { }
                _hiResThread = null;
            }
            if (_hiResTimerHandle != IntPtr.Zero)
            {
                try { CloseHandle(_hiResTimerHandle); } catch { }
                _hiResTimerHandle = IntPtr.Zero;
            }
            if (_hiResTick != null)
            {
                try { _hiResTick.Dispose(); } catch { }
                _hiResTick = null;
            }
            _hiResTickQueued = 0;
            _hiResTimerHighRes = false;
        }

        void OnHiResTick(object state)
        {
            System.Threading.Interlocked.Increment(ref _hiResTickFires);
            if (!_playing || IsDisposed || !IsHandleCreated) return;
            // T78/T81：A 的左侧栏拖动/展开/折叠/拖高等高优先级交互期间，把预览帧回调
            // **限频**到 ~60fps（而不是完全停掉）：单 pending 合并、只保最新，UI 动画 tick 之间
            // 仍给预览留出绘制机会，预览 notes/判定线/时间持续动；交互结束后自动恢复目标帧率。
            if (IsUiActivityBusy())
            {
                long now = Stopwatch.GetTimestamp();
                long minTicks = Stopwatch.Frequency / Math.Max(1, _busyPreviewFrameRate);
                if (_lastBusyUiPostTicks != 0 && now - _lastBusyUiPostTicks < minTicks)
                {
                    System.Threading.Interlocked.Increment(ref _uiBusySkippedPosts);
                    return;
                }
                _lastBusyUiPostTicks = now;
            }
            else
            {
                _lastBusyUiPostTicks = 0;
            }
            if (System.Threading.Interlocked.Exchange(ref _hiResTickQueued, 1) == 1) return;
            try
            {
                _tickPostStamp = Stopwatch.GetTimestamp();
                BeginInvoke(new Action(delegate
                {
                    long postStamp = _tickPostStamp;
                    _hiResTickQueued = 0;
                    if (postStamp != 0)
                    {
                        long elapsed = Stopwatch.GetTimestamp() - postStamp;
                        double lat = elapsed * 1000.0 / Stopwatch.Frequency;
                        _uiTickLatencyLastMs = lat;
                        _uiTickLatencySum += elapsed;
                        _uiTickLatencyCount++;
                        if (lat > _uiTickLatencyMaxMs) _uiTickLatencyMaxMs = lat;
                    }
                    if (_playing) ClockTick();
                }));
                System.Threading.Interlocked.Increment(ref _hiResPostCount);
            }
            catch { _hiResTickQueued = 0; }
        }

        /// <summary>T78/T81：读取 A 的 UiActivity.Busy（反射缓存；字段未落地时视为 false）。
        /// 冻结契约：依赖 `StutterPro.UiActivity` 类名与 `Busy` 字段名；A 若改名/移类会**静默退化**
        /// （B 视为不 Busy，预览不再限频让路），改名须通知 B/Lead 同步。</summary>
        static bool IsUiActivityBusy()
        {
            if (_uiActivityBusyProviderForTest != null) return _uiActivityBusyProviderForTest();
            if (!_uiActivityFieldSearched)
            {
                _uiActivityFieldSearched = true;
                try
                {
                    // 冻结契约：不要改 UiActivity/Busy 名；缺失时下面直接返回 false（优雅退化）。
                    Type t = Type.GetType("StutterPro.UiActivity");
                    if (t != null)
                        _uiActivityBusyField = t.GetField("Busy",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Static);
                }
                catch { }
            }
            if (_uiActivityBusyField == null) return false;
            try
            {
                object v = _uiActivityBusyField.GetValue(null);
                return v is bool && (bool)v;
            }
            catch { return false; }
        }

        /// <summary>T78/T81 诊断/测试：UI 交互期间被限频合并掉的帧回调次数。</summary>
        internal long UiBusySkippedPosts { get { return _uiBusySkippedPosts; } }

        /// <summary>T81：仅诊断/测试内部用——UI 交互期间预览保底重绘帧率（30–60，默认 60；无用户设置）。</summary>
        internal int BusyPreviewFrameRate
        {
            get { return _busyPreviewFrameRate; }
            set { _busyPreviewFrameRate = value < 30 ? 30 : (value > 60 ? 60 : value); }
        }

        /// <summary>T78 诊断：UI 帧回调排队深度（0/1，单 pending 合并）。</summary>
        internal int UiTickPending { get { return _hiResTickQueued; } }
        /// <summary>T78 诊断：最近 UI 帧回调延迟 ms（从 BeginInvoke 到执行）。</summary>
        internal double UiTickLatencyLastMs { get { return _uiTickLatencyLastMs; } }
        /// <summary>T78 诊断：UI 帧回调延迟峰值 ms。</summary>
        internal double UiTickLatencyMaxMs { get { return _uiTickLatencyMaxMs; } }
        /// <summary>T78 诊断：UI 帧回调平均延迟 ms。</summary>
        internal double UiTickLatencyAverageMs
        {
            get { return _uiTickLatencyCount == 0 ? 0 : _uiTickLatencySum * 1000.0 / Stopwatch.Frequency / _uiTickLatencyCount; }
        }

        /// <summary>T78 诊断/测试：当前是否检测到 A 的 UiActivity.Busy。</summary>
        internal bool UiActivityBusyNow { get { return IsUiActivityBusy(); } }

        /// <summary>T67 诊断：补充 tick 回调整次数。</summary>
        internal long HiResTickFires { get { return _hiResTickFires; } }
        /// <summary>T67 诊断：成功投递到 UI 线程次数。</summary>
        internal long HiResPostCount { get { return _hiResPostCount; } }

        /// <summary>T58：播放期间使用 1ms 定时器分辨率（提升 tick 精度）；暂停/释放时恢复。</summary>
        void BeginHighResTimerIfNeeded()
        {
            if (_timerResolution1Ms) return;
            try { timeBeginPeriod(1); _timerResolution1Ms = true; } catch { }
        }

        void EndHighResTimerIfNeeded()
        {
            if (!_timerResolution1Ms) return;
            try { timeEndPeriod(1); } catch { }
            _timerResolution1Ms = false;
        }

        /// <summary>T58/T81：按目标帧率节流重绘（时钟每 tick 仍更新，避免超调/漏拍）。
        /// T81：UI 交互（A 的 UiActivity.Busy）期间降到 BusyPreviewFrameRate（约 60fps），
        /// 保证预览动画继续动、同时给 UI 动画留出消息循环时间。</summary>
        void RequestFrame(long nowTicks)
        {
            bool busy = IsUiActivityBusy();
            long period = busy
                ? Math.Max(1, Stopwatch.Frequency / Math.Max(1, _busyPreviewFrameRate))
                : _framePeriodTicks;
            if (_gpuQpcScheduleActive && !busy)
            {
                if (nowTicks < _gpuQpcRequestDeadline) return;
                _gpuQpcRequestDeadline = NextGpuQpcDeadline(_gpuQpcRequestDeadline, nowTicks, period);
                _lastFramePaintTicks = nowTicks;
            }
            else
            {
                if (_lastFramePaintTicks != 0 && nowTicks - _lastFramePaintTicks < period) return;
                if (_lastFramePaintTicks == 0 || nowTicks - _lastFramePaintTicks > period * 2)
                    _lastFramePaintTicks = nowTicks;
                else
                    _lastFramePaintTicks += period;   // 累积节拍，长期平均=目标帧率
            }
            _framePaintCount++;
            // T67：只失效动态区域（Stage 的 notes/格线/判定线、时间文本、时间轴填充/播放头）；
            // 静态层由缓存复用，不再整控件 Invalidate。
            if (_stage.Width > 0 && _stage.Height > 0) Invalidate(_stage);
            if (LeftSvDrawing && _tempo.Width > 0 && _tempo.Height > 0) Invalidate(_tempo);   // T97：变速预览区动态层
            if (_progress.Width > 0 && _progress.Height > 0) Invalidate(_progress);   // T101：进度预览区
            if (_has)
            {
                if (_axis.Width > 0) Invalidate(_axis);
                if (_timeline.Width > 0)
                {
                    Rectangle tl = _timeline;
                    tl.Inflate(PreviewLayoutPixel(2), PreviewLayoutPixel(10));
                    Invalidate(tl);
                }
            }
            // G1sync：pattern 不在旧动态区时必须随正常/Busy 帧一起失效。
            if (RightSvDrawing && _patternPainter != null && !_patternRect.IsEmpty) Invalidate(_patternRect);
            // ViewChanged（状态栏/文件名等）最多 60Hz；Busy 期间跳过，优先保证 UI 动画/预览绘制
            if (!busy && (_lastViewChangedTicks == 0 ||
                nowTicks - _lastViewChangedTicks >= Stopwatch.Frequency / 60))
            {
                _lastViewChangedTicks = nowTicks;
                FireViewChanged();
            }
        }
        /// <summary>T41：4 组预览效果（可见性/不透明度）任一实际变化时触发（A 的 T42 面板可选订阅）。</summary>
        public event EventHandler PreviewLayersChanged;

        // ---- T41：预览效果 4 组公开 API（A 的 T42 面板调用；B 只维护内存值）----
        /// <summary>组0：note 与面头是否可见（默认 true）。</summary>
        public bool NotesAndHeadsVisible
        {
            get { return _notesHeadsVisible; }
            set { if (_notesHeadsVisible == value) return; _notesHeadsVisible = value; RecalcLayout(); FirePreviewLayersChanged(); }
        }
        /// <summary>组0：note 与面头不透明度（0..1，默认 1.0，越界夹紧）。</summary>
        public double NotesAndHeadsOpacity
        {
            get { return _notesHeadsOpacity; }
            set { double v = ClampOpacity(value); if (Math.Abs(v - _notesHeadsOpacity) < 1e-9) return; _notesHeadsOpacity = v; FirePreviewLayersChanged(); }
        }
        /// <summary>组1：面身（LN 体）是否可见（默认 true）。</summary>
        public bool HoldBodiesVisible
        {
            get { return _holdBodiesVisible; }
            set { if (_holdBodiesVisible == value) return; _holdBodiesVisible = value; FirePreviewLayersChanged(); }
        }
        /// <summary>组1：面身不透明度（0..1，默认 1.0）。</summary>
        public double HoldBodiesOpacity
        {
            get { return _holdBodiesOpacity; }
            set { double v = ClampOpacity(value); if (Math.Abs(v - _holdBodiesOpacity) < 1e-9) return; _holdBodiesOpacity = v; FirePreviewLayersChanged(); }
        }
        /// <summary>组2：面尾（LN 尾三角）是否可见（默认 true）。</summary>
        public bool HoldTailsVisible
        {
            get { return _holdTailsVisible; }
            set { if (_holdTailsVisible == value) return; _holdTailsVisible = value; FirePreviewLayersChanged(); }
        }
        /// <summary>组2：面尾不透明度（0..1，默认 1.0）。</summary>
        public double HoldTailsOpacity
        {
            get { return _holdTailsOpacity; }
            set { double v = ClampOpacity(value); if (Math.Abs(v - _holdTailsOpacity) < 1e-9) return; _holdTailsOpacity = v; FirePreviewLayersChanged(); }
        }
        /// <summary>组3：节拍细分格线（小节/拍/细分线）是否可见（默认 true）。</summary>
        public bool BeatGridVisible
        {
            get { return _beatGridVisible; }
            set { if (_beatGridVisible == value) return; _beatGridVisible = value; FirePreviewLayersChanged(); }
        }
        /// <summary>组3：节拍细分格线不透明度（0..1，默认 1.0）。</summary>
        public double BeatGridOpacity
        {
            get { return _beatGridOpacity; }
            set { double v = ClampOpacity(value); if (Math.Abs(v - _beatGridOpacity) < 1e-9) return; _beatGridOpacity = v; FirePreviewLayersChanged(); }
        }

        /// <summary>T122：note 线图层（默认 false；A 的预览效果第 5 子项控制）。
        /// 在 note 时间按押数画青绿线（普通 note+LN 面头，按时间合并；不含面身/面尾）。</summary>
        public bool NoteLinesVisible
        {
            get { return _noteLinesVisible; }
            set { if (_noteLinesVisible == value) return; _noteLinesVisible = value; FirePreviewLayersChanged(); }
        }

        /// <summary>T130：note 线不透明度（0..1，默认 1.0；实际 alpha=round(200*opacity)）。</summary>
        public double NoteLinesOpacity
        {
            get { return _noteLinesOpacity; }
            set { double v = ClampOpacity(value); if (Math.Abs(v - _noteLinesOpacity) < 1e-9) return; _noteLinesOpacity = v; FirePreviewLayersChanged(); }
        }

        /// <summary>T130：面尾线（note线附属项）是否可见；默认 false；父 note线不可见/不透明0时不渲染但状态保留。</summary>
        public bool NoteTailLinesVisible
        {
            get { return _noteTailLinesVisible; }
            set { if (_noteTailLinesVisible == value) return; _noteTailLinesVisible = value; FirePreviewLayersChanged(); }
        }

        /// <summary>T130：面尾线不透明度（0..1，默认 1.0）。</summary>
        public double NoteTailLinesOpacity
        {
            get { return _noteTailLinesOpacity; }
            set { double v = ClampOpacity(value); if (Math.Abs(v - _noteTailLinesOpacity) < 1e-9) return; _noteTailLinesOpacity = v; FirePreviewLayersChanged(); }
        }


        static double ClampOpacity(double v)
        {
            if (v < 0) return 0;
            if (v > 1) return 1;
            return v;
        }

        void FirePreviewLayersChanged()
        {
            if (_noteCapture && (NoteEditArea().IsEmpty || (_noteGesture == NoteGesture.Create && _notesHeadsOpacity <= 0))) EndNotePointer(true);
            if (_patternPainter != null && !RightSvDrawing) _patternPainter.ClearPatternHover();
            UpdatePreviewControlsHover(_previewControlsHover);
            Invalidate();
            if (PreviewLayersChanged != null) PreviewLayersChanged(this, EventArgs.Empty);
        }

        /// <summary>T41：按不透明度缩放颜色 alpha（1.0=原样，0=全透明）。</summary>
        internal static Color WithLayerOpacity(Color c, double opacity)
        {
            double a = c.A * ClampOpacity(opacity);
            int ia = (int)Math.Round(a);
            if (ia <= 0) return Color.FromArgb(0, c.R, c.G, c.B);
            if (ia > 255) ia = 255;
            return Color.FromArgb(ia, c.R, c.G, c.B);
        }

        public BeatmapPreview()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                     ControlStyles.Opaque, true);
            // OnPaint always restores the opaque static cache over the invalid region.
            // Avoid a redundant full-size WinForms background fill before that copy.
            BackColor = CBg;
            TabStop = true;
            DoubleBuffered = true;
            try { _frameTelemetryLogEnabled = Environment.GetEnvironmentVariable("SP_FRAME_TELEMETRY") == "1"; }
            catch { _frameTelemetryLogEnabled = false; }
            HookGlobalSettings();
        }

        /// <summary>时钟/定时器/音频停止释放；控件 Dispose 后不再有任何后台回调。</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeLayoutAdjustment();
                DisposeGpuPreview();
                DisposeSvEffectSurfaces();
                DetachPatternPainter();
                if (_patternForm != null) { try { _patternForm.Deactivate -= OnPatternFormDeactivate; } catch { } _patternForm = null; }
                UnhookGlobalSettings();
                ResetDragStates();
                StopClock(true);
                DisposeAudio();
                DisposeBackgroundResources();
                DisposeNoteAlignmentResources();
                ReleaseRenderCaches();
            }
            if (disposing && _previewControlsTip != null) _previewControlsTip.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>T67：释放静态层缓存与常用 GDI+ 资源。</summary>
        void ReleaseRenderCaches()
        {
            DisposePlaybackFonts();
            ReleaseStaticSurface();
            if (_staticCache != null) { try { _staticCache.Dispose(); } catch { } _staticCache = null; }
            if (_brushStage != null) { try { _brushStage.Dispose(); } catch { } _brushStage = null; }
            if (_brushPast != null) { try { _brushPast.Dispose(); } catch { } _brushPast = null; }
            if (_brushJudge != null) { try { _brushJudge.Dispose(); } catch { } _brushJudge = null; }
            if (_penStageEdge != null) { try { _penStageEdge.Dispose(); } catch { } _penStageEdge = null; }
            if (_penFrameEdge != null) { try { _penFrameEdge.Dispose(); } catch { } _penFrameEdge = null; }
            if (_gridPens != null) { for (int i = 0; i < _gridPens.Length; i++) if (_gridPens[i] != null) { try { _gridPens[i].Dispose(); } catch { } } _gridPens = null; _gridPensOpacity = -1; }
            if (_noteBrush != null) { try { _noteBrush.Dispose(); } catch { } _noteBrush = null; _noteBrushOp = -1; }
            if (_bodyBrush != null) { try { _bodyBrush.Dispose(); } catch { } _bodyBrush = null; _bodyBrushOp = -1; }
            if (_tailBrush != null) { try { _tailBrush.Dispose(); } catch { } _tailBrush = null; _tailBrushOp = -1; }
            if (_brushTimelineFill != null) { try { _brushTimelineFill.Dispose(); } catch { } _brushTimelineFill = null; }
            if (_brushTimelineBase != null) { try { _brushTimelineBase.Dispose(); } catch { } _brushTimelineBase = null; }
            if (_axisBgBrush != null) { try { _axisBgBrush.Dispose(); } catch { } _axisBgBrush = null; }
            if (_penTimelineBaseEdge != null) { try { _penTimelineBaseEdge.Dispose(); } catch { } _penTimelineBaseEdge = null; }
            if (_tempoRedFill != null) { try { _tempoRedFill.Dispose(); } catch { } _tempoRedFill = null; }
            if (_tempoRedLine != null) { try { _tempoRedLine.Dispose(); } catch { } _tempoRedLine = null; }
            if (_tempoBaseLine != null) { try { _tempoBaseLine.Dispose(); } catch { } _tempoBaseLine = null; }
            if (_tempoConnectorPen != null) { try { _tempoConnectorPen.Dispose(); } catch { } _tempoConnectorPen = null; }
            if (_progressRedPen != null) { try { _progressRedPen.Dispose(); } catch { } _progressRedPen = null; }
            if (_progressGreenPen != null) { try { _progressGreenPen.Dispose(); } catch { } _progressGreenPen = null; }
            if (_svFinalGreenPen != null) { try { _svFinalGreenPen.Dispose(); } catch { } _svFinalGreenPen = null; }
            if (_svFinalGreenFill != null) { try { _svFinalGreenFill.Dispose(); } catch { } _svFinalGreenFill = null; }
            if (_svFinalOneXPen != null) { try { _svFinalOneXPen.Dispose(); } catch { } _svFinalOneXPen = null; }
            if (_svFinalResetPen != null) { _svFinalResetPen.Dispose(); _svFinalResetPen = null; }
            if (_averageSpeedMenuSurface != null) { _averageSpeedMenuSurface.Dispose(); _averageSpeedMenuSurface = null; }
            if (_progressCache != null) { try { _progressCache.Dispose(); } catch { } _progressCache = null; }
            _progressCacheKey = 0;
            if (_progressViewportFill != null) { try { _progressViewportFill.Dispose(); } catch { } _progressViewportFill = null; }
            if (_penProgressViewport != null) { try { _penProgressViewport.Dispose(); } catch { } _penProgressViewport = null; }
            if (_noteLinePens != null)
            {
                foreach (Pen p in _noteLinePens.Values) { try { if (p != null) p.Dispose(); } catch { } }
                _noteLinePens = null;
            }
            if (_noteTailLinePens != null)
            {
                foreach (Pen p in _noteTailLinePens.Values) { try { if (p != null) p.Dispose(); } catch { } }
                _noteTailLinePens = null;
            }
            _noteLines = null;
            _noteLinesChartGeneration = -1;
            _noteTailLines = null;
            _noteTailLinesChartGeneration = -1;
        }

        // ---- T24/T25/T26：全局设置（A 的 GlobalSettings）接线 -----------------
        bool _globalSettingsHooked;

        /// <summary>订阅全局音量/时间格式/特殊节拍细分/目标帧率；A 的 MainForm 无需中转。</summary>
        void HookGlobalSettings()
        {
            if (_globalSettingsHooked) return;
            _globalSettingsHooked = true;
            try
            {
                _volumePercent = GlobalSettings.VolumePercent;
                _timeRawDisplay = GlobalSettings.TimeFormat == TimeDisplayFormat.Milliseconds;
                _specialSubdivisions = GlobalSettings.SpecialBeatDivision;
                _divisor = NormalizeDivisor(_divisor);
                _targetFrameRate = GlobalSettings.NormalizeFrameRate(GlobalSettings.TargetFrameRate);
                ApplyTargetFrameRate();
                GlobalSettings.VolumeChanged += OnGlobalVolumeChanged;
                GlobalSettings.TimeFormatChanged += OnGlobalTimeFormatChanged;
                GlobalSettings.SpecialBeatDivisionChanged += OnGlobalSpecialDivisionChanged;
                GlobalSettings.TargetFrameRateChanged += OnGlobalTargetFrameRateChanged;
            }
            catch { }
        }

        void UnhookGlobalSettings()
        {
            if (!_globalSettingsHooked) return;
            _globalSettingsHooked = false;
            try
            {
                GlobalSettings.VolumeChanged -= OnGlobalVolumeChanged;
                GlobalSettings.TimeFormatChanged -= OnGlobalTimeFormatChanged;
                GlobalSettings.SpecialBeatDivisionChanged -= OnGlobalSpecialDivisionChanged;
                GlobalSettings.TargetFrameRateChanged -= OnGlobalTargetFrameRateChanged;
            }
            catch { }
        }

        /// <summary>T58：A 的全局「目标播放帧率」变更 → 控件按新帧率刷新。</summary>
        void OnGlobalTargetFrameRateChanged()
        {
            try { TargetFrameRate = GlobalSettings.TargetFrameRate; }
            catch { }
        }

        /// <summary>T33/T35：全局“特殊节拍细分”变更 → 刷新有效集合并向下取当前细分。</summary>
        void OnGlobalSpecialDivisionChanged()
        {
            try { SpecialSubdivisions = GlobalSettings.SpecialBeatDivision; }
            catch { }
        }

        void OnGlobalVolumeChanged()
        {
            _volumePercent = GlobalSettings.VolumePercent;
            if (_audio != null) _audio.VolumePercent = _volumePercent;
        }

        void OnGlobalTimeFormatChanged()
        {
            bool raw = GlobalSettings.TimeFormat == TimeDisplayFormat.Milliseconds;
            if (_timeRawDisplay == raw) return;
            _timeRawDisplay = raw;
            Invalidate();
            FireViewChanged();
        }

        /// <summary>隐藏（切走视图/关窗）时暂停并清掉拖动态，避免 Alt-Tab 后残留拖动。</summary>
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                UpdatePreviewControlsHover(new Point(-1, -1));
                if (_patternPainter != null) _patternPainter.ClearPatternHover();
                CancelSvRangeDrag();
                EndNotePointer(true);
                if (_patternCapture) ClearPatternTransient();
                ReleaseGpuPreview();
                RestoreGdiPreviewLayout();
                ResetDragStates();
                if (_playing) Pause();
            }
        }

        /// <summary>鼠标捕获丢失（Alt-Tab/其他窗口抢捕获）时清掉拖动态，防止残留。</summary>
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_layoutDragging && !Capture && !_layoutReleasing) { CancelLayoutAdjustmentGesture(); return; }
            if (Capture) return;
            if (_releasingSvRangeCapture) return;
            if (_svRangeDrag != null) { CancelSvRangeDrag(); return; }
            if (_releasingNoteCapture) return;
            if (_noteCapture) { EndNotePointer(true); return; }
            if (_releasingPatternCapture) { ResetDragStates(); return; } // Up 主动释放，focus 由 Up 恢复
            if (_patternCapture) FirePatternPointerCaptureChanged();
            else if (_patternPainter != null) ClearPatternTransient();
            ResetDragStates();
        }

        void ResetDragStates()
        {
            _dragSlider = false;
            _dragSpeed = false;
            _dragTimeline = false;
            _dragProgress = false;
            _leftRangeDrag = -1;
            _resumeAfterScrub = false;
        }

        // ==================================================================
        // 对外 API（给 A 集成用）
        // ==================================================================

        /// <summary>
        /// 读取并加载一个 .osu 文件（mania）。成功返回 true；失败看 <see cref="LastError"/>。
        /// 有效的空 mania 谱面可以打开并编辑；文件读取失败或没有可用谱面时给出原因。
        /// 载入成功后：播放停止、缩放回到默认 2000ms（项目有存值的话由 A 再设 PreviewSpanMs）。
        /// </summary>
        public bool LoadBeatmap(string path)
        {
            _lastError = "";
            try
            {
                return SetChart(OsuChart.Load(path), true);
            }
            catch (Exception ex)
            {
                ClearData();
                _lastError = ex.Message;
                Invalidate();
                return false;
            }
        }

        /// <summary>直接从文本加载（测试 / 内存里已有的谱面文本）。空文本 = 清空回空状态。</summary>
        public bool LoadBeatmapText(string text)
        {
            _lastError = "";
            try
            {
                return SetChart(OsuChart.Parse(text));
            }
            catch (Exception ex)
            {
                ClearData();
                _lastError = ex.Message;
                Invalidate();
                return false;
            }
        }

        internal static bool CanDisplayEmptyManiaChart(OsuChart chart)
        {
            return chart.FormatVersion > 0 && chart.Mode == 3 && !chart.HasHitObjectRows;
        }

        /// <summary>直接挂一张已解析的谱面（数据层给的内存对象，避免重复读盘）。</summary>
        internal bool SetChart(OsuChart chart, bool allowEmptyNotes = false)
        {
            if (chart == null)
            {
                ClearData();
                _lastError = L.T("谱面数据为空", "The beatmap is empty.");
                Invalidate();
                return false;
            }
            ClearPatternTransient();
            ResetNoteEditContext();
            ResetSvRangeContext();
            Pause();
            SetBookmarks(null);
            ResetLeftTrackRanges();
            _chart = chart;
            ReloadBackgroundImage();
            _keys = chart.Keys < 1 ? 4 : chart.Keys;
            _title = chart.Title ?? "";
            _version = chart.Version ?? "";
            _first = chart.FirstTime;
            _last = chart.LastTime;

            SetTimingReferenceBeat(chart);

            _maxHold = 0;
            for (int i = 0; i < chart.HitObjects.Count; i++)
            {
                OsuHitObject o = chart.HitObjects[i];
                int d = o.EndTime - o.Time;
                if (d > _maxHold) _maxHold = d;
            }
            _maxHold += 1000;

            if (chart.BeatDivisor >= 0 && chart.BeatDivisor <= 16)
                _divisor = NormalizeDivisor(chart.BeatDivisor);
            else _divisor = 4;

            _has = chart.HitObjects.Count > 0 || (allowEmptyNotes && CanDisplayEmptyManiaChart(chart));
            if (_has && chart.HitObjects.Count == 0) _emptyNoteEnd = EmptyNoteEnd(chart, 0);
            // D 审查 ②：解析成功但 0 note 时也必须在 LastError 里说明原因，
            // 否则调用方会显示“打开谱面失败：未知原因”。（HasBeatmap 同时为 false）
            if (!_has)
                _lastError = L.T("谱面里没有可显示的 note（空白、格式损坏或模式不受支持）", "No notes to display. The beatmap may be empty, malformed, or in an unsupported mode.");

            // 缩放回默认 2000ms；项目里存过值的话由 A 载入后设 PreviewSpanMs。
            // 注意：这里**不**触发 PreviewSpanChanged —— 否则主窗体的“写回项目”监听会在
            // 载入瞬间把默认 2000ms 写进 BeatmapDoc，覆盖掉项目里存的缩放值（A 的接线
            // 是“载入后再 ApplyPreviewSpanFromDoc 铺回”，事件只代表用户/程序主动改档）。
            _zoomLevel = ZoomDefaultLevel;
            // T32：默认播放位置 = 音频原点 0:00.000（不是首 note 时间）；首 note 前也要能正常播放动画。
            _judgeTime = 0;
            _baseBpm = 0;   // T97：切谱回自动基准；A 载入后会 SetBaseBpm(effective)

            // 换谱面时释放旧音频。首次播放时打开播放流，失败时使用内部时钟并在状态栏提示。
            DisposeAudio();
            _audioPath = "";
            _audioError = "";
            _audioFileMissing = "";
            if (chart.HasAudio && !string.IsNullOrEmpty(chart.AudioPath))
            {
                if (chart.AudioFileExists) _audioPath = chart.AudioPath;
                else _audioFileMissing = System.IO.Path.GetFileName(chart.AudioPath);
            }
            // T38：时间轴末尾取 max(最后 note/LN 尾, 音频结束)；音频缺失时忽略音频项（0）。
            _audioDurationMs = _audioPath.Length > 0 ? ProbeAudioEndMs(_audioPath) : 0;
            if (_audioDurationMs < 0) _audioDurationMs = 0;

            // T68：切谱/同文件重载（刷新）即使 title/keys/note 数/音频路径等签名相同，
            // 也必须强制失效静态缓存并重画动态层，否则会残留旧内容/空白直到滚动/播放。
            InvalidateChartCaches();
            RecalcLayout();
            Invalidate();
            FireViewChanged();
            return _has;
        }

        /// <summary>T68：谱面身份变化——递增世代、丢弃静态缓存、强制动态层下一帧重画。</summary>
        void InvalidateChartCaches()
        {
            ApplyDistanceMode(false);
            _svFinalResult = null;
            _svFinalPreview = null;
            _svFinalBound = false;
            _svFinalRuntime.Invalidate();
            FinishAverageSpeedEdit(false);
            InvalidateAverageSpeedMap();
            _averageSpeedNotePoints = null;
            InvalidateChartPaintCaches();
        }

        void InvalidateChartPaintCaches()
        {
            ReleaseStaticSurface();
            _chartGeneration++;
            _lastDynamicSignature = long.MinValue;
            _lastDynamicHas = false;
            _staticCacheSignature = 0;
            if (_staticCache != null)
            {
                try { _staticCache.Dispose(); } catch { }
                _staticCache = null;
            }
        }

        /// <summary>
        /// T38：只读取音频结束时间（ms），不创建播放设备、不解码整曲；文件缺失/不支持/失败返回 0。
        /// 供“时间轴末尾 = max(最后 note/LN 尾, 音频结束)”使用。
        /// </summary>
        static double ProbeAudioEndMs(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return 0;
            IPcmSource src = null;
            try
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".mp3") src = new Mp3PcmSource(path);
                else if (ext == ".ogg") src = new OggPcmSource(path);
                else return 0;
                long frames = src.TotalFrames;
                int rate = src.SampleRate;
                if (frames <= 0 || rate <= 0) return 0;
                return frames * 1000.0 / rate;
            }
            catch { return 0; }
            finally
            {
                if (src != null) { try { src.Dispose(); } catch { } }
            }
        }

        /// <summary>是否已经成功加载了谱面。</summary>
        public bool HasBeatmap { get { return _has; } }

        /// <summary>最后一次加载失败的原因（成功且有 note 时为空串）。</summary>
        public string LastError { get { return _lastError; } }

        /// <summary>键数（CircleSize 四舍五入）。</summary>
        public int Keys { get { return _keys; } }

        /// <summary>难度名（[Metadata] Version）。</summary>
        public string Version { get { return _version; } }

        /// <summary>标题（[Metadata] Title）。</summary>
        public string Title { get { return _title; } }

        /// <summary>当前谱面数据对象（只读使用；A/后续映射层可直接取 TimingPoints 等）。</summary>
        internal OsuChart Chart { get { return _chart; } }

        /// <summary>note 数（含 LN 头）。</summary>
        public int NoteCount { get { return _chart == null ? 0 : _chart.HitObjects.Count; } }

        /// <summary>LN 数量。</summary>
        public int LongNoteCount
        {
            get
            {
                if (_chart == null) return 0;
                int n = 0;
                for (int i = 0; i < _chart.HitObjects.Count; i++)
                    if (_chart.HitObjects[i].IsLong) n++;
                return n;
            }
        }

        /// <summary>谱面第一个 note 时间（ms）。</summary>
        public int FirstTimeMs { get { return _first; } }

        /// <summary>谱面最后一个 note（LN 取尾）时间（ms）。</summary>
        public int LastTimeMs { get { return _last; } }

        /// <summary>判定线当前对应的时间（ms，精确到 1ms）——即时间轴左侧显示的当前时间。</summary>
        public int TimeAtJudgeLine { get { return OsuChart.TruncateTime(_judgeTime); } }

        /// <summary>时间轴左侧“当前时间”的文字（1ms 精度；绘制与测试共用一处）。</summary>
        internal string CurrentTimeLabel
        {
            get
            {
                if (_timeRawDisplay)
                    return TimeAtJudgeLine.ToString(CultureInfo.InvariantCulture);
                return TimeLabel(TimeAtJudgeLine);
            }
        }

        /// <summary>T26：时间显示格式。false = "01:01.001"（默认），true = "61001"（纯毫秒）。</summary>
        public bool TimeDisplayRaw
        {
            get { return _timeRawDisplay; }
            set
            {
                if (_timeRawDisplay == value) return;
                _timeRawDisplay = value;
                Invalidate();
                FireViewChanged();
            }
        }

        /// <summary>T26：单击时间区域切换格式（也供 A 的菜单/设置调用）；直接写全局设置持久化。</summary>
        internal void ToggleTimeDisplay()
        {
            _timeRawDisplay = !_timeRawDisplay;
            Invalidate();
            FireViewChanged();
            try
            {
                GlobalSettings.TimeFormat = _timeRawDisplay
                    ? TimeDisplayFormat.Milliseconds
                    : TimeDisplayFormat.Clock;
            }
            catch { }
            if (TimeDisplayModeChanged != null) TimeDisplayModeChanged(this, EventArgs.Empty);
        }

        /// <summary>
        /// T25：音量 0–100，跟随 GlobalSettings.VolumePercent；A 的 VolumeChanged 实时应用（已接线，非 stub）。
        /// </summary>
        public int VolumePercent
        {
            get { return _volumePercent; }
            set
            {
                int v = value < 0 ? 0 : (value > 100 ? 100 : value);
                if (v == _volumePercent) return;
                _volumePercent = v;
                if (_audio != null) _audio.VolumePercent = v;
                FireViewChanged();
            }
        }

        /// <summary>
        /// 显示区域上下边界的时间差（ms）：200~20000，默认 2000。写入会量化到最近的 21 级对数档。
        /// A 在「切页签/载入谱面」后把 BeatmapDoc.ZoomSpanMs 写进来，并在 PreviewSpanChanged 里写回。
        /// </summary>
        public double PreviewSpanMs
        {
            get { return SpanOfLevel(_zoomLevel); }
            set
            {
                double snapped = BeatmapZoom.SnapSpan(BeatmapZoom.ClampSpan(value));
                int lv = LevelOfSpan(snapped);
                if (lv == _zoomLevel) return;
                _zoomLevel = lv;
                RecalcLayout();
                ClampJudgeTime();
                Invalidate();
                FireViewChanged();
                FireSpanChanged();
            }
        }

        /// <summary>当前缩放级号（0..20，级 10 = 2000ms）。</summary>
        internal int ZoomLevel { get { return _zoomLevel; } }

        /// <summary>当前“特殊节拍细分”是否开启（由 A 的 GlobalSettings 接线；默认 false=标准集合）。</summary>
        public bool SpecialSubdivisions
        {
            get { return _specialSubdivisions; }
            set
            {
                if (value == _specialSubdivisions) return;
                _specialSubdivisions = value;
                // T33：勾选→不勾选时，特殊值向下取标准集合（1/5→1/4、1/7→1/6、1/16→1/8）
                _divisor = NormalizeDivisor(_divisor);
                RecalcLayout();
                Invalidate();
                FireViewChanged();
                FireViewStateChanged();
            }
        }

        /// <summary>当前有效集合包含小节档 0；特殊开启为 0..16，否则使用标准细分集合。</summary>
        internal int[] EffectiveDivisors
        {
            get { return _specialSubdivisions ? SpecialDivisors : StandardDivisors; }
        }

        /// <summary>T33：把原始细分值映射到有效集合；未开特殊时向下取 ≤ value 的最大标准级。</summary>
        internal static int SnapDownDivisor(int value, bool special)
        {
            if (value == 0) return 0;
            if (value < 1) value = 1;
            if (value > 16) value = 16;
            if (special) return value;
            int best = StandardDivisors[0];
            for (int i = 0; i < StandardDivisors.Length; i++)
                if (StandardDivisors[i] <= value) best = StandardDivisors[i];
            return best;
        }

        int NormalizeDivisor(int value)
        {
            return _specialSubdivisions ? SnapDownDivisor(value, true) : SnapDownDivisor(value, false);
        }

        /// <summary>节拍细分中 0 为小节；正值为每拍份数，未开特殊细分时向下取标准值。</summary>
        public int BeatDivisor
        {
            get { return _divisor; }
            set
            {
                int v = NormalizeDivisor(value);
                if (v == _divisor) return;
                _divisor = v;
                Invalidate();
                FireViewChanged();
                FireViewStateChanged();
            }
        }

        /// <summary>T33：默认谱面级状态（位置 0:00.000 / 倍速 1.0 / 细分 1/4 / 缩放 2000ms）。</summary>
        public static BeatmapPreviewState DefaultState()
        {
            return new BeatmapPreviewState
            {
                PositionMs = 0,
                PlaybackSpeed = 1.0,
                BeatDivisor = DefaultDivisor,
                ZoomSpanMs = BeatmapZoom.SpanOfLevel(ZoomDefaultLevel)
            };
        }

        /// <summary>T33：捕获当前谱面级视图状态，供 A/C 保存到 BeatmapDoc（切页签/切项目不丢）。</summary>
        public BeatmapPreviewState CaptureState()
        {
            return new BeatmapPreviewState
            {
                PositionMs = Math.Max(0, TimeAtJudgeLine),
                PlaybackSpeed = PlaybackSpeed,
                BeatDivisor = _divisor,
                ZoomSpanMs = PreviewSpanMs,
                DistanceMode = _distanceMode
            };
        }

        /// <summary>
        /// T33：应用谱面级状态（A/C 切页签/打开项目时调用）。先暂停；恢复位置/倍速/细分/缩放后
        /// **保持暂停**，是否继续播放由调用方决定。null 等价恢复默认状态。
        /// </summary>
        public void ApplyState(BeatmapPreviewState state)
        {
            if (state == null) state = DefaultState();
            _suppressStateEvent = true;
            try
            {
                if (_playing) Pause();
                _judgeTime = state.PositionMs < 0 ? 0 : state.PositionMs;
                _speedStep = StepOfSpeed(state.PlaybackSpeed <= 0 ? 1.0 : state.PlaybackSpeed);
                int raw = state.BeatDivisor < 0 ? DefaultDivisor : (state.BeatDivisor > 16 ? 16 : state.BeatDivisor);
                _divisor = NormalizeDivisor(raw);
                double span = state.ZoomSpanMs > 0 ? state.ZoomSpanMs : BeatmapZoom.SpanOfLevel(ZoomDefaultLevel);
                _zoomLevel = LevelOfSpan(span);
                ApplyDistanceMode(state.DistanceMode);
                RecalcLayout();
                ClampJudgeTime();
                if (_audio != null)
                {
                    if (_audioActive && _audioPaused)
                        _audio.ChangeSpeed(PlaybackSpeed, PlaybackOptions.KeepPitchOnSpeed);
                    _audio.Seek(_judgeTime);
                }
            }
            finally
            {
                _suppressStateEvent = false;
            }
            Invalidate();
            FireViewChanged();
            FireViewStateChanged();
        }

        /// <summary>是否正在播放（无音频时为内部时钟播放；有音频时以音频时钟为准）。</summary>
        public bool IsPlaying { get { return _playing; } }

        /// <summary>当前谱面是否有音频（导入谱面时同步读取 AudioFilename / AudioPath）。</summary>
        public bool HasAudio { get { return _audioPath.Length > 0; } }

        /// <summary>当前谱面的音频绝对路径（无音频返回 ""）。</summary>
        public string AudioPath { get { return _audioPath; } }

        /// <summary>音频加载/播放失败原因（无音频或正常时为空串；即使引擎已释放也保留）。</summary>
        public string AudioError
        {
            get
            {
                if (_audio != null && _audio.LastError.Length > 0) return _audio.LastError;
                return _audioError;
            }
        }

        /// <summary>
        /// 给主窗体状态栏/工具条的“音频状态”一句话（T20 降级提示用）：
        /// 正常有音频 = "音频：文件名"；缺失/解码失败 = 明确原因；无 AudioFilename = "无音频（内部时钟）"。
        /// </summary>
        public string AudioStatusText
        {
            get
            {
                if (_audioFileMissing.Length > 0)
                    return L.T("音频缺失：", "Audio file missing: ") + _audioFileMissing + L.T("（使用内部时钟）", " (using internal clock)");
                if (AudioError.Length > 0)
                    return L.T("音频不可用：", "Audio unavailable: ") + AudioError + L.T("（使用内部时钟）", " (using internal clock)");
                if (_audioPath.Length > 0)
                    return L.T("音频：", "Audio: ") + System.IO.Path.GetFileName(_audioPath);
                return _has ? L.T("无音频（内部时钟）", "No audio (using internal clock)") : "";
            }
        }

        /// <summary>测试用：当前是否持有已加载的音频引擎。</summary>
        internal bool AudioEngineLoaded { get { return _audio != null; } }

        /// <summary>测试/诊断用：音频引擎内部状态。</summary>
        internal string AudioDebugState { get { return _audio == null ? "null" : _audio.DebugState; } }

        /// <summary>内部测试用：直接把音频引擎换成一个已加载的实例。</summary>
        internal BeatmapAudio AudioForTest
        {
            get { return _audio; }
            set { _audio = value; _audioLoaded = value != null; _audioActive = false; }
        }

        /// <summary>播放倍速：0.2x ~ 1.0x，0.1x 步进；写入会自动量化并夹紧，播放中即时生效。</summary>
        public double PlaybackSpeed
        {
            get { return SpeedOfStep(_speedStep); }
            set
            {
                int step = StepOfSpeed(value);
                if (step == _speedStep) return;
                _speedStep = step;
                ApplyPlaybackSpeedChange();
            }
        }

        /// <summary>
        /// T25：播放中实时改倍速。优先调用 BeatmapAudio.ChangeSpeed 热切换渲染器（waveOut 设备常开、
        /// 丢弃旧缓冲后从当前媒体位置继续）；热切换失败再回退 Stop+Play（短暂间隙但保持播放）。
        /// 暂停态改倍速只更新引擎参数（静音保活流不释放），下次 Resume 用新倍速重建。
        /// </summary>
        void ApplyPlaybackSpeedChange()
        {
            if (!_playing)
            {
                if (_audioActive && _audio != null && _audioPaused)
                    _audio.ChangeSpeed(PlaybackSpeed, PlaybackOptions.KeepPitchOnSpeed);
                Invalidate();
                FireViewChanged();
                FireViewStateChanged();
                return;
            }
            if (_audioActive && _audio != null && !_audioPaused)
            {
                double pos = _audio.PositionMs;
                _judgeTime = pos;
                if (!_audio.ChangeSpeed(PlaybackSpeed, PlaybackOptions.KeepPitchOnSpeed))
                {
                    _audio.Stop();
                    _audioActive = _audio.Play(pos, PlaybackSpeed, PlaybackOptions.KeepPitchOnSpeed);
                    if (!_audioActive) StartClock();
                }
            }
            Invalidate();
            FireViewChanged();
        }

        /// <summary>当前倍速档位数（0=0.2x … 8=1.0x，测试/布局用）。</summary>
        internal int SpeedStepIndex { get { return _speedStep; } }

        /// <summary>把某个时间对齐到判定线（会夹在谱面上下可滚动范围内）；播放中调用会先暂停。</summary>
        public void ScrollToTime(int ms) { ScrollToTime((double)ms); }

        /// <summary>T32：`+` = 放大（显示时间区间缩短，级别减一）。</summary>
        public void ZoomIn() { SetZoomLevel(_zoomLevel - 1); }

        /// <summary>T32：`−` = 缩小（显示时间区间拓宽，级别加一）。</summary>
        public void ZoomOut() { SetZoomLevel(_zoomLevel + 1); }

        /// <summary>播放/暂停切换（无谱面时不做动作）。</summary>
        public void TogglePlay()
        {
            if (_playing) Pause();
            else Play();
        }

        /// <summary>
        /// T26：空格键播放/暂停入口（给 A 的 MainForm 键盘处理调用）。
        /// 返回 false 表示当前不该拦截（无谱面/已释放）；视图/焦点/模态判定由 MainForm 负责。
        /// 每次调用代表一次真实按下；系统重复消息由 HandleSpaceKeyDown 区分。
        /// </summary>
        public bool HandleSpaceKey()
        {
            return HandleSpaceKeyDown(false);
        }

        internal bool HandleSpaceKeyDown(bool autoRepeat)
        {
            if (!_has || IsDisposed) return false;
            if (!autoRepeat) TogglePlay();
            return true;
        }

        internal static bool IsAutoRepeatedKeyDown(Message message)
        {
            // WM_KEYDOWN / WM_SYSKEYDOWN bit 30 reports the key state before this press.
            return (message.Msg == 0x100 || message.Msg == 0x104) && (message.LParam.ToInt64() & 0x40000000L) != 0;
        }

        /// <summary>T26：预览控件内部聚焦时的空格兜底（窗体级由 A 的 KeyPreview 处理）。</summary>
        protected override bool ProcessCmdKey(ref Message msg, System.Windows.Forms.Keys keyData)
        {
            if (HandleLayoutAdjustmentKey(keyData)) return true;
            if (Focused && HandleSvRangeKey(keyData)) return true;
            if (keyData == System.Windows.Forms.Keys.Space && Focused && HandleSpaceKeyDown(IsAutoRepeatedKeyDown(msg)))
                return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// 播放（从判定线当前时间开始；已在末尾则从头开始）。
        /// 有音频时用音频时钟播放（倍速/保音高按当前设置）；无音频或解码失败时用内部时钟降级。
        /// </summary>
        public void Play()
        {
            if (!_has || _playing) return;
            _hasPendingAudioSeek = false;
            bool atEnd = _judgeTime >= TimelineEndMs - 0.5;
            if (atEnd)
            {
                _judgeTime = 0;      // T32：末尾重播从音频原点 0:00.000 开始（首 note 前正常动画）
                DropPausedAudio();   // 末尾自动暂停后再次播放要新开，不能恢复旧位置的暂停流
            }
            _playing = true;

            // 暂停期间用静音保活，恢复时在原设备上从暂停位置重新填充音频。
            if (_audioPaused && _audioActive && _audio != null)
            {
                _audio.Resume();
                _audioPaused = false;
                StartClock();
                Invalidate();
                FirePlaybackStateChanged();
                FireViewChanged();
                return;
            }

            _audioActive = false;
            if (_audioPath.Length > 0 && EnsureAudio())
            {
                if (_audio.Play(_judgeTime, PlaybackSpeed, PlaybackOptions.KeepPitchOnSpeed))
                    _audioActive = true;
            }
            // 无论音频是否在响都要跑时钟：ClockTick 里有音频时用音频采样时钟更新判定线，
            // 无音频/失败时用内部墙钟兜底（T21 双向同步依赖这个定时器）。
            StartClock();
            Invalidate();
            FirePlaybackStateChanged();
            FireViewChanged();
        }

        /// <summary>暂停播放（停在当前判定线时间；有音频时暂停音频但**不释放设备**，T25）。</summary>
        public void Pause()
        {
            if (!_playing) return;
            // T48：若还有合并的播放中 seek 未应用，先落到音频再暂停，保证暂停位置/恢复一致。
            if (_hasPendingAudioSeek)
            {
                double target = _pendingAudioSeekMs;
                _hasPendingAudioSeek = false;
                if (_audioActive && _audio != null && !_audioPaused)
                {
                    try { _audio.Seek(target); } catch { }
                }
                _judgeTime = target;
            }
            if (_audioActive && _audio != null)
            {
                _audio.Pause();          // 丢弃排队中的音乐，保留设备并切换到静音。
                _audioPaused = true;
            }
            _playing = false;
            StopClock(false);
            Invalidate();
            FirePlaybackStateChanged();
            FireViewChanged();
        }

        /// <summary>丢弃“暂停但设备保留”的音频流（发生 seek/改倍速/换谱时调用，下次 Play 重建）。</summary>
        void DropPausedAudio()
        {
            _hasPendingAudioSeek = false;
            if (_audioPaused && _audio != null)
            {
                try { _audio.Stop(); } catch { }
            }
            _audioPaused = false;
            _audioActive = false;
        }

        /// <summary>懒加载当前谱面的音频解码器；失败返回 false（并记 AudioError，回退内部时钟）。</summary>
        bool EnsureAudio()
        {
            if (_audioLoaded) return _audio != null;
            _audioLoaded = true;
            try
            {
                BeatmapAudio audio = new BeatmapAudio();
                if (audio.Load(_audioPath))
                {
                    audio.VolumePercent = _volumePercent;
                    _audio = audio;
                    return true;
                }
                _audioError = audio.LastError;
                audio.Dispose();
            }
            catch (Exception ex)
            {
                _audioError = ex.GetType().Name + ": " + ex.Message;
            }
            return false;
        }

        void DisposeAudio()
        {
            _hasPendingAudioSeek = false;
            if (_audio != null)
            {
                try { _audio.Dispose(); } catch { }
                _audio = null;
            }
            _audioLoaded = false;
            _audioActive = false;
            _audioPaused = false;
        }

        // ==================================================================
        // 缩放梯级（与 C 的 T18 共享 BeatmapZoom 同一套 21 级对数公式，不另写）
        // ==================================================================

        /// <summary>级号（0..20）→ 显示区间 ms：级 0=200、级 10=2000、级 20=20000，每级 ×10^(1/10)。</summary>
        internal static double SpanOfLevel(int level)
        {
            return BeatmapZoom.SpanOfLevel(level);
        }

        /// <summary>显示区间 ms → 最近的级号（0..20）。</summary>
        internal static int LevelOfSpan(double span)
        {
            return BeatmapZoom.LevelOfSpan(span);
        }

        void SetZoomLevel(int level)
        {
            if (level < 0) level = 0;
            if (level > ZoomLevelCount - 1) level = ZoomLevelCount - 1;
            if (level == _zoomLevel) return;
            _zoomLevel = level;
            RecalcLayout();
            ClampJudgeTime();
            Invalidate();
            FireViewChanged();
            FireSpanChanged();
            FireViewStateChanged();
        }

        static double SpeedOfStep(int step)
        {
            if (step < 0) step = 0;
            if (step > SpeedStepCount - 1) step = SpeedStepCount - 1;
            return SpeedMin + step * SpeedStep;
        }

        static int StepOfSpeed(double speed)
        {
            if (speed <= SpeedMin) return 0;
            if (speed >= SpeedMax) return SpeedStepCount - 1;
            int step = (int)Math.Round((speed - SpeedMin) / SpeedStep);
            if (step < 0) step = 0;
            if (step > SpeedStepCount - 1) step = SpeedStepCount - 1;
            return step;
        }

        // ==================================================================
        // 内部状态 / 视图计算
        // ==================================================================

        void ClearData()
        {
            ResetNoteEditContext();
            ResetSvRangeContext();
            SetBookmarks(null);
            ClearPatternTransient();
            Pause();
            DisposeAudio();
            _audioPath = "";
            _audioError = "";
            _audioFileMissing = "";
            _chart = null;
            DisposeBackgroundResources();
            _has = false;
            _first = _last = 0;
            _keys = 4;
            _title = _version = "";
            _refBeat = 500;
            _maxHold = 0;
            _audioDurationMs = 0;
            _judgeTime = 0;
            _zoomLevel = ZoomDefaultLevel;
            _baseBpm = 0;   // T97：清空回自动基准
            InvalidateChartCaches();   // T68：清空/切谱也强制失效缓存
        }

        void FireViewChanged()
        {
            if (ViewChanged != null) ViewChanged(this, EventArgs.Empty);
        }

        void FireViewStateChanged()
        {
            if (_suppressStateEvent) return;
            if (ViewStateChanged != null) ViewStateChanged(this, EventArgs.Empty);
        }

        void FireSpanChanged()
        {
            if (PreviewSpanChanged != null) PreviewSpanChanged(this, EventArgs.Empty);
        }

        void FirePlaybackStateChanged()
        {
            if (PlaybackStateChanged != null) PlaybackStateChanged(this, EventArgs.Empty);
        }

        internal void ScrollToTime(double ms)
        {
            if (!_has) return;
            if (_playing) Pause();          // 先暂停（保留设备/静音保活流），再改判定线时间
            _judgeTime = ms;
            ClampJudgeTime();
            // T29b：seek 不释放设备——暂停态只更新引擎暂停位置，下次 Play 直接从新位置恢复。
            if (_audio != null) _audio.Seek(_judgeTime);
            Invalidate();
            FireViewChanged();
            FireViewStateChanged();
        }

        /// <summary>
        /// T21：改判定线时间并**同步播放位置**（双向联动核心）。
        /// 播放中且有音频在响：从新位置重建音频（倍速/音高设置不变）继续播放；
        /// 无音频/内部时钟：定时器继续从新时间推进；暂停时只改位置。
        /// </summary>
        void SeekJudgeTime(double ms, bool keepPlaying)
        {
            if (!_has) return;
            _judgeTime = ms;
            ClampJudgeTime();
            if (_audio != null)
            {
                if (keepPlaying && _playing && _audioActive && !_audioPaused)
                {
                    // T48：播放中滚轮 seek 合并到下一次 ClockTick 应用——快速连续滚轮只换一次
                    // renderer/解码 seek，避免逐事件 waveOutReset + 解码源竞争造成静音/卡顿。
                    _pendingAudioSeekMs = _judgeTime;
                    _hasPendingAudioSeek = true;
                }
                else if (_audioPaused || !_playing)
                {
                    // 暂停态 seek：只更新暂停位置，静音保活流/设备继续存在。
                    _audio.Seek(_judgeTime);
                }
            }
            Invalidate();
            FireViewChanged();
            FireViewStateChanged();
        }

        void ScrollByMs(double delta)
        {
            if (!_has) return;
            SeekJudgeTime(_judgeTime + delta, _playing);
        }

        /// <summary>
        /// T21 滚轮：一格 = 吸附到相邻节拍细分线；Shift 一格 = 不按 Shift 的四格。
        /// 方向沿用 T19/T20 已验收行为（用户 R-0084 明确“方向没问题，只是幅度调整”）：
        /// **向下滚（Delta&lt;0）= 更晚的时间，向上滚 = 更早的时间**。
        /// 用户示例里的“向上 800/向下 600”指判定线/视图在倒置谱面上向更晚/更早移动。
        /// </summary>
        void ApplyWheel(int delta, bool shift)
        {
            if (!_has || _pxPerMs <= 0 || delta == 0) return;
            int notches = delta / 120;
            if (notches == 0) notches = delta > 0 ? 1 : -1;
            int direction = notches > 0 ? -1 : 1;   // Delta>0（上滚）= 更早；Delta<0（下滚）= 更晚
            int steps = Math.Abs(notches) * (shift ? 4 : 1);
            SeekJudgeTime(SnapBeatTarget(direction, steps), true);
        }

        /// <summary>
        /// 找判定线之后（dir&gt;0）/之前（dir&lt;0）的第 steps 条节拍细分线（按当前 BeatDivisor）。
        /// 查询窗口不够就外扩，直到凑够 steps 条；谱面没有红线时退回“100 设计像素对应时间”步进。
        /// </summary>
        double SnapBeatTarget(int dir, int steps)
        {
            if (steps < 1) steps = 1;
            double fallbackStep = PreviewLayoutPixel(100f) / Math.Max(1e-6, _pxPerMs);
            if (_chart == null) return _judgeTime + dir * steps * fallbackStep;

            double window = Math.Max(8000.0, PreviewSpanMs * 3.0);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                List<double> lines = BeatLines((int)Math.Floor(_judgeTime - window),
                                                      (int)Math.Ceiling(_judgeTime + window), _divisor);
                List<double> pool = new List<double>();
                for (int i = 0; i < lines.Count; i++)
                {
                    double t = lines[i];
                    if (dir > 0 && t > _judgeTime + 1e-6) pool.Add(t);
                    else if (dir < 0 && t < _judgeTime - 1e-6) pool.Add(t);
                }
                if (pool.Count >= steps)
                {
                    pool.Sort();
                    return dir > 0 ? pool[steps - 1] : pool[pool.Count - steps];
                }
                window *= 2.0;
                if (window > 2000000.0) break;
            }
            return _judgeTime + dir * steps * fallbackStep;
        }

        void SetTimeFromTimelineX(int x)
        {
            if (!_has) return;
            _judgeTime = TimeOfTimelineX(x);
            ClampJudgeTime();
            // T29b：拖动 seek 也不释放设备；暂停态只更新暂停位置。
            if (_audio != null) _audio.Seek(_judgeTime);
            Invalidate();
            FireViewChanged();
            FireViewStateChanged();
        }

        /// <summary>测试入口：开始拖动时间轴概览条（等价于鼠标按下）。</summary>
        internal void TimelineDragBegin(int x)
        {
            _dragTimeline = true;
            if (_playing)
            {
                _resumeAfterScrub = true;
                Pause();        // 拖动期间先停，松手后从新位置恢复（音频同步 seek）
            }
            SetTimeFromTimelineX(x);
            Invalidate();
        }

        /// <summary>测试入口：拖动中（等价于鼠标移动）。</summary>
        internal void TimelineDragMove(int x)
        {
            if (!_dragTimeline) return;
            SetTimeFromTimelineX(x);
        }

        /// <summary>测试入口：结束拖动（等价于鼠标松开；若拖动前在播放则从新位置继续，拖到末尾除外）。</summary>
        internal void TimelineDragEnd(int x)
        {
            if (!_dragTimeline) return;
            SetTimeFromTimelineX(x);
            _dragTimeline = false;
            bool resume = _resumeAfterScrub;
            _resumeAfterScrub = false;
            Invalidate();
            // P3：拖到谱面末尾松手不自动恢复播放（否则 Play() 会因“已在末尾”从头开始）
            if (resume && _judgeTime < TimelineEndMs - 0.5) Play();
        }

        /// <summary>测试用：当前是否有任何拖动态（滑块/倍速/时间轴/进度视口框）残留。</summary>
        internal bool IsDragging { get { return _dragSlider || _dragSpeed || _dragTimeline || _dragProgress; } }
        internal bool ToolShortcutInteractionActive
        {
            get
            {
                return IsDragging || _patternCapture || _noteCapture || _svRangeDrag != null || _layoutDragging
                    || (_averageSpeedEditor != null && _averageSpeedEditor.Visible);
            }
        }

        /// <summary>把判定线时间夹在 [0, 时间轴末尾] 内（T38：滚轮/拖动都不得越界）。</summary>
        void ClampJudgeTime()
        {
            if (!_has || _pxPerMs <= 0) return;
            double lo = 0;
            double hi = TimelineEndMs;
            if (_judgeTime < lo) _judgeTime = lo;
            if (_judgeTime > hi) _judgeTime = hi;
        }

        /// <summary>时间 → 轨道内纵坐标（实际像素）。倒置：更晚的时间 y 更小（在上）。</summary>
        internal float YOf(double time)
        {
            if (_distanceMap != null)
                return (float)PreviewGeometrySnapshot.DistanceY(DistanceOrigin(), _judgeY, _pxPerMs, time);
            return (float)(_judgeY - (time - _judgeTime) * _pxPerMs);
        }

        /// <summary>轨道内纵坐标 → 时间（毫秒，浮点）。</summary>
        internal double TimeAtY(double y)
        {
            if (_pxPerMs <= 0) return _judgeTime;
            if (_distanceMap != null) return DistanceOrigin().TimeAtDelta((_judgeY - y) / _pxPerMs);
            return _judgeTime - (y - _judgeY) / _pxPerMs;
        }

        /// <summary>判定线的纵坐标（实际像素）：轨道区域底部 20% 处。</summary>
        internal int JudgeY { get { return _judgeY; } }

        /// <summary>轨道（轨道 + 格线 + note）的矩形（实际像素）。</summary>
        internal Rectangle StageRect { get { return _stage; } }

        /// <summary>T97：变速预览区矩形（测试/布局用）。</summary>
        internal Rectangle TempoRect { get { return _tempo; } }
        /// <summary>T101：进度预览区矩形（测试/布局用）。</summary>
        internal Rectangle ProgressRect { get { return _progress; } }
        /// <summary>T122：进度区视口框矩形（当前 note 预览可见时间窗口映射；测试/绘制共用）。</summary>
        internal Rectangle ProgressViewportRect { get { return CalcProgressViewportRect(); } }
        /// <summary>T122：进度区时间→y（测试用，与绘制一致）。</summary>
        internal float ProgressYForTest(double timeMs) { return ProgressY(timeMs); }
        /// <summary>T122：当前判定线时间（精确 double，测试拖动同步用）。</summary>
        internal double JudgeTimeExact { get { return _judgeTime; } }
        /// <summary>T97：红线列矩形（测试/布局用）。</summary>
        internal Rectangle RedColumnRect { get { return _redColumn; } }
        /// <summary>T97：绿线列矩形（测试/布局用）。</summary>
        internal Rectangle GreenColumnRect { get { return _greenColumn; } }
        /// <summary>T97：新默认单轨宽（旧默认宽×80%，实际像素；测试用）。</summary>
        internal int DefaultLaneWidth { get { return _defaultLaneWidth; } }

        /// <summary>底部时间轴的矩形（实际像素）。</summary>
        internal Rectangle AxisRect { get { return _axis; } }

        /// <summary>时间轴主体（整谱概览条）的矩形（测试/布局用；T21 恢复，只有条+播放头，无刻度）。</summary>
        internal Rectangle TimelineRect { get { return _timeline; } }

        /// <summary>时间轴播放头的横坐标（实际像素；测试/绘制共用）。</summary>
        internal int PlayheadX { get { return TimelineXOf(_judgeTime); } }

        /// <summary>T32：时间轴左端对应音频原点 0:00.000（不是首 note 时间；无谱面返回 0）。</summary>
        internal int TimelineStartMs { get { return 0; } }

        /// <summary>T38：时间轴右端 = max(最后 note/LN 尾, 音频结束时间)；音频缺失只取谱面尾。</summary>
        internal int TimelineEndMs
        {
            get
            {
                if (!_has) return 0;
                int end = NoteCount == 0 ? _emptyNoteEnd : _last;
                double delayedTail = _audioDurationMs > 0 ? -Math.Min(0, GlobalSettings.AudioAdvanceMs) * PlaybackSpeed : 0;
                int audioEnd = OsuChart.TruncateTime(_audioDurationMs + delayedTail);
                if (audioEnd > end) end = audioEnd;
                return end < 0 ? 0 : end;
            }
        }

        /// <summary>T38：只读音频结束时间（测试/布局用；0=无音频或读取失败）。</summary>
        internal double AudioDurationMs { get { return _audioDurationMs; } }

        /// <summary>T122 测试入口：开始拖动进度区视口框（等价鼠标按下；保持播放语义）。</summary>
        internal void ProgressDragBegin(int y)
        {
            if (!_has) return;
            _dragProgress = true;
            _lastProgressDragY = y;
            Invalidate();
        }

        /// <summary>T122 测试入口：拖动中。</summary>
        internal void ProgressDragMove(int y)
        {
            if (!_dragProgress) return;
            int dy = y - _lastProgressDragY;
            _lastProgressDragY = y;
            ApplyProgressDragDelta(dy);
            Invalidate();
        }

        /// <summary>T122 测试入口：结束拖动（应用最后位移后安全清理，不改变播放状态）。</summary>
        internal void ProgressDragEnd(int y)
        {
            if (!_dragProgress) return;
            ProgressDragMove(y);
            _dragProgress = false;
            Invalidate();
        }

        /// <summary>测试入口：模拟滚轮（delta 同 MouseEventArgs.Delta；shift = 是否按住 Shift）。</summary>
        internal void WheelScroll(int delta, bool shift)
        {
            ApplyWheel(delta, shift);
        }

        /// <summary>时间轴可见性测试：概览条在时间轴区域内、时间文字与播放键之间，且有正宽度。</summary>
        internal bool TimelineVisible
        {
            get
            {
                return _timeline.Width > PreviewLayoutPixel(40) &&
                       _timeline.Left >= _timeText.Right &&
                       _timeline.Right <= _playBtn.Left &&
                       _timeline.Top >= _axis.Top && _timeline.Bottom <= _axis.Bottom;
            }
        }

        /// <summary>时间轴左侧当前时间文字的矩形（测试/布局用）。</summary>
        internal Rectangle TimeTextRect { get { return _timeText; } }

        /// <summary>时间轴右侧播放/暂停键的矩形（测试/布局用）。</summary>
        internal Rectangle PlayButtonRect { get { return _playBtn; } }

        /// <summary>播放/暂停键的当前文案（随播放状态切换；绘制与测试共用一处）。</summary>
        internal string PlayButtonText { get { return _playing ? L.T("暂停", "Pause") : L.T("播放", "Play"); } }

        /// <summary>T32：缩放键下方毫秒数显示已删除（保留按钮/轨道的测试入口）。</summary>
        internal Rectangle ZoomInButtonRect { get { return _btnZoomIn; } }

        /// <summary>缩小按钮矩形（测试用）。</summary>
        internal Rectangle ZoomOutButtonRect { get { return _btnZoomOut; } }

        /// <summary>时间轴倍速拖动条的矩形（测试/布局用）。</summary>
        internal Rectangle SpeedTrackRect { get { return _speedTrack; } }

        /// <summary>节拍细分拖动条的轨道矩形（测试用）。</summary>
        internal Rectangle SliderTrackRect { get { return _sliderTrack; } }

        /// <summary>T58：右上角横向控件条矩形（测试/布局用）。</summary>
        internal Rectangle ToolbarRect { get { return _toolbar; } }

        /// <summary>T58：顶栏矩形（测试/布局用）。</summary>
        internal Rectangle HeaderRect { get { return _header; } }

        /// <summary>T58：当前细分文字（例 1/4；绘制与测试共用）。</summary>
        internal string DivisorLabelText { get { return _divisor == 0 ? L.T("小节", "Measure") : "1/" + _divisor.ToString(CultureInfo.InvariantCulture); } }

        /// <summary>T58：细分滑条横坐标 → 档位（测试用；0=最左 1/1）。</summary>
        internal int DivisorAtX(int x) { return SliderLevelAtX(x); }

        /// <summary>节拍细分拖动条的滑钮矩形（测试用）。</summary>
        internal Rectangle SliderKnobRect { get { return _sliderKnob; } }

        /// <summary>当前“每毫秒多少像素”（实际像素）。</summary>
        internal double PxPerMs { get { return _pxPerMs; } }

        // ==================================================================
        // 布局
        // ==================================================================

        /// <summary>
        /// 计算绘制与命中共用的客户区矩形。GPU 使用纵向分辨率比例，GDI 使用原 DPI 比例。
        /// 判定线 = 轨道顶 + 轨道高 × (1 - JudgeBottomRatio)，即底部 20% 处。
        /// </summary>
        static Rectangle PlacePreviewRegion(ref int x, int y, int width, int height, int gap)
        {
            var region = new Rectangle(x, y, width, height);
            if (width > 0) x = region.Right + gap;
            return region;
        }

        internal bool FitCombinedPatternTracks { get; set; }
        internal int PreferredPatternHostWidth { get; private set; }

        sealed class CombinedLaneFit
        {
            internal Size Size;
            internal int Keys, TrackCount, WidthRevision, Lane, PreferredWidth;
            internal bool Overview, Tempo, Notes;
        }
        CombinedLaneFit _combinedLaneFit;

        // Widths and gaps use the same settings and rounding for painting, hit testing and sizing.
        int PlaceFixedPreviewRegions(int lane, int pad, int groupTop, int stageH)
        {
            int keys = Math.Max(1, _keys);
            int colW = Math.Max(1, PreviewLayoutPixel(lane));
            int totalW = LayoutWidth("note", 4 * colW, Math.Max(160, keys * 12), 960);
            int gapLane = Math.Max(1, (int)Math.Round(lane * 0.5));
            int bpmW = LayoutWidth("bpm", colW, 48, 320);
            int outputW = LayoutWidth("output", colW, 48, 320);
            int tempoW = bpmW + outputW;
            int progressW = Math.Max(1, (int)Math.Round(lane * 0.6));
            gapLane = Math.Max(1, PreviewLayoutPixel(gapLane));
            progressW = LayoutWidth("overview", Math.Max(1, PreviewLayoutPixel(progressW)), 16, 144);
            // CR086：物理极窄也不缩 W/note/font；旧 group 允许溢出，由 pattern boundary 明确报告。
            if (totalW < 1) totalW = 1;
            // T284/CR-087：绘图组贴暗色 BP 画布正常左 padding，不再整组居中；W/区域宽/判定线不因对齐改变。
            int groupLeft = pad;
            bool noteRegion = !_has || _notesHeadsVisible || _averageSpeedVisible;
            // R-0241：进度预览区在变速预览区**左侧**；布局 = 进度(0.6) + gap + 变速(2列) + gap + note。
            _progress = PlacePreviewRegion(ref groupLeft, groupTop, _overviewVisible ? progressW : 0, stageH, LayoutWidth("gapOverview", gapLane, 4, 160));
            _tempo = PlacePreviewRegion(ref groupLeft, groupTop, _leftSvVisible ? tempoW : 0, stageH, LayoutWidth("gapFinal", gapLane, 4, 160));
            _redColumn = new Rectangle(_tempo.Left, _tempo.Top, _leftSvVisible ? bpmW : 0, stageH);
            _greenColumn = new Rectangle(_redColumn.Right, _tempo.Top, _leftSvVisible ? outputW : 0, stageH);
            _stage = PlacePreviewRegion(ref groupLeft, groupTop, noteRegion ? totalW : 0, stageH, LayoutWidth("gapNote", Math.Max(1, colW / 2), 4, 160));
            _patternLayoutLeft = groupLeft;
            _defaultLaneWidth = colW;
            int operable = Math.Max(PreviewLayoutPixel(24), Math.Min(PreviewLayoutPixel(48), colW));
            return groupLeft + pad + operable;
        }

        void PlaceCombinedPreviewRegions(int lane, int pad, int top, int height)
        {
            int tracks = Math.Min(2, Math.Max(1, LayoutTrackCount));
            bool notes = !_has || _notesHeadsVisible || _averageSpeedVisible;
            var previous = _combinedLaneFit;
            if (previous != null && previous.Size == ClientSize && previous.Keys == _keys &&
                previous.TrackCount == tracks && previous.WidthRevision == _layoutWidthRevision &&
                previous.Overview == _overviewVisible && previous.Tempo == _leftSvVisible && previous.Notes == notes)
            {
                PreferredPatternHostWidth = previous.PreferredWidth;
                PlaceFixedPreviewRegions(previous.Lane, pad, top, height);
                return;
            }
            PreferredPatternHostWidth = PlaceFixedPreviewRegions(lane, pad, top, height);
            // Keep the full height and reserve up to two default SV track widths.
            // Custom track widths still use the ordinary SV scrolling behavior.
            if (_patternLayoutLeft + pad + tracks * _defaultLaneWidth > Width)
            {
                int low = 1, high = lane;
                while (low < high)
                {
                    int middle = low + (high - low + 1) / 2;
                    PlaceFixedPreviewRegions(middle, pad, top, height);
                    if (_patternLayoutLeft + pad + tracks * _defaultLaneWidth <= Width) low = middle;
                    else high = middle - 1;
                }
                lane = low;
                PlaceFixedPreviewRegions(lane, pad, top, height);
            }
            _combinedLaneFit = new CombinedLaneFit { Size = ClientSize, Keys = _keys, TrackCount = tracks,
                WidthRevision = _layoutWidthRevision, Overview = _overviewVisible, Tempo = _leftSvVisible,
                Notes = notes, Lane = lane, PreferredWidth = PreferredPatternHostWidth };
        }

        internal void RecalcLayout()
        {
            int pad = PreviewLayoutPixel(8);
            int headerH = PreviewLayoutPixel(30);     // T58：顶栏容纳右上角横向控件
            int axisH = PreviewLayoutPixel(PlaybackAxisDesignHeight);
            int gap = PreviewLayoutPixel(6);

            int innerW = Math.Max(1, Width - pad * 2);
            int stageH = Math.Max(1, Height - pad - headerH - axisH - gap);
            // T97：note 预览区几何——
            // 旧默认单轨宽 = 4K 旧总宽/4 = stageH×0.155；新默认单轨宽 = 旧×80%；
            // 4K 总宽 = 4×新默认宽并作为**所有 K 数**的固定总宽，单轨宽 = 总宽/K 自适应。
            // GPU 在设计空间完成旧版的列宽取整，再映射到客户区，同比分辨率不累积取整差。
            double stageForLane = stageH / (double)PreviewLayoutScale;
            int oldLane = Math.Max(1, (int)Math.Round(stageForLane * 0.155));
            int lane = Math.Max(1, (int)Math.Round(oldLane * 0.8));
            int groupTop = pad + headerH;
            _header = new Rectangle(pad, pad, innerW, headerH);
            if (FitCombinedPatternTracks && _hostPatternEnabled)
                PlaceCombinedPreviewRegions(lane, pad, groupTop, stageH);
            else PreferredPatternHostWidth = PlaceFixedPreviewRegions(lane, pad, groupTop, stageH);
            int colW = _defaultLaneWidth;
            BuildLayoutTrackWidths(colW);
            // T101：note 高度固定 = 当前 4K note 高度 ×1.2（4K current = clamp(colW×0.16, 7,18)），所有 K 一致。
            float current4KNoteH = colW * 0.16f;
            if (current4KNoteH < PreviewLayoutPixel(7f)) current4KNoteH = PreviewLayoutPixel(7f);
            if (current4KNoteH > PreviewLayoutPixel(18f)) current4KNoteH = PreviewLayoutPixel(18f);
            _noteHeightPx = current4KNoteH * 1.2f;
            _axis = new Rectangle(pad, pad + headerH + stageH + gap, innerW, axisH);

            // 判定线：轨道区域底部 20%（顶部往下 80%）
            _judgeY = _stage.Top + (int)Math.Round(_stage.Height * (1.0 - JudgeBottomRatio));

            // 坐标系：显示区间 = PreviewSpanMs（倒置：时间越大 y 越小）
            _pxPerMs = _stage.Height / Math.Max(1.0, PreviewSpanMs);

            // ---- T58：右上角横向控件：缩放（− / +）+ 细分横向滑条 ----
            LayoutToolbar();

            LayoutPlaybackAxis();
            if (_hostPatternEnabled)
            {
                int trackW = Math.Max(1, _defaultLaneWidth);
                int visibleRight = PatternVisibleRight();
                int layoutRight = Math.Min(pad + innerW, Math.Max(pad, visibleRight));
                int patternStart = _patternLayoutLeft;
                int available = Math.Max(0, layoutRight - patternStart);
                int trackCount = _hostPatternTrackIds == null ? 0 : _hostPatternTrackIds.Length;
                int content = LayoutTrackStart(trackCount);
                _patternMinOperableViewport = Math.Max(PreviewLayoutPixel(24), Math.Min(PreviewLayoutPixel(48), trackW));
                _patternBoundaryReason = PatternBoundaryReason.None;
                if (trackCount <= 0)
                {
                    _patternRect = Rectangle.Empty;
                }
                else if (available < _patternMinOperableViewport)
                {
                    // 仅状态栏提示；不占 header/toolbar、不画 marker。
                    _patternRect = Rectangle.Empty;
                    _patternBoundaryReason = available < 1
                        ? PatternBoundaryReason.NoPhysicalSpace
                        : PatternBoundaryReason.TooNarrowForOperableScroll;
                }
                else
                {
                    int viewport = Math.Min(content, available);
                    _patternRect = new Rectangle(patternStart, pad + headerH, viewport, stageH);
                }
            }
            unchecked
            {
                int sig = Width * 397 ^ Height;
                sig = sig * 397 ^ _stage.GetHashCode();
                sig = sig * 397 ^ _tempo.GetHashCode();
                sig = sig * 397 ^ _progress.GetHashCode();
                sig = sig * 397 ^ _defaultLaneWidth;
                sig = sig * 397 ^ _patternRect.GetHashCode();
                sig = sig * 397 ^ _layoutWidthRevision;
                if (sig != _patternGeometrySignature) { _patternGeometrySignature = sig; _patternGeometryRevision++; }
            }
        }

        /// <summary>T58：计算右上角横向控件条（自适应宽度；DPI 不裁切、不压时间轴）。</summary>
        void LayoutToolbar()
        {
            int padIn = PreviewLayoutPixel(4);
            int btnW = PreviewLayoutPixel(22);
            int btnH = PreviewLayoutPixel(20);
            int gapS = PreviewLayoutPixel(4);
            int labelGap = PreviewLayoutPixel(6);
            int zoomLabelW = PreviewLayoutPixel(L.IsEnglish ? 34 : 26);
            int divLabelW = PreviewLayoutPixel(L.IsEnglish ? 30 : 26);
            int valueW = PreviewLayoutPixel(L.IsEnglish ? 50 : 28);
            int trackW = PreviewLayoutPixel(180);
            int trackH = PreviewLayoutPixel(6);
            int switchW = PreviewLayoutPixel(L.IsEnglish ? 100 : 84);
            int switchGap = labelGap;

            int fixedW = padIn * 2 + switchW + switchGap + zoomLabelW + gapS + btnW + gapS + btnW + labelGap +
                         divLabelW + gapS + trackW + gapS + valueW;
            // 顶栏左侧留标题空间；窄时压细分轨道，再不行隐藏文字标签（控件仍可用）
            int maxW = Math.Max(PreviewLayoutPixel(120), _header.Width - PreviewLayoutPixel(150));
            if (fixedW > maxW)
            {
                int shrink = fixedW - maxW;
                trackW = Math.Max(PreviewLayoutPixel(40), trackW - shrink);
                fixedW = padIn * 2 + switchW + switchGap + zoomLabelW + gapS + btnW + gapS + btnW + labelGap +
                         divLabelW + gapS + trackW + gapS + valueW;
            }
            if (fixedW > _header.Width)
            {
                zoomLabelW = 0;
                divLabelW = 0;
                valueW = 0;
                int buttons = padIn * 2 + btnW * 2 + gapS + labelGap;
                int availTrack = Math.Max(PreviewLayoutPixel(24), _header.Width - buttons - switchW - switchGap);
                if (trackW > availTrack) trackW = availTrack;
                if (_header.Width < buttons + trackW + switchW + switchGap) switchW = switchGap = 0;
                fixedW = buttons + trackW + switchW + switchGap;
            }
            int toolbarH = btnH + padIn * 2;
            int left = _header.Right - fixedW;
            if (left < _header.Left) left = _header.Left;
            int top = _header.Top + Math.Max(0, (_header.Height - toolbarH) / 2);
            _toolbar = new Rectangle(left, top, Math.Max(PreviewLayoutPixel(60), fixedW), toolbarH);

            int cy = _toolbar.Top + _toolbar.Height / 2;
            int x = _toolbar.Left + padIn;
            LayoutDistanceSwitch(x, cy - btnH / 2, switchW, btnH);
            x += switchW + switchGap;
            _zoomLabelRect = new Rectangle(x, _toolbar.Top, zoomLabelW, _toolbar.Height);
            x += zoomLabelW + (zoomLabelW > 0 ? gapS : 0);
            _btnZoomOut = new Rectangle(x, cy - btnH / 2, btnW, btnH);
            x += btnW + gapS;
            _btnZoomIn = new Rectangle(x, cy - btnH / 2, btnW, btnH);
            x += btnW + labelGap;
            _divLabelRect = new Rectangle(x, _toolbar.Top, divLabelW, _toolbar.Height);
            x += divLabelW + (divLabelW > 0 ? gapS : 0);
            _sliderTrack = new Rectangle(x, cy - trackH / 2, Math.Max(PreviewLayoutPixel(24), trackW), trackH);
            x += _sliderTrack.Width + gapS;
            _divValueRect = new Rectangle(x, _toolbar.Top, valueW, _toolbar.Height);
            int knobW = PreviewLayoutPixel(12);
            int knobH = PreviewLayoutPixel(16);
            _sliderKnob = new Rectangle(SliderKnobX() - knobW / 2, cy - knobH / 2, knobW, knobH);
        }

        int SliderKnobX()
        {
            int[] steps = EffectiveDivisors;
            int idx = Array.IndexOf(steps, _divisor);
            if (idx < 0) idx = Array.IndexOf(steps, NormalizeDivisor(_divisor));
            if (idx < 0) idx = 0;
            int padK = PreviewLayoutPixel(6);
            int left = _sliderTrack.Left + padK;
            int right = _sliderTrack.Right - padK;
            if (right <= left) return _sliderTrack.Left;
            return left + (int)Math.Round(idx / (double)(steps.Length - 1) * (right - left));
        }

        int SliderLevelAtX(int x)
        {
            int[] steps = EffectiveDivisors;
            int padK = PreviewLayoutPixel(6);
            int left = _sliderTrack.Left + padK;
            int right = _sliderTrack.Right - padK;
            double f = right > left ? (double)(x - left) / (right - left) : 0;   // 0=左(1/1) -> 1=右(最大)
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            int idx = (int)Math.Round(f * (steps.Length - 1));
            return steps[idx];
        }

        int SpeedKnobX()
        {
            double f = _speedStep / (double)(SpeedStepCount - 1);
            return _speedTrack.Left + (int)Math.Round(f * _speedTrack.Width);
        }

        int SpeedStepAt(int x)
        {
            double f = (double)(x - _speedTrack.Left) / Math.Max(1, _speedTrack.Width);
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            return (int)Math.Round(f * (SpeedStepCount - 1));
        }

        /// <summary>倍速条横坐标 → 档位（0=0.2x … 8=1.0x；测试用）。</summary>
        internal int SpeedStepAtX(int x) { return SpeedStepAt(x); }

        // ==================================================================
        // 播放时钟（T16；T17 音频接入后以音频时钟为准，这里保留无音频降级）
        // ==================================================================

        /// <summary>测试用：Timer 是否在跑（音频时钟同步依赖它）。</summary>
        internal bool ClockRunning { get { return _clock != null && _clock.Enabled; } }

        void StartClock()
        {
            if (_clock == null)
            {
                _clock = new Timer();
                _clock.Tick += delegate { ClockTick(); };
            }
            ApplyTargetFrameRate();
            BeginHighResTimerIfNeeded();
            _lastClockTicks = Stopwatch.GetTimestamp();
            _lastFramePaintTicks = 0;
            _lastViewChangedTicks = 0;
            _clock.Start();
            RestartHiResTick();
        }

        /// <summary>停表；dispose=true 时同时释放 Timer（Dispose 路径）。</summary>
        void StopClock(bool dispose)
        {
            StopHiResTick();
            if (_clock == null) return;
            _clock.Stop();
            EndHighResTimerIfNeeded();
            if (dispose)
            {
                _clock.Dispose();
                _clock = null;
            }
        }

        void ClockTick()
        {
            if (_playbackTrace == null) { ClockTickCore(); return; }
            long stamp = Stopwatch.GetTimestamp();
            try { ClockTickCore(); }
            finally { _traceClockTicks += Stopwatch.GetTimestamp() - stamp; _traceClockCalls++; }
        }

        void ClockTickCore()
        {
            if (!_playing) { StopClock(false); return; }

            // 最小化 / 不可见时自动暂停：避免后台定时器自激（P0 教训）
            Form f = FindForm();
            if ((f != null && f.WindowState == FormWindowState.Minimized) || !Visible)
            {
                Pause();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            double wallMs = (now - _lastClockTicks) * 1000.0 / Stopwatch.Frequency;
            _lastClockTicks = now;

            // T48：播放中合并的 seek 先应用（在音频状态分支之前，避免本 tick 用旧音频位置覆盖判定线）
            if (_hasPendingAudioSeek)
            {
                double target = _pendingAudioSeekMs;
                _hasPendingAudioSeek = false;
                if (_audioActive && _audio != null && !_audioPaused)
                {
                    if (!_audio.Seek(target))
                    {
                        _audio.Stop();
                        _audioActive = _audio.Play(target, PlaybackSpeed, PlaybackOptions.KeepPitchOnSpeed);
                        if (!_audioActive) StartClock();
                    }
                    RequestFrame(now);
                    return;
                }
            }

            // 有音频：播放进度以音频时钟为准（T17 验收口径）；无音频：内部时钟降级
            if (_audioActive && _audio != null)
            {
                if (_audio.IsDrained)
                {
                    // T48：音频先结束时不跳到时间轴末尾（用户报告“异常跳转到结尾”）；停在音频结束处。
                    double posEnd = _audio.PositionMs;
                    if (posEnd > _judgeTime) _judgeTime = posEnd;
                    if (_judgeTime > TimelineEndMs) _judgeTime = TimelineEndMs;
                    Pause();
                    return;
                }
                double pos = _audio.PositionMs;
                if (pos >= TimelineEndMs) { _judgeTime = TimelineEndMs; Pause(); return; }
                // T32：音频时钟是权威——首 note 前（0..first）也照常推进，不能卡住到首 note 再瞬移。
                if (pos < 0) pos = 0;
                _judgeTime = pos;
                RequestFrame(now);
                return;
            }

            AdvancePlayback(wallMs);
        }

        /// <summary>
        /// 到谱面末尾自动暂停；单次跳跃上限 1s（防计时器被系统挂起后跳变）。
        /// </summary>
        internal void AdvancePlayback(double wallMs)
        {
            if (!_playing) return;
            if (wallMs <= 0) return;
            if (wallMs > 1000) wallMs = 1000;
            _judgeTime += wallMs * PlaybackSpeed;
            if (_judgeTime >= TimelineEndMs)
            {
                _judgeTime = TimelineEndMs;
                Pause();
                return;
            }
            RequestFrame(Stopwatch.GetTimestamp());
        }

        // ==================================================================
        // 拍线（节拍细分格线）
        // ==================================================================

        internal sealed class GridLine
        {
            public double Time;
            public double ExactTime;
            public int Kind;    // 0 = 细分线，1 = 拍线，2 = 小节线
            public int Denom;   // T26：细分线的分母（1/2=2,1/3=3,1/4=4,1/6=6,1/8=8；其它=0）
        }

        /// <summary>
        /// 生成 [fromMs, toMs] 内的拍线并分类：只认红线（Uninherited）的拍长与 meter；
        /// 线位置由 OsuChart.BeatLines 提供，这里只判断它落在段内第几个细分。
        /// </summary>
        internal List<GridLine> BuildGridLines(double fromMs, double toMs, int divisor)
        {
            if (divisor == 0) return BuildMeasureGridLines(fromMs, toMs);
            List<GridLine> list = new List<GridLine>();
            if (_chart == null || divisor < 1 || toMs < fromMs) return list;
            if (_distanceMap != null)
            {
                fromMs = Math.Max(fromMs, int.MinValue + 4.0);
                toMs = Math.Min(toMs, int.MaxValue - 4.0);
                if (toMs < fromMs) return list;
            }

            List<OsuTimingPoint> reds = new List<OsuTimingPoint>();
            foreach (OsuTimingPoint tp in _chart.UninheritedPoints)
                if (tp.BeatLength > 0.0001) reds.Add(tp);
            if (reds.Count == 0) return list;

            // T47：窗口左右各扩 2ms，避免 offset 小数导致 floor 后的边界线被窗口裁掉
            List<double> times = _chart.BeatLines((int)Math.Floor(fromMs) - 2, (int)Math.Ceiling(toMs) + 2, divisor);
            int seg = 0;
            for (int i = 0; i < times.Count; i++)
            {
                double t = times[i];
                if (t < fromMs - 2 || t > toMs + 2) continue;

                // BeatLines 按时间排序，红线指针沿精确 offset 单向前进。
                while (seg + 1 < reds.Count && reds[seg + 1].TimeExact <= t + 1e-9) seg++;
                OsuTimingPoint tp = reds[seg];
                double step = tp.BeatLength / divisor;
                if (step <= 1e-6) continue;
                long k = (long)Math.Round((t - tp.TimeExact) / step);
                int meter = Math.Max(1, tp.Meter);
                GridLine gl = new GridLine();
                gl.ExactTime = SvBatchTimePoints.GridTime(tp, k, divisor);
                gl.Time = OsuChart.TruncateTime(t);   // T47：最终时间向下截断（不四舍五入）
                if (k % divisor == 0)
                {
                    long beat = k / divisor;
                    long m = ((beat % meter) + meter) % meter;
                    gl.Kind = m == 0 && !(beat == 0 && tp.OmitFirstBarline) ? 2 : 1;
                    gl.Denom = 1;
                }
                else
                {
                    gl.Kind = 0;
                    gl.Denom = SubdivisionDenominator((int)(k % divisor), divisor);
                }
                list.Add(gl);
            }
            return list;
        }

        /// <summary>
        /// T26：把“拍内第 k 份/divisor”还原成最简分母（1/2=2、1/3=3、1/4=4、1/6=6、1/8=8）；
        /// 其余分母（1/12、1/16 等）返回 0 表示“其它灰”。k==0 或 divisor 非法返回 1。
        /// </summary>
        internal static int SubdivisionDenominator(int k, int divisor)
        {
            if (divisor < 1) return 1;
            k %= divisor;
            if (k < 0) k += divisor;
            if (k == 0) return 1;
            int b = divisor;
            while (b != 0)
            {
                int t = b;
                b = k % b;
                k = t;
            }
            int den = divisor / k;       // k 此时为 gcd
            switch (den)
            {
                case 1: case 2: case 3: case 4: case 6: case 8: return den;
                default: return 0;
            }
        }

        /// <summary>T26：节拍线颜色（按小节/拍/细分分母；取色自用户参考截图）。</summary>
        internal static Color ColorForGridLine(int kind, int denom)
        {
            if (kind == 2) return CLineMeasure;
            if (kind == 1) return CLineBeat;
            switch (denom)
            {
                case 1: return CLineBeat;
                case 2: return CLineHalf;
                case 3: return CLineThird;
                case 4: return CLineQuarter;
                case 6: return CLineSixth;
                case 8: return CLineEighth;
                default: return CLineOther;
            }
        }

        /// <summary>T26：小节交界线宽（设计像素；普通细分/拍线更细）。</summary>
        internal static float GridLineWidth(bool measure)
        {
            return measure ? Math.Max(2f, Ui.Sf(3f)) : Math.Max(1f, Ui.Sf(1f));
        }

        /// <summary>T122：note 线基础色 #00FFCC（绘制时叠加 200/255 alpha，与细分线自然混色）。</summary>
        internal static Color NoteLineColor { get { return CNoteLine; } }
        /// <summary>T122：note 线实际绘制色（#00FFCC + alpha 200；不透明度=1 时的基准）。</summary>
        internal static Color NoteLineDrawColor { get { return CNoteLineDraw; } }
        /// <summary>T130：面尾线基础色（同青绿，靠 DashStyle.Dot 与 note 线区分）。</summary>
        internal static Color NoteTailLineColor { get { return CNoteTailLine; } }
        /// <summary>T122：面尾线线型（点断虚线）。</summary>
        internal static DashStyle NoteTailLineDashStyle { get { return DashStyle.Dot; } }

        // T269 P1-2：pattern host 复用 BP 既有暗色调色板，禁止另造白卡/灰白底。
        internal static Color PatternBgColor { get { return CBg; } }
        internal static Color PatternStageColor { get { return CStage; } }
        internal static Color PatternStageEdgeColor { get { return CStageEdge; } }
        internal static Color PatternTextColor { get { return CText; } }
        internal static Color PatternMutedTextColor { get { return CDisabled; } }
        internal static Color PatternTrackHoverColor { get { return CBtnHot; } }
        internal static Color PatternTrackSelectedColor { get { return CBtnBg; } }
        internal static Color PatternScrollTrackColor { get { return CSliderTrack; } }
        internal static Color PatternScrollThumbColor { get { return CStageEdge; } }
        internal static Color PatternAccentColor { get { return CLineHalf; } }
        internal static Color PatternHiddenTrackColor { get { return Color.FromArgb(180, CStage); } }
        internal static Color PatternBarFillColor { get { return CBtnHot; } }
        internal static Color PatternBarBorderColor { get { return CStageEdge; } }
        internal static Color PatternBarSelectedColor { get { return Color.White; } }
        internal static Color PatternBarMissingColor { get { return CTempoRed; } }
        internal static Color PatternBarTextColor { get { return CText; } }
        internal static Color PatternBarDetachedColor { get { return CLineEighth; } }

        /// <summary>T122：note 线粗细 = 该时间押数（设计像素经 Ui.S 缩放）；至少1px，极端押数封顶16设计px。</summary>
        internal static float NoteLineWidthForPresses(int presses)
        {
            if (presses < 1) presses = 1;
            if (presses > 16) presses = 16;   // 极端押数可读性封顶：16 设计 px（175%=28px）
            return Math.Max(1f, Ui.S(presses));
        }

        /// <summary>T130：alpha=round(200*opacity)，0=不画。</summary>
        int NoteLineAlphaFor(double opacity)
        {
            double v = ClampOpacity(opacity);
            int a = (int)Math.Round(200.0 * v);
            if (a <= 0) return 0;
            if (a > 255) a = 255;
            return a;
        }

        /// <summary>T122：构建/缓存按时间合并的 note 押数（普通 note + LN 面头；不含面身/面尾）。</summary>
        void EnsureNoteLines()
        {
            if (_noteLines != null && _noteLinesChartGeneration == _chartGeneration) return;
            _noteLines = new List<NoteLineInfo>();
            _noteLinesChartGeneration = _chartGeneration;
            if (_chart == null || _chart.HitObjects == null) return;
            List<OsuHitObject> notes = _chart.HitObjects;   // 已按 Time、Column 升序
            int i = 0;
            while (i < notes.Count)
            {
                int t = notes[i].Time;
                int count = 0;
                while (i < notes.Count && notes[i].Time == t) { count++; i++; }
                NoteLineInfo info;
                info.Time = t;
                info.Count = count;
                _noteLines.Add(info);
            }
        }

        /// <summary>T130：构建/缓存 LN 面尾时间点的面尾数量（只计 hold 的 EndTime，不含头/普通 note）。</summary>
        void EnsureNoteTailLines()
        {
            if (_noteTailLines != null && _noteTailLinesChartGeneration == _chartGeneration) return;
            _noteTailLines = new List<NoteLineInfo>();
            _noteTailLinesChartGeneration = _chartGeneration;
            if (_chart == null || _chart.HitObjects == null) return;
            Dictionary<int, int> counts = new Dictionary<int, int>();
            List<OsuHitObject> notes = _chart.HitObjects;
            for (int i = 0; i < notes.Count; i++)
            {
                OsuHitObject n = notes[i];
                if (!n.IsHold || n.EndTime <= n.Time) continue;
                int c;
                counts.TryGetValue(n.EndTime, out c);
                counts[n.EndTime] = c + 1;
            }
            foreach (KeyValuePair<int, int> kv in counts)
            {
                NoteLineInfo info;
                info.Time = kv.Key;
                info.Count = kv.Value;
                _noteTailLines.Add(info);
            }
            _noteTailLines.Sort(delegate (NoteLineInfo a, NoteLineInfo b) { return a.Time.CompareTo(b.Time); });
        }

        static long PenKey(int count, int alpha)
        {
            return ((long)count << 32) | (uint)alpha;
        }

        Pen NoteLinePen(int presses, int alpha)
        {
            int capped = presses;
            if (capped < 1) capped = 1;
            if (capped > 16) capped = 16;
            if (alpha <= 0) alpha = 1;
            if (_noteLinePens == null) _noteLinePens = new Dictionary<long, Pen>();
            long key = PenKey(capped, alpha);
            Pen p;
            if (_noteLinePens.TryGetValue(key, out p) && p != null) return p;
            p = new Pen(Color.FromArgb(alpha, CNoteLine), NoteLineWidthForPresses(capped));
            _noteLinePens[key] = p;
            return p;
        }

        Pen NoteTailLinePen(int tails, int alpha)
        {
            int capped = tails;
            if (capped < 1) capped = 1;
            if (capped > 16) capped = 16;
            if (alpha <= 0) alpha = 1;
            if (_noteTailLinePens == null) _noteTailLinePens = new Dictionary<long, Pen>();
            long key = PenKey(capped, alpha);
            Pen p;
            if (_noteTailLinePens.TryGetValue(key, out p) && p != null) return p;
            p = new Pen(Color.FromArgb(alpha, CNoteTailLine), NoteLineWidthForPresses(capped));
            p.DashStyle = DashStyle.Dot;
            _noteTailLinePens[key] = p;
            return p;
        }

        /// <summary>T122/T130：在指定区域画可见 note 线（note 区/变速区，镜像现有细分线实际绘制范围）。</summary>
        void DrawNoteLinesArea(Graphics g, Rectangle area, double fromMs, double toMs)
        {
            if (!_noteLinesVisible || _noteLinesOpacity <= 0 || _chart == null || area.Width < 2 || area.Height < 2) return;
            int alpha = NoteLineAlphaFor(_noteLinesOpacity);
            if (alpha <= 0) return;
            EnsureNoteLines();
            if (_noteLines == null || _noteLines.Count == 0) return;
            int lo = 0, hi = _noteLines.Count - 1, start = _noteLines.Count;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_noteLines[mid].Time < fromMs - 1) lo = mid + 1;
                else { start = mid; hi = mid - 1; }
            }
            for (int i = start; i < _noteLines.Count; i++)
            {
                NoteLineInfo info = _noteLines[i];
                if (info.Time > toMs + 1) break;
                float y = YOf(info.Time);
                if (y < area.Top - 1 || y > area.Bottom + 1) continue;
                g.DrawLine(NoteLinePen(info.Count, alpha), area.Left + 1, y, area.Right - 2, y);
            }
        }

        /// <summary>T130：画 LN 面尾点断虚线（父 note 线可见/不透明>0 才生效；状态保留由 API 负责）。</summary>
        void DrawNoteTailLinesArea(Graphics g, Rectangle area, double fromMs, double toMs)
        {
            if (!_noteLinesVisible || _noteLinesOpacity <= 0 ||
                !_noteTailLinesVisible || _noteTailLinesOpacity <= 0 ||
                _chart == null || area.Width < 2 || area.Height < 2) return;
            int alpha = NoteLineAlphaFor(_noteTailLinesOpacity);
            if (alpha <= 0) return;
            EnsureNoteTailLines();
            if (_noteTailLines == null || _noteTailLines.Count == 0) return;
            int lo = 0, hi = _noteTailLines.Count - 1, start = _noteTailLines.Count;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_noteTailLines[mid].Time < fromMs - 1) lo = mid + 1;
                else { start = mid; hi = mid - 1; }
            }
            for (int i = start; i < _noteTailLines.Count; i++)
            {
                NoteLineInfo info = _noteTailLines[i];
                if (info.Time > toMs + 1) break;
                float y = YOf(info.Time);
                if (y < area.Top - 1 || y > area.Bottom + 1) continue;
                g.DrawLine(NoteTailLinePen(info.Count, alpha), area.Left + 1, y, area.Right - 2, y);
            }
        }

        /// <summary>T122 测试：按时间合并的 note 线数据（副本）。</summary>
        internal List<NoteLineInfo> NoteLinesForTest()
        {
            EnsureNoteLines();
            return _noteLines == null ? new List<NoteLineInfo>() : new List<NoteLineInfo>(_noteLines);
        }

        /// <summary>T122 测试：指定时间的押数（无 note 返回0；LN 只计面头时间）。</summary>
        internal int NoteLineCountAtForTest(double timeMs)
        {
            EnsureNoteLines();
            if (_noteLines == null) return 0;
            for (int i = 0; i < _noteLines.Count; i++)
                if (Math.Abs(_noteLines[i].Time - timeMs) < 0.5) return _noteLines[i].Count;
            return 0;
        }

        /// <summary>T130 测试：按时间合并的面尾线数据（LN EndTime，副本）。</summary>
        internal List<NoteLineInfo> NoteTailLinesForTest()
        {
            EnsureNoteTailLines();
            return _noteTailLines == null ? new List<NoteLineInfo>() : new List<NoteLineInfo>(_noteTailLines);
        }

        /// <summary>T130 测试：指定 LN 尾时间的面尾数量（0=无）。</summary>
        internal int NoteTailLineCountAtForTest(double timeMs)
        {
            EnsureNoteTailLines();
            if (_noteTailLines == null) return 0;
            for (int i = 0; i < _noteTailLines.Count; i++)
                if (Math.Abs(_noteTailLines[i].Time - timeMs) < 0.5) return _noteTailLines[i].Count;
            return 0;
        }

        /// <summary>拍线时间（毫秒浮点，升序）——与 C 的 OsuChart.BeatLines 同义，测试/集成用。</summary>
        internal List<double> BeatLines(int fromMs, int toMs, int divisor)
        {
            if (_chart == null) return new List<double>();
            if (divisor == 0) return MeasureBeatLines(fromMs, toMs);
            return _chart.BeatLines(fromMs, toMs, divisor);
        }

        /// <summary>当前细分下，绘制用的“不会挤成一团”的细分（缩得太小时自动变粗）。</summary>
        int PaintDivisor()
        {
            if (_divisor == 0) return 0;
            int d = _divisor;
            while (d > 1 && _refBeat / d * _pxPerMs < 2.4)
            {
                if (d == 3) d = 1;
                else if (d == 6) d = 3;
                else if (d == 12) d = 6;
                else if (d == 16) d = 8;
                else d = d / 2;
            }
            return Math.Max(1, d);
        }

        // ==================================================================
        // 绘制
        // ==================================================================

        int PatternVisibleRight()
        {
            int right = ClientSize.Width;
            Form f = FindForm();
            if (f == null) return right;
            try
            {
                Rectangle bpScreen = RectangleToScreen(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                Rectangle formClient = f.RectangleToScreen(f.ClientRectangle);
                Rectangle vis = Rectangle.Intersect(bpScreen, formClient);
                vis = Rectangle.Intersect(vis, Screen.FromControl(this).WorkingArea);
                if (!vis.IsEmpty)
                {
                    Point p = PointToClient(new Point(vis.Right - 1, vis.Top));
                    right = Math.Max(1, Math.Min(right, p.X + 1));
                }
            }
            catch { }
            return right;
        }

        internal PreviewGeometrySnapshot BuildPatternGeometrySnapshot()
        {
            // Snapshot is authoritative even for internal consumers that update
            // the base width before a full host layout pass.
            BuildLayoutTrackWidths(Math.Max(1, _defaultLaneWidth));
            PreviewGeometrySnapshot g = new PreviewGeometrySnapshot();
            g.GeometryRevision = _patternGeometryRevision;
            g.ChartGeneration = _chartGeneration;
            g.OverviewRect = _progress;
            g.FinalRect = _tempo;
            g.NoteRect = _stage;
            g.PatternRect = _patternRect;
            g.PatternViewportRect = _patternRect;
            g.PatternViewportWidth = Math.Max(1, _patternRect.Width);
            g.PatternViewportOperable = false;
            g.PatternBoundaryReason = _patternBoundaryReason;
            g.PatternViewportMinOperableWidth = Math.Max(PreviewLayoutPixel(24), Math.Min(PreviewLayoutPixel(48), Math.Max(1, _defaultLaneWidth)));
            g.PatternThumbMinimumWidth = Math.Max(1, PreviewLayoutPixel(12));
            g.BarHandleHitRadius = Math.Max(1, PreviewLayoutPixel(8));
            g.BarMinimumBandHeight = Math.Max(1, PreviewLayoutPixel(2));
            g.W = _defaultLaneWidth;
            g.W2 = Math.Max(1, (int)Math.Round(_defaultLaneWidth * 0.5));
            g.JudgeY = _judgeY;
            g.JudgeTimeExact = _judgeTime;
            g.PxPerMs = _pxPerMs;
            g.DistanceOrigin = DistanceOrigin();
            int hostTrackCount = _hostPatternTrackIds == null ? -1 : _hostPatternTrackIds.Length;
            int trackCount = hostTrackCount >= 0
                ? hostTrackCount
                : (_patternTrackCountForTest < 0
                    ? (_patternRect.IsEmpty ? 0 : 1)
                    : Math.Max(0, _patternTrackCountForTest));
            g.PatternContentWidth = trackCount == 0 ? 0 : LayoutTrackStart(trackCount);
            g.PatternViewportOperable = _patternPainter != null && !g.PatternRect.IsEmpty
                && g.PatternContentWidth > g.PatternViewportWidth
                && g.PatternBoundaryReason == PatternBoundaryReason.None;
            if (!_patternRect.IsEmpty && g.PatternViewportOperable)
            {
                int scrollH = PreviewLayoutPixel(12);
                g.HScrollBarRect = new Rectangle(_patternRect.Left,
                    Math.Max(_patternRect.Top, _patternRect.Bottom - scrollH), _patternRect.Width, scrollH);
            }
            if (_gpuLayoutActive && _gpuPatternTracks != null && _gpuPatternTracksRevision == _patternGeometryRevision &&
                _gpuPatternTracksGeneration == _chartGeneration)
                g.Tracks = _gpuPatternTracks;
            else if (trackCount > 0 && !_patternRect.IsEmpty)
            {
                g.Tracks = new PatternTrack[trackCount];
                for (int i = 0; i < trackCount; i++)
                {
                    Rectangle rr = new Rectangle(_patternRect.Left + LayoutTrackStart(i), _patternRect.Top,
                        LayoutTrackWidth(i), Math.Max(1, _patternRect.Height));
                    int headerH = Math.Min(PreviewLayoutPixel(48), Math.Max(PreviewLayoutPixel(30), rr.Height / 4));
                    headerH = Math.Max(3, headerH);
                    int rowH = Math.Max(1, headerH / 3);
                    headerH = rowH * 3;
                    // 两行共享边界，余数依次给左、右格。极窄轨道的空格宽度为 0。
                    int third1 = (rr.Width + 2) / 3;
                    int third2 = rr.Width - (rr.Width + 1) / 3;
                    if (rr.Width >= PreviewLayoutPixel(24))
                    {
                        int designWidth = (int)Math.Round(rr.Width / (double)PreviewLayoutScale);
                        third1 = Math.Min(rr.Width, PreviewLayoutPixel((designWidth + 2) / 3));
                        third2 = Math.Max(third1, Math.Min(rr.Width, PreviewLayoutPixel(designWidth - (designWidth + 1) / 3)));
                    }
                    PatternTrack t = new PatternTrack();
                    t.Index = i;
                    t.Kind = i == 0 ? PatternTrackKind.OsuBase : PatternTrackKind.Layer;
                    t.TrackId = hostTrackCount >= 0 && i < _hostPatternTrackIds.Length
                        ? (_hostPatternTrackIds[i] ?? "")
                        : (i == 0 ? "base" : ("layer" + i.ToString(CultureInfo.InvariantCulture)));
                    t.Rect = rr;
                    t.HeaderHeight = headerH;
                    t.HeaderRow1Rect = new Rectangle(rr.Left, rr.Top, rr.Width, rowH);
                    t.HeaderRow2Rect = new Rectangle(rr.Left, rr.Top + rowH, rr.Width, rowH);
                    t.HeaderTitleRect = new Rectangle(rr.Left, rr.Top + 2 * rowH, rr.Width, rowH);
                    t.HeaderDecreaseRect = new Rectangle(rr.Left, rr.Top, third1, rowH);
                    t.HeaderDragHandleRect = i == 0 ? Rectangle.Empty : new Rectangle(rr.Left + third1, rr.Top, third2 - third1, rowH);
                    t.HeaderIncreaseRect = new Rectangle(rr.Left + third2, rr.Top, rr.Width - third2, rowH);
                    t.HeaderVisibleRect = new Rectangle(rr.Left, rr.Top + rowH, third1, rowH);
                    t.HeaderLogRect = new Rectangle(rr.Left + third1, rr.Top + rowH, third2 - third1, rowH);
                    t.HeaderNewLayerRect = new Rectangle(rr.Left + third2, rr.Top + rowH, rr.Width - third2, rowH);
                    t.HeaderButtonRect = t.HeaderVisibleRect;   // 兼容：row2 可见按钮
                    int rangeBottom = Math.Min(rr.Bottom, g.JudgeY - PreviewLayoutPixel(4));
                    int rangeTop = Math.Max(rr.Top, rangeBottom - PreviewLayoutPixel(14));
                    if (rangeBottom > rangeTop && rangeTop >= rr.Top + headerH)
                        t.RangeAnchorRect = new Rectangle(rr.Left, rangeTop, rr.Width, rangeBottom - rangeTop);
                    else
                        t.RangeAnchorRect = Rectangle.Empty;   // 轨道不含 judge 上方可放范围
                    t.Status = hostTrackCount >= 0 && i < _hostPatternTrackStatus.Length && _hostPatternTrackStatus[i] != null
                        ? _hostPatternTrackStatus[i]
                        : (i == 0 ? L.T("只读", "Read-only") : (t.Visible ? L.T("空轨", "Empty") : L.T("隐藏", "Hidden")));
                    t.FullTitle = hostTrackCount >= 0 && i < _hostPatternTrackTitles.Length
                        ? (_hostPatternTrackTitles[i] ?? "")
                        : (i == 0 ? "base" : ("layer " + i.ToString(CultureInfo.InvariantCulture)));
                    t.Visible = hostTrackCount < 0 || i >= _hostPatternTrackVisible.Length
                        || _hostPatternTrackVisible[i];
                    t.MixedVisibility = _hostPatternTrackMixed != null && i < _hostPatternTrackMixed.Length && _hostPatternTrackMixed[i];
                    g.Tracks[i] = t;
                }
                if (_gpuLayoutActive)
                {
                    _gpuPatternTracks = g.Tracks;
                    _gpuPatternTracksRevision = _patternGeometryRevision;
                    _gpuPatternTracksGeneration = _chartGeneration;
                }
            }
            BuildPatternBarGeometry(g);
            return g;
        }

        static ReadOnlyCollection<PreviewLinePrimitive> EmptyLinePrimitives()
        {
            return new ReadOnlyCollection<PreviewLinePrimitive>(new PreviewLinePrimitive[0]);
        }

        void PublishGridForPaint()
        {
            PreviewGridSnapshot s = new PreviewGridSnapshot();
            s.GridSnapshotId = _actualPaintId;
            s.ActualPaintId = _actualPaintId;
            s.GeometryRevision = _patternGeometryRevision;
            s.ChartGeneration = _chartGeneration;
            s.FromMs = _currentPaintFromMs;
            s.ToMs = _currentPaintToMs;
            s.PaintDivisor = _currentPaintDivisor;
            s.EmptyReason = _currentPaintGridReason;
            s.GridVisible = _beatGridVisible;
            s.GridOpacity = _beatGridOpacity;
            s.HasValidLines = (_currentPaintGridReason == PreviewEmptyReason.None && _currentPaintLines != null);
            if (s.HasValidLines)
            {
                s.Lines = new ReadOnlyCollection<GridLine>(new List<GridLine>(_currentPaintLines));
                float normalW = _gpuLayoutActive ? PreviewLayoutPixel(1f) : GridLineWidth(false);
                float measureW = GridRenderWidth(2);
                s.GridColors = new Color[8];
                s.GridWidths = new float[8];
                s.GridColors[0] = WithLayerOpacity(ColorForGridLine(2, 1), _beatGridOpacity); s.GridWidths[0] = measureW;
                s.GridColors[1] = WithLayerOpacity(ColorForGridLine(1, 1), _beatGridOpacity); s.GridWidths[1] = normalW;
                s.GridColors[2] = WithLayerOpacity(ColorForGridLine(0, 2), _beatGridOpacity); s.GridWidths[2] = normalW;
                s.GridColors[3] = WithLayerOpacity(ColorForGridLine(0, 3), _beatGridOpacity); s.GridWidths[3] = normalW;
                s.GridColors[4] = WithLayerOpacity(ColorForGridLine(0, 4), _beatGridOpacity); s.GridWidths[4] = normalW;
                s.GridColors[5] = WithLayerOpacity(ColorForGridLine(0, 6), _beatGridOpacity); s.GridWidths[5] = normalW;
                s.GridColors[6] = WithLayerOpacity(ColorForGridLine(0, 8), _beatGridOpacity); s.GridWidths[6] = normalW;
                s.GridColors[7] = WithLayerOpacity(ColorForGridLine(0, 0), _beatGridOpacity); s.GridWidths[7] = normalW;
            }
            else
                s.Lines = new ReadOnlyCollection<GridLine>(new GridLine[0]);
            _lastGridSnapshot = s;
        }

        PreviewLineSnapshot BuildLineSnapshot()
        {
            _lineSnapshotBuildCount++;
            PreviewLineSnapshot s = new PreviewLineSnapshot();
            s.LineSnapshotId = _actualPaintId;
            s.ActualPaintId = _actualPaintId;
            s.GeometryRevision = _patternGeometryRevision;
            s.ChartGeneration = _chartGeneration;
            s.EmptyReason = _currentPaintGridReason;
            s.NotePrimitives = EmptyLinePrimitives();
            s.TailPrimitives = EmptyLinePrimitives();
            bool validStage = _has && _stage.Height >= 8;
            bool notes = validStage && _noteLinesVisible && _noteLinesOpacity > 0;
            bool tails = notes && _noteTailLinesVisible && _noteTailLinesOpacity > 0;
            s.NoteLinesVisible = _noteLinesVisible;
            s.TailLinesVisible = _noteTailLinesVisible;
            s.RenderNotes = notes;
            s.RenderTails = tails;
            if (!notes) return s;
            double fromMs = _currentPaintFromMs, toMs = _currentPaintToMs;
            if (toMs < fromMs) { double tmp = fromMs; fromMs = toMs; toMs = tmp; }
            EnsureNoteLines();
            List<PreviewLinePrimitive> np = new List<PreviewLinePrimitive>();
            if (_noteLines != null)
            {
                int alpha = NoteLineAlphaFor(_noteLinesOpacity);
                int start = FirstLineAtOrAfter(_noteLines, fromMs);
                for (int i = start; i < _noteLines.Count; i++)
                {
                    if (_noteLines[i].Time > toMs || (_gpuLayoutActive && i - start >= MaximumGpuFrameNotes)) break;
                    PreviewLinePrimitive p = new PreviewLinePrimitive();
                    p.TimeMs = _noteLines[i].Time;
                    p.Count = _noteLines[i].Count;
                    p.Alpha = alpha;
                    p.WidthPx = _gpuLayoutActive ? PreviewLayoutPixel((float)Math.Max(1, Math.Min(16, _noteLines[i].Count))) : NoteLineWidthForPresses(_noteLines[i].Count);
                    p.Color = CNoteLine;
                    p.DashStyle = DashStyle.Solid;
                    np.Add(p);
                }
            }
            s.NotePrimitives = new ReadOnlyCollection<PreviewLinePrimitive>(np);
            if (!tails) { _linePrimitiveBuildCount += np.Count; return s; }
            EnsureNoteTailLines();
            List<PreviewLinePrimitive> tp = new List<PreviewLinePrimitive>();
            if (_noteTailLines != null)
            {
                int alpha = NoteLineAlphaFor(_noteTailLinesOpacity);
                int start = FirstLineAtOrAfter(_noteTailLines, fromMs);
                for (int i = start; i < _noteTailLines.Count; i++)
                {
                    if (_noteTailLines[i].Time > toMs || (_gpuLayoutActive && i - start >= MaximumGpuFrameNotes)) break;
                    PreviewLinePrimitive p = new PreviewLinePrimitive();
                    p.TimeMs = _noteTailLines[i].Time;
                    p.Count = _noteTailLines[i].Count;
                    p.Alpha = alpha;
                    p.WidthPx = _gpuLayoutActive ? PreviewLayoutPixel((float)Math.Max(1, Math.Min(16, _noteTailLines[i].Count))) : NoteLineWidthForPresses(_noteTailLines[i].Count);
                    p.Color = CNoteTailLine;
                    p.DashStyle = DashStyle.Dot;
                    tp.Add(p);
                }
            }
            s.TailPrimitives = new ReadOnlyCollection<PreviewLinePrimitive>(tp);
            _linePrimitiveBuildCount += np.Count + tp.Count;
            return s;
        }

        static int FirstLineAtOrAfter(List<NoteLineInfo> lines, double time)
        {
            int lo = 0, hi = lines == null ? 0 : lines.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (lines[mid].Time < time) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            long paintStart = Stopwatch.GetTimestamp();
            TracePaintMark(0);
            _actualPaintId++;
            _buildGridLinesCallsThisFrame = 0;
            RecalcLayout();
            if (_has) ClampJudgeTime();

            // G1sync：ChartGeneration 变化/清空强制一次动态并失效 pattern 区域。
            bool chartChanged = !_patternChartSeen || _patternChartGeneration != _chartGeneration;
            if (chartChanged)
            {
                _patternChartSeen = true;
                _patternChartGeneration = _chartGeneration;
                _patternForceDynamic = true;
                if (!_patternRect.IsEmpty) Invalidate(_patternRect);
            }
            bool forcePatternDynamic = _patternForceDynamic;

            int staticSig = ComputeStaticSignature();
            bool rebuilt = false;
            if (_staticCache == null || _staticCache.Width != Math.Max(1, Width) ||
                _staticCache.Height != Math.Max(1, Height) || staticSig != _staticCacheSignature)
            {
                RebuildStaticCache();
                rebuilt = true;
            }

            Graphics g = e.Graphics;
            TracePaintMark(6);
            // The cached background is fully opaque. SourceCopy avoids reading/blending
            // the previous double-buffer contents; restore SourceOver for dynamic alpha.
            if (!TryCopyStaticSurface(g, e.ClipRectangle))
            {
                CompositingMode previousCopyMode = g.CompositingMode;
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImageUnscaled(_staticCache, 0, 0);
                g.CompositingMode = previousCopyMode;
            }
            TracePaintMark(1);

            // T67：无变化不重绘——仅当缓存重建或动态内容签名变化时才画动态层。
            int dynSig = ComputeDynamicSignature();
            bool needDynamic = rebuilt || dynSig != _lastDynamicSignature || _has != _lastDynamicHas;
            Rectangle clip = e.ClipRectangle;
            Rectangle dynTime = _timeText;
            if (!_bookmarkButtons[2].IsEmpty) dynTime = Rectangle.Union(dynTime, _bookmarkButtons[2]);
            Rectangle dynTimeline = _axis;
            dynTimeline.Inflate(Ui.S(2), Ui.S(10));
            bool clipTouchesPattern = RightSvDrawing && !_patternRect.IsEmpty && clip.IntersectsWith(_patternRect);
            bool clipTouchesDynamic = clip.IsEmpty ||
                clip.IntersectsWith(_stage) ||
                (LeftSvDrawing && clip.IntersectsWith(_tempo)) ||
                clip.IntersectsWith(_progress) ||
                (_has && (clip.IntersectsWith(dynTime) || clip.IntersectsWith(dynTimeline))) ||
                clipTouchesPattern;
            if (needDynamic || clipTouchesDynamic || forcePatternDynamic)
            {
                _patternForceDynamic = false;
                _dynamicPaintCount++;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (_has)
                {
                    DrawStageDynamic(g);
                    TracePaintMark(2);
                    DrawAxisDynamic(g);
                    TracePaintMark(3);
                }
                else
                {
                    _currentPaintLines = null;
                    _currentPaintFromMs = 0;
                    _currentPaintToMs = 0;
                    _currentPaintDivisor = 0;
                    _currentPaintGridReason = string.IsNullOrEmpty(_lastError)
                        ? PreviewEmptyReason.NoChart : PreviewEmptyReason.ChartInvalid;
                }
                if (_patternPainter != null && RightSvDrawing)
                {
                    PublishGridForPaint();
                    _lastLineSnapshot = BuildLineSnapshot();
                }
                else
                {
                    _lastGridSnapshot = null;
                    _lastLineSnapshot = null;
                }
                _lastDynamicSignature = dynSig;
                TracePaintMark(4);
                _lastDynamicHas = _has;
                if (_patternPainter != null && RightSvDrawing)
                {
                    PreviewPaintFrame frame = new PreviewPaintFrame();
                    frame.ActualPaintId = _actualPaintId;
                    frame.GeometryRevision = _patternGeometryRevision;
                    frame.ChartGeneration = _chartGeneration;
                    frame.JudgeTimeExact = _judgeTime;
                    frame.PreviewSpanMs = PreviewSpanMs;
                    frame.DynamicBranch = true;
                    frame.Busy = IsUiActivityBusy();
                    frame.ChartChanged = chartChanged;
                    frame.ForceDynamic = forcePatternDynamic;
                    frame.BuildGridLinesCalls = (int)_buildGridLinesCallsThisFrame;
                    frame.GridSnapshotId = _lastGridSnapshot == null ? 0 : _lastGridSnapshot.GridSnapshotId;
                    frame.LineSnapshotId = _lastLineSnapshot == null ? 0 : _lastLineSnapshot.LineSnapshotId;
                    frame.EmptyReason = _lastGridSnapshot == null ? PreviewEmptyReason.NoChart : _lastGridSnapshot.EmptyReason;
                    _lastPaintFrame = frame;
                    DrawSvEffect(g, _patternRect, _rightSvOpacity, ref _rightSvSurface, delegate(Graphics layer) {
                        _patternPainter.PaintDynamic(layer, frame, BuildPatternGeometrySnapshot(), _lastGridSnapshot, _lastLineSnapshot);
                    });
                }
            }

            var patternPainter = _patternPainter as MainFormPatternPainter;
            if (RightSvDrawing && patternPainter != null) patternPainter.PaintLayerDeleteBadge(g);
            DrawLayoutAdjustment(g);
            FinishPaintTelemetry(paintStart);
            TracePaintMark(5);
        }

        // ---- T67：静态 UI 层缓存（Header/Controls/Axis 静态部分/Stage 静态部分）----
        void RebuildStaticCache()
        {
            long start = Stopwatch.GetTimestamp();
            ReleaseStaticSurface();
            int w = Math.Max(1, Width);
            int h = Math.Max(1, Height);
            if (_staticCache != null) { try { _staticCache.Dispose(); } catch { } }
            _staticCache = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics cg = Graphics.FromImage(_staticCache))
            {
                cg.Clear(BackColor);
                DrawPreviewBackground(cg);
                cg.SmoothingMode = SmoothingMode.AntiAlias;
                DrawHeader(cg);
                DrawStageStatic(cg);
                if (LeftSvStaticCached) DrawTempoStatic(cg);
                DrawAxisStatic(cg);
                DrawControls(cg);
                if (_penFrameEdge == null) _penFrameEdge = new Pen(Color.FromArgb(36, 42, 51));
                cg.DrawRectangle(_penFrameEdge, 0, 0, w - 1, h - 1);
            }
            BuildStaticSurface();
            _staticCacheSignature = ComputeStaticSignature();
            _staticCacheBuildCount++;
            _staticCacheBuildLastMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            _lastDynamicSignature = 0;   // 强制下一帧画动态层（缓存内容已变）
        }

        // A native copy of the opaque static layer avoids GDI+ reading/converting the
        // WinForms DDB on every frame. Rebuilt/disposed with _staticCache, never per paint.
        IntPtr _staticSurfaceDc, _staticSurfaceBitmap, _staticSurfacePrevious;
        [DllImport("gdi32.dll", EntryPoint = "CreateCompatibleDC")]
        static extern IntPtr StaticCreateDC(IntPtr dc);
        [DllImport("gdi32.dll", EntryPoint = "SelectObject")]
        static extern IntPtr StaticSelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
        static extern bool StaticDeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", EntryPoint = "DeleteDC")]
        static extern bool StaticDeleteDC(IntPtr dc);
        [DllImport("gdi32.dll", EntryPoint = "SaveDC")]
        static extern int StaticSaveDC(IntPtr dc);
        [DllImport("gdi32.dll", EntryPoint = "RestoreDC")]
        static extern bool StaticRestoreDC(IntPtr dc, int saved);
        [DllImport("gdi32.dll", EntryPoint = "ExtSelectClipRgn")]
        static extern int StaticIntersectClip(IntPtr dc, IntPtr region, int mode);
        [DllImport("gdi32.dll", EntryPoint = "BitBlt")]
        static extern bool StaticBitBlt(IntPtr dst, int x, int y, int width, int height,
            IntPtr src, int sx, int sy, uint rop);


        void ReleaseStaticSurface()
        {
            if (_staticSurfaceDc != IntPtr.Zero && _staticSurfacePrevious != IntPtr.Zero)
                StaticSelectObject(_staticSurfaceDc, _staticSurfacePrevious);
            if (_staticSurfaceBitmap != IntPtr.Zero) StaticDeleteObject(_staticSurfaceBitmap);
            if (_staticSurfaceDc != IntPtr.Zero) StaticDeleteDC(_staticSurfaceDc);
            _staticSurfaceDc = _staticSurfaceBitmap = _staticSurfacePrevious = IntPtr.Zero;
        }

        void BuildStaticSurface()
        {
            try
            {
                _staticSurfaceDc = StaticCreateDC(IntPtr.Zero);
                if (_staticSurfaceDc == IntPtr.Zero) return;
                _staticSurfaceBitmap = _staticCache.GetHbitmap();
                _staticSurfacePrevious = StaticSelectObject(_staticSurfaceDc, _staticSurfaceBitmap);
                if (_staticSurfacePrevious == IntPtr.Zero || _staticSurfacePrevious == new IntPtr(-1))
                { _staticSurfacePrevious = IntPtr.Zero; ReleaseStaticSurface(); }
            }
            catch { ReleaseStaticSurface(); }
        }

        bool TryCopyStaticSurface(Graphics g, Rectangle clip)
        {
            if (_playbackTrace != null && (_traceCopyInfo == null || _playbackTraceCount == 100))
            {
                using (Matrix transform = g.Transform)
                    _traceCopyInfo = "dc=" + _staticSurfaceDc + " bitmap=" + _staticSurfaceBitmap +
                        " clip=" + clip + " client=" + ClientRectangle + " identity=" + transform.IsIdentity +
                        " unit=" + g.PageUnit + " pageScale=" + g.PageScale + " transform=" +
                        string.Join(",", Array.ConvertAll(transform.Elements, delegate(float x) { return x.ToString("R", CultureInfo.InvariantCulture); }));
            }
            if (_staticSurfaceDc == IntPtr.Zero || _staticSurfaceBitmap == IntPtr.Zero) return false;
            using (Matrix transform = g.Transform)
            {
                float[] elements = transform.Elements;
                if (elements[0] != 1f || elements[1] != 0f || elements[2] != 0f ||
                    elements[3] != 1f || elements[4] != 0f || elements[5] != 0f || g.PageScale != 1f) return false;
            }
            if (g.PageUnit != GraphicsUnit.Display && g.PageUnit != GraphicsUnit.Pixel) return false;
            Rectangle copy = Rectangle.Intersect(ClientRectangle, clip);
            if (copy.IsEmpty) return false;
            IntPtr target = IntPtr.Zero;
            IntPtr regionHandle = IntPtr.Zero;
            int saved = 0;
            try
            {
                using (Region region = g.Clip) regionHandle = region.GetHrgn(g);
                target = g.GetHdc();
                TracePaintMark(7);
                saved = StaticSaveDC(target);
                if (saved == 0 || StaticIntersectClip(target, regionHandle, 1) == 0) return false; // RGN_AND
                bool copied = StaticBitBlt(target, copy.X, copy.Y, copy.Width, copy.Height,
                    _staticSurfaceDc, copy.X, copy.Y, 0x00CC0020); // SRCCOPY, same source coordinates
                TracePaintMark(8);
                return copied;
            }
            catch (ExternalException) { return false; }
            finally
            {
                if (saved != 0) StaticRestoreDC(target, saved);
                if (target != IntPtr.Zero) g.ReleaseHdc(target);
                if (regionHandle != IntPtr.Zero) StaticDeleteObject(regionHandle);
                TracePaintMark(9);
            }
        }

        /// <summary>T67：静态层签名——尺寸/DPI/主题（颜色常量）/播放态/热区/档位/谱面信息变化才重建。</summary>
        int ComputeStaticSignature()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + _backgroundRevision;
                h = h * 31 + Width;
                h = h * 31 + Height;
                h = h * 31 + (_has ? 1 : 0);
                h = h * 31 + _keys;
                h = h * 31 + NoteCount;
                h = h * 31 + (_title == null ? 0 : _title.GetHashCode());
                h = h * 31 + (_version == null ? 0 : _version.GetHashCode());
                h = h * 31 + (_audioPath == null ? 0 : _audioPath.GetHashCode());
                h = h * 31 + (_audioError == null ? 0 : _audioError.GetHashCode());
                h = h * 31 + (_audioFileMissing == null ? 0 : _audioFileMissing.GetHashCode());
                h = h * 31 + _chartGeneration;   // T68：谱面身份/重载世代
                h = h * 31 + (_playing ? 1 : 0);
                h = h * 31 + (_distanceMode ? 1 : 0);
                h = h * 31 + _hot;
                h = h * 31 + (_dragSlider ? 1 : 0);
                h = h * 31 + (_dragSpeed ? 1 : 0);
                h = h * 31 + _divisor;
                h = h * 31 + (_specialSubdivisions ? 1 : 0);
                h = h * 31 + _speedStep;
                h = h * 31 + (_audioPaused ? 1 : 0);
                h = h * 31 + _header.GetHashCode();
                h = h * 31 + _stage.GetHashCode();
                h = h * 31 + _tempo.GetHashCode();
                h = h * 31 + (LeftSvStaticCached ? 1 : 0);
                h = h * 31 + (OverviewDrawing && _overviewOpacity >= 1 ? 1 : 0);
                h = h * 31 + _progress.GetHashCode();
                h = h * 31 + _redColumn.GetHashCode();
                h = h * 31 + _greenColumn.GetHashCode();
                h = h * 31 + _axis.GetHashCode();
                h = h * 31 + _toolbar.GetHashCode();
                h = h * 31 + _timeText.GetHashCode();
                h = h * 31 + _timeline.GetHashCode();
                return h;
            }
        }

        /// <summary>T67：动态层签名——判定线时间/格线/预览效果/时间显示格式等变化时需要重画。</summary>
        int ComputeDynamicSignature()
        {
            unchecked
            {
                int h = 17;
                long judgeBits = BitConverter.DoubleToInt64Bits(_judgeTime);
                h = h * 31 + _backgroundRevision;
                h = h * 31 + _noteAlignmentRevision;
                h = h * 31 + _outputOverviewRevision;
                h = h * 31 + (int)judgeBits;
                h = h * 31 + (int)(judgeBits >> 32);
                h = h * 31 + _divisor;
                h = h * 31 + (_specialSubdivisions ? 1 : 0);
                h = h * 31 + (_beatGridVisible ? 1 : 0);
                h = h * 31 + BitConverter.DoubleToInt64Bits(_beatGridOpacity).GetHashCode();
                h = h * 31 + (_noteLinesVisible ? 1 : 0);   // T122：note 线开关
                h = h * 31 + BitConverter.DoubleToInt64Bits(_noteLinesOpacity).GetHashCode();       // T130
                h = h * 31 + (_noteTailLinesVisible ? 1 : 0);                                        // T130
                h = h * 31 + _leftSvVisible.GetHashCode();
                h = h * 31 + _rightSvVisible.GetHashCode();
                h = h * 31 + _leftSvOpacity.GetHashCode();
                h = h * 31 + _rightSvOpacity.GetHashCode();
                h = h * 31 + _overviewOpacity.GetHashCode();
                h = h * 31 + (_averageSpeedVisible ? 1 : 0);
                h = h * 31 + _averageSpeedOpacity.GetHashCode();
                h = h * 31 + _bottomCoverColor.GetHashCode();
                h = h * 31 + _bookmarkRevision;
                h = h * 31 + _previewControlsHoverKey;
                h = h * 31 + _leftSvRangeRevision;
                h = h * 31 + BitConverter.DoubleToInt64Bits(_noteTailLinesOpacity).GetHashCode();    // T130
                h = h * 31 + (_notesHeadsVisible ? 1 : 0);
                h = h * 31 + BitConverter.DoubleToInt64Bits(_notesHeadsOpacity).GetHashCode();
                h = h * 31 + (_holdBodiesVisible ? 1 : 0);
                h = h * 31 + BitConverter.DoubleToInt64Bits(_holdBodiesOpacity).GetHashCode();
                h = h * 31 + (_holdTailsVisible ? 1 : 0);
                h = h * 31 + BitConverter.DoubleToInt64Bits(_holdTailsOpacity).GetHashCode();
                h = h * 31 + (_timeRawDisplay ? 1 : 0);
                h = h * 31 + BitConverter.DoubleToInt64Bits(PreviewSpanMs).GetHashCode();
                h = h * 31 + TimelineEndMs.GetHashCode();
                h = h * 31 + BitConverter.DoubleToInt64Bits(_baseBpm).GetHashCode();   // T97：基准BPM变化重画红线轨
                h = h * 31 + _distanceRevision;
                h = h * 31 + _defaultLaneWidth;
                h = h * 31 + _chartGeneration;   // T68：切谱/重载必须触发动态层重画
                return h;
            }
        }

        // ---- T67：轻量帧时间遥测（不改变 UI 外观；env SP_FRAME_TELEMETRY=1 时写日志）----
        void FinishPaintTelemetry(long startTicks)
        {
            double ms = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
            _paintCount++;
            _paintTicksTotal += Stopwatch.GetTimestamp() - startTicks;
            _paintLastMs = ms;
            if (ms > _paintMaxMs) _paintMaxMs = ms;
            try
            {
                if (_frameTelemetryLogEnabled)
                {
                    _telemetryFramesUntilLog--;
                    if (_telemetryFramesUntilLog <= 0)
                    {
                        _telemetryFramesUntilLog = 120;
                        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "StutterPro_frame_telemetry.log");
                        System.IO.File.AppendAllText(path,
                            DateTime.Now.ToString("HH:mm:ss") + " frames=" + _paintCount +
                            " avg=" + PaintTelemetryAverageMs.ToString("0.00", CultureInfo.InvariantCulture) +
                            "ms last=" + _paintLastMs.ToString("0.00", CultureInfo.InvariantCulture) +
                            "ms max=" + _paintMaxMs.ToString("0.00", CultureInfo.InvariantCulture) +
                            "ms cacheBuilds=" + _staticCacheBuildCount + Environment.NewLine);
                    }
                }
            }
            catch { }
        }

        /// <summary>T67：诊断/测试——平均 OnPaint 毫秒数。</summary>
        internal double PaintTelemetryAverageMs
        {
            get { return _paintCount == 0 ? 0 : _paintTicksTotal * 1000.0 / Stopwatch.Frequency / _paintCount; }
        }
        /// <summary>T67：诊断/测试——最近一帧 OnPaint 毫秒数。</summary>
        internal double PaintTelemetryLastMs { get { return _paintLastMs; } }
        /// <summary>T67：诊断/测试——最大单帧 OnPaint 毫秒数。</summary>
        internal double PaintTelemetryMaxMs { get { return _paintMaxMs; } }
        /// <summary>T67：诊断/测试——OnPaint 次数。</summary>
        internal long PaintTelemetryCount { get { return _paintCount; } }
        /// <summary>T67：诊断/测试——实际重画动态层次数（无变化不重绘验证）。</summary>
        internal long DynamicPaintCount { get { return _dynamicPaintCount; } }
        /// <summary>T67：诊断/测试——静态层缓存重建次数。</summary>
        internal int StaticCacheBuildCount { get { return _staticCacheBuildCount; } }
        /// <summary>T67：诊断/测试——最近一次静态层重建耗时 ms。</summary>
        internal double StaticCacheBuildLastMs { get { return _staticCacheBuildLastMs; } }
        /// <summary>T67：诊断/测试——清空帧时间遥测。</summary>
        internal void ResetPaintTelemetry()
        {
            _paintCount = 0; _paintTicksTotal = 0; _paintLastMs = 0; _paintMaxMs = 0; _dynamicPaintCount = 0;
        }

        /// <summary>T67：测试/对照——不经缓存直接按原顺序绘制整帧（像素一致性校验用）。</summary>
        internal void RenderReference(Graphics g)
        {
            g.Clear(BackColor);
            DrawPreviewBackground(g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawHeader(g);
            DrawStage(g);
            DrawAxis(g);
            DrawControls(g);
            if (_penFrameEdge == null) _penFrameEdge = new Pen(Color.FromArgb(36, 42, 51));
            g.DrawRectangle(_penFrameEdge, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        }

        // ---- T67：常用资源缓存 ----
        Brush StageBrush()
        {
            Color color = BackgroundSurfaceColor(CStage);
            if (_brushStage == null || _brushStage.Color != color)
            {
                if (_brushStage != null) _brushStage.Dispose();
                _brushStage = new SolidBrush(color);
            }
            return _brushStage;
        }
        Brush PastBrush() { if (_brushPast == null) _brushPast = new SolidBrush(CPastShade); return _brushPast; }
        Brush JudgeBrush() { if (_brushJudge == null) _brushJudge = new SolidBrush(CJudge); return _brushJudge; }
        Pen StageEdgePen() { if (_penStageEdge == null) _penStageEdge = new Pen(CStageEdge); return _penStageEdge; }

        Pen[] GridPens(double op)
        {
            if (_gridPens != null && Math.Abs(_gridPensOpacity - op) < 1e-9 && _gridPens[0].Width == GridRenderWidth(2)) return _gridPens;
            if (_gridPens != null) { for (int i = 0; i < _gridPens.Length; i++) if (_gridPens[i] != null) _gridPens[i].Dispose(); }
            float normalW = GridLineWidth(false);
            float measureW = GridRenderWidth(2);
            _gridPens = new Pen[8];
            _gridPens[0] = new Pen(WithLayerOpacity(ColorForGridLine(2, 1), op), measureW);
            _gridPens[1] = new Pen(WithLayerOpacity(ColorForGridLine(1, 1), op), normalW);
            _gridPens[2] = new Pen(WithLayerOpacity(ColorForGridLine(0, 2), op), normalW);
            _gridPens[3] = new Pen(WithLayerOpacity(ColorForGridLine(0, 3), op), normalW);
            _gridPens[4] = new Pen(WithLayerOpacity(ColorForGridLine(0, 4), op), normalW);
            _gridPens[5] = new Pen(WithLayerOpacity(ColorForGridLine(0, 6), op), normalW);
            _gridPens[6] = new Pen(WithLayerOpacity(ColorForGridLine(0, 8), op), normalW);
            _gridPens[7] = new Pen(WithLayerOpacity(ColorForGridLine(0, 0), op), normalW);
            _gridPensOpacity = op;
            return _gridPens;
        }

        void EnsureLayerBrushes(double noteOp, double bodyOp, double tailOp)
        {
            if (_noteBrush == null || Math.Abs(_noteBrushOp - noteOp) > 1e-9)
            { if (_noteBrush != null) _noteBrush.Dispose(); _noteBrush = new SolidBrush(WithLayerOpacity(CNote, noteOp)); _noteBrushOp = noteOp; }
            if (_bodyBrush == null || Math.Abs(_bodyBrushOp - bodyOp) > 1e-9)
            { if (_bodyBrush != null) _bodyBrush.Dispose(); _bodyBrush = new SolidBrush(WithLayerOpacity(CLnBody, bodyOp)); _bodyBrushOp = bodyOp; }
            if (_tailBrush == null || Math.Abs(_tailBrushOp - tailOp) > 1e-9)
            { if (_tailBrush != null) _tailBrush.Dispose(); _tailBrush = new SolidBrush(WithLayerOpacity(CNote, tailOp)); _tailBrushOp = tailOp; }
        }

        /// <summary>
        /// 顶栏：只画标题/难度/键数/note 数（T16 起当前时间移到时间轴左侧，顶栏不再重复）。
        /// 空状态整行留空（空提示只在轨道中央一处）。
        /// </summary>
        void DrawHeader(Graphics g)
        {
            if (!_has) return;
            int titleW = Math.Max(1, _toolbar.Left - _header.Left - PreviewLayoutPixel(8));
            Rectangle titleRect = new Rectangle(_header.Left, _header.Top, titleW, _header.Height);
            DrawPreviewText(g, PreviewHeaderText(), titleRect, CText, false, StringAlignment.Near);
        }

        string PreviewHeaderText()
        {
            const string separator = "  ·  ";
            int count = NoteCount;
            string text = _title.Length > 0 ? _title : _version;
            if (_title.Length > 0 && _version.Length > 0) text += separator + _version;
            if (text.Length > 0) text += separator;
            return text + _keys.ToString(CultureInfo.InvariantCulture) + "K" + separator
                + count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " note" : " notes");
        }

        void DrawStage(Graphics g)
        {
            DrawStageStatic(g);
            if (LeftSvStaticCached) DrawTempoStatic(g);
            if (_has) DrawStageDynamic(g);
        }

        /// <summary>T67：Stage 静态部分（背景/空提示/过去遮罩/判定线）——缓存层。</summary>
        void DrawStageStatic(Graphics g)
        {
            if (OverviewDrawing && _overviewOpacity >= 1) DrawProgressStatic(g);
            if (_stage.Width < 8 || _stage.Height < 8) return;
            g.FillRectangle(StageBrush(), _stage);

            if (!_has)
            {
                // P3 文案去重：整个预览只在轨道中央保留这一处空状态提示
                DrawPreviewText(g, EmptyHint, _stage, Color.FromArgb(96, 104, 116), false, StringAlignment.Center);
                g.DrawRectangle(StageEdgePen(), _stage.Left, _stage.Top, _stage.Width - 1, _stage.Height - 1);
                return;
            }

            // 判定线下方（已过去的部分）轻微压暗
            Rectangle past = new Rectangle(_stage.Left, _judgeY, _stage.Width,
                                           Math.Max(0, _stage.Bottom - _judgeY));
            g.FillRectangle(PastBrush(), past);

            // ---- 判定线（T26 黄绿；T32 改顶边对齐：顶部贴线、整体在线下方，粗细再加 1×细分线宽）----
            g.FillRectangle(JudgeBrush(), _stage.Left + 1, JudgeLineTop, _stage.Width - 2, JudgeLineThickness);
        }

        /// <summary>T67：Stage 动态部分（格线 + note线 + LN/note + 进度视口框 + 轨道边框）——每帧按判定线时间重画。</summary>
        void DrawStageDynamic(Graphics g)
        {
            _currentPaintLines = null;
            _currentPaintGridReason = PreviewEmptyReason.None;
            _currentPaintDivisor = 0;
            _currentPaintFromMs = _judgeTime;
            _currentPaintToMs = _judgeTime;
            if (StageGeometryTooSmall)
            {
                _currentPaintGridReason = PreviewEmptyReason.StageTooSmall;
                DrawLeftSvEffect(g, _judgeTime, _judgeTime);
                DrawOverviewEffect(g);
                return;
            }
            double tTop = TimeAtY(_stage.Top);
            double tBot = TimeAtY(_stage.Bottom);
            double fromMs = Math.Min(tTop, tBot) - 1;
            double toMs = Math.Max(tTop, tBot) + 1;
            _currentPaintFromMs = fromMs;
            _currentPaintToMs = toMs;
            // T97：格线一次生成，同时铺到变速预览区两列和 note 区（同 y/同样式），避免重复 BuildGridLines。
            if (_beatGridVisible && _beatGridOpacity > 0)
            {
                int d = PaintDivisor();
                Pen[] pens = GridPens(_beatGridOpacity);
                List<GridLine> lines = BuildGridLines(fromMs, toMs, d);
                _buildGridLinesCalls++;
                _buildGridLinesCallsThisFrame++;
                _currentPaintLines = lines;
                _currentPaintDivisor = d;
                DrawGridLinesArea(g, _stage, lines, pens);
            }
            else
            {
                _currentPaintGridReason = _beatGridVisible
                    ? PreviewEmptyReason.GridOpacityZero
                    : PreviewEmptyReason.GridDisabled;
            }
            // T122：note 线（镜像现有细分线实际范围：note 区 + 变速区；进度区当前无细分线，不画）
            DrawGdiBookmarkLines(g, _stage, fromMs, toMs);
            DrawNoteLinesArea(g, _stage, fromMs, toMs);
            // T130：面尾线（note线附属项；父可见且不透明>0 才画）
            DrawNoteTailLinesArea(g, _stage, fromMs, toMs);
            // T97：红线 BPM 折线/填充/基准虚线（在格线/note线之上）
            DrawLeftSvEffect(g, fromMs, toMs);
            // T101/T122：进度区（视口框填充在红绿线之下，边框在红绿线之上）
            DrawOverviewEffect(g);
            if (_stage.Width < 8) return;

            // ---- LN 与 note -----------------------------------------------
            // Graphics.Clip 的 getter 返回的是裁剪区副本：直接保存/回写会每次 Paint 泄漏
            // 一个 Region（D 审查 ①），这里用 Save/Restore 保存绘图状态。
            EnsureLayerBrushes(_notesHeadsOpacity, _holdBodiesOpacity, _holdTailsOpacity);
            GraphicsState clipState = g.Save();
            try
            {
                g.SetClip(_stage);
                DrawNotes(g);
                DrawAverageSpeedGdi(g);
                DrawNoteEditorOverlayGdi(g);
                Rectangle cover = BottomCoverBounds();
                if (!cover.IsEmpty)
                    using (var brush = new SolidBrush(_bottomCoverColor)) g.FillRectangle(brush, cover);
            }
            finally
            {
                g.Restore(clipState);
            }

            g.DrawRectangle(StageEdgePen(), _stage.Left, _stage.Top, _stage.Width - 1, _stage.Height - 1);
        }

        /// <summary>T97：把已生成的节拍格线铺到指定矩形区域（note 区或变速区）。</summary>
        void DrawGridLinesArea(Graphics g, Rectangle area, List<GridLine> lines, Pen[] pens)
        {
            if (area.Width < 2 || area.Height < 2) return;
            for (int i = 0; i < lines.Count; i++)
            {
                GridLine gl = lines[i];
                float y = YOf(gl.Time);
                if (y < area.Top - 1 || y > area.Bottom + 1) continue;
                y = (float)Math.Round(y) + 0.5f;
                Pen pen;
                if (gl.Kind == 2) pen = pens[0];
                else if (gl.Kind == 1) pen = pens[1];
                else
                {
                    switch (gl.Denom)
                    {
                        case 2: pen = pens[2]; break;
                        case 3: pen = pens[3]; break;
                        case 4: pen = pens[4]; break;
                        case 6: pen = pens[5]; break;
                        case 8: pen = pens[6]; break;
                        default: pen = pens[7]; break;
                    }
                }
                g.DrawLine(pen, area.Left + 1, y, area.Right - 2, y);
            }
        }

        // ==================================================================
        // T97：变速预览区（左侧；红线列 + 绿线列；红线 BPM 折线图）
        // ==================================================================

        /// <summary>T97：变速预览区静态几何（两列底/边框）——缓存层。</summary>
        void DrawTempoStatic(Graphics g)
        {
            if (_tempo.Width < 2 || _tempo.Height < 2) return;
            g.FillRectangle(StageBrush(), _tempo);
            // 两列无间隔；仅外框，不画列名。绿线列本轮仅几何/细分线预留。
            g.DrawRectangle(StageEdgePen(), _tempo.Left, _tempo.Top,
                            _tempo.Width - 1, _tempo.Height - 1);
        }

        /// <summary>T97：变速预览区动态层（红线折线/填充/基准虚线；细分线由 DrawStageDynamic 统一铺）。</summary>
        void DrawTempoDynamic(Graphics g)
        {
            if (_tempo.Width < 2 || _tempo.Height < 2 || !_has) return;
            EnsureLeftTrackScales();
            DrawRedBpmChart(g);
            DrawSvFinalGreenChart(g);
            DrawGdiOutputRangeTools(g);
            DrawGdiLeftTrackChrome(g);
        }

        /// <summary>红线折线以当前轨道量程绘制，填充延伸至右侧。</summary>
        void DrawRedBpmChart(Graphics g)
        {
            Rectangle rc = _redColumn;
            if (rc.Width < 4 || rc.Height < 4 || _chart == null) return;
            List<OsuTimingPoint> reds = _chart.UninheritedPoints;
            if (reds == null || reds.Count == 0) return;

            double tTop = TimeAtY(_tempo.Top);
            double tBot = TimeAtY(_tempo.Bottom);
            double fromMs = Math.Min(tTop, tBot);
            double toMs = Math.Max(tTop, tBot);
            if (toMs <= fromMs) return;

            if (_tempoRedFill == null) _tempoRedFill = new SolidBrush(WithLayerOpacity(CTempoRed, 0.20));
            if (_tempoRedLine == null) _tempoRedLine = new Pen(CTempoRed, Math.Max(1f, Ui.Sf(1.5f)));
            if (_tempoBaseLine == null)
            {
                _tempoBaseLine = new Pen(Color.FromArgb(220, 180, 20, 20), Math.Max(1f, Ui.Sf(1f)));
                _tempoBaseLine.DashStyle = DashStyle.DashDot;
            }

            GraphicsState st = g.Save();
            try
            {
                g.SetClip(rc);
                List<PointF> boundary = new List<PointF>();
                double lastNote = _chart.LastTime;
                for (int i = 0; i < reds.Count; i++)
                {
                    OsuTimingPoint tp = reds[i];
                    double segStart = tp.TimeExact;
                    double segEnd = i + 1 < reds.Count
                        ? reds[i + 1].TimeExact
                        : (lastNote > segStart ? lastNote : toMs + 1);   // 末段延续到 LastTime；否则到可见右边缘
                    if (segEnd < segStart) segEnd = segStart;
                    double vStart = Math.Max(segStart, fromMs);
                    double vEnd = Math.Min(segEnd, toMs);
                    if (vEnd <= vStart) continue;
                    float yStart = YOf(vStart);
                    float yEnd = YOf(vEnd);
                    int x = LeftTrackX(0, tp.Bpm, rc);
                    boundary.Add(new PointF(x, yStart));
                    boundary.Add(new PointF(x, yEnd));
                }
                if (boundary.Count >= 2)
                {
                    // 折线 + 与右边缘包围区域填充（#B41414，20%）
                    PointF[] line = boundary.ToArray();
                    List<PointF> fill = new List<PointF>(boundary);
                    fill.Add(new PointF(rc.Right, boundary[boundary.Count - 1].Y));
                    fill.Add(new PointF(rc.Right, boundary[0].Y));
                    if (fill.Count >= 3) g.FillPolygon(_tempoRedFill, fill.ToArray());
                    g.DrawLines(_tempoRedLine, line);
                }

                // T101：每条红线变化点从 BPM 折线画 1px 横线到右边缘（BPM=0）
                if (_tempoConnectorPen == null) _tempoConnectorPen = new Pen(CTempoRed, 1f);
                for (int i = 0; i < reds.Count; i++)
                {
                    float y = YOf(reds[i].TimeExact);
                    if (y < rc.Top || y > rc.Bottom) continue;
                    int x = LeftTrackX(0, reds[i].Bpm, rc);
                    g.DrawLine(_tempoConnectorPen, x, y, rc.Right, y);
                }

                if (LeftReferenceInRange(0, _leftReferenceBpm))
                {
                    int reference = LeftTrackX(0, _leftReferenceBpm, rc);
                    g.DrawLine(_tempoBaseLine, reference, rc.Top, reference, rc.Bottom);
                }
            }
            finally
            {
                g.Restore(st);
            }
        }

        /// <summary>T101：进度预览区静态几何（底色/边框）——缓存层；内容动态绘制。</summary>
        void DrawProgressStatic(Graphics g)
        {
            if (_progress.Width < 2 || _progress.Height < 2) return;
            g.FillRectangle(StageBrush(), _progress);
            g.DrawRectangle(StageEdgePen(), _progress.Left, _progress.Top,
                            _progress.Width - 1, _progress.Height - 1);
        }

        /// <summary>T101：全图进度预览区——红线 BPM 折线 + 全部绿线横线（半透明自然混色）。
        /// 内容与 judge/滚动无关，按 chart/base/几何缓存成位图，每帧仅 blit；避免每帧重画全部绿线。</summary>
        void DrawProgressDynamic(Graphics g)
        {
            Rectangle rc = _progress;
            if (rc.Width < 2 || rc.Height < 2 || !_has || _chart == null) return;
            int key = ComputeProgressCacheKey();
            if (_progressCache == null || key != _progressCacheKey)
            {
                if (_progressCache != null) { try { _progressCache.Dispose(); } catch { } }
                _progressCache = new Bitmap(rc.Width, rc.Height, PixelFormat.Format32bppPArgb);
                using (Graphics cg = Graphics.FromImage(_progressCache))
                {
                    cg.Clear(Color.Transparent);
                    cg.SmoothingMode = SmoothingMode.AntiAlias;
                    cg.TranslateTransform(-rc.Left, -rc.Top);
                    DrawProgressContent(cg, rc);
                }
                _progressCacheKey = key;
                _progressCacheBuildCount++;
            }
            g.DrawImageUnscaled(_progressCache, rc.Left, rc.Top);
        }

        /// <summary>T101：进度区缓存键（chart 世代/基准BPM/几何/时间轴末尾）。</summary>
        int ComputeProgressCacheKey()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + _chartGeneration;
                h = h * 31 + _outputOverviewRevision;
                h = h * 31 + BitConverter.DoubleToInt64Bits(_baseBpm).GetHashCode();
                h = h * 31 + _progress.GetHashCode();
                h = h * 31 + _defaultLaneWidth;
                h = h * 31 + TimelineEndMs.GetHashCode();
                h = h * 31 + (_chart == null ? 0 : _chart.TimingPoints.Count);
                h = h * 31 + _distanceRevision;
                return h;
            }
        }

        /// <summary>T101：绘制进度区内容（全局坐标；缓存位图时已平移）。</summary>
        void DrawProgressContent(Graphics g, Rectangle rc)
        {
            double endMs = TimelineEndMs;
            if (endMs <= 0) endMs = Math.Max(1, _chart.LastTime);
            if (_progressGreenPen == null) _progressGreenPen = new Pen(Color.FromArgb(200, CTempoGreen), 1f);
            if (_progressRedPen == null) _progressRedPen = new Pen(Color.FromArgb(200, CTempoRed), 1f);
            DrawOutputOverviewMarkers(g, rc);
            // 2) 全图红线 BPM 折线（时间底=0、顶=TimelineEnd；末段延续到时间轴末尾）
            List<OsuTimingPoint> reds = _chart.UninheritedPoints;
            if (reds != null && reds.Count > 0)
            {
                List<PointF> pts = new List<PointF>();
                for (int i = 0; i < reds.Count; i++)
                {
                    double segStart = reds[i].TimeExact;
                    double segEnd = i + 1 < reds.Count ? reds[i + 1].TimeExact : endMs;
                    if (segEnd < segStart) segEnd = segStart;
                    if (segEnd < 0 || segStart > endMs) continue;
                    double vStart = Math.Max(0, segStart);
                    double vEnd = Math.Min(endMs, segEnd);
                    if (vEnd <= vStart) continue;
                    int x = BpmToX(rc, reds[i].Bpm);
                    pts.Add(new PointF(x, ProgressY(vStart)));
                    pts.Add(new PointF(x, ProgressY(vEnd)));
                }
                if (pts.Count >= 2) g.DrawLines(_progressRedPen, pts.ToArray());
            }
        }

        /// <summary>T101：进度区时间 → y（底=0、顶=TimelineEndMs）。</summary>
        float ProgressY(double timeMs)
        {
            double end = TimelineEndMs;
            if (end <= 0) end = Math.Max(1, _chart == null ? 1 : _chart.LastTime);
            if (timeMs <= 0) return _progress.Bottom - 1;
            if (timeMs >= end) return _progress.Top;
            double f = _distanceMap == null ? timeMs / end : _distanceZero.DeltaAt(timeMs) / _distanceZero.DeltaAt(end);
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            return _progress.Bottom - 1 - (float)Math.Round(f * Math.Max(0, _progress.Height - 1));
        }

        /// <summary>T122：进度区视口框——当前 note 预览可见时间窗口映射到进度区（底0/顶TimelineEnd）。</summary>
        Rectangle CalcProgressViewportRect()
        {
            if (!_has || !OverviewDrawing || _progress.Width < 2 || _progress.Height < 2 ||
                _stage.Height < 8) return Rectangle.Empty;
            int end = TimelineEndMs;
            if (end <= 0) return Rectangle.Empty;
            double tA = TimeAtY(_stage.Bottom);
            double tB = TimeAtY(_stage.Top);
            double tStart = Math.Min(tA, tB);
            double tEnd = Math.Max(tA, tB);
            if (tStart < 0) tStart = 0;
            if (tEnd > end) tEnd = end;
            if (tEnd < tStart) tEnd = tStart;
            float yBottom = ProgressY(tStart);
            float yTop = ProgressY(tEnd);
            int top = (int)Math.Round(Math.Min(yTop, yBottom));
            int bottom = (int)Math.Round(Math.Max(yTop, yBottom));
            if (top < _progress.Top) top = _progress.Top;
            if (top > _progress.Bottom - 1) top = _progress.Bottom - 1;
            if (bottom < _progress.Top) bottom = _progress.Top;
            if (bottom > _progress.Bottom - 1) bottom = _progress.Bottom - 1;
            if (bottom < top) bottom = top;
            int h = Math.Max(1, bottom - top);
            return new Rectangle(_progress.Left, top, _progress.Width, h);
        }

        void EnsureProgressViewportResources()
        {
            if (_progressViewportFill == null)
                _progressViewportFill = new SolidBrush(CProgressViewportFill);
            if (_penProgressViewport == null)
                _penProgressViewport = new Pen(CLineMeasure, GridLineWidth(true));
        }

        /// <summary>T122：视口框白色25%填充——在红/绿线之前画，保证红绿线仍可见。</summary>
        void DrawProgressViewportFill(Graphics g)
        {
            Rectangle r = CalcProgressViewportRect();
            if (r.Width < 2 || r.Height < 1) return;
            EnsureProgressViewportResources();
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(_progress);
                g.FillRectangle(_progressViewportFill, r);
            }
            finally { g.Restore(st); }
        }

        /// <summary>T122：视口框灰色边（粗细同小节线）——在红/绿线之后画，仅描边不遮挡内容。</summary>
        void DrawProgressViewportBorder(Graphics g)
        {
            Rectangle r = CalcProgressViewportRect();
            if (r.Width < 2 || r.Height < 1) return;
            EnsureProgressViewportResources();
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(_progress);
                g.DrawRectangle(_penProgressViewport, r.Left, r.Top,
                                Math.Max(1, r.Width - 1), Math.Max(1, r.Height - 1));
            }
            finally { g.Restore(st); }
        }

        /// <summary>T122：拖动视口框——按进度区像素→时间比例调整判定线/视口（等价滚动，保持播放语义）。</summary>
        void ApplyProgressDragDelta(int dy)
        {
            if (!_has || _progress.Height < 2 || dy == 0) return;
            int end = TimelineEndMs;
            if (end <= 0) return;
            double fraction = -(double)dy / Math.Max(1, _progress.Height - 1);
            double target = _distanceMap == null
                ? _judgeTime + -(double)dy * end / Math.Max(1, _progress.Height - 1)
                : DistanceOrigin().TimeAtDelta(fraction * _distanceZero.DeltaAt(end));
            SeekJudgeTime(target, true);
        }

        /// <summary>T26/T101：note 高度（实际像素；T101 固定=当前4K note高×1.2，所有K一致；判定线=它的1/4）。</summary>
        internal float NoteHeightPx()
        {
            if (_noteHeightPx > 0) return _noteHeightPx;
            int keys = Math.Max(1, _keys);
            float laneW = _stage.Width / (float)keys;
            float noteH = laneW * 0.16f;
            if (noteH < PreviewLayoutPixel(7f)) noteH = PreviewLayoutPixel(7f);
            if (noteH > PreviewLayoutPixel(18f)) noteH = PreviewLayoutPixel(18f);
            return noteH;
        }

        /// <summary>T26：判定线绘制宽度（实际像素；note 高度 / 4，至少 1px）。</summary>
        internal float JudgeLineWidth { get { return Math.Max(PreviewLayoutPixel(1f), NoteHeightPx() * 0.25f); } }

        /// <summary>T32：非小节节拍细分线的实际绘制宽度（note 加高/判定线加粗都以它为基准）。</summary>
        internal float SubdivisionLineWidthPx { get { return PreviewLayoutPixel(1f); } }

        /// <summary>T32：note 绘制高度 = 原 note 高度 + 2×细分线宽。</summary>
        internal float NoteDrawHeight { get { return NoteHeightPx() + 2f * SubdivisionLineWidthPx; } }

        /// <summary>T32：note 底边 y（底边贴细分线顶边、不重合；时间越晚 y 越小）。</summary>
        internal float NoteBottomY(double time) { return YOf(time) - SubdivisionLineWidthPx * 0.5f; }

        /// <summary>T32：note 顶边 y。</summary>
        internal float NoteTopY(double time) { return NoteBottomY(time) - NoteDrawHeight; }

        /// <summary>T32：判定线顶边 y（顶边贴细分线底边、不重合；线在时间位置下方）。</summary>
        internal float JudgeLineTop { get { return _judgeY + SubdivisionLineWidthPx * 0.5f; } }

        /// <summary>T32：判定线绘制粗细 = 原判定线宽 + 1×细分线宽。</summary>
        internal float JudgeLineThickness { get { return JudgeLineWidth + SubdivisionLineWidthPx; } }

        /// <summary>T38：面尾（LN 尾）等腰三角形顶点：底边在 tailBottom、宽 noteW、高 noteH（尖朝更晚时间）。</summary>
        internal static PointF[] LnTailTriangle(float x, float tailBottom, float noteW, float noteH)
        {
            return new PointF[]
            {
                new PointF(x, tailBottom),
                new PointF(x + noteW, tailBottom),
                new PointF(x + noteW * 0.5f, tailBottom - noteH)
            };
        }

        /// <summary>T26：判定线颜色（黄绿，取色自用户参考图）。</summary>
        internal static Color JudgeLineColor { get { return CJudge; } }

        void DrawNotes(Graphics g)
        {
            if (_chart == null) return;
            List<OsuHitObject> notes = _chart.HitObjects;
            int keys = Math.Max(1, _keys);
            float laneW = _stage.Width / (float)keys;
            float noteW = laneW;      // T97：取消轨道间隔，note 填满单轨宽
            float noteH = NoteDrawHeight;     // T32：高度 +2×细分线宽
            float holdShortening = HoldShorteningPixels(noteH);
            float subW = SubdivisionLineWidthPx;
            float inset = 0f;         // T97：无轨道间隔

            double tTop = TimeAtY(_stage.Top);
            double tBot = TimeAtY(_stage.Bottom);
            double fromMs = Math.Min(tTop, tBot);
            double toMs = Math.Max(tTop, tBot);

            // 二分出第一个可能可见的 note（LN 体可能从视口一端伸进来）
            int lo = 0, hi = notes.Count - 1, start = notes.Count;
            double need = fromMs - _maxHold - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (notes[mid].Time < need) lo = mid + 1;
                else { start = mid; hi = mid - 1; }
            }
            if (start < 0) start = 0;

            // T63：note 和面头是面身/面尾的母层——母层可见性关闭时，无论面身/面尾各自开关如何
            // 一律不渲染（含被视口裁剪的 LN 体/尾），且不改写它们保存的开关/透明度值。
            // 仅以可见性开关为联动条件；笔记层自身 opacity=0 不影响面身/面尾（各自设置独立生效）。
            bool notesMaster = _notesHeadsVisible;
            bool drawNotes = _notesHeadsVisible && _notesHeadsOpacity > 0;
            bool drawBodies = notesMaster && _holdBodiesVisible && _holdBodiesOpacity > 0;
            bool drawTails = notesMaster && _holdTailsVisible && _holdTailsOpacity > 0;
            if (!drawNotes && !drawBodies && !drawTails) return;

            // T67：复用缓存画刷（由 DrawStageDynamic 在调用前 EnsureLayerBrushes）
            SolidBrush noteBrush = _noteBrush;
            SolidBrush bodyBrush = _bodyBrush;
            SolidBrush tailBrush = _tailBrush;
            for (int i = start; i < notes.Count; i++)
            {
                OsuHitObject n = notes[i];
                if (n.Time > toMs) break;
                float x = _stage.Left + n.Column * laneW + inset;
                float y = YOf(n.Time);
                if (n.EndTime > n.Time)
                {
                    float y2 = YOf(n.EndTime);
                    // T32：头/尾都按底边对齐（底边贴细分线顶边、不重合）
                    float headBottom = y - subW * 0.5f;
                    float tailBottom = y2 - subW * 0.5f;
                    float top = Math.Min(headBottom, tailBottom);
                    float bot = Math.Max(headBottom, tailBottom);
                    if (bot < _stage.Top - 2 || top > _stage.Bottom + 2) continue;
                    bool drawHold = ShortenVisualHold(headBottom, holdShortening, ref tailBottom);
                    if (drawBodies && drawHold) g.FillRectangle(bodyBrush, x, Math.Min(headBottom, tailBottom),
                        noteW, Math.Max(1f, Math.Abs(headBottom - tailBottom)));
                    if (drawNotes) DrawNoteHead(g, NoteEndpointBrush(n.Time, noteBrush, false), x, headBottom, noteW, noteH);
                    if (drawTails && drawHold) g.FillPolygon(NoteEndpointBrush(n.EndTime, tailBrush, true), LnTailTriangle(x, tailBottom, noteW, noteH));
                }
                else
                {
                    if (!drawNotes) continue;
                    float bottom = y - subW * 0.5f;
                    float top = bottom - noteH;
                    if (bottom < _stage.Top - noteH || top > _stage.Bottom + noteH) continue;
                    DrawNoteHead(g, NoteEndpointBrush(n.Time, noteBrush, false), x, bottom, noteW, noteH);
                }
            }
        }

        /// <summary>
        /// 底部时间轴（T16）：取消刻度；左侧当前时间（1ms）、右侧播放/暂停键、其右倍速拖动条。
        /// </summary>
        void DrawAxis(Graphics g)
        {
            DrawAxisStatic(g);
            DrawAxisDynamic(g);
        }

        /// <summary>T67：Axis 静态部分（背景/时间轴底轨/降级提示/播放键/倍速条）——缓存层。</summary>
        void DrawAxisStatic(Graphics g)
        {
            DrawPlaybackAxisStatic(g);
        }

        /// <summary>T67：Axis 动态部分（当前时间文本 + 时间轴填充/播放头）——每帧重画。</summary>
        void DrawAxisDynamic(Graphics g)
        {
            DrawPlaybackAxisDynamic(g);
        }

        Brush AxisBgBrush() { if (_axisBgBrush == null) _axisBgBrush = new SolidBrush(CAxisBg); return _axisBgBrush; }

        void DrawControls(Graphics g)
        {
            if (_toolbar.Width < 8) return;

            // T58：右上角横向控件：缩放（− / +）+ 细分横向滑条
            using (SolidBrush b = new SolidBrush(Color.FromArgb(30, 36, 44)))
                FillRound(g, b, _toolbar, PreviewLayoutPixel(5));

            DrawDistanceSwitch(g);
            if (_zoomLabelRect.Width > 0)
                DrawPreviewText(g, L.T("缩放", "Zoom"), _zoomLabelRect, CAxisText, false, StringAlignment.Center);
            DrawButton(g, _btnZoomOut, "-", _hot == HotZoomOut, _has);
            DrawButton(g, _btnZoomIn, "+", _hot == HotZoomIn, _has);
            if (_divLabelRect.Width > 0)
                DrawPreviewText(g, L.T("细分", "Snap"), _divLabelRect, CAxisText, false, StringAlignment.Center);

            Rectangle tr = _sliderTrack;
            if (tr.Width > 0 && tr.Height > 0)
            {
                using (SolidBrush b = new SolidBrush(CSliderTrack))
                    FillRound(g, b, new Rectangle(tr.Left, tr.Top, tr.Width, tr.Height), tr.Height / 2);

                _sliderKnob.X = SliderKnobX() - _sliderKnob.Width / 2;
                int fillW = Math.Max(0, _sliderKnob.Left + _sliderKnob.Width / 2 - tr.Left);
                if (fillW > 0)
                {
                    Rectangle fr = new Rectangle(tr.Left, tr.Top, Math.Min(fillW, tr.Width), tr.Height);
                    using (SolidBrush b = new SolidBrush(CSliderFill))
                        FillRound(g, b, fr, tr.Height / 2);
                }

                using (SolidBrush b = new SolidBrush(Color.FromArgb(74, 84, 99)))
                {
                    int[] steps = EffectiveDivisors;
                    int padK = Ui.S(6);
                    int left = tr.Left + padK;
                    int right = tr.Right - padK;
                    for (int i = 0; i < steps.Length; i++)
                    {
                        int x = left + (int)Math.Round(i / (double)(steps.Length - 1) * (right - left));
                        g.FillEllipse(b, x - Ui.Sf(1.2f), tr.Top + tr.Height / 2 - Ui.Sf(1.2f),
                                      Ui.Sf(2.4f), Ui.Sf(2.4f));
                    }
                }

                using (SolidBrush b = new SolidBrush((_hot == HotSlider || _dragSlider) ? Color.White : CSliderKnob))
                using (Pen p = new Pen(Color.FromArgb(110, 120, 134)))
                    FillRoundWithEdge(g, b, p, _sliderKnob, Ui.S(4));

                if (_divValueRect.Width > 0)
                {
                    string div = DivisorLabelText;
                    DrawPreviewText(g, div, _divValueRect, Color.FromArgb(178, 188, 202), true, StringAlignment.Center);
                }
            }
        }

        /// <summary>
        /// T21 时间轴主体：整谱概览条（首 note 时间 → 末 note 时间）+ 播放头，**不画刻度**。
        /// 播放头位置随时间轴播放位置/判定线时间同步。
        /// </summary>
        void DrawTimeline(Graphics g)
        {
            DrawTimelineBase(g);
            DrawTimelineDynamic(g);
        }

        /// <summary>T67：时间轴底轨（静态）——缓存层。</summary>
        void DrawTimelineBase(Graphics g)
        {
            DrawPlaybackTimelineBase(g);
        }

        /// <summary>T67：时间轴填充 + 播放头（动态）——每帧重画。</summary>
        void DrawTimelineDynamic(Graphics g)
        {
            DrawPlaybackTimelineDynamic(g);
        }

        /// <summary>T32/T38：时间 → 整谱概览条横坐标（左端=音频原点 0:00.000；右端=时间轴末尾）。</summary>
        int TimelineXOf(double ms)
        {
            if (_timeline.Width <= 0) return _timeline.Left;
            if (!_has) return _timeline.Left;
            double end = TimelineEndMs;
            if (end <= 0) return _timeline.Left;
            double f = ms / end;
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            return _timeline.Left + (int)Math.Round(f * _timeline.Width);
        }

        /// <summary>T32/T38：整谱概览条横坐标 → 时间（左端=0:00.000，右端=时间轴末尾）。</summary>
        double TimeOfTimelineX(int x)
        {
            if (!_has || _timeline.Width <= 0) return _judgeTime;
            double f = (x - _timeline.Left) / (double)_timeline.Width;
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            return f * TimelineEndMs;
        }

        void DrawButton(Graphics g, Rectangle r, string text, bool hot, bool enabled)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (SolidBrush b = new SolidBrush(!enabled ? CBg : (hot ? CBtnHot : CBtnBg)))
                FillRound(g, b, r, PreviewLayoutPixel(5));
            using (Pen p = new Pen(!enabled ? Color.FromArgb(40, 46, 56)
                                            : (hot ? Color.FromArgb(92, 104, 122) : CBtnEdge)))
                DrawRound(g, p, r, PreviewLayoutPixel(5));
            DrawPreviewText(g, text, r, !enabled ? CDisabled : (hot ? Color.White : CBtnText), false, StringAlignment.Center);
        }

        static void FillRound(Graphics g, Brush b, Rectangle r, int radius)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = RoundPath(r, radius)) g.FillPath(b, p);
        }

        static void FillRoundWithEdge(Graphics g, Brush b, Pen p, Rectangle r, int radius)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath path = RoundPath(r, radius))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
        }

        static void DrawRound(Graphics g, Pen p, Rectangle r, int radius)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath path = RoundPath(r, radius)) g.DrawPath(p, path);
        }

        static GraphicsPath RoundPath(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ==================================================================
        // 时间文本
        // ==================================================================

        /// <summary>毫秒 → "mm:ss.mmm"（T26 默认格式，例 01:01.001；精确到 1ms）。</summary>
        internal static string TimeLabel(int ms)
        {
            if (ms < 0) ms = 0;
            int m = ms / 60000;
            int s = (ms / 1000) % 60;
            int f = ms % 1000;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:000}", m, s, f);
        }

        // ==================================================================
        // 鼠标 / 滚轮交互
        // ==================================================================

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            // 滚轮通常跟随预览焦点，鼠标经过时仍让正在编辑的量程保留键盘焦点。
            if (_has && (_averageSpeedEditor == null || !_averageSpeedEditor.ContainsFocus)) Focus();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            UpdatePreviewControlsHover(new Point(-1, -1));
            _patternPointerInside = false;
            _hot = HotNone;
            Cursor = _dragProgress ? Cursors.SizeNS : Cursors.Default;
            if (_patternPainter != null) { try { _patternPainter.ClearPatternHover(); } catch { } }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (LayoutPointerMove(e)) return;
            if (_svRangeDrag != null) { UpdateSvRangeDrag(e.Location, NoteExactModifier); return; }
            if (MoveNotePointer(e.Location, NoteExactModifier)) return;
            if (MoveLeftTrackScrollbar(e.X)) return;
            UpdatePreviewControlsHover(e.Location);
            if (!_patternCapture && !_noteCapture && !_dragProgress && !_dragSlider && !_dragSpeed && !_dragTimeline &&
                UpdateSvRangeHover(e.Location)) return;
            if (TryPatternMove(e)) return;
            if (_dragSlider)
            {
                SetDivisorFromX(e.X);
                return;
            }
            if (_dragSpeed)
            {
                SetSpeedFromX(e.X);
                return;
            }
            if (_dragTimeline)
            {
                SetTimeFromTimelineX(e.X);   // T21：拖动概览条实时改判定线（松手后恢复播放）
                return;
            }
            if (_dragProgress)
            {
                int dy = e.Y - _lastProgressDragY;
                _lastProgressDragY = e.Y;
                ApplyProgressDragDelta(dy);   // T122：拖动进度视口框 = 等价滚动（保持播放）
                Cursor = Cursors.SizeNS;
                return;
            }

            int hot = HitTest(e.Location);
            if (hot != _hot)
            {
                _hot = hot;
                Invalidate();
            }
            Cursor = hot == HotNone && _previewControlsHint.Length == 0 ? Cursors.Default : (hot == HotProgress ? Cursors.SizeNS : Cursors.Hand);
            if (hot == HotNone && _noteTool == SvMappingTool.Note && NoteInputAvailable() && NoteEditArea().Contains(e.Location))
                Cursor = Cursors.Cross;
        }

        int HitTest(Point p)
        {
            if (_has && _timeModeRect.Contains(p)) return HotTimeMode;
            if (_has && _distanceModeRect.Contains(p)) return HotDistanceMode;
            if (!_has) return HotNone;
            if (_btnZoomIn.Contains(p)) return HotZoomIn;
            if (_btnZoomOut.Contains(p)) return HotZoomOut;
            Rectangle sliderHit = _sliderTrack;
            sliderHit.Inflate(PreviewLayoutPixel(8), PreviewLayoutPixel(12));
            if (sliderHit.Contains(p)) return HotSlider;
            if (_playBtn.Contains(p)) return HotPlay;
            if (_has && _timeText.Contains(p)) return HotTime;
            if (_has && _timelineHit.Contains(p)) return HotTimeline;
            Rectangle progressHit = CalcProgressViewportRect();
            if (progressHit.Width > 0 && progressHit.Height > 0)
            {
                progressHit.Inflate(0, PreviewLayoutPixel(3));
                if (progressHit.Contains(p)) return HotProgress;
            }
            Rectangle speedHit = _speedTrack;
            speedHit.Inflate(PreviewLayoutPixel(8), PreviewLayoutPixel(8));
            if (speedHit.Contains(p)) return HotSpeed;
            return HotNone;
        }

        void SetDivisorFromX(int x)
        {
            int v = SliderLevelAtX(x);
            if (v == _divisor) return;
            _divisor = v;
            Invalidate();
            FireViewChanged();
        }

        void SetSpeedFromX(int x)
        {
            int step = SpeedStepAt(x);
            if (step == _speedStep) return;
            _speedStep = step;
            ApplyPlaybackSpeedChange();     // T25：拖动倍速条时播放中即时生效
        }

        // ---- G1sync：pattern 输入分发（无生产 pattern 区时 PatternRect 为空）----
        bool IsPatternPoint(Point p)
        {
            return RightSvDrawing && !_patternRect.IsEmpty && _patternRect.Contains(p);
        }

        void ClearPatternTransient()
        {
            if (_patternPainter != null)
            {
                try { _patternPainter.OnPatternTransientLost(); } catch { }
            }
            ReleasePatternCapture();
            _patternFocus = false;
            if (_patternViewState != null) _patternViewState.ClearInteractionTransient();
            if (_patternPainter != null)
            {
                try { _patternPainter.SetPatternFocus(false); } catch { }
            }
        }

        internal bool ReleasePatternCapture()
        {
            bool captured = _patternCapture;
            _patternCapture = false;
            if (captured && Capture)
            {
                _releasingPatternCapture = true;
                try { Capture = false; } finally { _releasingPatternCapture = false; }
            }
            return captured;
        }

        PreviewPatternPointerEvent MakePatternPointerEvent(PreviewPatternPointerKind kind, MouseEventArgs e)
        {
            PreviewPatternPointerEvent p = new PreviewPatternPointerEvent();
            p.Kind = kind;
            p.Location = e.Location;
            p.Buttons = e.Button;
            p.WheelDelta = e.Delta;
            p.Clicks = e.Clicks;
            p.Shift = (Control.ModifierKeys & System.Windows.Forms.Keys.Shift) == System.Windows.Forms.Keys.Shift;
            p.Control = (Control.ModifierKeys & System.Windows.Forms.Keys.Control) != 0;
            p.PatternHit = IsPatternPoint(e.Location);
            return p;
        }

        bool TryPatternDown(MouseEventArgs e)
        {
            if (_patternPainter == null || !IsPatternPoint(e.Location)) return false;
            Focus();
            _patternFocus = true;
            try { _patternPainter.SetPatternFocus(true); } catch { }
            PreviewPatternPointerEvent p = MakePatternPointerEvent(PreviewPatternPointerKind.Down, e);
            bool handled = false;
            try { handled = _patternPainter.TryHandlePointer(p); } catch { handled = false; }
            if (handled) { EndNotePointer(true); ClearNoteSelection(); }
            if (handled && e.Button != MouseButtons.Right) { _patternCapture = true; Capture = true; }
            return handled;
        }

        bool TryPatternMove(MouseEventArgs e)
        {
            if (_patternPainter == null || !RightSvDrawing) return false;
            bool inside = IsPatternPoint(e.Location);
            if (!inside && _patternPointerInside)
            {
                try { _patternPainter.ClearPatternHover(); } catch { }
            }
            _patternPointerInside = inside;
            if (!_patternCapture && !inside) return false;
            PreviewPatternPointerEvent p = MakePatternPointerEvent(PreviewPatternPointerKind.Move, e);
            bool handled = false;
            try { handled = _patternPainter.TryHandlePointer(p); } catch { handled = false; }
            return handled || _patternCapture;
        }

        bool TryPatternUp(MouseEventArgs e)
        {
            if (_patternPainter == null || !RightSvDrawing) return false;
            if (!_patternCapture && !IsPatternPoint(e.Location)) return false;
            bool wasFocus = _patternFocus;
            bool upInside = IsPatternPoint(e.Location);
            PreviewPatternPointerEvent p = MakePatternPointerEvent(PreviewPatternPointerKind.Up, e);
            bool handled = false;
            try { handled = _patternPainter.TryHandlePointer(p); } catch { handled = false; }
            bool wasCapture = ReleasePatternCapture();
            if (wasCapture && wasFocus && upInside)
            {
                _patternFocus = true;
                try { _patternPainter.SetPatternFocus(true); } catch { }
            }
            if (p.AfterCaptureReleased != null) p.AfterCaptureReleased();
            return handled || wasCapture;
        }

        bool TryPatternWheel(MouseEventArgs e, out bool ordinaryTimeWheel)
        {
            ordinaryTimeWheel = false;
            if (_patternPainter == null) return false;
            bool inside = IsPatternPoint(e.Location);
            if (!inside && !_patternCapture) return false;
            PreviewPatternPointerEvent p = MakePatternPointerEvent(PreviewPatternPointerKind.Wheel, e);
            try
            {
                bool handled = _patternPainter.TryHandlePointer(p);
                ordinaryTimeWheel = p.UseTimeWheel;
                return !ordinaryTimeWheel && (handled || (inside && p.Shift));
            }
            catch { return inside && p.Shift; }
        }

        void FirePatternPointerCaptureChanged()
        {
            if (_patternPainter == null) return;
            PreviewPatternPointerEvent p = new PreviewPatternPointerEvent();
            p.Kind = PreviewPatternPointerKind.CaptureChanged;
            p.Location = Point.Empty;
            p.PatternHit = false;
            try { _patternPainter.TryHandlePointer(p); } catch { }
            try { _patternPainter.OnPatternTransientLost(); } catch { }
            _patternCapture = false;
            _patternFocus = false;
            if (_patternViewState != null) _patternViewState.ClearInteractionTransient();
            try { _patternPainter.SetPatternFocus(false); } catch { }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (LayoutPointerDown(e)) return;
            if (HandleAverageSpeedMouseDown(e)) return;
            if (HandleLeftTrackMouseDown(e) || HandleBookmarkMouseDown(e)) return;
            if (!_patternCapture && !_noteCapture && TrySvRangeDown(e, NoteExactModifier)) return;
            if (!_patternCapture && TryNotePointerDown(e.Location, e.Button, Control.ModifierKeys))
            {
                Focus();
                if (_noteCapture) Capture = true;
                return;
            }
            if (TryPatternDown(e)) return;
            Focus();
            switch (HitTest(e.Location))
            {
                case HotTimeMode: if (e.Button == MouseButtons.Left) SelectDistanceMode(false); return;
                case HotDistanceMode: if (e.Button == MouseButtons.Left) SelectDistanceMode(true); return;
                case HotZoomIn: ZoomIn(); return;
                case HotZoomOut: ZoomOut(); return;
                case HotSlider:
                    _dragSlider = true;
                    Capture = true;
                    SetDivisorFromX(e.X);
                    Invalidate();
                    return;
                case HotPlay:
                    TogglePlay();
                    return;
                case HotTime:
                    ToggleTimeDisplay();
                    return;
                case HotTimeline:
                    Capture = true;
                    TimelineDragBegin(e.X);
                    return;
                case HotProgress:
                    _dragProgress = true;
                    _lastProgressDragY = e.Y;
                    Capture = true;
                    Cursor = Cursors.SizeNS;
                    Invalidate();
                    return;
                case HotSpeed:
                    _dragSpeed = true;
                    Capture = true;
                    SetSpeedFromX(e.X);
                    Invalidate();
                    return;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (LayoutPointerUp(e)) return;
            if (FinishSvRangeDrag(e, NoteExactModifier)) return;
            if (FinishNotePointer(e.Location, e.Button, NoteExactModifier)) return;
            if (_leftRangeDrag >= 0)
            {
                MoveLeftTrackScrollbar(e.X);
                _leftRangeDrag = -1;
                Capture = false;
                return;
            }
            if (TryPatternUp(e)) return;
            if (_dragSlider || _dragSpeed)
            {
                _dragSlider = false;
                _dragSpeed = false;
                Capture = false;
                Invalidate();
            }
            if (_dragTimeline)
            {
                TimelineDragEnd(e.X);   // 先结束拖动（内部决定是否恢复播放），再放捕获
                Capture = false;
            }
            if (_dragProgress)
            {
                ProgressDragEnd(e.Y);   // T122：应用最后位移并清理；保持播放状态
                Capture = false;
                Cursor = Cursors.Default;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_layoutAdjustmentActive)
            {
                if (_layoutDragging) return;
                var layoutPainter = _patternPainter as MainFormPatternPainter;
                if ((ModifierKeys & System.Windows.Forms.Keys.Shift) != 0 && layoutPainter != null) layoutPainter.ScrollLayoutTracks(e.Delta);
                else ApplyWheel(e.Delta, false);
                return;
            }
            if (_svRangeDrag != null)
            {
                double oldTime = _judgeTime;
                ApplyWheel(e.Delta, false);
                UpdateSvRangeDrag(e.Location, NoteExactModifier, oldTime != _judgeTime);
                return;
            }
            if (_noteCapture)
            {
                double oldTime = _judgeTime;
                ApplyWheel(e.Delta, false);
                _noteMoved |= Math.Abs(_judgeTime - oldTime) > 1e-9;
                MoveNotePointer(e.Location, NoteExactModifier);
                return;
            }
            if (!_patternCapture && HandleLeftTrackWheel(e.Location, e.Delta)) return;
            if (FilterToolActive && OutputRangeBody().Contains(e.Location)) { ApplyWheel(e.Delta, false); return; }
            bool ordinaryTimeWheel;
            if (TryPatternWheel(e, out ordinaryTimeWheel)) return;
            // T21：滚轮吸附节拍细分线；Shift 一格 = 四格（不再“播放中忽略滚轮”）
            bool shift = (Control.ModifierKeys & System.Windows.Forms.Keys.Shift) ==
                         System.Windows.Forms.Keys.Shift;
            ApplyWheel(e.Delta, shift && !ordinaryTimeWheel);
            if (ordinaryTimeWheel)
            {
                var painter = _patternPainter as MainFormPatternPainter;
                if (painter != null) painter.UpdateMappingTimeAfterWheel(e.Location, shift);
            }
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            CancelLayoutAdjustmentGesture();
            CancelSvRangeDrag();
            EndNotePointer(true);
            ClearPatternTransient();   // transient only; no OnPatternDetached / no binding clear
        }

        protected override bool IsInputKey(Keys keyData)
        {
            System.Windows.Forms.Keys k = keyData & System.Windows.Forms.Keys.KeyCode;
            if (_noteFocus && (k == System.Windows.Forms.Keys.Escape || k == System.Windows.Forms.Keys.Delete)) return true;
            if (_patternPainter == null || !_patternFocus) return base.IsInputKey(keyData);
            if (k == System.Windows.Forms.Keys.Left || k == System.Windows.Forms.Keys.Right ||
                k == System.Windows.Forms.Keys.PageUp || k == System.Windows.Forms.Keys.PageDown ||
                k == System.Windows.Forms.Keys.Escape || k == System.Windows.Forms.Keys.Delete)
                return true;
            return base.IsInputKey(keyData);   // Tab/ShiftTab 绝不当输入键
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == System.Windows.Forms.Keys.ShiftKey && _svRangeDrag != null) UpdateSvRangeDrag(_svRangeDrag.Pointer, false);
            if (e.KeyCode == System.Windows.Forms.Keys.ShiftKey && _noteCapture) MoveNotePointer(_notePointer, false);
            if (e.KeyCode == System.Windows.Forms.Keys.ShiftKey && _patternCapture)
            {
                var painter = _patternPainter as MainFormPatternPainter;
                if (painter != null) painter.UpdateMappingTimeModifier(false);
            }
            base.OnKeyUp(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (HandleLayoutAdjustmentKey(e.KeyData)) { e.Handled = true; e.SuppressKeyPress = true; return; }
            if (HandleSvRangeKey(e.KeyData)) { e.Handled = true; e.SuppressKeyPress = true; return; }
            if (e.KeyCode == System.Windows.Forms.Keys.ShiftKey && _svRangeDrag != null) UpdateSvRangeDrag(_svRangeDrag.Pointer, true);
            if (HandleNoteKey(e)) { e.Handled = true; e.SuppressKeyPress = true; return; }
            if (e.KeyCode == System.Windows.Forms.Keys.ShiftKey && _noteCapture) MoveNotePointer(_notePointer, true);
            if (e.KeyCode == System.Windows.Forms.Keys.ShiftKey && _patternCapture)
            {
                var painter = _patternPainter as MainFormPatternPainter;
                if (painter != null) painter.UpdateMappingTimeModifier(true);
            }
            if (_patternPainter != null && RightSvDrawing && _patternFocus)
            {
                if (e.KeyCode == System.Windows.Forms.Keys.Left || e.KeyCode == System.Windows.Forms.Keys.Right ||
                    e.KeyCode == System.Windows.Forms.Keys.PageUp || e.KeyCode == System.Windows.Forms.Keys.PageDown ||
                    e.KeyCode == System.Windows.Forms.Keys.Escape || e.KeyCode == System.Windows.Forms.Keys.Delete)
                {
                    PreviewPatternKeyEvent p = new PreviewPatternKeyEvent();
                    p.Key = e.KeyCode;
                    p.Shift = e.Shift;
                    p.Control = e.Control;
                    p.PatternFocused = true;
                    bool handled = false;
                    try { handled = _patternPainter.TryHandleKey(p); } catch { handled = false; }
                    if (handled) { e.Handled = true; e.SuppressKeyPress = true; }
                    return;
                }
            }
            base.OnKeyDown(e);   // Tab/ShiftTab 不吞，交标准焦点遍历
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (HandleLayoutAdjustmentKey(keyData)) return true;
            System.Windows.Forms.Keys k = keyData & System.Windows.Forms.Keys.KeyCode;
            if (_noteFocus && k == System.Windows.Forms.Keys.Tab) EndNotePointer(true);
            if (_patternPainter != null && _patternFocus && k == System.Windows.Forms.Keys.Tab)
                ClearPatternTransient();   // 焦点离开 pattern 的 transient；不消费 Tab
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            HookPatternForm();
        }

        void HookPatternForm()
        {
            Form f = FindForm();
            if (object.ReferenceEquals(f, _patternForm)) return;
            if (_patternForm != null) { try { _patternForm.Deactivate -= OnPatternFormDeactivate; } catch { } }
            _patternForm = f;
            if (_patternForm != null) { try { _patternForm.Deactivate += OnPatternFormDeactivate; } catch { } }
        }

        void OnPatternFormDeactivate(object sender, EventArgs e)
        {
            CancelLayoutAdjustmentGesture();
            CancelSvRangeDrag();
            EndNotePointer(true);
            ClearPatternTransient();   // window deactivate is transient; no permanent detach
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            CancelLayoutAdjustmentGesture();
            RecalcLayout();
            PositionAverageSpeedEditor();
            Invalidate();
        }
    }

    /// <summary>
    /// T33：谱面级预览状态（播放位置/倍速/节拍细分/缩放）；与 C 的 BeatmapDoc 字段
    /// （PositionMs/PlaybackSpeed/BeatDivisor/ZoomSpanMs）及 .svproj 键一一对应，供 A 双向拷贝。
    /// </summary>
    public sealed class BeatmapPreviewState
    {
        /// <summary>当前播放位置 ms（默认 0 = 0:00.000；≥0）。</summary>
        public int PositionMs;
        /// <summary>播放倍速（默认 1.0；0.2–1.0，0.1 步进）。</summary>
        public double PlaybackSpeed;
        /// <summary>节拍细分原始值 0..16（0 为小节，默认 4 = 1/4；未开特殊细分时由控件向下取标准集合）。</summary>
        public int BeatDivisor;
        /// <summary>缩放显示区间 ms（默认 BeatmapZoom.DefaultSpanMs=2000）。</summary>
        public double ZoomSpanMs;
        public bool DistanceMode;

        public BeatmapPreviewState()
        {
            PositionMs = 0;
            PlaybackSpeed = 1.0;
            BeatDivisor = BeatmapPreview.DefaultDivisor;
            ZoomSpanMs = 2000;
        }
    }
}

