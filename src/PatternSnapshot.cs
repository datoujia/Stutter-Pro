using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace StutterPro
{
    // ======================================================================
    // 图案主数据表的只读片段快照，供谱面映射与合成使用。
    //
    // 目的：给谱面侧图案长条提供纯数据输入，不依赖 MainForm/UI/ActiveTable/NOTE。
    //   · 普通主表：复用 SvEngine.Generate(pattern, "", cfg)（空 notes 仍会算行、
    //     自动补齐/第二补齐，并在点生成前返回 Result.Rows）。
    //   · 映射主表：按现有“存着的表行 + 源表解析 + MapRules”语义求值；
    //     Σ<1 末段用同 SV 延长到 1，Σ>1 截断到 1（对齐 MainForm.Logic.BuildMappingResult）；
    //     循环/缺源/非法值进入诊断，不复制 SvEngine 算法。
    //
    // ======================================================================

    /// <summary>片段行的来源类型；与 SvEngine.RowKind 一一对应。</summary>
    internal enum PatternFragmentKind
    {
        Manual,
        Auto,
        Second
    }

    /// <summary>片段快照状态；Empty/Invalid 与 Missing/MapCycle 分开，便于 UI 区分空态与计算缺陷。</summary>
    internal enum PatternFragmentStatus
    {
        Ok,
        Empty,
        Missing,
        Invalid,
        MapCycle
    }

    /// <summary>片段中的一段：相对占比（0,1] + SV；不包含绝对时间/note 点。</summary>
    internal sealed class PatternFragmentRow
    {
        public readonly double Ratio;
        public readonly double Sv;
        public readonly PatternFragmentKind Kind;
        public readonly int Order;

        public PatternFragmentRow(double ratio, double sv, PatternFragmentKind kind, int order)
        {
            Ratio = ratio;
            Sv = sv;
            Kind = kind;
            Order = order;
        }
    }

    /// <summary>
    /// 不可变的主表片段快照。
    /// Segments = 已有效覆盖 [0,1] 的段（ΣRatio≈1；供 CR-050 等比展开）；
    /// Rows = 归一化前的原始段（含自动/第二补齐/映射规则输出，保留 SumRatio 供诊断）。
    /// 不含 note 时间/Points；SourceRevision 覆盖主表及其映射源链依赖（不含 Notes）。
    /// </summary>
    internal sealed class PatternFragmentSnapshot
    {
        public readonly string SourceSheetId;   // 源 Sheet 的稳定 Id
        public readonly int MainTableIndex;     // 当前取主数据表，固定为 0（不跟随 ActiveTable）
        public readonly double BaseSpeed;       // 源主表 PatternTable.Base（不是 BeatmapDoc.BaseBpm）
        public readonly IList<PatternFragmentRow> Segments;
        public readonly IList<PatternFragmentRow> Rows;
        public readonly double SumRatio;
        public readonly PatternFragmentStatus Status;
        public readonly string Diagnostic;
        public readonly string SourceRevision;

        internal PatternFragmentSnapshot(string sourceSheetId, double baseSpeed,
            List<PatternFragmentRow> segments, List<PatternFragmentRow> rows, double sumRatio,
            PatternFragmentStatus status, string diagnostic, string sourceRevision)
        {
            SourceSheetId = sourceSheetId ?? "";
            MainTableIndex = 0;   // S1.1-01 固定取主数据表 Tables[0]
            BaseSpeed = baseSpeed;
            Segments = new ReadOnlyCollection<PatternFragmentRow>(
                segments == null ? new List<PatternFragmentRow>() : new List<PatternFragmentRow>(segments));
            Rows = new ReadOnlyCollection<PatternFragmentRow>(
                rows == null ? new List<PatternFragmentRow>() : new List<PatternFragmentRow>(rows));
            SumRatio = sumRatio;
            Status = status;
            Diagnostic = diagnostic ?? "";
            SourceRevision = sourceRevision ?? "";
        }
    }

    /// <summary>
    /// 主表片段求值入口。只读；不修改 Sheet/PatternTable/PatternRow。
    /// </summary>
    internal static class PatternSnapshot
    {
        const double Tol = 1e-7;

        /// <summary>
        /// 取 Sheet 的主数据表（Tables[0]，不是 ActiveTable/Current）片段快照。
        /// 空 sheet/无表返回 Missing/Empty；不读取 NOTE、不依赖 UI。
        /// </summary>
        public static PatternFragmentSnapshot Capture(Sheet sheet)
        {
            if (sheet == null)
                return Error("", 0, PatternFragmentStatus.Missing, L.T("源图案不存在", "Source pattern is missing."));
            string sheetId = sheet.Id == null ? "" : sheet.Id;
            if (sheet.Tables == null || sheet.Tables.Count == 0)
                return Error(sheetId, 0, PatternFragmentStatus.Empty, L.T("图案没有数据表", "The pattern has no data tables."));
            PatternTable main = sheet.Tables[0];
            if (main == null)
                return Error(sheetId, 0, PatternFragmentStatus.Empty, L.T("主数据表为空", "The main table is empty."));

            SnapshotIssues issues = new SnapshotIssues();
            double baseSpeed = main.Base;
            if (!IsFinite(baseSpeed) || baseSpeed <= 0)
            {
                // 基准速度属于整个图案，不能被映射表“跳过坏行”的局部策略忽略。
                return Error(sheetId, baseSpeed, PatternFragmentStatus.Invalid,
                    string.Format(L.T("基准速度非法：{0}", "Invalid base speed: {0}"), Fmt(baseSpeed)));
            }

            List<PatternFragmentRow> raw;
            List<PatternFragmentRow> segments;
            try
            {
                if (main.Kind == TableKind.Mapping)
                {
                    raw = BuildMappingRows(sheet, main, issues);
                    segments = NormalizeCoverage(raw, false, issues);
                }
                else
                {
                    raw = BuildNormalRows(main, issues);
                    segments = NormalizeCoverage(raw, main.PreserveLengthPrecision, issues);
                }
            }
            catch (Exception ex)
            {
                issues.AddInvalid(string.Format(L.T("求值异常：{0}: {1}", "Evaluation error: {0}: {1}"), ex.GetType().Name, ex.Message));
                raw = new List<PatternFragmentRow>();
                segments = new List<PatternFragmentRow>();
            }

            double sum = SumRatio(raw);
            PatternFragmentStatus status = StatusOf(issues, segments, main.Kind == TableKind.Mapping);
            string revision;
            try { revision = BuildRevision(sheet, main); }
            catch { revision = ""; }
            return new PatternFragmentSnapshot(sheetId, baseSpeed, segments, raw, sum, status,
                issues.Describe(), revision);
        }

        // ------------------------------------------------------------------
        // 普通主表：复用 SvEngine.Generate(..., "", cfg)
        // ------------------------------------------------------------------
        static List<PatternFragmentRow> BuildNormalRows(PatternTable table, SnapshotIssues issues)
        {
            List<PatternRow> pattern = BuildNormalPattern(table, issues);
            Config cfg = ConfigForTable(table);
            Result res;
            try { res = SvEngine.Generate(pattern, "", cfg); }
            catch (Exception ex)
            {
                issues.AddInvalid(string.Format(L.T("普通表生成异常：{0}: {1}", "Data table generation error: {0}: {1}"), ex.GetType().Name, ex.Message));
                return new List<PatternFragmentRow>();
            }
            if (res == null)
            {
                issues.AddInvalid(L.T("普通表生成结果为空", "The data table generated no output."));
                return new List<PatternFragmentRow>();
            }
            if (res.Warnings != null)
            {
                for (int i = 0; i < res.Warnings.Count; i++)
                {
                    string w = res.Warnings[i];
                    if (!string.IsNullOrEmpty(w) && w != res.NoteWarning) issues.AddNote(w);
                }
            }
            return ConvertRows(res.Rows, issues, L.T("普通表结果", "Data table output"));
        }

        static List<PatternRow> BuildNormalPattern(PatternTable table, SnapshotIssues issues,
            int[] orderByPhysicalRow = null)
        {
            List<PatternRow> list = new List<PatternRow>();
            if (table == null || table.Rows == null) return list;
            for (int i = 0; i < table.Rows.Count; i++)
            {
                NormalRow row = table.Rows[i] as NormalRow;
                if (row == null) continue;
                string lengthText = row.Length == null ? "" : row.Length.Trim();
                string svText = row.Sv == null ? "" : row.Sv.Trim();
                if (lengthText.Length == 0 && svText.Length == 0) continue;   // 空白占位行，非错误
                double length, sv;
                bool okL = double.TryParse(lengthText, NumberStyles.Float, CultureInfo.InvariantCulture, out length);
                bool okS = double.TryParse(svText, NumberStyles.Float, CultureInfo.InvariantCulture, out sv);
                if (!okL || !okS || !IsFinite(length) || !IsFinite(sv))
                {
                    // 非空行才是错误：单格有值/另格空、NaN/Infinity、无法解析均不能吞成 Empty。
                    issues.AddInvalid(string.Format(L.T("普通表第 {0} 行非空但无效：{1}|{2}", "Invalid data table row {0}: {1}|{2}"),
                        i + 1, lengthText, svText));
                    continue;
                }
                if (length <= 0 && sv <= 0) continue; // 与 TablePattern 一致：双非正视为无有效数据占位
                PatternRow p = new PatternRow(length, sv, list.Count + 1);
                if (orderByPhysicalRow != null) orderByPhysicalRow[i] = p.Order;
                list.Add(p);
            }
            return list;
        }

        static Config ConfigForTable(PatternTable table)
        {
            Config c = new Config();
            if (table == null) return c;
            c.BaseSpeed = table.Base;
            c.Effects = table.Effects;
            c.Meter = table.Meter;
            c.Offset = table.Offset;
            c.Hide = table.Hide;
            c.KeepAverage = table.KeepAvg;
            c.PreserveLengthPrecision = table.PreserveLengthPrecision;
            c.AutoSlot = SlotForTable(table);
            c.SecondOrder = SecondOrderForTable(table);
            // 与 MainForm.Logic.GenerateTable 一致：双补齐/不维持平均时沿用上次自动 SV
            if ((c.SecondOrder > 0 || !c.KeepAverage) && table.LastAutoSv > 0)
                c.AutoSv = table.LastAutoSv;
            return c;
        }

        // ------------------------------------------------------------------
        // 映射主表：按存着的 MappingRow 链 + MapRules 求值
        // 语义对齐 MainForm.Logic.MappingOutputRows/BuildMappingResult
        // ------------------------------------------------------------------
        static List<PatternFragmentRow> BuildMappingRows(Sheet sheet, PatternTable main, SnapshotIssues issues)
        {
            var cache = new Dictionary<PatternTable, List<DisplayRow>>();
            List<DisplayRow> outputs = CollectMappingOutputs(sheet, main, new HashSet<PatternTable>(), cache, issues);
            List<PatternFragmentRow> rows = new List<PatternFragmentRow>();
            int order = 1;
            for (int i = 0; i < outputs.Count; i++)
            {
                DisplayRow d = outputs[i];
                if (d == null) continue;
                double length, sv;
                if (!double.TryParse(d.Length, NumberStyles.Float, CultureInfo.InvariantCulture, out length) ||
                    !double.TryParse(d.Sv, NumberStyles.Float, CultureInfo.InvariantCulture, out sv) ||
                    !IsFinite(length) || !IsFinite(sv) || length <= 0 || sv <= 0)
                {
                    issues.AddInvalid(string.Format(L.T("映射输出行无效：{0}|{1}", "Invalid mapping output row: {0}|{1}"), d.Length, d.Sv));
                    continue;
                }
                rows.Add(new PatternFragmentRow(SvEngine.QLen(length), sv,
                    PatternFragmentKind.Manual, order++));
            }
            return rows;
        }

        static List<DisplayRow> CollectMappingOutputs(Sheet sheet, PatternTable map,
            HashSet<PatternTable> visiting, Dictionary<PatternTable, List<DisplayRow>> cache,
            SnapshotIssues issues)
        {
            List<DisplayRow> list = new List<DisplayRow>();
            if (map == null) return list;
            if (visiting.Contains(map))
            {
                issues.AddCycle(string.Format(L.T("映射循环：{0}", "Circular mapping reference: {0}"), SafeName(map)));
                return list;
            }
            visiting.Add(map);
            try
            {
                if (map.Rows != null)
                {
                    for (int i = 0; i < map.Rows.Count; i++)
                    {
                        MappingRow mr = map.Rows[i] as MappingRow;
                        if (mr == null) continue;
                        // MappingGrid 空表会存一条 ("","","keep","") 占位；它是正常空白，不是“源表不存在”。
                        if (string.IsNullOrEmpty(mr.SourceTable) && string.IsNullOrEmpty(mr.SourceRow))
                            continue;
                        PatternTable src = FindTable(sheet, mr.SourceTable);
                        if (src == null)
                        {
                            issues.AddMissing(string.Format(L.T("映射源表不存在：{0}", "Mapping source table is missing: {0}"), mr.SourceTable));
                            continue;
                        }
                        List<DisplayRow> source = SourceDisplayRows(sheet, src, visiting, cache, issues);
                        int ordinal;
                        if (!int.TryParse((mr.SourceRow == null ? "" : mr.SourceRow.Trim()),
                                NumberStyles.Integer, CultureInfo.InvariantCulture, out ordinal) || ordinal < 1)
                        {
                            issues.AddInvalid(string.Format(L.T("映射源行序号无效：{0}", "Invalid mapping source row number: {0}"), mr.SourceRow));
                            continue;
                        }
                        if (ordinal > source.Count)
                        {
                            issues.AddInvalid(string.Format(L.T("映射源行越界：{0} #{1}/{2}", "Mapping source row out of range: {0} #{1}/{2}"),
                                SafeName(src), ordinal, source.Count));
                            continue;
                        }
                        DisplayRow row = source[ordinal - 1];
                        double length, sv;
                        if (row == null ||
                            !double.TryParse(row.Length, NumberStyles.Float, CultureInfo.InvariantCulture, out length) ||
                            !double.TryParse(row.Sv, NumberStyles.Float, CultureInfo.InvariantCulture, out sv) ||
                            !IsFinite(length) || !IsFinite(sv) || length <= 0 || sv <= 0)
                        {
                            issues.AddInvalid(string.Format(L.T("映射源数据无效：{0} #{1}", "Invalid mapping source data: {0} #{1}"), SafeName(src), ordinal));
                            continue;
                        }

                        List<double[]> outs;
                        bool fallback = false;
                        try { outs = MapRules.ById(mr.RuleId).Apply(length, sv, mr.Params, out fallback); }
                        catch (Exception ex)
                        {
                            issues.AddInvalid(string.Format(L.T("映射规则异常：{0} #{1} rule={2} {3}: {4}",
                                "Mapping rule error: {0} #{1} rule={2} {3}: {4}"),
                                SafeName(map), i + 1, mr.RuleId, ex.GetType().Name, ex.Message));
                            continue;
                        }
                        if (outs == null) continue;
                        for (int k = 0; k < outs.Count; k++)
                        {
                            double[] o = outs[k];
                            if (o == null || o.Length < 2 || !IsFinite(o[0]) || !IsFinite(o[1]))
                            {
                                issues.AddInvalid(string.Format(L.T("映射规则输出无效：{0} #{1}", "Invalid mapping rule output: {0} #{1}"), SafeName(map), i + 1));
                                continue;
                            }
                            // 对齐 MappingOutputRows：长度 6 位小数、SV 4 位小数
                            list.Add(new DisplayRow(SvEngine.NumLen(o[0]), NumUtil.Text4(Math.Round(o[1], 4))));
                        }
                    }
                }
            }
            finally { visiting.Remove(map); }
            return list;
        }

        static List<DisplayRow> SourceDisplayRows(Sheet sheet, PatternTable table,
            HashSet<PatternTable> visiting, Dictionary<PatternTable, List<DisplayRow>> cache,
            SnapshotIssues issues)
        {
            List<DisplayRow> rows;
            if (cache.TryGetValue(table, out rows)) return rows;
            int cycleCount = issues.CycleCount;
            rows = table.Kind == TableKind.Mapping
                ? CollectMappingOutputs(sheet, table, visiting, cache, issues)
                : NormalDisplayRows(table, issues);
            // 遇到循环时哪些分支被截断取决于当前引用链，该结果只适用于本次分支。
            if (cycleCount == issues.CycleCount) cache.Add(table, rows);
            return rows;
        }

        /// <summary>普通源表的显示行 = 存着的行 + 自动补齐行（与 DisplayRowsOf 非当前表路径一致）。</summary>
        static List<DisplayRow> NormalDisplayRows(PatternTable table, SnapshotIssues issues)
        {
            List<DisplayRow> list = new List<DisplayRow>();
            if (table == null || table.Rows == null) return list;
            int[] orderByPhysicalRow = new int[table.Rows.Count];
            List<PatternRow> pattern = BuildNormalPattern(table, issues, orderByPhysicalRow);
            Config cfg = ConfigForTable(table);
            Result res = null;
            try { res = SvEngine.Generate(pattern, "", cfg); }
            catch (Exception ex)
            {
                issues.AddInvalid(string.Format(L.T("映射源普通表生成异常：{0} {1}: {2}", "Mapping source table generation error: {0} {1}: {2}"),
                    SafeName(table), ex.GetType().Name, ex.Message));
            }
            var solvedByOrder = new Dictionary<int, PatternRow>();
            if (res != null)
                foreach (PatternRow solved in res.Rows)
                    if (solved.Kind != RowKind.Auto) solvedByOrder.Add(solved.Order, solved);

            bool hasAuto = res != null && res.HasAuto;
            int autoAt = hasAuto ? table.AutoPos : -1;
            if (autoAt < 0 && hasAuto) autoAt = table.Rows.Count;
            if (autoAt > table.Rows.Count) autoAt = table.Rows.Count;
            int total = table.Rows.Count + (hasAuto ? 1 : 0);
            int j = 0;
            for (int i = 0; i < total; i++)
            {
                if (hasAuto && i == autoAt)
                {
                    list.Add(new DisplayRow(SvEngine.NumLen(res.AutoLength),
                        NumUtil.Text4(Math.Round(res.AutoSv, 4))));
                    continue;
                }
                int order = orderByPhysicalRow[j];
                NormalRow row = table.Rows[j++] as NormalRow;
                if (row == null) continue;
                // 空行仍占用表中行号。只按输入段号回写同一行的求值结果。
                PatternRow solved;
                solvedByOrder.TryGetValue(order, out solved);
                string lenText = solved != null ? SvEngine.NumLen(solved.Length) : (row.Length == null ? "" : row.Length);
                string svText = solved != null ? NumUtil.Text4(Math.Round(solved.Sv, 4)) : (row.Sv == null ? "" : row.Sv);
                list.Add(new DisplayRow(lenText, svText));
            }
            return list;
        }

        // ------------------------------------------------------------------
        // [0,1] 覆盖归一：对齐 BuildMappingResult 的 Σ<1 末段同 SV 延长 / Σ>1 截断
        // ------------------------------------------------------------------
        static List<PatternFragmentRow> NormalizeCoverage(List<PatternFragmentRow> raw,
            bool preserveLengthPrecision, SnapshotIssues issues)
        {
            List<PatternFragmentRow> list = new List<PatternFragmentRow>();
            if (raw == null || raw.Count == 0) return list;
            double sum = SumRatio(raw);
            if (sum <= 0 || !IsFinite(sum))
            {
                issues.AddInvalid(string.Format(L.T("有效段占比合计非法：{0}", "Invalid total length of valid segments: {0}"), Fmt(sum)));
                return list;
            }

            if (sum > 1 + Tol)
            {
                double acc = 0;
                for (int i = 0; i < raw.Count; i++)
                {
                    PatternFragmentRow r = raw[i];
                    if (acc + r.Ratio <= 1 + Tol)
                    {
                        list.Add(r);
                        acc += r.Ratio;
                        continue;
                    }
                    double keep = 1 - acc;
                    if (keep > Tol)
                        list.Add(new PatternFragmentRow(preserveLengthPrecision ? keep : SvEngine.QLen(keep), r.Sv,
                            PatternFragmentKind.Manual, r.Order));
                    break;
                }
                issues.AddNote(string.Format(L.T("Σ占比 > 1，已截断到 1（原始 {0}）", "Total length was capped at 1 (original: {0})."), Fmt(sum)));
            }
            else if (sum < 1 - Tol)
            {
                for (int i = 0; i < raw.Count; i++) list.Add(raw[i]);
                PatternFragmentRow last = raw[raw.Count - 1];
                double tail = preserveLengthPrecision ? 1 - sum : SvEngine.QLen(1 - sum);
                if (tail > 0)
                {
                    list.Add(new PatternFragmentRow(tail, last.Sv, PatternFragmentKind.Auto,
                        last.Order + 1));
                    issues.AddNote(string.Format(L.T("Σ占比 < 1，末段按同 SV 延长到 1（原始 {0}）",
                        "The last segment keeps its SV and extends the total length to 1 (original: {0})."), Fmt(sum)));
                }
            }
            else
            {
                for (int i = 0; i < raw.Count; i++) list.Add(raw[i]);
                double residual = 1 - sum;
                if (Math.Abs(residual) > 1e-12 && list.Count > 0)
                {
                    PatternFragmentRow last = list[list.Count - 1];
                    double ratio = last.Ratio + residual;
                    if (!preserveLengthPrecision) ratio = SvEngine.QLen(ratio);
                    if (ratio > 0)
                        list[list.Count - 1] = new PatternFragmentRow(ratio, last.Sv, last.Kind, last.Order);
                }
            }
            return list;
        }

        // ------------------------------------------------------------------
        // 诊断/状态/版本
        // ------------------------------------------------------------------
        static PatternFragmentStatus StatusOf(SnapshotIssues issues, List<PatternFragmentRow> segments, bool mapping)
        {
            bool hasSegments = segments != null && segments.Count > 0 && SumRatio(segments) > 0;
            if (hasSegments)
            {
                // 映射：现有映射表语义是按行跳过坏行、保留有效输出；混合有效+坏行不能整份判 Missing。
                // 普通表：非空非法行属于计算缺陷，不能静默输出有效曲线。
                if (!mapping && issues.HasInvalid) return PatternFragmentStatus.Invalid;
                return PatternFragmentStatus.Ok;
            }
            if (issues.HasCycle) return PatternFragmentStatus.MapCycle;
            if (issues.HasMissing) return PatternFragmentStatus.Missing;
            if (issues.HasInvalid) return PatternFragmentStatus.Invalid;
            return PatternFragmentStatus.Empty;
        }

        static PatternFragmentSnapshot Error(string sheetId, double baseSpeed,
            PatternFragmentStatus status, string message)
        {
            return new PatternFragmentSnapshot(sheetId, baseSpeed,
                new List<PatternFragmentRow>(), new List<PatternFragmentRow>(), 0,
                status, message, "");
        }

        // ------------------------------------------------------------------
        // SourceRevision：哈希主表 + 其映射源链依赖（不含 Notes）
        // ------------------------------------------------------------------
        static string BuildRevision(Sheet sheet, PatternTable main)
        {
            RevisionHash hash = new RevisionHash();
            if (sheet != null) hash.Add("sheet:" + (sheet.Name == null ? "" : sheet.Name));
            HashSet<PatternTable> done = new HashSet<PatternTable>();
            HashSet<PatternTable> stack = new HashSet<PatternTable>();
            VisitRevision(sheet, main, done, stack, hash);
            return hash.Value();
        }

        static void VisitRevision(Sheet sheet, PatternTable table,
            HashSet<PatternTable> done, HashSet<PatternTable> stack, RevisionHash hash)
        {
            if (table == null) return;
            if (stack.Contains(table))
            {
                hash.Add("cycle:" + SafeName(table));
                return;
            }
            if (done.Contains(table)) return;
            done.Add(table);
            stack.Add(table);
            hash.Add("table:" + SafeName(table));
            hash.Add("kind:" + (table.Kind == TableKind.Mapping ? "map" : "normal"));
            hash.Add("base:" + Fmt(table.Base));
            hash.Add("offset:" + Fmt(table.Offset));
            hash.Add("effects:" + table.Effects.ToString(CultureInfo.InvariantCulture));
            hash.Add("meter:" + table.Meter.ToString(CultureInfo.InvariantCulture));
            hash.Add("hide:" + table.Hide.ToString(CultureInfo.InvariantCulture));
            hash.Add("keepavg:" + (table.KeepAvg ? "1" : "0"));
            if (table.PreserveLengthPrecision) hash.Add("precise-length");
            hash.Add("autopos:" + table.AutoPos.ToString(CultureInfo.InvariantCulture));
            hash.Add("lastautosv:" + Fmt(table.LastAutoSv));
            if (table.Rows != null)
            {
                for (int i = 0; i < table.Rows.Count; i++)
                {
                    TableRow tr = table.Rows[i];
                    NormalRow nr = tr as NormalRow;
                    if (nr != null)
                    {
                        hash.Add("n:" + (nr.Length == null ? "" : nr.Length) + "|" +
                                 (nr.Sv == null ? "" : nr.Sv) + "|" + (nr.Second ? "2" : "1"));
                        continue;
                    }
                    MappingRow mr = tr as MappingRow;
                    if (mr != null)
                    {
                        hash.Add("m:" + (mr.SourceTable == null ? "" : mr.SourceTable) + "|" +
                                 (mr.SourceRow == null ? "" : mr.SourceRow) + "|" +
                                 (mr.RuleId == null ? "" : mr.RuleId) + "|" +
                                 (mr.Params == null ? "" : mr.Params));
                    }
                }
            }
            if (table.Kind == TableKind.Mapping && table.Rows != null)
            {
                for (int i = 0; i < table.Rows.Count; i++)
                {
                    MappingRow mr = table.Rows[i] as MappingRow;
                    if (mr == null) continue;
                    PatternTable src = FindTable(sheet, mr.SourceTable);
                    if (src == null)
                    {
                        hash.Add("missing:" + (mr.SourceTable == null ? "" : mr.SourceTable));
                        continue;
                    }
                    VisitRevision(sheet, src, done, stack, hash);
                }
            }
            stack.Remove(table);
        }

        // ------------------------------------------------------------------
        // 小工具（保持与现有 MainForm.Logic/SvEngine 语义一致；不复制整套算法）
        // ------------------------------------------------------------------
        static PatternTable FindTable(Sheet sheet, string name)
        {
            if (sheet == null || string.IsNullOrEmpty(name) || sheet.Tables == null) return null;
            for (int i = 0; i < sheet.Tables.Count; i++)
                if (sheet.Tables[i] != null && sheet.Tables[i].Name == name) return sheet.Tables[i];
            return null;
        }

        static int SlotForTable(PatternTable table)
        {
            if (table == null) return 1;
            int phys = table.AutoPos < 0 ? (table.Rows == null ? 0 : table.Rows.Count) : table.AutoPos;
            int seg = 0;
            if (table.Rows == null) return 1;
            for (int i = 0; i < phys && i < table.Rows.Count; i++)
            {
                NormalRow r = table.Rows[i] as NormalRow;
                if (r == null) continue;
                double len, sv;
                if (!double.TryParse((r.Length == null ? "" : r.Length).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out len)) continue;
                if (!double.TryParse((r.Sv == null ? "" : r.Sv).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                seg++;
            }
            return seg + 1;
        }

        static int SecondOrderForTable(PatternTable table)
        {
            if (table == null || table.Rows == null || !table.KeepAvg) return 0;
            int n = 0;
            for (int i = 0; i < table.Rows.Count; i++)
            {
                NormalRow r = table.Rows[i] as NormalRow;
                if (r == null) continue;
                double len, sv;
                if (!double.TryParse((r.Length == null ? "" : r.Length).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out len)) continue;
                if (!double.TryParse((r.Sv == null ? "" : r.Sv).Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                n++;
                if (r.Second) return n;
            }
            return 0;
        }

        static List<PatternFragmentRow> ConvertRows(List<PatternRow> source, SnapshotIssues issues,
            string sourceName)
        {
            List<PatternFragmentRow> list = new List<PatternFragmentRow>();
            if (source == null) return list;
            for (int i = 0; i < source.Count; i++)
            {
                PatternRow r = source[i];
                if (r == null) continue;
                if (!IsFinite(r.Length) || !IsFinite(r.Sv))
                {
                    issues.AddInvalid(string.Format(L.T("{0}含非法行：{1}|{2}", "{0} contains an invalid row: {1}|{2}"),
                        sourceName, Fmt(r.Length), Fmt(r.Sv)));
                    continue;
                }
                // Generate 会用 0 长度行表示“表格已铺满/占位”，这不是非法输入，跳过即可
                if (r.Length <= 0 || r.Sv <= 0) continue;
                PatternFragmentKind kind = PatternFragmentKind.Manual;
                if (r.Kind == RowKind.Auto) kind = PatternFragmentKind.Auto;
                else if (r.Kind == RowKind.Second) kind = PatternFragmentKind.Second;
                list.Add(new PatternFragmentRow(r.Length, r.Sv, kind, r.Order));
            }
            return list;
        }

        static double SumRatio(List<PatternFragmentRow> rows)
        {
            if (rows == null) return 0;
            double sum = 0;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] != null && IsFinite(rows[i].Ratio)) sum += rows[i].Ratio;
            return sum;
        }

        static bool IsFinite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        static string Fmt(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        static string SafeName(PatternTable t)
        {
            if (t == null) return "";
            return t.Name == null ? "" : t.Name;
        }

        sealed class DisplayRow
        {
            public readonly string Length;
            public readonly string Sv;
            public DisplayRow(string length, string sv) { Length = length; Sv = sv; }
        }

        /// <summary>聚合唯一诊断；快照状态由 StatusOf 按有效段和表类型决定。</summary>
        sealed class SnapshotIssues
        {
            readonly List<string> _messages = new List<string>();
            public int CycleCount { get; private set; }
            public bool HasCycle { get { return CycleCount > 0; } }
            public bool HasMissing;
            public bool HasInvalid;

            public void AddCycle(string s) { CycleCount++; Add(s); }
            public void AddMissing(string s) { HasMissing = true; Add(s); }
            public void AddInvalid(string s) { HasInvalid = true; Add(s); }
            public void AddNote(string s) { Add(s); }

            void Add(string s)
            {
                if (string.IsNullOrEmpty(s)) return;
                if (!_messages.Contains(s)) _messages.Add(s);
            }

            public string Describe()
            {
                if (_messages.Count == 0) return "";
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < _messages.Count; i++)
                {
                    if (i > 0) sb.Append("; ");
                    sb.Append(_messages[i]);
                }
                return sb.ToString();
            }
        }

        /// <summary>FNV-1a 64 位；只用于源依赖版本，不参与算法/持久化。</summary>
        sealed class RevisionHash
        {
            ulong _hash = 14695981039346656037UL;

            public void Add(string token)
            {
                if (token == null) token = "";
                // 长度前缀避免 "ab"+"c" 与 "a"+"bc" 同哈希
                AddRaw(token.Length.ToString(CultureInfo.InvariantCulture));
                AddRaw(token);
            }

            void AddRaw(string s)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    _hash ^= (byte)(s[i] & 0xFF);
                    _hash *= 1099511628211UL;
                    _hash ^= (byte)((s[i] >> 8) & 0xFF);
                    _hash *= 1099511628211UL;
                }
                _hash ^= 0x1F;
                _hash *= 1099511628211UL;
            }

            public string Value() { return _hash.ToString("x16", CultureInfo.InvariantCulture); }
        }
    }
}
