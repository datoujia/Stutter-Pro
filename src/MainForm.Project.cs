using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// ======================================================================
// Stutter Pro 2.0 —— MainForm 区域 partial：项目 / 图案 / 文件 / 菜单
//
// 本文件是 partial class MainForm 的“项目与图案”区域：
//   · 界面 ↔ 模型：CaptureUi / ApplySheet / ApplyUi / UpdateTitle / MarkDirty
//   · 项目页签：RefreshDocTabs / SwitchDoc / NewDoc / OpenDoc / TryRestoreDocs / CloseDocAt；
//     Dispose 时停掉定时器，避免已释放窗体再进 Recompute（见 Dispose）
//   · 图案页签：RefreshSheetTabs / ReorderSheet / SheetMenu、新建/重命名/复制/删除/导入/导出
//   · 文件：SaveDoc / SaveDocCore / SaveDirtyDocs / ConfirmExit（.svproj 读写见 SheetModel.cs）
//   · 菜单与快捷键：BuildMenu / ProcessCmdKey / ProcessDialogKey；剪贴板类型提示 RefreshClipLabel
//
// MainForm 是 partial class：其余区域见 MainForm.Ui.cs / MainForm.Table.cs / MainForm.Logic.cs，
// 模块地图与关键约定见 Program.cs 顶部注释（本文件不再重复整张表）。
// ======================================================================

