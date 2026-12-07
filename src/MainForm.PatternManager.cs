using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        Panel _patternHost;
        MappingManagerPanel _patternManager;
        string _activePatternManagerKey;

        int FullPatternEditorMinimumWidth
        {
            get { return PatternEditorMinimumWidth + Ui.S(6 + 300 + 10) + MappingManagerPanel.MinimumExpandedWidth; }
        }

        void PatternColumnWidthChanged(object sender, DataGridViewColumnEventArgs e)
        {
            if (!_uiApplyDone || (_grid == sender && e.Column.Index == PatternGrid.TimeColumn)) return;
            if (_patternWindow != null) _patternWindow.UpdatePatternMinimumWidth();
            LayoutPatternManagerWidth();
            LayoutPatternWorkspace();
            if (_combinedEditors)
            {
                UpdateCombinedMinimumSize();
                LayoutWorkspace();
            }
        }

        Control BuildPatternManagerHost(Control editor)
        {
            _patternManager = new MappingManagerPanel
            {
                Dock = DockStyle.Right,
                Margin = Padding.Empty,
                IsPatternEditor = true,
                ShowSourcePlot = false
            };
            _patternManager.RowActivated += ActivatePatternManagerRow;
            _patternManager.PatternOpened += OpenPatternFromEditorTree;
            _patternManager.RowActionRequested += HandlePatternManagerAction;
            _patternManager.PatternReorderRequested += ReorderPatternManagerRows;

            _patternHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            _patternHost.Controls.Add(editor);
            _patternHost.Controls.Add(_patternManager);
            _patternHost.ClientSizeChanged += delegate { LayoutPatternManagerWidth(); };
            _afterUiApply.Add(LayoutPatternManagerWidth);
            return _patternHost;
        }

        void LayoutPatternManagerWidth()
        {
            if (!_uiApplyDone) return;
            // Leave room for the data table, divider, NOTE/output column and their padding.
            int preferredEditorWidth = PatternEditorMinimumWidth + Ui.S(6 + 300 + 10);
            int width = WorkspaceLayout.Clamp(_patternHost.ClientSize.Width - preferredEditorWidth,
                MappingManagerPanel.MinimumExpandedWidth, MappingManagerPanel.RecommendedWidth);
            if (_patternManager.Width != width) _patternManager.Width = width;
        }

        void SyncPatternMappingRows(MappingManagerRow ordinary, MappingManagerRow composite, string beatmapName)
        {
            if (_patternManager == null || _patternManager.IsDisposed || _docs.Count == 0) return;
            _patternManager.SetRows(new[] { ClonePatternManagerRow(ordinary), ClonePatternManagerRow(composite) }, beatmapName);
            string activeKey = Current.Sheets.Count == 0 ? null : MappingPatternPrefix + Current.Current.Id;
            _patternManager.SetSelection(activeKey, null);
            if (_activePatternManagerKey == activeKey) return;
            _activePatternManagerKey = activeKey;
            if (activeKey != null) _patternManager.RevealRow(activeKey);
        }

        static MappingManagerRow ClonePatternManagerRow(MappingManagerRow row)
        {
            var copy = new MappingManagerRow(row.Key, row.Kind, row.Text)
            {
                Eye = row.Eye,
                Detail = row.Detail,
                DropKind = row.DropKind,
                Invalid = row.Invalid,
                CanReverse = row.CanReverse
            };
            foreach (MappingManagerRow child in row.Children) copy.Children.Add(ClonePatternManagerRow(child));
            return copy;
        }

        void ActivatePatternManagerRow(string key)
        {
            if (!HasMappingEditor) SwitchSheet(MappingPatternIndex(key));
        }

        void OpenPatternFromEditorTree(string key)
        {
            int index = MappingPatternIndex(key);
            if (index < 0 || HasMappingEditor || InProjectNavigation) return;
            SwitchSheet(index);
            if (Current.Active != index || (_patternWindow == null && _beatmapWindow == null)) return;
            Form target = _beatmapWindow == null ? (Form)this : _beatmapWindow;
            if (target.WindowState == FormWindowState.Minimized) target.WindowState = FormWindowState.Normal;
            target.Activate();
            SwitchView(EditorView.Beatmap);
            if (_view != EditorView.Beatmap) return;
            ActivateMappingRow(key);
            _mappingManager.RevealRow(key);
            _mappingManager.Focus();
        }

        void HandlePatternManagerAction(string key, MappingRowAction action)
        {
            if (HasMappingEditor) return;
            if (key == "ordinary" && action == MappingRowAction.NewSubgroup)
            {
                NewSheet();
                return;
            }
            int index = MappingPatternIndex(key);
            if (index < 0) return;
            switch (action)
            {
                case MappingRowAction.Rename: RenameSheet(index); break;
                case MappingRowAction.DuplicatePattern: DuplicateSheet(index); break;
                case MappingRowAction.Delete: DeleteSheetAt(index); break;
            }
        }

        void ReorderPatternManagerRows(string sourceKey, string targetKey, bool insertAfter)
        {
            if (!HasMappingEditor) ReorderMappingPatterns(sourceKey, targetKey, insertAfter);
        }

        void RenameSheet(int index)
        {
            Doc project = Current;
            if (index < 0 || index >= project.Sheets.Count) return;
            Sheet sheet = project.Sheets[index];
            if (_view != EditorView.Pattern || _combinedEditors) ShowEditor(EditorView.Pattern);
            if (_view != EditorView.Pattern || !_patternManager.Visible) return;
            _patternManager.BeginNameEdit(MappingPatternPrefix + sheet.Id, sheet.Name, L.T("图案名称", "Pattern name"),
                name => RenameSheetTo(project, sheet, name));
        }
    }
}
