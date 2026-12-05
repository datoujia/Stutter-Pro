using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_98()
        {
            Check("UI widths regression completed", UiLayoutTrackRegression.Run()==0, "production event entry probes; not physical input");
            TestPerTabTool();
            TestBeatVisualPolish();
            TestToolShortcutSettings();
            TestToolShortcutRouting();
            TestToolShortcutUi();
        }
    static class UiLayoutTrackRegression
    {
        static int checks;
        const BindingFlags BF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        class Preview : BeatmapPreview
        {
            public override bool Focused { get { return true; } }
            internal void Down(Point p, int clicks) { OnMouseDown(new MouseEventArgs(MouseButtons.Left, clicks, p.X, p.Y, 0)); }
            internal void MovePointer(Point p) { OnMouseMove(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
            internal void Up(Point p) { OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
            internal void Key(Keys key) { OnKeyDown(new KeyEventArgs(key)); }
        }
        static void Check(bool value, string name) { EngineTest.Check("UI widths " + name, value, ""); if (!value) throw new Exception(name); checks++; }
        static object Field(object o,string name) { return o.GetType().GetField(name,BF).GetValue(o); }
        static object Get(object o,string name) { return typeof(BeatmapPreview).GetField(name,BF).GetValue(o); }
        static void Set(object o,string name,object value) { typeof(BeatmapPreview).GetField(name,BF).SetValue(o,value); }
        static object Call(object o,string name,params object[] args) { return typeof(BeatmapPreview).GetMethod(name,BF).Invoke(o,args); }
        static object Boundary(Preview p,string type,int track)
        {
            foreach(object b in (IEnumerable)Call(p,"LayoutBoundaries")) if((string)Field(b,"Type")==type&&(int)Field(b,"Track")==track)return b;
            throw new Exception("Boundary not found " + type + "/" + track);
        }
        static Point PointAt(object b) { Rectangle r=(Rectangle)Field(b,"Clip"); return new Point((int)Field(b,"X"),r.Top+r.Height/2); }
        static string Chart = "osu file format v14\r\n[General]\r\nMode:3\r\n[Difficulty]\r\nCircleSize:4\r\n[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n";

        [STAThread]
        internal static int Run()
        {
            try
            {
                Environment.SetEnvironmentVariable("SP_GPU_PREVIEW_PROBE","0");
                using (var p=new Preview())
                {
                    p.Size=new Size(2000,720); p.LoadBeatmapText(Chart); p.SetLayoutDocumentKey("probe-doc");
                    p.SetPatternTracksForHost(new[]{"base","u1","u2","u3"},new[]{"osu","one","two","three"},new[]{true,true,true,true},new[]{"","","",""});
                    p.ResetLayoutWidths();
                    var baseline=p.BuildPatternGeometrySnapshot();
                    Check(baseline.Tracks.Length==4&&baseline.PatternContentWidth==baseline.W*4,"default old equal-width relation");
                    Set(p,"_gpuLayoutActive",true);p.RecalcLayout();var gpu=p.BuildPatternGeometrySnapshot();
                    Set(p,"_gpuLayoutActive",false);p.RecalcLayout();var gdi=p.BuildPatternGeometrySnapshot();
                    Check(gpu.NoteRect==gdi.NoteRect&&gpu.FinalRect==gdi.FinalRect&&gpu.Tracks[3].Rect==gdi.Tracks[3].Rect&&gpu.JudgeY==gdi.JudgeY,"GPU/GDI shared exact geometry");
                    p.LayoutAdjustmentActive=true;
                    object target=Boundary(p,"user",2);Point down=PointAt(target);Point drag=new Point(down.X+45,down.Y);
                    double span=p.PreviewSpanMs; int judge=p.JudgeY;double time=p.JudgeTimeExact;
                    p.Down(down,1);p.MovePointer(drag);
                    var pending=p.BuildPatternGeometrySnapshot();
                    Check(pending.Tracks[2].Rect.Width>baseline.Tracks[2].Rect.Width&&pending.Tracks[1].Rect.Width==baseline.Tracks[1].Rect.Width,"single track live width only");
                    p.Key(Keys.Escape);var cancel=p.BuildPatternGeometrySnapshot();
                    Check(cancel.Tracks[2].Rect==baseline.Tracks[2].Rect&&!UiActivity.Busy,"Esc rolls back and clears busy");
                    target=Boundary(p,"user",2);down=PointAt(target);drag=new Point(down.X+45,down.Y);
                    p.Down(down,1);p.MovePointer(drag);p.Up(drag);var changed=p.BuildPatternGeometrySnapshot();
                    Check(changed.Tracks[2].Rect.Width==baseline.Tracks[2].Rect.Width+45,"mouse up commits exact requested width");
                    Check(changed.Tracks[3].Rect.Left==changed.Tracks[2].Rect.Right&&changed.PatternContentWidth==baseline.PatternContentWidth+45,"nonuniform prefix and total content");
                    Set(p,"_gpuLayoutActive",true);p.RecalcLayout();gpu=p.BuildPatternGeometrySnapshot();
                    Set(p,"_gpuLayoutActive",false);p.RecalcLayout();gdi=p.BuildPatternGeometrySnapshot();
                    Check(gpu.Tracks[2].HeaderIncreaseRect==gdi.Tracks[2].HeaderIncreaseRect&&gpu.Tracks[2].HeaderLogRect==gdi.Tracks[2].HeaderLogRect
                        &&gpu.BarHandleHitRadius==gdi.BarHandleHitRadius&&gpu.HScrollBarRect==gdi.HScrollBarRect,"GPU/GDI nonuniform header scroll and handle targets identical");
                    Check(changed.TrackAtContent(new Point(changed.Tracks[2].Rect.Right-1,down.Y)).TrackId=="u2"&&changed.TrackAtContent(new Point(changed.Tracks[2].Rect.Right,down.Y)).TrackId=="u3","binary half-open boundary hit");
                    Check(p.PreviewSpanMs==span&&p.JudgeY==judge&&p.JudgeTimeExact==time,"resize leaves span judge time and judge height unchanged");
                    Check(File.Exists(PreviewWidthSettings.FilePath)&&PreviewWidthSettings.Load().Values.Count==1,"single width saves and reloads software file");
                    p.SetPatternTracksForHost(new[]{"base","u3","u1","u2"},new[]{"osu","three","one","renamed"},new[]{true,true,true,true},new[]{"","","",""});
                    var reordered=p.BuildPatternGeometrySnapshot();
                    Check(reordered.Tracks[3].Rect.Width==changed.Tracks[2].Rect.Width&&reordered.Tracks[1].Rect.Width==baseline.W,"width follows stable ID across rename reorder");
                    p.SetLayoutDocumentKey("another-doc");Check(p.BuildPatternGeometrySnapshot().Tracks[3].Rect.Width==baseline.W,"same layer ID in different document independent");
                    p.SetLayoutDocumentKey("probe-doc");Check(p.BuildPatternGeometrySnapshot().Tracks[3].Rect.Width==changed.Tracks[2].Rect.Width,"document switch restores width override");
                    var currentSettings=(PreviewWidthSettings)Get(p,"_widthSettings");currentSettings.Set("type:user",1.5);Call(p,"RefreshLayoutWidths");
                    Check(p.BuildPatternGeometrySnapshot().Tracks[3].Rect.Width==changed.Tracks[2].Rect.Width&&p.BuildPatternGeometrySnapshot().Tracks[1].Rect.Width>baseline.W,"individual width wins over changed type default");
                    currentSettings.Values.Remove("type:user");Call(p,"RefreshLayoutWidths");
                    foreach(string type in new[]{"overview","bpm","output","note","gapOverview","gapFinal","gapNote","osu"})
                    {
                        int track=type=="osu"?0:-1;target=Boundary(p,type,track);int old=(int)Field(target,"Width");
                        down=PointAt(target);drag=new Point(down.X+12,down.Y);
                        p.Down(down,1);p.MovePointer(drag);p.Up(drag);
                        Check((int)Field(Boundary(p,type,track),"Width")>old,"independent boundary " + type);
                    }
                    target=Boundary(p,"user",3);down=PointAt(target);p.Down(down,2);
                    Check(p.BuildPatternGeometrySnapshot().Tracks[3].Rect.Width==baseline.W,"double click resets only current track");
                    target=Boundary(p,"user",1);down=PointAt(target);p.Down(down,1);p.MovePointer(new Point(down.X+25,down.Y));
                    p.CancelLayoutAdjustmentGesture();Check(p.BuildPatternGeometrySnapshot().Tracks[1].Rect.Width==baseline.W,"external layout change cancels pending width");
                    p.Key(Keys.Tab);p.Key(Keys.Right);p.Key(Keys.Escape);Check(!UiActivity.Busy,"keyboard nudge then cancel");
                    Set(p,"_layoutSelectedKey","type:note");int noteBefore=p.StageRect.Width;
                    p.Key(Keys.Right);p.Key(Keys.Enter);int noteCommit=p.StageRect.Width;
                    Check(noteCommit>noteBefore,"keyboard Enter commits the selected boundary");
                    byte[] savedBefore=File.ReadAllBytes(PreviewWidthSettings.FilePath);
                    p.Key(Keys.Left);p.Key(Keys.Escape);
                    Check(p.StageRect.Width==noteCommit&&Convert.ToBase64String(File.ReadAllBytes(PreviewWidthSettings.FilePath))==Convert.ToBase64String(savedBefore),"keyboard Escape restores value with zero file writes");
                    target=Boundary(p,"user",1);down=PointAt(target);p.Down(down,1);p.MovePointer(new Point(down.X+22,down.Y));
                    p.Capture=false;
                    Check(p.BuildPatternGeometrySnapshot().Tracks[1].Rect.Width==baseline.W&&!UiActivity.Busy,"capture loss rolls back pending width");
                    target=Boundary(p,"user",1);down=PointAt(target);p.Down(down,1);p.MovePointer(new Point(down.X+22,down.Y));
                    p.Size=new Size(2000,730);
                    Check(((PreviewWidthSettings)Get(p,"_widthSettings")).Get(PreviewWidthSettings.TrackKey("probe-doc","user:u3"))==1&&!UiActivity.Busy,"window resize cancels pending width before new layout");
                    p.Size=new Size(2000,720);
                    target=Boundary(p,"bpm",-1);down=PointAt(target);p.Down(down,1);p.MovePointer(new Point(down.X-10000,down.Y));p.Up(new Point(down.X-10000,down.Y));
                    Check(p.RedColumnRect.Width>=p.PreviewLayoutPixel(48),"width drag clamps to usable header minimum");
                    target=Boundary(p,"bpm",-1);down=PointAt(target);p.Down(down,1);p.MovePointer(new Point(down.X+10000,down.Y));p.Up(new Point(down.X+10000,down.Y));
                    Check(p.RedColumnRect.Width<=p.PreviewLayoutPixel(320),"width drag clamps to bounded maximum");
                    p.ResetLayoutWidths();Check(PreviewWidthSettings.Load().Values.Count==0,"whole reset clears overrides and type defaults");
                    p.LoadBeatmapText(Chart.Replace("CircleSize:4","CircleSize:7"));
                    target=Boundary(p,"note",-1);down=PointAt(target);p.Down(down,1);p.MovePointer(new Point(down.X+31,down.Y));p.Up(new Point(down.X+31,down.Y));
                    for(int lane=0;lane<7;lane++)
                    {
                        int x=p.StageRect.Left+(int)Math.Floor(p.StageRect.Width*(lane+.5)/7.0);
                        Check((int)Call(p,"NoteLaneAt",x)==lane,"equal 7K lane hit after whole Note width resize "+lane);
                    }
                    p.ResetLayoutWidths();
                    p.Size=new Size(40,40);long gridCalls=p.BuildGridLinesCallsForTest;
                    Call(p,"PublishGpuPatternSnapData");
                    Check(p.LastGridSnapshotForTest.EmptyReason==PreviewEmptyReason.StageTooSmall
                        &&p.LastGridSnapshotForTest.FromMs==p.LastGridSnapshotForTest.ToMs&&p.BuildGridLinesCallsForTest==gridCalls,
                        "GPU tiny viewport publishes current empty snap data without building grid");
                    p.Size=new Size(2000,720);
                    p.LayoutAdjustmentActive=false;
                    var settings=PreviewWidthSettings.Load();settings.Set("type:bpm",1.5);settings.Save();
                    File.AppendAllText(PreviewWidthSettings.FilePath,"\ninvalid=NaN\ninvalid=999\n");
                    Check(PreviewWidthSettings.Load().Get("type:bpm")==1.5,"corrupt individual records preserve legal entries");
                    using(var q=new Preview()) { q.Size=new Size(2000,720);q.LoadBeatmapText(Chart);q.RecalcLayout();Check(q.RedColumnRect.Width>q.GreenColumnRect.Width,"restart applies independent type width");q.ResetLayoutWidths(); }
                }
                byte[] originalFile=File.ReadAllBytes(PreviewWidthSettings.FilePath);
                var failedSave=PreviewWidthSettings.Load();failedSave.Set("type:output",1.75);
                bool saved;
                using(var locked=new FileStream(PreviewWidthSettings.FilePath,FileMode.Open,FileAccess.Read,FileShare.None)) saved=failedSave.Save();
                Check(!saved&&failedSave.LastError.Length>0,"locked settings reports atomic save failure");
                Check(Convert.ToBase64String(File.ReadAllBytes(PreviewWidthSettings.FilePath))==Convert.ToBase64String(originalFile),"failed settings replacement keeps original bytes");
                Check(Directory.GetFiles(Path.GetDirectoryName(PreviewWidthSettings.FilePath),"preview-widths.ini.*.tmp").Length==0,"failed settings save removes only its temporary file");
                File.WriteAllText(PreviewWidthSettings.FilePath,"StutterProPreviewWidths=A9\nunknown=2\n");
                Check(PreviewWidthSettings.Load().Values.Count==0,"unknown settings version safely defaults");
                File.WriteAllBytes(PreviewWidthSettings.FilePath,originalFile);
                CheckWorkspaceHostBudgets();
                Console.WriteLine("PASS total="+checks);return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        static void CheckWorkspaceHostBudgets()
        {
            WorkspaceDock oldMode = GlobalSettings.Workspace.Mode;
            using (var form = new MainForm())
            {
                try
                {
                    form.MinimumSize = Size.Empty;
                    form.ClientSize = new Size(Ui.S(1700), Ui.S(950));
                    form.SwitchView(MainForm.EditorView.Beatmap);
                    string sample = Path.GetFullPath(SampleChartPath);
                    form.LoadBeatmapFile(sample);
                    foreach (WorkspaceDock mode in new[] { WorkspaceDock.Sides, WorkspaceDock.Bottom, WorkspaceDock.Hybrid })
                    {
                        GlobalSettings.Workspace.Mode = mode;
                        typeof(MainForm).GetMethod("LayoutWorkspace", BF).Invoke(form, null);
                        form.UpdateSvTrackWidth();
                        var preview = (BeatmapPreview)Field(form, "_beatmapPreview");
                        var host = (SvTrackHost)Field(form, "_svTrackHost");
                        BeatmapDoc beatmap = form.CurrentBeatmapDoc();
                        SvTrackLayout expected = MainForm.ComputeSvTrackLayout(preview.ClientSize.Width, beatmap.SvLayers.Count, false);
                        Check(host.LayoutMode == expected.Mode && host.LayoutTrackWidth == expected.TrackWidth,
                            "hidden compatibility host uses actual " + mode + " canvas width");
                    }
                    var p = (BeatmapPreview)Field(form, "_beatmapPreview");
                    Doc project = form.SvTrackProject;
                    BeatmapDoc doc = form.CurrentBeatmapDoc();
                    var undo = (BeatmapEditUndo)Field(form, "_beatmapEditUndo");
                    project.Dirty = false;
                    int history = undo.Count(project, doc.Id);
                    p.SetLayoutDocumentKey(doc.Id); p.LayoutAdjustmentActive = true;
                    object target = null;
                    foreach (object b in (IEnumerable)Call(p, "LayoutBoundaries")) if ((string)Field(b, "Type") == "osu") { target = b; break; }
                    Check(target != null, "MainForm exposes the stable read-only osu width boundary");
                    Point start = PointAt(target), end = new Point(start.X + 15, start.Y);
                    EngineTest.RaiseMouse(p, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0));
                    EngineTest.RaiseMouse(p, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0));
                    EngineTest.RaiseMouse(p, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0));
                    Check(!project.Dirty && undo.Count(project, doc.Id) == history, "MainForm width commit is software-only without project dirty or undo");
                    p.ResetLayoutWidths(); p.LayoutAdjustmentActive = false;
                    for(int i=0;i<3;i++) form.CreateSvLayerFromPatternMenu();
                    form.SetMappingTool(SvMappingTool.SelectEdit);form.RefreshSvTrackHost();
                    var widths=(PreviewWidthSettings)Get(p,"_widthSettings");
                    widths.Set(PreviewWidthSettings.TrackKey(doc.Id,"user:"+doc.SvLayers[0].Id),.8);
                    widths.Set(PreviewWidthSettings.TrackKey(doc.Id,"user:"+doc.SvLayers[1].Id),1.5);
                    Call(p,"RefreshLayoutWidths");EngineTest.Paint(p);
                    MainFormPatternPainter painter=form.PatternPainterForHost;
                    PreviewGeometrySnapshot geometry=painter.LastGeometry;
                    typeof(MainFormPatternPainter).GetMethod("SelectTrack",BF).Invoke(painter,new object[]{geometry.Tracks[1].TrackId,false});
                    typeof(MainFormPatternPainter).GetMethod("SelectTrack",BF).Invoke(painter,new object[]{geometry.Tracks[2].TrackId,true});
                    Rectangle handle=geometry.Tracks[1].HeaderDragHandleRect;
                    Point anchor=new Point(handle.Left+handle.Width/2,handle.Top+handle.Height/2);
                    typeof(MainFormPatternPainter).GetMethod("BeginHeaderDrag",BF).Invoke(painter,new object[]{geometry,geometry.Tracks[1],anchor});
                    typeof(MainFormPatternPainter).GetMethod("RetargetHeaderDragPreview",BF).Invoke(painter,new object[]{1,geometry.Tracks.Length});
                    var shifted=(PreviewGeometrySnapshot)typeof(MainFormPatternPainter).GetMethod("BuildHeaderDragPaintGeometry",BF).Invoke(painter,new object[]{geometry,System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency});
                    Check(shifted.Tracks[3].Rect.Left==geometry.Tracks[1].Rect.Left&&shifted.Tracks[3].Rect.Width==geometry.Tracks[3].Rect.Width,
                        "nonuniform multi-layer reorder shifts neighbour by actual group width");
                    Check(shifted.Tracks[1].Rect.Width==geometry.Tracks[1].Rect.Width&&shifted.Tracks[2].Rect.Width==geometry.Tracks[2].Rect.Width,
                        "nonuniform multi-layer reorder keeps each dragged width");
                    typeof(MainFormPatternPainter).GetMethod("CancelHeaderDrag",BF).Invoke(painter,null);
                    p.ResetLayoutWidths();
                }
                finally { GlobalSettings.Workspace.Mode = oldMode; }
            }
        }
    }
}

}
