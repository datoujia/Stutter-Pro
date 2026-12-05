using System;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        internal bool RelinkDetachedToPattern(string barId, string sourceSheetId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBarData bar = FindBarUnique(barId, out layer, out error);
            if (bar == null) return false;
            if (!bar.Detached)
            {
                error = L.T("长条已关联图案", "The SV bar is already linked to a pattern.");
                return false;
            }
            if (!CheckSelectedSource(sourceSheetId, out error)) return false;

            SvBarData linked = MaterializeForEdit(bar, layer);
            linked.SourceSheetId = sourceSheetId;
            linked.Detached = false;
            linked.Snapshot = null;
            // 已脱离子组只接受快照条。重联后归入新图案的根组。
            linked.MappingGroupId = "";
            if (!ReplaceBar(linked, out error)) return false;
            _selectedSourceBars.Add(barId);
            _changed = true;
            return true;
        }
    }
}