namespace StutterPro
{
    partial class MainForm
    {
        /// <summary>刷新菜单栏右侧的“剪贴板：xxx”。</summary>
        void RefreshClipLabel()
        {
            if (_clipLabel == null || _clipLabel.IsDisposed) return;
            ClipFormats.Kind k = ClipFormats.Detect();
            string text = L.T("剪贴板：", "Clipboard: ") + ClipFormats.Name(k);
            if (_clipLabel.Text != text) _clipLabel.Text = text;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeProjectRecovery();
                if (_beatmapPreview != null && _patternPainter != null)
                {
                    _beatmapPreview.DetachPatternPainter();
                    _patternPainter.DisposeResources();
                    _patternPainter = null;
                }
                // 重算防抖定时器必须在这里停掉并释放：MainForm.Dispose 不会自动管它，
                // 否则窗口关掉后定时器还可能响一次 → Recompute → 映射表/控件已释放 → 线程异常
                // （「不能向没有列的 DataGridView 控件添加行」就是这么来的）。
                if (_debounce != null) { _debounce.Stop(); _debounce.Dispose(); _debounce = null; }
                if (_clipRefresh != null) ClipFormats.Changed -= _clipRefresh;
                if (_clipTimer != null) { _clipTimer.Stop(); _clipTimer.Dispose(); _clipTimer = null; }
                if (_patternWindow != null) { _patternWindow.Dispose(); _patternWindow = null; }
                if (_beatmapWindow != null) { _beatmapWindow.Dispose(); _beatmapWindow = null; }
                // T56：退出前再落一次盘（正常每次改设置已即时写；这里是对写盘失败/被占用的兜底重试，
                // 用户报告“重启恢复默认”后加的安全网；不改变任何设置值）。
                GlobalSettings.Save();
            }
            base.Dispose(disposing);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (_docs.Count == 0) return base.ProcessDialogKey(keyData);

            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Enter && (ContainsFocus || (_patternWindow != null && _patternWindow.ContainsFocus)))
            {
                if (_base != null && FocusedEditorControl == _base) { CommitFormula(_base, true); return true; }
                if (_offset != null && FocusedEditorControl == _offset) { CommitFormula(_offset, false); return true; }
            }
            if (_grid != null && _grid.IsInlineEditing && !(keyData == (Keys.Control | Keys.Enter)))
            {
                if (code == Keys.Enter)
                {
                    _grid.CommitInline();
                    return true;
                }
                if (code == Keys.Escape)
                {
                    _grid.CancelInline();
                    return true;
                }
            }
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_cycle != null) _cycle.SetData(_cycleRes != null ? _cycleRes : _result, _cfg);
        }

        // Hidden editor controls may still lay out while the navigator has no open projects.
        readonly Doc _inactiveEditorProject = new Doc();
        Doc Current
        {
            get
            {
                if (_docs.Count == 0) return _inactiveEditorProject;
                if (_docIndex < 0 || _docIndex >= _docs.Count) _docIndex = 0;
                return _docs[_docIndex];
            }
        }

        /// <summary>上次退出时还开着项目文件的话，重新打开它们。</summary>
        bool TryRestoreDocs(Dictionary<string, string> state)
        {
            string docs;
            if (!state.TryGetValue("docs", out docs) || docs.Length == 0) return false;

            string active;
            int desiredIndex = 0;
            if (state.TryGetValue("docactive", out active))
                int.TryParse(active, NumberStyles.Integer, CultureInfo.InvariantCulture, out desiredIndex);
            int activeIndex = 0;
            List<Doc> loaded = new List<Doc>();
            string[] paths = docs.Split('|');
            for (int i = 0; i < paths.Length; i++)
            {
                if (!File.Exists(paths[i])) continue;
                try
                {
                    loaded.Add(ProjectFile.Load(paths[i]));
                    if (i <= desiredIndex) activeIndex = loaded.Count - 1;
                }
                catch { }
            }
            if (loaded.Count == 0) return false;

            _docs.Clear();
            _docs.AddRange(loaded);
            _docIndex = activeIndex;
            ApplyUi();
            return true;
        }

        Doc MakeDoc()
        {
            Doc d = new Doc();
            d.Sheets.Add(new Sheet(L.T("图案 1", "Pattern 1")));
            d.Beatmaps.Add(CreateBlankBeatmapPage(L.T("谱面 1", "Beatmap 1")));
            return d;
        }

        static string Str(object o) { return NumUtil.Text(o); }

        static string NumText(double v) { return NumUtil.Text4(v); }

        /// <summary>
        /// 把界面收进当前图案：基本参数写进“当前数据表”（Sheet 的同名属性是 Current 的代理），
        /// 行写进当前表（普通表只存手动行、自动行跳过，第二补齐行第三段写 "2"；映射表存 MappingGrid），
        /// 另外带上 AutoPos、note 和图案级布局（上下比例 / 基本参数是否收起）。
        /// </summary>
        void CaptureUi()
        {
            if (_busy || _grid == null || _docs.Count == 0) return;
            Doc d = Current;

            Sheet sh = d.Current;

            double v;
            if (double.TryParse(_base.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) sh.Base = v;
            if (double.TryParse(_offset.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) sh.Offset = v;
            int iv;
            sh.Effects = _kiai.Checked ? 1 : 0;
            if (int.TryParse(_meter.Text.Trim(), out iv)) sh.Meter = iv;
            if (int.TryParse(_hide.Text.Trim(), out iv)) sh.Hide = iv;
            sh.KeepAvg = _keepAvg.Checked;

            sh.Rows.Clear();
            if (sh.Current.Kind == TableKind.Mapping)
            {
                foreach (TableRow r in _mapGrid.CaptureRows()) sh.Rows.Add(r);
            }
            else
            {
                for (int i = 0; i < _grid.Rows.Count; i++)
                {
                    DataGridViewRow r = _grid.Rows[i];
                    if (r.IsNewRow || PatternGrid.IsAuto(r)) continue;
                    string len = Str(r.Cells[1].Value);
                    string sv = Str(r.Cells[2].Value);
                    // 第三段 "2" = 第二补齐行（长度是解出来的），存档要带上
                    sh.Rows.Add(new NormalRow(len, sv, PatternGrid.IsSecond(r)));
                }
            }
            sh.AutoPos = _autoRowIndex;
            sh.Notes = _notes.Text;
            // 布局也是图案级信息：上下比例 + 基本参数是否收起
            sh.SplitRatio = _chartRatio;
            sh.ParamsCollapsed = _paramsCollapsed;
        }

        /// <summary>把一张图案铺回界面：当前表 + note + 数据表页签 + 图案级布局（不触发 Recompute）。</summary>
        void ApplySheet(Sheet sh)
        {
            // 基本参数是每张表一套的，ApplyTable 里会按当前表刷新
            ApplyTable(sh.Current);
            _notes.Text = sh.Notes;
            RefreshTableTabs();
            SetParamsCollapsed(sh.ParamsCollapsed);   // 布局：收起状态 + 上下比例（图案级）
            ApplyChartSplit(sh.SplitRatio);
        }

        /// <summary>把项目数据铺到界面上。</summary>
        void ApplyUi()
        {
            _busy = true;
            try
            {
                ApplySheet(Current.Current);
            }
            finally { _busy = false; }

            RefreshDocTabs();
            bool beatTabsOwnerChanged = !object.ReferenceEquals(Current, _beatmapTabsOwner);
            if (beatTabsOwnerChanged)
            {
                ResetSvTrackTransientState();   // 04A：切换项目上下文，取消临时源选择
                LoadBeatmapTabsFromDoc();
                RefreshBeatmapTabs();
            }
            RefreshSheetTabs();
            UpdateTitle();
            // Recompute 末尾统一兜底按视图恢复状态栏（T5 P2-1）；这里不再重复调 RestoreStatusForView，
            // 避免同一次刷新写两遍谱面状态栏（D 的 T12 复核意见②）。
            Recompute();
            // 切项目后：先确实载入目标页签谱面/清空白，再铺目标 doc 状态；期间抑制事件反写。
            if (beatTabsOwnerChanged) LoadBeatmapPreviewForCurrentTab();
            // 切项目后：当前谱面页签对应的项目级缩放值（C 的 BeatmapDoc）可能不同 → 重新铺回预览（T15）
            RefreshBeatmapSpanForCurrentTab();
            RefreshSvTrackHost();   // 04A：新项目/新页签上下文刷新右轨宿主
        }

        void UpdateTitle()
        {
            Doc d = Current;
            Text = "Stutter Pro 2.0  ·  " + d.Title + (d.Dirty ? " *" : "") +
                   "  —  " + d.Current.Name;
        }

        void MarkDirty()
        {
            if (_busy || _docs.Count == 0) return;
            Doc d = Current;
            if (d.Dirty) return;
            d.Dirty = true;
            RefreshDocTabs();
            UpdateTitle();
        }

        /// <summary>
        /// 把打开的项目铺成菜单栏里的项目页签（阶段 4 起从单独一行上移到菜单栏「设置」右侧）。
        /// 页签文字 = 项目标题，有未保存修改时后面带 " *"；切换/关闭分别走 SwitchDoc / CloseDocAt，
        /// 和菜单里的「关闭当前项目」是同一套逻辑（未保存会先问保存）。
        /// </summary>
        void RefreshDocTabs()
        {
            if (_docTabs == null) return;

            List<string> names = new List<string>();
            for (int i = 0; i < _docs.Count; i++)
                names.Add(_docs[i].Title + (_docs[i].Dirty ? " *" : ""));
            _docTabs.SetDocs(names, _docIndex);
            LayoutTopBar();   // 页签内容变了，宽度/位置再对一次
        }

        void SwitchDoc(int i)
        {
            if (i < 0 || i >= _docs.Count || i == _docIndex || !CaptureProjectBeforeSwitch()) return;
            ResetSvTrackTransientState();       // 04A：切项目取消临时源选择，宿主随新项目刷新
            _docIndex = i;
            ActivateProject(false);
            // ApplyUi 在 owner 变化时已载入目标谱面并铺目标状态；不再重复 Apply 旧控件状态。
        }

        void RefreshSheetTabs()
        {
            if (_sheetTabs == null) return;
            Doc d = Current;
            List<string> names = new List<string>();
            foreach (Sheet sh in d.Sheets) names.Add(sh.Name);
            _sheetTabs.SetSheets(names, d.Active);
        }

        void ReorderSheet(int from, int to)
        {
            Doc d = Current;
            if (from < 0 || from >= d.Sheets.Count) return;
            if (to < 0) to = 0;
            if (to >= d.Sheets.Count) to = d.Sheets.Count - 1;
            if (to == from) { RefreshSheetTabs(); return; }

            Sheet active = d.Current;
            Sheet moved = d.Sheets[from];
            d.Sheets.RemoveAt(from);
            d.Sheets.Insert(to, moved);
            d.Active = d.Sheets.IndexOf(active);
            d.Dirty = true;
            ApplyUi();
        }

        ToolStripMenuItem CtxItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.Click += onClick;
            return it;
        }

        ContextMenuStrip SheetMenu()
        {
            if (_sheetMenu != null) return _sheetMenu;

            _sheetMenu = Ui.CreateContextMenu();
            _sheetMenu.Font = Ui.SmallFont;
            _sheetMenu.Items.Add(CtxItem(L.T("重命名…", "Rename…"), delegate { RenameSheet(_ctxSheet); }));
            _sheetMenu.Items.Add(CtxItem(L.T("创建副本", "Duplicate"), delegate { DuplicateSheet(_ctxSheet); }));
            _sheetMenu.Items.Add(CtxItem(L.T("删除", "Delete"), delegate { DeleteSheetAt(_ctxSheet); }));
            _sheetMenu.Items.Add(new ToolStripSeparator());
            _sheetMenu.Items.Add(CtxItem(L.T("导出…", "Export…"), delegate { ExportSheet(_ctxSheet); }));
            _sheetMenu.Items.Add(CtxItem(L.T("导入…", "Import…"), delegate { ImportSheet(); }));
            return _sheetMenu;
        }

        string UniqueSheetName(Doc d, string want)
        {
            bool clash = false;
            foreach (Sheet sh in d.Sheets) if (sh.Name == want) { clash = true; break; }
            if (!clash) return want;

            for (int n = 2; n < 999; n++)
            {
                string cand = want + " (" + n + ")";
                clash = false;
                foreach (Sheet sh in d.Sheets) if (sh.Name == cand) { clash = true; break; }
                if (!clash) return cand;
            }
            return want + " (" + DateTime.Now.Ticks + ")";
        }

        void DuplicateSheet(int i)
        {
            Doc d = Current;
            if (i < 0 || i >= d.Sheets.Count) return;
            CaptureUi();

            Sheet src = d.Sheets[i];
            Sheet copy = src.CloneForCopy(UniqueSheetName(d, src.Name + L.T(" 副本", " Copy")));
            d.Sheets.Insert(i + 1, copy);
            d.Active = i + 1;
            d.Dirty = true;
            ApplyUi();

            _status.ForeColor = Ui.Subtle;
            _status.Text = L.T("已创建副本：", "Copy created: ") + copy.Name;
            RestoreStatusForView();   // 谱面视图下保持谱面预览状态栏（T5 P2-1 同类覆盖点）
        }

        void DeleteSheetAt(int i)
        {
            Doc d = Current;
            if (i < 0 || i >= d.Sheets.Count) return;
            if (d.Sheets.Count <= 1)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("至少要保留一个图案", "Keep at least one pattern");
                RestoreStatusForView();
                return;
            }

            CaptureUi();
            string gone = d.Sheets[i].Name;
            d.Sheets.RemoveAt(i);
            if (d.Active > i) d.Active--;
            if (d.Active >= d.Sheets.Count) d.Active = d.Sheets.Count - 1;
            d.Dirty = true;
            ApplyUi();

            _status.ForeColor = Ui.Subtle;
            _status.Text = L.T("已删除图案：", "Pattern deleted: ") + gone;
            RestoreStatusForView();
        }

        void ExportSheet(int i)
        {
            Doc d = Current;
            if (i < 0 || i >= d.Sheets.Count) return;

            using (SaveFileDialog f = new SaveFileDialog())
            {
                f.Filter = L.T("单图案 (*", "Pattern (*") + ProjectFile.Ext + ")|*" + ProjectFile.Ext;
                f.FileName = d.Sheets[i].Name + ProjectFile.Ext;
                if (f.ShowDialog(this) != DialogResult.OK) return;

                CaptureUi();
                Doc tmp = new Doc();
                tmp.Sheets.Add(d.Sheets[i].Clone(d.Sheets[i].Name));
                tmp.Active = 0;
                try
                {
                    ProjectFile.Save(tmp, f.FileName);
                    _status.ForeColor = Ui.Subtle;
                    _status.Text = L.T("已导出图案：", "Pattern exported: ") + System.IO.Path.GetFileName(f.FileName);
                    RestoreStatusForView();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, L.T("导出失败：\n", "Could not export:\n") + ex.Message, L.T("导出图案", "Export Pattern"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        void ImportSheet()
        {
            using (OpenFileDialog f = new OpenFileDialog())
            {
                f.Filter = L.T("变速工具项目 (*", "Stutter Pro projects (*") + ProjectFile.Ext + ")|*" + ProjectFile.Ext + L.T("|所有文件|*.*", "|All files|*.*");
                f.Multiselect = true;
                if (f.ShowDialog(this) != DialogResult.OK) return;

                CaptureUi();
                Doc d = Current;
                int added = 0;
                string err = null;

                foreach (string path in f.FileNames)
                {
                    try
                    {
                        Doc src = ProjectFile.Load(path);
                        foreach (Sheet sh in src.Sheets)
                        {
                            d.Sheets.Add(sh.CloneForCopy(UniqueSheetName(d, sh.Name)));
                            added++;
                        }
                    }
                    catch (Exception ex) { err = ex.Message; }
                }

                if (added == 0)
                {
                    _status.ForeColor = Ui.Warn;
                    _status.Text = L.T("没有导入任何图案", "No patterns imported") + (err == null ? "" : L.T("：", ": ") + err);
                    RestoreStatusForView();
                    return;
                }

                d.Active = d.Sheets.Count - 1;
                d.Dirty = true;
                ApplyUi();

                _status.ForeColor = Ui.Subtle;
                _status.Text = L.T("已导入 ", "Imported ") + added + L.T(" 个图案", " pattern(s)");
                RestoreStatusForView();
            }
        }

        void SwitchSheet(int i)
        {
            Doc d = Current;
            if (i < 0 || i >= d.Sheets.Count || i == d.Active) return;
            CaptureUi();
            d.Active = i;
            ApplyUi();
        }

        void NewSheet()
        {
            CaptureUi();
            Doc d = Current;
            string name = L.T("图案 ", "Pattern ") + (d.Sheets.Count + 1);
            int n = d.Sheets.Count + 1;
            bool clash = true;
            while (clash)
            {
                clash = false;
                foreach (Sheet sh in d.Sheets) if (sh.Name == name) { clash = true; break; }
                if (clash) name = L.T("图案 ", "Pattern ") + (++n);
            }
            d.Sheets.Add(d.Current.NewLikeCurrent(name));   // 新图案沿用上一张表的基本参数
            d.Active = d.Sheets.Count - 1;
            d.Dirty = true;
            ApplyUi();
        }

        void RenameSheet(int i)
        {
            Doc d = Current;
            if (i < 0 || i >= d.Sheets.Count) return;
            Sheet sheet = d.Sheets[i];
            if (_view != EditorView.Pattern) SwitchView(EditorView.Pattern);
            _sheetTabs.BeginRename(i, sheet.Name, L.T("图案名称", "Pattern name"), delegate(string name) { return RenameSheetTo(d, sheet, name); });
        }

        bool RenameSheetTo(Doc project, Sheet sheet, string name)
        {
            if (!ReferenceEquals(project, Current) || !project.Sheets.Contains(sheet)) return false;
            if (string.IsNullOrWhiteSpace(name)) { SetPatternEditStatus(L.T("图案名称不能为空", "Enter a pattern name"), true); return false; }
            if (name == sheet.Name) return true;
            CaptureUi();
            sheet.Name = name;
            project.Dirty = true;
            ApplyUi();
            return true;
        }

        bool CaptureProjectBeforeSwitch()
        {
            if (_docs.Count == 0) return true;
            _grid.CommitInline();
            _mapGrid.CommitInline();
            if (!_grid.EndEdit() || !_mapGrid.EndEdit()) return false;
            CaptureUi();
            CaptureActiveBeatmapStateToDoc();
            SyncBeatmapTabsToDoc();
            return true;
        }

        void NewDoc()
        {
            if (!CaptureProjectBeforeSwitch()) return;
            bool enteringEditor = InProjectNavigation;
            _docs.Add(MakeDoc());
            _docIndex = _docs.Count - 1;
            ActivateProject(enteringEditor);
        }

        void OpenDoc()
        {
            using (OpenFileDialog f = new OpenFileDialog())
            {
                f.Filter = L.T("变速工具项目 (*", "Stutter Pro projects (*") + ProjectFile.Ext + ")|*" + ProjectFile.Ext + L.T("|所有文件|*.*", "|All files|*.*");
                f.Multiselect = true;
                f.RestoreDirectory = true;
                if (f.ShowDialog(this) == DialogResult.OK) OpenProjectPaths(f.FileNames);
            }
        }

        internal void OpenProjectPaths(IEnumerable<string> paths)
        {
            bool enteringEditor = InProjectNavigation;
            Doc previous = Current;
            int previousCount = _docs.Count;
            if (!CaptureProjectBeforeSwitch()) return;
            foreach (string path in paths) OpenPath(path);
            if (previous != Current) ActivateProject(enteringEditor);
            else if (previousCount != _docs.Count) RefreshDocTabs();
        }

        void ActivateProject(bool enteringEditor)
        {
            _debounce.Stop();
            if (enteringEditor) _view = EditorView.Pattern;
            ApplyUi();
            if (enteringEditor) ApplyView();
        }

        bool OpenPath(string path)
        {
            try
            {
                path = Path.GetFullPath(path);
                int existing = _docs.FindIndex(doc => RecentProjectPaths.SamePath(doc.Path, path));
                if (existing >= 0) _docIndex = existing;
                else
                {
                    Doc d = ProjectFile.Load(path);
                    _docs.Add(d);
                    _docIndex = _docs.Count - 1;
                }
                RememberRecentProject(path);
                _status.ForeColor = Ui.Subtle;
                _status.Text = L.T("已打开 ", "Opened ") + Current.Title;
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("打开失败：\n", "Could not open:\n") + ex.Message, L.T("打开项目", "Open Project"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        bool SaveDoc(bool saveAs)
        {
            if (_docs.Count == 0) return false;
            CaptureActiveBeatmapStateToDoc();   // T35：保存前把当前谱面级状态（位置/倍速/细分/缩放）写进 doc
            CaptureUi();
            return SaveDocCore(Current, saveAs);
        }

        /// <summary>
        /// 保存指定项目。只写这个项目自己的数据，不把当前界面收进去——
        /// 退出时批量保存后台项目靠它，否则会用当前项目的内容覆盖别的项目。
        /// </summary>
        bool SaveDocCore(Doc d, bool saveAs)
        {
            if (d == null) return false;
            string path = d.Path;
            if (saveAs || path == null)
            {
                using (SaveFileDialog f = new SaveFileDialog())
                {
                    f.Filter = L.T("变速工具项目 (*", "Stutter Pro projects (*") + ProjectFile.Ext + ")|*" + ProjectFile.Ext;
                    f.FileName = d.Path == null ? RecoverySaveName(d)
                                                : System.IO.Path.GetFileName(d.Path);
                    if (f.ShowDialog(this) != DialogResult.OK) return false;
                    path = f.FileName;
                }
            }
            try
            {
                if (object.ReferenceEquals(d, Current)) SyncBeatmapTabsToDoc();
                ProjectFile.Save(d, path);
                ClearProjectRecovery(d);
                RememberRecentProject(d.Path);
                RefreshDocTabs();
                UpdateTitle();
                _status.ForeColor = Ui.Subtle;
                _status.Text = L.T("已保存 ", "Saved ") + d.Title;
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("保存失败：\n", "Could not save:\n") + ex.Message, L.T("保存项目", "Save Project"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        /// <summary>有未保存修改的项目。</summary>
        List<Doc> DirtyDocs()
        {
            List<Doc> list = new List<Doc>();
            foreach (Doc d in _docs) if (d.Dirty) list.Add(d);
            return list;
        }

        /// <summary>逐个保存未保存的项目；任何一个取消/失败都返回 false（退出中止）。</summary>
        bool SaveDirtyDocs()
        {
            CaptureActiveBeatmapStateToDoc();   // T35：当前项目保存前先收当前谱面级状态（后台项目已在切走时收好）
            foreach (Doc d in DirtyDocs())
                if (!SaveDocCore(d, false)) return false;
            return true;
        }

        /// <summary>
        /// 退出前确认：true = 可以关窗。有未保存项目时问“保存 / 不保存 / 取消”，
        /// 选保存就逐个写盘（没存过路径的弹“另存为”，取消那个对话框等于取消退出）。
        /// </summary>
        bool ConfirmExit(FormClosingEventArgs e)
        {
            // 系统关机 / 任务管理器结束进程时没人能点按钮，别把关机拖住
            if (e != null &&
                (e.CloseReason == CloseReason.WindowsShutDown ||
                 e.CloseReason == CloseReason.TaskManagerClosing))
            {
                if (_projectNavigation == null) SaveState(emergency: true);
                else
                {
                    CaptureRecoveryProjects(true);
                    SaveState();
                }
                return true;
            }

            if (HasMappingEditor)
            {
                ActiveMappingEditor.Activate();
                return false;
            }

            if (_grid != null && _grid.IsCurrentCellInEditMode) _grid.EndEdit();
            CaptureUi();

            List<Doc> dirty = DirtyDocs();
            if (dirty.Count > 0)
            {
                string text = dirty.Count == 1
                    ? L.T("「", "“") + dirty[0].Title + L.T("」有未保存的修改。\n退出前要保存吗？", "” has unsaved changes.\nSave before exiting?")
                    : L.T("有 ", "There are ") + dirty.Count + L.T(" 个项目还没保存。\n退出前要保存吗？", " unsaved projects.\nSave before exiting?");
                DialogResult r = MessageBox.Show(this, text, L.T("退出 Stutter Pro", "Exit Stutter Pro"),
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return false;
                if (r == DialogResult.Yes && !SaveDirtyDocs()) return false;
            }

            foreach (Doc doc in _docs) ClearProjectRecovery(doc);
            SaveState();
            return true;
        }

        /// <summary>关掉某个项目；返回 false 表示用户取消。</summary>
        bool CloseDocAt(int index)
        {
            if (index < 0 || index >= _docs.Count) return true;
            bool closingActive = index == _docIndex;
            if (closingActive) CaptureUi();

            Doc d = _docs[index];
            if (d.Dirty)
            {
                DialogResult r = MessageBox.Show(this,
                    L.T("「", "“") + d.Title + L.T("」有未保存的修改，保存吗？", "” has unsaved changes. Save them?"),
                    L.T("关闭项目", "Close Project"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return false;
                if (r == DialogResult.Yes && !SaveDocCore(d, false)) return false;
            }

            if (_docs.Count == 1 && _projectNavigation != null)
            {
                if (_patternWindow != null) _patternWindow.Close();
                if (_beatmapWindow != null) _beatmapWindow.Close();
                ClearBeatmapPreview();
                _debounce.Stop();
            }
            ClearProjectRecovery(d);
            _docs.RemoveAt(index);
            ResetSvTrackTransientState();   // 04A：项目集合变化，释放临时选择/菜单
            _beatmapEditUndo.ClearProject(d);
            if (_docs.Count == 0)
            {
                _preEditSnap = null;
                _displayedTable = null;
                if (_projectNavigation != null)
                {
                    _docIndex = -1;
                    _beatmapTabsOwner = null;
                    RefreshDocTabs();
                    ShowProjectNavigation();
                }
                else
                {
                    _docs.Add(MakeDoc());
                    _docIndex = 0;
                    ApplyUi();
                }
                return true;
            }
            if (_docIndex > index) _docIndex--;
            if (_docIndex >= _docs.Count) _docIndex = _docs.Count - 1;
            ApplyUi();
            return true;
        }

        void CloseDoc() { CloseDocAt(_docIndex); }

        ToolStripMenuItem[] _projectCommands;

        void UpdateProjectCommands()
        {
            foreach (ToolStripMenuItem command in _projectCommands) command.Enabled = _docs.Count > 0;
        }

        MenuStrip BuildMenu()
        {
            MenuStrip m = Ui.CreateMenu();
            m.Dock = DockStyle.Fill;
            m.BackColor = Ui.Bg;
            m.GripStyle = ToolStripGripStyle.Hidden;
            m.Font = Ui.SmallFont;
            m.Padding = new Padding(0);

            ToolStripMenuItem file = new ToolStripMenuItem(L.T("文件", "File"));
            file.DropDownItems.Add(Item(L.T("新建项目", "New Project"), Keys.Control | Keys.N, delegate { NewDoc(); }));
            file.DropDownItems.Add(Item(L.T("打开…", "Open…"), Keys.Control | Keys.O, delegate { OpenDoc(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            var save = Item(L.T("保存", "Save"), Keys.Control | Keys.S, delegate { SaveDoc(false); });
            var saveAs = Item(L.T("另存为…", "Save As…"), Keys.Control | Keys.Shift | Keys.S, delegate { SaveDoc(true); });
            file.DropDownItems.Add(save);
            file.DropDownItems.Add(saveAs);
            file.DropDownItems.Add(new ToolStripSeparator());
            AddBeatmapExportItems(file);
            file.DropDownItems.Add(new ToolStripSeparator());
            var close = Item(L.T("关闭当前项目", "Close Current Project"), Keys.None, delegate { CloseDoc(); });
            file.DropDownItems.Add(close);
            _projectCommands = new[] { save, saveAs, close };
            file.DropDownOpening += delegate { UpdateProjectCommands(); };
            m.Items.Add(file);


            ToolStripMenuItem set = new ToolStripMenuItem(L.T("全局设置", "Global Settings"));
            set.Name = "globalSettingsMenu";
            var language = new ToolStripMenuItem("语言 / Language");
            AddLanguages(language.DropDownItems);
            set.DropDownItems.Add(language);
            set.DropDownItems.Add(new ToolStripSeparator());
            // T24/T35：「全局设置」的选项都是软件级、统一存 settings.ini（GlobalSettings）：
            // 启动时已 Load；每次修改由 setter 立即写回。
            // ①倍速播放时保持音高 ②撤销次数上限… ③音量… ④特殊节拍细分（T35 新增，默认不勾选）。
            // 「时间显示格式」仍是 settings.ini 里的全局设置项（timeformat=clock|ms）与
            // GlobalSettings.TimeFormat API，但**不占菜单项**（由 B 的“单击时间”切换，T26）。
            // 修改约定见协议 v5 §4.1：A/B 任一方改全局设置都要通知另一方。
            _keepPitchItem = new ToolStripMenuItem(L.T("倍速播放时保持音高", "Preserve Pitch at Different Playback Rates"));
            _keepPitchItem.CheckOnClick = true;
            _keepPitchItem.Checked = GlobalSettings.KeepPitchOnSpeed;
            _keepPitchItem.Click += delegate { GlobalSettings.KeepPitchOnSpeed = _keepPitchItem.Checked; };
            set.DropDownItems.Add(_keepPitchItem);

            set.DropDownItems.Add(Item(L.T("撤销次数上限…", "Undo History Limit…"), Keys.None, delegate { ShowUndoLimit(); }));
            set.DropDownItems.Add(Item(L.T("音量…", "Volume…"), Keys.None, delegate { ShowVolume(); }));
            set.DropDownItems.Add(Item(L.T("音频延迟补偿…", "Audio Offset…"), Keys.None, delegate { ShowAudioAdvance(); }));

            // T35：特殊节拍细分（B 的 T33 细分条按它切换 1/1–1/16 与标准集合；默认不勾选）
            _specialDivisionItem = new ToolStripMenuItem(L.T("特殊节拍细分", "Extended Beat Snap Divisors"));
            _specialDivisionItem.CheckOnClick = true;
            _specialDivisionItem.Checked = GlobalSettings.SpecialBeatDivision;
            _specialDivisionItem.Click += delegate
            {
                GlobalSettings.SpecialBeatDivision = _specialDivisionItem.Checked;
            };
            set.DropDownItems.Add(_specialDivisionItem);

            // 目标播放帧率（60/120/144/180/240/480，单选、默认 240；
            // 鼠标悬停「目标播放帧率」即展开右侧子项）
            ToolStripMenuItem fps = new ToolStripMenuItem(L.T("目标播放帧率", "Target Frame Rate"));
            _fpsItems = new ToolStripMenuItem[GlobalSettings.TargetFrameRateOptions.Length];
            for (int i = 0; i < GlobalSettings.TargetFrameRateOptions.Length; i++)
            {
                int value = GlobalSettings.TargetFrameRateOptions[i];
                ToolStripMenuItem fi = new ToolStripMenuItem(value.ToString(CultureInfo.InvariantCulture));
                fi.Tag = value;
                fi.Checked = GlobalSettings.TargetFrameRate == value;
                fi.Click += delegate
                {
                    GlobalSettings.TargetFrameRate = value;   // 改即写 + 通知 B
                    SyncTargetFrameRateChecks();
                };
                _fpsItems[i] = fi;
                fps.DropDownItems.Add(fi);
            }
            set.DropDownItems.Add(fps);

            m.Items.Add(set);

            _clipLabel = new ToolStripLabel(L.T("剪贴板：空", "Clipboard: Empty"));
            _clipLabel.Alignment = ToolStripItemAlignment.Right;
            _clipLabel.ForeColor = Ui.Subtle;
            m.Items.Add(_clipLabel);

            return m;
        }

        ToolStripMenuItem Item(string text, Keys keys, EventHandler onClick)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            if (keys != Keys.None) it.ShortcutKeys = keys;
            it.ShowShortcutKeys = keys != Keys.None;
            it.Click += onClick;
            return it;
        }

        internal static bool IsRedoKey(Keys keyData)
        {
            return keyData == (Keys.Control | Keys.Y) || keyData == (Keys.Control | Keys.Shift | Keys.Z);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_docs.Count == 0) return base.ProcessCmdKey(ref msg, keyData);
            if (TryRouteToolShortcut(ref msg, keyData)) return true;
            if (HasMappingEditor)
            {
                if (keyData == Keys.Space && HandleBeatmapSpaceKeyDown(BeatmapPreview.IsAutoRepeatedKeyDown(msg))) return true;
                if ((keyData & (Keys.Control | Keys.Alt)) != 0) return true;
            }
            if (HandleMappingClipboardKey(keyData)) return true;
            bool redo = IsRedoKey(keyData);
            if (redo || keyData == (Keys.Control | Keys.Z))
            {
                IntPtr handle = msg.HWnd;
                if (handle == IntPtr.Zero && FocusedEditorControl != null && FocusedEditorControl.ContainsFocus)
                    handle = ToolShortcutFocus();
                Control source = handle == IntPtr.Zero ? null : Control.FromChildHandle(handle);
                if (_notes != null && source == _notes) { TransferNotesHistory(redo); return true; }
                if (handle != IntPtr.Zero && IsNativeTextEditor(handle)) return false;
                for (Control control = source; control != null; control = control.Parent)
                    if (control is TextBoxBase || control is ComboBox || control is UpDownBase) return false;
                Form window = source == null ? null : source.FindForm();
                EditorView view = window != null && window == _patternWindow ? EditorView.Pattern
                    : window != null && window == _beatmapWindow ? EditorView.Beatmap : _view;
                if (view == EditorView.Beatmap) TransferBeatmapHistory(redo, null);
                else TransferPatternHistory(redo);
                return true;
            }
            // T26：谱面视图下空格=播放/暂停（输入框/表格编辑/模态/菜单展开时不拦截；
            // 控件内部也有 ProcessCmdKey 兜底，这里管窗体级焦点）。
            if (keyData == Keys.Space && HandleBeatmapSpaceKeyDown(BeatmapPreview.IsAutoRepeatedKeyDown(msg))) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

    }
}
