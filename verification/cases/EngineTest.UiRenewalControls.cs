using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void TestUiRenewalControls(T297Ctx c)
        {
            c.Mf.SetMappingTool(SvMappingTool.LayoutAdjustment);
            Check("UI layout tool activates preview adjustment",c.Pv.LayoutAdjustmentActive&&c.Mf.MappingTool==SvMappingTool.LayoutAdjustment,"");
            c.Mf.Activate();c.Pv.Focus();Application.DoEvents();
            RaiseKey(c.Pv,"OnKeyDown",new KeyEventArgs(Keys.Escape));
            Check("UI adjustment Escape restores selection mode and highlight",!c.Pv.LayoutAdjustmentActive&&c.Mf.MappingTool==SvMappingTool.SelectEdit,"active="+c.Pv.LayoutAdjustmentActive+" mode="+c.Mf.MappingTool+" focus="+c.Pv.Focused);
            c.Mf.SetMappingTool(SvMappingTool.SelectEdit);
            TestUiRenewalToolbar();
            c.Pv.RecalcLayout();Rectangle axis=c.Pv.AxisRect,line=c.Pv.TimelineRect,hit=c.Pv.TimelineHitRect;
            c.Pv.SeekMappingTime(Math.Min(c.Pv.TimelineEndMs/2.0,1500));
            Check("UI clock and total duration remain millisecond values without percentage",c.Pv.CurrentTimeLabel.IndexOf('%')<0&&c.Pv.TotalTimeLabel==BeatmapPreview.TimeLabel(c.Pv.TimelineEndMs)&&c.Pv.TotalTimeLabel.Contains("."),c.Pv.TotalTimeLabel);
            Check("UI playhead is tall and stays inside the dedicated axis",axis.Contains(c.Pv.TimelinePlayheadRect)&&c.Pv.TimelinePlayheadRect.Height>line.Height*4,"");
            int seekX=line.Left+line.Width/3,seekY=hit.Bottom-2;double before=c.Pv.JudgeTimeExact;
            RaiseMouse(c.Pv,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,seekX,seekY,0));RaiseMouse(c.Pv,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,seekX,seekY,0));
            double expected=(seekX-line.Left)/(double)Math.Max(1,line.Width)*c.Pv.TimelineEndMs;
            Check("UI seek hit works below the single drawn line",Math.Abs(c.Pv.JudgeTimeExact-expected)<1.1&&c.Pv.JudgeTimeExact!=before,"time="+c.Pv.JudgeTimeExact+" expected="+expected);
            TestVisibilityGlyphParity();
        }

        [DllImport("user32.dll", EntryPoint="GetWindowLongW")]
        static extern int ToolbarWindowStyle(IntPtr handle, int index);
        [DllImport("user32.dll", EntryPoint="IsWindowVisible")]
        static extern bool ToolbarWindowVisible(IntPtr handle);

        static void TestUiRenewalToolbar()
        {
            const BindingFlags priv=BindingFlags.Instance|BindingFlags.NonPublic;
            float originalScale=Ui.Scale;
            try
            {
                foreach(float scale in new[]{1f,1.25f,1.75f})
                {
                    Ui.Scale=scale;
                    Size[] sizes={new Size(MappingToolBar.RecommendedWidth,MappingToolBar.RecommendedHeight),
                        new Size(MappingToolBar.RecommendedWidth,700),new Size(MappingToolBar.RecommendedWidth,360),
                        new Size(MappingToolBar.RecommendedWidth,180),new Size(36,260)};
                    foreach(Size size in sizes)
                    using(var toolbar=new MappingToolBar{Size=size,BatchEnabled=true,CompositeEnabled=true})
                    {
                        toolbar.CreateControl();
                        Check("UI toolbar matrix stays off the visible desktop "+scale+" "+size,!ToolbarWindowVisible(toolbar.Handle),"");
                        Control[] buttons=(Control[])Field(toolbar,"_buttons",priv);
                        var expand=(Button)Field(toolbar,"_expand",priv);
                        Check("UI toolbar retains all eight named tools "+scale+" "+size,
                            buttons.Length==8&&buttons[0].Text=="选择与编辑"&&buttons[6].Text=="滤镜"&&buttons[7].Text=="界面调整","");
                        foreach(bool collapsed in new[]{false,true,false,true})
                        {
                            toolbar.ManagerCollapsed=collapsed;
                            toolbar.PerformLayout();
                            bool fit=true;
                            int previousBottom=0;
                            foreach(Control button in buttons)
                            {
                                fit &= button.Width>0&&button.Height>0&&toolbar.ClientRectangle.Contains(button.Bounds)&&button.Top>=previousBottom;
                                previousBottom=button.Bottom;
                            }
                            if(collapsed)fit &= expand.Width>0&&expand.Height>0&&toolbar.ClientRectangle.Contains(expand.Bounds)&&expand.Top>=previousBottom;
                            string tag=scale+" "+size+" managerCollapsed="+collapsed;
                            Check("UI every toolbar entry fits directly without overlap "+tag,fit,"last="+buttons[7].Bounds+" expand="+expand.Bounds);
                            Check("UI toolbar has no native horizontal or vertical scrollbar "+tag,
                                (ToolbarWindowStyle(toolbar.Handle,-16)&0x00300000)==0&&!typeof(ScrollableControl).IsAssignableFrom(toolbar.GetType()),"");
                            Check("UI manager-hidden state survives non-visible parent layout "+tag,toolbar.ManagerCollapsed==collapsed,"");
                            if(size.Height>=360&&size.Width>=45)
                                Check("UI sufficient-height toolbar retains full Chinese captions "+tag,toolbar.AllCaptionsVisible,"");
                            int modeClicks=0,expandClicks=0;
                            Action<MappingToolMode> modeHandler=delegate{modeClicks++;};
                            Action expandHandler=delegate{expandClicks++;};
                            toolbar.ModeRequested+=modeHandler;
                            toolbar.ExpandRequested+=expandHandler;
                            foreach(Control button in buttons)((Button)button).PerformClick();
                            if(collapsed)expand.PerformClick();
                            toolbar.ModeRequested-=modeHandler;
                            toolbar.ExpandRequested-=expandHandler;
                            Check("UI all eight tools and optional opener respond without scrolling "+tag,
                                modeClicks==8&&expandClicks==(collapsed?1:0),"modes="+modeClicks+" expand="+expandClicks);
                        }
                        if(size.Height==MappingToolBar.RecommendedHeight)
                        using(var painted=new Bitmap(toolbar.Width,toolbar.Height))
                        {
                            toolbar.ManagerCollapsed=false;
                            toolbar.DrawToBitmap(painted,new Rectangle(Point.Empty,painted.Size));
                            Rectangle caption=buttons[0].Bounds;
                            caption.X+=3;caption.Width-=6;
                            int top=caption.Top+Ui.S(35);
                            caption.Height=caption.Bottom-top-3;caption.Y=top;
                            Check("UI normal toolbar actually paints its two-line Chinese caption "+scale,FxInk(painted,caption,Ui.ButtonBg)>5,"");
                        }
                    }
                }
            }
            finally{Ui.Scale=originalScale;}
        }
        static void RaiseKey(Control control,string name,KeyEventArgs e)
        {
            control.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(control,new object[]{e});
        }
        static void TestVisibilityGlyphParity()
        {
            using(var open=new Bitmap(28,28))using(var mixed=new Bitmap(28,28))using(var closed=new Bitmap(28,28))
            {
                Bitmap[] images={open,mixed,closed};int[] ink=new int[3];
                for(int state=0;state<3;state++)
                {
                    using(var g=Graphics.FromImage(images[state])){g.Clear(Color.Black);VisibilityGlyph.Draw(g,new RectangleF(2,2,24,24),(VisibilityGlyphState)state,Color.White);}
                    for(int yy=0;yy<28;yy++)for(int xx=0;xx<28;xx++)if(images[state].GetPixel(xx,yy).R>100)ink[state]++;
                    var mesh=new GpuMeshFrame();mesh.Begin(28,28);GpuPreviewViewport view;GpuPreviewViewport.TryCreate(new Size(28,28),out view);view=view.WithTarget(28,28);
                    VisibilityGlyph.DrawGpu(view,mesh,new RectangleF(2,2,24,24),(VisibilityGlyphState)state,Color.White);
                    Check("UI shared eye GPU silhouette emits bounded geometry "+state,mesh.VertexCount>0&&!mesh.Overflowed&&mesh.VertexCount<1000,"vertices="+mesh.VertexCount);
                }
                Check("UI open, half-open and closed eyes differ by silhouette",!FxPixelsEqual(open,mixed,new Rectangle(0,0,28,28))&&!FxPixelsEqual(mixed,closed,new Rectangle(0,0,28,28))&&ink[0]>ink[1]&&ink[1]>ink[2],"ink="+string.Join(",",ink));
            }
        }
    }
}
