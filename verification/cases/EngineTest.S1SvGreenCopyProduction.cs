using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // S1.4-02 C：第 85 段验证绿线会话、目标变化与取消，并确认旧菜单已移除。当前生产按钮在第 101 段。
        static string T310FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t310_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string T310HashFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static Sheet T310Source(string name, string sv)
        {
            Sheet s = SnapshotSheet(name);
            PatternTable t = NormalTable("数据表 1", "1", sv);
            t.Base = 1.0; t.KeepAvg = false; s.Tables.Add(t);
            return s;
        }

        static string T310CreateFixture(string mode)
        {
            string baseFixture = T304CreateFixture();
            if (baseFixture == null) return null;
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;
            p.Sheets.Clear();
            p.Beatmaps[0].SvLayers.Clear();
            if (mode == "empty")
            {
                SvLayerData lm = new SvLayerData("t310-empty-layer", "T310 Empty", 0, true, SvRuleKind.Restore);
                lm.Bars.Add(new SvBarData("t310-missing-only", lm.Id, "t310-missing-source", 0, 200)
                { RuleOverride = SvRuleKind.Restore });
                p.Beatmaps[0].SvLayers.Add(lm);
            }
            else if (mode == "missing")
            {
                Sheet s = T310Source("T310 Missing Green", "2");
                p.Sheets.Add(s);
                SvLayerData la = new SvLayerData("t310-layer", "T310", 0, true, SvRuleKind.Restore);
                la.Bars.Add(new SvBarData("t310-valid", la.Id, s.Id, 0, 200) { RuleOverride = SvRuleKind.Restore });
                la.Bars.Add(new SvBarData("t310-missing", la.Id, "t310-missing-source", 300, 400)
                { RuleOverride = SvRuleKind.Restore });
                p.Beatmaps[0].SvLayers.Add(la);
            }
            else if (mode == "collision")
            {
                Sheet s2 = T310Source("T310 SV2", "2");
                Sheet s3 = T310Source("T310 SV3", "3");
                p.Sheets.Add(s2); p.Sheets.Add(s3);
                SvLayerData la = new SvLayerData("t310-layer", "T310", 0, true, SvRuleKind.Restore);
                la.Bars.Add(new SvBarData("t310-a", la.Id, s2.Id, 0, 300) { RuleOverride = SvRuleKind.Restore });
                la.Bars.Add(new SvBarData("t310-b", la.Id, s3.Id, 300.0004, 500) { RuleOverride = SvRuleKind.KeepBase });
                p.Beatmaps[0].SvLayers.Add(la);
            }
            else if (mode == "ordinary")
            {
                Sheet s2 = T310Source("T310 SV2", "2");
                Sheet s3 = T310Source("T310 SV3", "3");
                p.Sheets.Add(s2); p.Sheets.Add(s3);
                SvLayerData la = new SvLayerData("t310-layer", "T310", 0, true, SvRuleKind.Restore);
                la.Bars.Add(new SvBarData("t310-a", la.Id, s2.Id, 0, 200) { RuleOverride = SvRuleKind.Restore });
                la.Bars.Add(new SvBarData("t310-b", la.Id, s3.Id, 300.6, 500) { RuleOverride = SvRuleKind.KeepBase });
                p.Beatmaps[0].SvLayers.Add(la);
            }
            else if (mode == "metadata")
            {
                Sheet s2 = T310Source("T310 SV2", "2");
                p.Sheets.Add(s2);
                SvLayerData la = new SvLayerData("t310-layer", "T310", 0, true, SvRuleKind.Restore);
                la.Bars.Add(new SvBarData("t310-a", la.Id, s2.Id, 499.9996, 700) { RuleOverride = SvRuleKind.Restore });
                p.Beatmaps[0].SvLayers.Add(la);
            }
            else // red
            {
                Sheet s2 = T310Source("T310 SV2", "2");
                p.Sheets.Add(s2);
                SvLayerData la = new SvLayerData("t310-layer", "T310", 0, true, SvRuleKind.Restore);
                la.Bars.Add(new SvBarData("t310-a", la.Id, s2.Id, 0, 200) { RuleOverride = SvRuleKind.Restore });
                p.Beatmaps[0].SvLayers.Add(la);
            }
            p.Dirty = false;
            string path = Path.Combine(T310FixtureDir(), "copy_" + mode + "_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static OsuChart T310ChartRed()
        {
            string source = File.ReadAllText(T308SamplePath());
            return OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "100.0004,500,4,2,0,70,1,0",
                "1000,500,4,2,0,70,1,0"
            }));
        }

        static OsuChart T310ChartMetadata()
        {
            string source = File.ReadAllText(T308SamplePath());
            return OsuChart.Parse(T308WithTiming(source, new string[]
            {
                "0,500,4,2,0,70,1,0",
                "500,-200,3,1,2,80,0,1"
            }));
        }

        static T297Ctx T310Context(string fixture, OsuChart chart)
        {
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) return null;
            if (chart != null) c.Pv.SetChart(chart);
            T303Refresh(c, 3000);
            return c;
        }

        static bool T310Click(T297Ctx c, Func<string, bool> confirm, Action<string> writer, out string prompt,
            out int prompts)
        {
            prompt = "";
            int localPrompts = 0;
            string localPrompt = "";
            c.Mf.SvFinalGreenCopyConfirmForTest = delegate(string text)
            {
                localPrompts++;
                localPrompt = text;
                return confirm == null ? true : confirm(text);
            };
            c.Mf.SvFinalGreenCopyWriterForTest = writer;
            c.Mf.CopyFinalGreenLines();
            Application.DoEvents();
            prompts = localPrompts;
            prompt = localPrompt;
            return true;
        }

        static string T310DefaultPlan(T297Ctx c)
        {
            CompositeResult result = c.Pv.LastSvFinalResult;
            SvGreenLineExportResult ex; string err;
            if (result == null || !SvGreenLineExport.TryBuild(result, c.Pv.Chart,
                new SvGreenLineExportOptions(SvGreenLineQuantization.ThreeDecimalHalfUp,
                    SvGreenLineConflictPolicy.LastWinsWarn, true, SvGreenLineAnchorPolicy.ExactAnchor),
                out ex, out err)) return "";
            return ex.Text;
        }

        static string T310FinalReadback(string sourceText, string copyText)
        {
            List<string> lines = new List<string>();
            string[] sourceTiming = T308TimingLines(sourceText);
            for (int i = 0; i < sourceTiming.Length; i++)
            {
                OsuTimingPoint tp;
                if (T308ParseTimingLine(sourceTiming[i], out tp) && tp.Uninherited)
                    lines.Add(sourceTiming[i]);
            }
            if (!string.IsNullOrEmpty(copyText))
                foreach (string line in copyText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                    if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
            return T308WithTiming(sourceText, lines);
        }

        static void T310RunRedAndOrdinary()
        {
            string sourceText = File.ReadAllText(T308SamplePath());
            string redText = T308WithTiming(sourceText, new string[]
            {
                "100.0004,500,4,2,0,70,1,0",
                "1000,500,4,2,0,70,1,0"
            });
            OsuChart chartRed = OsuChart.Parse(redText);
            // Strict red 100.0004 anchor via actual menu.
            string fixture = T310CreateFixture("red");
            T297Ctx c = T310Context(fixture, chartRed);
            if (c != null)
            {
                try
                {
                    int writes = 0; string written = null; string prompt; int prompts;
                    bool clicked = T310Click(c, null, delegate(string text) { writes++; written = text; },
                        out prompt, out prompts);
                    Check("T310 red menu click/write once", clicked && writes == 1
                        && c.Mf.LastSvFinalGreenCopyWrote, c.Mf.LastSvFinalGreenCopyStatus);
                    var menu = (MenuStrip)Field(c.Mf, "_menu", BindingFlags.Instance | BindingFlags.NonPublic);
                    var file = (ToolStripMenuItem)menu.Items[0];
                    bool removed = true;
                    foreach (ToolStripItem action in file.DropDownItems)
                        if (action.Text == "复制最终绿线") removed = false;
                    Check("file menu omits final green copy; pattern output retains select-all copy",
                        removed && ((Button)Field(c.Mf, "_copy", BindingFlags.Instance | BindingFlags.NonPublic)).Text == "全选复制", "");
                    Check("T310 success status copy-only wording",
                        c.Mf.LastSvFinalGreenCopyStatus.IndexOf("已复制", StringComparison.Ordinal) >= 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("到剪贴板", StringComparison.Ordinal) >= 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("完整替换", StringComparison.Ordinal) >= 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("红线保留", StringComparison.Ordinal) >= 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("已修改", StringComparison.Ordinal) < 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("替换谱面", StringComparison.Ordinal) < 0,
                        c.Mf.LastSvFinalGreenCopyStatus);
                    string plan = T310DefaultPlan(c);
                    Check("T310 red uses shared LastSvFinalResult/default options", written == plan
                        && c.Pv.LastSvFinalResult != null && prompts == 0, "");
                    Check("T310 red candidate exact 100.0004 R", T308LineAt(
                        written.Replace("\r\n", "\n").Split('\n'), 100.0004) != null
                        && written.IndexOf("100.0004,-", StringComparison.Ordinal) >= 0, written);
                    string finalText = T310FinalReadback(redText, written);
                    OsuChart finalChart = OsuChart.Parse(finalText);
                    Check("T310 red product readback state2", finalChart != null
                        && T308StateAtChart(finalChart, 100.0004) == 2.0
                        && FindTiming(finalChart, 100.0004, true) != null
                        && FindTiming(finalChart, 100.0004, false) != null,
                        "state=" + (finalChart == null ? "null" : T308StateAtChart(finalChart, 100.0004).ToString("R")));

                    // Ordinary 3-decimal point 300.6 must not become 1ms 301.
                    string fileHash = T310HashFile(fixture);
                    string sampleHash = T310HashFile(T308SamplePath());
                    int undo = c.Undo.Count(c.Project, c.Doc.Id);
                    bool dirty = c.Project.Dirty;
                    string ordFixture = T310CreateFixture("ordinary");
                    T297Ctx oc = T310Context(ordFixture, chartRed);
                    if (oc != null)
                    {
                        try
                        {
                            int undoOrd = oc.Undo.Count(oc.Project, oc.Doc.Id);
                            bool dirtyOrd = oc.Project.Dirty;
                            int ow = 0; string ot = null; string op; int opr;
                            Check("T310 ordinary click", T310Click(oc, null,
                                delegate(string text) { ow++; ot = text; }, out op, out opr)
                                && ow == 1, oc.Mf.LastSvFinalGreenCopyStatus);
                            Check("T310 ordinary 0.001 line", ot != null
                                && T308LineAt(ot.Replace("\r\n", "\n").Split('\n'), 300.6) != null
                                && ot.IndexOf("301,", StringComparison.Ordinal) < 0, ot);
                            // Direct 1ms contrast on same shared result.
                            SvGreenLineExportResult oneMs; string err1;
                            bool oneMsOk = SvGreenLineExport.TryBuild(oc.Pv.LastSvFinalResult, oc.Pv.Chart,
                                new SvGreenLineExportOptions(SvGreenLineQuantization.OneMillisecondRoundAway,
                                    SvGreenLineConflictPolicy.LastWinsWarn, true, SvGreenLineAnchorPolicy.ExactAnchor),
                                out oneMs, out err1);
                            Check("T310 ordinary 1ms contrast 301", oneMsOk && oneMs != null
                                && T308LineAt(oneMs.Lines, 301) != null, err1);
                            Check("T310 ordinary no model/Dirty/Undo", T310HashFile(T308SamplePath()) == sampleHash
                                && oc.Project.Dirty == dirtyOrd
                                && oc.Undo.Count(oc.Project, oc.Doc.Id) == undoOrd, "");
                        }
                        finally { T298Cleanup(oc, ordFixture); }
                    }
                    Check("T310 red no model/file changes", T310HashFile(fixture) == fileHash
                        && T310HashFile(T308SamplePath()) == sampleHash
                        && c.Project.Dirty == dirty && c.Undo.Count(c.Project, c.Doc.Id) == undo, "");
                }
                finally { T298Cleanup(c, fixture); }
            }
        }

        static void T310RunPromptAndFailureMatrix()
        {
            // Collision: production never opens a confirm for pure same-time warning; status
            // reports collision, writer still runs once.
            string fixture = T310CreateFixture("collision");
            T297Ctx c = T310Context(fixture, T310ChartRed());
            if (c != null)
            {
                try
                {
                    int writes = 0; string prompt; int prompts;
                    T310Click(c, delegate(string text) { return false; },
                        delegate(string text) { writes++; }, out prompt, out prompts);
                    Check("T310 collision no prompt/status/write", prompts == 0 && writes == 1
                        && c.Mf.LastSvFinalGreenCopyWrote
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("普通同刻", StringComparison.Ordinal) >= 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("保留最后一条", StringComparison.Ordinal) >= 0
                        && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("丢弃", StringComparison.Ordinal) >= 0,
                        c.Mf.LastSvFinalGreenCopyStatus);
                    Check("T310 collision prompt text absent", string.IsNullOrEmpty(prompt), prompt);

                    // Writer exception -> no success, zero logical write.
                    T297Ctx wc = T310Context(fixture, T310ChartRed());
                    if (wc != null)
                    {
                        try
                        {
                            int throws = 0;
                            T310Click(wc, delegate(string text) { return true; },
                                delegate(string text) { throws++; throw new InvalidOperationException("t310 writer"); },
                                out prompt, out prompts);
                            Check("T310 writer exception no success", throws == 1
                                && !wc.Mf.LastSvFinalGreenCopyWrote
                                && wc.Mf.LastSvFinalGreenCopyStatus.IndexOf("失败", StringComparison.Ordinal) >= 0,
                                wc.Mf.LastSvFinalGreenCopyStatus);
                        }
                        finally { T298Cleanup(wc, null); }
                    }
                }
                finally { T298Cleanup(c, fixture); }
            }

            // Missing + valid green: one prompt, skip summary; cancel/confirm.
            string mf = T310CreateFixture("missing");
            T297Ctx mc = T310Context(mf, T310ChartRed());
            if (mc != null)
            {
                try
                {
                    int mw = 0; string mp; int mpr;
                    T310Click(mc, delegate(string text) { return false; },
                        delegate(string text) { mw++; }, out mp, out mpr);
                    Check("T310 missing prompt once/cancel zero", mpr == 1 && mw == 0
                        && !mc.Mf.LastSvFinalGreenCopyWrote
                        && mc.Mf.LastSvFinalGreenCopyStatus.IndexOf("取消", StringComparison.Ordinal) >= 0,
                        mp);
                    Check("T310 missing prompt full replacement/red", mp.IndexOf("将复制", StringComparison.Ordinal) >= 0
                        && mp.IndexOf("条最终绿线到剪贴板", StringComparison.Ordinal) >= 0
                        && mp.IndexOf("完整替换", StringComparison.Ordinal) >= 0
                        && mp.IndexOf("保留原红线", StringComparison.Ordinal) >= 0
                        && mp.IndexOf("跳过", StringComparison.Ordinal) >= 0, mp);
                    T310Click(mc, delegate(string text) { return true; },
                        delegate(string text) { mw++; }, out mp, out mpr);
                    Check("T310 missing confirm writes once", mpr == 1 && mw == 1
                        && mc.Mf.LastSvFinalGreenCopyWrote, mc.Mf.LastSvFinalGreenCopyStatus);

                    // Confirm-time chart identity change on a prompting fixture -> reject, zero writer.
                    T297Ctx ic = T310Context(mf, T310ChartRed());
                    if (ic != null)
                    {
                        try
                        {
                            int iw = 0;
                            OsuChart changed = OsuChart.Load(T308SamplePath());
                            T310Click(ic, delegate(string text)
                            {
                                ic.Pv.SetChart(changed);
                                return true;
                            }, delegate(string text) { iw++; }, out mp, out mpr);
                            Check("T310 chart identity change zero", iw == 0
                                && !ic.Mf.LastSvFinalGreenCopyWrote
                                && ic.Mf.LastSvFinalGreenCopyStatus.IndexOf("变化", StringComparison.Ordinal) >= 0,
                                ic.Mf.LastSvFinalGreenCopyStatus);
                        }
                        finally { T298Cleanup(ic, null); }
                    }

                    // Result identity change inside confirm -> reject.
                    T297Ctx rc = T310Context(mf, T310ChartRed());
                    if (rc != null)
                    {
                        try
                        {
                            int rw = 0;
                            T310Click(rc, delegate(string text)
                            {
                                rc.Doc.SvUnsupported = true;
                                rc.Pv.SetSvFinalCompositeForHost(rc.Project, rc.Doc);
                                return true;
                            }, delegate(string text) { rw++; }, out mp, out mpr);
                            Check("T310 result identity change zero", rw == 0
                                && !rc.Mf.LastSvFinalGreenCopyWrote, rc.Mf.LastSvFinalGreenCopyStatus);
                        }
                        finally { T298Cleanup(rc, null); }
                    }

                    // Target beatmap identity change inside confirm -> reject.
                    T297Ctx tcTarget = T310Context(mf, T310ChartRed());
                    if (tcTarget != null)
                    {
                        try
                        {
                            int tw = 0;
                            T310Click(tcTarget, delegate(string text)
                            {
                                MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab",
                                    BindingFlags.Instance | BindingFlags.NonPublic);
                                if (dup != null) dup.Invoke(tcTarget.Mf, new object[] { 0 });
                                Application.DoEvents();
                                return true;
                            }, delegate(string text) { tw++; }, out mp, out mpr);
                            Check("T310 target identity change zero", tw == 0
                                && !tcTarget.Mf.LastSvFinalGreenCopyWrote
                                && tcTarget.Mf.LastSvFinalGreenCopyStatus.IndexOf("变化", StringComparison.Ordinal) >= 0,
                                tcTarget.Mf.LastSvFinalGreenCopyStatus);
                        }
                        finally { T298Cleanup(tcTarget, null); }
                    }
                }
                finally { T298Cleanup(mc, mf); }
            }

            // Empty result: no confirm/writer, status explains no green.
            string ef = T310CreateFixture("empty");
            T297Ctx ec = T310Context(ef, T310ChartRed());
            if (ec != null)
            {
                try
                {
                    int ew = 0; string ep; int epr;
                    T310Click(ec, delegate(string text) { return true; },
                        delegate(string text) { ew++; }, out ep, out epr);
                    Check("T310 empty result zero write/no confirm", epr == 0 && ew == 0
                        && !ec.Mf.LastSvFinalGreenCopyWrote
                        && ec.Mf.LastSvFinalGreenCopyStatus.IndexOf("无绿线", StringComparison.Ordinal) >= 0,
                        ec.Mf.LastSvFinalGreenCopyStatus);
                }
                finally { T298Cleanup(ec, ef); }
            }

            // Metadata boundary via actual menu.
            string metaf = T310CreateFixture("metadata");
            T297Ctx metac = T310Context(metaf, T310ChartMetadata());
            if (metac != null)
            {
                try
                {
                    int xw = 0; string xt = null; string xp; int xpr;
                    T310Click(metac, null, delegate(string text) { xw++; xt = text; }, out xp, out xpr);
                    Check("T310 metadata boundary menu line", xw == 1 && xt != null
                        && xt.IndexOf("499.9996,-", StringComparison.Ordinal) >= 0
                        && T308LineAt(xt.Replace("\r\n", "\n").Split('\n'), 500) != null,
                        xt == null ? metac.Mf.LastSvFinalGreenCopyStatus : xt);
                }
                finally { T298Cleanup(metac, metaf); }
            }
        }

        static void T310RunNoWritesAndGuards()
        {
            string fixture = T310CreateFixture("red");
            string fixtureHash = T310HashFile(fixture);
            string sampleHash = T310HashFile(T308SamplePath());
            T297Ctx c = T310Context(fixture, T310ChartRed());
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                int undo = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirty = c.Project.Dirty;
                string prompt; int prompts; int writes = 0;
                T310Click(c, null, delegate(string text) { writes++; }, out prompt, out prompts);
                Check("T310 menu no model/Dirty/Undo/file writes", writes == 1
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo
                    && c.Project.Dirty == dirty
                    && T310HashFile(fixture) == fixtureHash
                    && T310HashFile(T308SamplePath()) == sampleHash, "");
                // No beatmap / no final result guard.
                c.Doc.SvUnsupported = true;
                c.Pv.SetSvFinalCompositeForHost(c.Project, c.Doc);
                int guardW = 0;
                T310Click(c, null, delegate(string text) { guardW++; }, out prompt, out prompts);
                Check("T310 no final result guard zero", guardW == 0
                    && !c.Mf.LastSvFinalGreenCopyWrote
                    && c.Mf.LastSvFinalGreenCopyStatus.IndexOf("暂无最终合成结果", StringComparison.Ordinal) >= 0,
                    c.Mf.LastSvFinalGreenCopyStatus);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T310CleanupTemp()
        {
            string dir = T310FixtureDir();
            try
            {
                if (Directory.Exists(dir))
                {
                    string[] files = Directory.GetFiles(dir, "*.svproj");
                    for (int i = 0; i < files.Length; i++) File.Delete(files[i]);
                    if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
                }
            }
            catch { }
            Check("T310 temp cleanup", !Directory.Exists(dir)
                || Directory.GetFileSystemEntries(dir).Length == 0, dir);
        }

        static void RunSection_85()
        {
            Console.WriteLine("---- 85. S1.4-02 final green copy production ----");
            T310RunRedAndOrdinary();
            T310RunPromptAndFailureMatrix();
            T310RunNoWritesAndGuards();
            T310CleanupTemp();
        }
    }
}
