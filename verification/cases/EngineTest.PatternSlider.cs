using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        [StructLayout(LayoutKind.Sequential)] struct PatternSliderRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", EntryPoint="SendMessage")] static extern IntPtr PatternSliderSend(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll", EntryPoint="SendMessage")] static extern IntPtr PatternSliderGetRect(IntPtr window,int message,IntPtr wParam,out PatternSliderRect rect);
        const BindingFlags PatternSliderHidden=BindingFlags.Instance|BindingFlags.NonPublic;

        static IntPtr PatternSliderPoint(int x,int y) { return new IntPtr((x&65535)|((y&65535)<<16)); }
        static Point PatternSliderThumb(TrackBar bar)
        {
            PatternSliderRect rect;PatternSliderGetRect(bar.Handle,0x419,IntPtr.Zero,out rect);
            return new Point((rect.Left+rect.Right)/2,(rect.Top+rect.Bottom)/2);
        }
        static Point PatternSliderPaintedThumb(TrackBar bar)
        {
            using(var bitmap=new Bitmap(bar.Width,bar.Height))
            {
                bar.DrawToBitmap(bitmap,bar.ClientRectangle);
                int count=0;long x=0,y=0;Color color=bar.Enabled?Ui.Subtle:Ui.DisabledText;
                for(int row=0;row<bitmap.Height;row++)for(int col=0;col<bitmap.Width;col++)
                    if(bitmap.GetPixel(col,row).ToArgb()==color.ToArgb()){count++;x+=col;y+=row;}
                return count==0?new Point(-1,-1):new Point((int)Math.Round(x/(double)count),(int)Math.Round(y/(double)count));
            }
        }
        static void PatternSliderDrag(TrackBar bar,Point start,int targetX,List<int> samples)
        {
            PatternSliderSend(bar.Handle,0x201,new IntPtr(1),PatternSliderPoint(start.X,start.Y));
            for(int step=1;step<=4;step++)
            {
                int x=start.X+(targetX-start.X)*step/4;
                PatternSliderSend(bar.Handle,0x200,new IntPtr(1),PatternSliderPoint(x,start.Y));
                if(samples!=null)samples.Add(bar.Value);
            }
            PatternSliderSend(bar.Handle,0x202,IntPtr.Zero,PatternSliderPoint(targetX,start.Y));
        }
        static void PatternSliderKey(TrackBar bar,Keys key)
        {
            Message message=Message.Create(bar.Handle,0x100,new IntPtr((int)key),new IntPtr(1));
            if(!bar.PreProcessMessage(ref message))PatternSliderSend(bar.Handle,0x100,new IntPtr((int)key),new IntPtr(1));
            PatternSliderSend(bar.Handle,0x101,new IntPtr((int)key),new IntPtr(unchecked((int)0xC0000001)));
        }
        static void CheckPatternSliderMessages(TrackBar bar,string name,bool keyboard)
        {
            Check("slider "+name+": shared native control",bar is ThemedTrackBar,bar.GetType().Name);
            if(!bar.Enabled||bar.Maximum<=bar.Minimum)
            {
                Check("slider "+name+": unavailable state stays native and disabled",!bar.Enabled||bar.Maximum==bar.Minimum,"");return;
            }
            int middle=bar.Minimum+(bar.Maximum-bar.Minimum)/2;
            bar.Value=middle;Point painted=PatternSliderPaintedThumb(bar),native=PatternSliderThumb(bar);
            Check("slider "+name+": painted knob matches native hit center",painted.X>=0&&Math.Abs(painted.X-native.X)<=1&&Math.Abs(painted.Y-native.Y)<=1,"paint="+painted+" native="+native+" size="+bar.Size);
            PatternSliderRect channel;PatternSliderGetRect(bar.Handle,0x41A,IntPtr.Zero,out channel);
            int changes=0,scrolls=0;EventHandler change=delegate{changes++;};EventHandler scroll=delegate{scrolls++;};
            bar.ValueChanged+=change;bar.Scroll+=scroll;
            try
            {
                var samples=new List<int>();
                PatternSliderDrag(bar,painted,Math.Max(channel.Left,channel.Right-2),samples);
                var distinct=new HashSet<int>(samples);
                Check("slider "+name+": visible knob supports multiple drag steps",bar.Value!=middle&&changes>0&&scrolls>0&&distinct.Count>=Math.Min(3,Math.Max(1,(bar.Maximum-bar.Minimum)/4)),"start="+middle+" values="+string.Join(",",samples)+" change="+changes+" scroll="+scrolls);
                Check("slider "+name+": release ends native capture",!bar.Capture,"");
                int released=bar.Value;
                PatternSliderSend(bar.Handle,0x200,IntPtr.Zero,PatternSliderPoint(channel.Left,painted.Y));
                Check("slider "+name+": movement after release does not change value",bar.Value==released,"");
                if(keyboard)
                {
                    bar.Value=middle;
                    PatternSliderSend(bar.Handle,0x201,new IntPtr(1),PatternSliderPoint(channel.Right-2,painted.Y));
                    bool clickCapture=bar.Capture;
                    PatternSliderSend(bar.Handle,0x202,IntPtr.Zero,PatternSliderPoint(channel.Right-2,painted.Y));
                    Check("slider "+name+": channel click starts and releases native capture",clickCapture&&!bar.Capture,"value="+bar.Value);
                    bar.Value=middle;int previous=scrolls;bar.Value=Math.Min(bar.Maximum,middle+1);
                    Check("slider "+name+": programmatic Value does not pretend to be Scroll",scrolls==previous,"");
                    bar.Value=middle;PatternSliderKey(bar,Keys.Right);
                    Check("slider "+name+": arrow keeps native small step",bar.Value==Math.Min(bar.Maximum,middle+bar.SmallChange),"value="+bar.Value);
                    PatternSliderKey(bar,Keys.Home);Check("slider "+name+": Home reaches minimum",bar.Value==bar.Minimum,"");
                    PatternSliderKey(bar,Keys.End);Check("slider "+name+": End reaches maximum",bar.Value==bar.Maximum,"");
                    bar.Value=middle;PatternSliderKey(bar,Keys.PageDown);
                    Check("slider "+name+": PageDown keeps native large step",bar.Value==Math.Min(bar.Maximum,middle+bar.LargeChange),"value="+bar.Value);
                    bar.Focus();PatternSliderSend(bar.Handle,0x128,new IntPtr(0x10002),IntPtr.Zero);
                    using(var bitmap=new Bitmap(bar.Width,bar.Height))
                    {
                        bar.DrawToBitmap(bitmap,bar.ClientRectangle);
                        bool clean=true;int pad=Math.Max(2,Ui.S(2));
                        for(int x=pad;x<bar.Width-pad;x++)if(bitmap.GetPixel(x,0).ToArgb()!=bar.BackColor.ToArgb()||bitmap.GetPixel(x,bar.Height-1).ToArgb()!=bar.BackColor.ToArgb())clean=false;
                        Check("slider "+name+": focus has no client-wide dotted frame",clean&&bar.TabStop,"");
                    }
                }
            }
            finally {bar.ValueChanged-=change;bar.Scroll-=scroll;}
        }
        static IEnumerable<TrackBar> PatternSliders(Control control)
        {
            foreach(Control child in control.Controls)
            {if(child is TrackBar)yield return (TrackBar)child;foreach(TrackBar bar in PatternSliders(child))yield return bar;}
        }
        static void ShowPatternSliderFixture(Form form)
        {form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);form.Show();Application.DoEvents();}

        static void TestPatternSliders()
        {
            int oldVolume=GlobalSettings.VolumePercent,oldUndo=GlobalSettings.UndoLimit;
            try
            {
                using(var preview=new BeatmapPreview())
                using(var volume=new VolumeForm(50))
                {
                    ShowPatternSliderFixture(volume);CheckPatternSliderMessages(volume.Bar,"volume",true);
                    Check("slider volume: live event reaches playback consumer",preview.VolumePercent==volume.Bar.Value,"preview="+preview.VolumePercent+" bar="+volume.Bar.Value);
                    int kept=volume.Bar.Value;volume.Close();
                    Check("slider volume: closing keeps the live value",GlobalSettings.VolumePercent==kept,"");
                    Check("slider volume: live value is persisted",File.ReadAllText(GlobalSettings.LastSavePath).Contains("volume="+kept.ToString(System.Globalization.CultureInfo.InvariantCulture)),GlobalSettings.LastSaveError);
                }
                using(var undo=new UndoLimitForm(20))
                {
                    ShowPatternSliderFixture(undo);foreach(TrackBar bar in PatternSliders(undo))CheckPatternSliderMessages(bar,"undo limit",true);
                    ((Button)undo.CancelButton).PerformClick();
                    Check("slider undo: cancel does not commit global setting",undo.DialogResult==DialogResult.Cancel&&GlobalSettings.UndoLimit==oldUndo,"");
                }
                using(var undo=new UndoLimitForm(20))
                {
                    ShowPatternSliderFixture(undo);TrackBar slider=null;foreach(TrackBar bar in PatternSliders(undo))slider=bar;
                    slider.Value=24;((Button)undo.AcceptButton).PerformClick();
                    Check("slider undo: confirm returns the selected setting",undo.DialogResult==DialogResult.OK&&undo.Limit==24,"");
                }
                using(var drop=new DropFrameForm(new List<double[]>{new[]{.3,.4},new[]{.7,1.6}},DropFrameRule.Encode("hi","sv","",2,.2)))
                using(var linear=new LinearForm(new List<double>{.3,.7},new List<double>{.4,1.6},LinearRule.Encode(true,1,0,true,1,0)))
                using(var exp=new ExpForm(new List<double>{.3,.7},null))
                {
                    foreach(Form form in new Form[]{drop,linear,exp})
                    {
                        ShowPatternSliderFixture(form);int n=0;
                        foreach(TrackBar bar in PatternSliders(form))
                        {
                            if(form==drop)
                            {
                                bool length=bar==typeof(DropFrameForm).GetField("_lenBar",PatternSliderHidden).GetValue(drop)||bar==typeof(DropFrameForm).GetField("_svBar",PatternSliderHidden).GetValue(drop);
                                ((RadioButton)typeof(DropFrameForm).GetField(length?"_rLen":"_rSv",PatternSliderHidden).GetValue(drop)).Checked=true;
                                if(length)((RadioButton)typeof(DropFrameForm).GetField("_rAbs",PatternSliderHidden).GetValue(drop)).Checked=true;
                            }
                            CheckPatternSliderMessages(bar,form.GetType().Name+" #"+(++n),false);
                        }
                        ((Button)form.CancelButton).PerformClick();
                        Check("slider "+form.GetType().Name+": cancel retains no committed parameters",form.DialogResult==DialogResult.Cancel&&
                            (form==drop?drop.Params:form==linear?linear.Params:exp.Params)==null,"");
                    }
                }
                using(var drop=new DropFrameForm(new List<double[]>{new[]{.3,.4},new[]{.7,1.6}},DropFrameRule.Encode("hi","sv","",2,.2)))
                using(var linear=new LinearForm(new List<double>{.3,.7},new List<double>{.4,1.6},LinearRule.Encode(true,1,0,true,1,0)))
                using(var exp=new ExpForm(new List<double>{.3,.7},null))
                {
                    foreach(Form form in new Form[]{drop,linear,exp})
                    {
                        ShowPatternSliderFixture(form);((Button)form.AcceptButton).PerformClick();
                        string parameters=form==drop?drop.Params:form==linear?linear.Params:exp.Params;
                        Check("slider "+form.GetType().Name+": confirm returns valid parameters",form.DialogResult==DialogResult.OK&&!string.IsNullOrEmpty(parameters),"result="+form.DialogResult);
                    }
                }
                foreach(bool compound in new[]{false,true})
                {
                    var chart=new OsuChart();var project=new Doc();var source=new Sheet("滑块测试图案");project.Sheets.Add(source);
                    var settings=new SvBatchSettings{UseNotes=false,UseBookmarks=true,HeadPeriodPoints=3};
                    using(var form=new BatchMappingSettingsForm(chart,project,compound,source.Id,"滑块测试",0,1000,settings,true,null,new[]{0.0,100.0,200.0,300.0,400.0,500.0,600.0,700.0,800.0,900.0,1000.0}))
                    {
                    ShowPatternSliderFixture(form);form.RefreshPreviewNow();int n=0;
                        foreach(TrackBar bar in PatternSliders(form))CheckPatternSliderMessages(bar,(compound?"compound":"batch")+" #"+(++n),false);
                        Check("slider "+(compound?"compound":"batch")+": all native sliders retained",n==(compound?2:1),"count="+n);
                        var offset=(TrackBar)typeof(BatchMappingSettingsForm).GetField("_tailOffset",PatternSliderHidden).GetValue(form);
                        var caption=(Label)typeof(BatchMappingSettingsForm).GetField("_tailOffsetLabel",PatternSliderHidden).GetValue(form);
                        Check("slider "+(compound?"compound":"batch")+": native thumb aligns with text row",Math.Abs(offset.Top+PatternSliderThumb(offset).Y-caption.Top-caption.Height/2)<=1,"");
                        if(compound)
                        {
                            var key=(TrackBar)typeof(BatchMappingSettingsForm).GetField("_keySlider",PatternSliderHidden).GetValue(form);
                            // The numeric editor follows the active table cell. The slider belongs to the labelled row below.
                            Label indexLabel = null;
                            foreach (Control control in key.Parent.Controls)
                                if (control is Label && control.Text == "所选行条序") indexLabel = (Label)control;
                            Check("slider compound: native thumb aligns with selected-row label", indexLabel != null
                                && Math.Abs(key.Top + PatternSliderThumb(key).Y - indexLabel.Top - indexLabel.Height / 2) <= 1, "");
                        }
                    }
                }
                using(var form=new MainForm())
                {
                    ShowPatternSliderFixture(form);form.SwitchView(MainForm.EditorView.Beatmap);
                    string sample=Path.GetFullPath(SampleChartPath);form.LoadBeatmapFile(sample);
                    var checks=(CheckBox[])typeof(MainForm).GetField("_previewChecks",PatternSliderHidden).GetValue(form);
                    foreach(var check in checks)check.Checked=true;
                    ((CheckBox)typeof(MainForm).GetField("_noteLinesCheck",PatternSliderHidden).GetValue(form)).Checked=true;
                    ((CheckBox)typeof(MainForm).GetField("_noteTailLinesCheck",PatternSliderHidden).GetValue(form)).Checked=true;
                    foreach(var check in (CheckBox[])typeof(MainForm).GetField("_svEffectChecks",PatternSliderHidden).GetValue(form))check.Checked=true;
                    int n=0;foreach(TrackBar bar in PatternSliders(form))CheckPatternSliderMessages(bar,"preview #"+(++n),false);
                    var previewBars=(TrackBar[])typeof(MainForm).GetField("_previewSliders",PatternSliderHidden).GetValue(form);
                    bool aligned=true;for(int i=0;i<checks.Length;i++)aligned&=Math.Abs(previewBars[i].Top+PatternSliderThumb(previewBars[i]).Y-checks[i].Top-checks[i].Height/2)<=1;
                    Check("slider preview: native thumbs align with their text rows",aligned,"");
                    Check("slider preview: all fifteen consumers retained",n==GlobalSettings.PreviewEffectCount,"count="+n);
                    foreach(Doc project in (List<Doc>)typeof(MainForm).GetField("_docs",PatternSliderHidden).GetValue(form))project.Dirty=false;
                }
            }
            catch(Exception ex){Check("slider consumer message sweep completes",false,ex.ToString());}
            finally {GlobalSettings.VolumePercent=oldVolume;GlobalSettings.UndoLimit=oldUndo;}
        }
    }
}
