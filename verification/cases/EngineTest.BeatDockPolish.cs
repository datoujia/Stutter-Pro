using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags DockHidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static T DockField<T>(object owner, string field) { return (T)owner.GetType().GetField(field, DockHidden).GetValue(owner); }
        static void DockPump(int milliseconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(2); }
        }
        static bool DockHorizontalTiled(SidebarHost host)
        {
            int x = 0;
            foreach (var child in host.Items)
            {
                if (child.Left != x || child.Top != 0 || child.Width < 0) return false;
                x = child.Right + Ui.S(2);
            }
            return x-Ui.S(2) == host.ClientSize.Width;
        }

        static void TestBeatDockPolishLayout()
        {
            float previousScale = Ui.Scale;
            WorkspaceLayout previousLayout = GlobalSettings.Workspace;
            try
            {
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f })
                {
                    Ui.Scale = scale;
                    string tag = "dock polish " + scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    using (var window = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000,-20000),
                        AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(Ui.S(1000),Ui.S(260)) })
                    using (var host = new SidebarHost { Dock = DockStyle.Fill })
                    {
                        window.Controls.Add(host);
                        foreach (string key in new[] { "file", "effects", "tempo" }) host.Add(new SidebarChild(key,key));
                        host.UseHorizontalLayout(true); window.Show(); Application.DoEvents();
                        int changes = 0; host.LayoutChanged += delegate { changes++; };
                        var dragged = host.Find("file"); var neighbor = host.Find("effects");
                        int oldLeft = neighbor.Left;
                        host.DebugDragStart(dragged, Ui.S(5));
                        host.DebugDragMoveTo(host.Width-Ui.S(2));
                        Check(tag + " horizontal panel follows pointer before release", dragged.Left > 0 && host.IsDragging &&
                            string.Join(",",host.OrderKeys) == "file,effects,tempo" && changes == 0, dragged.Bounds.ToString());
                        // WinForms timers run through the message queue. Wait for the first visible
                        // movement while the drag is held, even when Windows delays the first tick.
                        var firstMove = System.Diagnostics.Stopwatch.StartNew();
                        while (neighbor.Left == oldLeft && host.IsDragging && firstMove.ElapsedMilliseconds < 1000)
                            DockPump(5);
                        Check(tag + " neighbors animate into the gap during drag", neighbor.Left < oldLeft && host.AnimTickCount > 0 &&
                            host.IsDragging && UiActivity.Busy, "neighbor=" + neighbor.Left + " old=" + oldLeft + " ticks=" + host.AnimTickCount);
                        host.DebugDragEnd(); WaitSidebarAnimation(host);
                        Check(tag + " release commits once and settles all widths", string.Join(",",host.OrderKeys) == "effects,tempo,file" &&
                            changes == 1 && !host.IsDragging && !host.AnimRunning && !UiActivity.Busy && DockHorizontalTiled(host), string.Join(",",host.OrderKeys));

                        foreach (string cancel in new[] { "escape", "right", "capture", "deactivate", "resize", "dock", "hide" })
                        {
                            host.UseHorizontalLayout(true); host.SetOrder(new[] { "file", "effects", "tempo" });
                            host.Visible = true; host.LayoutItems(); changes = 0;
                            dragged = host.Find("file");
                            host.DebugDragStart(dragged, Ui.S(5)); host.DebugDragMoveTo(host.Width-Ui.S(2)); DockPump(25);
                            if (cancel == "escape")
                            {
                                Message key = Message.Create(host.Handle, 0x0100, new IntPtr((int)Keys.Escape), IntPtr.Zero);
                                Check(tag + " Escape is consumed by the active drag", Application.FilterMessage(ref key), "");
                            }
                            else if (cancel == "right") RaiseMouse(dragged.HandleLabel, "OnMouseDown", new MouseEventArgs(MouseButtons.Right,1,2,2,0));
                            else if (cancel == "capture") host.DebugCancelDragByCaptureLoss();
                            else if (cancel == "deactivate") typeof(Form).GetMethod("OnDeactivate", DockHidden).Invoke(window,new object[] { EventArgs.Empty });
                            else if (cancel == "resize") host.Width--;
                            else if (cancel == "dock") host.UseHorizontalLayout(false);
                            else host.Visible = false;
                            Check(tag + " cancellation restores order without saving: " + cancel,
                                !host.IsDragging && !host.AnimRunning && !UiActivity.Busy && !dragged.HandleLabel.Capture && changes == 0 &&
                                string.Join(",",host.OrderKeys) == "file,effects,tempo", "changes=" + changes);
                        }
                        host.Visible = true; host.UseHorizontalLayout(true); host.LayoutItems(); changes = 0;
                        dragged = host.Find("file");
                        Point grab = new Point(dragged.HandleLabel.Width/2,dragged.HandleLabel.Height/2);
                        RaiseMouse(dragged.HandleLabel,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,grab.X,grab.Y,0));
                        Point target = dragged.HandleLabel.PointToClient(host.PointToScreen(new Point(host.Width-Ui.S(2),grab.Y)));
                        RaiseMouse(dragged.HandleLabel,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,target.X,target.Y,0));
                        Check(tag + " production handle press and move capture the horizontal gesture",
                            host.IsDragging && dragged.HandleLabel.Capture && dragged.Left > 0 && changes == 0, dragged.Bounds.ToString());
                        RaiseMouse(dragged.HandleLabel,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,target.X,target.Y,0));
                        WaitSidebarAnimation(host);
                        Check(tag + " production handle release settles and clears capture",
                            !host.IsDragging && !dragged.HandleLabel.Capture && changes == 1 && DockHorizontalTiled(host), "changes=" + changes);
                    }

                    using (var form = new MainForm())
                    {
                        form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000,-20000);
                        form.EmbedBeatmapView(new BeatmapPreview()); form.SwitchView(MainForm.EditorView.Beatmap);
                        GlobalSettings.Workspace = new WorkspaceLayout();
                        form.Show(); Application.DoEvents();
                        foreach (WorkspaceDock mode in new[] { WorkspaceDock.Sides, WorkspaceDock.Bottom, WorkspaceDock.Hybrid })
                        {
                            typeof(MainForm).GetMethod("SwitchDock",DockHidden).Invoke(form,new object[] { mode });
                            var side = DockField<SidebarHost>(form,"_chartSidebar"); WaitSidebarAnimation(side);
                            var effects = side.Find("effects");
                            int[] dividers = DockField<int[]>(form,"_previewEffectColumnDividers");
                            Check(tag + " column dividers follow dock: " + mode,
                                dividers.Length == (mode == WorkspaceDock.Sides ? 0 : Math.Min(3, Math.Max(1, effects.ContentWidth / Ui.S(175))) - 1),
                                "dividers=" + dividers.Length + " width=" + effects.ContentWidth);
                            if (dividers.Length > 0)
                                using (var pixels = new Bitmap(effects.Rows.Width,effects.Rows.Height))
                                {
                                    effects.Rows.DrawToBitmap(pixels,effects.Rows.ClientRectangle);
                                    bool visible = true;
                                    foreach (int x in dividers) visible &= pixels.GetPixel(x,Ui.S(4)).ToArgb() == Color.FromArgb(45,52,58).ToArgb();
                                    Check(tag + " soft separator pixels stay in the gaps: " + mode,visible, "");
                                }
                            var button = DockField<Button>(form,"_pickRedLineButton");
                            int text = TextRenderer.MeasureText(button.Text,button.Font).Width;
                            Check(tag + " full red-line label fits actual button: " + mode,
                                button.Text == "选取红线" &&
                                button.Width >= text+Ui.S(10) && button.Right <= side.Find("tempo").ContentWidth,
                                "width=" + button.Width + " text=" + text);
                        }
                        var preview = DockField<BeatmapPreview>(form,"_beatmapPreview");
                        preview.LoadBeatmapText("osu file format v14\r\n[General]\r\nMode:3\r\n[Difficulty]\r\nCircleSize:4\r\n[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n[HitObjects]\r\n64,192,1000,1,0,0:0:0:0:\r\n");
                        typeof(MainForm).GetMethod("UpdatePreviewEffectEnabledState",DockHidden).Invoke(form,null);
                        var checks = DockField<CheckBox[]>(form,"_previewChecks");
                        var sliders = DockField<TrackBar[]>(form,"_previewSliders");
                        bool body = checks[1].Checked; int opacity = sliders[1].Value;
                        checks[0].Checked = false;
                        Check(tag + " column decoration preserves parent layer gating", !checks[1].Enabled && !sliders[1].Enabled &&
                            checks[1].Checked == body && sliders[1].Value == opacity,"body=" + checks[1].Checked);
                        checks[0].Checked = true;
                        Check(tag + " parent layer restores child controls", checks[1].Enabled && sliders[1].Enabled &&
                            checks[1].Checked == body && sliders[1].Value == opacity,"");
                    }
                }
            }
            catch(Exception ex) { Check("dock polish layout",false,ex.ToString()); }
            finally { Ui.Scale = previousScale; GlobalSettings.Workspace = previousLayout; UiActivity.Busy = false; }
        }

        static void TestMappingBranchHitAreas()
        {
            float previousScale = Ui.Scale;
            try
            {
                foreach (float scale in new[] { 1f,1.25f,1.5f,1.75f })
                foreach (MappingRowKind kind in new[] { MappingRowKind.OrdinarySection,MappingRowKind.CompositeSection,
                    MappingRowKind.SpecialGroup,MappingRowKind.PatternGroup,MappingRowKind.Subgroup,MappingRowKind.CompositeGroup })
                using (var panel = new MappingManagerPanel())
                {
                    Ui.Scale = scale; panel.Size = new Size(Ui.S(320),Ui.S(280)); panel.CreateControl();
                    string tag = "mapping branch " + scale + " " + kind;
                    var row = new MappingManagerRow("root",kind,"展开标题") { Eye = MappingEyeState.Open };
                    row.Children.Add(new MappingManagerRow("leaf",MappingRowKind.Mapping,"100-200") { Eye = MappingEyeState.Open });
                    panel.SetRows(new[] { row },"test");
                    int expanded = 0, activated = 0, actions = 0, opened = 0;
                    panel.ExpansionChanged += delegate { expanded++; };
                    panel.RowActivated += delegate { activated++; };
                    panel.RowActionRequested += delegate { actions++; };
                    panel.PatternOpened += delegate { opened++; };
                    var entries = DockField<IDictionary>(panel,"_entries"); object entry = entries["root"];
                    Rectangle bounds = (Rectangle)typeof(MappingManagerPanel).GetMethod("RowBounds",DockHidden).Invoke(panel,new object[] { 0 });
                    Point blank = new Point(bounds.Left+1,bounds.Top+bounds.Height/2);
                    ClickDockRow(panel,blank);
                    Check(tag + " left indentation toggles exactly once",expanded == 1 && actions == 0,"expanded=" + expanded);
                    Point title = new Point(bounds.Left+Ui.S(60),blank.Y);
                    ClickDockRow(panel,title);
                    int expectedExpandCount = 1;
                    Check(tag + " title activates without toggling expansion",expanded == expectedExpandCount && actions == 0 && activated == 1,
                        "expanded=" + expanded + " activated=" + activated);
                    if (kind == MappingRowKind.PatternGroup)
                    {
                        panel.PressRow(title, 2, Keys.None);
                        RaiseMouse(panel, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 2, title.X, title.Y, 0));
                        Check(tag + " double click opens from text only", opened == 1 && expanded == 1 && activated == 1, "");
                    }
                    bool hasFolderIcon = kind == MappingRowKind.PatternGroup || kind == MappingRowKind.Subgroup || kind == MappingRowKind.CompositeGroup;
                    Point icon = new Point(bounds.Left + Ui.S(hasFolderIcon ? 28 : 12), blank.Y);
                    ClickDockRow(panel, icon);
                    expectedExpandCount++;
                    Check(tag + " icon changes expansion only", expanded == expectedExpandCount && activated == 1, "");
                    MappingRowAction[] available = (MappingRowAction[])typeof(MappingManagerPanel).GetMethod("ActionsFor",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[] { row });
                    foreach (int index in SequenceIndices(available.Length))
                    {
                        Rectangle button = (Rectangle)typeof(MappingManagerPanel).GetMethod("ActionBounds",BindingFlags.NonPublic|BindingFlags.Static)
                            .Invoke(null,new object[] { bounds,index,available.Length });
                        int before = actions;
                        ClickDockRow(panel,new Point(button.Left+button.Width/2,blank.Y));
                        Check(tag + " action owns its hit area: " + available[index], actions == before+1 && expanded == expectedExpandCount,"actions=" + actions);
                    }
                    int savedExpanded = expanded;
                    panel.PressRow(title,1,Keys.None);
                    RaiseMouse(panel,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,title.X,-1,0));
                    Check(tag + " releasing outside cancels title activation",expanded == savedExpanded && !panel.Capture,"");
                    panel.PressRow(title,1,Keys.None); panel.Capture = false;
                    RaiseMouse(panel,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,title.X,title.Y,0));
                    Check(tag + " losing capture cancels title activation",expanded == savedExpanded,"");
                }
            }
            catch(Exception ex) { Check("mapping branch hit areas",false,ex.ToString()); }
            finally { Ui.Scale = previousScale; }
        }
        static IEnumerable<int> SequenceIndices(int count) { for(int i=0;i<count;i++) yield return i; }
        static void ClickDockRow(MappingManagerPanel panel,Point point)
        {
            panel.PressRow(point,1,Keys.None);
            RaiseMouse(panel,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0));
        }
    }
}
