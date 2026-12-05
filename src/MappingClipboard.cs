using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    internal interface IMappingClipboard
    {
        bool TryWrite(string text, string payload, out string error);
        bool TryRead(out string payload, out string error);
    }

    sealed class SystemMappingClipboard : IMappingClipboard
    {
        internal static readonly IMappingClipboard Instance = new SystemMappingClipboard();
        public bool TryWrite(string text, string payload, out string error)
        {
            error = "";
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text);
                data.SetData(ClipFormats.Mapping, payload);
                Clipboard.SetDataObject(data, true);
                ClipFormats.RaiseChanged();
                return true;
            }
            catch (Exception ex) { error = L.T("无法复制映射条：", "Could not copy mappings: ") + ex.Message; return false; }
        }
        public bool TryRead(out string payload, out string error)
        {
            payload = error = "";
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                payload = data == null ? null : data.GetData(ClipFormats.Mapping, false) as string;
                if (string.IsNullOrEmpty(payload)) { error = L.T("剪贴板中没有映射条", "No mappings on the clipboard"); return false; }
                return true;
            }
            catch (Exception ex) { error = L.T("无法读取映射条：", "Could not read mappings: ") + ex.Message; return false; }
        }
    }

    internal sealed class MappingClipboardData
    {
        internal string ProjectToken;
        internal readonly List<SvLayerData> Layers = new List<SvLayerData>();
        internal readonly List<SvMappingGroupData> Groups = new List<SvMappingGroupData>();
    }

    internal static class MappingClipboardCodec
    {
        const int MaxBytes = 16 * 1024 * 1024;
        internal const int MaxItems = 20000;
        sealed class Identity { internal readonly string Value = Guid.NewGuid().ToString("N"); }
        static readonly ConditionalWeakTable<Doc, Identity> Identities = new ConditionalWeakTable<Doc, Identity>();
        internal static string ProjectToken(Doc project) { return Identities.GetValue(project, key => new Identity()).Value; }

        internal static bool TryEncode(Doc project, BeatmapDoc target, IEnumerable<string> selection,
            out string text, out string payload, out string error)
        {
            text = payload = error = "";
            try
            {
                if (project == null || target == null || target.SvUnsupported) throw new InvalidDataException(L.T("当前没有可复制的谱面", "No beatmap available to copy from"));
                var ids = new HashSet<string>(selection, StringComparer.Ordinal);
                if (ids.Count == 0 || ids.Count > MaxItems) throw new InvalidDataException(L.T("请先选中映射条（最多20000条）", "Select up to 20,000 mappings first"));
                var data = new MappingClipboardData { ProjectToken = ProjectToken(project) };
                var groups = new HashSet<string>(StringComparer.Ordinal);
                var plain = new StringBuilder(L.T("映射条", "Mapping"));
                foreach (SvLayerData layer in target.SvLayers)
                {
                    var selected = new SvLayerData(layer.Id, layer.Name, layer.Order, layer.Visible, layer.DefaultRule);
                    foreach (SvBarData bar in layer.Bars)
                        if (ids.Remove(bar.Id))
                        {
                            SvBarData copy = bar.Clone();
                            copy.RuleOverride = copy.RuleOverride ?? layer.DefaultRule;
                            selected.Bars.Add(copy); groups.Add(copy.MappingGroupId);
                            Describe(plain, layer.Name, copy.RemarkName, copy.StartMs, copy.EndMs);
                        }
                    foreach (SvBatchMappingData batch in layer.Batches)
                        if (ids.Remove(batch.Id))
                        {
                            SvBatchMappingData copy = batch.Clone();
                            foreach (SvBarData member in copy.Members) member.RuleOverride = member.RuleOverride ?? layer.DefaultRule;
                            selected.Batches.Add(copy); groups.Add(batch.MappingGroupId);
                            Describe(plain, layer.Name, batch.Name, batch.StartMs, batch.EndMs);
                        }
                    if (selected.MappingItemCount > 0) data.Layers.Add(selected);
                }
                if (ids.Count != 0) throw new InvalidDataException(L.T("选中的映射条已变化", "The selected mappings have changed"));
                foreach (SvMappingGroupData group in target.SvMappingGroups)
                    if (groups.Contains(group.Id)) data.Groups.Add(group.Clone());
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                {
                    writer.Write("StutterPro.MappingItems/1"); writer.Write(data.ProjectToken);
                    writer.Write(data.Groups.Count);
                    foreach (SvMappingGroupData group in data.Groups)
                    { writer.Write(group.Id); writer.Write(group.SourceSheetId); writer.Write(group.Name); writer.Write((int)group.Kind); }
                    writer.Write(data.Layers.Count);
                    foreach (SvLayerData layer in data.Layers)
                    {
                        writer.Write(layer.Id); writer.Write(layer.Name); writer.Write(layer.Order); writer.Write(layer.Visible); writer.Write((int)layer.DefaultRule);
                        writer.Write(layer.Bars.Count); foreach (SvBarData bar in layer.Bars) WriteBar(writer, bar);
                        writer.Write(layer.Batches.Count);
                        foreach (SvBatchMappingData batch in layer.Batches)
                        {
                            writer.Write(batch.Id); writer.Write(batch.Name); writer.Write(batch.SourceSheetId); writer.Write(batch.MappingGroupId);
                            writer.Write(batch.StartMs); writer.Write(batch.EndMs); writer.Write(batch.Participates);
                            WriteSettings(writer, batch.Settings);
                            writer.Write(batch.IsCompound);
                            if (batch.IsCompound)
                            {
                                writer.Write(batch.Gradient.Power); writer.Write((int)batch.Gradient.Before); writer.Write((int)batch.Gradient.After);
                                writer.Write(batch.Gradient.Keys.Count);
                                foreach (SvGradientKey key in batch.Gradient.Keys) { writer.Write(key.Index); writer.Write(key.SourceSheetId); }
                            }
                            writer.Write(batch.Members.Count); foreach (SvBarData bar in batch.Members) WriteBar(writer, bar);
                        }
                    }
                    writer.Flush();
                    if (stream.Length > MaxBytes) throw new InvalidDataException(L.T("复制数据超过16MB上限", "Copied data exceeds 16 MB"));
                    payload = Convert.ToBase64String(stream.ToArray());
                }
                text = plain.ToString(); return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        static void Describe(StringBuilder text, string layer, string name, double start, double end)
        { text.AppendLine().Append(layer).Append(" | ").Append(name).Append(" | ").Append(start.ToString("R", CultureInfo.InvariantCulture)).Append(" → ").Append(end.ToString("R", CultureInfo.InvariantCulture)).Append(" ms"); }

        internal static bool TryDecode(string payload, out MappingClipboardData data, out string error)
        {
            data = null; error = "";
            try
            {
                if (string.IsNullOrEmpty(payload) || payload.Length > (MaxBytes * 4 / 3 + 4)) throw new InvalidDataException(L.T("映射条剪贴板数据为空或超过16MB", "Mapping clipboard is empty or exceeds 16 MB"));
                using (var stream = new MemoryStream(Convert.FromBase64String(payload), false))
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    if (reader.ReadString() != "StutterPro.MappingItems/1") throw new InvalidDataException(L.T("不支持的映射条剪贴板版本", "Unsupported mapping clipboard version"));
                    var parsed = new MappingClipboardData { ProjectToken = reader.ReadString() };
                    int groupCount = Count(reader, MaxItems);
                    for (int i = 0; i < groupCount; i++)
                        parsed.Groups.Add(new SvMappingGroupData(reader.ReadString(), reader.ReadString(), reader.ReadString()) { Kind = (SvMappingGroupKind)reader.ReadInt32() });
                    int layerCount = Count(reader, MaxItems), total = 0;
                    for (int l = 0; l < layerCount; l++)
                    {
                        var layer = new SvLayerData(reader.ReadString(), reader.ReadString(), reader.ReadInt32(), reader.ReadBoolean(), (SvRuleKind)reader.ReadInt32());
                        int count = Count(reader, MaxItems); total += count;
                        for (int i = 0; i < count; i++) layer.Bars.Add(ReadBar(reader));
                        count = Count(reader, MaxItems); total += count;
                        if (total > MaxItems) throw new InvalidDataException(L.T("映射条数量超出上限", "Too many mappings"));
                        for (int i = 0; i < count; i++)
                        {
                            string id = reader.ReadString(), name = reader.ReadString(), source = reader.ReadString(), group = reader.ReadString();
                            double start = reader.ReadDouble(), end = reader.ReadDouble(); bool on = reader.ReadBoolean();
                            SvBatchSettings settings = ReadSettings(reader); SvGradientSettings gradient = null;
                            if (reader.ReadBoolean())
                            {
                                double power = reader.ReadDouble(); var before = (SvGradientEdgeMode)reader.ReadInt32(); var after = (SvGradientEdgeMode)reader.ReadInt32();
                                var keys = new List<SvGradientKey>(); int keyCount = Count(reader, MaxItems);
                                for (int k = 0; k < keyCount; k++) keys.Add(new SvGradientKey(reader.ReadInt32(), reader.ReadString()));
                                gradient = new SvGradientSettings(power, before, after, keys);
                            }
                            var members = new List<SvBarData>(); int n = Count(reader, SvBatchGenerator.MaxMemberCount);
                            for (int k = 0; k < n; k++) members.Add(ReadBar(reader));
                            layer.Batches.Add(new SvBatchMappingData(id, name, source, group, start, end, on, members, settings, gradient));
                        }
                        parsed.Layers.Add(layer);
                    }
                    if (total == 0 || stream.Position != stream.Length) throw new InvalidDataException(L.T("映射条剪贴板数据不完整", "Incomplete mapping clipboard data"));
                    var validation = new SvModelValidation(); var ids = new HashSet<string>(StringComparer.Ordinal);
                    foreach (SvLayerData layer in parsed.Layers)
                    {
                        validation.AddRange(layer.Validate());
                        foreach (SvBarData bar in layer.Bars) if (!ids.Add(bar.Id)) validation.Add(L.T("映射ID重复", "Duplicate mapping ID"));
                        foreach (SvBatchMappingData batch in layer.Batches) batch.RegisterIds(ids, validation);
                    }
                    if (!validation.IsValid) throw new InvalidDataException(validation.ToString());
                    data = parsed; return true;
                }
            }
            catch (Exception ex) { error = L.T("映射条剪贴板无效：", "Invalid mapping clipboard: ") + ex.Message; return false; }
        }

        static int Count(BinaryReader r, int max)
        { int n = r.ReadInt32(); if (n < 0 || n > max) throw new InvalidDataException(L.T("数量超出预算", "Count exceeds the limit")); return n; }
        static void WriteBar(BinaryWriter w, SvBarData b)
        {
            w.Write(b.Id); w.Write(b.LayerId); w.Write(b.SourceSheetId); w.Write(b.MappingGroupId ?? ""); w.Write(b.RemarkName ?? "");
            w.Write(b.Participates); w.Write(b.StartMs); w.Write(b.EndMs); w.Write(b.RuleOverride.HasValue ? (int)b.RuleOverride.Value : -1); w.Write(b.Detached);
            w.Write(b.Snapshot != null);
            if (b.Snapshot != null)
            {
                w.Write(b.Snapshot.BaseSpeed); w.Write(b.Snapshot.SegmentCount);
                foreach (SvSegmentData s in b.Snapshot.Segments) { w.Write(s.Ratio); w.Write(s.Sv); w.Write((int)s.Kind); w.Write(s.Order); }
            }
        }
        static SvBarData ReadBar(BinaryReader r)
        {
            var b = new SvBarData { Id = r.ReadString(), LayerId = r.ReadString(), SourceSheetId = r.ReadString(), MappingGroupId = r.ReadString(), RemarkName = r.ReadString(),
                Participates = r.ReadBoolean(), StartMs = r.ReadDouble(), EndMs = r.ReadDouble() };
            int rule = r.ReadInt32(); b.RuleOverride = rule == -1 ? (SvRuleKind?)null : (SvRuleKind)rule; b.Detached = r.ReadBoolean();
            if (r.ReadBoolean())
            {
                double speed = r.ReadDouble(); int n = Count(r, 200000); var segments = new List<SvSegmentData>();
                for (int i = 0; i < n; i++) segments.Add(new SvSegmentData(r.ReadDouble(), r.ReadDouble(), (RowKind)r.ReadInt32(), r.ReadInt32()));
                b.Snapshot = new SvDetachedSnapshot(speed, segments);
            }
            return b;
        }
        static void WriteSettings(BinaryWriter w, SvBatchSettings s)
        {
            w.Write(true);
            // Keep the published /1 field order and the fixed values for periodic recipes.
            w.Write(s.UseNotes); w.Write(s.UseBeatGrid); w.Write(s.IncludeLnEnds); w.Write(0); w.Write((int)s.Mode); w.Write((int)s.LengthUnit); w.Write(s.Length);
            w.Write(s.InactiveLength.HasValue); if (s.InactiveLength.HasValue) w.Write(s.InactiveLength.Value);
            w.Write(true); w.Write(s.BeatGridMask); w.Write(s.HeadPeriodPoints); w.Write(s.UseMillisecondPeriod); w.Write(s.HeadPeriodMs);
            w.Write(s.SnapToNote); w.Write(s.SnapToleranceMs); w.Write(s.TailCandidateOffset); w.Write(s.TailCorrection); w.Write(s.UseBookmarks);
            w.Write(s.NoteChordMask.HasValue); if (s.NoteChordMask.HasValue) w.Write(s.NoteChordMask.Value);
        }
        static SvBatchSettings ReadSettings(BinaryReader r)
        {
            if (!r.ReadBoolean()) throw new InvalidDataException(L.T("生成映射缺少配方", "Generated mapping is missing its recipe"));
            var s = new SvBatchSettings { UseNotes = r.ReadBoolean() };
            bool useBeatGrid = r.ReadBoolean();
            s.IncludeLnEnds = r.ReadBoolean();
            if (r.ReadInt32() != 0) throw new InvalidDataException(L.T("不支持的批量节拍细分格式", "Unsupported batch beat snap format"));
            s.Mode = (SvBatchRuleMode)r.ReadInt32(); s.LengthUnit = (SvBatchLengthUnit)r.ReadInt32(); s.Length = r.ReadDouble();
            s.InactiveLength = r.ReadBoolean() ? (double?)r.ReadDouble() : null;
            if (!r.ReadBoolean()) throw new InvalidDataException(L.T("不支持的批量配方格式", "Unsupported batch recipe format"));
            s.BeatGridMask = r.ReadInt32();
            if (s.UseBeatGrid != useBeatGrid) throw new InvalidDataException(L.T("批量节拍细分选择无效", "Invalid batch beat snap selection"));
            s.HeadPeriodPoints = r.ReadInt32(); s.UseMillisecondPeriod = r.ReadBoolean(); s.HeadPeriodMs = r.ReadDouble();
            s.SnapToNote = r.ReadBoolean(); s.SnapToleranceMs = r.ReadDouble(); s.TailCandidateOffset = r.ReadInt32(); s.TailCorrection = r.ReadDouble(); s.UseBookmarks = r.ReadBoolean();
            s.NoteChordMask = r.ReadBoolean() ? (int?)r.ReadInt32() : null; return s;
        }
    }
}
