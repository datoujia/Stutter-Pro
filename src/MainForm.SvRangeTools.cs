using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        SvBarTimeDialog _svRangeTimeEditor;
        string _svRangeTimeEditorId = "";
        internal IMappingClipboard FilterClipboard = SvFilterClipboard.Instance;

        void BindSvRangeTools(BeatmapPreview preview)
        {
            if (preview == null) return;
            preview.CanEditSvRange = delegate(string id)
            {
                BeatmapDoc target = CurrentBeatmapDoc();
                return _view == EditorView.Beatmap && target != null && !target.SvUnsupported &&
                    (!HasMappingEditor || (_svRangeTimeEditor != null && id == _svRangeTimeEditorId));
            };
            preview.GenerateReverseRange = TryGenerateReversePattern;
            preview.CommitFilterRange = CommitFilterGesture;
            preview.UpdateSvRangeEditor = delegate(string id, double start, double end)
            {
                if (_svRangeTimeEditor != null && id == _svRangeTimeEditorId)
                    _svRangeTimeEditor.SetPreviewRange(start, end);
            };
            preview.RequestSvRangeAction = RunSvRangeHostAction;
            preview.HandleFilterClipboard = HandleFilterClipboardKey;
            preview.SvRangeStatus = SetPatternEditStatus;
        }

        static SvFilterData FindFilter(BeatmapDoc target, string id)
        {
            return target == null || string.IsNullOrEmpty(id) ? null : target.SvFilters.Find(filter => filter.Id == id);
        }

        void CommitFilterGesture(string id, double start, double end)
        {
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null || HasMappingEditor || MappingTool != SvMappingTool.Filter) return;
            SvFilterData filter = FindFilter(target, id);
            if (string.IsNullOrEmpty(id))
            {
                ShowFilterSettings(target, new SvFilterData(Guid.NewGuid().ToString("N"), start, end, SvFilterSettings.Default), true);
                return;
            }
            if (filter == null || (start == filter.StartMs && end == filter.EndMs)) return;
            string error;
            bool ok = CommitFilterChange(target, id, new SvFilterData(id, start, end, filter.Settings), out error);
            SetPatternEditStatus(ok ? L.T("已调整滤镜区间", "Filter range updated") : error, !ok);
        }

        bool CommitFilterChange(BeatmapDoc target, string replacedId, SvFilterData replacement, out string error)
        {
            var filters = new List<SvFilterData>(target.SvFilters);
            if (replacedId.Length > 0 && filters.RemoveAll(item => item.Id == replacedId) != 1)
            { error = L.T("滤镜条已变化", "The filter range has changed."); return false; }
            if (replacement != null) filters.Add(replacement);
            if (!TryCommitSvFilters(target, filters, out error)) return false;
            _beatmapPreview.SelectFilterRange(replacement == null ? null : replacement.Id);
            return true;
        }

        void ShowFilterSettings(BeatmapDoc target, SvFilterData filter, bool create)
        {
            if (create)
                foreach (SvFilterData other in target.SvFilters)
                    if (other.StartMs < filter.EndMs && filter.StartMs < other.EndMs)
                    { SetPatternEditStatus(L.T("滤镜区间不能重叠", "Filter ranges cannot overlap."), true); return; }

            using (var dialog = new SvFilterSettingsDialog(filter.Settings))
            {
                DialogResult result;
                if (create) _beatmapPreview.SetSvRangeEditorDraft(filter.Id, filter.StartMs, filter.EndMs);
                try { result = dialog.ShowDialog(this); }
                finally { if (create) _beatmapPreview.SetSvRangeEditorDraft(null, 0, 0); }
                if (result != DialogResult.OK || !ReferenceEquals(target, CurrentBeatmapDoc())) return;
                SvFilterSettings settings = dialog.Settings;
                if (!create && SameFilterSettings(filter.Settings, settings)) return;
                string error;
                var replacement = new SvFilterData(filter.Id, filter.StartMs, filter.EndMs, settings);
                bool ok = CommitFilterChange(target, create ? "" : filter.Id, replacement, out error);
                SetPatternEditStatus(ok ? (create ? L.T("已添加滤镜", "Filter added") : L.T("已更新滤镜设置", "Filter settings updated")) : error, !ok);
            }
        }

        static bool SameFilterSettings(SvFilterSettings a, SvFilterSettings b)
        {
            return a.Multiplier == b.Multiplier && a.SampleSet == b.SampleSet && a.SampleIndex == b.SampleIndex &&
                a.Volume == b.Volume && a.Kiai == b.Kiai && a.IncludeLnTail == b.IncludeLnTail;
        }

        void RunSvRangeHostAction(string id, SvRangeAction action)
        {
            if (HasMappingEditor) return;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null) return;
            bool filter = MappingTool == SvMappingTool.Filter;
            if (action == SvRangeAction.Time) { EditSvRangeTime(target, id, filter); return; }
            SvFilterData data = filter ? FindFilter(target, id) : null;
            if (data == null) return;
            if (action == SvRangeAction.Settings) ShowFilterSettings(target, data, false);
            else if (action == SvRangeAction.Delete)
            {
                string error;
                bool ok = CommitFilterChange(target, id, null, out error);
                SetPatternEditStatus(ok ? L.T("已删除滤镜", "Filter deleted") : error, !ok);
            }
        }

        void EditSvRangeTime(BeatmapDoc target, string id, bool filter)
        {
            BeatmapPreview preview = _beatmapPreview;
            Doc project = Current;
            double start, end;
            if (filter)
            {
                SvFilterData existing = FindFilter(target, id);
                if (existing == null) return;
                start = existing.StartMs;
                end = existing.EndMs;
            }
            else if (!preview.TryGetReverseRange(id, out start, out end)) return;

            var dialog = new SvBarTimeDialog(start, end) { Text = filter ? L.T("精确编辑滤镜起止时间", "Edit Filter Start and End Times") : L.T("精确编辑逆向条起止时间", "Edit Reverse Range Start and End Times") };
            _svRangeTimeEditor = dialog;
            _svRangeTimeEditorId = id;
            Action restoreControls = LockMappingEditorControls();
            long generation = preview.PatternChartGeneration;
            dialog.PreviewUpdated += delegate
            {
                double draftStart, draftEnd;
                if (dialog.TryReadRange(out draftStart, out draftEnd))
                    preview.SetSvRangeEditorDraft(id, draftStart, draftEnd);
                else preview.SetSvRangeEditorDraft(id, start, end);
            };
            dialog.CommitRequested = delegate(double newStart, double newEnd, out bool changed, out string error)
            {
                changed = false;
                error = L.T("编辑目标已变化，请重新打开", "The edit target has changed. Reopen the editor.");
                if (!ReferenceEquals(Current, project) || !ReferenceEquals(CurrentBeatmapDoc(), target) ||
                    preview.PatternChartGeneration != generation) return false;
                error = "";
                if (newStart == start && newEnd == end) return true;
                if (filter)
                {
                    SvFilterData existing = FindFilter(target, id);
                    if (existing == null) { error = L.T("滤镜条已变化", "The filter range has changed."); return false; }
                    _applyingMappingEditor = true;
                    try
                    {
                        if (!CommitFilterChange(target, id, new SvFilterData(id, newStart, newEnd, existing.Settings), out error)) return false;
                    }
                    finally { _applyingMappingEditor = false; }
                }
                else if (!preview.TrySetReverseRange(id, newStart, newEnd, out error)) return false;
                start = newStart;
                end = newEnd;
                changed = true;
                SetPatternEditStatus(L.T("已应用起止时间", "Start and end times applied"), false);
                return true;
            };
            dialog.FormClosed += delegate
            {
                _svRangeTimeEditor = null;
                _svRangeTimeEditorId = "";
                if (Disposing || IsDisposed || preview.IsDisposed) return;
                preview.SetSvRangeEditorDraft(null, 0, 0);
                restoreControls();
            };
            preview.SetSvRangeEditorDraft(id, start, end);
            dialog.Show(this);
        }

        bool HandleFilterClipboardKey(bool copy, string id)
        {
            if (HasMappingEditor || _view != EditorView.Beatmap || MappingTool != SvMappingTool.Filter || AnyTopMenuOpen()) return false;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null || target.SvUnsupported) return false;
            string error;
            bool ok;
            if (copy)
            {
                SvFilterData filter = FindFilter(target, id);
                if (filter == null) return false;
                string payload = SvFilterClipboard.Encode(filter);
                ok = FilterClipboard.TryWrite(L.T("滤镜条 · ", "Filter range · ") + (filter.EndMs - filter.StartMs).ToString("0.###") + " ms", payload, out error);
            }
            else
            {
                string payload;
                SvFilterData filter;
                ok = FilterClipboard.TryRead(out payload, out error);
                if (ok)
                {
                    double start = Math.Max(0, _beatmapPreview.JudgeTimeExact);
                    ok = SvFilterClipboard.TryDecode(payload, start, out filter);
                    if (ok) ok = CommitFilterChange(target, "", filter, out error);
                    else error = L.T("剪贴板中的滤镜条无效", "The filter range in the clipboard is invalid.");
                }
            }
            SetPatternEditStatus(ok ? (copy ? L.T("已复制滤镜条", "Filter range copied") : L.T("已粘贴滤镜条", "Filter range pasted")) : error, !ok);
            return true;
        }
    }

    internal sealed partial class MainFormPatternPainter
    {
        internal Rectangle OsuReverseBody() { return OsuReverseBody(_lastGeometry); }

        Rectangle OsuReverseBody(PreviewGeometrySnapshot geometry)
        {
            if (_owner.MappingTool != SvMappingTool.Reverse || geometry == null ||
                geometry.ChartGeneration != _preview.PatternChartGeneration || geometry.Tracks.Length == 0 ||
                geometry.PatternBoundaryReason != PatternBoundaryReason.None) return Rectangle.Empty;
            PatternTrack track = geometry.Tracks[0];
            if (!track.Visible || track.Kind != PatternTrackKind.OsuBase) return Rectangle.Empty;
            Rectangle body = Rectangle.Intersect(VisibleBodyContent(geometry), track.Rect);
            Rectangle row, rail, thumb;
            if (TryGetTrackRangeScrollbar(track, out row, out rail, out thumb) && row.Bottom > body.Top)
                body = Rectangle.FromLTRB(body.Left, row.Bottom, body.Right, Math.Max(row.Bottom, body.Bottom));
            body.Offset(-_offset, 0);
            return body;
        }
    }
}
