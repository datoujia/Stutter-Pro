using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        [DllImport("user32.dll", EntryPoint="PostMessageW")]
        static extern bool TableUiPostMessage(IntPtr handle,uint message,IntPtr wParam,IntPtr lParam);
        sealed class PatternTableTestHost : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { CreateParams p=base.CreateParams; p.ExStyle|=0x08000000; return p; }
            }
        }

        static void TableUiMessage(Control control, string method, object argument)
        {
            control.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(control,new[]{argument});
        }

        static void TableUiNativeKey(TextBox editor, Keys key)
        {
            TableUiPostMessage(editor.Handle,0x0100,new IntPtr((int)key),IntPtr.Zero);
            TableUiPostMessage(editor.Handle,0x0101,new IntPtr((int)key),IntPtr.Zero);
            Application.DoEvents();
        }

        static PatternGrid TableUiGrid()
        {
            var grid=new PatternGrid {
                Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
                AllowUserToResizeRows=false,RowHeadersVisible=false,BorderStyle=BorderStyle.None,
                BackgroundColor=Ui.FieldBg,GridColor=Ui.Border,ColumnHeadersHeight=26,
                EnableHeadersVisualStyles=false,SelectionMode=DataGridViewSelectionMode.CellSelect
            };
            grid.RowTemplate.Height=24;
            grid.DefaultCellStyle.BackColor=Ui.FieldBg;
            grid.DefaultCellStyle.ForeColor=Ui.Text;
            grid.DefaultCellStyle.SelectionBackColor=Ui.SelectedBg;
            grid.DefaultCellStyle.SelectionForeColor=Ui.Text;
            string[] titles={"","长度占比","SV 值","","","行序","时间"};
            int[] widths={40,164,164,32,22,28,56};
            for(int i=0;i<titles.Length;i++)
                grid.Columns.Add(new DataGridViewTextBoxColumn {
                    HeaderText=titles[i],Width=widths[i],SortMode=DataGridViewColumnSortMode.NotSortable,
                    ReadOnly=i!=1&&i!=2
                });
            grid.Columns[PatternGrid.OrdColumn].DisplayIndex=0;
            grid.Columns[PatternGrid.TimeColumn].DisplayIndex=2;
            return grid;
        }

        static Bitmap TableUiBitmap(Control control)
        {
            var bitmap=new Bitmap(control.Width,control.Height);
            control.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
            return bitmap;
        }

        static Rectangle TableUiInk(Bitmap bitmap, Rectangle area, int threshold)
        {
            area=Rectangle.Intersect(area,new Rectangle(Point.Empty,bitmap.Size));
            int left=area.Right,top=area.Bottom,right=-1,bottom=-1;
            for(int y=area.Top;y<area.Bottom;y++)for(int x=area.Left;x<area.Right;x++)
            {
                Color c=bitmap.GetPixel(x,y);
                if(c.R<threshold||c.G<threshold||c.B<threshold)continue;
                left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);
            }
            return right<left?Rectangle.Empty:Rectangle.FromLTRB(left,top,right+1,bottom+1);
        }

        static void TestPatternTableUi()
        {
            float oldScale=Ui.Scale;
            try
            {
                foreach(float scale in new[]{1f,1.25f,1.5f,1.75f})
                {
                    Ui.Scale=scale;
                    using(var host=new PatternTableTestHost {
                        Font=Ui.UiFont,AutoScaleMode=AutoScaleMode.None,ShowInTaskbar=false,
                        StartPosition=FormStartPosition.Manual,Location=new Point(-14000,-11000),
                        ClientSize=new Size(Ui.S(550),Ui.S(170))
                    })
                    using(var grid=TableUiGrid())
                    {
                        host.Controls.Add(grid);Ui.Apply(host);host.Show();
                        grid.Rows.Add("","0.125000","1.2500","","");
                        grid.Rows.Add("","0.375000","0.7500","","");
                        grid.Rows[0].Cells[PatternGrid.TimeColumn].Value="0.000000";
                        grid.Rows[1].Cells[PatternGrid.TimeColumn].Value="0.125000";
                        grid.CurrentCell=null;grid.ClearSelection();Application.DoEvents();
                        Rectangle cell=grid.CellRect(1,0);
                        Rectangle value=PatternTableVisuals.NumberArea(cell);
                        Rectangle probe=Rectangle.Inflate(value,-3,-3);
                        Rectangle initialInk;
                        using(var bitmap=TableUiBitmap(grid))
                        {
                            initialInk=TableUiInk(bitmap,probe,150);
                            Rectangle ordinary=grid.GetCellDisplayRectangle(1,-1,false);
                            Rectangle merged=Rectangle.Union(grid.GetCellDisplayRectangle(PatternGrid.OrdColumn,-1,false),grid.GetCellDisplayRectangle(0,-1,false));
                            bool flat=bitmap.GetPixel(ordinary.Left+5,ordinary.Top).ToArgb()==Ui.Border.ToArgb()&&
                                bitmap.GetPixel(ordinary.Left+5,ordinary.Bottom-1).ToArgb()==Ui.Border.ToArgb()&&
                                bitmap.GetPixel(merged.Left+5,merged.Top).ToArgb()==Ui.Border.ToArgb();
                            Check("table UI flat shared header edges "+scale,flat,"ordinary="+ordinary+" merged="+merged);
                            bool divider=true;
                            for(int py=2;py<grid.ColumnHeadersHeight-2;py++)
                                divider&=bitmap.GetPixel(cell.Right-1,py).ToArgb()==Ui.Border.ToArgb();
                            Check("table UI length and SV header divider matches the body edge "+scale,divider,"x="+(cell.Right-1));
                            Rectangle ordinal=grid.GetCellDisplayRectangle(PatternGrid.OrdColumn,-1,false);
                            Check("table UI intentional ordinal and grip header merge stays open "+scale,
                                bitmap.GetPixel(ordinal.Right-1,2).ToArgb()==Ui.CardBg.ToArgb(),"");
                            Rectangle titleInk=TableUiInk(bitmap,Rectangle.Inflate(ordinary,-Ui.S(3),-3),85);
                            Check("table UI ordinary title centered in header "+scale,!titleInk.IsEmpty&&
                                Math.Abs(titleInk.Left+titleInk.Width/2-ordinary.Left-ordinary.Width/2)<=3,
                                titleInk+" in "+ordinary);
                        }
                        Check("table UI shared 9pt input font "+scale,
                            ReferenceEquals(grid.DefaultCellStyle.Font,InputStyle.BoxFont)&&
                            ReferenceEquals(grid.ColumnHeadersDefaultCellStyle.Font,InputStyle.BoxFont),"");
                        using(Graphics g=grid.CreateGraphics())
                        {
                            int required=TextRenderer.MeasureText(g,"0.000000",InputStyle.BoxFont,
                                new Size(int.MaxValue,int.MaxValue),TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width+Ui.S(8);
                            Check("table UI default time column fits six decimals at measured DPI "+scale,
                                grid.Columns[PatternGrid.TimeColumn].Width>=required,"width="+grid.Columns[PatternGrid.TimeColumn].Width+" required="+required);
                        }

                        int commits=0;grid.CommitStarting+=delegate{commits++;};
                        int x=value.Left+value.Width/2,y=cell.Top+cell.Height/2;
                        TableUiMessage(grid,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                        Check("table UI first click selects without editing "+scale,
                            grid.CurrentCell==grid.Rows[0].Cells[1]&&commits==0,"");
                        Rectangle selectedInk;
                        using(var bitmap=TableUiBitmap(grid))selectedInk=TableUiInk(bitmap,probe,150);
                        Check("table UI initial and slider digits have identical ink "+scale,
                            !initialInk.IsEmpty&&initialInk==selectedInk,initialInk+" / "+selectedInk);

                        // The right edge of the enlarged visible value area still opens precise input.
                        TableUiMessage(grid,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,value.Right-2,y,0));
                        var inline=(TextBox)typeof(PatternGrid).GetField("_inline",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(grid);
                        Check("table UI value hit matches paint and selects the entire exact initial value "+scale,
                            inline!=null&&inline.Visible&&inline.Text=="0.125000"&&inline.SelectionLength==8&&
                            ReferenceEquals(inline.Font,InputStyle.BoxFont)&&inline.BorderStyle==BorderStyle.None&&
                            inline.BackColor==grid.Rows[0].Cells[1].InheritedStyle.SelectionBackColor&&
                            !inline.AutoSize&&value.Contains(inline.Bounds),inline==null?"no editor":inline.Bounds.ToString());
                        inline.SelectionStart=inline.TextLength;inline.SelectionLength=0;
                        Rectangle editingInk;
                        using(var bitmap=TableUiBitmap(grid))editingInk=TableUiInk(bitmap,probe,150);
                        Check("table UI exact editor preserves numeric x and ink size "+scale,
                            !editingInk.IsEmpty&&Math.Abs(editingInk.Left-initialInk.Left)<=1&&
                            Math.Abs(editingInk.Width-initialInk.Width)<=1&&Math.Abs(editingInk.Height-initialInk.Height)<=1,
                            initialInk+" / "+editingInk);
                        Check("table UI exact editor baseline remains aligned "+scale,
                            Math.Abs(editingInk.Top-initialInk.Top)<=1,initialInk+" / "+editingInk);
                        var activeCell=grid.CurrentCell;
                        foreach(Keys key in new[]{Keys.Left,Keys.Right,Keys.Up,Keys.Down,Keys.Home,Keys.End,
                            Keys.Shift|Keys.Left,Keys.Shift|Keys.Right,Keys.Back,Keys.Delete,Keys.Control|Keys.A,
                            Keys.D0,Keys.D2,Keys.OemPeriod})
                        {
                            object[] command={Message.Create(grid.Handle,0x0100,IntPtr.Zero,IntPtr.Zero),key};
                            bool commandHandled=(bool)typeof(PatternGrid).GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(grid,command);
                            bool dialogHandled=(bool)typeof(PatternGrid).GetMethod("ProcessDialogKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(grid,new object[]{key});
                            Check("table UI text navigation never moves the underlying cell "+scale+" "+key,
                                !commandHandled&&!dialogHandled&&grid.CurrentCell==activeCell&&grid.IsInlineEditing,"");
                        }
                        inline.SelectionStart=3;inline.SelectionLength=0;
                        TableUiNativeKey(inline,Keys.Right);
                        Check("table UI posted native Right moves the text caret only "+scale,
                            inline.SelectionStart==4&&grid.CurrentCell==activeCell&&grid.IsInlineEditing,"caret="+inline.SelectionStart);
                        TableUiNativeKey(inline,Keys.Home);
                        Check("table UI native Home stays inside the exact value "+scale,
                            inline.SelectionStart==0&&grid.CurrentCell==activeCell,"");
                        TableUiNativeKey(inline,Keys.End);
                        Check("table UI native End stays inside the exact value "+scale,
                            inline.SelectionStart==inline.TextLength&&grid.CurrentCell==activeCell,"");
                        inline.SelectionStart=3;inline.SelectionLength=2;
                        TableUiPostMessage(inline.Handle,0x0102,new IntPtr(8),IntPtr.Zero);Application.DoEvents();
                        Check("table UI native backspace edits only the textbox selection "+scale,
                            inline.Text=="0.1000"&&grid.CurrentCell==activeCell&&Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.125000",inline.Text);
                        // Deliver each character once. Key command routing is checked above;
                        // physical key translation is covered by the visible-window evidence.
                        inline.SelectAll();TableUiPostMessage(inline.Handle,0x0102,new IntPtr('0'),IntPtr.Zero);Application.DoEvents();
                        Check("table UI native first zero never opens a competing grid editor "+scale,
                            inline.Text=="0"&&inline.Focused&&grid.IsInlineEditing&&!grid.IsCurrentCellInEditMode&&grid.CurrentCell==activeCell,inline.Text);
                        TableUiPostMessage(inline.Handle,0x0102,new IntPtr('0'),IntPtr.Zero);Application.DoEvents();
                        Check("table UI native second zero keeps exact input focused "+scale,
                            inline.Text=="00"&&inline.Focused&&grid.IsInlineEditing&&Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.125000",inline.Text);
                        TableUiPostMessage(inline.Handle,0x0102,new IntPtr('.'),IntPtr.Zero);Application.DoEvents();
                        Check("table UI native decimal point stays in exact input "+scale,
                            inline.Text=="00."&&inline.Focused&&grid.CurrentCell==activeCell,inline.Text);
                        inline.Text="bad";grid.CancelInline();
                        Check("table UI cancel leaves precise value and undo untouched "+scale,
                            Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.125000"&&commits==0,"");

                        int changes=0;grid.ValueChanged+=delegate{changes++;};
                        grid.OpenInline(0,1);TableUiMessage(grid,"ProcessDialogKey",Keys.Enter);
                        Check("table UI unchanged Enter preserves raw decimals without undo or change events "+scale,
                            Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.125000"&&commits==0&&changes==0,"");
                        grid.OpenInline(0,1);host.ActiveControl=grid;grid.Focus();Application.DoEvents();
                        Rectangle afterFocusInk;
                        using(var bitmap=TableUiBitmap(grid))afterFocusInk=TableUiInk(bitmap,probe,150);
                        Check("table UI unchanged focus loss preserves value and visible digits "+scale,
                            !grid.IsInlineEditing&&Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.125000"&&commits==0&&changes==0&&
                            initialInk==afterFocusInk,initialInk+" / "+afterFocusInk);
                        grid.Rows[0].Cells[1].Value="0.123456";
                        grid.OpenInline(0,1);TableUiMessage(grid,"ProcessDialogKey",Keys.Enter);
                        Check("table UI visiting a six-decimal length never rounds it to SV precision "+scale,
                            Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.123456"&&commits==0&&changes==0,"");
                        grid.OpenInline(0,1);inline.Text="0.234567";grid.CommitInline();
                        Check("table UI changed length commits at its established six-decimal precision "+scale,
                            Convert.ToString(grid.Rows[0].Cells[1].Value)=="0.234567"&&commits==1&&changes==1,"");

                        grid.OpenInline(0,2);inline.Text="1.2345";
                        TableUiMessage(grid,"ProcessDialogKey",Keys.Enter);
                        Check("table UI exact commit keeps four SV decimals and one undo boundary "+scale,
                            Convert.ToString(grid.Rows[0].Cells[2].Value)=="1.2345"&&commits==2,"");
                        grid.OpenInline(0,2);inline.Text="not-a-number";grid.CommitInline();
                        Check("table UI invalid exact input preserves existing value "+scale,
                            Convert.ToString(grid.Rows[0].Cells[2].Value)=="1.2345","");

                        grid.CurrentCell=grid.Rows[0].Cells[1];grid.ClearSelection();grid.Rows[0].Cells[1].Selected=true;
                        Rectangle bar=Rectangle.FromLTRB(value.Right,cell.Top,cell.Right,cell.Bottom);
                        TableUiMessage(grid,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,bar.Left+Ui.S(8),y,0));
                        TableUiMessage(grid,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,bar.Right-Ui.S(12),y,0));
                        TableUiMessage(grid,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,bar.Right-Ui.S(12),y,0));
                        double dragged=double.Parse(Convert.ToString(grid.Rows[0].Cells[1].Value),System.Globalization.CultureInfo.InvariantCulture);
                        Check("table UI visible track still maps to permitted length endpoint "+scale,
                            Math.Abs(dragged-.625)<.00001&&!grid.Capture,"value="+dragged);

                        string before=Convert.ToString(grid.Rows[0].Cells[2].Value);
                        grid.SetBatchRange(-.25,.25);grid.SetBatchMode(true);
                        var batch=(TextBox)typeof(PatternGrid).GetField("_batchBox",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(grid);
                        int batches=0;double applied=0;grid.BatchCommit+=delegate(double delta){batches++;applied=delta;};
                        batch.Text="0.1250";
                        TableUiMessage(batch,"OnKeyDown",new KeyEventArgs(Keys.Enter));
                        Check("table UI batch header retains preview/commit separation "+scale,
                            batches==1&&Math.Abs(applied-.125)<1e-9&&Convert.ToString(grid.Rows[0].Cells[2].Value)==before&&
                            ReferenceEquals(batch.Font,InputStyle.BoxFont)&&batch.Height<=grid.ColumnHeadersHeight,"");
                        grid.SetBatchMode(false);
                        grid.CurrentCell=grid.Rows[0].Cells[1];grid.OpenInline(0,1);
                        TableUiMessage(inline,"OnLostFocus",EventArgs.Empty);
                        Rectangle nextCell=grid.CellRect(2,1),nextValue=PatternTableVisuals.NumberArea(nextCell);
                        var nextClick=new MouseEventArgs(MouseButtons.Left,1,nextValue.Left+nextValue.Width/2,nextCell.Top+nextCell.Height/2,0);
                        TableUiMessage(grid,"OnMouseDown",nextClick);
                        TableUiMessage(grid,"OnMouseDown",nextClick);Application.DoEvents();
                        Check("table UI focus commit never consumes the following cell editor "+scale,
                            grid.IsInlineEditing&&inline.Text=="0.7500"&&Convert.ToString(grid.Rows[1].Cells[2].Value)=="0.7500",inline.Text);
                        grid.CancelInline();
                        int wideTime=grid.Columns[PatternGrid.TimeColumn].Width;
                        host.ClientSize=new Size(Ui.S(450),host.ClientSize.Height);Application.DoEvents();
                        Check("table UI extremely narrow time column yields space without changing read-only semantics "+scale,
                            grid.Columns[PatternGrid.TimeColumn].Width<wideTime&&grid.Columns[PatternGrid.TimeColumn].Width>=Ui.S(24)&&
                            grid.Columns[PatternGrid.TimeColumn].ReadOnly,"");
                    }

                    using(var host=new PatternTableTestHost {
                        Font=Ui.UiFont,AutoScaleMode=AutoScaleMode.None,ShowInTaskbar=false,
                        StartPosition=FormStartPosition.Manual,Location=new Point(-14000,-11000),
                        ClientSize=new Size(Ui.S(720),Ui.S(170))
                    })
                    using(var map=new MappingGrid {Dock=DockStyle.Fill})
                    {
                        host.Controls.Add(map);Ui.Apply(host);host.Show();
                        var row=new MapRow {SourceTable="数据表 1",SourceRow="123",SrcLen="0.125",SrcSv="1.25"};
                        row.Outs.Add(new[]{.125,1.25});row.Outs.Add(new[]{.25,.75});
                        map.Model.Clear();map.Model.Add(row);map.Rebuild();Application.DoEvents();
                        using(var bitmap=TableUiBitmap(map))
                        {
                            Rectangle header=map.GetCellDisplayRectangle(MappingGrid.ColSource,-1,false);
                            Check("table UI mapping uses matching flat header frame "+scale,
                                bitmap.GetPixel(header.Left+5,header.Top).ToArgb()==Ui.Border.ToArgb()&&
                                bitmap.GetPixel(header.Left+5,header.Bottom-1).ToArgb()==Ui.Border.ToArgb(),header.ToString());
                        }
                        map.OpenInline(0);
                        var editor=(TextBox)typeof(MappingGrid).GetField("_inline",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(map);
                        Check("table UI mapping keeps its source-row exact editor contract "+scale,
                            editor.Text=="123"&&editor.SelectionLength==3&&editor.TextAlign==HorizontalAlignment.Left&&
                            ReferenceEquals(editor.Font,InputStyle.BoxFont),"");
                        editor.Text="456";map.CancelInline();
                        Check("table UI mapping cancel retains complete multi-output logical block "+scale,
                            row.SourceRow=="123"&&row.Count==2&&row.Outs.Count==2,"");
                    }
                }
            }
            catch(Exception ex)
            {
                Check("table UI production controls",false,ex.ToString());
            }
            finally {Ui.Scale=oldScale;}
        }
    }
}
