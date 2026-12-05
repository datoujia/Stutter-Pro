using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        sealed class MappingMemoryClipboard : IMappingClipboard
        {
            internal string Text, Payload;
            internal int Writes;
            internal int Reads;
            public bool TryWrite(string text, string payload, out string error)
            { Text = text; Payload = payload; Writes++; error = ""; return true; }
            public bool TryRead(out string payload, out string error)
            { Reads++; payload = Payload; error = ""; return true; }
        }

        static void RunSection_92()
        {
            string fixture = T310CreateFixture("ordinary");
            T297Ctx c = fixture == null ? null : T310Context(fixture, T310ChartRed());
            if (c == null) { Check("mapping clipboard fixture", false, ""); return; }
            try
            {
                TestMappingTrackClamp(c);
                TestMappingClipboardProduction(c);
            }
            finally { T298Cleanup(c, fixture); }
            TestMappingClipboardKinds();
        }

        static void TestMappingTrackClamp(T297Ctx c)
        {
            const BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
            var original = c.Doc.SvLayers[0];
            var extra = new List<SvLayerData>();
            for (int i = 0; i < 3; i++) extra.Add(new SvLayerData("clamp" + i, "clamp" + i, i + 1, true, SvRuleKind.KeepBase));
            SvBarData second = original.Bars[1]; original.Bars.Remove(second);
            second.LayerId = extra[1].Id; extra[1].Bars.Add(second); c.Doc.SvLayers.AddRange(extra);
            T303Refresh(c, 450);
            c.Mf.SetMappingTool(SvMappingTool.SelectEdit); c.Mf.SetSelectedMappings(new[] { "t310-a", "t310-b" });
            Point grab = MappingCenter(c, "t310-a");
            MappingPointer(c, PreviewPatternPointerKind.Down, grab);
            MappingPointer(c, PreviewPatternPointerKind.Move, new Point(100000, grab.Y));
            int draftIndex = (int)typeof(MainFormPatternPainter).GetField("_dragTrackIndex", priv).GetValue(c.Prod);
            var committed = MappingPointer(c, PreviewPatternPointerKind.Up, new Point(100000, grab.Y));
            Check("SV multi-drag clamps far-right pointer using all original track indices", draftIndex == 2
                && committed.AfterCaptureReleased == null && FindBar(c.Doc, "t310-a").LayerId == extra[0].Id
                && FindBar(c.Doc, "t310-b").LayerId == extra[2].Id && FindBar(c.Doc, "t310-a").StartMs == 0
                && FindBar(c.Doc, "t310-b").StartMs == 300.6, "draft=" + draftIndex);
            Check("one undo restores the entire clamped multi-drag", committed.AfterCaptureReleased == null && c.Mf.TryUndoBeatmapEdit()
                && FindBar(c.Doc, "t310-a").LayerId == original.Id && FindBar(c.Doc, "t310-b").LayerId == extra[1].Id, "");
            T303Refresh(c, 450); c.Mf.SetSelectedMappings(new[] { "t310-a", "t310-b" });
            grab = MappingCenter(c, "t310-b");
            MappingPointer(c, PreviewPatternPointerKind.Down, grab);
            MappingPointer(c, PreviewPatternPointerKind.Move, new Point(-100000, grab.Y));
            draftIndex = (int)typeof(MainFormPatternPainter).GetField("_dragTrackIndex", priv).GetValue(c.Prod);
            Check("SV multi-drag far-left clamp never sends another selected bar into osu fixed track", draftIndex == 3, "draft=" + draftIndex);
            c.Prod.ReleaseDraftAndCapture();

            // Internal read-only group and hidden tracks also constrain the common offset.
            var geometry = new PreviewGeometrySnapshot { Tracks = new[]
            {
                new PatternTrack { Index = 0, TrackId = "base", Kind = PatternTrackKind.OsuBase, Rect = new Rectangle(0,0,100,400) },
                ClampTrack(1,"a"), ClampTrack(2,"layergroup:test"), ClampTrack(3,"b"), ClampTrack(4,"hidden"), ClampTrack(5,"c")
            } };
            geometry.Bars = new[] { new PreviewBarSnapshot { TrackId = "a", TrackIndex = 1 }, new PreviewBarSnapshot { TrackId = "b", TrackIndex = 3 } };
            geometry.Tracks[4].Visible = false;
            typeof(MainFormPatternPainter).GetField("_dragMembers", priv).SetValue(c.Prod, new List<PreviewBarSnapshot>
            { new PreviewBarSnapshot { TrackId = "a" }, new PreviewBarSnapshot { TrackId = "b" } });
            typeof(MainFormPatternPainter).GetField("_dragAnchorTrack", priv).SetValue(c.Prod, 1);
            typeof(MainFormPatternPainter).GetMethod("PrepareMultiTrackOffsets", priv).Invoke(c.Prod, new object[] { geometry });
            var offsets = (List<int>)typeof(MainFormPatternPainter).GetField("_dragTrackOffsets", priv).GetValue(c.Prod);
            Check("multi-track valid offsets exclude fixed, hidden and collapsed read-only targets", offsets.SequenceEqual(new[] { 0, 2 }), string.Join(",", offsets));
            typeof(MainFormPatternPainter).GetMethod("ClampMultiTrack", priv).Invoke(c.Prod, new object[] { geometry, 225 });
            int inside = (int)typeof(MainFormPatternPainter).GetField("_dragTrackIndex", priv).GetValue(c.Prod);
            typeof(MainFormPatternPainter).GetMethod("ClampMultiTrack", priv).Invoke(c.Prod, new object[] { geometry, 100000 });
            int right = (int)typeof(MainFormPatternPainter).GetField("_dragTrackIndex", priv).GetValue(c.Prod);
            Check("pointer over internal read-only track resolves to nearest all-legal common offset", inside == 1 && right == 3, inside + "/" + right);
            c.Prod.ReleaseDraftAndCapture();
            // Restore the ordinary fixture before exercising clipboard transactions.
            second = FindBar(c.Doc, "t310-b");
            foreach (SvLayerData layer in c.Doc.SvLayers) layer.Bars.Remove(second);
            second.LayerId = original.Id; c.Doc.SvLayers[0].Bars.Add(second);
            c.Doc.SvLayers.RemoveRange(1, 3); c.Mf.RefreshSvTrackHost();
        }

        static PatternTrack ClampTrack(int index, string id)
        { return new PatternTrack { Index = index, TrackId = id, Kind = PatternTrackKind.Layer, Rect = new Rectangle(index * 100, 0, 100, 400) }; }

        static void TestMappingClipboardProduction(T297Ctx c)
        {
            string source = c.Project.Sheets[0].Id, second = c.Project.Sheets[1].Id;
            SvLayerData layer = c.Doc.SvLayers[0];
            layer.Bars[0].Participates = false; layer.Bars[0].RemarkName = "原规则";
            layer.Bars[1].RuleOverride = SvRuleKind.Merge;
            var group = new SvMappingGroupData("clipgroup", source, "普通组");
            var compoundGroup = new SvMappingGroupData("compoundgroup", "", "复合组") { Kind = SvMappingGroupKind.Composite };
            c.Doc.SvMappingGroups.Add(group); c.Doc.SvMappingGroups.Add(compoundGroup);
            layer.Bars[0].MappingGroupId = group.Id;
            var settings = new SvBatchSettings { UseNotes = true, NoteChordMask = 3, UseBookmarks = true,
                BeatGridMask = 5, HeadPeriodPoints = 4, TailCandidateOffset = 2, InactiveLength = 1 };
            var batch = new SvBatchMappingData("clipbatch", "批量", source, group.Id, 600, 1000, false,
                new[] { ClipMember("m1",layer.Id,source,600,700), ClipMember("m2",layer.Id,source,900,1000) }, settings);
            batch.Members[0].RuleOverride = null;
            var gradient = new SvGradientSettings(2, SvGradientEdgeMode.Extrapolate, SvGradientEdgeMode.Hold,
                new[] { new SvGradientKey(0,source),new SvGradientKey(1,second) });
            var compound = new SvBatchMappingData("clipcompound", "复合", source, compoundGroup.Id, 1100, 1400, true,
                new[] { ClipMember("c1",layer.Id,source,1100,1200), ClipMember("c2",layer.Id,source,1300,1400) }, settings, gradient);
            var detached = new SvBarData("clipdetached", layer.Id, second, 1500, 1600) { Detached = true, RuleOverride = SvRuleKind.Restore,
                Snapshot = new SvDetachedSnapshot(2, new[] { new SvSegmentData(1, 3, RowKind.Manual, 1) }) };
            layer.Batches.Add(batch); layer.Batches.Add(compound); layer.Bars.Add(detached);
            c.Mf.RefreshSvTrackHost(); T303Refresh(c, 2000);
            var memory = new MappingMemoryClipboard(); c.Mf.MappingClipboard = memory;
            string[] ids = { "t310-a", "t310-b", batch.Id, compound.Id, detached.Id };
            c.Mf.SetSelectedMappings(ids);
            string error;
            Check("mapping project clipboard token is stable and distinct", MappingClipboardCodec.ProjectToken(c.Project) == MappingClipboardCodec.ProjectToken(c.Project)
                && MappingClipboardCodec.ProjectToken(c.Project) != MappingClipboardCodec.ProjectToken(new Doc()), "");
            bool copied = c.Mf.TryCopySelectedMappings(out error);
            Check("mixed ordinary, batch and compound selection copies via injected clipboard", copied && memory.Writes == 1
                && memory.Text.StartsWith("映射条", StringComparison.Ordinal) && memory.Payload.Length > 0, error);
            MappingClipboardData decoded;
            bool decodedOk = MappingClipboardCodec.TryDecode(memory.Payload, out decoded, out error);
            Check("clipboard payload is self-contained with settings, groups and compound key references", decodedOk && decoded.Layers.Count == 1
                && decoded.Groups.Count == 2 && SvBatchSettings.Same(decoded.Layers[0].Batches[0].Settings, settings)
                && SvGradientSettings.Same(decoded.Layers[0].Batches[1].Gradient, gradient), error);
            Check("batch members freeze inherited rules at copy time", decodedOk && decoded.Layers[0].Batches[0].Members[0].RuleOverride == layer.DefaultRule,
                "original override=" + batch.Members[0].RuleOverride);
            if (!copied || !decodedOk) return;
            int before = c.Undo.Count(c.Project, c.Doc.Id);
            c.Pv.SeekMappingTime(2000.125);
            bool pasted = c.Mf.TryPasteMappings(out error);
            SvLayerData after = c.Doc.SvLayers[0];
            var pastedBars = after.Bars.Where(b => !ids.Contains(b.Id)).ToList();
            var pastedBatches = after.Batches.Where(b => !ids.Contains(b.Id)).ToList();
            Check("paste anchors earliest start exactly and preserves relative timing, rules and participation", pasted && pastedBars.Count == 3
                && pastedBars.Any(b => b.StartMs == 2000.125 && b.EndMs == 2200.125 && b.RuleOverride == SvRuleKind.Restore && !b.Participates && b.RemarkName == "原规则")
                && pastedBars.Any(b => b.StartMs == 2300.725 && b.RuleOverride == SvRuleKind.Merge), error);
            Check("paste preserves detached snapshot, independent IDs and original group/layer membership", pasted
                && pastedBars.All(b => !ids.Contains(b.Id) && b.LayerId == layer.Id)
                && pastedBars.Any(b => b.Detached && b.Snapshot != detached.Snapshot && b.Snapshot.Segments[0].Sv == 3)
                && pastedBars.Any(b => b.MappingGroupId == group.Id) && c.Mf.SelectedMappingIds.Count == 5, "");
            Check("generated parents keep recipes, independent member IDs and both compound key sources", pastedBatches.Count == 2
                && pastedBatches.SelectMany(b => b.Members).All(b => !new[] { "m1", "m2", "c1", "c2" }.Contains(b.Id))
                && pastedBatches.All(b => b.Members.All(m => m.LayerId == after.Id && m.SourceSheetId == b.SourceSheetId))
                && !pastedBatches[0].Participates && SvBatchSettings.Same(pastedBatches[0].Settings, settings)
                && SvGradientSettings.Same(pastedBatches[1].Gradient, gradient), "");
            Check("mixed mapping paste records exactly one undo", pasted && c.Undo.Count(c.Project, c.Doc.Id) == before + 1, "");
            var committed = c.Doc.SvLayers; bool dirty = c.Project.Dirty;
            c.Pv.SeekMappingTime(0);
            Check("paste conflict rejects the entire set without dirty, model or undo writes", !c.Mf.TryPasteMappings(out error)
                && error.Contains("重叠") && ReferenceEquals(committed, c.Doc.SvLayers) && c.Project.Dirty == dirty
                && c.Undo.Count(c.Project, c.Doc.Id) == before + 1, error);
            string goodPayload = memory.Payload; memory.Payload = "bad";
            Check("invalid clipboard payload is zero-write", !c.Mf.TryPasteMappings(out error) && ReferenceEquals(committed, c.Doc.SvLayers)
                && c.Undo.Count(c.Project, c.Doc.Id) == before + 1, error); memory.Payload = goodPayload;
            Check("one mapping undo removes all pasted parents and members", c.Mf.TryUndoBeatmapEdit()
                && c.Doc.SvLayers[0].Bars.Count == 3 && c.Doc.SvLayers[0].Batches.Count == 2
                && c.Undo.Count(c.Project, c.Doc.Id) == before, "");
            TestMappingClipboardFocus(c, memory, ids);
            TestMappingForeignPaste(c, decoded);
            TestMappingCrossPage(c, memory, ids);
        }

        static SvBarData ClipMember(string id, string layer, string source, double start, double end)
        { return new SvBarData(id, layer, source, start, end) { RuleOverride = SvRuleKind.KeepBase }; }

        static void TestMappingClipboardFocus(T297Ctx c, MappingMemoryClipboard clipboard, string[] ids)
        {
            const BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
            int reads = clipboard.Reads, writes = clipboard.Writes;
            foreach (Control input in new Control[] { new TextBox(), new ComboBox(), new DataGridView() })
            {
                input.SetBounds(0, 0, 180, 24); c.Mf.Controls.Add(input); input.BringToFront(); input.Focus();
                bool copy = c.Mf.HandleMappingClipboardKey(Keys.Control | Keys.C);
                bool paste = c.Mf.HandleMappingClipboardKey(Keys.Control | Keys.V);
                Check("mapping clipboard leaves native " + input.GetType().Name + " copy/paste untouched", input.ContainsFocus
                    && !copy && !paste && clipboard.Reads == reads && clipboard.Writes == writes, "focus=" + input.ContainsFocus);
                c.Mf.Controls.Remove(input); input.Dispose();
            }
            c.Pv.Focus();
            typeof(BeatmapPreview).GetField("_noteFocus", priv).SetValue(c.Pv, true);
            Check("focused Note clipboard route has priority over mapping paste", !c.Mf.HandleMappingClipboardKey(Keys.Control | Keys.V)
                && clipboard.Reads == reads, "");
            typeof(BeatmapPreview).GetField("_noteFocus", priv).SetValue(c.Pv, false);
            var manager = (MappingManagerPanel)typeof(MainForm).GetField("_mappingManager", priv).GetValue(c.Mf);
            c.Mf.SetSelectedMappings(ids); manager.Focus();
            Check("mapping manager selection uses the window Ctrl+C route", c.Mf.HandleMappingClipboardKey(Keys.Control | Keys.C)
                && clipboard.Writes == writes + 1, "managerFocus=" + manager.ContainsFocus);
        }

        sealed class MappingPasteProvider : ISvBarEditProvider
        {
            public Doc Project { get; set; }
            public BeatmapDoc CurrentBeatmap { get; set; }
            internal ISet<string> Allowed;
            internal BeatmapDoc Candidate;
            public bool TryCommit(BeatmapDoc candidate, out string error)
            { return BeatmapEditCommit.TryCommitForPaste(Project, CurrentBeatmap, candidate, Allowed, out Candidate, out error); }
            public bool TryUndo() { return false; }
        }

        static void TestMappingForeignPaste(T297Ctx c, MappingClipboardData data)
        {
            var foreign = new Doc(); foreign.Sheets.Add(c.Project.Sheets[0]); // Deliberately collide with an existing source ID.
            var target = new BeatmapDoc("foreign"); foreign.Beatmaps.Add(target);
            var provider = new MappingPasteProvider { Project = foreign, CurrentBeatmap = target };
            var session = new SvBarEditSession(foreign, target.Id, provider);
            IList<string> added; string error;
            bool staged = session.PasteMappingItems(data, 10.5, out added, out error); provider.Allowed = session.PastedMappingIds;
            bool committed = staged && session.TryCommit(out error);
            BeatmapDoc candidate = provider.Candidate;
            Check("cross-project paste avoids same-ID source binding and remaps all compound keys consistently", committed
                && candidate.SvLayers[0].Bars.All(b => foreign.FindSheetById(b.SourceSheetId) == null)
                && candidate.SvLayers[0].Batches.All(b => foreign.FindSheetById(b.SourceSheetId) == null
                    && (!b.IsCompound || b.Gradient.Keys.All(k => foreign.FindSheetById(k.SourceSheetId) == null)))
                && candidate.SvLayers[0].Batches[1].Gradient.Keys[0].SourceSheetId == candidate.SvLayers[0].Batches[1].SourceSheetId,
                error);
            if (!committed) return;
            BeatmapDoc unused;
            Check("ordinary edit API still rejects pasted non-default new rules without explicit paste authorization",
                !BeatmapEditCommit.TryCommitForEdit(foreign, target, candidate, out unused, out error), error);
            string path = Path.Combine(Path.GetTempPath(), "mapping-clipboard-roundtrip.svproj");
            var saved = new Doc(); saved.Sheets.Add(T310Source("unrelated", "1")); saved.Beatmaps.Add(candidate); ProjectFile.Save(saved, path);
            BeatmapDoc reopened = ProjectFile.Load(path).Beatmaps[0];
            Check("pasted batch recipes, groups, snapshots and missing references survive existing project format", reopened.SvLayers.Count == 1 && reopened.SvLayers[0].Batches.Count == 2
                && reopened.SvMappingGroups.Count == 2 && reopened.SvLayers[0].Bars.Any(b => b.Detached && b.Snapshot != null)
                && SvBatchSettings.Same(reopened.SvLayers[0].Batches[0].Settings, data.Layers[0].Batches[0].Settings)
                && reopened.SvLayers[0].Batches[1].Gradient.Keys[1].SourceSheetId == candidate.SvLayers[0].Batches[1].Gradient.Keys[1].SourceSheetId,
                "layers=" + reopened.SvLayers.Count + " diagnostics=" + string.Join(";", reopened.SvDiagnostics));
        }

        static void TestMappingCrossPage(T297Ctx c, MappingMemoryClipboard memory, string[] originals)
        {
            const BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(MainForm).GetMethod("NewBeatmapTab", priv).Invoke(c.Mf, null);
            c.Mf.LoadBeatmapFile(T308SamplePath());
            BeatmapDoc next = c.Mf.CurrentBeatmapDoc(); c.Pv.SeekMappingTime(200);
            string defaultLayerId = next.SvLayers[0].Id;
            string error; bool pasted = c.Mf.TryPasteMappings(out error);
            Check("same-project cross-page paste creates independent same-name layer and groups while retaining linked sources", pasted
                && next.SvLayers.Count == 2 && next.SvLayers[0].Id == defaultLayerId && next.SvLayers[0].MappingItemCount == 0
                && next.SvLayers[1].Id != c.Doc.SvLayers[0].Id
                && next.SvLayers[1].Name == c.Doc.SvLayers[0].Name && next.SvMappingGroups.Count == 2
                && next.SvMappingGroups.All(g => c.Doc.SvMappingGroups.All(old => old.Id != g.Id))
                && next.SvLayers[1].Bars.All(b => !originals.Contains(b.Id) && c.Project.FindSheetById(b.SourceSheetId) != null)
                && c.Doc.SvLayers[0].Bars.Count == 3, error);
            Check("cross-page paste is independently undoable as a whole", pasted && c.Mf.TryUndoBeatmapEdit()
                && next.SvLayers.Count == 1 && next.SvLayers[0].Id == defaultLayerId && next.SvLayers[0].MappingItemCount == 0, "");
            Check("mapping adapter owns both copy writes during the entire suite", memory.Writes == 2, "");
        }

        static void TestMappingClipboardKinds()
        {
            var data = new DataObject(); data.SetData(DataFormats.UnicodeText, "readable"); data.SetData(ClipFormats.Note, "private");
            Check("clipboard type label recognizes Note private format before readable text", ClipFormats.Detect(data) == ClipFormats.Kind.Note
                && ClipFormats.Name(ClipFormats.Kind.Note) == "Note", "");
            data.SetData(ClipFormats.Mapping, "mapping");
            Check("clipboard type label recognizes mappings before readable text", ClipFormats.Detect(data) == ClipFormats.Kind.Mapping
                && ClipFormats.Name(ClipFormats.Kind.Mapping) == "映射条", "");
        }
    }
}
