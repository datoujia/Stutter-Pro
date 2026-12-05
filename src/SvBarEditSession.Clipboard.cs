using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        internal readonly HashSet<string> PastedMappingIds = new HashSet<string>(StringComparer.Ordinal);

        internal bool PasteMappingItems(MappingClipboardData data, double position,
            out IList<string> pastedIds, out string error)
        {
            pastedIds = new List<string>().AsReadOnly();
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (data == null || !IsFinite(position) || position < 0)
            { error = L.T("粘贴数据或时间无效", "Invalid mapping clipboard data or paste time."); return false; }
            bool sameProject = data.ProjectToken == MappingClipboardCodec.ProjectToken(_project);
            double earliest = double.PositiveInfinity;
            foreach (SvLayerData layer in data.Layers)
            {
                foreach (SvBarData bar in layer.Bars) earliest = Math.Min(earliest, bar.StartMs);
                foreach (SvBatchMappingData batch in layer.Batches) earliest = Math.Min(earliest, batch.StartMs);
            }
            if (!IsFinite(earliest)) { error = L.T("没有可粘贴的映射条", "No mapping bars to paste."); return false; }
            double delta = position - earliest;
            Func<double, double> shiftTime = time => time == earliest ? position : time + delta;
            var layers = CloneLayers(_layers);
            var groups = SvMappingGroupData.CloneList(_mappingGroups);
            var newIds = new HashSet<string>(StringComparer.Ordinal);
            var selected = new List<string>();
            var sources = new Dictionary<string, string>(StringComparer.Ordinal);
            Func<string, string> sourceId = delegate(string source)
            {
                if (sameProject || string.IsNullOrEmpty(source)) return source;
                string replacement;
                if (!sources.TryGetValue(source, out replacement))
                {
                    replacement = "clipboard:" + data.ProjectToken + ":" + source;
                    if (_project.FindSheetById(replacement) != null) replacement += ":" + Guid.NewGuid().ToString("N");
                    sources.Add(source, replacement);
                }
                return replacement;
            };
            var groupIds = new Dictionary<string, string>(StringComparer.Ordinal) { { "", "" } };
            foreach (SvMappingGroupData group in data.Groups)
            {
                SvMappingGroupData found = sameProject ? groups.Find(g => g.Id == group.Id && g.SourceSheetId == group.SourceSheetId && g.Kind == group.Kind) : null;
                if (found == null)
                {
                    found = new SvMappingGroupData(Guid.NewGuid().ToString("N"), sourceId(group.SourceSheetId), group.Name) { Kind = group.Kind };
                    groups.Add(found); newIds.Add(found.Id);
                }
                if (groupIds.ContainsKey(group.Id)) { error = L.T("剪贴板映射组身份重复", "The clipboard contains duplicate mapping group IDs."); return false; }
                groupIds.Add(group.Id, found.Id);
            }
            foreach (SvLayerData copied in data.Layers)
            {
                SvLayerData destination = sameProject ? layers.Find(l => l.Id == copied.Id) : null;
                if (destination == null)
                {
                    destination = new SvLayerData(Guid.NewGuid().ToString("N"), copied.Name, layers.Count, copied.Visible, copied.DefaultRule);
                    layers.Add(destination);
                }
                foreach (SvBarData original in copied.Bars)
                {
                    SvBarData bar = CopyPastedBar(original, destination.Id, shiftTime, sourceId);
                    if (!groupIds.TryGetValue(bar.MappingGroupId ?? "", out bar.MappingGroupId))
                    { error = L.T("剪贴板缺少映射组", "A mapping group is missing from the clipboard."); return false; }
                    destination.Bars.Add(bar); newIds.Add(bar.Id); selected.Add(bar.Id);
                }
                foreach (SvBatchMappingData original in copied.Batches)
                {
                    var members = new List<SvBarData>();
                    foreach (SvBarData member in original.Members)
                    { SvBarData copy = CopyPastedBar(member, destination.Id, shiftTime, sourceId); members.Add(copy); newIds.Add(copy.Id); }
                    SvGradientSettings gradient = null;
                    if (original.IsCompound)
                    {
                        var keys = new List<SvGradientKey>();
                        foreach (SvGradientKey key in original.Gradient.Keys) keys.Add(new SvGradientKey(key.Index, sourceId(key.SourceSheetId)));
                        gradient = new SvGradientSettings(original.Gradient.Power, original.Gradient.Before, original.Gradient.After, keys);
                    }
                    string group;
                    if (!groupIds.TryGetValue(original.MappingGroupId ?? "", out group)) { error = L.T("剪贴板缺少映射组", "A mapping group is missing from the clipboard."); return false; }
                    var batch = new SvBatchMappingData(Guid.NewGuid().ToString("N"), original.Name, sourceId(original.SourceSheetId), group,
                        shiftTime(original.StartMs), shiftTime(original.EndMs),
                        original.Participates, members, original.Settings, gradient);
                    destination.Batches.Add(batch); newIds.Add(batch.Id); selected.Add(batch.Id);
                }
            }
            // Validate the entire proposed set before mutating even this edit session.
            var validation = SvDocumentValidation.Validate(layers);
            SvDocumentValidation.ValidateMappingGroups(layers, groups, validation);
            if (!validation.IsValid) { error = validation.ToString(); return false; }
            _layers.Clear(); _layers.AddRange(layers);
            _mappingGroups.Clear(); _mappingGroups.AddRange(groups);
            PastedMappingIds.UnionWith(newIds);
            _changed = true;
            pastedIds = selected.AsReadOnly();
            return true;
        }

        static SvBarData CopyPastedBar(SvBarData original, string layerId, Func<double, double> shiftTime, Func<string, string> sourceId)
        {
            SvBarData copy = original.Clone();
            copy.Id = Guid.NewGuid().ToString("N"); copy.LayerId = layerId;
            copy.SourceSheetId = sourceId(original.SourceSheetId);
            copy.StartMs = shiftTime(copy.StartMs); copy.EndMs = shiftTime(copy.EndMs);
            return copy;
        }
    }
}
