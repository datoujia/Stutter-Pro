using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace StutterPro
{
    // The application owns the message loop so a translated window can replace the
    // current one without closing projects or going through the quit confirmation.
    internal sealed class EditorApplicationContext : ApplicationContext
    {
        internal EditorApplicationContext(MainForm window) : base(window)
        {
            window.ChangeApplicationLanguage = ChangeLanguage;
        }

        void ChangeLanguage(bool english)
        {
            MainForm previous = (MainForm)MainForm;
            MainForm replacement;
            try { replacement = previous.CreateLocalizedWindow(english); }
            catch (Exception ex)
            {
                MessageBox.Show(previous, L.T("无法切换语言：\n", "Could not switch languages:\n") + ex.Message,
                    "语言 / Language", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (replacement == null) return;
            replacement.ChangeApplicationLanguage = ChangeLanguage;
            MainForm = replacement;
            previous.Dispose();
            replacement.Show();
            replacement.Activate();
            if (!string.IsNullOrEmpty(GlobalSettings.LastSaveError))
                MessageBox.Show(replacement,
                    L.T("语言已切换，但未能保存设置：\n", "The language has changed, but the preference could not be saved:\n") +
                    GlobalSettings.LastSaveError, "语言 / Language", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    partial class MainForm
    {
        internal Action<bool> ChangeApplicationLanguage;

        void AddLanguages(ToolStripItemCollection items)
        {
            foreach (bool english in new[] { false, true })
            {
                var item = new ToolStripMenuItem(english ? "English" : "简体中文");
                item.Name = english ? "languageEnglish" : "languageChinese";
                item.Checked = english == L.IsEnglish;
                item.Click += delegate
                {
                    if (english == L.IsEnglish || ChangeApplicationLanguage == null) return;
                    if (HasMappingEditor) { ActiveMappingEditor.Activate(); return; }
                    ChangeApplicationLanguage(english);
                };
                items.Add(item);
            }
        }

        internal MainForm CreateLocalizedWindow(bool english)
        {
            if (english == L.IsEnglish || HasMappingEditor) return null;
            if (InlineNameEditor.Active != null)
            {
                InlineNameEditor.Active.Accept();
                if (InlineNameEditor.Active != null) return null;
            }
            bool playing = _beatmapPreview != null && _beatmapPreview.IsPlaying;
            if (_docs.Count > 0)
            {
                // A menu click can leave a formula editor focused. Resolve the
                // expression before copying the table, just as Enter would.
                CommitFormula(_base, true);
                CommitFormula(_offset, false);
                if (_base.Text.TrimStart().StartsWith("=", StringComparison.Ordinal) ||
                    _offset.Text.TrimStart().StartsWith("=", StringComparison.Ordinal)) return null;
                _grid.CommitInline();
                _mapGrid.CommitInline();
                if (!_grid.EndEdit() || !_mapGrid.EndEdit() || !ValidateChildren()) return null;
                if (_debounce.Enabled) { _debounce.Stop(); Recompute(); }
                CommitParamPreEdit();
                CaptureUi();
                if (playing) _beatmapPreview.Pause();
                CaptureLoadedBeatmapStateToDoc();
                SyncBeatmapTabsToDoc();
            }

            MainForm next = null;
            GlobalSettings.English = english;
            try
            {
                next = new MainForm(true, false);
                next.StartPosition = FormStartPosition.Manual;
                next.Bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                next.WindowState = WindowState;
                next._docs.AddRange(_docs);
                next._docIndex = _docIndex;
                next._view = _view;
                next._pendingEmergencyDraft = _pendingEmergencyDraft;
                if (_docs.Count > 0)
                {
                    next.ApplyUi();
                    next.ApplyView();
                    next._tableHistory = _tableHistory;
                    next._notesHistory = _notesHistory;
                    next._beatmapEditUndo = _beatmapEditUndo;
                    if (_patternWindow != null) next.RestoreLocalizedEditor(_patternWindow, EditorView.Pattern);
                    if (_beatmapWindow != null) next.RestoreLocalizedEditor(_beatmapWindow, EditorView.Beatmap);
                    if (_combinedEditors) next.SetCombinedEditors(true);
                    next.SwitchView(_view);
                }
                else if (_navigationProjects != null && _navigationProjects.MultiSelect) next.RecoverPendingProject();
                else if (_navigationRecent != null && _navigationRecent.Visible && Directory.Exists(_navigationFolder))
                    next.ShowProjectDirectory(_navigationFolder);

                // Keep the existing draft leases and their sequence numbers. A write
                // already in flight still targets the same project and draft.
                foreach (var draft in _projectRecoveries) next._projectRecoveries.Add(draft.Key, draft.Value);
                _projectRecoveries.Clear();
                next._projectRecoverySequence = _projectRecoverySequence;
                next._failedProjectRecoveries = _failedProjectRecoveries;
                next.RefreshProjectRecoveryStatus();
                if (playing) next.Shown += delegate { next._beatmapPreview.Play(); };
                GlobalSettings.Save();
                return next;
            }
            catch
            {
                GlobalSettings.English = !english;
                if (next != null) next.Dispose();
                if (playing) _beatmapPreview.Play();
                throw;
            }
        }

        void RestoreLocalizedEditor(Form original, EditorView view)
        {
            DetachEditor(view);
            var window = WindowFor(view);
            window.Bounds = original.WindowState == FormWindowState.Normal ? original.Bounds : original.RestoreBounds;
            window.WindowState = original.WindowState;
        }
    }
}
