using System.Collections.Generic;

namespace StutterPro
{
    internal sealed partial class MainForm
    {
        internal bool TryCommitSvFilters(BeatmapDoc target, List<SvFilterData> filters, out string error)
        {
            error = "";
            if (target == null || !ReferenceEquals(target, CurrentBeatmapDoc()) || target.SvUnsupported)
            { error = L.T("当前谱面不可编辑", "This beatmap cannot be edited."); return false; }

            List<SvFilterData> ordered;
            if (!SvFilterData.TryOrder(filters, out ordered, out error)) return false;
            BeatmapDoc candidate = target.Clone(target.Name);
            candidate.SvFilters = ordered;
            return TryCommitBeatmapEdit(candidate, out error);
        }
    }
}
