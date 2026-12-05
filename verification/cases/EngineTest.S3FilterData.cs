using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const string S3FilterChartHeader = "osu file format v14\n\n[General]\nMode:3\n\n[Difficulty]\nCircleSize:4\n\n[TimingPoints]\n";
        const string S3FilterNotes = "\n[HitObjects]\n64,192,0,1,8,0:0:0:0:\n192,192,100,128,4,140:0:0:0:0:\n64,192,200,1,0,0:0:0:0:\n";
        const string S3FilterCompensatedChart = S3FilterChartHeader + "0,600,4,1,0,80,1,8\n"
            + "0,-14.285714285714286,4,1,0,80,0,8\n20,300,4,1,0,80,1,8\n20,-25,4,1,0,80,0,8\n"
            + S3FilterNotes;

        static void RunSection_94()
        {
            string source = S3FilterChartHeader + "0,600,4,1,0,70,1,8\n10.125,-50,4,2,3,55,0,9\n"
                + "20,-33.33333333333333,4,2,3,55,0,9\n25.25,450,5,1,5,62,1,8\n25.25,-40,5,3,5,61,0,8\n"
                + "30.125,300,3,1,7,65,1,8\n40.125,-25,3,3,4,40,0,8\n70.1234,-50,3,3,4,40,0,8\n" + S3FilterNotes;
            OsuChart chart = OsuChart.Parse(source, "");
            var project = new Doc();
            var target = new BeatmapDoc("filter data") { ChartText = source };
            project.Beatmaps.Add(target);
            string error;
            var runtime = new SvFinalCompositeRuntime();
            CompositeResult initial;
            Check("S3 filter legacy result remains unfiltered", runtime.TryGet(project, target, chart, out initial, out error)
                && initial != null && !initial.IsFiltered, error);
            target.SvFilters = new List<SvFilterData> { new SvFilterData("identity", 15.125, 35.125, SvFilterSettings.Default) };
            CompositeResult identity;
            Check("S3 identity filter adds no synthetic head/tail/reset green", runtime.TryGet(project, target, chart, out identity, out error)
                && identity != null && identity.IsFiltered && S3FilterAt(identity, 15.125) == null
                && S3FilterAt(identity, 35.125) == null && S3FilterAt(identity, 30.125) != null
                && !S3FilterAt(identity, 30.125).IsLine, error);

            var settings = new SvFilterSettings(1.5, 1, null, 37, false, true);
            var first = new SvFilterData("sample-filter", 15.125125, 40.125, settings);
            target.SvFilters = new List<SvFilterData> { first };
            CompositeResult result;
            bool applied = runtime.TryGet(project, target, chart, out result, out error);
            Check("S3 replacement list invalidates final runtime and owns its preview red state", applied
                && ReferenceEquals(result, result.WithPreviewRedResets(chart)) && runtime.CompositionBuildCount == 3, error);
            if (!applied) return;
            Check("S3 filter head inherits SV and sample index, changes only Kiai effect bit", S3FilterLine(result, 15.125125, 3, 4, 1, 3, 37, 8), "");
            Check("S3 exact same-time source green wins over reset before filtering", S3FilterLine(result, 25.25, 3.75, 5, 1, 5, 37, 8), "");
            Check("S3 filter creates an exact override of a red reset", S3FilterLine(result, 30.125, 1.5, 3, 1, 7, 37, 8), "");
            Check("S3 tail excludes existing exact green", S3FilterLine(result, 40.125, 4, 3, 3, 4, 40, 8), "");

            var next = new SvFilterData("adjacent", 40.125, 50.125, new SvFilterSettings(0.5, null, 9, null, true, false));
            target.SvFilters = new List<SvFilterData> { next, first };
            Check("S3 touching filters compose in time order with one boundary event", runtime.TryGet(project, target, chart, out result, out error)
                && S3FilterLine(result, 40.125, 2, 3, 3, 9, 40, 9), error);
            Check("S3 missing exact tail restores original SV and all metadata", S3FilterLine(result, 50.125, 4, 3, 3, 4, 40, 8), "");
            var options = new SvGreenLineExportOptions(SvGreenLineQuantization.ThreeDecimalHalfUp,
                SvGreenLineConflictPolicy.LastWinsWarn, true, SvGreenLineAnchorPolicy.ExactAnchor);
            SvGreenLineExportResult copy, written;
            Check("S3 copy builds from effective filtered result", SvGreenLineExport.TryBuild(result, chart, options, out copy, out error), error);
            string exported;
            bool exportOk = OsuBeatmapExport.TryBuild(chart, result, null, out exported, out written, out error);
            Check("S3 copy and file export share the same green lines", exportOk && copy != null && copy.Text == written.Text, error);
            Check("S3 only protected timing boundaries override ordinary export quantization", exportOk
                && written.Text.Contains("15.125125,") && written.Text.Contains("70.123,-50,") && !written.Text.Contains("70.1234,"), "");
            Check("S3 exported source preserves the red fields and unchanged note payloads", exportOk
                && exported.Contains("30.125,300,3,1,7,65,1,8\n30.125,") && exported.Contains(S3FilterNotes), "");

            string dir = Path.Combine(Path.GetTempPath(), "s3filter-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string savePath = Path.Combine(dir, "filters.svproj");
                ProjectFile.Save(project, savePath);
                string saved = File.ReadAllText(savePath);
                var loaded = ProjectFile.Load(savePath).Beatmaps[0];
                Check("S3 filter-only version, exact ranges and nullable settings survive project round trip", saved.Contains("bmpsv=6")
                    && loaded.Id == target.Id && loaded.SvFilters.Count == 2 && loaded.SvFilters[0].Id == first.Id
                    && loaded.SvFilters[0].StartMs == 15.125125 && loaded.SvFilters[0].Settings.Volume == 37
                    && loaded.SvFilters[0].Settings.SampleIndex == null && loaded.SvFilters[0].Settings.Kiai == false
                    && loaded.SvFilters[1].Settings.Kiai == true && !loaded.SvFilters[1].Settings.IncludeLnTail, "");
                var tab = loaded.CloneForTabCopy("copy");
                tab.SvFilters.Clear();
                Check("S3 duplicated beatmap has an independent filter list", tab.Id != loaded.Id && loaded.SvFilters.Count == 2, "");
                File.WriteAllText(savePath, saved.Replace("bmpsvfilter=", "bmpsvfilter=!"));
                Doc malformed = ProjectFile.Load(savePath);
                ProjectFile.Save(malformed, savePath);
                Check("S3 invalid filter rows become read-only and are preserved", malformed.Beatmaps[0].SvUnsupported
                    && File.ReadAllText(savePath).Contains("bmpsvfilter=!"), "");
                S3FilterHostAndPrecision(dir);
            }
            finally { Directory.Delete(dir, true); }
        }

        static void S3FilterHostAndPrecision(string dir)
        {
            string path = Path.Combine(dir, "compensation.osu");
            File.WriteAllText(path, S3FilterCompensatedChart);
            using (var form = new MainForm())
            {
                const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var docs = (List<Doc>)typeof(MainForm).GetField("_docs", members).GetValue(form);
                try
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-20000, -20000);
                    form.Show();
                    Application.DoEvents();
                    form.SwitchView(MainForm.EditorView.Beatmap);
                    typeof(MainForm).GetMethod("LoadBeatmapFile", members).Invoke(form, new object[] { path });
                    var target = (BeatmapDoc)typeof(MainForm).GetMethod("CurrentBeatmapDoc", members).Invoke(form, null);
                    var preview = (BeatmapPreview)typeof(MainForm).GetField("_beatmapPreview", members).GetValue(form);
                    var bar = new SvFilterData("compensation", 0, 20, new SvFilterSettings(2, null, null, null, null, true));
                    var filters = new List<SvFilterData> { bar };
                    string error;
                    bool committed = form.TryCommitSvFilters(target, filters, out error);
                    Check("S3 production filter commit updates preview", committed && preview.LastSvFinalResult != null
                        && preview.LastSvFinalResult.IsFiltered, error);
                    if (!committed) return;
                    var timeline = preview.LastSvFinalResult;
                    var map = PreviewDistanceMap.Build(preview.Chart, timeline, 100);
                    Check("S3 compensation across BPM writes a same-time red override", S3FilterLine(timeline, 20, 10, 4, 1, 0, 80, 8), "");
                    Check("S3 preview uses BPM-weighted compensated distance", map != null && Math.Abs(map.At(0).DeltaAt(100) - 920) < 1e-8, "");
                    string exported;
                    SvGreenLineExportResult written;
                    bool exportOk = OsuBeatmapExport.TryBuild(preview.Chart, timeline, null, out exported, out written, out error);
                    OsuChart reloaded = exportOk ? OsuChart.Parse(exported, path) : null;
                    CompositeResult roundTrip;
                    bool roundTripOk = SvCompositeAdapter.TryCompose(new Doc(), new BeatmapDoc("reopened"), reloaded, out roundTrip, out error);
                    var exportedMap = roundTripOk ? PreviewDistanceMap.Build(reloaded, roundTrip.WithPreviewRedResets(reloaded), 100) : null;
                    Check("S3 written precision keeps BPM-weighted distance and red/green state", exportedMap != null
                        && Math.Abs(exportedMap.At(0).DeltaAt(100) - 920) < 0.01, error);

                    var overlap = new SvFilterData("overlap", 10, 50, SvFilterSettings.Default);
                    Check("S3 overlap rejection keeps the composed result", !form.TryCommitSvFilters(target,
                        new List<SvFilterData> { bar, overlap }, out error) && ReferenceEquals(timeline, preview.LastSvFinalResult), error);
                    var badWrite = target.Clone(target.Name);
                    badWrite.SvFilters.Clear();
                    Check("S3 post-dirty failure restores the filter transaction", !form.TryCommitBeatmapEdit(badWrite, null,
                        delegate { throw new InvalidOperationException("injected"); }, out error)
                        && target.SvFilters.Count == 1 && ReferenceEquals(timeline, preview.LastSvFinalResult), error);

                    string earlierNote = S3FilterCompensatedChart.Replace("192,192,100,128", "192,192,20,128");
                    Check("S3 Note edits recompute the filtered timeline", form.TryCommitBeatmapNotes(preview.Chart, earlierNote, out error)
                        && S3FilterLine(preview.LastSvFinalResult, 20, 4, 4, 1, 0, 80, 8), error);
                    Check("S3 Note undo restores filtered distance", form.TryUndoBeatmapEdit()
                        && S3FilterLine(preview.LastSvFinalResult, 20, 10, 4, 1, 0, 80, 8), "");
                    Check("S3 filter undo clears the single filter commit", form.TryUndoBeatmapEdit() && target.SvFilters.Count == 0
                        && preview.LastSvFinalResult != null && !preview.LastSvFinalResult.IsFiltered, "");
                }
                finally { foreach (Doc doc in docs) doc.Dirty = false; }
            }
        }

        static CompositeEvent S3FilterAt(CompositeResult result, double time)
        {
            if (result == null) return null;
            foreach (CompositeEvent point in result.EffectiveEvents)
                if (point.TimeMs == time) return point;
            return null;
        }

        static bool S3FilterLine(CompositeResult result, double time, double sv, int meter, int set,
            int index, int volume, int effects)
        {
            CompositeEvent point = S3FilterAt(result, time);
            if (point == null || !point.IsLine || !point.FilterMetadata.HasValue || Math.Abs(point.Sv - sv) > 1e-10) return false;
            SvFilterMetadata fields = point.FilterMetadata.Value;
            return fields.Meter == meter && fields.SampleSet == set && fields.SampleIndex == index
                && fields.Volume == volume && fields.Effects == effects;
        }
    }
}
