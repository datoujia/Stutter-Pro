using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace StutterPro
{
    // ======================================================================
    // 61. 谱面数据层与谱面级存储
    //     · OsuChart.AudioFilename / AudioPath / HasAudio / AudioFileExists
    //       （含 `osu文件示例\` 三张真实谱：1 ogg + 2 mp3）
    //     · BeatmapZoom：0..20 对数梯级（200 / 2000 / 20000，10^(1/10) 步进）
    //     · .svproj 谱面块、预览状态往返、图案项目及不支持的记录
    //     · 演变（任务号仅溯源）：T18 音频字段/缩放/谱面级存储 → T34 细分/位置/倍速 → T46 时间口径 → T59 控栏状态 → T96 基准 BPM
    // ======================================================================
    static partial class EngineTest
    {
        static void RunSection_61()
        {
            Console.WriteLine();
            Console.WriteLine("---- 61. 谱面级数据（AudioFilename / 21 级缩放 / 项目存储）----");

            // ---- 61.1 AudioFilename：合成谱 ---------------------------------
            OsuChart audioChart = OsuChart.Parse(
                "osu file format v14\r\n[General]\r\nAudioFilename: audio.mp3\r\nMode: 3\r\n" +
                "[Difficulty]\r\nCircleSize:4\r\n");
            Check("audio: filename parsed", audioChart.AudioFilename == "audio.mp3", audioChart.AudioFilename);
            Check("audio: has audio", audioChart.HasAudio, "");
            // Parse（内存）没有 .osu 目录 → 相对名原样返回
            Check("audio: parse path keeps relative name", audioChart.AudioPath == "audio.mp3",
                  audioChart.AudioPath);

            OsuChart noAudio = OsuChart.Parse("osu file format v14\r\n[General]\r\nMode: 3\r\n");
            Check("audio: missing filename = empty", noAudio.AudioFilename == "" && !noAudio.HasAudio &&
                  noAudio.AudioPath == "", "[" + noAudio.AudioFilename + "]/" + noAudio.AudioPath);

            OsuChart absAudio = OsuChart.Parse(
                "osu file format v14\r\n[General]\r\nAudioFilename: C:\\music\\song.ogg\r\n");
            Check("audio: absolute path kept", absAudio.AudioPath == "C:\\music\\song.ogg", absAudio.AudioPath);

            // ---- 61.2 AudioFilename：tests/sample_4k.osu -------------------
            string osuPath = SampleChartPath;
            if (File.Exists(osuPath))
            {
                OsuChart s = OsuChart.Load(osuPath);
                Check("audio: sample filename", s.AudioFilename == "audio.mp3", s.AudioFilename);
                string wantAudio = Path.GetFullPath(Path.Combine(
                    Path.GetDirectoryName(Path.GetFullPath(osuPath)), "audio.mp3"));
                Check("audio: sample resolved next to .osu",
                      string.Equals(Path.GetFullPath(s.AudioPath), wantAudio, StringComparison.OrdinalIgnoreCase),
                      s.AudioPath + "  vs  " + wantAudio);
                Check("audio: sample file does not exist", !s.AudioFileExists, s.AudioPath);
            }
            else
            {
                Console.WriteLine("SKIP  audio: sample_4k.osu not found");
            }

            // ---- 61.3 AudioFilename：osu文件示例\ 三张真实谱（1 ogg + 2 mp3）----
            string demoDir = Path.Combine(FixtureRoot, "audio");
            if (Directory.Exists(demoDir))
            {
                string[] charts = Directory.GetFiles(demoDir, "*.osu", SearchOption.AllDirectories);
                // 只校验当初约定的三张基准谱（Glitch Nerds=ogg / Kors K - Dot=mp3 / Taishi=mp3）；
                // 仅检查登记的三套音频与谱面。
                int matched = 0, ogg = 0, mp3 = 0, withFile = 0, mania = 0;
                foreach (string cpath in charts)
                {
                    bool baseline = cpath.IndexOf("Glitch Nerds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    cpath.IndexOf("Kors K - Dot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    cpath.IndexOf("Taishi", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!baseline) continue;
                    matched++;
                    OsuChart c = OsuChart.Load(cpath);
                    if (c.Keys == 4 && c.Mode == 3) mania++;
                    string ext = Path.GetExtension(c.AudioFilename).ToLowerInvariant();
                    if (ext == ".ogg") ogg++;
                    else if (ext == ".mp3") mp3++;
                    if (c.AudioFileExists) withFile++;
                }
                Check("audio: three baseline example charts present", charts.Length >= 3 && matched == 3,
                      "matched=" + matched + " total=" + charts.Length);
                Check("audio: baseline examples = 1 ogg + 2 mp3", ogg == 1 && mp3 == 2,
                      "ogg=" + ogg + " mp3=" + mp3);
                Check("audio: baseline example audio files exist", withFile == 3, withFile + "/3");
                Check("audio: baseline examples are 4K mania", mania == 3, mania + "/3");
            }
            else
            {
                Console.WriteLine("SKIP  audio: osu文件示例 not found (" + demoDir + ")");
            }

            // ---- 61.4 BeatmapZoom 21 级梯级 --------------------------------
            Check("zoom: level 0 = 200ms", Near(BeatmapZoom.SpanOfLevel(0), 200.0, 1e-9),
                  F(BeatmapZoom.SpanOfLevel(0)));
            Check("zoom: level 10 = 2000ms", Near(BeatmapZoom.SpanOfLevel(10), 2000.0, 1e-9),
                  F(BeatmapZoom.SpanOfLevel(10)));
            Check("zoom: level 20 = 20000ms", Near(BeatmapZoom.SpanOfLevel(20), 20000.0, 1e-9),
                  F(BeatmapZoom.SpanOfLevel(20)));
            bool mono = true, distinct = true;
            for (int lv = 1; lv <= BeatmapZoom.MaxLevel; lv++)
            {
                double a = BeatmapZoom.SpanOfLevel(lv - 1), b = BeatmapZoom.SpanOfLevel(lv);
                if (!(b > a)) mono = false;
                if (Math.Abs(b - a) <= 1e-9) distinct = false;
            }
            Check("zoom: 21 levels strictly increasing/distinct", mono && distinct, "");
            Check("zoom: step factor = 10^(1/10)",
                  Near(BeatmapZoom.SpanOfLevel(11) / BeatmapZoom.SpanOfLevel(10), BeatmapZoom.StepFactor, 1e-9),
                  F(BeatmapZoom.SpanOfLevel(11) / BeatmapZoom.SpanOfLevel(10)));
            bool roundtrip = true;
            for (int lv = 0; lv <= BeatmapZoom.MaxLevel; lv++)
                if (BeatmapZoom.LevelOfSpan(BeatmapZoom.SpanOfLevel(lv)) != lv) roundtrip = false;
            Check("zoom: span<->level roundtrip all 21", roundtrip, "");
            Check("zoom: nearest level snapped", BeatmapZoom.LevelOfSpan(2517.85) == 11 &&
                  BeatmapZoom.LevelOfSpan(1) == 0 && BeatmapZoom.LevelOfSpan(999999) == 20,
                  BeatmapZoom.LevelOfSpan(2517.85) + "/" + BeatmapZoom.LevelOfSpan(1) + "/" +
                  BeatmapZoom.LevelOfSpan(999999));
            Check("zoom: clamp span", Near(BeatmapZoom.ClampSpan(100), 200.0, 1e-9) &&
                  Near(BeatmapZoom.ClampSpan(50000), 20000.0, 1e-9) &&
                  Near(BeatmapZoom.ClampSpan(double.NaN), 2000.0, 1e-9), F(BeatmapZoom.ClampSpan(100)));
            Check("zoom: snap span", Near(BeatmapZoom.SnapSpan(2500), BeatmapZoom.SpanOfLevel(11), 1e-9) &&
                  Near(BeatmapZoom.SnapSpan(-5), 2000.0, 1e-9), F(BeatmapZoom.SnapSpan(2500)));
            Check("zoom: is-ladder-span", BeatmapZoom.IsLadderSpan(BeatmapZoom.SpanOfLevel(7)) &&
                  !BeatmapZoom.IsLadderSpan(2001.0), "");
            Check("zoom: level up/down clamped", BeatmapZoom.LevelUp(20) == 20 &&
                  BeatmapZoom.LevelUp(0) == 1 && BeatmapZoom.LevelDown(0) == 0 &&
                  BeatmapZoom.LevelDown(20) == 19, "");

            // ---- 61.5 谱面级新字段默认值 / 夹紧（T34：细分 / 播放位置 / 播放倍速）----
            BeatmapDoc defaults = new BeatmapDoc("默认");
            Check("state: defaults (divisor/position/speed)",
                  defaults.BeatDivisor == BeatmapDoc.DefaultBeatDivisor && defaults.BeatDivisor == 4 &&
                  defaults.PositionMs == 0 && Math.Abs(defaults.PlaybackSpeed - 1.0) < 1e-12,
                  defaults.BeatDivisor + "/" + defaults.PositionMs + "/" + defaults.PlaybackSpeed);
            defaults.SetBeatDivisor(-3);
            bool subLo = defaults.BeatDivisor == 1;
            defaults.SetBeatDivisor(99);
            bool subHi = defaults.BeatDivisor == 16;
            defaults.SetBeatDivisor(7);
            Check("state: divisor clamped to 1..16", subLo && subHi && defaults.BeatDivisor == 7,
                  "" + defaults.BeatDivisor);
            defaults.SetPositionMs(-50);
            Check("state: position clamped >= 0", defaults.PositionMs == 0, "" + defaults.PositionMs);
            defaults.SetPositionMs(12345);
            Check("state: position stores int ms", defaults.PositionMs == 12345, "" + defaults.PositionMs);
            defaults.SetPlaybackSpeed(0.55);
            bool spSnap = Math.Abs(defaults.PlaybackSpeed - 0.6) < 1e-9;
            defaults.SetPlaybackSpeed(2.5);
            bool spHi = Math.Abs(defaults.PlaybackSpeed - 1.0) < 1e-9;
            defaults.SetPlaybackSpeed(0.05);
            bool spLo = Math.Abs(defaults.PlaybackSpeed - 0.2) < 1e-9;
            defaults.SetPlaybackSpeed(double.NaN);
            bool spNaN = Math.Abs(defaults.PlaybackSpeed - 1.0) < 1e-9;
            Check("state: speed clamped [0.2,1] + 0.1 step", spSnap && spHi && spLo && spNaN,
                  "snap=" + spSnap + " hi=" + spHi + " lo=" + spLo + " nan=" + spNaN);

            // ---- 61.6 .svproj 谱面块：保存/读取往返 ------------------------
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "sp_beatmap_project_test");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "project.svproj");

                Doc d = new Doc();
                d.Sheets.Add(new Sheet("图案 1"));
                BeatmapDoc m0 = new BeatmapDoc("谱面 A");
                m0.ChartPath = "C:\\maps\\a.osu";
                m0.AudioFilename = "audio.ogg";
                m0.SetZoomLevel(0);                      // 200ms
                m0.SetBeatDivisor(8);                    // 1/8
                m0.SetPositionMs(0);
                m0.SetPlaybackSpeed(0.5);
                d.Beatmaps.Add(m0);
                BeatmapDoc m1 = new BeatmapDoc("谱面 B");
                m1.ChartPath = "C:\\maps\\b.osu";
                m1.AudioFilename = "audio.mp3";
                m1.SetZoomLevel(BeatmapZoom.DefaultLevel);   // 2000ms
                m1.SetBeatDivisor(16);                   // 1/16（特殊细分原值）
                m1.SetPositionMs(12345);
                m1.SetPlaybackSpeed(0.8);
                // T59：左侧栏布局 + 预览效果（A 定义的不透明串，C 只存取；文件选项在前、预览效果在后）
                const string layoutB = "A1;order=file,effects;h=120,96;c=0,1;layers=1:100,0:35,1:80,1:100";
                m1.SetControlLayout(layoutB);
                d.Beatmaps.Add(m1);
                d.ActiveBeatmap = 1;

                ProjectFile.Save(d, file);
                string text = File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n");
                Check("store: writes beatmap block", text.Contains("beatmapactive=1") &&
                      text.Contains("beatmap=谱面 A") && text.Contains("bmpchart=C:\\maps\\a.osu") &&
                      text.Contains("bmpaudio=audio.ogg"), "");
                Check("store: writes zoom in milliseconds", text.Contains("bmpzoom=200") &&
                      text.Contains("bmpzoom=2000") && !text.Contains("bmplevel="), "");
                Check("store: writes subdivision/position/speed", text.Contains("bmpsub=8") &&
                      text.Contains("bmpsub=16") && text.Contains("bmppos=0") &&
                      text.Contains("bmppos=12345") && text.Contains("bmpspeed=0.5") &&
                      text.Contains("bmpspeed=0.8"), "");
                Check("store: no legacy bmpscroll written", !text.Contains("bmpscroll="), "");
                Check("store: writes bmpctl per beatmap (empty = default)",
                      text.Contains("bmpctl=" + layoutB) &&
                      CountOccurrences(text, "bmpctl=") == 2, "" + CountOccurrences(text, "bmpctl="));

                Doc back = ProjectFile.Load(file);
                Check("store: beatmaps count/active", back.Beatmaps.Count == 2 && back.ActiveBeatmap == 1,
                      back.Beatmaps.Count + "/" + back.ActiveBeatmap);
                Check("store: names + chart paths", back.Beatmaps[0].Name == "谱面 A" &&
                      back.Beatmaps[0].ChartPath == "C:\\maps\\a.osu" &&
                      back.Beatmaps[1].ChartPath == "C:\\maps\\b.osu", "");
                Check("store: audio filenames", back.Beatmaps[0].AudioFilename == "audio.ogg" &&
                      back.Beatmaps[1].AudioFilename == "audio.mp3", "");
                Check("store: zoom roundtrip", Near(back.Beatmaps[0].ZoomSpanMs, 200.0, 1e-9) &&
                      back.Beatmaps[0].ZoomLevel == 0 &&
                      Near(back.Beatmaps[1].ZoomSpanMs, 2000.0, 1e-9), F(back.Beatmaps[1].ZoomSpanMs));
                Check("store: divisor/position/speed roundtrip",
                      back.Beatmaps[0].BeatDivisor == 8 && back.Beatmaps[1].BeatDivisor == 16 &&
                      back.Beatmaps[0].PositionMs == 0 && back.Beatmaps[1].PositionMs == 12345 &&
                      Math.Abs(back.Beatmaps[0].PlaybackSpeed - 0.5) < 1e-9 &&
                      Math.Abs(back.Beatmaps[1].PlaybackSpeed - 0.8) < 1e-9,
                      back.Beatmaps[1].BeatDivisor + "/" + back.Beatmaps[1].PositionMs + "/" +
                      back.Beatmaps[1].PlaybackSpeed);
                Check("store: current beatmap", back.CurrentBeatmap != null &&
                      back.CurrentBeatmap.Name == "谱面 B", "");
                Check("store: sheet still loaded", back.Sheets.Count == 1 && back.Sheets[0].Name == "图案 1", "");
                Check("store: control layout roundtrip (opaque)",
                      back.Beatmaps[0].ControlLayout == "" && back.Beatmaps[1].ControlLayout == layoutB,
                      "[" + back.Beatmaps[0].ControlLayout + "] / [" + back.Beatmaps[1].ControlLayout + "]");

                // 越界/非规格值存盘：细分夹 1..16、位置 ≥0、倍速夹紧吸附 0.1
                Doc clamp = new Doc();
                BeatmapDoc cm = new BeatmapDoc("越界");
                cm.BeatDivisor = 99;                     // 直接赋字段（绕过 setter）
                cm.PositionMs = -20;
                cm.PlaybackSpeed = 1.5;
                clamp.Beatmaps.Add(cm);
                string clampFile = Path.Combine(dir, "clamp.svproj");
                ProjectFile.Save(clamp, clampFile);
                string clampText = File.ReadAllText(clampFile, Encoding.UTF8);
                Check("store: out-of-range fields clamped on save", clampText.Contains("bmpsub=16") &&
                      clampText.Contains("bmppos=0") && clampText.Contains("bmpspeed=1"), "");
                Doc clampBack = ProjectFile.Load(clampFile);
                Check("store: clamped values roundtrip", clampBack.Beatmaps[0].BeatDivisor == 16 &&
                      clampBack.Beatmaps[0].PositionMs == 0 &&
                      Math.Abs(clampBack.Beatmaps[0].PlaybackSpeed - 1.0) < 1e-9, "");

                // 缺省预览状态与 P068 保存的冗余缩放级号。
                string t18File = Path.Combine(dir, "t18.svproj");
                File.WriteAllText(t18File,
                    "svproj 1\nactive=0\nbeatmapactive=0\nbeatmap=旧谱面\nbmpchart=C:\\maps\\old.osu\n" +
                    "bmpaudio=audio.ogg\nbmpzoom=3990.5246\nbmplevel=13\nsheet=图案 1\n",
                    new UTF8Encoding(false));
                Doc t18Back = ProjectFile.Load(t18File);
                Check("store: omitted preview fields use defaults",
                      t18Back.Beatmaps.Count == 1 &&
                      t18Back.Beatmaps[0].BeatDivisor == 4 && t18Back.Beatmaps[0].PositionMs == 0 &&
                      Math.Abs(t18Back.Beatmaps[0].PlaybackSpeed - 1.0) < 1e-9 &&
                      t18Back.Beatmaps[0].ZoomLevel == 13 && t18Back.Beatmaps[0].ControlLayout == "", "");

                // 已废弃的滚动位置键不得无提示地转换为当前播放位置。
                string scrollOnly = Path.Combine(dir, "scrollonly.svproj");
                File.WriteAllText(scrollOnly,
                    "svproj 1\nactive=0\nbeatmap=旧回退\nbmpscroll=5000\n", new UTF8Encoding(false));
                Check("store: unsupported scroll field is rejected", ProjectLoadRejected(scrollOnly, "bmpscroll"), "");

                // 非梯级 ms 存盘时吸附；读回是梯级精确值
                Doc snap = new Doc();
                BeatmapDoc sm = new BeatmapDoc("吸附");
                sm.ZoomSpanMs = 2500;                    // 非梯级
                snap.Beatmaps.Add(sm);
                string snapFile = Path.Combine(dir, "snap.svproj");
                ProjectFile.Save(snap, snapFile);
                Doc snapBack = ProjectFile.Load(snapFile);
                Check("store: non-ladder ms snapped on save/load",
                      Near(snapBack.Beatmaps[0].ZoomSpanMs, BeatmapZoom.SpanOfLevel(11), 1e-9) &&
                      snapBack.Beatmaps[0].ZoomLevel == 11, F(snapBack.Beatmaps[0].ZoomSpanMs));

                // 空谱面列表不写谱面块。
                Doc emptyMaps = new Doc();
                emptyMaps.Sheets.Add(new Sheet("图案 1"));
                string emptyFile = Path.Combine(dir, "empty.svproj");
                ProjectFile.Save(emptyMaps, emptyFile);
                string emptyText = File.ReadAllText(emptyFile, Encoding.UTF8);
                Check("store: no beatmap block when empty", !emptyText.Contains("beatmap=") &&
                      !emptyText.Contains("bmp"), "");
                Doc emptyBack = ProjectFile.Load(emptyFile);
                Check("store: empty beatmaps load null current", emptyBack.Beatmaps.Count == 0 &&
                      emptyBack.CurrentBeatmap == null && emptyBack.BeatmapAt(0) == null, "");

                // P068 图案项目没有对象标识和谱面块。
                string legacyFile = Path.Combine(dir, "legacy.svproj");
                File.WriteAllText(legacyFile,
                    "svproj 1\nactive=0\nsheet=图案 1\ntable=数据表 1\nkind=normal\nrows=\nautopos=-1\n" +
                    "tableactive=0\nnotes=\nsplit=0.5\ncollapsed=1\n", new UTF8Encoding(false));
                Doc legacy = ProjectFile.Load(legacyFile);
                Check("store: P068 pattern-only project keeps its table", legacy.Sheets.Count == 1
                      && legacy.Sheets[0].Tables.Count == 1 && legacy.Beatmaps.Count == 0,
                      legacy.Sheets.Count + "/" + legacy.Beatmaps.Count);

                string flatFile = Path.Combine(dir, "flat.svproj");
                string flatText = "svproj 1\nactive=0\nsheet=旧图案\nbase=1\nrows=100|2\nautopos=-1\n";
                File.WriteAllText(flatFile, flatText, new UTF8Encoding(false));
                Check("store: flat pattern rejected with source intact", ProjectLoadRejected(flatFile, "旧版图案")
                      && File.ReadAllText(flatFile, Encoding.UTF8) == flatText, "");

                // ms 优先于 level（两者不一致时）
                string bothFile = Path.Combine(dir, "both.svproj");
                File.WriteAllText(bothFile,
                    "svproj 1\nactive=0\nbeatmap=冲突\nbmpzoom=200\nbmplevel=20\n",
                    new UTF8Encoding(false));
                Doc bothBack = ProjectFile.Load(bothFile);
                Check("store: bmpzoom wins over bmplevel",
                      Near(bothBack.Beatmaps[0].ZoomSpanMs, 200.0, 1e-9) &&
                      bothBack.Beatmaps[0].ZoomLevel == 0, F(bothBack.Beatmaps[0].ZoomSpanMs));

                // 无法解释的数据应保留原文件。
                string futureFile = Path.Combine(dir, "future.svproj");
                File.WriteAllText(futureFile,
                    "svproj 1\nactive=0\nbeatmap=未来\nbmpzoom=2000\nbmpfuture=abc\n", new UTF8Encoding(false));
                Check("store: unknown beatmap field rejected", ProjectLoadRejected(futureFile, "bmpfuture"), "");
                File.WriteAllText(futureFile, "svproj 1\nactive=0\nfuture=abc\n", new UTF8Encoding(false));
                Check("store: unknown project field rejected", ProjectLoadRejected(futureFile, "future"), "");
                File.WriteAllText(futureFile, "svproj 2\nactive=0\n", new UTF8Encoding(false));
                Check("store: unknown project header rejected", ProjectLoadRejected(futureFile, "项目格式"), "");

                // ---- T59：左侧栏布局 + 预览效果（谱面级，不透明串；C 只存取不解析） ----
                Check("ctl: default empty layout", new BeatmapDoc("默认").ControlLayout == "", "");
                Check("ctl: sanitize null/blank/newline/overlong",
                      BeatmapDoc.SanitizeControlLayout(null) == "" &&
                      BeatmapDoc.SanitizeControlLayout("   ") == "" &&
                      BeatmapDoc.SanitizeControlLayout("A1;order=file\neffects") == "" &&
                      BeatmapDoc.SanitizeControlLayout("A1;bad=\r") == "" &&
                      BeatmapDoc.SanitizeControlLayout("A1;nul=\0x") == "" &&
                      BeatmapDoc.SanitizeControlLayout(new string('x', BeatmapDoc.MaxControlLayoutLength)) != "" &&
                      BeatmapDoc.SanitizeControlLayout(new string('x', BeatmapDoc.MaxControlLayoutLength + 1)) == "",
                      "");
                BeatmapDoc ctlSetter = new BeatmapDoc("setter");
                ctlSetter.SetControlLayout(" A1;order=file,effects ");
                Check("ctl: setter trims and keeps opaque content",
                      ctlSetter.ControlLayout == "A1;order=file,effects", "[" + ctlSetter.ControlLayout + "]");

                // 空状态：保存写 bmpctl=（空串），读回仍是默认空
                Doc ctlDoc = new Doc();
                BeatmapDoc ctlBm = new BeatmapDoc("空ctl");
                ctlDoc.Beatmaps.Add(ctlBm);
                string ctlFile = Path.Combine(dir, "ctl.svproj");
                ProjectFile.Save(ctlDoc, ctlFile);
                string ctlText = File.ReadAllText(ctlFile, Encoding.UTF8);
                Check("ctl: empty layout saved as bmpctl=",
                      ctlText.Contains("bmpctl=") && CountOccurrences(ctlText, "bmpctl=") == 1, "");
                Doc ctlBack = ProjectFile.Load(ctlFile);
                Check("ctl: empty layout roundtrip", ctlBack.Beatmaps[0].ControlLayout == "", "");

                // 未知版本/未知字段：C 不解析，原样往返
                string opaque = "A2;order=effects,file;h=64,200;c=1,0;layers=0:50;future=xyz";
                ctlBm.SetControlLayout(opaque);
                ProjectFile.Save(ctlDoc, ctlFile);
                Doc ctlBack2 = ProjectFile.Load(ctlFile);
                Check("ctl: unknown version/fields roundtrip unchanged",
                      ctlBack2.Beatmaps[0].ControlLayout == opaque,
                      "[" + ctlBack2.Beatmaps[0].ControlLayout + "]");

                // 磁盘上损坏/超长：存储层清洗为默认空（不抛异常）
                string badCtlFile = Path.Combine(dir, "badctl.svproj");
                File.WriteAllText(badCtlFile,
                    "svproj 1\nactive=0\nbeatmap=坏ctl\nbmpctl=" + new string('z', 3000) + "\n",
                    new UTF8Encoding(false));
                Doc badCtl = ProjectFile.Load(badCtlFile);
                Check("ctl: overlong on disk -> default empty",
                      badCtl.Beatmaps.Count == 1 && badCtl.Beatmaps[0].ControlLayout == "", "");

                // ---- T96：基准 BPM（BeatmapDoc.BaseBpm / .svproj bmpbpm） ----
                Check("bpm: default is auto (0)", new BeatmapDoc("自动").BaseBpm == 0, "");
                Check("bpm: clamp/sanitize (NaN/Inf/<=0 -> 0, >10000 -> 10000)",
                      Near(BeatmapDoc.ClampBaseBpm(180), 180.0, 1e-12) &&
                      Near(BeatmapDoc.ClampBaseBpm(0), 0.0, 1e-12) &&
                      Near(BeatmapDoc.ClampBaseBpm(-5), 0.0, 1e-12) &&
                      Near(BeatmapDoc.ClampBaseBpm(double.NaN), 0.0, 1e-12) &&
                      Near(BeatmapDoc.ClampBaseBpm(double.PositiveInfinity), 0.0, 1e-12) &&
                      Near(BeatmapDoc.ClampBaseBpm(BeatmapDoc.MaxBaseBpm), 10000.0, 1e-12) &&
                      Near(BeatmapDoc.ClampBaseBpm(10001), 10000.0, 1e-12),
                      F(BeatmapDoc.ClampBaseBpm(10001)));
                Doc bpmDoc = new Doc();
                BeatmapDoc bpmAuto = new BeatmapDoc("自动BPM");
                BeatmapDoc bpmSet = new BeatmapDoc("设定BPM");
                bpmSet.SetBaseBpm(185.5);
                bpmDoc.Beatmaps.Add(bpmAuto);
                bpmDoc.Beatmaps.Add(bpmSet);
                string bpmFile = Path.Combine(dir, "bpm.svproj");
                ProjectFile.Save(bpmDoc, bpmFile);
                string bpmText = File.ReadAllText(bpmFile, Encoding.UTF8);
                Check("bpm: saved bmpbpm per beatmap (0=auto + explicit)",
                      bpmText.Contains("bmpbpm=0") && bpmText.Contains("bmpbpm=185.5") &&
                      CountOccurrences(bpmText, "bmpbpm=") == 2, "");
                Doc bpmBack = ProjectFile.Load(bpmFile);
                Check("bpm: roundtrip", Near(bpmBack.Beatmaps[0].BaseBpm, 0.0, 1e-12) &&
                      Near(bpmBack.Beatmaps[1].BaseBpm, 185.5, 1e-9), F(bpmBack.Beatmaps[1].BaseBpm));
                // 直接给越界字段 → 保存归一为 10000（读回一致）
                bpmAuto.BaseBpm = 99999;
                ProjectFile.Save(bpmDoc, bpmFile);
                Doc bpmBack2 = ProjectFile.Load(bpmFile);
                Check("bpm: out-of-range normalized on save/load",
                      Near(bpmBack2.Beatmaps[0].BaseBpm, 10000.0, 1e-9) &&
                      File.ReadAllText(bpmFile, Encoding.UTF8).Contains("bmpbpm=10000"), "");
                // 损坏/负数/旧项目缺省 → 0
                string badBpmFile = Path.Combine(dir, "badbpm.svproj");
                File.WriteAllText(badBpmFile, "svproj 1\nactive=0\nbeatmap=坏bpm\nbmpbpm=abc\n", new UTF8Encoding(false));
                Check("bpm: corrupt bmpbpm -> 0", ProjectFile.Load(badBpmFile).Beatmaps[0].BaseBpm == 0, "");
                File.WriteAllText(badBpmFile, "svproj 1\nactive=0\nbeatmap=负bpm\nbmpbpm=-3\n", new UTF8Encoding(false));
                Check("bpm: negative bmpbpm -> 0", ProjectFile.Load(badBpmFile).Beatmaps[0].BaseBpm == 0, "");
                Check("bpm: legacy project missing bmpbpm = 0", t18Back.Beatmaps[0].BaseBpm == 0, "");
                BeatmapDoc bpmCloneSrc = new BeatmapDoc("克隆BPM");
                bpmCloneSrc.SetBaseBpm(222.22);
                BeatmapDoc bpmClone = bpmCloneSrc.Clone("副本");
                Check("bpm: clone copies BaseBpm", Near(bpmClone.BaseBpm, 222.22, 1e-9), F(bpmClone.BaseBpm));

                // Clone 复制谱面状态（含 T59 布局串）
                BeatmapDoc clone = m1.Clone("副本");
                Check("store: beatmap clone copies state", clone.Name == "副本" &&
                      clone.ChartPath == m1.ChartPath && clone.AudioFilename == m1.AudioFilename &&
                      Near(clone.ZoomSpanMs, m1.ZoomSpanMs, 1e-9) && clone.BeatDivisor == 16 &&
                      clone.PositionMs == 12345 && Math.Abs(clone.PlaybackSpeed - 0.8) < 1e-9 &&
                      clone.ControlLayout == layoutB, "");
            }
            catch (Exception ex)
            {
                Check("store: no unexpected exception", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>统计一个子串在文本中出现的次数（T59：检查每个谱面块都写了 bmpctl）。</summary>
        static bool ProjectLoadRejected(string path, string reason)
        {
            try { ProjectFile.Load(path); }
            catch (InvalidDataException ex) { return ex.Message.Contains(reason); }
            return false;
        }

        static int CountOccurrences(string text, string token)
        {
            int n = 0, i = 0;
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token)) return 0;
            for (; ; )
            {
                int p = text.IndexOf(token, i, StringComparison.Ordinal);
                if (p < 0) break;
                n++;
                i = p + token.Length;
            }
            return n;
        }
    }
}
