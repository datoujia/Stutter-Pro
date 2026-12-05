using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal enum VisibilityGlyphState { Open, Mixed, Closed }

    // One normalized 24px silhouette for every GDI and GPU participation control.
    // The sampled paths and clipped pupils are built once; hot rendering allocates no geometry.
    internal static class VisibilityGlyph
    {
        static readonly PointF[][] Outlines = { Outline(false), Outline(true), ClosedOutline() };
        static readonly PointF[][] Pupils = { Pupil(Outlines[0]), Pupil(Outlines[1]) };

        static PointF Bezier(PointF a, PointF b, PointF c, PointF d, float t)
        {
            float u = 1 - t;
            return new PointF(u*u*u*a.X + 3*u*u*t*b.X + 3*u*t*t*c.X + t*t*t*d.X,
                u*u*u*a.Y + 3*u*u*t*b.Y + 3*u*t*t*c.Y + t*t*t*d.Y);
        }
        static void Curve(List<PointF> p, PointF a, PointF b, PointF c, PointF d, bool first)
        {
            for (int i = first ? 0 : 1; i <= 12; i++) p.Add(Bezier(a,b,c,d,i/12f));
        }
        static PointF[] Outline(bool mixed)
        {
            var p = new List<PointF>();
            Curve(p,new PointF(2,12),new PointF(mixed?7:8,mixed?10.5f:3),new PointF(mixed?17:16,mixed?10.5f:3),new PointF(22,12),true);
            Curve(p,new PointF(22,12),new PointF(16,20.8f),new PointF(8,20.8f),new PointF(2,12),false);
            return p.ToArray();
        }
        static PointF[] ClosedOutline()
        {
            var p=new List<PointF>();Curve(p,new PointF(2,10),new PointF(7,17.5f),new PointF(17,17.5f),new PointF(22,10),true);return p.ToArray();
        }
        static float Side(PointF a, PointF b, PointF p) { return (b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X); }
        static PointF[] Pupil(PointF[] outline)
        {
            var polygon=new List<PointF>();for(int i=0;i<24;i++){double a=i*Math.PI/12;polygon.Add(new PointF(12+3*(float)Math.Cos(a),11.8f+3*(float)Math.Sin(a)));}
            for(int edge=0;edge+1<outline.Length;edge++)
            {
                var next=new List<PointF>();if(polygon.Count==0)break;
                PointF previous=polygon[polygon.Count-1];float ps=Side(outline[edge],outline[edge+1],previous);
                foreach(PointF current in polygon)
                {
                    float cs=Side(outline[edge],outline[edge+1],current);
                    if((ps>=0)!=(cs>=0)){float t=ps/(ps-cs);next.Add(new PointF(previous.X+(current.X-previous.X)*t,previous.Y+(current.Y-previous.Y)*t));}
                    if(cs>=0)next.Add(current);previous=current;ps=cs;
                }
                polygon=next;
            }
            return polygon.ToArray();
        }
        internal static RectangleF Fit(RectangleF bounds, float maximumWidth)
        {
            float width=Math.Max(0,Math.Min(maximumWidth,Math.Min(bounds.Width,bounds.Height)));
            return new RectangleF(bounds.X+(bounds.Width-width)/2,bounds.Y+(bounds.Height-width)/2,width,width);
        }
        static PointF At(RectangleF r,PointF p) { return new PointF(r.X+p.X*r.Width/24,r.Y+p.Y*r.Height/24); }
        internal static void Draw(Graphics g, RectangleF bounds, VisibilityGlyphState state, Color color)
        {
            if(bounds.Width<=0||bounds.Height<=0)return;
            var saved=g.Save();g.TranslateTransform(bounds.X,bounds.Y);g.ScaleTransform(bounds.Width/24,bounds.Height/24);g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(color,1.65f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            {
                if(state!=VisibilityGlyphState.Closed&&Pupils[(int)state].Length>=3)using(var brush=new SolidBrush(color))g.FillPolygon(brush,Pupils[(int)state]);
                g.DrawLines(pen,Outlines[(int)state]);
                if(state==VisibilityGlyphState.Closed){g.DrawLine(pen,6,14,4.3f,16.2f);g.DrawLine(pen,18,14,19.7f,16.2f);}
            }
            g.Restore(saved);
        }
        static void Stroke(GpuPreviewViewport viewport,GpuMeshFrame mesh,RectangleF bounds,PointF a,PointF b,uint ink)
        {
            a=viewport.ClientToRender(At(bounds,a));b=viewport.ClientToRender(At(bounds,b));
            mesh.AddLine(a.X,a.Y,b.X,b.Y,1.65f*bounds.Width/24*viewport.TargetHeight/Math.Max(1,viewport.ClientSize.Height),ink);
        }
        internal static void DrawGpu(GpuPreviewViewport viewport,GpuMeshFrame mesh,RectangleF bounds,VisibilityGlyphState state,Color color)
        {
            if(bounds.Width<=0||bounds.Height<=0)return;uint ink=(uint)(color.R|color.G<<8|color.B<<16|color.A<<24);
            if(state!=VisibilityGlyphState.Closed)
            {
                PointF[] fill=Pupils[(int)state];for(int i=1;i+1<fill.Length;i++){PointF a=viewport.ClientToRender(At(bounds,fill[0])),b=viewport.ClientToRender(At(bounds,fill[i])),c=viewport.ClientToRender(At(bounds,fill[i+1]));mesh.AddTriangle(a.X,a.Y,b.X,b.Y,c.X,c.Y,ink);}
            }
            PointF[] path=Outlines[(int)state];for(int i=0;i+1<path.Length;i++)Stroke(viewport,mesh,bounds,path[i],path[i+1],ink);
            if(state==VisibilityGlyphState.Closed){Stroke(viewport,mesh,bounds,new PointF(6,14),new PointF(4.3f,16.2f),ink);Stroke(viewport,mesh,bounds,new PointF(18,14),new PointF(19.7f,16.2f),ink);}
        }
        internal static Bitmap Bitmap(VisibilityGlyphState state)
        {
            int size=Ui.S(20);var image=new Bitmap(size,size);using(var g=Graphics.FromImage(image))Draw(g,new RectangleF(0,0,size,size),state,Ui.Text);return image;
        }
    }

    internal static class ParticipationDialog
    {
        internal static DialogResult Show(IWin32Window owner,string title,string message,string yesText,string noText)
        {
            using(var yesImage=VisibilityGlyph.Bitmap(VisibilityGlyphState.Open))using(var noImage=VisibilityGlyph.Bitmap(VisibilityGlyphState.Closed))
            using(var form=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                AutoScaleMode=AutoScaleMode.None,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,ClientSize=new Size(378,116)})
            {
                form.Controls.Add(new Label{Text=message,Location=new Point(16,16),Size=new Size(346,30),TextAlign=ContentAlignment.MiddleLeft});
                var yes=new Button{Text=yesText,Image=yesImage,TextImageRelation=TextImageRelation.ImageBeforeText,DialogResult=DialogResult.Yes,Bounds=new Rectangle(16,68,112,30)};
                var no=new Button{Text=noText,Image=noImage,TextImageRelation=TextImageRelation.ImageBeforeText,DialogResult=DialogResult.No,Bounds=new Rectangle(140,68,112,30)};
                var cancel=new Button{Text=L.T("取消", "Cancel"),DialogResult=DialogResult.Cancel,Bounds=new Rectangle(264,68,98,30)};
                form.Controls.AddRange(new Control[]{yes,no,cancel});form.AcceptButton=cancel;form.CancelButton=cancel;Ui.Apply(form);return form.ShowDialog(owner);
            }
        }
    }
}
