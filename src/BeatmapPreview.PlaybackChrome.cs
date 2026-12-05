using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        const int PlaybackAxisDesignHeight=34;
        static readonly Color PlaybackTop=Color.FromArgb(13,12,13), PlaybackBottom=Color.FromArgb(53,52,53);
        static readonly Color PlaybackLine=Color.FromArgb(147,147,147), PlaybackBookmark=Color.FromArgb(57,106,162);
        Rectangle _timelineHit,_totalTimeRect;
        Font _playbackClockFont,_playbackSmallFont;
        int _playbackTotalEnd=-1;
        string _playbackTotalLabel;
        internal Rectangle TimelineHitRect { get { return _timelineHit; } }
        internal Rectangle TotalTimeRect { get { return _totalTimeRect; } }
        internal string TotalTimeLabel { get { int end=TimelineEndMs;if(_playbackTotalLabel==null||_playbackTotalEnd!=end){_playbackTotalEnd=end;_playbackTotalLabel=TimeLabel(end);}return _playbackTotalLabel; } }
        internal Rectangle TimelinePlayheadRect { get { return PlaybackHeadRect(); } }

        void LayoutPlaybackAxis()
        {
            int pad=PreviewLayoutPixel(8), gap=PreviewLayoutPixel(6), available=Math.Max(0,_axis.Width-2*pad);
            int center=_axis.Top+_axis.Height/2;
            int timeW=Math.Min(PreviewLayoutPixel(146),Math.Max(PreviewLayoutPixel(68),available*22/100));
            int playW=Math.Max(PreviewLayoutPixel(22),Math.Min(PreviewLayoutPixel(30),available/10));
            int labelW=Math.Min(PreviewLayoutPixel(40),Math.Max(PreviewLayoutPixel(25),available/12));
            int trackW=Math.Min(PreviewLayoutPixel(120),Math.Max(PreviewLayoutPixel(24),available/6));
            int right=Math.Max(_axis.Left+pad,_axis.Right-pad);
            _speedLabel=new Rectangle(Math.Max(_axis.Left,right-labelW),_axis.Top,labelW,_axis.Height);
            int trackRight=Math.Max(_axis.Left,_speedLabel.Left-gap);
            _speedTrack=new Rectangle(Math.Max(_axis.Left,trackRight-trackW),center,Math.Max(0,Math.Min(trackW,trackRight-_axis.Left)),Math.Max(1,PreviewLayoutPixel(2)));
            int playRight=Math.Max(_axis.Left,_speedTrack.Left-gap);
            int playH=Math.Min(_axis.Height-PreviewLayoutPixel(4),PreviewLayoutPixel(26));
            _playBtn=new Rectangle(Math.Max(_axis.Left,playRight-playW),center-playH/2,Math.Min(playW,Math.Max(0,playRight-_axis.Left)),Math.Max(0,playH));
            int left=_axis.Left+pad;
            int timeRight=Math.Max(left,Math.Min(left+timeW,_playBtn.Left-PreviewLayoutPixel(46)));
            _timeText=new Rectangle(left,_axis.Top,Math.Max(0,timeRight-left),_axis.Height);
            int lineRight=Math.Max(timeRight,_playBtn.Left-gap);
            int bookmarksRight=LayoutBookmarkButtons(timeRight,lineRight,center,PreviewLayoutPixel(24));
            int lineLeft=Math.Min(lineRight,bookmarksRight+gap);
            _timeline=new Rectangle(lineLeft,center,Math.Max(0,lineRight-lineLeft),1);
            int hitHeight=Math.Min(_axis.Height,Math.Max(1,PreviewLayoutPixel(26)));
            _timelineHit=new Rectangle(lineLeft,center-hitHeight/2,_timeline.Width,hitHeight);
            int totalW=Math.Min(_timeline.Width,PreviewLayoutPixel(94));
            _totalTimeRect=new Rectangle(_timeline.Right-totalW,_axis.Top,totalW,Math.Max(1,_timeline.Top-_axis.Top));
            int knobW=Math.Max(1,PreviewLayoutPixel(9)),knobH=Math.Max(1,PreviewLayoutPixel(10));
            _speedKnob=new Rectangle(SpeedKnobX()-knobW/2,center-knobH/2,knobW,knobH);
        }
        void EnsurePlaybackFonts()
        {
            float textPixels = PreviewFontPixels(PreviewTextPixels);
            float clockPixels = PreviewFontPixels(PreviewClockPixels);
            if (_playbackClockFont != null && Math.Abs(_previewTextPixels - textPixels) < .001f &&
                Math.Abs(_previewClockPixels - clockPixels) < .001f) return;
            DisposePlaybackFonts();
            _previewTextPixels = textPixels;
            _previewClockPixels = clockPixels;
            _previewLabelFont = new Font("Segoe UI", textPixels, FontStyle.Regular, GraphicsUnit.Pixel);
            _playbackClockFont = new Font("Consolas", clockPixels, FontStyle.Bold, GraphicsUnit.Pixel);
            _playbackSmallFont = new Font("Consolas", textPixels, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        void DisposePlaybackFonts()
        {
            if(_playbackClockFont!=null){_playbackClockFont.Dispose();_playbackClockFont=null;}
            if(_playbackSmallFont!=null){_playbackSmallFont.Dispose();_playbackSmallFont=null;}
            if (_previewLabelFont != null) { _previewLabelFont.Dispose(); _previewLabelFont = null; }
        }
        Rectangle PlaybackHeadRect()
        {
            int width=Math.Max(1,PreviewLayoutPixel(2)),pad=Math.Max(1,PreviewLayoutPixel(4));
            int x=TimelineXOf(_judgeTime);x=Math.Max(_timeline.Left,Math.Min(_timeline.Right-1,x));
            return new Rectangle(x-width/2,_axis.Top+pad,width,Math.Max(1,_axis.Height-2*pad));
        }
        void DrawPlaybackAxisStatic(Graphics g)
        {
            if(_axis.Width<8||_axis.Height<1)return;
            using(var brush=new LinearGradientBrush(_axis,PlaybackTop,PlaybackBottom,90f))g.FillRectangle(brush,_axis);
            DrawPlaybackTimelineBase(g);
            Color ink=_has?Color.FromArgb(233,232,233):CDisabled;
            DrawPlaybackButton(g, _playBtn, _has, _hot == HotPlay, _playing);
            DrawPlaybackPlayGlyph(delegate(Rectangle r,Color c){using(var b=new SolidBrush(c))g.FillRectangle(b,r);},ink);
            using(var b=new SolidBrush(Color.FromArgb(119,118,119)))g.FillRectangle(b,_speedTrack);
            _speedKnob.X=SpeedKnobX()-_speedKnob.Width/2;
            using(var b=new SolidBrush(_hot==HotSpeed||_dragSpeed?Color.White:Color.FromArgb(208,207,208)))g.FillEllipse(b,_speedKnob);
            EnsurePlaybackFonts();DrawPlaybackLabel(g,PlaybackSpeed.ToString("0.0",CultureInfo.InvariantCulture)+"x",_playbackSmallFont,_speedLabel,ink,false);
            if(!_has)DrawPlaybackAxisDynamic(g);
        }
        void DrawPlaybackPlayGlyph(Action<Rectangle,Color> fill,Color ink)
        {
            int cx=_playBtn.Left+_playBtn.Width/2,cy=_playBtn.Top+_playBtn.Height/2;
            int s=Math.Max(2,Math.Min(_playBtn.Height/3,PreviewLayoutPixel(7)));
            if(_playing){int w=Math.Max(1,s/2);fill(new Rectangle(cx-s/2-w,cy-s,w,s*2),ink);fill(new Rectangle(cx+s/2,cy-s,w,s*2),ink);}
            else for(int i=-s;i<=s;i++){int w=Math.Max(1,(s-Math.Abs(i))*2);fill(new Rectangle(cx-s/2,cy+i,w,1),ink);}
        }
        void DrawPlaybackAxisDynamic(Graphics g)
        {
            if(_axis.Width<8)return;EnsurePlaybackFonts();
            DrawPlaybackLabel(g,CurrentTimeLabel,_playbackClockFont,_timeText,_has?Color.FromArgb(243,243,243):CDisabled,false);
            DrawPlaybackLabel(g,TotalTimeLabel,_playbackSmallFont,_totalTimeRect,_has?Color.FromArgb(225,224,225):CDisabled,true);
            DrawPlaybackTimelineDynamic(g);
            DrawBookmarkControls(delegate(Rectangle r, int action, bool remove, Color ink) { BookmarkGlyph.Draw(g, r, action, remove, ink); },
                delegate(Rectangle r, bool enabled, bool hot, bool active) { DrawPlaybackButton(g, r, enabled, hot, active); });
        }
        static void DrawPlaybackLabel(Graphics g,string value,Font font,Rectangle rect,Color color,bool right)
        {
            if(rect.Width<1||rect.Height<1)return;
            var hint=g.TextRenderingHint;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAlias;
            using(var sf=new StringFormat(StringFormat.GenericTypographic)){sf.FormatFlags|=StringFormatFlags.NoWrap;sf.LineAlignment=StringAlignment.Center;sf.Alignment=right?StringAlignment.Far:StringAlignment.Near;sf.Trimming=StringTrimming.EllipsisCharacter;using(var b=new SolidBrush(color))g.DrawString(value,font,b,rect,sf);}
            g.TextRenderingHint=hint;
        }
        void DrawPlaybackTimelineBase(Graphics g)
        {
            if(_timeline.Width<1)return;using(var b=new SolidBrush(PlaybackLine))g.FillRectangle(b,_timeline);
        }
        void DrawPlaybackTimelineDynamic(Graphics g)
        {
            if(!_has||TimelineEndMs<=0||_timeline.Width<1)return;
            var saved=g.Save();g.SetClip(_axis,CombineMode.Intersect);g.SmoothingMode=SmoothingMode.None;
            DrawTimelineBookmarks(delegate(Rectangle r,Color c){using(var b=new SolidBrush(c))g.FillRectangle(b,r);});
            Rectangle head=PlaybackHeadRect();
            for(int i=2;i>=0;i--){Rectangle r=Rectangle.Inflate(head,i,0);using(var b=new SolidBrush(i==0?Color.White:Color.FromArgb(i==1?100:24,255,255,255)))g.FillRectangle(b,r);}
            g.Restore(saved);
        }
        void DrawPlaybackGpuAxis(GpuPreviewViewport viewport,GpuMeshFrame mesh,GpuTextAtlas text)
        {
            if(_axis.Width<8||_axis.Height<1)return;
            for(int i=0;i<34;i++){float y0=_axis.Top+_axis.Height*i/34f,y1=_axis.Top+_axis.Height*(i+1)/34f;float t=(i+.5f)/34;Color c=Color.FromArgb((int)(13+40*t),(int)(12+40*t),(int)(13+40*t));GpuChromeRect(viewport,mesh,RectangleF.FromLTRB(_axis.Left,y0,_axis.Right,y1),c);}
            GpuChromeRect(viewport,mesh,_timeline,PlaybackLine);Color ink=_has?Color.FromArgb(233,232,233):CDisabled;
            DrawPlaybackGpuButton(viewport, mesh, _playBtn, _has, _hot == HotPlay, _playing);
            DrawPlaybackPlayGlyph(delegate(Rectangle r,Color c){GpuChromeRect(viewport,mesh,r,c);},ink);
            GpuChromeRect(viewport,mesh,_speedTrack,Color.FromArgb(119,118,119));_speedKnob.X=SpeedKnobX()-_speedKnob.Width/2;
            GpuChromeDot(viewport,mesh,_speedKnob.Left+_speedKnob.Width/2f,_speedKnob.Top+_speedKnob.Height/2f,Math.Min(_speedKnob.Width,_speedKnob.Height)/2f,_hot==HotSpeed||_dragSpeed?Color.White:Color.FromArgb(208,207,208));
            if(_gpuChromeSpeedStep!=_speedStep){_gpuChromeSpeedStep=_speedStep;_gpuChromeSpeedText=PlaybackSpeed.ToString("0.0",CultureInfo.InvariantCulture)+"x";}
            GpuChromeLabel(viewport,mesh,text,_speedLabel,_gpuChromeSpeedText,11,ink,GpuTextStyle.Mono,false);
            GpuChromeLabel(viewport,mesh,text,_timeText,CurrentTimeLabel,22,_has?Color.FromArgb(243,243,243):CDisabled,GpuTextStyle.MonoBold,false);
            Rectangle total=_totalTimeRect;int totalWidth=(int)Math.Ceiling(text.MeasureText(TotalTimeLabel,11,GpuTextStyle.Mono).Width*viewport.ClientSize.Width/viewport.TargetWidth);
            total.X=Math.Max(total.Left,total.Right-totalWidth);total.Width=_totalTimeRect.Right-total.Left;
            GpuChromeLabel(viewport,mesh,text,total,TotalTimeLabel,11,_has?Color.FromArgb(225,224,225):CDisabled,GpuTextStyle.Mono,false);
            DrawBookmarkControls(delegate(Rectangle r, int action, bool remove, Color color)
                {
                    int variant = action == 0 ? 0 : action == 2 ? 3 : remove ? 2 : 1;
                    text.AddVectorGlyph(mesh, variant, GpuChromeToRender(viewport, r), PackGpuColor(color), BookmarkGlyph.Coverage[variant]);
                },
                delegate(Rectangle r, bool enabled, bool hot, bool active) { DrawPlaybackGpuButton(viewport, mesh, r, enabled, hot, active); });
            if(!_has||TimelineEndMs<=0||_timeline.Width<1)return;
            DrawTimelineBookmarks(delegate(Rectangle r,Color c){GpuChromeRect(viewport,mesh,r,c);});Rectangle head=PlaybackHeadRect();
            Rectangle previous=mesh.Clip;mesh.SetClip(Rectangle.Intersect(previous,GpuChromeClip(GpuChromeToRender(viewport,_axis))));
            for(int i=2;i>=0;i--){Rectangle r=Rectangle.Inflate(head,i,0);GpuChromeRect(viewport,mesh,r,i==0?Color.White:Color.FromArgb(i==1?100:24,255,255,255));}mesh.SetClip(previous);
        }
        string PlaybackControlTooltip(Point point)
        {
            if(_playBtn.Contains(point))return _playing?L.T("暂停（空格）", "Pause (Space)"):L.T("播放（空格）", "Play (Space)");
            if(_timeText.Contains(point))return L.T("切换时间格式：分秒 / 毫秒", "Toggle between minutes and seconds, and milliseconds");
            if(_timelineHit.Contains(point))return L.T("点击或拖动定位歌曲", "Click or drag to seek");
            if(_totalTimeRect.Contains(point))return L.T("歌曲总时长（精确到毫秒）", "Song length to the millisecond");
            Rectangle speed=Rectangle.Inflate(_speedTrack,PreviewLayoutPixel(8),PreviewLayoutPixel(8));
            if(speed.Contains(point))return L.T("播放倍速：0.2x–1.0x", "Playback speed, 0.2×–1.0×");return "";
        }

        static Color PlaybackButtonFill(bool enabled, bool hot, bool active)
        { return !enabled ? Ui.Bg : hot ? Ui.HoverBg : active ? Ui.SelectedBg : Ui.ButtonBg; }

        static Color PlaybackButtonEdge(bool enabled, bool hot, bool active)
        { return enabled && (hot || active) ? Ui.AccentBorder : Ui.Border; }

        void DrawPlaybackButton(Graphics graphics, Rectangle rect, bool enabled, bool hot, bool active)
        {
            if (rect.Width <= 1 || rect.Height <= 1) return;
            Rectangle box = Rectangle.Inflate(rect, -PreviewLayoutPixel(1), -PreviewLayoutPixel(2));
            GraphicsState state = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(PlaybackButtonFill(enabled, hot, active)))
                using (var edge = new Pen(PlaybackButtonEdge(enabled, hot, active), Math.Max(1, PreviewLayoutPixel(1f))))
                    FillRoundWithEdge(graphics, fill, edge, box, PreviewLayoutPixel(4));
            }
            finally { graphics.Restore(state); }
        }

        void DrawPlaybackGpuButton(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle rect,
            bool enabled, bool hot, bool active)
        {
            Rectangle box = Rectangle.Inflate(rect, -PreviewLayoutPixel(1), -PreviewLayoutPixel(2));
            GpuChromeRoundBorder(viewport, mesh, box, PreviewLayoutPixel(4),
                PlaybackButtonFill(enabled, hot, active), PlaybackButtonEdge(enabled, hot, active));
        }
    }
}
