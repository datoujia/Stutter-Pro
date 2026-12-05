using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        internal IMappingClipboard MappingClipboard = SystemMappingClipboard.Instance;
        HashSet<string> _mappingPasteIds;

        internal bool TryCopySelectedMappings(out string error)
        {
            error = "";
            if (_view != EditorView.Beatmap || HasMappingEditor || _patternPainter == null || _patternPainter.HasPendingMappingGesture)
            { error = L.T("请先完成当前编辑", "Finish the current edit first."); return false; }
            string text, payload;
            return MappingClipboardCodec.TryEncode(Current, CurrentBeatmapDoc(), SelectedMappingIds,
                out text, out payload, out error) && MappingClipboard.TryWrite(text, payload, out error);
        }

        internal bool TryPasteMappings(out string error)
        {
            error = "";
            BeatmapDoc target = CurrentBeatmapDoc();
            if (_view != EditorView.Beatmap || HasMappingEditor || target == null || _beatmapPreview == null
                || !_beatmapPreview.HasBeatmap || _patternPainter == null || _patternPainter.HasPendingMappingGesture)
            { error = L.T("请先完成当前编辑，并打开可编辑谱面", "Finish the current edit and open an editable beatmap."); return false; }
            Doc project = Current;
            string payload; MappingClipboardData data;
            if (!MappingClipboard.TryRead(out payload, out error) || !MappingClipboardCodec.TryDecode(payload, out data, out error)) return false;
            var session = new SvBarEditSession(project, target.Id, CreateSvTrackEditProvider());
            IList<string> pasted;
            if (!session.PasteMappingItems(data, _beatmapPreview.JudgeTimeExact, out pasted, out error)) return false;
            try
            {
                _mappingPasteIds = session.PastedMappingIds;
                if (!session.TryCommit(out error)) return false;
            }
            finally { _mappingPasteIds = null; }
            SetSelectedMappings(pasted);
            return true;
        }

        internal bool HandleMappingClipboardKey(Keys keyData)
        {
            bool copy = keyData == (Keys.Control | Keys.C), paste = keyData == (Keys.Control | Keys.V);
            if ((!copy && !paste) || _view != EditorView.Beatmap || HasMappingEditor || _beatmapPreview == null) return false;
            Control focused = FocusedEditorControl;
            var container = focused as ContainerControl;
            while (container != null && container.ActiveControl != null)
            { focused = container.ActiveControl; container = focused as ContainerControl; }
            for (Control c = focused; c != null; c = c.Parent)
                if (c is TextBoxBase || c is ComboBox || c is DataGridView) return false;
            if ((_grid != null && (_grid.IsInlineEditing || _grid.IsCurrentCellInEditMode)) || AnyTopMenuOpen()) return false;
            bool manager = _mappingManager != null && _mappingManager.ContainsFocus;
            if (!manager && (!_beatmapPreview.ContainsFocus || _beatmapPreview.NoteClipboardActive ||
                MappingTool == SvMappingTool.Reverse || MappingTool == SvMappingTool.Filter)) return false;
            if (copy && SelectedMappingIds.Count == 0) return false;
            string error;
            bool ok = copy ? TryCopySelectedMappings(out error) : TryPasteMappings(out error);
            SetPatternEditStatus(ok ? (copy ? L.T("已复制映射条", "Mapping copied") : L.T("已粘贴映射条", "Mapping pasted")) : error, !ok);
            return true;
        }
    }

    internal sealed partial class MainFormPatternPainter
    {
        internal bool HasPendingMappingGesture { get { return BrushActive || _draggingBar || _creatingBar || _dragSession != null; } }
    }
}
