using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    static partial class EngineTest
    {
        static Sheet SnapshotSheet(string name)
        {
            Sheet s = new Sheet(name);
            return s;
        }

        static PatternTable NormalTable(string name, params string[] pairs)
        {
            PatternTable t = new PatternTable(name);
            t.Base = 1.0;
            t.KeepAvg = false;
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                t.Rows.Add(new NormalRow(pairs[i], pairs[i + 1]));
            return t;
        }

        static PatternTable MappingTable(string name, params string[] triples)
        {
            PatternTable t = new PatternTable(name);
            t.Kind = TableKind.Mapping;
            t.Base = 1.0;
            for (int i = 0; i + 2 < triples.Length; i += 3)
                t.Rows.Add(new MappingRow(triples[i], triples[i + 1], triples[i + 2], ""));
            return t;
        }

        static double SumSegments(PatternFragmentSnapshot snap)
        {
            double sum = 0;
            foreach (PatternFragmentRow r in snap.Segments) sum += r.Ratio;
            return sum;
        }

        static void RunSection_62()
        {
            // ---- 62. S1.1-01 纯主表片段快照 / 数据模型 ----

            // 即使映射行有效，图案整体的非法基准速度也必须阻止成功快照。
            foreach (double invalidBase in new double[] { 0, -1, double.NaN, double.PositiveInfinity })
            {
                Sheet invalidBaseSheet = SnapshotSheet("InvalidBase");
                PatternTable invalidBaseMap = MappingTable("主", "源", "1", "keep");
                invalidBaseMap.Base = invalidBase;
                invalidBaseSheet.Tables.Add(invalidBaseMap);
                invalidBaseSheet.Tables.Add(NormalTable("源", "1", "2"));
                PatternFragmentSnapshot invalidBaseResult = PatternSnapshot.Capture(invalidBaseSheet);
                Check("snap: mapping invalid base rejected " + invalidBase.ToString("R", CultureInfo.InvariantCulture),
                    invalidBaseResult.Status == PatternFragmentStatus.Invalid &&
                    invalidBaseResult.Segments.Count == 0 && invalidBaseResult.Diagnostic.Length > 0,
                    invalidBaseResult.Status + " " + invalidBaseResult.Diagnostic);
            }

            // 非空非法普通表：必须 Invalid，不能吞成 Empty；空白占位仍 Empty。
            Sheet sBad = SnapshotSheet("BadNormal");
            PatternTable bad = NormalTable("数据表 1", "abc", "2");
            bad.KeepAvg = false;
            sBad.Tables.Add(bad);
            PatternFragmentSnapshot snapBad = PatternSnapshot.Capture(sBad);
            Check("snap: nonempty bad normal invalid", snapBad.Status == PatternFragmentStatus.Invalid, snapBad.Status + " " + snapBad.Diagnostic);
            Sheet sNaN = SnapshotSheet("NaN");
            sNaN.Tables.Add(NormalTable("数据表 1", "NaN", "2"));
            Check("snap: NaN normal invalid", PatternSnapshot.Capture(sNaN).Status == PatternFragmentStatus.Invalid, "");
            Sheet sInf = SnapshotSheet("Inf");
            sInf.Tables.Add(NormalTable("数据表 1", "Infinity", "2"));
            Check("snap: Infinity normal invalid", PatternSnapshot.Capture(sInf).Status == PatternFragmentStatus.Invalid, "");
            Sheet sOneCell = SnapshotSheet("OneCell");
            sOneCell.Tables.Add(NormalTable("数据表 1", "0.5", ""));
            Check("snap: single-cell normal invalid", PatternSnapshot.Capture(sOneCell).Status == PatternFragmentStatus.Invalid, "");
            Sheet sBlankRow = SnapshotSheet("BlankRow");
            PatternTable blankTable = new PatternTable("数据表 1");
            blankTable.Rows.Add(new NormalRow("", ""));
            sBlankRow.Tables.Add(blankTable);
            Check("snap: blank placeholder empty", PatternSnapshot.Capture(sBlankRow).Status == PatternFragmentStatus.Empty, "");

            // 映射表空占位行：Empty，不是 Missing。
            Sheet sEmptyMap = SnapshotSheet("EmptyMap");
            PatternTable emptyMap = MappingTable("主", "", "", "keep");
            sEmptyMap.Tables.Add(emptyMap);
            Check("snap: empty mapping placeholder empty", PatternSnapshot.Capture(sEmptyMap).Status == PatternFragmentStatus.Empty,
                PatternSnapshot.Capture(sEmptyMap).Diagnostic);
            Sheet sCleanMap = SnapshotSheet("CleanMap");
            sCleanMap.Tables.Add(MappingTable("主"));
            Check("snap: clean empty mapping empty", PatternSnapshot.Capture(sCleanMap).Status == PatternFragmentStatus.Empty,
                PatternSnapshot.Capture(sCleanMap).Diagnostic);

            // 映射源第二补齐：必须用引擎实际求解后的长度（不是存表旧值）。
            Sheet sStale = SnapshotSheet("Stale");
            PatternTable staleSrc = NormalTable("源", "0.2", "2");
            staleSrc.KeepAvg = true;
            staleSrc.LastAutoSv = 1.0;
            staleSrc.Rows.Add(new NormalRow("0.1", "0.5", true));
            PatternTable staleMap = MappingTable("主", "源", "2", "keep");
            sStale.Tables.Add(staleMap);
            sStale.Tables.Add(staleSrc);
            PatternFragmentSnapshot staleMain = PatternSnapshot.Capture(sStale);
            Sheet staleSrcSheet = SnapshotSheet("StaleSrc");
            staleSrcSheet.Tables.Add(staleSrc);
            PatternFragmentSnapshot staleSrcSnap = PatternSnapshot.Capture(staleSrcSheet);
            Check("snap: second-fill solved length", staleMain.Status == PatternFragmentStatus.Ok
                && staleMain.Rows.Count == 1
                && Math.Abs(staleMain.Rows[0].Ratio - staleSrcSnap.Rows[1].Ratio) < 1e-9,
                "main=" + (staleMain.Rows.Count > 0 ? staleMain.Rows[0].Ratio.ToString("R", CultureInfo.InvariantCulture) : "none")
                + " source=" + (staleSrcSnap.Rows.Count > 1 ? staleSrcSnap.Rows[1].Ratio.ToString("R", CultureInfo.InvariantCulture) : "none"));

            // 映射含有效行 + 缺失/空占位行：有效快照不能整份判 Missing。
            Sheet sMixed = SnapshotSheet("Mixed");
            sMixed.Tables.Add(MappingTable("主", "源", "1", "keep", "不存在", "1", "keep"));
            sMixed.Tables.Add(NormalTable("源", "0.5", "2"));
            PatternFragmentSnapshot mixed = PatternSnapshot.Capture(sMixed);
            Check("snap: mixed valid+bad stays ok", mixed.Status == PatternFragmentStatus.Ok && mixed.Segments.Count > 0,
                mixed.Status + " " + mixed.Diagnostic);

            // 防御复制：构造后修改原集合不得影响快照。
            List<PatternFragmentRow> srcList = new List<PatternFragmentRow>();
            srcList.Add(new PatternFragmentRow(0.5, 2, PatternFragmentKind.Manual, 1));
            List<PatternFragmentRow> srcRows = new List<PatternFragmentRow>(srcList);
            PatternFragmentSnapshot isolated = new PatternFragmentSnapshot("s", 1, srcList, srcRows, 0.5,
                PatternFragmentStatus.Ok, "", "");
            srcList.Clear(); srcRows.Clear();
            Check("snap: defensive copy of input lists", isolated.Segments.Count == 1 && isolated.Rows.Count == 1,
                isolated.Segments.Count + "/" + isolated.Rows.Count);


            Sheet sSecond = SnapshotSheet("Second");
            PatternTable tSecond = NormalTable("数据表 1", "0.5", "2");
            tSecond.Rows.Add(new NormalRow("0.5", "1", true));
            tSecond.KeepAvg = true;
            sSecond.Tables.Add(tSecond);
            PatternFragmentSnapshot snapSecond = PatternSnapshot.Capture(sSecond);
            Check("snap: second fill ok", snapSecond.Status == PatternFragmentStatus.Ok, snapSecond.Diagnostic);
            Check("snap: second fill covers 1", Math.Abs(SumSegments(snapSecond) - 1.0) < 1e-6, SumSegments(snapSecond).ToString("R", CultureInfo.InvariantCulture));
            Check("snap: second fill kind kept", HasKind(snapSecond, PatternFragmentKind.Second), "");

            // 映射循环：必须诊断，不能返回 Ok。
            Sheet sCycle = SnapshotSheet("Cycle");
            sCycle.Tables.Add(MappingTable("主", "循环", "1", "keep"));
            sCycle.Tables.Add(MappingTable("循环", "主", "1", "keep"));
            PatternFragmentSnapshot snapCycle = PatternSnapshot.Capture(sCycle);
            Check("snap: map cycle diagnosed", snapCycle.Status != PatternFragmentStatus.Ok,
                snapCycle.Status + " " + snapCycle.Diagnostic);

            // 普通表快照与直接 SvEngine.Generate 等价（无 NOTE、无自动）。
            Sheet sEq = SnapshotSheet("Eq");
            sEq.Tables.Add(NormalTable("数据表 1", "0.25", "2", "0.75", "1"));
            PatternFragmentSnapshot snapEq = PatternSnapshot.Capture(sEq);
            List<PatternRow> eqPattern = new List<PatternRow>();
            eqPattern.Add(new PatternRow(0.25, 2.0));
            eqPattern.Add(new PatternRow(0.75, 1.0));
            Config eqCfg = new Config();
            eqCfg.KeepAverage = false;
            eqCfg.BaseSpeed = 1.0;
            eqCfg.AutoSlot = 3;
            eqCfg.SecondOrder = 0;
            Result eqRes = SvEngine.Generate(eqPattern, "", eqCfg);
            List<PatternRow> eqRows = new List<PatternRow>();
            if (eqRes != null)
                foreach (PatternRow r in eqRes.Rows) if (r.Length > 1e-12) eqRows.Add(r);
            bool eqOk = eqRows.Count == snapEq.Segments.Count;
            string eqDetail = "count=" + eqRows.Count + "/" + snapEq.Segments.Count;
            if (eqOk)
                for (int i = 0; i < eqRows.Count; i++)
                {
                    eqDetail += " [" + eqRows[i].Length.ToString("R", CultureInfo.InvariantCulture) + "|" +
                        eqRows[i].Sv.ToString("R", CultureInfo.InvariantCulture) + " vs " +
                        snapEq.Segments[i].Ratio.ToString("R", CultureInfo.InvariantCulture) + "|" +
                        snapEq.Segments[i].Sv.ToString("R", CultureInfo.InvariantCulture) + "]";
                    if (Math.Abs(eqRows[i].Length - snapEq.Segments[i].Ratio) > 1e-9 ||
                        Math.Abs(eqRows[i].Sv - snapEq.Segments[i].Sv) > 1e-9) eqOk = false;
                }
            Check("snap: normal equals SvEngine.Generate", eqOk, eqDetail);

            // Validate：负开始时间、空/NaN 快照段、重复 ID、LayerId 不匹配。
            SvBarData badBar = new SvBarData("b", "l", "s", -1.0, 100.0);
            Check("model: negative start rejected", !badBar.Validate().IsValid, "");
            SvBarData nanBar = new SvBarData("b2", "l", "s", 0.0, double.NaN);
            Check("model: NaN end rejected", !nanBar.Validate().IsValid, "");
            SvDetachedSnapshot nullSeg = new SvDetachedSnapshot(1.0, new SvSegmentData[] { null });
            Check("model: null segment rejected", !nullSeg.Validate().IsValid, "");
            SvLayerData dupLayer = new SvLayerData("l", "层", 1, true, SvRuleKind.Restore);
            dupLayer.Bars.Add(new SvBarData("b", "l", "s", 0, 100));
            SvLayerData dupLayer2 = new SvLayerData("l", "层2", 2, true, SvRuleKind.Restore);
            dupLayer2.Bars.Add(new SvBarData("b", "l2", "s", 0, 100));
            Check("model: duplicate layer/bar id rejected",
                !SvDocumentValidation.Validate(new List<SvLayerData> { dupLayer, dupLayer2 }).IsValid, "");

            Sheet s1 = SnapshotSheet("S1");
            PatternTable n1 = NormalTable("数据表 1", "0.25", "2", "0.75", "1");
            s1.Tables.Add(n1);
            s1.Notes = "";
            PatternFragmentSnapshot snap1 = PatternSnapshot.Capture(s1);
            Check("snap: normal ok", snap1.Status == PatternFragmentStatus.Ok, snap1.Diagnostic);
            Check("snap: normal main index 0", snap1.MainTableIndex == 0, snap1.MainTableIndex.ToString());
            Check("snap: normal base speed", Math.Abs(snap1.BaseSpeed - 1.0) < 1e-12, snap1.BaseSpeed.ToString("R", CultureInfo.InvariantCulture));
            Check("snap: normal segments cover 1", Math.Abs(SumSegments(snap1) - 1.0) < 1e-7, SumSegments(snap1).ToString("R", CultureInfo.InvariantCulture));
            Check("snap: normal 25/75 ratios", snap1.Segments.Count == 2
                && Math.Abs(snap1.Segments[0].Ratio - 0.25) < 1e-9
                && Math.Abs(snap1.Segments[1].Ratio - 0.75) < 1e-9,
                snap1.Segments.Count.ToString());
            Check("snap: normal SV 2/1", snap1.Segments.Count == 2
                && Math.Abs(snap1.Segments[0].Sv - 2.0) < 1e-12
                && Math.Abs(snap1.Segments[1].Sv - 1.0) < 1e-12, "");

            // 指定主表，不跟随 ActiveTable。
            s1.Tables.Add(NormalTable("数据表 2", "1", "0.5"));
            s1.ActiveTable = 1;
            PatternFragmentSnapshot snapActive = PatternSnapshot.Capture(s1);
            Check("snap: ignores ActiveTable", snapActive.Segments.Count == 2
                && Math.Abs(snapActive.Segments[0].Sv - 2.0) < 1e-12,
                snapActive.Diagnostic);

            // 空表 / 空图案。
            Sheet sEmpty = SnapshotSheet("Empty");
            sEmpty.Tables.Add(new PatternTable("空表"));
            PatternFragmentSnapshot snapEmpty = PatternSnapshot.Capture(sEmpty);
            Check("snap: empty status", snapEmpty.Status == PatternFragmentStatus.Empty, snapEmpty.Status.ToString());
            PatternFragmentSnapshot snapNull = PatternSnapshot.Capture(null);
            Check("snap: missing sheet", snapNull.Status == PatternFragmentStatus.Missing, snapNull.Status.ToString());

            // 普通表自动补齐：保持现引擎语义（无 NOTE 也可生成）。
            Sheet sAuto = SnapshotSheet("Auto");
            PatternTable tAuto = NormalTable("数据表 1", "0.2", "3");
            tAuto.KeepAvg = true;
            tAuto.AutoPos = -1;
            sAuto.Tables.Add(tAuto);
            PatternFragmentSnapshot snapAuto = PatternSnapshot.Capture(sAuto);
            Check("snap: auto ok", snapAuto.Status == PatternFragmentStatus.Ok, snapAuto.Diagnostic);
            Check("snap: auto covers 1", Math.Abs(SumSegments(snapAuto) - 1.0) < 1e-6, SumSegments(snapAuto).ToString("R", CultureInfo.InvariantCulture));
            Check("snap: auto has auto row", HasKind(snapAuto, PatternFragmentKind.Auto), "");

            // 映射表 Σ<1：末段同 SV 延长到 1，不把阶段占比归一化。
            Sheet sM = SnapshotSheet("M");
            PatternTable src = NormalTable("源", "0.2", "2");
            PatternTable mapMain = MappingTable("主", "源", "1", "keep");
            sM.Tables.Add(mapMain);
            sM.Tables.Add(src);
            PatternFragmentSnapshot snapM = PatternSnapshot.Capture(sM);
            Check("snap: mapping ok", snapM.Status == PatternFragmentStatus.Ok, snapM.Diagnostic);
            Check("snap: mapping covers 1", Math.Abs(SumSegments(snapM) - 1.0) < 1e-6, SumSegments(snapM).ToString("R", CultureInfo.InvariantCulture));
            Check("snap: mapping raw sum <1", snapM.SumRatio < 0.5, snapM.SumRatio.ToString("R", CultureInfo.InvariantCulture));
            Check("snap: mapping extends same SV", snapM.Segments.Count >= 2
                && Math.Abs(snapM.Segments[snapM.Segments.Count - 1].Sv - snapM.Segments[snapM.Segments.Count - 2].Sv) < 1e-12,
                snapM.Segments.Count.ToString());

            // 映射表 Σ>1：截断到 1。
            Sheet sM2 = SnapshotSheet("M2");
            sM2.Tables.Add(MappingTable("主", "源", "1", "keep", "源", "1", "keep"));
            sM2.Tables.Add(NormalTable("源", "0.8", "2"));
            PatternFragmentSnapshot snapM2 = PatternSnapshot.Capture(sM2);
            Check("snap: mapping truncates", snapM2.Status == PatternFragmentStatus.Ok
                && Math.Abs(SumSegments(snapM2) - 1.0) < 1e-6, snapM2.Diagnostic);

            // 映射缺失 / 循环诊断。
            Sheet sMissing = SnapshotSheet("MissingRef");
            sMissing.Tables.Add(MappingTable("主", "不存在", "1", "keep"));
            PatternFragmentSnapshot snapMissing = PatternSnapshot.Capture(sMissing);
            Check("snap: mapping missing diagnosed", snapMissing.Status != PatternFragmentStatus.Ok, snapMissing.Status.ToString());

            // SourceRevision 覆盖依赖表：改源行应变化。
            string revBefore = snapM.SourceRevision;
            src.Rows[0] = new NormalRow("0.3", "2");
            PatternFragmentSnapshot snapMChanged = PatternSnapshot.Capture(sM);
            Check("snap: revision tracks source dependency", revBefore != snapMChanged.SourceRevision,
                revBefore + " -> " + snapMChanged.SourceRevision);

            // 不可变：Segments/Rows 不可被调用方添加。
            bool immutable = false;
            try { snap1.Segments.Add(new PatternFragmentRow(0.1, 1, PatternFragmentKind.Manual, 99)); }
            catch (NotSupportedException) { immutable = true; }
            Check("snap: segments read-only", immutable, "");

            // 脱离快照：本片只做字段/克隆级验收；实际“移动/改长”需后续 UI/求值集成测试，不宣称 CR-067 完整。
            // 已确认的字段契约：起止 double；移动后长度保持；快照/平均值/基准不因 clone 或起止字段变化而改写。
            SvDetachedSnapshot det = new SvDetachedSnapshot(1.0, new List<SvSegmentData> {
                new SvSegmentData(0.25, 2.0, RowKind.Manual, 1),
                new SvSegmentData(0.75, 1.0, RowKind.Manual, 2)
            });
            Check("model: detached snapshot average 1.25", Math.Abs(det.ComputeAverage() - 1.25) < 1e-12, det.ComputeAverage().ToString("R", CultureInfo.InvariantCulture));
            SvBarData bar = new SvBarData("b1", "l1", "s1", 1000.0, 1600.0);
            bar.Detached = true;
            bar.Snapshot = det;
            SvBarData barMoved = bar.Clone();
            barMoved.StartMs += 500;
            barMoved.EndMs += 500;
            Check("model: field-level move keeps duration", Math.Abs((barMoved.EndMs - barMoved.StartMs) - 600.0) < 1e-12, "");
            Check("model: field-level move keeps snapshot", Math.Abs(barMoved.Snapshot.ComputeAverage() - 1.25) < 1e-12, "");
            SvDetachedSnapshot scaled = det.Clone();
            Check("model: clone snapshot isolated", Math.Abs(scaled.ComputeAverage() - 1.25) < 1e-12, "");
            SvLayerData layer = new SvLayerData("l1", "层", 1, true, SvRuleKind.Restore);
            layer.Bars.Add(bar);
            SvLayerData layerClone = layer.Clone();
            Check("model: clone keeps bar id", layerClone.Bars.Count == 1 && layerClone.Bars[0].Id == "b1", "");
            Check("model: clone deep copy", !object.ReferenceEquals(layer.Bars[0], layerClone.Bars[0]), "");

            // ---- 63. S1.1-02 身份/克隆/保存兼容（临时项目，不碰用户文件） ----
            Sheet idSheet = new Sheet("图案|:中文");
            idSheet.Tables.Add(NormalTable("数据表 1", "0.25", "2", "0.75", "1"));
            string sheetId = idSheet.Id;
            Check("id: sheet id nonempty", !string.IsNullOrEmpty(sheetId), "");
            Check("id: undo clone keeps sheet id", idSheet.Clone("副本").Id == sheetId, "");
            Check("id: copy pattern gets new sheet id", idSheet.CloneForCopy("副本").Id != sheetId, "");

            BeatmapDoc bm = new BeatmapDoc("谱面:中文");
            bm.ChartPath = "C:\\目录\\a:b.osu";
            string bmId = bm.Id;
            SvLayerData layer2 = new SvLayerData("layer-1", "层|:换\n行", 1, true, SvRuleKind.Restore);
            SvDetachedSnapshot det2 = new SvDetachedSnapshot(1.5, new List<SvSegmentData> {
                new SvSegmentData(0.25, 2.0, RowKind.Manual, 1),
                new SvSegmentData(0.75, 1.0, RowKind.Manual, 2)
            });
            SvBarData bar2 = new SvBarData("bar-1", "layer-1", sheetId, 1057.35064057271, 1057.35064057271 + 333.333333333333);
            bar2.RuleOverride = SvRuleKind.Merge;
            bar2.Detached = true;
            bar2.Snapshot = det2;
            layer2.Bars.Add(bar2);
            bm.SvLayers.Add(layer2);
            Check("id: doc clone keeps id", bm.Clone("副本").Id == bmId, "");
            Check("id: tab copy gets new doc id", bm.CloneForTabCopy("副本").Id != bmId, "");
            BeatmapDoc tabCopy = bm.CloneForTabCopy("副本");
            Check("id: tab copy keeps source sheet reference", tabCopy.SvLayers[0].Bars[0].SourceSheetId == sheetId, "");
            Check("id: tab copy deep-copies bar", !object.ReferenceEquals(tabCopy.SvLayers[0].Bars[0], bar2), "");

            Doc d = new Doc();
            d.Sheets.Add(idSheet);
            d.Beatmaps.Add(bm);
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "sv_s1102_" + Guid.NewGuid().ToString("N") + ".svproj");
            try
            {
                ProjectFile.Save(d, path);
                string text = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8);
                Check("save: common SV version and object identities", text.Contains("bmpsv=6")
                    && text.Contains("sheetid=") && text.Contains("beatmapid="), "");
                Doc loaded = ProjectFile.Load(path);
                Check("load: sheet id", loaded.Sheets.Count == 1 && loaded.Sheets[0].Id == sheetId, "");
                Check("load: beatmap id", loaded.Beatmaps.Count == 1 && loaded.Beatmaps[0].Id == bmId, "");
                Check("load: special chars", loaded.Sheets[0].Name == "图案|:中文"
                    && loaded.Beatmaps[0].Name == "谱面:中文"
                    && loaded.Beatmaps[0].ChartPath == "C:\\目录\\a:b.osu"
                    && loaded.Beatmaps[0].SvLayers[0].Name == "层|:换\n行", "");
                SvBarData lb = loaded.Beatmaps[0].SvLayers[0].Bars[0];
                Check("load: precision roundtrip", lb.StartMs == 1057.35064057271
                    && lb.EndMs == 1057.35064057271 + 333.333333333333, lb.StartMs.ToString("R", CultureInfo.InvariantCulture));
                Check("load: detached snapshot roundtrip", lb.Detached && lb.Snapshot != null
                    && Math.Abs(lb.Snapshot.ComputeAverage() - 1.25) < 1e-12, "");
                Check("load: source sheet id not name", lb.SourceSheetId == sheetId && !string.IsNullOrEmpty(lb.LayerId), "");
                Check("load: rule override", lb.RuleOverride.HasValue && lb.RuleOverride.Value == SvRuleKind.Merge, "");

                Doc oldDoc = new Doc();
                oldDoc.Sheets.Add(new Sheet("旧图案"));
                string oldPath = path + ".old";
                ProjectFile.Save(oldDoc, oldPath);
                string oldText = System.IO.File.ReadAllText(oldPath, System.Text.Encoding.UTF8);
                Check("save: pattern-only project saves identity without SV", oldText.IndexOf("bmpsv=", StringComparison.Ordinal) < 0
                    && oldText.Contains("sheetid=" + oldDoc.Sheets[0].Id)
                    && oldText.IndexOf("beatmapid=", StringComparison.Ordinal) < 0, "");
                System.IO.File.Delete(oldPath);

                string unkPath = path + ".unk";
                System.IO.File.WriteAllText(unkPath,
                    "svproj 1\nactive=0\nbeatmap=旧\nbmpsv=99\nbmpsvl=broken\n", new System.Text.UTF8Encoding(false));
                Doc unk = ProjectFile.Load(unkPath);
                Check("load: unknown sv diagnosed", unk.Beatmaps.Count == 1
                    && unk.Beatmaps[0].SvUnsupported
                    && unk.Beatmaps[0].SvRawLines.Count >= 2
                    && unk.Beatmaps[0].SvLayers.Count == 0,
                    unk.Beatmaps.Count == 1 ? unk.Beatmaps[0].SvDiagnostics.Count.ToString() : "no bm");
                ProjectFile.Save(unk, unkPath);
                string unkText = System.IO.File.ReadAllText(unkPath, System.Text.Encoding.UTF8);
                Check("save: unknown sv preserved", unkText.Contains("bmpsv=99") && unkText.Contains("bmpsvl=broken"), "");
                System.IO.File.Delete(unkPath);

                // 损坏数值不得静默进模型；原始行保留诊断。
                string badPath = path + ".bad";
                Func<string, string> E = delegate(string s) {
                    return System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s == null ? "" : s));
                };
                string badLayer = "bmpsvl=" + E("layer-x") + "|" + E("层") + "|" + E("1") + "|" + E("1") + "|" + E("0");

                string badBarLine = "bmpsvb=" + E("bar-x") + "|" + E("layer-x") + "|" + E("sheet-x")
                    + "|NaN|200|0||";
                System.IO.File.WriteAllText(badPath,
                    "svproj 1\nactive=0\nbeatmap=坏数值\nbmpsv=1\n" + badLayer + "\n" + badBarLine + "\n",
                    new System.Text.UTF8Encoding(false));
                Doc badDoc = ProjectFile.Load(badPath);
                Check("load: invalid sv diagnosed+raw kept", badDoc.Beatmaps.Count == 1
                    && badDoc.Beatmaps[0].UnknownSvLines.Count >= 1
                    && badDoc.Beatmaps[0].SvDiagnostics.Count >= 1
                    && badDoc.Beatmaps[0].SvLayers.Count == 1
                    && badDoc.Beatmaps[0].SvLayers[0].Bars.Count == 0,
                    badDoc.Beatmaps.Count == 1 ? ("unk=" + badDoc.Beatmaps[0].UnknownSvLines.Count
                        + " diag=" + badDoc.Beatmaps[0].SvDiagnostics.Count
                        + " layers=" + badDoc.Beatmaps[0].SvLayers.Count
                        + " bars=" + (badDoc.Beatmaps[0].SvLayers.Count > 0 ? badDoc.Beatmaps[0].SvLayers[0].Bars.Count : -1)
                        + " msg=" + (badDoc.Beatmaps[0].SvDiagnostics.Count > 0 ? badDoc.Beatmaps[0].SvDiagnostics[0] : "")) : "no bm");
                System.IO.File.Delete(badPath);

                // P1：未来版本隔离，后续 bmpsv* 行原样保留，不重混为 v1。
                string futurePath = path + ".future";
                string futureLayer = "bmpsvl=" + E("l-f") + "|" + E("层") + "|" + E("1") + "|" + E("1") + "|" + E("0");
                System.IO.File.WriteAllText(futurePath,
                    "svproj 1\nactive=0\nbeatmap=未来\nbmpsv=99\n" + futureLayer + "\n",
                    new System.Text.UTF8Encoding(false));
                Doc future = ProjectFile.Load(futurePath);
                Check("load: future version isolated", future.Beatmaps.Count == 1
                    && future.Beatmaps[0].SvUnsupported
                    && future.Beatmaps[0].SvLayers.Count == 0
                    && future.Beatmaps[0].SvRawLines.Count >= 2, "");
                ProjectFile.Save(future, futurePath);
                string futureText = System.IO.File.ReadAllText(futurePath, System.Text.Encoding.UTF8);
                Check("save: future version stays opaque", futureText.Contains("bmpsv=99")
                    && futureText.Contains(futureLayer)
                    && futureText.IndexOf("bmpsv=6", StringComparison.Ordinal) < 0, "");
                Doc future2 = ProjectFile.Load(futurePath);
                Check("reload: future still isolated", future2.Beatmaps.Count == 1
                    && future2.Beatmaps[0].SvUnsupported && future2.Beatmaps[0].SvLayers.Count == 0, "");
                System.IO.File.Delete(futurePath);

                // P1：损坏 B64 字符串不静默变空，原行保留并可往返。
                string badB64Path = path + ".badb64";
                string badB64Line = "bmpsvl=" + E("l-b64") + "|%%%not-base64%%%|" + E("1") + "|" + E("1") + "|" + E("0");
                System.IO.File.WriteAllText(badB64Path,
                    "svproj 1\nactive=0\nbeatmap=坏B64\nbmpsv=1\n" + badB64Line + "\n",
                    new System.Text.UTF8Encoding(false));
                Doc badB64 = ProjectFile.Load(badB64Path);
                Check("load: corrupt b64 raw kept", badB64.Beatmaps.Count == 1
                    && badB64.Beatmaps[0].SvLayers.Count == 0
                    && badB64.Beatmaps[0].UnknownSvLines.Count >= 1, "");
                ProjectFile.Save(badB64, badB64Path);
                string badB64Text = System.IO.File.ReadAllText(badB64Path, System.Text.Encoding.UTF8);
                Check("save: corrupt b64 preserved", badB64Text.Contains(badB64Line), "");
                Doc badB64Reload = ProjectFile.Load(badB64Path);
                Check("reload: corrupt b64 preserved", badB64Reload.Beatmaps.Count == 1
                    && badB64Reload.Beatmaps[0].UnknownSvLines.Count >= 1
                    && badB64Reload.Beatmaps[0].SvLayers.Count == 0, "");
                System.IO.File.Delete(badB64Path);

                // P1：非 Detached bmpsvb 不得带 baseR/seg 组成快照。
                string mixedDetachPath = path + ".mixeddetach";
                string validLayer = "bmpsvl=" + E("l-d") + "|" + E("层") + "|" + E("1") + "|" + E("1") + "|" + E("0");
                string badDetachBar = "bmpsvb=" + E("b-d") + "|" + E("l-d") + "|" + E("s-d")
                    + "|" + E("0") + "|" + E("100") + "|" + E("0") + "|" + E("") + "|" + E("1");
                string badDetachSeg = "bmpsvseg=" + E("b-d") + "|" + E("0") + "|" + E("0.5") + "|" + E("2") + "|" + E("0") + "|" + E("1");
                System.IO.File.WriteAllText(mixedDetachPath,
                    "svproj 1\nactive=0\nbeatmap=混合脱离\nbmpsv=1\n" + validLayer + "\n" + badDetachBar + "\n" + badDetachSeg + "\n",
                    new System.Text.UTF8Encoding(false));
                Doc mixedDetach = ProjectFile.Load(mixedDetachPath);
                Check("load: non-detached base/seg rejected", mixedDetach.Beatmaps.Count == 1
                    && mixedDetach.Beatmaps[0].SvLayers.Count == 1
                    && mixedDetach.Beatmaps[0].SvLayers[0].Bars.Count == 0
                    && mixedDetach.Beatmaps[0].UnknownSvLines.Count >= 2, "");
                ProjectFile.Save(mixedDetach, mixedDetachPath);
                string mixedText = System.IO.File.ReadAllText(mixedDetachPath, System.Text.Encoding.UTF8);
                Check("save: non-detached raw preserved", mixedText.Contains(badDetachBar) && mixedText.Contains(badDetachSeg), "");
                Doc mixedReload = ProjectFile.Load(mixedDetachPath);
                Check("reload: non-detached raw preserved", mixedReload.Beatmaps.Count == 1
                    && mixedReload.Beatmaps[0].UnknownSvLines.Count >= 2
                    && mixedReload.Beatmaps[0].SvLayers.Count == 1
                    && mixedReload.Beatmaps[0].SvLayers[0].Bars.Count == 0, "");
                System.IO.File.Delete(mixedDetachPath);

                // 未知版本 raw/兼容状态必须被两种 clone 完整复制（DEF-005 关闭）。
                string idRawPath = path + ".idraw";
                string sid = "sheet-stable";
                string bid = "beatmap-stable";
                string opaque = "bmpsvl=opaque-payload";
                string extra = "bmpsvextra=opaque-extra";
                System.IO.File.WriteAllText(idRawPath,
                    "svproj 1\nactive=0\nbeatmapactive=0\nbeatmap=身份\nbeatmapid=" + bid + "\n"
                    + "bmpsv=99\n" + opaque + "\n" + extra + "\n"
                    + "sheet=图案\nsheetid=" + sid + "\n",
                    new System.Text.UTF8Encoding(false));
                Doc idRaw = ProjectFile.Load(idRawPath);
                Check("load: existing ids + raw", idRaw.Beatmaps.Count == 1
                    && idRaw.Beatmaps[0].Id == bid
                    && idRaw.Sheets.Count == 1 && idRaw.Sheets[0].Id == sid
                    && idRaw.Beatmaps[0].SvUnsupported
                    && idRaw.Beatmaps[0].SvRawLines.Count >= 3, "");

                BeatmapDoc idClone = idRaw.Beatmaps[0].Clone("克隆");
                BeatmapDoc idTab = idRaw.Beatmaps[0].CloneForTabCopy("页签副本");
                Check("clone: raw/unsupported copied", idClone.SvUnsupported
                    && idClone.SvRawLines.Count >= 3
                    && idTab.SvUnsupported && idTab.SvRawLines.Count >= 3, "");
                int rawCount = idRaw.Beatmaps[0].SvRawLines.Count;
                BeatmapDoc iso = idRaw.Beatmaps[0].Clone("隔离检查");
                iso.SvRawLines.Clear();
                iso.SvDiagnostics.Clear();
                Check("clone: list isolation", idRaw.Beatmaps[0].SvRawLines.Count == rawCount
                    && idRaw.Beatmaps[0].SvDiagnostics.Count >= 1, "");

                Doc cloneDoc = new Doc();
                cloneDoc.Sheets.Add(new Sheet("图案"));
                cloneDoc.Beatmaps.Add(idClone);
                string clonePath = path + ".clone";
                ProjectFile.Save(cloneDoc, clonePath);
                Doc cloneReload = ProjectFile.Load(clonePath);
                Check("clone: load/save/reload keeps payload", cloneReload.Beatmaps.Count == 1
                    && cloneReload.Beatmaps[0].SvUnsupported
                    && cloneReload.Beatmaps[0].SvRawLines.Count >= 3
                    && FileTextContains(clonePath, opaque),
                    cloneReload.Beatmaps.Count == 1 ? ("raw=" + cloneReload.Beatmaps[0].SvRawLines.Count
                        + " unsup=" + cloneReload.Beatmaps[0].SvUnsupported
                        + " text=" + FileTextContains(clonePath, opaque)) : "no bm");
                System.IO.File.Delete(clonePath);

                // 页签副本也必须实际保存/重载，保留新身份与原始隔离数据。
                cloneDoc.Beatmaps[0] = idTab;
                ProjectFile.Save(cloneDoc, clonePath);
                Doc tabReload = ProjectFile.Load(clonePath);
                Check("clone: tab copy save/reload keeps identity and payload", tabReload.Beatmaps.Count == 1
                    && tabReload.Beatmaps[0].Id == idTab.Id && idTab.Id != bid
                    && tabReload.Beatmaps[0].SvUnsupported
                    && tabReload.Beatmaps[0].SvRawLines.Contains(opaque)
                    && tabReload.Beatmaps[0].SvRawLines.Contains(extra), "");
                System.IO.File.Delete(clonePath);

                // 隔离/损坏-only 重存必须保住既有 sheetid/beatmapid。
                Doc idReload = ProjectFile.Load(idRawPath);
                ProjectFile.Save(idReload, idRawPath);
                Doc idReload2 = ProjectFile.Load(idRawPath);
                Check("identity: raw-only save keeps ids", idReload2.Beatmaps.Count == 1
                    && idReload2.Beatmaps[0].Id == bid
                    && idReload2.Sheets.Count == 1 && idReload2.Sheets[0].Id == sid
                    && FileTextContains(idRawPath, sid) && FileTextContains(idRawPath, bid), "");
                System.IO.File.Delete(idRawPath);

                // 未知版本未知扩展键：两个谱面块分别保留，不串块。
                string extPath = path + ".ext";
                System.IO.File.WriteAllText(extPath,
                    "svproj 1\nactive=0\nbeatmapactive=0\n"
                    + "beatmap=一\nbeatmapid=b1\nbmpsv=99\nbmpsvextra=one\n"
                    + "beatmap=二\nbeatmapid=b2\nbmpsv=99\nbmpsvextra=two\n",
                    new System.Text.UTF8Encoding(false));
                Doc ext = ProjectFile.Load(extPath);
                Check("load: unknown namespace per block", ext.Beatmaps.Count == 2
                    && ext.Beatmaps[0].SvRawLines.Count == 2
                    && ext.Beatmaps[1].SvRawLines.Count == 2
                    && FileTextContains(extPath, "bmpsvextra=one")
                    && FileTextContains(extPath, "bmpsvextra=two"), "");
                ProjectFile.Save(ext, extPath);
                Doc ext2 = ProjectFile.Load(extPath);
                Check("reload: unknown namespace preserved", ext2.Beatmaps.Count == 2
                    && ext2.Beatmaps[0].Id == "b1" && ext2.Beatmaps[1].Id == "b2"
                    && ext2.Beatmaps[0].SvRawLines.Contains("bmpsvextra=one")
                    && !ext2.Beatmaps[0].SvRawLines.Contains("bmpsvextra=two")
                    && ext2.Beatmaps[1].SvRawLines.Contains("bmpsvextra=two")
                    && !ext2.Beatmaps[1].SvRawLines.Contains("bmpsvextra=one"), "");
                System.IO.File.Delete(extPath);



            }
            finally
            {
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }

        }

        static bool HasKind(PatternFragmentSnapshot snap, PatternFragmentKind kind)
        {
            foreach (PatternFragmentRow r in snap.Segments) if (r.Kind == kind) return true;
            foreach (PatternFragmentRow r in snap.Rows) if (r.Kind == kind) return true;
            return false;
        }

        static bool FileTextContains(string path, string text)
        {
            if (!System.IO.File.Exists(path)) return false;
            return System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8).Contains(text);
        }
    }
}
