using System;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        SvBarTimeDialog _timeEditor;
        BeatmapDoc _timeEditorTarget;
        string _timeEditorBarId = "";
        string _timeEditorLayerId = "";

        internal Form ActiveMappingEditor { get { return (Form)_timeEditor ?? (Form)_generatedSettings ?? _svRangeTimeEditor; } }
        internal bool HasMappingEditor { get { return ActiveMappingEditor != null; } }
        internal string MappingEditorBarId { get { return _timeEditor == null ? GeneratedSettingsId : _timeEditorBarId; } }

        Action LockMappingEditorControls()
        {
            Control[] controls = { _topBar, _patternHost, _charts, _beatmapTabs, _mappingPane,
                _fileOptionsChild, _tempoChild };
            var enabled = new bool[controls.Length];
            for (int i = 0; i < controls.Length; i++)
            {
                enabled[i] = controls[i].Enabled;
                controls[i].Enabled = false;
            }
            return delegate
            {
                for (int i = 0; i < controls.Length; i++)
                    if (!controls[i].IsDisposed) controls[i].Enabled = enabled[i];
            };
        }

        internal void SetMappingEditorRange(string layerId, double start, double end)
        {
            if (_timeEditor == null) { SetGeneratedSettingsRange(layerId, start, end); return; }
            _timeEditorLayerId = layerId;
            _timeEditor.SetPreviewRange(start, end);
        }

        internal void EditSelectedSvBarTimes()
        {
            if (HasMappingEditor || _patternPainter == null) return;
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            SvBarData bar = FindSvBarById(target, _patternPainter.SelectedBarId);
            if (project == null || target == null || target.SvUnsupported || bar == null)
            {
                SetPatternEditStatus(L.T("请先选中一条可编辑的 SV 长条", "Select an editable SV mapping first."), true);
                return;
            }

            var dialog = new SvBarTimeDialog(bar.StartMs, bar.EndMs);
            string barId = bar.Id;
            string sourceRevision = TimeEditorSourceRevision(project, target, bar.SourceSheetId);
            ulong revision = SvBarEditSession.ComputeRevision(target);
            long chartGeneration = _beatmapPreview.PatternChartGeneration;
            _timeEditor = dialog;
            _timeEditorTarget = target;
            _timeEditorBarId = barId;
            _timeEditorLayerId = bar.LayerId;
            _patternPainter.ReleaseDraftAndCapture();
            Action restoreControls = LockMappingEditorControls();

            dialog.PreviewUpdated += RefreshPatternBarsOnly;
            dialog.CommitRequested = delegate(double start, double end, out bool changed, out string error)
            {
                changed = false;
                error = L.T("编辑目标已变化，请重新打开", "The edit target has changed. Reopen the editor.");
                if (_view != EditorView.Beatmap || !ReferenceEquals(Current, project) ||
                    !ReferenceEquals(CurrentBeatmapDoc(), target) || _beatmapPreview.PatternChartGeneration != chartGeneration ||
                    revision != SvBarEditSession.ComputeRevision(target)) return false;
                SvBarData current = FindSvBarById(target, barId);
                if (current == null) return false;
                if (TimeEditorSourceRevision(project, target, current.SourceSheetId) != sourceRevision)
                {
                    error = L.T("源图案已变化，请重新打开", "The source pattern has changed. Reopen the editor.");
                    return false;
                }

                error = "";
                bool moved = current.LayerId != _timeEditorLayerId;
                bool timeChanged = start != current.StartMs || end != current.EndMs;
                if (!moved && !timeChanged) return true;
                var session = new SvBarEditSession(project, target.Id, CreateSvTrackEditProvider());
                if ((moved && !session.MoveBarToLayer(barId, _timeEditorLayerId, out error)) ||
                    (timeChanged && !session.ChangeBarTimes(barId, start, end, out error))) return false;

                _applyingMappingEditor = true;
                try
                {
                    if (!session.TryCommit(out error)) return false;
                    revision = SvBarEditSession.ComputeRevision(target);
                    changed = true;
                    SetPatternEditStatus(L.T("已应用长条起止时间", "Mapping start and end times applied"), false);
                    return true;
                }
                finally { _applyingMappingEditor = false; }
            };
            dialog.FormClosed += delegate
            {
                _timeEditor = null;
                _timeEditorTarget = null;
                _timeEditorBarId = _timeEditorLayerId = "";
                if (Disposing || IsDisposed) return;
                restoreControls();
                if (_patternPainter != null) _patternPainter.ReleaseDraftAndCapture();
                RefreshPatternBarsOnly();
            };
            dialog.Show(this);
            _beatmapPreview.InvalidatePatternForHost();
        }

        static string TimeEditorSourceRevision(Doc project, BeatmapDoc target, string sourceId)
        {
            SourcePatternOption source = SourcePatternCatalog.Find(project, target, sourceId);
            return source == null || source.Fragment == null ? "" : source.Fragment.SourceRevision ?? "";
        }

        BeatmapDoc BuildTimeEditorPreview(BeatmapDoc target)
        {
            if (_timeEditor == null || target == null || !ReferenceEquals(target, _timeEditorTarget)) return target;
            double start, end;
            if (!_timeEditor.TryReadRange(out start, out end)) return target;
            SvBarData live = FindSvBarById(target, _timeEditorBarId);
            if (live == null || (live.StartMs == start && live.EndMs == end && live.LayerId == _timeEditorLayerId)) return target;
            BeatmapDoc draft = target.Clone(target.Name);
            SvLayerData source = draft.SvLayers.Find(layer => layer != null && layer.Id == live.LayerId);
            SvLayerData destination = draft.SvLayers.Find(layer => layer != null && layer.Id == _timeEditorLayerId);
            if (source == null || destination == null) return target;
            SvBarData bar = FindSvBarById(draft, _timeEditorBarId);
            if (source != destination)
            {
                source.Bars.Remove(bar);
                destination.Bars.Add(bar);
                bar.LayerId = destination.Id;
                if (!bar.RuleOverride.HasValue) bar.RuleOverride = source.DefaultRule;
            }
            bar.StartMs = start;
            bar.EndMs = end;
            var validation = new SvModelValidation();
            SvBatchMappingData.ValidateLayerOccupancy(destination, validation);
            return validation.IsValid ? draft : target;
        }
    }
}
