using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunModelAudit()
        {
            CheckModelAuditOrder();
            CheckModelAuditPhysicalRows();
            CheckModelAuditSharedSources();
            CheckModelAuditComposition();
        }

        static void CheckModelAuditOrder()
        {
            var pattern = new List<PatternRow>
            {
                new PatternRow(0.1, 1, 3),
                new PatternRow(0.1, 2, 1),
                new PatternRow(0.1, 3, 1),
                new PatternRow(0.1, 4, 0),
                new PatternRow(0.1, 5, 3),
                new PatternRow(0.1, 6, -1)
            };
            Result result = SvEngine.Generate(pattern, "", new Config { NoAutoFill = true });
            Check("model audit: fill first available order and retain stable order within ties",
                result.Rows.Select(row => row.Order).SequenceEqual(new[] { 1, 1, 2, 3, 3, 4 }) &&
                result.Rows.Select(row => row.Sv).SequenceEqual(new[] { 2.0, 3.0, 4.0, 1.0, 5.0, 6.0 }),
                string.Join(",", result.Rows.Select(row => row.Order + "|" + row.Sv)));
            Check("model audit: duplicate warning follows first occurrence",
                result.Warnings.Contains("时间顺序重复：3、1（重复的按书写先后排）"), string.Join(" / ", result.Warnings));
        }

        static void CheckModelAuditPhysicalRows()
        {
            var doc = new Doc();
            var sheet = new Sheet("映射行序");
            var map = MappingTable("主", "源", "1", "keep", "源", "2", "keep",
                "源", "3", "keep", "源", "4", "keep", "源", "5", "keep");
            var source = NormalTable("源", "", "", "0.2", "2", "", "");
            source.AutoPos = 2;
            source.KeepAvg = true;
            source.LastAutoSv = 1;
            source.Rows.Add(new NormalRow("0.1", "0.5", true));
            sheet.Tables.Add(map);
            sheet.Tables.Add(source);
            doc.Sheets.Add(sheet);
            PatternFragmentSnapshot snapshot = PatternSnapshot.Capture(sheet);
            Check("model audit: blank rows stay blank and solved lengths follow physical rows",
                snapshot.Status == PatternFragmentStatus.Ok &&
                snapshot.Rows.Select(row => row.Ratio).SequenceEqual(new[] { 0.2, 0.4, 0.4 }) &&
                snapshot.Rows.Select(row => row.Sv).SequenceEqual(new[] { 2.0, 1.0, 0.5 }),
                ModelAuditRows(snapshot));

            // The persisted layout preserves the row positions, including the empty cells.
            string path = Path.Combine(Path.GetTempPath(), "model-audit-" + Guid.NewGuid().ToString("N") + ".svproj");
            try
            {
                ProjectFile.Save(doc, path);
                Doc reopened = ProjectFile.Load(path);
                var persisted = reopened.Sheets[0].Tables[1];
                Check("model audit: save keeps physical mapping source ordinals and auto slot",
                    persisted.AutoPos == 2 && persisted.Rows.Count == 4 &&
                    ((NormalRow)persisted.Rows[0]).Length == "" && ((NormalRow)persisted.Rows[2]).Sv == "" &&
                    ((MappingRow)reopened.Sheets[0].Tables[0].Rows[4]).SourceRow == "5", "");
                var restored = PatternSnapshot.Capture(reopened.Sheets[0]);
                Check("model audit: linked chart uses the same solved source rows immediately after load",
                    restored.Status == PatternFragmentStatus.Ok &&
                    restored.Rows.Select(row => row.Ratio).SequenceEqual(snapshot.Rows.Select(row => row.Ratio)) &&
                    restored.Rows.Select(row => row.Sv).SequenceEqual(snapshot.Rows.Select(row => row.Sv)),
                    ModelAuditRows(restored));
            }
            finally { File.Delete(path); }
        }

        static void CheckModelAuditSharedSources()
        {
            var shared = new Sheet("共享来源");
            for (int i = 0; i < 12; i++)
            {
                string next = "表" + (i + 1);
                shared.Tables.Add(MappingTable("表" + i, next, "1", "keep", next, "1", "keep"));
            }
            PatternTable leaf = NormalTable("表12", "0.5", "2");
            shared.Tables.Add(leaf);
            PatternFragmentSnapshot before = PatternSnapshot.Capture(shared);
            ((NormalRow)leaf.Rows[0]).Sv = "3";
            PatternFragmentSnapshot after = PatternSnapshot.Capture(shared);
            Check("model audit: shared dependencies evaluate fresh on next capture",
                before.Rows.Select(row => row.Sv).SequenceEqual(new[] { 2.0, 2.0 }) &&
                after.Rows.Select(row => row.Sv).SequenceEqual(new[] { 3.0, 3.0 }) &&
                before.SourceRevision != after.SourceRevision, ModelAuditRows(after));

            var cyclic = new Sheet("循环分支");
            cyclic.Tables.Add(MappingTable("主", "甲", "1", "keep", "乙", "1", "keep"));
            cyclic.Tables.Add(MappingTable("甲", "乙", "2", "keep", "源", "1", "keep"));
            cyclic.Tables.Add(MappingTable("乙", "甲", "1", "keep", "源", "2", "keep"));
            cyclic.Tables.Add(NormalTable("源", "0.5", "2", "0.5", "3"));
            PatternFragmentSnapshot partial = PatternSnapshot.Capture(cyclic);
            Check("model audit: a cycle-cut dependency is evaluated in each branch",
                partial.Status == PatternFragmentStatus.Ok &&
                partial.Rows.Select(row => row.Sv).SequenceEqual(new[] { 2.0, 2.0 }) &&
                partial.Diagnostic.Contains("映射循环：甲") && partial.Diagnostic.Contains("映射循环：乙"),
                ModelAuditRows(partial) + " " + partial.Diagnostic);
        }

        static string ModelAuditRows(PatternFragmentSnapshot snapshot)
        {
            return string.Join(",", snapshot.Rows.Select(row =>
                row.Ratio.ToString("R", CultureInfo.InvariantCulture) + "|" +
                row.Sv.ToString("R", CultureInfo.InvariantCulture)));
        }

        static void CheckModelAuditComposition()
        {
            var bar = new CompositeBar
            {
                BarId = "bar", LayerId = null, StartMs = 5, EndMs = 20, BaseSpeed = 1,
                Rule = SvRuleKind.Restore,
                Segments = new[] { new CompositeSegment { StartMs = 5, EndMs = 20, Sv = 3 } }
            };
            var layer = new CompositeLayer { LayerId = "layer", Bars = new[] { bar } };
            var input = new CompositeInput
            {
                Layers = new[] { new CompositeLayer { LayerId = "hidden", Visible = false }, layer },
                BaseEvents = new[]
                {
                    new CompositeBaseEvent { TimeMs = 0, Sv = 1, Kind = CompositeEventKind.Initial },
                    new CompositeBaseEvent { TimeMs = 10, Sv = 0.5, Kind = CompositeEventKind.BaseGreen },
                    new CompositeBaseEvent { TimeMs = 10, Sv = 0.75, Kind = CompositeEventKind.BaseGreen },
                    new CompositeBaseEvent { TimeMs = 21, Sv = 2, Kind = CompositeEventKind.BaseGreen }
                }
            };
            CompositeResult result;
            string error;
            bool composed = SvCompositeEngine.TryCompose(input, out result, out error);
            CompositeEvent start = composed ? result.Events.FirstOrDefault(e => e.Kind == CompositeEventKind.BarStart) : null;
            CompositeEvent end = composed ? result.Events.FirstOrDefault(e => e.Kind == CompositeEventKind.Restore) : null;
            Check("model audit: restore uses last suppressed lower value and original layer index",
                end != null && end.TimeMs == 20 && end.Sv == 0.75 && end.LayerIndex == 1,
                composed ? "restore=" + (end == null ? "missing" : end.Sv.ToString(CultureInfo.InvariantCulture)) : error);
            Check("model audit: fallback layer identity appears only in result",
                bar.LayerId == null && start != null && end != null && end.LayerId == layer.LayerId &&
                start.SourceIdentity == "layer\u0001bar:seg0" && end.SourceIdentity == "layer\u0001bar:end", error);

            bar.BarId = null;
            bool invalidBar = !SvCompositeEngine.TryCompose(input, out result, out error);
            Check("model audit: invalid bar validation keeps original input",
                invalidBar && result == null && bar.BarId == null && error.Contains("bar.Id"), error);
            layer.LayerId = null;
            bool invalidLayer = !SvCompositeEngine.TryCompose(input, out result, out error);
            Check("model audit: invalid layer validation keeps original input",
                invalidLayer && result == null && layer.LayerId == null && error.Contains("LayerId"), error);
        }
    }
}
