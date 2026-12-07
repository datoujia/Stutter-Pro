using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_88()
        {
            TestMappingBranchHitAreas();
            Console.WriteLine("---- 88. S2 普通映射数据、撤销与两级合成门控 ----");
            string fixture = T310CreateFixture("ordinary");
            if (fixture == null) { Check("S2 mapping fixture", false, ""); return; }
            T297Ctx c = T310Context(fixture, T310ChartRed());
            if (c == null) { Check("S2 mapping production host", false, ""); return; }
            try
            {
                TestUiRenewalControls(c);
                TestPatternSwitchPublishesLatestEdit(c);
                TestS2MultiMove(c);
                TestShiftMappingCreate(c);
                TestS2ManagerMultiSelection(c);
                TestS2MappingTransactions(c, fixture);
                TestS2MappingParticipation(c);
            }
            finally { T298Cleanup(c, fixture); }
            TestSpecialMappingGroups();
            TestMappingSourcePlot();
            TestMappingPatternGestures();
        }

        static void TestMappingPatternGestures()
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            string fixture = T310CreateFixture("ordinary");
            T297Ctx c = fixture == null ? null : T310Context(fixture, T310ChartRed());
            if (c == null) { Check("mapping pattern gestures fixture", false, ""); return; }
            try
            {
                c.Mf.SwitchView(MainForm.EditorView.Beatmap);
                var panel = (MappingManagerPanel)Field(c.Mf, "_mappingManager", hidden);
                Sheet first = c.Project.Sheets[0], second = c.Project.Sheets[1], active = c.Project.Current;
                string firstKey = "pattern:" + first.Id, secondKey = "pattern:" + second.Id;
                Point start = MappingRowPoint(panel, firstKey), finish = MappingRowPoint(panel, secondKey);
                panel.PressRow(start, 1, Keys.None);
                RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, finish.X, finish.Y, 0));
                RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, finish.X, finish.Y, 0));
                Check("mapping pattern drag reorders the project sheets without switching the active editor sheet",
                    c.Project.Sheets[0] == second && c.Project.Sheets[1] == first && c.Project.Current == active, "");
                Check("mapping pattern drag preserves stable source links",
                    FindBar(c.Doc, "t310-a").SourceSheetId == first.Id, "");

                Point title = MappingRowPoint(panel, firstKey);
                panel.PressRow(title, 2, Keys.None);
                RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 2, title.X, title.Y, 0));
                Check("mapping pattern text double click opens the corresponding pattern",
                    c.Project.Current == first && (MainForm.EditorView)Field(c.Mf, "_view", hidden) == MainForm.EditorView.Pattern, "");

                c.Mf.SwitchView(MainForm.EditorView.Beatmap);
                object entry = ((IDictionary)Field(panel, "_entries", hidden))[secondKey];
                int index = (int)Field(entry, "Index", BindingFlags.Instance | BindingFlags.Public);
                Rectangle row = (Rectangle)typeof(MappingManagerPanel).GetMethod("RowBounds", hidden).Invoke(panel, new object[] { index });
                Rectangle duplicateButton = (Rectangle)typeof(MappingManagerPanel).GetMethod("ActionBounds", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { row, 0, 5 });
                int count = c.Project.Sheets.Count;
                ClickDockRow(panel, new Point(duplicateButton.Left + duplicateButton.Width / 2, duplicateButton.Top + duplicateButton.Height / 2));
                Sheet copy = c.Project.Sheets[1];
                Check("mapping pattern duplicate action creates an adjacent copy with a new identity",
                    c.Project.Sheets.Count == count + 1 && copy.Id != first.Id && copy.Id != second.Id
                    && copy.Name.StartsWith(second.Name, StringComparison.Ordinal) && copy.Tables.Count == second.Tables.Count
                    && (MainForm.EditorView)Field(c.Mf, "_view", hidden) == MainForm.EditorView.Beatmap, "");

                for (int i = 0; i < 60; i++) c.Project.Sheets.Add(new Sheet("Scroll target " + i));
                c.Mf.RefreshSvTrackHost();
                object region = Field(panel, "_ordinary", hidden);
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public;
                var scroll = (VScrollBar)Field(region, "Scroll", fields);
                var bounds = (Rectangle)Field(region, "Bounds", fields);
                Point drag = MappingRowPoint(panel, secondKey);
                Point edge = new Point(drag.X, bounds.Bottom - 2);
                int visibleBottom = scroll.Value + scroll.LargeChange - 1;
                panel.PressRow(drag, 1, Keys.None);
                RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, edge.X, edge.Y, 0));
                DockPump(725);
                bool scrolled = scroll.Value > 0;
                RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, edge.X, edge.Y, 0));
                int position = c.Project.Sheets.IndexOf(second);
                Check("mapping pattern drag auto-scrolls into rows beyond the original viewport",
                    scrolled && position + 3 > visibleBottom, "new sheet index=" + position + ", initial bottom row=" + visibleBottom);
                int finalScroll = scroll.Value;
                DockPump(200);
                Check("mapping pattern drag stops edge scrolling when released", scroll.Value == finalScroll && !panel.Capture, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void TestMappingSourcePlot()
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            string fixture = T310CreateFixture("ordinary");
            T297Ctx c = fixture == null ? null : T310Context(fixture, T310ChartRed());
            if (c == null) { Check("mapping source plot fixture", false, ""); return; }
            try
            {
                typeof(MainForm).GetMethod("ApplyUi", hidden).Invoke(c.Mf, null);
                var panel = (MappingManagerPanel)Field(c.Mf, "_mappingManager", hidden);
                var plot = (MappingSourcePlot)Field(panel, "_sourcePlot", hidden);
                Func<SourcePatternOption> selected = () => (SourcePatternOption)Field(plot, "_source", hidden);
                string sourceId = c.Project.Sheets[0].Id, alternateId = c.Project.Sheets[1].Id;
                Point sourceRow = MappingRowPoint(panel, "pattern:" + sourceId);
                panel.PressRow(sourceRow, 1, Keys.None);
                RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sourceRow.X, sourceRow.Y, 0));
                SourcePatternOption source = selected();
                Check("mapping plot: selecting a source row uses its actual normalized main-table cycle",
                    source != null && source.SheetId == sourceId && source.State == SourcePatternState.Ok &&
                    source.Fragment.Segments[0].Sv == 2 && Math.Abs(source.Fragment.Segments.Sum(segment => segment.Ratio) - 1) < 1e-9, "");

                // Use the actual "+" action. Check the input before any group exists,
                // then cancel or commit through the production inline editor.
                foreach (bool commit in new[] { false, true })
                {
                    var before = panel.PlotBounds;
                    var header = MappingRowPoint(panel, "composite");
                    var ordinary = MappingRowPoint(panel, "ordinary", true);
                    bool ordered = ordinary.Y < before.Top && header.Y > before.Bottom;
                    Check("mapping regions: fixed sidebar orders ordinary, plot and composite", ordered && before.Width >= Ui.S(120), before.ToString());
                    panel.PressRow(ordinary, 1, Keys.None);
                    RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, ordinary.X, ordinary.Y, 0));
                    Check("mapping regions: collapsing ordinary preserves chart", before == panel.PlotBounds, "");
                    panel.PressRow(ordinary, 1, Keys.None);
                    RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, ordinary.X, ordinary.Y, 0));
                    object entry = ((IDictionary)Field(panel, "_entries", hidden))["composite"];
                    int index = (int)Field(entry, "Index", BindingFlags.Instance | BindingFlags.Public);
                    Rectangle row = (Rectangle)typeof(MappingManagerPanel).GetMethod("RowBounds",hidden).Invoke(panel,new object[]{index});
                    var plus = new Point(row.Right - Ui.S(12), header.Y);
                    panel.PressRow(plus, 1, Keys.None);
                    RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, plus.X, plus.Y, 0));
                    var editor = InlineNameEditor.Active;
                    var composite = MappingRowPoint(panel, "composite");
                    Check("mapping regions: first group names inside composite before commit",
                        editor != null && editor.Parent == panel && editor.Top >= composite.Y &&
                        editor.Top >= before.Bottom, editor == null ? "no editor" : editor.Bounds.ToString());
                    if (editor != null)
                    {
                        if (!commit) editor.Cancel();
                        else { editor.Text = "first composite"; editor.Accept(); }
                    }
                    Check("mapping regions: first group commit=" + commit,
                        c.Doc.SvMappingGroups.Any(g => g.Name == "first composite") == commit, "");
                }
                var bounds = panel.PlotBounds;
                using (var image = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(image, panel.ClientRectangle);
                    var cached = (Bitmap)Field(plot, "_image", hidden);
                    panel.DrawToBitmap(image, panel.ClientRectangle);
                    Check("mapping plot: renders once for each source and width", cached != null && ReferenceEquals(cached, Field(plot, "_image", hidden)), "");
                    int svPixels = 0, distancePixels = 0;
                    for (int y = Math.Max(0, bounds.Top); y < Math.Min(bounds.Bottom, image.Height); y++)
                    {
                        for (int x = bounds.Left; x < Math.Min(bounds.Right, image.Width); x++)
                        {
                            Color pixel = image.GetPixel(x, y);
                            if (pixel.B > 180 && pixel.R < 140) svPixels++;
                            if (pixel.R > 200 && pixel.G > 155 && pixel.B < 155) distancePixels++;
                        }
                    }
                    Check("mapping plot: normal draw paints both SV and distance in the chart region",
                        svPixels > Ui.S(20) && distancePixels > Ui.S(20), "SV pixels=" + svPixels + " distance pixels=" + distancePixels);
                }
                var cursor = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                panel.PressRow(cursor, 1, Keys.None);
                RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, cursor.X, cursor.Y, 0));
                Check("mapping plot: clicking the chart does not select or modify a mapping", selected() == source && c.Mf.SelectedMappingIds.Count == 0, "");

                c.Mf.SetMappingSource(alternateId, "");
                SourcePatternOption alternate = selected();
                Check("mapping plot: switching sources discards the old curve", alternate != null &&
                    alternate.SheetId == alternateId && alternate.Fragment.Segments[0].Sv == 3, "");
                c.Mf.SetMappingSource(sourceId, "");
                typeof(MainForm).GetMethod("DetachEditor", hidden).Invoke(c.Mf, new object[] { MainForm.EditorView.Pattern });
                Application.DoEvents();
                var patternWindow = (Form)Field(c.Mf, "_patternWindow", hidden);
                c.Mf.SwitchView(MainForm.EditorView.Pattern);
                c.Mf.SetMappingSource(sourceId, "");
                var grid = (PatternGrid)Field(c.Mf, "_grid", hidden);
                grid.Rows[0].Cells[2].Value = "4.25";
                typeof(MainForm).GetMethod("Recompute", hidden).Invoke(c.Mf, null);
                Check("mapping plot: detached pattern edits update the open mapping view",
                    patternWindow != null && selected() != null && selected().SheetId == sourceId && selected().Fragment.Segments[0].Sv == 4.25, "");
                c.Mf.SwitchView(MainForm.EditorView.Beatmap);
                if (patternWindow != null) patternWindow.Close();
                Application.DoEvents();
                c.Mf.SwitchView(MainForm.EditorView.Beatmap);
                c.Mf.SetMappingSource(sourceId, "");

                typeof(MainForm).GetMethod("DetachEditor", hidden).Invoke(c.Mf, new object[] { MainForm.EditorView.Beatmap });
                var beatmapWindow = (Form)Field(c.Mf, "_beatmapWindow", hidden);
                Check("mapping plot: detaching the beatmap carries the current plot in its host",
                    beatmapWindow != null && panel.FindForm() == beatmapWindow && selected() != null && selected().SheetId == sourceId, "");
                if (beatmapWindow != null) beatmapWindow.Close();
                Application.DoEvents();
                Check("mapping plot: docking the beatmap restores the same panel and source",
                    panel.FindForm() == c.Mf && selected() != null && selected().SheetId == sourceId, "");

                var empty = new Sheet("空白测试");
                c.Project.Sheets.Add(empty);
                c.Mf.RefreshSvTrackHost();
                c.Mf.SetMappingSource(empty.Id, "");
                Check("mapping plot: selecting an empty source replaces the previous curve with its empty state",
                    selected() != null && selected().SheetId == empty.Id && selected().State == SourcePatternState.Empty, "");
                c.Project.Sheets.Remove(empty);
                c.Mf.RefreshSvTrackHost();
                Check("mapping plot: deleting the selected source clears the cached curve", selected() == null, "");

                c.Mf.SetMappingSource(sourceId, "");
                typeof(MainForm).GetMethod("NewBeatmapTab", hidden).Invoke(c.Mf, null);
                Check("mapping plot: a different beatmap tab clears the transient source", selected() == null, "");
                c.Mf.SetMappingSource(sourceId, "");
                typeof(MainForm).GetMethod("NewDoc", hidden).Invoke(c.Mf, null);
                Check("mapping plot: a different project clears the previous project's source", c.Mf.SvTrackProject != c.Project && selected() == null, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void TestShiftMappingCreate(T297Ctx c)
        {
            const string trackId = "t310-layer";
            T303Refresh(c, 650);
            c.Mf.SetMappingTool(SvMappingTool.Ordinary);
            c.Mf.SetMappingSource(c.Project.Sheets[0].Id, "");
            PatternTrack track = Array.Find(c.Prod.LastGeometry.Tracks, item => item.TrackId == trackId);
            int x = track.Rect.Left + track.Rect.Width / 2 - c.Prod.ScrollOffset;
            Point anchor = new Point(x, (int)Math.Round(c.Pv.YOf(735.125)));
            Point moving = new Point(x, (int)Math.Round(c.Pv.YOf(975.125)));
            double start = c.Pv.TimeAtY(anchor.Y);
            c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Down,
                Buttons = MouseButtons.Left, Location = anchor, Shift = true, PatternHit = true });
            c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Move,
                Buttons = MouseButtons.Left, Location = moving, Shift = true, PatternHit = true });
            double before = c.Pv.JudgeTimeExact;
            int offset = c.Prod.ScrollOffset;
            var wheel = new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Wheel,
                Location = moving, Shift = true, WheelDelta = -120, PatternHit = true };
            bool handled = c.Prod.TryHandlePointer(wheel);
            RaiseMouse(c.Pv, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, moving.X, moving.Y, -120));
            double end = c.Pv.TimeAtY(moving.Y);
            c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Up,
                Buttons = MouseButtons.Left, Location = moving, Shift = true, PatternHit = true });
            var layer = c.Doc.SvLayers.Find(item => item.Id == trackId);
            SvBarData created = layer.Bars.Find(item => item.Id != "t310-a" && item.Id != "t310-b");
            Check("Shift drawing keeps its exact anchor and routes the wheel to timeline time",
                !handled && wheel.UseTimeWheel && c.Pv.JudgeTimeExact > before && c.Prod.ScrollOffset == offset
                && created != null && created.StartMs == start && created.EndMs == end,
                "handled=" + handled + " useTime=" + wheel.UseTimeWheel + " seek=" + before + "->" + c.Pv.JudgeTimeExact
                + " anchor=" + anchor + " end=" + moving + " expected=" + start + "/" + end
                + " created=" + (created == null ? "none" : created.StartMs + "/" + created.EndMs));
            if (created != null) c.Mf.TryUndoBeatmapEdit();
            c.Mf.SetMappingTool(SvMappingTool.SelectEdit);
        }

        static void TestSpecialMappingGroups()
        {
            string fixture = T310CreateFixture("ordinary");
            T297Ctx c = fixture == null ? null : T310Context(fixture, T310ChartRed());
            if (c == null) { Check("mapping groups fixture", false, ""); return; }
            try
            {
                const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                const string a = "t310-a", b = "t310-b", layerId = "t310-layer";
                string source = c.Project.Sheets[0].Id, second = c.Project.Sheets[1].Id;
                string detached, missing = "", compoundGroup = "", batch = "", compound = "", error;
                var setup = NewMappingSession(c);
                var gradient = new SvGradientSettings(1, SvGradientEdgeMode.Hold, SvGradientEdgeMode.Hold,
                    new[] { new SvGradientKey(0, source), new SvGradientKey(1, second) });
                var intervals = new List<SvBatchInterval> { new SvBatchInterval(1600, 1800), new SvBatchInterval(1800, 2000) };
                var generated = new SvBatchGenerationResult(1600, 2000, new SvBatchSettings(), intervals, 2, 0);
                var batchIntervals = new List<SvBatchInterval> { new SvBatchInterval(900, 1100), new SvBatchInterval(1100, 1300) };
                var batchGenerated = new SvBatchGenerationResult(900, 1300, new SvBatchSettings(), batchIntervals, 2, 0);
                bool ready = setup.AddMappingGroup("", "脱离子组", out detached, out error)
                    && setup.AddMappingGroup("", "缺源子组", SvMappingGroupKind.Missing, out missing, out error)
                    && setup.AddMappingGroup("", "复合组", SvMappingGroupKind.Composite, out compoundGroup, out error)
                    && setup.AddBatch(layerId, source, "", "批量退化", batchGenerated, out batch, out error)
                    && setup.SaveCompound("", layerId, "复合退化", generated, gradient, out compound, out error)
                    && setup.TryCommit(out error);
                Check("typed root group fixture", ready, error);
                if (!ready) return;

                TestTrackContextPatternChoices(c, layerId, a, b, batch, compound);

                var rows = (Dictionary<string, MappingManagerRow>)Field(c.Mf, "_mappingRows", priv);
                var panel = (MappingManagerPanel)Field(c.Mf, "_mappingManager", priv);
                var drop = typeof(MainForm).GetMethod("DropMappingRow", priv);
                var action = typeof(MainForm).GetMethod("ExecuteMappingRowAction", priv);
                string detachedKey = "group:" + detached, compositeKey = "group:" + compoundGroup;
                Check("detached and missing groups are under their special roots and composite groups are root-level",
                    rows["detached"].Children.Contains(rows[detachedKey]) && rows["missing"].Children.Contains(rows["group:" + missing])
                    && rows["composite"].Children.Contains(rows[compositeKey]), "");
                c.Mf.SetSelectedMappings(new[] { a });
                panel.RevealRow(detachedKey);
                Point start = MappingRowPoint(panel, "bar:" + a), end = MappingRowPoint(panel, detachedKey);
                panel.PressRow(start, 1, Keys.None);
                RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0));
                RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0));
                SvBarData bar = FindBar(c.Doc, a);
                Check("dragging a linked ordinary mapping into a detached subgroup freezes its current curve",
                    bar.Detached && bar.MappingGroupId == detached && bar.LayerId == layerId && bar.StartMs == 0
                    && bar.EndMs == 200 && bar.Snapshot.Segments[0].Sv == 2, "");
                T303Refresh(c, 100);
                bool selected;
                ContextMenuStrip detachedMenu = T298OpenMenu(c, a, out selected);
                Check("detached mapping context retains reverse and link without top-level patterns",
                    selected && !HasTopLevelPatternChoices(c, detachedMenu)
                    && T298FindItem(detachedMenu.Items, "逆向并关联新图案") != null, "");
                detachedMenu.Close();
                drop.Invoke(c.Mf, new object[] { "bar:" + a, "detached" });
                Check("a detached bar can be moved back to its special root", FindBar(c.Doc, a).MappingGroupId == "", "");

                c.Mf.SetSelectedMappings(new[] { b });
                action.Invoke(c.Mf, new object[] { "detached", MappingRowAction.SelectAll });
                Check("special-root selection checkbox selects descendants without replacing other selections",
                    c.Mf.SelectedMappingIds.Contains(a) && rows["detached"].SelectedCount == rows["detached"].MappingCount, "");
                action.Invoke(c.Mf, new object[] { "detached", MappingRowAction.SelectAll });
                Check("a checked group checkbox unselects its own descendants only",
                    c.Mf.SelectedMappingIds.SequenceEqual(new[] { b }) && rows["detached"].SelectedCount == 0, "");

                drop.Invoke(c.Mf, new object[] { "bar:" + compound, compositeKey });
                Check("a compound bar can be dragged into its root-level compound group",
                    rows[compositeKey].Children.Contains(rows["bar:" + compound]), "");
                var edit = NewMappingSession(c);
                string saved;
                Check("editing a compound bar preserves its group",
                    edit.SaveCompound(compound, layerId, "复合已改名", generated, gradient, out saved, out error)
                    && edit.TryCommit(out error) && c.Doc.SvLayers[0].Batches.Single(x => x.Id == compound).MappingGroupId == compoundGroup, error);
                action.Invoke(c.Mf, new object[] { compositeKey, MappingRowAction.ToggleEye });
                Check("compound group eye updates its members", rows[compositeKey].Eye == MappingEyeState.Closed
                    && !c.Doc.SvLayers[0].Batches.Single(x => x.Id == compound).Participates && c.Mf.TryUndoBeatmapEdit(), "");

                c.Mf.ConfirmMappingChangeForTest = delegate { return false; };
                drop.Invoke(c.Mf, new object[] { "bar:" + batch, "detached" });
                Check("canceling generated conversion leaves the batch unchanged", c.Doc.SvLayers[0].Batches.Any(x => x.Id == batch)
                    && !rows.ContainsKey("group:" + batch), "");
                c.Mf.ConfirmMappingChangeForTest = delegate { return true; };
                drop.Invoke(c.Mf, new object[] { "bar:" + batch, "detached" });
                Check("a batch dragged to detached becomes a named subgroup of frozen ordinary members",
                    !c.Doc.SvLayers[0].Batches.Any(x => x.Id == batch) && rows["detached"].Children.Contains(rows["group:" + batch])
                    && c.Doc.SvLayers[0].Bars.Count(x => x.MappingGroupId == batch && x.Detached && x.Snapshot.Segments[0].Sv == 2) == 2
                    && c.Mf.TryUndoBeatmapEdit(), "");
                drop.Invoke(c.Mf, new object[] { "bar:" + compound, "detached" });
                var frozen = c.Doc.SvLayers[0].Bars.Where(x => x.MappingGroupId == compound).OrderBy(x => x.StartMs).ToArray();
                Check("compound drop freezes each gradient member and undoes in one step", frozen.Length == 2
                    && frozen.All(x => x.Detached) && frozen[0].Snapshot.Segments[0].Sv == 2 && frozen[1].Snapshot.Segments[0].Sv == 3
                    && c.Mf.TryUndoBeatmapEdit() && c.Doc.SvLayers[0].Batches.Single(x => x.Id == compound).MappingGroupId == compoundGroup, "");

                action.Invoke(c.Mf, new object[] { compositeKey, MappingRowAction.Degenerate });
                Check("degenerating a compound group only releases its compound bars to the root",
                    !rows.ContainsKey(compositeKey) && rows["composite"].Children.Contains(rows["bar:" + compound])
                    && c.Doc.SvLayers[0].Batches.Single(x => x.Id == compound).IsCompound && c.Mf.TryUndoBeatmapEdit(), "");
                action.Invoke(c.Mf, new object[] { compositeKey, MappingRowAction.Delete });
                Check("deleting a compound group deletes its compound bars and is undoable",
                    !rows.ContainsKey(compositeKey) && !rows.ContainsKey("bar:" + compound) && c.Mf.TryUndoBeatmapEdit(), "");

                c.Project.Sheets.RemoveAt(1);
                c.Mf.RefreshSvTrackHost();
                drop.Invoke(c.Mf, new object[] { "bar:" + b, "group:" + missing });
                Check("missing-source subgroup keeps the original source identity", FindBar(c.Doc, b).SourceSheetId == second
                    && FindBar(c.Doc, b).MappingGroupId == missing && rows["group:" + missing].Children.Contains(rows["bar:" + b]), "");
                TestMissingMappingDrop(c, panel, rows, b, source, second, missing);
                string save = Path.Combine(Path.GetTempPath(), "special-mapping-groups.svproj");
                ProjectFile.Save(c.Project, save);
                BeatmapDoc opened = ProjectFile.Load(save).Beatmaps[0];
                Check("typed groups and memberships round trip", !opened.SvUnsupported
                    && File.ReadAllText(save).Contains("bmpsv=6") && opened.SvMappingGroups.Single(x => x.Id == missing).Kind == SvMappingGroupKind.Missing
                    && opened.SvMappingGroups.Single(x => x.Id == compoundGroup).Kind == SvMappingGroupKind.Composite
                    && FindBar(opened, b).MappingGroupId == missing
                    && opened.SvLayers[0].Batches.Single(x => x.Id == compound).MappingGroupId == compoundGroup, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void TestMissingMappingDrop(T297Ctx c, MappingManagerPanel panel, Dictionary<string, MappingManagerRow> rows,
            string barId, string source, string missingSource, string missingGroup)
        {
            string error, targetGroup;
            var setup = NewMappingSession(c);
            bool ready = setup.AddMappingGroup(source, "重联目标", out targetGroup, out error) && setup.TryCommit(out error);
            Check("missing mapping relink target subgroup exists", ready, error);
            if (!ready) return;

            string barKey = "bar:" + barId, targetKey = "group:" + targetGroup;
            SvBarData before = FindBar(c.Doc, barId);
            int undoBefore = c.Undo.Count(c.Project, c.Doc.Id);
            int prompts = 0;
            c.Mf.ConfirmMappingChangeForTest = delegate { prompts++; return false; };
            try
            {
                Action<Point> drag = delegate(Point end)
                {
                    c.Mf.SetSelectedMappings(new[] { barId });
                    Point start = MappingRowPoint(panel, barKey);
                    panel.PressRow(start, 1, Keys.None);
                    RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0));
                    RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0));
                };
                panel.RevealRow(targetKey);
                Point destination = MappingRowPoint(panel, targetKey);
                drag(new Point(-Ui.S(8), destination.Y));
                Check("releasing outside the tree leaves missing source, group, and undo unchanged",
                    prompts == 0 && FindBar(c.Doc, barId).SourceSheetId == missingSource
                    && FindBar(c.Doc, barId).MappingGroupId == missingGroup && c.Undo.Count(c.Project, c.Doc.Id) == undoBefore, "");
                drag(destination);
                SvBarData relinked = FindBar(c.Doc, barId);
                bool moved = relinked.SourceSheetId == source && relinked.MappingGroupId == targetGroup;
                Check("missing-source drop relinks the same bar in its destination group without confirmation",
                    prompts == 0 && !panel.Capture && !relinked.Detached && moved
                    && relinked.MappingGroupId == targetGroup && rows[targetKey].Children.Contains(rows[barKey])
                    && relinked.LayerId == before.LayerId && relinked.StartMs == before.StartMs && relinked.EndMs == before.EndMs
                    && relinked.Participates == before.Participates && relinked.RuleOverride == before.RuleOverride
                    && c.Undo.Count(c.Project, c.Doc.Id) == undoBefore + 1, "");
                Check("one undo restores missing source and subgroup after drag", moved && c.Mf.TryUndoBeatmapEdit()
                    && FindBar(c.Doc, barId).SourceSheetId == missingSource && FindBar(c.Doc, barId).MappingGroupId == missingGroup
                    && rows["group:" + missingGroup].Children.Contains(rows[barKey]), "");
            }
            finally { c.Mf.ConfirmMappingChangeForTest = null; }
        }

        static void TestTrackContextPatternChoices(T297Ctx c, string layerId, string first, string second,
            string batch, string compound)
        {
            bool selected;
            var mappings = new[] { first, batch, compound };
            var times = new[] { 100, 1100, 1800 };
            for (int i = 0; i < mappings.Length; i++)
            {
                string mapping = mappings[i];
                T303Refresh(c, times[i]);
                var menu = T298OpenMenu(c, mapping, out selected);
                string action = mapping == first ? "精确编辑开始/结束时间…" : "编辑批量映射…";
                ToolStripMenuItem edit = T298FindItem(menu.Items, action);
                Check("track mapping context omits top-level patterns while retaining edit for " + mapping,
                    (selected || c.Mf.SelectedMappingIds.Contains(mapping)) && menu.Visible
                    && !HasTopLevelPatternChoices(c, menu) && edit != null && edit.Enabled,
                    "selection=" + string.Join(",", c.Mf.SelectedMappingIds) + " menu=" + menu.Visible
                    + " edit=" + (edit != null && edit.Enabled));
                menu.Close();
            }

            T303Refresh(c, 100);
            c.Mf.SetSelectedMappings(new[] { first, second });
            var multi = T298OpenMenu(c, first, out selected);
            Check("track mapping context retains the multi-selection and offers deletion",
                c.Mf.SelectedMappingIds.Count == 2 && !HasTopLevelPatternChoices(c, multi)
                && T298FindItem(multi.Items, "删除选中长条") != null, "");
            multi.Close();

            T303Refresh(c, 700);
            var empty = OpenEmptyTrackMenu(c, layerId, 700);
            Check("empty track context omits source choices and retains layer actions",
                empty.Visible && c.Mf.SelectedMappingIds.Count == 0 && !HasTopLevelPatternChoices(c, empty)
                && T298FindItem(empty.Items, "删除空图层") != null, "");
            empty.Close();

            T303Refresh(c, 100);
            var reopened = T298OpenMenu(c, first, out selected);
            Check("track context removes source choices when reopened over a mapping",
                selected && reopened.Visible && !HasTopLevelPatternChoices(c, reopened), "");
            reopened.Close();
        }

        static SvBarEditSession NewMappingSession(T297Ctx c)
        {
            return new SvBarEditSession(c.Project, c.Doc.Id, new MainFormSvEditProvider(c.Mf, c.Project, c.Doc));
        }

        static void TestPatternSwitchPublishesLatestEdit(T297Ctx c)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            // T298 swaps fixture sheets into the document after creating the form.
            typeof(MainForm).GetMethod("ApplyUi", priv).Invoke(c.Mf, null);
            c.Mf.SwitchView(MainForm.EditorView.Pattern);
            var grid = (PatternGrid)Field(c.Mf, "_grid", priv);
            bool committed = true;
            foreach (string value in new[] { "4", "6", "7.25" })
            {
                grid.OpenInline(0, 2);
                var editor = (TextBox)Field(grid, "_inline", priv);
                if (!grid.IsInlineEditing || editor == null)
                {
                    committed = false;
                    break;
                }
                editor.Text = value;
                if (value != "7.25") grid.CommitInline();
            }
            c.Mf.SwitchView(MainForm.EditorView.Beatmap);
            T303Refresh(c, 400);
            var existing = c.Prod.LastGeometry.Bars.FirstOrDefault(bar => bar.Id == "t310-a");
            Check("switching from the actively edited cell refreshes the existing mapping immediately",
                committed && existing != null && existing.Curve != null && existing.Curve.MaxSv == 7.25,
                existing == null || existing.Curve == null ? "no projection" : existing.Curve.MaxSv.ToString());
            var add = NewMappingSession(c);
            string id, error;
            bool created = add.AddBar("t310-layer", c.Project.Sheets[0].Id, "", 700, 800, SvRuleKind.KeepBase, out id, out error)
                && add.TryCommit(out error);
            if (created) T303Refresh(c, 400);
            var added = c.Prod.LastGeometry.Bars.FirstOrDefault(bar => bar.Id == id);
            Check("new mapping uses the latest source edit on the same visit", created && added != null
                && added.Curve != null && added.Curve.MaxSv == 7.25, error);
            if (created) c.Mf.TryUndoBeatmapEdit();
            c.Mf.SwitchView(MainForm.EditorView.Pattern);
            grid.Rows[0].Cells[2].Value = "2";
            c.Mf.SwitchView(MainForm.EditorView.Beatmap);
        }

        static void TestS2MultiMove(T297Ctx c)
        {
            const string a = "t310-a", b = "t310-b", source = "t310-layer";
            string other, error, obstruction = "";
            var setup = NewMappingSession(c);
            bool ready = setup.AddLayer("目标轨道", out other, out error)
                && setup.AddBar(other, c.Project.Sheets[0].Id, "", 850, 1050, SvRuleKind.KeepBase, out obstruction, out error)
                && setup.TryCommit(out error);
            Check("multi-move fixture", ready, error);
            if (!ready) return;
            T303Refresh(c, 500);
            Point first = MappingCenter(c, a), second = MappingCenter(c, b);
            MappingPointer(c, PreviewPatternPointerKind.Down, first, true);
            MappingPointer(c, PreviewPatternPointerKind.Down, second, true);
            Check("Ctrl toggles two mappings through the preview pointer handler", c.Mf.SelectedMappingIds.Count == 2, "");
            MappingPointer(c, PreviewPatternPointerKind.Down, second, true);
            Check("Ctrl removes a mapping without clearing the other", c.Mf.SelectedMappingIds.SequenceEqual(new[] { a }), "");
            MappingPointer(c, PreviewPatternPointerKind.Down, second, true);
            PatternTrack target = T303Track(c, other);
            int targetX = target.Rect.Left + target.Rect.Width / 2 - c.Prod.ScrollOffset;
            Point horizontal = new Point(targetX, first.Y);
            MappingPointer(c, PreviewPatternPointerKind.Down, first);
            MappingPointer(c, PreviewPatternPointerKind.Move, horizontal);
            var moved = MappingPointer(c, PreviewPatternPointerKind.Up, horizontal);
            Check("a horizontal pointer drag translates both mappings to the target layer together",
                moved.AfterCaptureReleased == null && FindBar(c.Doc, a).LayerId == other && FindBar(c.Doc, b).LayerId == other
                && FindBar(c.Doc, a).StartMs == 0 && FindBar(c.Doc, b).StartMs == 300.6
                && c.Mf.SelectedMappingIds.Count == 2, "");
            bool undone = moved.AfterCaptureReleased == null && c.Mf.TryUndoBeatmapEdit();
            Check("one undo restores both original layers", undone && FindBar(c.Doc, a).LayerId == source
                && FindBar(c.Doc, b).LayerId == source, "");

            T303Refresh(c, 400);
            c.Mf.SetSelectedMappings(new[] { a, b });
            first = MappingCenter(c, a);
            int timeShift = (int)Math.Round(c.Pv.YOf(700) - c.Pv.YOf(100));
            Point later = new Point(first.X, first.Y + timeShift);
            MappingPointer(c, PreviewPatternPointerKind.Down, first);
            MappingPointer(c, PreviewPatternPointerKind.Move, later);
            moved = MappingPointer(c, PreviewPatternPointerKind.Up, later);
            double snapped = FindBar(c.Doc, a).StartMs;
            var grid = c.Pv.LastGridSnapshotForTest;
            Check("only the grabbed start snaps and all other endpoints keep one time offset",
                moved.AfterCaptureReleased == null && snapped > 0 && grid != null
                && grid.Lines.Any(line => line.Time == snapped)
                && FindBar(c.Doc, a).EndMs == 200 + snapped
                && FindBar(c.Doc, b).StartMs == 300.6 + snapped && FindBar(c.Doc, b).EndMs == 500 + snapped, "");
            if (snapped > 0) c.Mf.TryUndoBeatmapEdit();

            T303Refresh(c, 400);
            c.Mf.SetSelectedMappings(new[] { a, b });
            first = MappingCenter(c, a);
            Point blocked = new Point(targetX, first.Y + timeShift);
            MappingPointer(c, PreviewPatternPointerKind.Down, first);
            MappingPointer(c, PreviewPatternPointerKind.Move, blocked);
            var rejected = MappingPointer(c, PreviewPatternPointerKind.Up, blocked);
            Check("a blocked multi-drag schedules the error dialog after capture releases",
                rejected.AfterCaptureReleased != null && FindBar(c.Doc, a).StartMs == 0
                && FindBar(c.Doc, a).LayerId == source && FindBar(c.Doc, b).LayerId == source, "");

            var overlap = NewMappingSession(c);
            Check("one destination overlap rejects the whole transaction", !overlap.MoveBarsTogether(new[]
            {
                new SvBarEditSession.BarPlacement(a, other, 500, 700),
                new SvBarEditSession.BarPlacement(b, other, 800.6, 1000)
            }, out error) && error.Contains("重叠") && !overlap.HasChanges
                && FindBar(c.Doc, a).LayerId == source && FindBar(c.Doc, b).LayerId == source, error);
            var shift = NewMappingSession(c);
            Check("staged translation accepts reuse of vacated spans and shared endpoints", shift.MoveBarsTogether(new[]
            {
                new SvBarEditSession.BarPlacement(a, source, 300.6, 500.6),
                new SvBarEditSession.BarPlacement(b, source, 500.6, 700)
            }, out error) && shift.TryCommit(out error)
                && FindBar(c.Doc, a).EndMs == FindBar(c.Doc, b).StartMs && c.Mf.TryUndoBeatmapEdit(), error);
            if (undone) c.Mf.TryUndoBeatmapEdit();
            c.Mf.SetSelectedMappings(null);
        }

        static Point MappingCenter(T297Ctx c, string id)
        {
            var bar = c.Prod.LastGeometry.Bars.First(item => item.Id == id);
            return new Point(bar.Rect.Left + bar.Rect.Width / 2 - c.Prod.ScrollOffset, bar.Rect.Top + bar.Rect.Height / 2);
        }

        static PreviewPatternPointerEvent MappingPointer(T297Ctx c, PreviewPatternPointerKind kind, Point point, bool control = false)
        {
            var e = new PreviewPatternPointerEvent { Kind = kind, Buttons = MouseButtons.Left,
                Location = point, PatternHit = true, Control = control };
            c.Prod.TryHandlePointer(e);
            return e;
        }

        static void TestS2ManagerMultiSelection(T297Ctx c)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            const string a = "t310-a", b = "t310-b";
            var panel = (MappingManagerPanel)Field(c.Mf, "_mappingManager", priv);
            c.Mf.SetSelectedMappings(new[] { a, b });
            var keys = (HashSet<string>)Field(panel, "_selected", priv);
            Check("preview selection is mirrored by the manager", keys.SetEquals(new[] { "bar:" + a, "bar:" + b }), "");
            c.Mf.SetSelectedMappings(null);
            Point first = MappingRowPoint(panel, "bar:" + a), second = MappingRowPoint(panel, "bar:" + b);
            panel.PressRow(first, 1, Keys.Control);
            panel.PressRow(second, 1, Keys.Control);
            Check("Ctrl on manager rows selects both preview mappings", c.Mf.SelectedMappingIds.Count == 2, "");
            panel.PressRow(first, 1, Keys.Shift);
            RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, second.X, second.Y, 0));
            Check("Shift brush updates the visible selection range while held",
                c.Mf.SelectedMappingIds.SequenceEqual(new[] { b }), "");
            RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, first.X, first.Y, 0));
            Check("Shift release selects the range of leaf mappings across groups", c.Mf.SelectedMappingIds.Count == 2, "");

            string destination = c.Project.Sheets[1].Id;
            string group, error;
            var setup = NewMappingSession(c);
            bool ready = setup.AddMappingGroup(destination, "批量移动目标", out group, out error) && setup.TryCommit(out error);
            Check("manager drop fixture", ready, error);
            if (!ready) return;
            string groupKey = "group:" + group;
            string rootKey = "pattern:" + destination;
            Point rootChevron = MappingRowPoint(panel, rootKey, true);
            RaiseMouse(panel, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, rootChevron.X, rootChevron.Y, 0));
            RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, rootChevron.X, rootChevron.Y, 0));
            first = MappingRowPoint(panel, "bar:" + a);
            panel.PressRow(first, 1, Keys.None);
            RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, rootChevron.X, rootChevron.Y, 0));
            typeof(MappingManagerPanel).GetMethod("ExpandDropTarget", priv).Invoke(panel, new object[] { null, EventArgs.Empty });
            Point groupPoint = MappingRowPoint(panel, groupKey);
            Check("drag hover on a closed chevron reveals the child group", !groupPoint.IsEmpty, "");
            RaiseMouse(panel, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, groupPoint.X, groupPoint.Y, 0));
            RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, groupPoint.X, groupPoint.Y, 0));
            bool moved = FindBar(c.Doc, a).MappingGroupId == group && FindBar(c.Doc, b).MappingGroupId == group
                && FindBar(c.Doc, a).SourceSheetId == destination && FindBar(c.Doc, b).SourceSheetId == destination;
            Check("manager drop moves both selected rows and changes source in one undo", moved
                && c.Mf.TryUndoBeatmapEdit() && FindBar(c.Doc, a).SourceSheetId == c.Project.Sheets[0].Id
                && FindBar(c.Doc, b).MappingGroupId.Length == 0, "");

            c.Mf.SetSelectedMappings(new[] { a, b });
            first = MappingRowPoint(panel, "bar:" + a);
            int prompts = 0;
            c.Prod.ConfirmMappingItemsDeleteForTest = delegate(int count, int generated) { prompts++; return count == 2; };
            RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Right, 1, first.X, first.Y, 0));
            var menu = (ContextMenuStrip)Field(panel, "_selectionMenu", priv);
            bool offered = menu.Visible && menu.Items[0].Text == "删除所选映射";
            if (offered) menu.Items[0].PerformClick();
            menu.Close();
            c.Prod.ConfirmMappingItemsDeleteForTest = null;
            Check("manager multi-selection menu deletes both selected mappings in one transaction", offered
                && prompts == 1 && FindBar(c.Doc, a) == null && FindBar(c.Doc, b) == null
                && c.Mf.TryUndoBeatmapEdit() && FindBar(c.Doc, a) != null && FindBar(c.Doc, b) != null, "");
            if (moved) c.Mf.TryUndoBeatmapEdit();
        }

        static Point MappingRowPoint(MappingManagerPanel panel, string key, bool chevron = false)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            IDictionary rows = (IDictionary)Field(panel, "_entries", priv);
            object entry = rows[key];
            if (entry == null) return Point.Empty;
            int index = (int)Field(entry, "Index", BindingFlags.Instance | BindingFlags.Public);
            if (index < 0) return Point.Empty;
            var row = (Rectangle)typeof(MappingManagerPanel).GetMethod("RowBounds", priv).Invoke(panel, new object[] { index });
            if (chevron)
                row = (Rectangle)typeof(MappingManagerPanel).GetMethod("ChevronBounds", priv).Invoke(panel, new[] { entry, row });
            return new Point(row.Left + (chevron ? row.Width / 2 : Ui.S(60)), row.Top + row.Height / 2);
        }

        static void TestS2MappingTransactions(T297Ctx c, string fixture)
        {
            const string first = "t310-a";
            string original = c.Project.Sheets[0].Id;
            string destination = c.Project.Sheets[1].Id;
            string error, groupId = "", emptyGroupId = "", added = "";
            Check("S2 default eye and empty group list",
                FindBar(c.Doc, first).Participates && c.Doc.SvMappingGroups.Count == 0
                && File.ReadAllText(fixture).Contains("bmpsv=6"), "");

            SvBarEditSession stale = NewMappingSession(c);
            SvBarEditSession create = NewMappingSession(c);
            bool groupCreated = create.AddMappingGroup(original, "组 | 名", out groupId, out error)
                && create.AddMappingGroup(original, "空组", out emptyGroupId, out error)
                && create.SetBarMappingGroup(first, groupId, out error)
                && create.SetBarRemarkName(first, "备注 | 名", out error)
                && create.AddLayer("第二层", out added, out error);
            string layerId = added;
            groupCreated = groupCreated && create.AddBar(layerId, original, groupId, 10.25, 99.75,
                SvRuleKind.KeepBase, out added, out error) && create.TryCommit(out error);
            Check("S2 group create, assign, and grouped add transaction", groupCreated, error);
            if (!groupCreated) return;
            Check("S2 stale session sees newly created groups", !stale.SetBarRemarkName(first, "过期", out error)
                && error.Contains("过期"), error);
            Check("S2 grouped add keeps stable id and fractional times",
                FindBar(c.Doc, added).MappingGroupId == groupId && FindBar(c.Doc, added).StartMs == 10.25
                && FindBar(c.Doc, added).EndMs == 99.75 && FindBar(c.Doc, added).LayerId == layerId, "");

            SvBarEditSession move = NewMappingSession(c);
            Check("S2 cross-pattern group move", move.MoveMappingGroupToSource(groupId, destination, out error)
                && move.TryCommit(out error), error);
            Check("S2 move updates every member across layers and keeps geometry",
                c.Doc.SvMappingGroups[0].SourceSheetId == destination
                && FindBar(c.Doc, first).SourceSheetId == destination
                && FindBar(c.Doc, added).SourceSheetId == destination
                && FindBar(c.Doc, added).StartMs == 10.25 && FindBar(c.Doc, added).EndMs == 99.75
                && FindBar(c.Doc, added).LayerId == layerId, "");
            Check("S2 one undo restores group and all member sources", c.Mf.TryUndoBeatmapEdit()
                && c.Doc.SvMappingGroups[0].SourceSheetId == original && FindBar(c.Doc, first).SourceSheetId == original
                && FindBar(c.Doc, added).SourceSheetId == original, "");
            SvBarEditSession noChange = NewMappingSession(c);
            Check("S2 same group name, membership and eye leave draft unchanged",
                noChange.RenameMappingGroup(groupId, "组 | 名", out error)
                && noChange.SetBarMappingGroup(first, groupId, out error)
                && noChange.SetBarsParticipating(new[] { first }, true, out error) && !noChange.HasChanges, error);

            SvBarEditSession reject = NewMappingSession(c);
            Check("S2 invalid move or invalid batch leaves draft untouched",
                !reject.MoveMappingGroupToSource(groupId, "missing", out error)
                && !reject.SetBarsParticipating(new[] { first, "missing" }, false, out error)
                && !reject.DeleteBars(new[] { added, "missing" }, out error) && !reject.HasChanges, error);
            SvBarEditSession eye = NewMappingSession(c);
            Check("S2 batch participation one transaction", eye.SetBarsParticipating(new[] { first, added, first }, false, out error)
                && eye.TryCommit(out error) && !FindBar(c.Doc, first).Participates && !FindBar(c.Doc, added).Participates, error);
            Check("S2 one undo reopens both bars", c.Mf.TryUndoBeatmapEdit()
                && FindBar(c.Doc, first).Participates && FindBar(c.Doc, added).Participates, "");

            SvBarEditSession detach = NewMappingSession(c);
            string detachedId = "";
            Check("S2 detached group accepts own curve bars, drops prior source group",
                detach.DetachPreservingCurrentResult(added, out error)
                && detach.AddMappingGroup("", "脱离组", out detachedId, out error)
                && detach.SetBarMappingGroup(added, detachedId, out error)
                && detach.TryCommit(out error) && FindBar(c.Doc, added).Detached
                && FindBar(c.Doc, added).MappingGroupId == detachedId, error);
            Check("S2 undo restores linked group", c.Mf.TryUndoBeatmapEdit()
                && !FindBar(c.Doc, added).Detached && FindBar(c.Doc, added).MappingGroupId == groupId, "");
            SvBarEditSession recover = NewMappingSession(c);
            Check("S2 source replacement clears old group membership",
                recover.ChangeSource(added, destination, out error) && recover.TryCommit(out error)
                && FindBar(c.Doc, added).SourceSheetId == destination && FindBar(c.Doc, added).MappingGroupId == "", error);
            Check("S2 undo restores group on recovered member", c.Mf.TryUndoBeatmapEdit()
                && FindBar(c.Doc, added).MappingGroupId == groupId, "");

            SvBarEditSession rename = NewMappingSession(c);
            Check("S2 rename group and close one member", rename.RenameMappingGroup(groupId, "重命名组", out error)
                && rename.SetBarsParticipating(new[] { first }, false, out error) && rename.TryCommit(out error), error);
            TestS2MappingPersistence(c, first, groupId, emptyGroupId);
            Check("S2 failed undo restores both lists and original eye",
                !c.Mf.TryUndoBeatmapEdit(delegate { throw new InvalidOperationException("S2 undo failure"); })
                && c.Doc.SvMappingGroups[0].Name == "重命名组" && !FindBar(c.Doc, first).Participates, "");
            Check("S2 retry after failed undo restores old data", c.Mf.TryUndoBeatmapEdit()
                && c.Doc.SvMappingGroups[0].Name == "组 | 名" && FindBar(c.Doc, first).Participates, "");
            BeatmapDoc failed = c.Doc.Clone(c.Doc.Name);
            failed.SvMappingGroups[0].Name = "失败的提交";
            failed.SvBaseVisible = false;
            Check("S2 failed commit restores groups and base",
                !c.Mf.TryCommitBeatmapEdit(failed, null, delegate { throw new InvalidOperationException("S2 commit failure"); }, out error)
                && c.Doc.SvMappingGroups[0].Name == "组 | 名" && c.Doc.SvBaseVisible, error);

            SvBarEditSession degenerate = NewMappingSession(c);
            Check("S2 degenerate drops shell but keeps both members",
                degenerate.DegenerateMappingGroup(groupId, out error) && degenerate.TryCommit(out error)
                && c.Doc.SvMappingGroups.Count == 1 && FindBar(c.Doc, first).MappingGroupId == ""
                && FindBar(c.Doc, added).MappingGroupId == "", error);
            Check("S2 undo degenerate restores membership", c.Mf.TryUndoBeatmapEdit()
                && FindBar(c.Doc, first).MappingGroupId == groupId && FindBar(c.Doc, added).MappingGroupId == groupId, "");
            SvBarEditSession delete = NewMappingSession(c);
            Check("S2 group delete removes just its members", delete.DeleteMappingGroup(groupId, out error)
                && delete.TryCommit(out error) && c.Doc.SvMappingGroups.Count == 1
                && FindBar(c.Doc, first) == null && FindBar(c.Doc, added) == null && FindBar(c.Doc, "t310-b") != null, error);
            Check("S2 one undo restores deleted group and bars", c.Mf.TryUndoBeatmapEdit()
                && c.Doc.SvMappingGroups.Count == 2 && FindBar(c.Doc, first) != null && FindBar(c.Doc, added) != null, "");
            SvBarEditSession batch = NewMappingSession(c);
            Check("S2 batch delete keeps empty shell", batch.DeleteBars(new[] { first, added }, out error)
                && batch.TryCommit(out error) && c.Doc.SvMappingGroups.Count == 2
                && FindBar(c.Doc, first) == null && FindBar(c.Doc, added) == null, error);
            Check("S2 one undo restores both batch-deleted bars", c.Mf.TryUndoBeatmapEdit()
                && FindBar(c.Doc, first) != null && FindBar(c.Doc, added) != null, "");
        }

        static void TestS2MappingPersistence(T297Ctx c, string barId, string groupId, string emptyGroupId)
        {
            string folder = Path.Combine(Path.GetTempPath(), "s2mapping");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "mapping.svproj");
            ProjectFile.Save(c.Project, path);
            string raw = File.ReadAllText(path);
            BeatmapDoc re = ProjectFile.Load(path).FindBeatmapById(c.Doc.Id);
            SvBarData bar = FindBar(re, barId);
            Check("S2 roundtrip preserves display text, eye and empty group",
                raw.Contains("bmpsv=6") && re.SvMappingGroups.Count == 2 && re.SvMappingGroups[1].Id == emptyGroupId
                && bar.MappingGroupId == groupId && bar.RemarkName == "备注 | 名" && !bar.Participates, "");
            BeatmapDoc copy = re.CloneForTabCopy("副本");
            copy.SvMappingGroups[0].Name = "副本子组";
            FindBar(copy, barId).Participates = true;
            Check("S2 duplicate chart preserves references with independent state",
                copy.Id != re.Id && FindBar(copy, barId).MappingGroupId == copy.SvMappingGroups[0].Id
                && !bar.Participates && re.SvMappingGroups[0].Name == "重命名组", "");

            Doc emptyProject = new Doc();
            emptyProject.Sheets.Add(new Sheet("图案"));
            BeatmapDoc emptyTarget = new BeatmapDoc("没有图层的谱面");
            emptyTarget.SvMappingGroups.Add(new SvMappingGroupData("only-group", emptyProject.Sheets[0].Id, "空组"));
            emptyProject.Beatmaps.Add(emptyTarget);
            string empty = Path.Combine(folder, "empty.svproj");
            ProjectFile.Save(emptyProject, empty);
            Doc emptyRead = ProjectFile.Load(empty);
            Check("S2 a group with no layers persists stable owner identity", emptyRead.Beatmaps.Count == 1
                && emptyRead.Beatmaps[0].SvMappingGroups[0].SourceSheetId == emptyRead.Sheets[0].Id, "");

            string unknown = Path.Combine(folder, "future.svproj");
            File.WriteAllText(unknown, raw.Replace("bmpsv=6", "bmpsv=99"));
            Doc opaque = ProjectFile.Load(unknown);
            BeatmapDoc unknownTarget = opaque.FindBeatmapById(c.Doc.Id);
            string[] savedLines = unknownTarget.SvRawLines.ToArray();
            ProjectFile.Save(opaque, unknown);
            BeatmapDoc unknownRe = ProjectFile.Load(unknown).FindBeatmapById(c.Doc.Id);
            Check("S2 unknown version leaves groups opaque and raw lines intact", unknownRe.SvUnsupported
                && unknownRe.SvMappingGroups.Count == 0 && unknownRe.SvLayers.Count == 0
                && unknownRe.SvRawLines.SequenceEqual(savedLines), "");

            string damaged = Path.Combine(folder, "missing-group.svproj");
            string groupKey = "bmpsvgroup=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(groupId)) + "|";
            File.WriteAllLines(damaged, File.ReadLines(path).Where(line => !line.StartsWith(groupKey, StringComparison.Ordinal)));
            Doc damagedProject = ProjectFile.Load(damaged);
            BeatmapDoc damagedTarget = damagedProject.FindBeatmapById(c.Doc.Id);
            SvBarData damagedBar = FindBar(damagedTarget, barId);
            Check("S2 damaged group reference preserves the bar eye and raw record",
                damagedBar.MappingGroupId == "" && !damagedBar.Participates && damagedTarget.UnknownSvLines.Count > 0, "");
            damagedBar.Participates = true;
            damagedBar.RemarkName = "";
            ProjectFile.Save(damagedProject, damaged);
            BeatmapDoc damagedRead = ProjectFile.Load(damaged).FindBeatmapById(c.Doc.Id);
            Check("S2 damaged raw metadata cannot override a later eye edit",
                FindBar(damagedRead, barId).Participates && damagedRead.UnknownSvLines.Count > 0, "");
        }

        static void TestS2MappingParticipation(T297Ctx c)
        {
            const string a = "t310-a";
            const string b = "t310-b";
            const string separate = "s2-eye-layer";
            c.Doc.SvLayers.Add(new SvLayerData(separate, "眼睛测试层", c.Doc.SvLayers.Count, true, SvRuleKind.Restore));
            string error;
            SvBarEditSession move = NewMappingSession(c);
            if (!move.MoveBarToLayer(b, separate, out error) || !move.TryCommit(out error))
            { Check("S2 separate layer setup", false, error); return; }
            string layerId = FindBar(c.Doc, a).LayerId;
            string activeOutput = null, filteredOutput = null;
            for (int gate = 0; gate < 4; gate++)
            {
                bool layerOn = (gate & 1) != 0;
                bool barOn = (gate & 2) != 0;
                SvBarEditSession edit = NewMappingSession(c);
                if ((c.Doc.SvLayers.Find(delegate(SvLayerData layer) { return layer.Id == layerId; }).Visible != layerOn
                    && !edit.SetLayerVisible(layerId, layerOn, out error))
                    || !edit.SetBarsParticipating(new[] { a }, barOn, out error)
                    || (edit.HasChanges && !edit.TryCommit(out error)))
                { Check("S2 gate setup " + gate, false, error); return; }
                T303Refresh(c, 500);
                CompositeResult preview = c.Pv.LastSvFinalResult;
                CompositeSkip hidden = C81FindSkip(preview, layerId, layerOn ? a : "")
                    ?? C81FindSkip(preview, layerId, null);
                Check("S2 final result respects gates " + gate, preview != null && ((layerOn && barOn)
                    ? hidden == null : hidden != null && hidden.Reason == CompositeSkipReason.Hidden), "");
                SvBarCurveProjection curve;
                Check("S2 own curve remains readable " + gate,
                    SvBarCurveProjection.TryBuild(c.Project, c.Doc, FindBar(c.Doc, a), out curve, out error)
                    && curve.Segments.Count > 0, error);
                string written = "";
                string prompt;
                int prompts;
                T310Click(c, null, delegate(string text) { written = text; }, out prompt, out prompts);
                Check("S2 production copy matches preview " + gate, written.Length > 0
                    && written == T310DefaultPlan(c), prompt);
                if (gate == 0) filteredOutput = written;
                if (gate == 3) activeOutput = written;
                else Check("S2 either gate produces same output " + gate, written == filteredOutput, "");
            }
            Check("S2 enabling both gates restores mapped greens", activeOutput != filteredOutput, "");
        }
    }
}
