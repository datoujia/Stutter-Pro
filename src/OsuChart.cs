using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StutterPro
{
    // ======================================================================
    // 谱面（.osu）纯数据层：解析 + 查询 + 节拍网格。
    //
    // 归属：C / data-architect（数据层 owner）。**纯数据，不依赖任何 UI 控件**；
    // 谱面编辑器（B）与将来的映射管理器都从这里取数据，不要各自再写一份解析。
    //
    // 与既有 OsuFile.ReadNotes 的分工（暂时并存，互不改动）：
    //   · OsuFile.ReadNotes  —— 旧入口，只取 note 时间/列，供“导入 note 串”对话框用；
    //   · OsuChart           —— 本文件，整谱数据（TimingPoints / 红线绿线 / LN / 拍线）。
    // 以后若把 OsuFile 改成委托本类，属另一轮结构整理（本文件先不改它）。
    //
    // 解析口径：
    //   · 段名不区分大小写；key:value 按第一个 ':' 切；
    //   · 缺字段/格式坏的一律取默认值并跳过，不抛异常（只有读文件失败会抛）；
    //   · mania 列号 = floor(x × Keys / 512)，夹到 0..Keys-1；
    //   · LN = type 位掩码 128，结束时间取第 6 字段 "endTime:hitSample" 冒号前段；
    //   · spinner(8) / slider(2) 等非 mania note 直接跳过，不参与渲染数据。
    //
    // 时间口径（T46，对齐 osu 官方编辑器）：
    //   · timing point 的 offset/BeatLength 全程用 double 保真（`OsuTimingPoint.TimeExact`）；
    //   · 所有“最终时间结果”向下截断取整（floor），**不四舍五入**（`Time` / `BeatLineTimes`）；
    //   · 内部计算（拍线相位、BPM）用完整 double，只有最终输出才 floor。
    // ======================================================================

    /// <summary>整张 .osu 谱面的纯数据快照（只读语义：解析完成后调用方不要改列表内容）。</summary>
    sealed class OsuChart
    {
        public string Path = "";
        internal string SourceText { get; private set; }
        /// <summary>文件头 "osu file format v14" 里的版本号；读不到为 0。</summary>
        public int FormatVersion;

        // ---- [General] ----
        public int Mode;                 // 3 = mania
        public double AudioLeadIn;
        public int PreviewTime = -1;
        /// <summary>
        /// [General] AudioFilename 原值（通常是相对 .osu 所在目录的文件名，也可能是绝对路径）；
        /// 缺失为空串。播放器取实际文件请用 <see cref="AudioPath"/>。
        /// </summary>
        public string AudioFilename = "";
        public string BackgroundFileName = "";

        internal string BackgroundPath
        {
            get
            {
                if (string.IsNullOrEmpty(BackgroundFileName)) return "";
                try
                {
                    if (System.IO.Path.IsPathRooted(BackgroundFileName)) return BackgroundFileName;
                    string directory = string.IsNullOrEmpty(Path) ? "" : System.IO.Path.GetDirectoryName(Path);
                    return string.IsNullOrEmpty(directory) ? "" : System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, BackgroundFileName));
                }
                catch (ArgumentException) { return ""; }
                catch (NotSupportedException) { return ""; }
                catch (PathTooLongException) { return ""; }
            }
        }

        // ---- [Metadata] ----
        public string Title = "";
        public string TitleUnicode = "";
        public string Artist = "";
        public string ArtistUnicode = "";
        public string Creator = "";
        public string Version = "";      // 难度名

        // ---- [Difficulty] ----
        public int Keys = 4;             // CircleSize 四舍五入（mania 键数）
        public double HpDrainRate, OverallDifficulty, ApproachRate, SliderMultiplier, SliderTickRate;

        // ---- [Editor] ----
        public int BeatDivisor = 4;      // 上次编辑用的细分（1/1=1、1/4=4 …），给渲染初始值
        public double TimelineZoom = 1;

        /// <summary>全部时间点（红 + 绿），按 Time 升序；同一时间保持文件内顺序。</summary>
        public List<OsuTimingPoint> TimingPoints = new List<OsuTimingPoint>();
        /// <summary>
        /// 全部红线（<see cref="OsuTimingPoint.Uninherited"/> = true）的副本引用，按 Time 升序。
        /// 解析完成后建好；<see cref="UninheritedAt"/>（二分）和 <see cref="BeatLines"/>（分段）都走它，
        /// 避免按 note/区间频繁查询时线性扫全量时间点（映射/播放阶段会高频调用）。
        /// </summary>
        public List<OsuTimingPoint> UninheritedPoints = new List<OsuTimingPoint>();
        /// <summary>全部可渲染 note（包含 LN），按 Time、再按 Column 升序。</summary>
        public List<OsuHitObject> HitObjects = new List<OsuHitObject>();
        internal bool HasHitObjectRows { get; private set; }

        /// <summary>第一个 note 的起点（无 note 返回 0）。</summary>
        public int FirstTime
        {
            get { return HitObjects.Count == 0 ? 0 : HitObjects[0].Time; }
        }

        /// <summary>最后一个 note 结束时间（LN 取尾；无 note 返回 0）。</summary>
        public int LastTime
        {
            get
            {
                int last = 0;
                for (int i = 0; i < HitObjects.Count; i++)
                    if (HitObjects[i].EndTime > last) last = HitObjects[i].EndTime;
                return last;
            }
        }

        /// <summary>谱面数据总时长（LastTime - FirstTime，≥0）。</summary>
        public int Duration
        {
            get { int d = LastTime - FirstTime; return d < 0 ? 0 : d; }
        }

        /// <summary>
        /// 默认基准 BPM（T96）= **红线区间最长的那条红线的 BPM**。
        /// 红线区间 = 该红线 TimeExact → 下一条红线 TimeExact；最后一条红线 → <see cref="LastTime"/>
        /// （int，LN 取尾；无 note=0）。逐条算区间时长取最大；**并列时取最早的红线**
        /// （严格 &gt; 才替换，保留 <see cref="UninheritedPoints"/> 顺序 = Time/文件序稳定排序中的第一条）。
        /// 无红线 → 返回 0（0 = 自动/未指定；调用方据此显示“无法自动推算”）。
        /// 数据源就是公开的 <see cref="UninheritedPoints"/>（仅红线、Time 升序稳定；每项 TimeExact/Time/Bpm 均 public）。
        /// </summary>
        public double ComputeDefaultBaseBpm()
        {
            if (UninheritedPoints.Count == 0) return 0;
            double lastNote = LastTime;
            double bestDuration = -1;
            double bestBpm = 0;
            for (int i = 0; i < UninheritedPoints.Count; i++)
            {
                OsuTimingPoint tp = UninheritedPoints[i];
                double start = tp.TimeExact;
                double end = i + 1 < UninheritedPoints.Count ? UninheritedPoints[i + 1].TimeExact : lastNote;
                double duration = end - start;
                if (duration < 0) duration = 0;
                if (duration > bestDuration)      // 严格大于：并列保留最早红线
                {
                    bestDuration = duration;
                    bestBpm = tp.Bpm;
                }
            }
            return bestBpm;
        }

        /// <summary>是否有音频文件名（[General] AudioFilename 非空）。</summary>
        public bool HasAudio { get { return AudioFilename.Length > 0; } }

        /// <summary>
        /// 音频文件的实际路径：AudioFilename 为空 → ""；绝对路径原样返回；
        /// 相对文件名按 .osu 所在目录拼接（<see cref="Parse(string)"/> 内存解析没有目录时原样返回文件名）。
        /// 不检查文件是否存在（用 <see cref="AudioFileExists"/>）。
        /// </summary>
        public string AudioPath
        {
            get
            {
                if (AudioFilename.Length == 0) return "";
                if (System.IO.Path.IsPathRooted(AudioFilename)) return AudioFilename;
                if (Path.Length == 0) return AudioFilename;
                string dir = System.IO.Path.GetDirectoryName(Path);
                return string.IsNullOrEmpty(dir) ? AudioFilename : System.IO.Path.Combine(dir, AudioFilename);
            }
        }

        /// <summary>音频文件是否真实存在（Windows 路径不区分大小写，直接 File.Exists）。</summary>
        public bool AudioFileExists
        {
            get { string p = AudioPath; return p.Length > 0 && File.Exists(p); }
        }

        // --------------------------------------------------------------
        // 解析
        // --------------------------------------------------------------

        /// <summary>读文件并解析。path 为空或文件不存在时抛异常（由调用方弹提示）。</summary>
        public static OsuChart Load(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentNullException("path");
            return Parse(File.ReadAllText(path, Encoding.UTF8), path);
        }

        /// <summary>解析内存里的整份 .osu 文本（测试/拖拽内存数据用，不碰磁盘）。</summary>
        public static OsuChart Parse(string text)
        {
            return Parse(text, "");
        }

        internal static OsuChart Parse(string text, string sourcePath)
        {
            text = text ?? "";
            OsuChart chart = ParseLines(text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
            chart.SourceText = text;
            chart.Path = sourcePath ?? "";
            return chart;
        }

        static OsuChart ParseLines(string[] lines)
        {
            OsuChart ch = new OsuChart();
            string section = "";
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (raw == null) continue;
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (s.StartsWith("//")) continue;

                if (s[0] == '[' && s[s.Length - 1] == ']')
                {
                    section = s.Substring(1, s.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }

                if (section.Length == 0)
                {
                    // 文件头：osu file format v14
                    if (s.StartsWith("osu file format", StringComparison.OrdinalIgnoreCase))
                        ch.FormatVersion = (int)Num(s.Substring(s.LastIndexOf('v') + 1), 0);
                    continue;
                }

                if (section == "timingpoints") { ch.ReadTimingPoint(s, i); continue; }
                if (section == "hitobjects")
                {
                    ch.HasHitObjectRows = true;
                    ch.ReadHitObject(s, i);
                    continue;
                }
                if (section == "events") { ch.ReadBackgroundEvent(s); continue; }

                int colon = s.IndexOf(':');
                if (colon < 0) continue;
                string key = s.Substring(0, colon).Trim();
                string val = s.Substring(colon + 1).Trim();

                switch (section)
                {
                    case "general":
                        if (key.Equals("Mode", StringComparison.OrdinalIgnoreCase)) ch.Mode = (int)Num(val, 0);
                        else if (key.Equals("AudioFilename", StringComparison.OrdinalIgnoreCase)) ch.AudioFilename = val;
                        else if (key.Equals("AudioLeadIn", StringComparison.OrdinalIgnoreCase)) ch.AudioLeadIn = Num(val, 0);
                        else if (key.Equals("PreviewTime", StringComparison.OrdinalIgnoreCase)) ch.PreviewTime = (int)Num(val, -1);
                        break;
                    case "metadata":
                        if (key.Equals("Title", StringComparison.OrdinalIgnoreCase)) ch.Title = val;
                        else if (key.Equals("TitleUnicode", StringComparison.OrdinalIgnoreCase)) ch.TitleUnicode = val;
                        else if (key.Equals("Artist", StringComparison.OrdinalIgnoreCase)) ch.Artist = val;
                        else if (key.Equals("ArtistUnicode", StringComparison.OrdinalIgnoreCase)) ch.ArtistUnicode = val;
                        else if (key.Equals("Creator", StringComparison.OrdinalIgnoreCase)) ch.Creator = val;
                        else if (key.Equals("Version", StringComparison.OrdinalIgnoreCase)) ch.Version = val;
                        break;
                    case "difficulty":
                        if (key.Equals("CircleSize", StringComparison.OrdinalIgnoreCase)) ch.Keys = (int)Math.Round(Num(val, 4));
                        else if (key.Equals("HPDrainRate", StringComparison.OrdinalIgnoreCase)) ch.HpDrainRate = Num(val, 0);
                        else if (key.Equals("OverallDifficulty", StringComparison.OrdinalIgnoreCase)) ch.OverallDifficulty = Num(val, 0);
                        else if (key.Equals("ApproachRate", StringComparison.OrdinalIgnoreCase)) ch.ApproachRate = Num(val, 0);
                        else if (key.Equals("SliderMultiplier", StringComparison.OrdinalIgnoreCase)) ch.SliderMultiplier = Num(val, 0);
                        else if (key.Equals("SliderTickRate", StringComparison.OrdinalIgnoreCase)) ch.SliderTickRate = Num(val, 0);
                        break;
                    case "editor":
                        if (key.Equals("BeatDivisor", StringComparison.OrdinalIgnoreCase)) ch.BeatDivisor = (int)Num(val, 4);
                        else if (key.Equals("TimelineZoom", StringComparison.OrdinalIgnoreCase)) ch.TimelineZoom = Num(val, 1);
                        break;
                }
            }

            if (ch.Keys < 1) ch.Keys = 4;
            if (ch.Keys > 18) ch.Keys = 18;
            if (ch.BeatDivisor < 1) ch.BeatDivisor = 1;
            if (ch.BeatDivisor > 16) ch.BeatDivisor = 16;

            ch.TimingPoints.Sort(delegate (OsuTimingPoint a, OsuTimingPoint b)
            {
                // T46：按最终整数时间 Time 排序；floor 撞值（如 1000.1/1000.9 都 → 1000）时
                // 用 FileOrder 保持文件内原顺序（稳定，不因浮点比较再打乱）。
                int c = a.Time.CompareTo(b.Time);
                return c != 0 ? c : a.FileOrder.CompareTo(b.FileOrder);
            });
            ch.HitObjects.Sort(delegate (OsuHitObject a, OsuHitObject b)
            {
                int c = a.Time.CompareTo(b.Time);
                return c != 0 ? c : a.Column.CompareTo(b.Column);
            });
            // 红线子序列（TimingPoints 已按 Time 排序，子序列天然有序）
            foreach (OsuTimingPoint tp in ch.TimingPoints)
                if (tp.Uninherited) ch.UninheritedPoints.Add(tp);
            return ch;
        }

        void ReadTimingPoint(string s, int sourceLineIndex)
        {
            OsuTimingPoint tp = ParseTimingPoint(s);
            if (tp == null) return;
            tp.SourceLineIndex = sourceLineIndex;
            tp.FileOrder = TimingPoints.Count;
            TimingPoints.Add(tp);
        }

        internal static OsuTimingPoint ParseTimingPoint(string s)
        {
            string[] f = s.Split(',');
            if (f.Length < 2) return null;
            // T41：osu 的 timing point offset 可以是小数（如 Taishi 图首红线 1057.35064057271），
            // 以前用 int.TryParse 会整条丢弃 → 首段没有红线、格线被后面 BPM 段反向外推而系统性偏移。
            // 时间口径：内部用完整 double；最终时间统一向下截断（floor，不四舍五入）——
            // TimeExact 存原值，Time = floor(TimeExact)（负数同样向下，如 -10.5 → -11）。
            double timeD;
            if (!double.TryParse(f[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out timeD)) return null;
            int time = (int)Math.Floor(timeD);
            double beatLength;
            if (!double.TryParse(f[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out beatLength)) return null;

            OsuTimingPoint tp = new OsuTimingPoint();
            tp.TimeExact = timeD;
            tp.Time = time;
            tp.BeatLength = beatLength;
            tp.Meter = f.Length > 2 ? (int)Num(f[2], 4) : 4;
            tp.SampleSet = f.Length > 3 ? (int)Num(f[3], 0) : 0;
            tp.SampleIndex = f.Length > 4 ? (int)Num(f[4], 0) : 0;
            tp.Volume = f.Length > 5 ? (int)Num(f[5], 100) : 100;
            // 第 7 字段：1 = 红线（控制 BPM），0 = 绿线（控制 SV）。
            // 老格式可能没有该字段：按 beatLength 正负推断（正 = 红线）。
            if (f.Length > 6)
            {
                string u = f[6].Trim();
                tp.Uninherited = u.Length > 0 ? u != "0" : beatLength > 0;
            }
            else tp.Uninherited = beatLength > 0;
            tp.Effects = f.Length > 7 ? (int)Num(f[7], 0) : 0;
            return tp;
        }

        void ReadBackgroundEvent(string text)
        {
            if (BackgroundFileName.Length != 0) return;
            var fields = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char character = text[i];
                if (character == '"')
                {
                    if (quoted && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = !quoted;
                }
                else if (character == ',' && !quoted) { fields.Add(field.ToString().Trim()); field.Length = 0; }
                else field.Append(character);
            }
            if (quoted) return;
            fields.Add(field.ToString().Trim());
            if (fields.Count < 3 || !(fields[0] == "0" || fields[0].Equals("Background", StringComparison.OrdinalIgnoreCase))) return;
            string file = fields[2];
            if (file.Length == 0 || file.IndexOf('\0') >= 0) return;
            BackgroundFileName = file;
        }

        void ReadHitObject(string s, int sourceLineIndex)
        {
            string[] f = s.Split(',');
            if (f.Length < 5) return;
            double x, y;
            int time, type;
            if (!double.TryParse(f[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x)) return;
            if (!double.TryParse(f[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out y)) return;
            if (!int.TryParse(f[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out time)) return;
            if (!int.TryParse(f[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out type)) return;

            bool hold = (type & 128) != 0;
            // mania 只有普通 note(1) 与 LN(128)；slider(2)/spinner(8) 不参与谱面预览数据。
            if (!hold && (type & 1) == 0) return;

            OsuHitObject o = new OsuHitObject();
            o.SourceLineIndex = sourceLineIndex;
            o.Time = time;
            o.EndTime = time;
            o.Type = type;
            o.X = x;
            o.Y = y;
            if (f.Length > 4) o.HitSound = (int)Num(f[4], 0);
            int col = (int)Math.Floor(x * Keys / 512.0);
            if (col < 0) col = 0;
            if (col >= Keys) col = Keys - 1;
            o.Column = col;

            if (hold && f.Length > 5)
            {
                // 第 6 字段形如 "2203:0:0:0:0:"，冒号前是 LN 结束时间
                string tail = f[5];
                int c = tail.IndexOf(':');
                string endText = c >= 0 ? tail.Substring(0, c) : tail;
                int end;
                if (int.TryParse(endText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out end) && end > time)
                    o.EndTime = end;
            }
            HitObjects.Add(o);
        }

        // --------------------------------------------------------------
        // 查询
        // --------------------------------------------------------------

        /// <summary>不晚于 timeMs 的最后一条时间点（红/绿都算）；没有返回 null。</summary>
        public OsuTimingPoint TimingAt(int timeMs)
        {
            int lo = 0, hi = TimingPoints.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (TimingPoints[mid].Time <= timeMs) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found < 0 ? null : TimingPoints[found];
        }

        /// <summary>
        /// 不晚于 timeMs 的最后一条红线（BPM 点）；没有返回 null。
        /// 二分查 <see cref="UninheritedPoints"/>（O(log n)），映射/播放阶段可高频调用。
        /// </summary>
        public OsuTimingPoint UninheritedAt(int timeMs)
        {
            int lo = 0, hi = UninheritedPoints.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (UninheritedPoints[mid].Time <= timeMs) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found < 0 ? null : UninheritedPoints[found];
        }

        /// <summary>timeMs 所在段的每拍长度（毫秒）；还没有红线时返回 0。</summary>
        public double BeatLengthAt(int timeMs)
        {
            OsuTimingPoint tp = UninheritedAt(timeMs);
            return tp == null ? 0 : tp.BeatLength;
        }

        /// <summary>timeMs 处的 BPM；还没有红线时返回 0。</summary>
        public double BpmAt(int timeMs)
        {
            double bl = BeatLengthAt(timeMs);
            return bl > 0 ? 60000.0 / bl : 0;
        }

        /// <summary>
        /// timeMs 处生效的 SV 倍率：最近一个时间点若是绿线 = -100/beatLength，
        /// 红线（osu 规则：红线把 SV 重置为 1）或没有时间点时 = 1。
        /// </summary>
        public double SvAt(int timeMs)
        {
            OsuTimingPoint tp = TimingAt(timeMs);
            if (tp == null || tp.Uninherited) return 1.0;
            return tp.Sv;
        }

        /// <summary>
        /// 节拍细分线的**精确**时间列表（毫秒 double，未截断）：divisor = 每拍切成几份（1/2/3/4/6/8/12/16…）。
        /// 口径（T46 对齐 osu）：全程用 <see cref="OsuTimingPoint.TimeExact"/> + 完整 BeatLength 计算，
        /// 每条红线开启新的一段，段内从红线精确时间起按 BeatLength/divisor 铺；段与段交界处只由后一段提供
        /// （不重复）；第一条红线之前按同一条红线的节拍向左外推。返回 [fromMs, toMs] 内、升序、去重（1e-6）。
        /// **最终要对用户/画图/吸附使用的整数时间请用 <see cref="BeatLineTimes"/>（floor，不四舍五入）。**
        /// </summary>
        public List<double> BeatLines(int fromMs, int toMs, int divisor)
        {
            List<double> lines = BeatLinesExact(fromMs, toMs, divisor);
            if (lines.Count == 0) return lines;
            // 保留原始 double（不再二次排序/去重：BeatLinesExact 已做）
            return lines;
        }

        /// <summary>BeatLines 的精确实现（内部用完整 double 相位；返回未截断的线位置）。</summary>
        List<double> BeatLinesExact(int fromMs, int toMs, int divisor)
        {
            List<double> lines = new List<double>();
            if (divisor < 1) divisor = 1;
            if (toMs < fromMs) return lines;

            List<OsuTimingPoint> reds = new List<OsuTimingPoint>();
            foreach (OsuTimingPoint tp in UninheritedPoints)
                if (tp.BeatLength > 0.0001) reds.Add(tp);
            if (reds.Count == 0) return lines;

            const int MaxLines = 40000;
            for (int i = 0; i < reds.Count; i++)
            {
                // T46：段起点/终点用精确 offset（TimeExact），内部不提前取整
                double start = reds[i].TimeExact;
                double end = i + 1 < reds.Count ? reds[i + 1].TimeExact : double.MaxValue;
                if (i + 1 < reds.Count && end <= start) continue;   // 重叠红线：前段为空
                double step = reds[i].BeatLength / divisor;
                if (step <= 0.0001) continue;

                // 从哪一拍开始：第一条红线向左外推，其余段从自身红线起
                long k = 0;
                if (i == 0 && fromMs < start)
                    k = (long)Math.Floor((fromMs - start) / step);
                else
                    k = (long)Math.Ceiling((fromMs - start) / step);
                if (k < 0 && i > 0) k = 0;

                for (; ; k++)
                {
                    double t = start + k * step;
                    if (t >= end) break;          // 交给下一条红线
                    if (t > toMs) break;
                    if (t >= fromMs) lines.Add(t);
                    if (lines.Count > MaxLines) break;
                }
                if (lines.Count > MaxLines) break;
            }

            lines.Sort();
            // 去重：相邻红线落在同一毫秒、或浮点重算可能产生极近的两条
            List<double> dedup = new List<double>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                if (dedup.Count == 0 || Math.Abs(lines[i] - dedup[dedup.Count - 1]) > 1e-6)
                    dedup.Add(lines[i]);
            }
            return dedup;
        }

        /// <summary>
        /// 节拍细分线的**最终整数时间**（毫秒，升序去重）：对 <see cref="BeatLines"/> 的每条精确线
        /// 做 floor（不四舍五入）。对齐 osu 官方编辑器的“最终时间截断”口径：
        /// beatLength=333.333333333、offset=0 → 0/333/666/999/1333；offset=0.001 → 0/333/666/1000/1333。
        /// 供渲染/吸附/seek 等“最终结果”直接使用。
        /// </summary>
        public List<int> BeatLineTimes(int fromMs, int toMs, int divisor)
        {
            // 精确线可能比 toMs 多不到 1ms（如 1000.001 → floor 1000）：窗口右扩 1ms 再按整数时间过滤，
            // 保证“最终时间落在 [fromMs, toMs]”的线不丢（用户示例 offset=0.001 的 1000ms 即此情况）。
            int toExact = toMs == int.MaxValue ? int.MaxValue : toMs + 1;
            List<double> exact = BeatLinesExact(fromMs, toExact, divisor);
            List<int> times = new List<int>(exact.Count);
            for (int i = 0; i < exact.Count; i++)
            {
                int t = TruncateTime(exact[i]);
                if (t < fromMs || t > toMs) continue;
                if (times.Count == 0 || times[times.Count - 1] != t) times.Add(t);   // floor 撞值去重
            }
            return times;
        }

        /// <summary>用谱面 [Editor] BeatDivisor 当细分的重载。</summary>
        public List<double> BeatLines(int fromMs, int toMs)
        {
            return BeatLines(fromMs, toMs, BeatDivisor);
        }

        /// <summary>用谱面 [Editor] BeatDivisor 当细分的整数时间重载。</summary>
        public List<int> BeatLineTimes(int fromMs, int toMs)
        {
            return BeatLineTimes(fromMs, toMs, BeatDivisor);
        }

        /// <summary>
        /// T46 时间截断口径：把内部精确时间（double）转成最终整数时间——向下取整（floor），
        /// **不四舍五入**（-0.5 → -1、999.9999 → 999、1000.0001 → 1000）。NaN/Inf 返回 0。
        /// 预览内的判定线/seek 目标/LN 端点等“最终输出”都应走这里，别再各自 Math.Round。
        /// </summary>
        public static int TruncateTime(double exactMs)
        {
            if (double.IsNaN(exactMs) || double.IsInfinity(exactMs)) return 0;
            double f = Math.Floor(exactMs);
            if (f >= int.MaxValue) return int.MaxValue;
            if (f <= int.MinValue) return int.MinValue;
            return (int)f;
        }

        static double Num(string s, double def)
        {
            double v;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return def;
            return v;
        }
    }

    /// <summary>
    /// 一条 TimingPoint。
    /// 红线（<see cref="Uninherited"/> = true）：BeatLength &gt; 0，= 每拍毫秒，控制 BPM；
    /// 绿线（false）：BeatLength &lt; 0，osu 原值，SV 倍率 = -100 / BeatLength（-50 → 2.0×）。
    /// </summary>
    sealed class OsuTimingPoint
    {
        internal int SourceLineIndex = -1;
        /// <summary>
        /// 原始 offset 的完整精度（double，来自 .osu 文本次字段；整数 offset 也原样存）。
        /// 内部相位/拍线计算一律用它，不要用 <see cref="Time"/> 反推。
        /// </summary>
        public double TimeExact;
        /// <summary>
        /// 最终整数时间 = floor(TimeExact)（T46：向下截断，不四舍五入；负数同样向下，-10.5 → -11）。
        /// 排序/查询/显示用；内部计算请用 <see cref="TimeExact"/>。
        /// </summary>
        public int Time;
        /// <summary>每拍长度（毫秒，完整 double，不截断；红线正、绿线负原值）。</summary>
        public double BeatLength;
        public int Meter = 4;
        public int SampleSet, SampleIndex = 0, Volume = 100;
        /// <summary>true = 红线（BPM 点）；false = 绿线（SV 点）。</summary>
        public bool Uninherited;
        /// <summary>osu! timing effects：位 0 开启 Kiai，位 3 隐藏本段第一条小节线。</summary>
        public int Effects;
        /// <summary>同一毫秒多条时间点时保持文件内顺序（排序用，不对界面暴露语义）。</summary>
        public int FileOrder;

        public bool Kiai { get { return (Effects & 1) != 0; } }
        public bool OmitFirstBarline { get { return (Effects & 8) != 0; } }
        /// <summary>红线 BPM；绿线返回 0。</summary>
        public double Bpm { get { return Uninherited && BeatLength > 0 ? 60000.0 / BeatLength : 0; } }
        /// <summary>SV 倍率：红线 1.0，绿线 -100/BeatLength（BeatLength 非法时 1.0）。</summary>
        public double Sv
        {
            get
            {
                if (Uninherited) return 1.0;
                return BeatLength < 0 ? -100.0 / BeatLength : 1.0;
            }
        }
    }

    /// <summary>一个 note（普通 note 或 LN）。时间单位毫秒，列从 0 起。</summary>
    sealed class OsuHitObject
    {
        internal int SourceLineIndex = -1;
        /// <summary>起点时间（ms）。</summary>
        public int Time;
        /// <summary>结束时间（ms）：普通 note 与 Time 相同，LN 为长条尾。</summary>
        public int EndTime;
        public int Column;
        public double X, Y;
        /// <summary>原始 type 位掩码：1 = note，128 = mania LN。</summary>
        public int Type;
        public int HitSound;

        public bool IsHold { get { return (Type & 128) != 0; } }
        /// <summary>是否长条（同 <see cref="IsHold"/>；渲染侧习惯叫 LN）。</summary>
        public bool IsLong { get { return (Type & 128) != 0; } }
        /// <summary>长条长度（ms）；普通 note 为 0。</summary>
        public int Duration { get { return EndTime > Time ? EndTime - Time : 0; } }
    }
}
