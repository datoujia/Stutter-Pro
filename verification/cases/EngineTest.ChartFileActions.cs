using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_106()
        {
            // Change the on-disk donor after opening it so that each confirmation has a visible effect.
            string directory = Path.Combine(Path.GetTempPath(), "file-actions");
            Directory.CreateDirectory(directory);
            string source = Path.Combine(directory, "first.osu");
            string sibling = Path.Combine(directory, "sibling.osu");
            string first = "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
                "[TimingPoints]\r\n0,500,4,1,0,60,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n";
            string noteEdit = first.Replace("192,1000", "192,2000");
            string refreshed = noteEdit.Replace("0,500,4", "0,400,4");
            string other = first.Replace("192,1000", "192,3000").Replace("60,1,0", "60,1,8");
            // Equal timestamps can contain repeated records; count multiplicity and preserve ordering diagnostics.
            string one = "0,500,4,1,0,60,1,0", two = "0,400,4,1,0,60,1,0";
            var repeated = OsuChart.Parse(first.Replace(one, one + "\r\n" + two + "\r\n" + one), source);
            var reordered = OsuChart.Parse(first.Replace(one, two + "\r\n" + one + "\r\n" + one), source);
            string movedOrder = BeatmapChangeSummary.Describe(repeated, reordered, false);
            Check("refresh summary: duplicate timing rows reordered at the same offset",
                movedOrder.Contains("红线　新增 0　移除 0　修改 0") && movedOrder.Contains("同刻记录换序　1 处"), movedOrder);
            string removed = BeatmapChangeSummary.Describe(repeated, OsuChart.Parse(first, source), false);
            Check("refresh summary: duplicate timing rows removed independently", removed.Contains("红线　新增 0　移除 2　修改 0"), removed);
            File.WriteAllText(source, first);
            File.WriteAllText(sibling, other);
            using (var form = new MainForm())
            {
                form.Show();
                form.SwitchView(MainForm.EditorView.Beatmap);
                Check("file actions: opens the initial beatmap in the empty page", form.LoadBeatmapFile(source), source);
                var preview = (BeatmapPreview)Field(form, "_beatmapPreview", OaPrivate);
                var buttons = (Button[])Field(form, "_fileButtons", OaPrivate);
                var page = (BeatmapDoc)OaCall(form, "CurrentBeatmapDoc");
                string before = page.ChartText;
                form.SvTrackProject.Dirty = false;
                File.WriteAllText(source, refreshed);

                // Summarize the same snapshot the confirmation will commit.
                string reason;
                string noteDiff = null, timingDiff = null;
                form.TryRefreshBeatmapSection(true, out reason, delegate(string s) { noteDiff = s; return false; });
                form.TryRefreshBeatmapSection(false, out reason, delegate(string s) { timingDiff = s; return false; });
                Check("refresh summary: moved note and edited BPM counted separately before commit",
                    noteDiff.Contains("Note　新增 1　移除 1　修改 0") && timingDiff.Contains("红线　新增 0　移除 0　修改 1")
                    && page.ChartText == before, "");

                AssertFileActionDialog("刷新note", false, buttons[0].PerformClick);
                Check("file actions: cancelling Note refresh preserves the clean snapshot",
                    page.ChartText == before && !form.SvTrackProject.Dirty, "");
                AssertFileActionDialog("刷新note", true, buttons[0].PerformClick);
                Check("file actions: accepting Note refresh changes only HitObjects",
                    page.ChartText.Contains("192,2000") && page.ChartText.Contains("0,500,4") &&
                    preview.Chart.SourceText == page.ChartText && form.SvTrackProject.Dirty, "");
                string afterNotes = page.ChartText;
                form.SvTrackProject.Dirty = false;
                AssertFileActionDialog("刷新sv", false, buttons[1].PerformClick);
                Check("file actions: cancelling SV refresh preserves the current snapshot",
                    page.ChartText == afterNotes && !form.SvTrackProject.Dirty, "");
                AssertFileActionDialog("刷新sv", true, buttons[1].PerformClick);
                Check("file actions: accepting SV refresh reads TimingPoints and retains notes",
                    page.ChartText.Contains("192,2000") && page.ChartText.Contains("0,400,4") && form.SvTrackProject.Dirty, "");

                // Dispatch the same label events as a single or double mouse-click.
                var rows = (List<Label>)Field(form, "_fileLabels", OaPrivate);
                Label row = rows[0];
                MethodInfo single = typeof(Control).GetMethod("OnClick", OaPrivate);
                MethodInfo twice = typeof(Control).GetMethod("OnDoubleClick", OaPrivate);
                form.SvTrackProject.Dirty = false;
                single.Invoke(row, new object[] { EventArgs.Empty });
                Check("file actions: single click only selects the sibling",
                    page.ChartPath == source && sibling == (string)Field(form, "_fileSelectedPath", OaPrivate) &&
                    !form.SvTrackProject.Dirty, "");
                Action open = delegate { twice.Invoke(row, new object[] { EventArgs.Empty }); };
                AssertFileActionDialog("打开其他谱面", false, open);
                Check("file actions: cancelling the double-click keeps the same beatmap",
                    page.ChartPath == source && page.ChartText.Contains("192,2000") && !form.SvTrackProject.Dirty, "");
                AssertFileActionDialog("打开其他谱面", true, open);
                Check("file actions: confirmed double-click replaces only the current page",
                    ReferenceEquals(page, OaCall(form, "CurrentBeatmapDoc")) && page.ChartPath == sibling &&
                    page.ChartText.Contains("192,3000") && preview.Chart.SourceText == page.ChartText, "");
                string confirmedSnapshot = other.Replace("192,3000", "192,3100");
                File.WriteAllText(sibling, confirmedSnapshot);
                bool confirmed = form.TryRefreshBeatmapSection(true, out reason, delegate
                {
                    File.WriteAllText(sibling, other);
                    return true;
                });
                Check("refresh summary: later disk edits cannot alter the confirmed replacement",
                    confirmed && page.ChartText == confirmedSnapshot, reason);
                form.TryRefreshBeatmapSection(true, out reason);
                Check("barline: the first downbeat stays snappable but loses its measure highlight",
                    preview.BuildGridLines(0, 2100, 4).Exists(line => line.Time == 0 && line.Kind == 1) &&
                    !preview.BuildGridLines(0, 2100, 0).Exists(line => line.Time == 0) &&
                    preview.BuildGridLines(0, 2100, 0).Exists(line => line.Time == 2000) &&
                    new PreviewBeatTiming(preview.Chart).SnapMeasure(1) == 0, "");

                // The sibling menu acts on the clicked file, even if another row was selected previously.
                var fileRow = ((List<Label>)Field(form, "_fileLabels", OaPrivate))[0];
                var menuItem = fileRow.ContextMenuStrip.Items[0];
                Check("file actions: sibling menu offers open in a new tab", menuItem.Text == "在新标签页中打开", "");
                form.SvTrackProject.Dirty = false;
                int count = form.SvTrackProject.Beatmaps.Count;
                File.WriteAllText(source, "not an osu chart");
                menuItem.PerformClick();
                Check("file actions: invalid sibling keeps the active page, tab count and clean state",
                    form.CurrentBeatmapDoc() == page && form.SvTrackProject.Beatmaps.Count == count && !form.SvTrackProject.Dirty, "");
                File.WriteAllText(source, refreshed);
                menuItem.PerformClick();
                var opened = form.CurrentBeatmapDoc();
                Check("file actions: valid sibling opens as an independent active page with a fresh layer",
                    opened.Id != page.Id && opened.ChartText == refreshed && opened.ChartPath == source
                    && opened.SvLayers.Count == 1 && opened.SvLayers[0].Name == "图层1"
                    && form.SvTrackProject.Beatmaps.Count == count + 1 && page.ChartText == other
                    && preview.Chart.SourceText == refreshed && form.SvTrackProject.Dirty, "");
                string saved = Path.Combine(directory, "tabs.svproj");
                ProjectFile.Save(form.SvTrackProject, saved);
                var project = ProjectFile.Load(saved);
                Check("file actions: both tab ids and texts survive project reopen",
                    project.FindBeatmapById(opened.Id).ChartText == refreshed
                    && project.FindBeatmapById(page.Id).ChartText == other && project.BeatmapTabs.Count == 2
                    && project.Beatmaps.Count == 2 && project.BeatmapTabs[project.ActiveBeatmapTab].BeatmapId == opened.Id, "");

                TestOszRoundTrip(form, directory, source, first, other);
            }
        }

        static void TestOszRoundTrip(MainForm form, string directory, string source, string current, string sibling)
        {
            // Export replaces only the active difficulty in the archive. The disk donor,
            // other difficulty and nested resources keep their original bytes.
            string assets = Path.Combine(directory, "samples");
            Directory.CreateDirectory(assets);
            File.WriteAllBytes(Path.Combine(assets, "hit.wav"), new byte[] { 3, 1, 4 });
            // A valid, silent PCM track keeps the package test independent of an audio device.
            byte[] wav = new byte[44 + 800];
            using (var writer = new BinaryWriter(new MemoryStream(wav)))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(wav.Length-8);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(8000); writer.Write(16000);
                writer.Write((short)2); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(wav.Length-44);
            }
            string audio = Path.Combine(directory, "music.wav");
            File.WriteAllBytes(audio, wav);
            current = current.Replace("[General]", "[General]\r\nAudioFilename:music.wav");
            File.WriteAllText(Path.Combine(directory, "other-mode.osu"), sibling.Replace("Mode: 3", "Mode: 0"));
            string archive = Path.Combine(directory, "roundtrip.osz");
            string original = File.ReadAllText(source);
            OsuPackage.Export(archive, source, current, OsuPackage.Resources(directory), false);
            var missingAudio = OsuPackage.Resources(directory);
            missingAudio.Remove(audio);
            var prior = Convert.ToBase64String(File.ReadAllBytes(archive));
            bool rejected = false;
            try { OsuPackage.Export(archive, source, current, missingAudio, true); }
            catch (InvalidDataException) { rejected = true; }
            Check("osz: missing required audio leaves the previous export intact", rejected &&
                Convert.ToBase64String(File.ReadAllBytes(archive)) == prior, "");
            bool cancelled = OsuPackage.Import(archive, choices => null, path => false) == null;
            int before = form.SvTrackProject.Beatmaps.Count, count = 0;
            string opened = OsuPackage.Import(archive, delegate(List<string> choices)
            {
                count = choices.Count;
                return choices.Find(p => Path.GetFileName(p) == Path.GetFileName(source));
            }, p => (bool)OaCall(form, "OpenPackageDifficulty", p));
            string extracted = Path.GetDirectoryName(opened);
            Check("osz: cancel and select a mania difficulty without changing existing tabs", cancelled && count == 2 &&
                form.SvTrackProject.Beatmaps.Count == before + 1 && form.CurrentBeatmapDoc().ChartPath == opened, "");
            Check("osz: edited chart, other difficulties and nested sample survive a round trip",
                File.ReadAllText(opened) == current && File.ReadAllText(source) == original &&
                File.ReadAllText(Path.Combine(extracted, "sibling.osu")) == sibling &&
                File.Exists(Path.Combine(extracted, "other-mode.osu")) &&
                Convert.ToBase64String(File.ReadAllBytes(Path.Combine(extracted, "samples/hit.wav"))) == "AwEE" &&
                !File.Exists(Path.Combine(extracted, "tabs.svproj")), "");
            string saved = Path.Combine(directory, "package-project.svproj");
            ProjectFile.Save(form.SvTrackProject, saved);
            var restored = ProjectFile.Load(saved).FindBeatmapById(form.CurrentBeatmapDoc().Id);
            Check("osz: reopened project retains extracted resources independently of the input archive",
                restored.ChartPath == opened && File.Exists(restored.ChartPath) &&
                File.Exists(OsuChart.Load(restored.ChartPath).AudioPath), "");
            File.Delete(archive);
            Check("osz: cache remains available after removing the source package", File.Exists(opened), "");
        }

        static void AssertFileActionDialog(string title, bool accept, Action invoke)
        {
            // The native dialog runs its own message loop. Respond only inside this isolated test process.
            int process = Process.GetCurrentProcess().Id;
            bool matched = false;
            using (var timer = new Timer { Interval = 40 })
            {
                timer.Tick += delegate
                {
                    IntPtr dialog = T295FindOwnDialog(process);
                    if (dialog == IntPtr.Zero) return;
                    matched = T295WindowTitle(dialog) == title && GetDlgItem(dialog, 1) != IntPtr.Zero &&
                        GetDlgItem(dialog, T295IDCANCEL) != IntPtr.Zero;
                    timer.Stop();
                    PostMessage(dialog, T295WM_COMMAND, (IntPtr)(matched && accept ? 1 : T295IDCANCEL), IntPtr.Zero);
                };
                timer.Start();
                invoke();
            }
            Check("file actions: " + title + " displays OK/Cancel before " + (accept ? "accept" : "cancel"), matched, "");
        }
    }
}
