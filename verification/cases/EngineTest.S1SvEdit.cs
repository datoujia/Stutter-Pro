using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // ==================================================================
        // 67. S1.1-04A：源目录 / 已有 bar 编辑会话 / 生产提交与 Undo 接线
        // ==================================================================
        static void RunSection_67()
        {
            TestSourceCatalog();
            TestSessionCore();
            TestRuleMaterialization();
            TestSessionStaleAndGuards();
            TestSessionSourceGuards();
            TestProductionMainForm();

            Console.WriteLine("---- 67. S1.1-04A source catalog / bar session ----");
        }

        // ------------------------------------------------------------------
        // 67.1 SourcePatternCatalog：只读、主表、空/Invalid/MapCycle/Missing
        // ------------------------------------------------------------------
        static void TestSourceCatalog()
        {
            Doc doc = new Doc();
            Sheet ok = new Sheet("有源");
            PatternTable okMain = new PatternTable("主表");
            okMain.Base = 1.75;
            okMain.Rows.Add(new NormalRow("0.25", "2"));
            okMain.Rows.Add(new NormalRow("0.75", "1"));
            ok.Tables.Add(okMain);
            Sheet empty = new Sheet("空源");
            empty.Tables.Add(new PatternTable("空主表"));
            Sheet bad = new Sheet("坏源");
            PatternTable badTable = new PatternTable("坏主表");
            badTable.Rows.Add(new NormalRow("abc", "2"));
            bad.Tables.Add(badTable);
            Sheet cycle = new Sheet("环源");
            PatternTable cyc = new PatternTable("映射");
            cyc.Kind = TableKind.Mapping;
            cyc.Rows.Add(new MappingRow("映射", "1", "keep", ""));
            cycle.Tables.Add(cyc);
            doc.Sheets.Add(ok);
            doc.Sheets.Add(empty);
            doc.Sheets.Add(bad);
            doc.Sheets.Add(cycle);

            BeatmapDoc target = new BeatmapDoc("目标");
            SvLayerData layer = new SvLayerData("l", "层", 1, true, SvRuleKind.Restore);
            SvBarData missingBar = new SvBarData("b", "l", "ghost-sheet-id", 0, 100);
            missingBar.RuleOverride = SvRuleKind.KeepBase;   // 新 fixture 显式规则
            layer.Bars.Add(missingBar);
            target.SvLayers.Add(layer);
            doc.Beatmaps.Add(target);

            IList<SourcePatternOption> list = SourcePatternCatalog.List(doc, target);
            SourcePatternOption okOption = FindOption(list, ok.Id);
            SourcePatternOption emptyOption = FindOption(list, empty.Id);
            SourcePatternOption badOption = FindOption(list, bad.Id);
            SourcePatternOption cycleOption = FindOption(list, cycle.Id);
            SourcePatternOption missingOption = SourcePatternCatalog.Find(doc, target, "ghost-sheet-id");

            Check("04A catalog: no NOTE still yields main table fragment",
                okOption != null && okOption.Fragment != null
                && okOption.Fragment.Status == PatternFragmentStatus.Ok
                && okOption.Fragment.Segments.Count == 2, okOption == null ? "no option" : okOption.State.ToString());
            Check("04A catalog: main table index/name/base",
                okOption != null && okOption.MainTableIndex == 0
                && okOption.MainTableName == "主表"
                && Math.Abs(okOption.BaseSpeed - 1.75) < 1e-12,
                okOption == null ? "" : okOption.MainTableName + " " + okOption.BaseSpeed.ToString("R", CultureInfo.InvariantCulture));
            Check("04A catalog: empty/Invalid/MapCycle states",
                emptyOption != null && emptyOption.State == SourcePatternState.Empty
                && badOption != null && badOption.State == SourcePatternState.Invalid
                && cycleOption != null && cycleOption.State == SourcePatternState.MapCycle,
                (emptyOption == null ? "?" : emptyOption.State.ToString()) + "/" +
                (badOption == null ? "?" : badOption.State.ToString()) + "/" +
                (cycleOption == null ? "?" : cycleOption.State.ToString()));
            Check("04A catalog: Missing synthesized from existing bar",
                missingOption != null && missingOption.State == SourcePatternState.Missing
                && missingOption.IsMissing && missingOption.Fragment == null,
                missingOption == null ? "no missing" : missingOption.Diagnostic);
            Check("04A catalog: list only actual + missing; no model mutation",
                list.Count == 5 && doc.Sheets.Count == 4 && doc.Beatmaps.Count == 1, list.Count + "/" + doc.Sheets.Count);

            string oldName = ok.Name;
            ok.Name = "改名为有源";
            IList<SourcePatternOption> renamed = SourcePatternCatalog.List(doc, target);
            SourcePatternOption renamedOption = FindOption(renamed, ok.Id);
            Check("04A catalog: rename keeps Id, name display only",
                renamedOption != null && renamedOption.Name == "改名为有源"
                && SourcePatternCatalog.Find(doc, ok.Id) != null,
                oldName + " -> " + (renamedOption == null ? "?" : renamedOption.Name));
            Check("04A catalog: unknown id is null / no name fallback",
                SourcePatternCatalog.Find(doc, target, "不存在") == null
                && SourcePatternCatalog.Find(doc, "有源") == null, "");
        }

        static SourcePatternOption FindOption(IList<SourcePatternOption> list, string id)
        {
            foreach (SourcePatternOption o in list)
                if (o != null && string.Equals(o.SheetId, id, StringComparison.Ordinal)) return o;
            return null;
        }

        // ------------------------------------------------------------------
        // 67.2 Session：既有 bar 移动/改长/换源/删除；候选不 clone 全 Doc
        // ------------------------------------------------------------------
        static void TestSessionCore()
        {
            Doc project = new Doc();
            Sheet source = new Sheet("源");
            PatternTable st = new PatternTable("主");
            st.Base = 1.5;
            st.Rows.Add(new NormalRow("0.25", "2"));
            st.Rows.Add(new NormalRow("0.75", "1"));
            source.Tables.Add(st);
            Sheet emptySource = new Sheet("空源");
            emptySource.Tables.Add(new PatternTable("空主"));
            project.Sheets.Add(source);
            project.Sheets.Add(emptySource);

            BeatmapDoc target = new BeatmapDoc("目标");
            target.ChartPath = "C:\\maps\\target.osu";
            target.PositionMs = 1500;
            target.BeatDivisor = 6;
            target.PlaybackSpeed = 0.7;
            target.ZoomSpanMs = 4000;
            SvLayerData layer = new SvLayerData("L1", "层1", 1, true, SvRuleKind.Restore);
            SvBarData bar = new SvBarData("B1", "L1", source.Id, 0, 100);
            bar.RuleOverride = SvRuleKind.Merge;
            bar.Detached = true;
            bar.Snapshot = new SvDetachedSnapshot(1.5, new List<SvSegmentData> {
                new SvSegmentData(0.5, 2, RowKind.Manual, 1),
                new SvSegmentData(0.5, 1, RowKind.Manual, 2)
            });
            layer.Bars.Add(bar);
            target.SvLayers.Add(layer);
            BeatmapDoc other = new BeatmapDoc("另一页");
            other.Id = Guid.NewGuid().ToString("N");
            project.Beatmaps.Add(target);
            project.Beatmaps.Add(other);

            TestProvider provider = new TestProvider();
            provider.Project = project;
            provider.Current = target;
            SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
            string error;
            Check("04A session: change times accepted", session.ChangeBarTimes("B1", 100, 200, out error), error);
            Check("04A session: candidate does not mutate target before commit",
                target.SvLayers[0].Bars[0].StartMs == 0 && provider.CommitCalls == 0, "");
            Check("04A session: commit once", session.TryCommit(out error), error);
            Check("04A session: commit applies only layer data", provider.CommitCalls == 1
                && target.SvLayers[0].Bars[0].StartMs == 100
                && target.SvLayers[0].Bars[0].EndMs == 200, "");
            Check("04A session: times preserve rule/detached/snapshot",
                target.SvLayers[0].Bars[0].RuleOverride.HasValue
                && target.SvLayers[0].Bars[0].RuleOverride.Value == SvRuleKind.Merge
                && target.SvLayers[0].Bars[0].Detached
                && target.SvLayers[0].Bars[0].Snapshot != null, "");
            Check("04A session: candidate is SvLayers-only shell",
                provider.LastCandidate != null
                && provider.LastCandidate.Id == target.Id
                && provider.LastCandidate.ChartPath == ""
                && provider.LastCandidate.SvLayers.Count == 1, "");
            Check("04A session: committed session cannot change again",
                !session.ChangeBarTimes("B1", 0, 50, out error), error);

            // 换源：Empty 源允许；不存在拒绝；只改 SourceSheetId，不自动脱离。
            SvBarEditSession s2 = new SvBarEditSession(project, target.Id, provider);
            Check("04A session: empty source allowed",
                s2.ChangeSource("B1", emptySource.Id, out error) && s2.TryCommit(out error), error);
            Check("04A session: source changed, still detached",
                target.SvLayers[0].Bars[0].SourceSheetId == emptySource.Id
                && target.SvLayers[0].Bars[0].Detached, "");
            SvBarEditSession s3 = new SvBarEditSession(project, target.Id, provider);
            Check("04A session: missing source rejected without commit",
                !s3.ChangeSource("B1", "ghost", out error)
                && provider.CommitCalls == 2
                && target.SvLayers[0].Bars[0].SourceSheetId == emptySource.Id, error);

            // 删除：删 bar，不删 layer。
            SvBarEditSession s4 = new SvBarEditSession(project, target.Id, provider);
            Check("04A session: delete bar", s4.DeleteBar("B1", out error) && s4.TryCommit(out error), error);
            Check("04A session: delete keeps empty layer", target.SvLayers.Count == 1
                && target.SvLayers[0].Bars.Count == 0, "");

            // 既有缺源尸体：change times 通过，source 不变。
            BeatmapDoc corpseDoc = new BeatmapDoc("尸体");
            SvLayerData corpseLayer = new SvLayerData("CL", "层", 1, true, SvRuleKind.Restore);
            SvBarData ghostBar = new SvBarData("CB", "CL", "ghost", 0, 100);
            ghostBar.RuleOverride = SvRuleKind.KeepBase;   // 新 fixture 显式规则
            corpseLayer.Bars.Add(ghostBar);
            corpseDoc.SvLayers.Add(corpseLayer);
            project.Beatmaps.Add(corpseDoc);
            TestProvider corpseProvider = new TestProvider();
            corpseProvider.Project = project;
            corpseProvider.Current = corpseDoc;
            SvBarEditSession corpseSession = new SvBarEditSession(project, corpseDoc.Id, corpseProvider);
            Check("04A session: missing corpse times allowed",
                corpseSession.ChangeBarTimes("CB", 200, 300, out error)
                && corpseSession.TryCommit(out error)
                && corpseDoc.SvLayers[0].Bars[0].SourceSheetId == "ghost", error);
            Check("04A session: view fields unchanged by edit",
                target.PositionMs == 1500 && target.BeatDivisor == 6
                && Math.Abs(target.PlaybackSpeed - 0.7) < 1e-9
                && Math.Abs(target.ZoomSpanMs - 4000) < 0.5, "");

            // 多 bar 同轨：重叠拒绝且无部分写，首尾相接允许。
            BeatmapDoc multi = new BeatmapDoc("多条");
            SvLayerData ml = new SvLayerData("ML", "层", 1, true, SvRuleKind.Restore);
            SvBarData m1 = new SvBarData("M1", "ML", source.Id, 0, 100);
            m1.RuleOverride = SvRuleKind.KeepBase;   // 新 fixture 显式规则
            ml.Bars.Add(m1);
            SvBarData m2 = new SvBarData("M2", "ML", source.Id, 200, 300);
            m2.RuleOverride = SvRuleKind.KeepBase;   // 新 fixture 显式规则
            ml.Bars.Add(m2);
            multi.SvLayers.Add(ml);
            project.Beatmaps.Add(multi);
            TestProvider multiProvider = new TestProvider();
            multiProvider.Project = project;
            multiProvider.Current = multi;
            SvBarEditSession overlap = new SvBarEditSession(project, multi.Id, multiProvider);
            Check("04A session: overlap candidate builds",
                overlap.ChangeBarTimes("M2", 50, 250, out error), error);
            Check("04A session: overlap rejected atomically",
                !overlap.TryCommit(out error)
                && multi.SvLayers[0].Bars[1].StartMs == 200
                && multi.SvLayers[0].Bars[1].EndMs == 300
                && multi.SvLayers[0].Bars[1].RuleOverride.HasValue
                && multi.SvLayers[0].Bars[1].RuleOverride.Value == SvRuleKind.KeepBase, error);
            SvBarEditSession adjacent = new SvBarEditSession(project, multi.Id, multiProvider);
            Check("04A session: adjacent bars allowed",
                adjacent.ChangeBarTimes("M2", 100, 200, out error)
                && adjacent.TryCommit(out error)
                && multi.SvLayers[0].Bars[1].StartMs == 100, error);
        }

        // ------------------------------------------------------------------
        // 67.2b CR-077：新条显式②、旧 null materialize 旧 effective、跨层保持
        // ------------------------------------------------------------------
        static void TestRuleMaterialization()
        {
            string dir = Path.Combine(Path.GetTempPath(), "s1104rule_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Doc project = new Doc();
                Sheet source = new Sheet("规则源");
                source.Tables.Add(new PatternTable("主"));
                Sheet empty = new Sheet("规则空源");
                empty.Tables.Add(new PatternTable("主"));
                project.Sheets.Add(source);
                project.Sheets.Add(empty);

                BeatmapDoc target = new BeatmapDoc("规则目标");
                SvLayerData layerRestore = new SvLayerData("LR", "旧默认①", 1, true, SvRuleKind.Restore);
                layerRestore.Bars.Add(new SvBarData("A1", "LR", source.Id, 0, 100));       // null
                layerRestore.Bars.Add(new SvBarData("A2", "LR", source.Id, 200, 300));     // null
                layerRestore.Bars.Add(new SvBarData("A3", "LR", source.Id, 800, 900));     // untouched null
                SvLayerData layerMerge = new SvLayerData("LM", "旧默认③", 2, true, SvRuleKind.Merge);
                layerMerge.Bars.Add(new SvBarData("B1", "LM", source.Id, 400, 500));       // null
                target.SvLayers.Add(layerRestore);
                target.SvLayers.Add(layerMerge);
                project.Beatmaps.Add(target);
                TestProvider provider = new TestProvider();
                provider.Project = project;
                provider.Current = target;
                string error;

                // 旧 null + 默认①：移动/改长后 materialize ①，不是强制②。
                SvBarEditSession times = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: legacy Restore change times",
                    times.ChangeBarTimes("A1", 10, 110, out error) && times.TryCommit(out error), error);
                SvBarData a1 = FindBar(target, "A1");
                Check("04A rule: materialized old Restore (not KeepBase)",
                    a1 != null && a1.RuleOverride.HasValue && a1.RuleOverride.Value == SvRuleKind.Restore,
                    a1 == null || !a1.RuleOverride.HasValue ? "null" : a1.RuleOverride.Value.ToString());

                // 旧 null + 默认①：换源后 materialize ①。
                SvBarEditSession src = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: legacy source change",
                    src.ChangeSource("A2", empty.Id, out error) && src.TryCommit(out error), error);
                SvBarData a2 = FindBar(target, "A2");
                Check("04A rule: source change keeps effective Restore",
                    a2 != null && a2.RuleOverride.HasValue && a2.RuleOverride.Value == SvRuleKind.Restore,
                    a2 == null || !a2.RuleOverride.HasValue ? "null" : a2.RuleOverride.Value.ToString());

                // 旧 null + 原层默认③：跨层到默认①层，规则仍取原 effective ③。
                SvBarEditSession move = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: move across layer",
                    move.MoveBarToLayer("B1", "LR", out error) && move.TryCommit(out error), error);
                SvBarData b1 = FindBar(target, "B1");
                Check("04A rule: cross-layer materializes old Merge",
                    b1 != null && b1.LayerId == "LR" && b1.RuleOverride.HasValue
                    && b1.RuleOverride.Value == SvRuleKind.Merge,
                    b1 == null ? "missing" : b1.LayerId + "/" + (b1.RuleOverride.HasValue ? b1.RuleOverride.Value.ToString() : "null"));
                Check("04A rule: target layer default unchanged",
                    layerRestore.DefaultRule == SvRuleKind.Restore
                    && layerMerge.DefaultRule == SvRuleKind.Merge, "");

                // 新条由调用方显式传②；不自动建 layer、不继承 layer.DefaultRule。
                int layersBefore = target.SvLayers.Count;
                SvBarEditSession add = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: add bar missing layer rejected",
                    !add.AddBar("no-such-layer", source.Id, 600, 700, SvRuleKind.KeepBase, out error)
                    && target.SvLayers.Count == layersBefore, error);
                SvBarEditSession add2 = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: add bar explicit KeepBase",
                    add2.AddBar("LR", source.Id, 600, 700, SvRuleKind.KeepBase, out error)
                    && add2.TryCommit(out error), error);
                SvBarData added = FindBarAt(target, "LR", 600);
                Check("04A rule: new bar always KeepBase under Restore layer",
                    added != null && added.RuleOverride.HasValue
                    && added.RuleOverride.Value == SvRuleKind.KeepBase
                    && target.SvLayers.Count == layersBefore, added == null ? "missing" : added.RuleOverride.Value.ToString());

                // 新条在旧默认③层也必须显式②，不继承 layer.DefaultRule。
                SvBarEditSession addMerge = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: add bar under Merge layer",
                    addMerge.AddBar("LM", source.Id, 1000, 1100, SvRuleKind.KeepBase, out error)
                    && addMerge.TryCommit(out error), error);
                SvBarData addedMerge = FindBarAt(target, "LM", 1000);
                Check("04A rule: new bar ignores legacy Merge",
                    addedMerge != null && addedMerge.RuleOverride.HasValue
                    && addedMerge.RuleOverride.Value == SvRuleKind.KeepBase
                    && layerMerge.DefaultRule == SvRuleKind.Merge,
                    addedMerge == null ? "missing" : addedMerge.RuleOverride.Value.ToString());

                // 新条初始规则只允许②；①/③必须拒绝且不写候选。
                int barsBeforeBadRules = layerRestore.Bars.Count;
                SvBarEditSession badRestore = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: AddBar Restore rejected",
                    !badRestore.AddBar("LR", source.Id, 1200, 1300, SvRuleKind.Restore, out error),
                    error);
                SvBarEditSession badMerge = new SvBarEditSession(project, target.Id, provider);
                Check("04A rule: AddBar Merge rejected",
                    !badMerge.AddBar("LR", source.Id, 1200, 1300, SvRuleKind.Merge, out error)
                    && layerRestore.Bars.Count == barsBeforeBadRules, error);

                SvBarData untouched = FindBar(target, "A3");
                Check("04A rule: untouched old bar remains null",
                    untouched != null && !untouched.RuleOverride.HasValue, "");
                Check("04A rule: layer defaults not rewritten",
                    layerRestore.DefaultRule == SvRuleKind.Restore
                    && layerMerge.DefaultRule == SvRuleKind.Merge, "");

                // 保存格式不变：显式/未触碰规则往返；不出现新 key。
                string path = Path.Combine(dir, "rules.svproj");
                ProjectFile.Save(project, path);
                string text = File.ReadAllText(path, Encoding.UTF8);
                Check("04A rule: no new format key",
                    text.IndexOf("bmpsvrule", StringComparison.Ordinal) < 0
                    && text.IndexOf("bmpsv=6", StringComparison.Ordinal) >= 0, "");
                Doc loaded = ProjectFile.Load(path);
                BeatmapDoc loadedTarget = loaded.FindBeatmapById(target.Id);
                SvBarData loadedA1 = FindBar(loadedTarget, "A1");
                SvBarData loadedA3 = FindBar(loadedTarget, "A3");
                SvBarData loadedAdded = FindBarAt(loadedTarget, "LR", 600);
                Check("04A rule: save/load keeps explicit and untouched",
                    loadedA1 != null && loadedA1.RuleOverride.HasValue
                    && loadedA1.RuleOverride.Value == SvRuleKind.Restore
                    && loadedA3 != null && !loadedA3.RuleOverride.HasValue
                    && loadedAdded != null && loadedAdded.RuleOverride.HasValue
                    && loadedAdded.RuleOverride.Value == SvRuleKind.KeepBase, "");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        static string FindSample4K()
        {
            return SampleChartPath;
        }

        static SvBarData FindBar(BeatmapDoc doc, string barId)
        {
            if (doc == null || doc.SvLayers == null) return null;
            foreach (SvLayerData layer in doc.SvLayers)
            {
                if (layer == null || layer.Bars == null) continue;
                foreach (SvBarData bar in layer.Bars)
                    if (bar != null && string.Equals(bar.Id, barId, StringComparison.Ordinal)) return bar;
            }
            return null;
        }

        static SvBarData FindBarAt(BeatmapDoc doc, string layerId, double startMs)
        {
            if (doc == null || doc.SvLayers == null) return null;
            foreach (SvLayerData layer in doc.SvLayers)
            {
                if (layer == null || layer.Bars == null || !string.Equals(layer.Id, layerId, StringComparison.Ordinal)) continue;
                foreach (SvBarData bar in layer.Bars)
                    if (bar != null && Math.Abs(bar.StartMs - startMs) < 1e-9) return bar;
            }
            return null;
        }

        static void TestSessionStaleAndGuards()
        {
            Doc project = new Doc();
            Sheet source = new Sheet("源");
            source.Tables.Add(new PatternTable("主"));
            project.Sheets.Add(source);
            BeatmapDoc target = new BeatmapDoc("目标");
            target.ChartPath = "C:\\maps\\same.osu";
            SvLayerData layer = new SvLayerData("L", "层", 1, true, SvRuleKind.Restore);
            SvBarData staleBar = new SvBarData("B", "L", source.Id, 0, 100);
            staleBar.RuleOverride = SvRuleKind.KeepBase;   // 新 fixture 显式规则
            layer.Bars.Add(staleBar);
            target.SvLayers.Add(layer);
            BeatmapDoc other = new BeatmapDoc("其他");
            other.ChartPath = target.ChartPath;
            project.Beatmaps.Add(target);
            project.Beatmaps.Add(other);
            Check("04A session: same path keeps distinct BeatmapDoc ids",
                target.Id != other.Id
                && string.Equals(target.ChartPath, other.ChartPath, StringComparison.OrdinalIgnoreCase), "");
            TestProvider provider = new TestProvider();
            provider.Project = project;
            provider.Current = target;
            SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
            string error;

            // 切页签：provider 当前目标变化 → 拒绝。
            provider.Current = other;
            Check("04A session: tab switch stale rejected",
                !session.ChangeBarTimes("B", 0, 50, out error) && provider.CommitCalls == 0, error);
            provider.Current = target;

            // 外部修改 baseline → 拒绝。
            target.SvLayers[0].Bars[0].StartMs = 500;
            Check("04A session: external edit stale rejected",
                !session.ChangeBarTimes("B", 0, 50, out error) && provider.CommitCalls == 0, error);

            // Unsupported 只读。
            target.SvUnsupported = true;
            SvBarEditSession unsupported = new SvBarEditSession(project, target.Id, provider);
            Check("04A session: unsupported rejected",
                !unsupported.ChangeBarTimes("B", 0, 50, out error) && provider.CommitCalls == 0, error);
            target.SvUnsupported = false;

            // 项目切换 → 拒绝。
            provider.Project = new Doc();
            Check("04A session: project switch stale rejected",
                !session.ChangeBarTimes("B", 0, 50, out error) && provider.CommitCalls == 0, error);
            provider.Project = project;

            // target 不存在 / 空 targetId。
            SvBarEditSession missing = new SvBarEditSession(project, "missing-id", provider);
            Check("04A session: unknown target rejected",
                !missing.ChangeBarTimes("B", 0, 50, out error), error);
            SvBarEditSession noId = new SvBarEditSession(project, "", provider);
            Check("04A session: empty target id rejected",
                !noId.ChangeBarTimes("B", 0, 50, out error), error);

            // 无效时间/重叠/不存在 bar。
            provider.Current = target;
            target.SvLayers[0].Bars[0].StartMs = 0;
            SvBarEditSession times = new SvBarEditSession(project, target.Id, provider);
            Check("04A session: invalid times rejected",
                !times.ChangeBarTimes("B", 100, 100, out error)
                && !times.ChangeBarTimes("B", -1, 10, out error)
                && !times.ChangeBarTimes("missing-bar", 0, 10, out error), error);

            SvBarEditSession identity = new SvBarEditSession(project, target.Id, provider);
            Check("04A session: replacement draft starts", identity.ChangeBarTimes("B", 10, 110, out error), error);
            BeatmapDoc replacement = target.Clone(target.Name);
            replacement.Id = target.Id;
            project.Beatmaps[0] = replacement;
            provider.Current = replacement;
            Check("04A session: same Id same data replacement rejected",
                !identity.TryCommit(out error) && !identity.TryUndo() && provider.UndoCalls == 0, error);
            project.Beatmaps[0] = target;
            provider.Current = target;
            SvBarEditSession projectOnly = new SvBarEditSession(project, target.Id, provider);
            provider.Project = new Doc();
            Check("04A session: clean baseline project switch rejected",
                !projectOnly.ChangeBarTimes("B", 10, 110, out error) && !projectOnly.TryUndo()
                && provider.UndoCalls == 0, error);
            provider.Project = project;
        }

        static void TestSessionSourceGuards()
        {
            Doc project = new Doc();
            Sheet source = new Sheet("good");
            source.Tables.Add(new PatternTable("main"));
            source.Tables[0].Rows.Add(new NormalRow("1", "2"));
            Sheet bad = new Sheet("bad");
            bad.Tables.Add(new PatternTable("main"));
            bad.Tables[0].Rows.Add(new NormalRow("abc", "2"));
            Sheet cycle = new Sheet("cycle");
            PatternTable map = new PatternTable("cycle");
            map.Kind = TableKind.Mapping;
            map.Rows.Add(new MappingRow("cycle", "1", "keep", ""));
            cycle.Tables.Add(map);
            Sheet empty = new Sheet("empty");
            empty.Tables.Add(new PatternTable("main"));
            project.Sheets.Add(source); project.Sheets.Add(bad); project.Sheets.Add(cycle); project.Sheets.Add(empty);
            BeatmapDoc target = new BeatmapDoc("target");
            SvLayerData layer = new SvLayerData("L", "L", 1, true, SvRuleKind.Restore);
            SvBarData bar = new SvBarData("B", "L", bad.Id, 0, 100);
            bar.RuleOverride = SvRuleKind.KeepBase;
            layer.Bars.Add(bar); target.SvLayers.Add(layer); project.Beatmaps.Add(target);
            TestProvider provider = new TestProvider(); provider.Project = project; provider.Current = target;
            string error;
            foreach (Sheet invalid in new Sheet[] { bad, cycle })
            {
                SvBarEditSession reject = new SvBarEditSession(project, target.Id, provider);
                string diagnostic = SourcePatternCatalog.Find(project, invalid.Id).Diagnostic;
                Check("04A source guard: invalid AddBar diagnostic " + invalid.Name,
                    !reject.AddBar("L", invalid.Id, 200, 300, SvRuleKind.KeepBase, out error)
                    && error.Contains(diagnostic) && error.Contains(invalid == bad ? "Invalid" : "MapCycle"), error);
                Check("04A source guard: invalid ChangeSource diagnostic " + invalid.Name,
                    !reject.ChangeSource("B", invalid.Id, out error) && error.Contains(diagnostic), error);
            }
            SvBarEditSession unrelated = new SvBarEditSession(project, target.Id, provider);
            Check("04A source guard: existing invalid source can move",
                unrelated.ChangeBarTimes("B", 10, 110, out error) && unrelated.TryCommit(out error), error);
            SvBarEditSession selected = new SvBarEditSession(project, target.Id, provider);
            Check("04A source guard: no NOTE source selected", selected.ChangeSource("B", source.Id, out error), error);
            source.Tables[0].Rows.Clear(); source.Tables[0].Rows.Add(new NormalRow("abc", "2"));
            Check("04A source guard: source invalidated before commit rejected",
                !selected.TryCommit(out error) && target.SvLayers[0].Bars[0].SourceSheetId == bad.Id, error);
            source.Tables[0].Rows.Clear(); source.Tables[0].Rows.Add(new NormalRow("1", "3"));
            Check("04A source guard: valid live source change allowed", selected.TryCommit(out error), error);
            SvBarEditSession add = new SvBarEditSession(project, target.Id, provider);
            Check("04A source guard: Empty new bar allowed",
                add.AddBar("L", empty.Id, 200, 300, SvRuleKind.KeepBase, out error) && add.TryCommit(out error), error);
            SvBarEditSession addInvalidated = new SvBarEditSession(project, target.Id, provider);
            Check("04A source guard: valid new bar selected",
                addInvalidated.AddBar("L", source.Id, 400, 500, SvRuleKind.KeepBase, out error), error);
            source.Tables[0].Base = double.NaN;
            Check("04A source guard: new source invalidated before commit rejected",
                !addInvalidated.TryCommit(out error) && target.SvLayers[0].Bars.Count == 2, error);
            SvBarEditSession delete = new SvBarEditSession(project, target.Id, provider);
            Check("04A source guard: invalid existing source can delete",
                delete.DeleteBar("B", out error) && delete.TryCommit(out error), error);
        }

        // ------------------------------------------------------------------
        // 67.4 真实 MainForm.TryCommitBeatmapEdit / TryUndoBeatmapEdit 委托
        // ------------------------------------------------------------------
        static void TestProductionMainForm()
        {
            string sample = FindSample4K();
            if (string.IsNullOrEmpty(sample))
            {
                Check("04A production: sample_4k fixture exists", false, "tests/sample_4k.osu not found");
                return;
            }
            string dataDir = Path.Combine(Path.GetTempPath(), "s1104data_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dataDir);
            string oldData = Environment.GetEnvironmentVariable("SP_DATA");
            Environment.SetEnvironmentVariable("SP_DATA", dataDir);
            MainForm mf = null;
            try
            {
                mf = new MainForm();   // 不 Show：不启动可见窗口
                mf.SwitchView(MainForm.EditorView.Beatmap);
                MethodInfo load = typeof(MainForm).GetMethod("LoadBeatmapFile",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                bool loaded = (bool)load.Invoke(mf, new object[] { sample });
                Check("04A production: sample chart loaded", loaded, "");
                if (!loaded) return;

                BeatmapDoc target = mf.CurrentBeatmapDoc();
                Check("04A production: current beatmap doc exists", target != null, "");
                if (target == null) return;
                Doc project = (Doc)typeof(MainForm).GetProperty("Current",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mf, null);
                Check("04A production: current project exists", project != null, "");
                if (project == null) return;

                Sheet emptySource = new Sheet("生产空源");
                emptySource.Tables.Add(new PatternTable("主"));
                project.Sheets.Add(emptySource);
                Sheet source = new Sheet("生产源");
                PatternTable st = new PatternTable("主");
                st.Rows.Add(new NormalRow("1", "1"));
                source.Tables.Add(st);
                project.Sheets.Add(source);

                target.ChartPath = sample;
                target.PositionMs = 1500;
                target.BeatDivisor = 6;
                target.PlaybackSpeed = 0.7;
                target.ZoomSpanMs = 4000;
                SvLayerData layer = new SvLayerData("PL", "生产层", 1, true, SvRuleKind.Restore);
                SvBarData bar = new SvBarData("PB", "PL", source.Id, 0, 100);
                bar.RuleOverride = SvRuleKind.Merge;   // CR-077：新 fixture 显式规则
                layer.Bars.Add(bar);
                target.SvLayers.Clear();
                target.SvLayers.Add(layer);

                MainFormSvProvider provider = new MainFormSvProvider(mf);
                string error;
                SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
                Check("04A production: change times accepted",
                    session.ChangeBarTimes("PB", 100, 200, out error), error);
                Check("04A production: commit via MainForm",
                    session.TryCommit(out error), error);
                Check("04A production: target changed, view unchanged",
                    target.SvLayers[0].Bars[0].StartMs == 100
                    && target.SvLayers[0].Bars[0].EndMs == 200
                    && target.PositionMs == 1500 && target.BeatDivisor == 6
                    && Math.Abs(target.PlaybackSpeed - 0.7) < 1e-9
                    && Math.Abs(target.ZoomSpanMs - 4000) < 0.5, error);

                Check("04A production: MainForm undo available", mf.TryUndoBeatmapEdit(), "");
                Check("04A production: undo restores layers, keeps view",
                    target.SvLayers[0].Bars[0].StartMs == 0
                    && target.SvLayers[0].Bars[0].EndMs == 100
                    && target.PositionMs == 1500 && target.BeatDivisor == 6
                    && Math.Abs(target.PlaybackSpeed - 0.7) < 1e-9
                    && Math.Abs(target.ZoomSpanMs - 4000) < 0.5, "");

                TestProductionSessionIdentity(mf, project, target, provider, sample);

                // 换到 Empty 源；不自动脱离；只改 SourceSheetId。
                SvBarEditSession srcSession = new SvBarEditSession(project, target.Id, provider);
                Check("04A production: change to empty source",
                    srcSession.ChangeSource("PB", emptySource.Id, out error)
                    && srcSession.TryCommit(out error)
                    && target.SvLayers[0].Bars[0].SourceSheetId == emptySource.Id, error);

                // 新选缺源拒绝，target 不变，不另造 Undo。
                SvBarEditSession badSource = new SvBarEditSession(project, target.Id, provider);
                Check("04A production: missing source rejected",
                    !badSource.ChangeSource("PB", "no-such-sheet-id", out error)
                    && target.SvLayers[0].Bars[0].SourceSheetId == emptySource.Id, error);

                // Unsupported 文档拒绝编辑。
                target.SvUnsupported = true;
                SvBarEditSession ro = new SvBarEditSession(project, target.Id, provider);
                Check("04A production: unsupported doc read-only",
                    !ro.ChangeBarTimes("PB", 0, 10, out error), error);
                target.SvUnsupported = false;

                // 真实生产失败提交：不写 target、不入 Undo、不标 Dirty。
                while (mf.TryUndoBeatmapEdit()) { }
                target.SvLayers.Clear();
                SvLayerData failLayer = new SvLayerData("FL", "失败层", 1, true, SvRuleKind.Restore);
                SvBarData f1 = new SvBarData("F1", "FL", source.Id, 0, 100);
                f1.RuleOverride = SvRuleKind.KeepBase;
                failLayer.Bars.Add(f1);
                SvBarData f2 = new SvBarData("F2", "FL", source.Id, 200, 300);
                f2.RuleOverride = SvRuleKind.KeepBase;
                failLayer.Bars.Add(f2);
                target.SvLayers.Add(failLayer);
                project.Dirty = false;
                SvBarEditSession failSession = new SvBarEditSession(project, target.Id, provider);
                Check("04A production: overlap candidate accepted",
                    failSession.ChangeBarTimes("F2", 50, 250, out error), error);
                Check("04A production: overlap commit rejected",
                    !failSession.TryCommit(out error) && !string.IsNullOrEmpty(error), error);
                Check("04A production: failed commit no partial target",
                    target.SvLayers[0].Bars[1].StartMs == 200
                    && target.SvLayers[0].Bars[1].EndMs == 300, "");
                Check("04A production: failed commit not dirty / no Undo",
                    !project.Dirty && !mf.TryUndoBeatmapEdit(), "");

                Check("04A production: failed edit preserves redo", mf.TransferBeatmapHistory(true, null), "");
            }
            catch (Exception ex)
            {
                Check("04A production: no exception", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                try { if (mf != null) mf.Dispose(); } catch { }
                Environment.SetEnvironmentVariable("SP_DATA", oldData);
                try { if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true); } catch { }
            }
        }

        static void TestProductionSessionIdentity(MainForm mf, Doc project, BeatmapDoc target,
            MainFormSvProvider provider, string sample)
        {
            BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            MethodInfo duplicate = typeof(MainForm).GetMethod("DuplicateBeatmapTab", flags);
            MethodInfo switchTab = typeof(MainForm).GetMethod("SwitchBeatmapTab", flags);
            MethodInfo switchProject = typeof(MainForm).GetMethod("SwitchDoc", flags);
            string error;
            SvBarEditSession first = new SvBarEditSession(project, target.Id, provider);
            Check("04A production guard: first history", first.ChangeBarTimes("PB", 10, 110, out error)
                && first.TryCommit(out error), error);
            SvBarEditSession second = new SvBarEditSession(project, target.Id, provider);
            Check("04A production guard: second history", second.ChangeBarTimes("PB", 20, 120, out error)
                && second.TryCommit(out error), error);
            duplicate.Invoke(mf, new object[] { 0 });
            BeatmapDoc other = mf.CurrentBeatmapDoc();
            SvBarEditSession otherSession = new SvBarEditSession(project, other.Id, provider);
            Check("04A production guard: other tab has history", other != target
                && otherSession.ChangeBarTimes("PB", 30, 130, out error) && otherSession.TryCommit(out error), error);
            Check("04A production guard: old session cannot Undo other tab", !second.TryUndo()
                && target.SvLayers[0].Bars[0].StartMs == 20 && other.SvLayers[0].Bars[0].StartMs == 30, "");
            Check("04A production guard: other tab history retained", otherSession.TryUndo()
                && other.SvLayers[0].Bars[0].StartMs == 20, "");

            List<Doc> docs = (List<Doc>)typeof(MainForm).GetField("_docs", flags).GetValue(mf);
            Doc different = (Doc)typeof(MainForm).GetMethod("MakeDoc", flags).Invoke(mf, null);
            docs.Add(different);
            typeof(MainForm).GetMethod("RefreshDocTabs", flags).Invoke(mf, null);
            switchProject.Invoke(mf, new object[] { docs.Count - 1 });
            typeof(MainForm).GetMethod("LoadBeatmapFile", flags | BindingFlags.Public).Invoke(mf, new object[] { sample });
            BeatmapDoc foreign = mf.CurrentBeatmapDoc();
            Sheet foreignSource = new Sheet("foreign"); foreignSource.Tables.Add(new PatternTable("main"));
            different.Sheets.Add(foreignSource);
            SvLayerData foreignLayer = target.SvLayers[0].Clone();
            foreignLayer.Bars[0].SourceSheetId = foreignSource.Id;
            foreign.SvLayers.Clear();
            foreign.SvLayers.Add(foreignLayer);
            SvBarEditSession foreignSession = new SvBarEditSession(different, foreign.Id, provider);
            Check("04A production guard: other project has history",
                foreignSession.ChangeBarTimes("PB", 40, 140, out error) && foreignSession.TryCommit(out error), error);
            Check("04A production guard: old session cannot Undo other project", !second.TryUndo()
                && target.SvLayers[0].Bars[0].StartMs == 20 && foreign.SvLayers[0].Bars[0].StartMs == 40, "");
            Check("04A production guard: other project history retained", foreignSession.TryUndo()
                && foreign.SvLayers[0].Bars[0].StartMs == 20, "");
            switchProject.Invoke(mf, new object[] { 0 });
            switchTab.Invoke(mf, new object[] { 0 });
            target.SvUnsupported = true;
            Check("04A production guard: Unsupported Undo retains history", !second.TryUndo()
                && target.SvLayers[0].Bars[0].StartMs == 20, "");
            target.SvUnsupported = false;
            Check("04A production guard: same session first Undo", second.TryUndo()
                && target.SvLayers[0].Bars[0].StartMs == 10, "");
            Check("04A production guard: same session consecutive Undo", second.TryUndo()
                && target.SvLayers[0].Bars[0].StartMs == 0, "");
            Check("04A production guard: history exhausted", !second.TryUndo(), "");
        }
    }

    /// <summary>测试用生产 provider：真实 MainForm 的公开/内部生产 API。</summary>
    sealed class MainFormSvProvider : ISvBarEditProvider
    {
        readonly MainForm _mf;
        public MainFormSvProvider(MainForm mf) { _mf = mf; }
        public Doc Project
        {
            get
            {
                return (Doc)typeof(MainForm).GetProperty("Current",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_mf, null);
            }
        }
        public BeatmapDoc CurrentBeatmap { get { return _mf.CurrentBeatmapDoc(); } }
        public bool TryCommit(BeatmapDoc candidate, out string error)
        {
            return _mf.TryCommitBeatmapEdit(candidate, out error);
        }
        public bool TryUndo() { return _mf.TryUndoBeatmapEdit(); }
    }

    /// <summary>测试用隔离 provider：用 BeatmapEditCommit 校验并应用，但不保存 Undo。</summary>
    sealed class TestProvider : ISvBarEditProvider
    {
        public Doc Project;
        public BeatmapDoc Current;
        public int CommitCalls;
        public int UndoCalls;
        public BeatmapDoc LastCandidate;

        public Doc ProjectValue { get { return Project; } }
        Doc ISvBarEditProvider.Project { get { return Project; } }
        BeatmapDoc ISvBarEditProvider.CurrentBeatmap { get { return Current; } }
        bool ISvBarEditProvider.TryCommit(BeatmapDoc candidate, out string error)
        {
            CommitCalls++;
            LastCandidate = candidate;
            if (candidate == null) { error = "candidate null"; return false; }
            BeatmapDoc applied;
            bool ok = BeatmapEditCommit.TryCommitForEdit(Project, Current, candidate, out applied, out error);
            if (!ok) return false;
            Current.SvLayers = CloneLayers(applied.SvLayers);
            return true;
        }
        bool ISvBarEditProvider.TryUndo()
        {
            UndoCalls++;
            return false;
        }
        static List<SvLayerData> CloneLayers(List<SvLayerData> source)
        {
            List<SvLayerData> list = new List<SvLayerData>();
            if (source == null) return list;
            foreach (SvLayerData layer in source)
                list.Add(layer == null ? null : layer.Clone());
            return list;
        }
    }
}
