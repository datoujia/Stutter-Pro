using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static object BeatNamesCall(object target, string method, params object[] args)
        {
            return target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
        }

        static void BeatNamesKey(InlineNameEditor editor, Keys key)
        {
            Message message = Message.Create(editor.Handle, 0x100, new IntPtr((int)key), IntPtr.Zero);
            object[] args = { message, key };
            bool handled = (bool)typeof(InlineNameEditor).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(editor, args);
            Check("inline names handles " + key, handled, "");
            Application.DoEvents();
        }

        static void TestBeatInlineNames()
        {
            TestInlineNameField();
            TestInlineNameTabs();
            TestInlineNameManager();
            TestInlineNameMappingTransactions();
            TestInlineSourceRows();
        }

        static void TestInlineNameField()
        {
            float originalScale = Ui.Scale;
            try
            {
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f })
                {
                    Ui.Scale = scale;
                    using (var form = new Form { StartPosition = FormStartPosition.Manual,
                        Location = new Point(-20000, -20000), ClientSize = new Size(Ui.S(400), Ui.S(160)) })
                    {
                        var host = new Panel { Bounds = new Rectangle(0, 0, Ui.S(300), Ui.S(70)) };
                        var outside = new Button { Bounds = new Rectangle(0, Ui.S(90), Ui.S(80), Ui.S(28)) };
                        form.Controls.Add(host); form.Controls.Add(outside); form.Show();
                        Rectangle location = new Rectangle(Ui.S(8), Ui.S(8), Ui.S(200), Ui.S(22));
                        string value = "中文初值"; int commits = 0;
                        Func<string, bool> commit = delegate(string text) { if (text.Length == 0) return false; value = text; commits++; return true; };
                        var editor = InlineNameEditor.Begin(host, delegate { return location; }, value, "测试名称", commit);
                        Check("inline names standard input and IME " + scale, editor != null && editor.Parent == host
                            && ReferenceEquals(editor.Font, Ui.UiFont) && editor.Height == InputStyle.BoxHeight
                            && !editor.AutoSize && editor.BorderStyle == BorderStyle.FixedSingle
                            && editor.ImeMode != ImeMode.Disable && editor.SelectionLength == value.Length,
                            editor == null ? "null" : "disposed=" + editor.IsDisposed + " height=" + editor.Height + "/" + InputStyle.BoxHeight
                            + " font=" + ReferenceEquals(editor.Font, Ui.UiFont) + " ime=" + editor.ImeMode + " selection=" + editor.SelectionLength);
                        editor.Text = "新中文 名称"; BeatNamesKey(editor, Keys.Escape);
                        Check("inline names Esc zero write " + scale, value == "中文初值" && commits == 0 && InlineNameEditor.Active == null, "");
                        editor = InlineNameEditor.Begin(host, delegate { return location; }, value, "测试名称", commit);
                        editor.Text = "  新中文 名称  "; BeatNamesKey(editor, Keys.Enter);
                        Check("inline names Enter trims Chinese once " + scale, value == "新中文 名称" && commits == 1 && InlineNameEditor.Active == null, "");
                        editor = InlineNameEditor.Begin(host, delegate { return location; }, value, "测试名称", commit);
                        editor.SelectionStart = editor.TextLength; editor.SelectionLength = 0;
                        BeatNamesKey(editor, Keys.Control | Keys.A);
                        Check("inline names Ctrl+A stays in the field " + scale, editor.SelectionLength == value.Length && commits == 1, "");
                        BeatNamesKey(editor, Keys.Control | Keys.Z);
                        foreach (Keys key in new[] { Keys.Left, Keys.Right, Keys.Home, Keys.End, Keys.Back, Keys.Delete, Keys.Control | Keys.V })
                        {
                            object[] route = { Message.Create(editor.Handle, 0x100, IntPtr.Zero, IntPtr.Zero), key };
                            bool routed = (bool)typeof(InlineNameEditor).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(editor, route);
                            Check("inline names native text key bypasses host " + scale + "/" + key, !routed && commits == 1, "");
                        }
                        editor.Text = ""; BeatNamesKey(editor, Keys.Enter);
                        Check("inline names invalid Enter remains editable " + scale, InlineNameEditor.Active == editor && commits == 1, "");
                        editor.Cancel();
                        editor = InlineNameEditor.Begin(host, delegate { return location; }, value, "测试名称", commit);
                        editor.Text = "点击提交";
                        Message click = Message.Create(outside.Handle, 0x0201, IntPtr.Zero, IntPtr.Zero);
                        bool consumed = editor.PreFilterMessage(ref click);
                        Check("inline names outside click commits without consuming " + scale, !consumed && value == "点击提交"
                            && commits == 2 && InlineNameEditor.Active == null, "");
                        editor = InlineNameEditor.Begin(host, delegate { return location; }, value, "测试名称", commit);
                        editor.Text = "失效不能提交"; location.Offset(Ui.S(5), 0);
                        Thread.Sleep(100); Application.DoEvents();
                        Check("inline names moved anchor cancels stale input " + scale, InlineNameEditor.Active == null && commits == 2, "");
                        form.Dispose();
                    }
                }
            }
            catch (Exception ex) { Check("inline names field", false, ex.ToString()); }
            finally { if (InlineNameEditor.Active != null) InlineNameEditor.Active.Cancel(); Ui.Scale = originalScale; }
        }

        static void TestInlineNameTabs()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            using (var form = new MainForm())
            {
                try
                {
                    form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, -20000); form.Show();
                    form.SwitchView(MainForm.EditorView.Pattern); Application.DoEvents();
                    Doc project = (Doc)typeof(MainForm).GetProperty("Current", flags).GetValue(form, null);
                    Sheet sheet = project.Current;
                    var table = sheet.Current;
                    string oldName = table.Name;
                    sheet.Tables.Add(new PatternTable("已存在"));
                    var mapped = new PatternTable("名称引用") { Kind = TableKind.Mapping };
                    mapped.Rows.Add(new MappingRow(oldName, "1", "keep", "")); sheet.Tables.Add(mapped);
                    BeatNamesCall(form, "ApplyUi");
                    var undo = ((EditHistory<PatternTable>)typeof(MainForm).GetProperty("CurrentTableHistory", flags)
                        .GetValue(form, null)).Undo;
                    int count = undo.Count;
                    BeatNamesCall(form, "RenameSheet", 0);
                    var editor = InlineNameEditor.Active;
                    Check("inline names sheet opens in the pattern manager", editor != null && editor.Parent == Field(form, "_patternManager", flags), "");
                    editor.Text = "图案 中文名"; BeatNamesKey(editor, Keys.Enter);
                    Check("inline names sheet commits Chinese", sheet.Name == "图案 中文名", "");
                    BeatNamesCall(form, "PushUndo"); count = undo.Count;
                    Check("inline names cancellation fixture has existing history", count > 0, "");
                    BeatNamesCall(form, "RenameTable", 0); editor = InlineNameEditor.Active;
                    editor.Text = "已存在"; BeatNamesKey(editor, Keys.Enter);
                    Check("inline names table duplicate rejected without undo", table.Name == oldName && undo.Count == count
                        && InlineNameEditor.Active == editor, ""); editor.Cancel();
                    BeatNamesCall(form, "RenameTable", 0); editor = InlineNameEditor.Active; BeatNamesKey(editor, Keys.Escape);
                    Check("inline names table cancel no undo", table.Name == oldName && undo.Count == count, "");
                    BeatNamesCall(form, "RenameTable", 0); editor = InlineNameEditor.Active; BeatNamesKey(editor, Keys.Enter);
                    Check("inline names table no-op no undo", table.Name == oldName && undo.Count == count, "");
                    BeatNamesCall(form, "SwitchTable", 2);
                    var baseBox = (TextBox)Field(form, "_base", flags);
                    foreach (string value in new[] { "2", "3" })
                    {
                        BeatNamesCall(form, "CaptureParamPreEdit");
                        baseBox.Text = value;
                        BeatNamesCall(form, "CommitParamPreEdit");
                    }
                    BeatNamesCall(form, "DoUndo");
                    BeatNamesCall(form, "SwitchTable", 0);
                    BeatNamesCall(form, "RenameTableTo", 0, "源表中间名");
                    BeatNamesCall(form, "RenameTable", 0); editor = InlineNameEditor.Active;
                    editor.Text = "源表 中文"; BeatNamesKey(editor, Keys.Enter);
                    Check("inline names table rename preserves references and existing history", table.Name == "源表 中文"
                        && ((MappingRow)mapped.Rows[0]).SourceTable == table.Name && undo.Count == count,
                        "name=" + table.Name + " ref=" + ((MappingRow)mapped.Rows[0]).SourceTable + " undo=" + count + "->" + undo.Count);
                    // The original name now identifies a different table. Restore both branches after both renames.
                    BeatNamesCall(form, "RenameTableTo", 1, oldName);
                    BeatNamesCall(form, "SwitchTable", 2);
                    Func<int, bool> refersToSource = delegate(int expectedBase)
                    {
                        BeatNamesCall(form, "CaptureUi");
                        return mapped.Base == expectedBase && ((MappingRow)mapped.Rows[0]).SourceTable == table.Name
                            && table.Name == "源表 中文";
                    };
                    BeatNamesCall(form, "TransferPatternHistory", true);
                    Check("inline names repeated rename rebases pending redo", refersToSource(3), baseBox.Text);
                    BeatNamesCall(form, "DoUndo");
                    BeatNamesCall(form, "DoUndo");
                    Check("inline names repeated rename rebases earlier undo after old name reuse", refersToSource(1), baseBox.Text);
                    BeatNamesCall(form, "CaptureParamPreEdit");
                    baseBox.Text = "4";
                    BeatNamesCall(form, "RenameTableTo", 0, "再次改名");
                    BeatNamesCall(form, "CommitParamPreEdit");
                    BeatNamesCall(form, "DoUndo");
                    BeatNamesCall(form, "CaptureUi");
                    Check("inline names pending parameter snapshot follows source rename", mapped.Base == 1
                        && ((MappingRow)mapped.Rows[0]).SourceTable == "再次改名", baseBox.Text);
                    BeatNamesCall(form, "RenameTableTo", 0, "源表 中文");
                    BeatNamesCall(form, "SwitchTable", 0);
                    form.SwitchView(MainForm.EditorView.Beatmap); Application.DoEvents();
                    BeatNamesCall(form, "RenameBeatmapTab", 0); editor = InlineNameEditor.Active;
                    Check("inline names beatmap opens at its tab", editor != null && editor.Parent == Field(form, "_beatmapTabs", flags), "");
                    if (editor != null) { editor.Text = "谱面 中文"; BeatNamesKey(editor, Keys.Enter); }
                    BeatNamesCall(form, "NewBeatmapTab");
                    BeatNamesCall(form, "RenameBeatmapTab", 1); editor = InlineNameEditor.Active;
                    if (editor != null) { editor.Text = "谱面 中文"; BeatNamesKey(editor, Keys.Enter); }
                    var beatNames = (List<string>)Field(form, "_beatmapTabNames", flags);
                    Check("inline names beatmap duplicate follows existing unique suffix", beatNames.Count == 2
                        && beatNames[0] == "谱面 中文" && beatNames[1] == "谱面 中文 (2)", string.Join(",", beatNames.ToArray()));
                    BeatNamesCall(form, "SyncBeatmapTabsToDoc");
                    string path = Path.Combine(Path.GetTempPath(), "inline-names.svproj"); ProjectFile.Save(project, path);
                    Doc reopened = ProjectFile.Load(path);
                    Check("inline names tabs save reopen", reopened.Current.Name == "图案 中文名"
                        && reopened.Current.Tables[0].Name == "源表 中文" && reopened.BeatmapTabs[0].Name == "谱面 中文", "");
                    BeatNamesCall(form, "RenameSheet", 0); editor = InlineNameEditor.Active;
                    Check("inline names cross-view rename reveals its pattern row", editor != null
                        && editor.Parent == Field(form, "_patternManager", flags) && editor.Visible && editor.Parent.Visible, "");
                    if (editor != null) editor.Cancel();
                    BeatNamesCall(form, "RenameTable", 0); editor = InlineNameEditor.Active;
                    editor.Text = "旧重建输入"; BeatNamesCall(form, "RefreshTableTabs");
                    Check("inline names rebuilt tabs cancel stale editor", InlineNameEditor.Active == null && table.Name == "源表 中文", "");
                    project.Dirty = false;
                }
                catch (Exception ex) { Check("inline names production tabs", false, ex.ToString()); }
                finally { if (InlineNameEditor.Active != null) InlineNameEditor.Active.Cancel(); form.Dispose(); }
            }
        }

        static void TestInlineNameManager()
        {
            // Production document transactions and the header route are covered by the existing T313 cases below.
            using (var host = new PatternTableTestHost { StartPosition = FormStartPosition.Manual,
                Location = new Point(-20000, -20000), ClientSize = new Size(Ui.S(350), Ui.S(200)) })
            using (var panel = new MappingManagerPanel { Dock = DockStyle.Fill })
            {
                host.Controls.Add(panel); host.Show();
                var root = new MappingManagerRow("pattern", MappingRowKind.PatternGroup, "图案");
                for (int i = 0; i < 24; i++) root.Children.Add(new MappingManagerRow("row" + i, MappingRowKind.Mapping, "映射 " + i));
                panel.SetRows(new[] { root }, "测试谱面");
                string name = "";
                var editor = panel.BeginNameEdit("row0", "原名", "映射备注", delegate(string text) { name = text; return true; });
                Check("inline names manager name region", editor != null && editor.Parent == panel && editor.Width > Ui.S(80), "");
                editor.Text = "映射备注 中文"; BeatNamesKey(editor, Keys.Enter);
                Check("inline names manager Chinese accepted", name == "映射备注 中文", "");
                editor = panel.BeginNameEdit("row0", "原名", "映射备注", delegate(string text) { name = text; return true; });
                editor.Text = "不应写入"; panel.RevealRow("row20");
                Check("inline names manager scroll cancels", InlineNameEditor.Active == null && name == "映射备注 中文", "");
                editor = panel.BeginNameEdit("row0", "原名", "映射备注", delegate(string text) { name = text; return true; });
                panel.SetRows(new[] { root }, "另一谱面");
                Check("inline names manager rebuild cancels", InlineNameEditor.Active == null && name == "映射备注 中文", "");
                editor = panel.BeginNewGroupName("pattern", "新建映射子组", delegate(string text) { name = text; return true; });
                Check("inline names new group owns a temporary row", editor != null && editor.Parent == panel, "");
                if (editor != null) { editor.Text = "不会创建"; BeatNamesKey(editor, Keys.Escape); }
                Check("inline names new group cancel zero write", name == "映射备注 中文" && root.Children.Count == 24, "");
                host.Dispose();
            }
        }

        static void TestInlineNameMappingTransactions()
        {
            string fixture = T303CreateFixture();
            T297Ctx context = fixture == null ? null : T298CreateContext(fixture);
            if (context == null) { Check("inline names mapping fixture", false, ""); return; }
            try
            {
                T303Refresh(context, 3000);
                string id, error;
                var create = new SvBarEditSession(context.Project, context.Doc.Id, context.Mf.CreateSvTrackEditProvider());
                bool created = create.AddMappingGroup(context.Project.Sheets[0].Id, "原子组", out id, out error)
                    && create.TryCommit(out error);
                Check("inline names mapping group setup", created, error);
                if (!created) return;
                int undo = context.Undo.Count(context.Project, context.Doc.Id);
                BeatNamesCall(context.Mf, "ExecuteMappingRowAction", "group:" + id, MappingRowAction.Rename);
                var editor = InlineNameEditor.Active;
                Check("inline names production group uses row editor", editor != null, "");
                if (editor == null) return;
                editor.Text = " "; BeatNamesKey(editor, Keys.Enter);
                Check("inline names invalid group no transaction", context.Doc.SvMappingGroups.Find(g => g.Id == id).Name == "原子组"
                    && context.Undo.Count(context.Project, context.Doc.Id) == undo && InlineNameEditor.Active == editor, "");
                editor.Text = "中文映射组"; BeatNamesKey(editor, Keys.Enter);
                Check("inline names group single transaction", context.Doc.SvMappingGroups.Find(g => g.Id == id).Name == "中文映射组"
                    && context.Undo.Count(context.Project, context.Doc.Id) == undo + 1, "");
                BeatNamesCall(context.Mf, "ExecuteMappingRowAction", "bar:t303-target", MappingRowAction.Alias);
                editor = InlineNameEditor.Active;
                Check("inline names production bar uses row editor", editor != null, "");
                if (editor == null) return;
                editor.Text = "中文备注"; BeatNamesKey(editor, Keys.Enter);
                Check("inline names remark single transaction", T303RawBar(context, "t303-target").RemarkName == "中文备注"
                    && context.Undo.Count(context.Project, context.Doc.Id) == undo + 2, "");
                BeatNamesCall(context.Mf, "ExecuteMappingRowAction", "bar:t303-target", MappingRowAction.Alias);
                editor = InlineNameEditor.Active; editor.Text = ""; BeatNamesKey(editor, Keys.Enter);
                Check("inline names empty remark restores time label", T303RawBar(context, "t303-target").RemarkName == "", "");
                int groups = context.Doc.SvMappingGroups.Count;
                BeatNamesCall(context.Mf, "CreateMappingSubgroup", "pattern:" + context.Project.Sheets[0].Id);
                editor = InlineNameEditor.Active;
                Check("inline names production new group uses temporary row", editor != null && context.Doc.SvMappingGroups.Count == groups, "");
                if (editor != null) { editor.Text = "取消子组"; BeatNamesKey(editor, Keys.Escape); }
                Check("inline names production new group Esc zero write", context.Doc.SvMappingGroups.Count == groups, "");
                BeatNamesCall(context.Mf, "CreateMappingSubgroup", "pattern:" + context.Project.Sheets[0].Id);
                editor = InlineNameEditor.Active;
                if (editor != null) { editor.Text = "新建 中文子组"; BeatNamesKey(editor, Keys.Enter); }
                Check("inline names production new group commits", context.Doc.SvMappingGroups.Count == groups + 1
                    && context.Doc.SvMappingGroups.Exists(g => g.Name == "新建 中文子组"), "");
                string path = Path.Combine(Path.GetTempPath(), "inline-mapping-names.svproj");
                ProjectFile.Save(context.Project, path);
                BeatmapDoc reopened = ProjectFile.Load(path).Beatmaps[0];
                Check("inline names mapping save reopen", reopened.SvMappingGroups.Exists(g => g.Name == "中文映射组")
                    && reopened.SvMappingGroups.Exists(g => g.Name == "新建 中文子组"), "");
                Check("inline names mapping rename undo remains functional", context.Mf.TryUndoBeatmapEdit()
                    && context.Doc.SvMappingGroups.Count == groups, "");
            }
            catch (Exception ex) { Check("inline names mapping transactions", false, ex.ToString()); }
            finally { if (InlineNameEditor.Active != null) InlineNameEditor.Active.Cancel(); T298Cleanup(context, fixture); }
        }

        static void TestInlineSourceRows()
        {
            using (var host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000),
                ClientSize = new Size(Ui.S(1000), Ui.S(240)) })
            using (var grid = new MappingGrid { Dock = DockStyle.Fill })
            {
                host.Controls.Add(grid); host.Show();
                var first = new MapRow { SourceTable = "源表", SourceRow = "1" };
                var second = new MapRow { SourceTable = "源表", SourceRow = "2" };
                grid.Model.Clear(); grid.Model.Add(first); grid.Model.Add(second); grid.Rebuild();
                grid.ClearSelection(); grid.Rows[first.Start].Cells[MappingGrid.ColRow].Selected = true;
                grid.Rows[second.Start].Cells[MappingGrid.ColRow].Selected = true;
                int commits = 0; grid.EditStarting += delegate { commits++; };
                BeatNamesCall(grid, "AskSourceRowForSelected");
                var editor = (TextBox)Field(grid, "_inline", BindingFlags.Instance | BindingFlags.NonPublic);
                Check("inline names source row menu opens existing cell editor", editor != null && editor.Visible
                    && editor.Parent == grid && editor.SelectionLength == 1, "");
                editor.Text = "12"; grid.CommitInline();
                Check("inline names source row menu preserves batch targets", first.SourceRow == "12" && second.SourceRow == "12" && commits == 1, "");
                BeatNamesCall(grid, "AskSourceRowForSelected"); editor.Text = "13"; grid.CancelInline();
                Check("inline names source row batch cancel zero write", first.SourceRow == "12" && second.SourceRow == "12" && commits == 1, "");
                host.Dispose();
            }
        }
    }
}
