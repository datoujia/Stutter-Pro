using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const uint T297WM_KEYDOWN = 0x0100;
        const uint T297WM_KEYUP = 0x0101;
        const uint T297WM_CLOSE = 0x0010;
        // T297/04B-C：真实 MainForm/BP 右键菜单 -> 真实 SvBarTimeDialog 生产路径。
        sealed class T297Ctx
        {
            public MainForm Mf;
            public Doc Project;
            public BeatmapDoc Doc;
            public BeatmapPreview Pv;
            public MainFormPatternPainter Prod;
            public SvTrackHost Host;
            public BeatmapEditUndo Undo;
        }

        sealed class T297DlgResult
        {
            public bool Seen;
            public bool ActionDone;
            public string Error = "";
            public bool StylesOk;
            public bool FocusOk;
            public bool TabOk;
            public bool EnterHandled;
            public bool LabelsOk;
            public bool ErrorFocusStart;
            public bool ErrorFocusEnd;
            public bool ErrorSelectStart;
            public bool ErrorSelectEnd;
            public int Dpi;
            public bool OkEnabled = true;
            public string InitialStart = "";
            public string InitialEnd = "";
            public string HintAfter = "";
            public bool Committed;
            public string DialogResultText = "";
            public bool EscClosed;
            public bool XClosed;
            public bool EnterClosed;
            public bool DialogClosed;
            public bool FallbackClosed;
            public bool XAction;
            public bool EscAction;
            public bool StepDeadlineHit;
            public string StepDeadline = "";
            public bool FallbackUsed;
            public int StepMs;
            public SvBarTimeDialog Dialog;
        }

        sealed class T297DlgDriver
        {
            const int StepDeadlineMs = 2000;
            readonly Action<SvBarTimeDialog, T297DlgResult> _action;
            readonly T297DlgResult _result = new T297DlgResult();
            System.Windows.Forms.Timer _timer;
            System.Diagnostics.Stopwatch _findStarted;
            System.Diagnostics.Stopwatch _closeStarted;
            bool _actionRunning;

            public T297DlgDriver(Action<SvBarTimeDialog, T297DlgResult> action) { _action = action; }
            public T297DlgResult Result { get { return _result; } }

            public void Start()
            {
                _findStarted = System.Diagnostics.Stopwatch.StartNew();
                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 25;
                _timer.Tick += delegate
                {
                    if (!_result.ActionDone)
                    {
                        if (_actionRunning) return;
                        SvBarTimeDialog found = null;
                        try
                        {
                            foreach (Form f in Application.OpenForms)
                            {
                                SvBarTimeDialog d = f as SvBarTimeDialog;
                                if (d != null && d.IsHandleCreated && d.Visible) { found = d; break; }
                            }
                        }
                        catch { }
                        if (found == null)
                        {
                            if (_findStarted != null && _findStarted.ElapsedMilliseconds > StepDeadlineMs)
                            {
                                _result.StepDeadlineHit = true;
                                _result.StepDeadline = "dialog_not_found";
                                _result.StepMs = (int)_findStarted.ElapsedMilliseconds;
                                _result.Error = "step_deadline dialog_not_found " + _result.StepMs + "ms";
                                _timer.Stop();
                            }
                            return;
                        }
                        // Stop the timer while the action runs: actions may pump
                        // Application.DoEvents; a live timer here would re-enter this
                        // tick/action and recurse. Restart it once for close observation.
                        _timer.Stop();
                        _actionRunning = true;
                        _result.Dialog = found;
                        _result.Seen = true;
                        try { _action(found, _result); }
                        catch (Exception ex)
                        {
                            _result.Error = "action: " + ex.GetType().Name + ": " + ex.Message;
                            _result.StepDeadlineHit = true;
                            _result.StepDeadline = "action_exception";
                            _result.StepMs = (int)(_findStarted == null ? 0 : _findStarted.ElapsedMilliseconds);
                            try { found.Close(); } catch { }
                        }
                        finally
                        {
                            _actionRunning = false;
                            _result.ActionDone = true;
                            _closeStarted = System.Diagnostics.Stopwatch.StartNew();
                            _timer.Start();
                        }
                        return;
                    }

                    // Action returned. The successful/canceled path must close naturally;
                    // if it stays open past the step deadline, record the deadline and only
                    // then test-close this fixture dialog. This cannot rescue a genuinely
                    // dead UI thread; the parent runner's total deadline remains outer bound.
                    SvBarTimeDialog dialog = _result.Dialog;
                    if (dialog == null) { _timer.Stop(); return; }
                    if (!dialog.Visible || dialog.IsDisposed) { _timer.Stop(); return; }
                    if (_closeStarted != null && _closeStarted.ElapsedMilliseconds > StepDeadlineMs)
                    {
                        _result.StepDeadlineHit = true;
                        _result.StepDeadline = "dialog_not_closed";
                        _result.StepMs = (int)_closeStarted.ElapsedMilliseconds;
                        _result.FallbackUsed = true;
                        _result.Error = "step_deadline dialog_not_closed " + _result.StepMs + "ms";
                        try { dialog.Close(); } catch { }
                        _timer.Stop();
                    }
                };
                _timer.Start();
            }

            public void Stop()
            {
                if (_timer == null) return;
                try { _timer.Stop(); _timer.Dispose(); } catch { }
                _timer = null;
                if (string.IsNullOrEmpty(_result.Error) && !_result.Seen && !_result.StepDeadlineHit)
                    _result.Error = "time dialog not found";
            }
        }

        static T297Ctx T297CreateContext(string fixtureFile)
        {
            string sample = SampleChartPath;
            string fixturePath = Path.Combine(FixtureRoot, "projects", fixtureFile);
            if (!File.Exists(fixturePath)) { Check("T297 fixture exists", false, fixturePath); return null; }
            MainForm mf = new MainForm();
            try
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);
                mf.MinimumSize = Size.Empty;
                mf.Show();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                mf.LoadBeatmapFile(sample);
                Application.DoEvents();
                Doc fx = ProjectFile.Load(fixturePath);
                Doc project = mf.SvTrackProject;
                BeatmapDoc doc = mf.CurrentBeatmapDoc();
                if (fx == null || project == null || doc == null) { Check("T297 setup", false, ""); return null; }
                project.Sheets.AddRange(fx.Sheets);
                doc.SvLayers = fx.Beatmaps[0].SvLayers;
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                project.Dirty = false;
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                if (pv == null || prod == null || host == null || undo == null) { Check("T297 host", false, ""); return null; }
                Paint(pv);
                return new T297Ctx { Mf = mf, Project = project, Doc = doc, Pv = pv, Prod = prod, Host = host, Undo = undo };
            }
            catch (Exception ex)
            {
                Check("T297 setup exception", false, ex.GetType().Name + ": " + ex.Message);
                try { mf.Dispose(); } catch { }
                return null;
            }
        }

        static void T297Cleanup(T297Ctx c)
        {
            if (c == null || c.Mf == null) return;
            if (!c.Mf.IsDisposed)
            {
                try { T295SafeCleanupMainForm(c.Mf, "T297"); }
                catch { try { c.Mf.Dispose(); } catch { } }
            }
            c.Mf = null;
        }

        static SvBarData T297Bar(T297Ctx c, string id)
        {
            if (c == null || c.Doc == null || c.Doc.SvLayers == null) return null;
            foreach (SvLayerData l in c.Doc.SvLayers)
            {
                if (l == null || l.Bars == null) continue;
                foreach (SvBarData b in l.Bars)
                    if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) return b;
            }
            return null;
        }

        static SvRuleKind T297EffectiveRule(BeatmapDoc doc, SvBarData bar)
        {
            if (bar == null) return SvRuleKind.Restore;
            if (bar.RuleOverride.HasValue) return bar.RuleOverride.Value;
            if (doc != null && doc.SvLayers != null)
            {
                foreach (SvLayerData l in doc.SvLayers)
                    if (l != null && string.Equals(l.Id, bar.LayerId, StringComparison.Ordinal)) return l.DefaultRule;
            }
            return SvRuleKind.Restore;
        }

        static SvLayerData T297Layer(T297Ctx c, string id)
        {
            if (c == null || c.Doc == null || c.Doc.SvLayers == null) return null;
            foreach (SvLayerData l in c.Doc.SvLayers)
                if (l != null && string.Equals(l.Id, id, StringComparison.Ordinal)) return l;
            return null;
        }

        static ToolStripMenuItem T297OpenTimeMenu(T297Ctx c, string barId, out bool selected)
        {
            selected = false;
            if (c == null) return null;
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            Paint(c.Pv);
            PreviewBarSnapshot b = FindBar(c.Prod.LastGeometry, barId);
            if (b == null) return null;
            int x = b.Rect.Left + b.Rect.Width / 2;
            int y = b.Rect.Top + Math.Max(2, b.Rect.Height / 2);
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            Application.DoEvents();
            selected = c.Prod.SelectedBarId == barId;
            ToolStripMenuItem item = null;
            foreach (ToolStripItem it in c.Host.SourceMenuForHost.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.Text.IndexOf("精确编辑开始/结束时间", StringComparison.Ordinal) >= 0) { item = mi; break; }
            }
            return item;
        }

        static T297DlgResult T297RunDialog(T297Ctx c, string barId, Action<SvBarTimeDialog, T297DlgResult> action,
            out bool menuSelected, out bool itemEnabled)
        {
            menuSelected = false;
            itemEnabled = false;
            ToolStripMenuItem item = T297OpenTimeMenu(c, barId, out menuSelected);
            if (item == null) { var f = new T297DlgResult(); f.Error = "time menu item missing"; return f; }
            itemEnabled = item.Enabled;
            if (!item.Enabled) { var f = new T297DlgResult(); f.Error = "time menu item disabled"; return f; }
            T297DlgDriver driver = new T297DlgDriver(action);
            driver.Start();
            try { item.PerformClick(); } catch (Exception ex) { driver.Result.Error = "menu click: " + ex.Message; }
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (!driver.Result.StepDeadlineHit && deadline.ElapsedMilliseconds < 4500 &&
                (!driver.Result.ActionDone || (driver.Result.Dialog != null && driver.Result.Dialog.Visible)))
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            driver.Stop();
            if (driver.Result.Seen)
            {
                SvBarTimeDialog dlg = driver.Result.Dialog;
                if (dlg != null)
                {
                    driver.Result.Committed = dlg.Committed;
                    try { driver.Result.DialogResultText = dlg.DialogResult.ToString(); } catch { }
                    if (!dlg.IsDisposed && T297Hint(dlg) != null) driver.Result.HintAfter = T297Hint(dlg).Text;
                }
                bool closed = dlg == null || dlg.IsDisposed || !dlg.Visible;
                driver.Result.DialogClosed = closed;
                if (driver.Result.EnterHandled)
                    driver.Result.EnterClosed = driver.Result.Committed && closed;
                if (driver.Result.XAction) driver.Result.XClosed = closed;
                if (driver.Result.EscAction) driver.Result.EscClosed = closed;
                Console.WriteLine("T297 dialog returned: committed=" + driver.Result.Committed
                    + " closed=" + closed + " enterClosed=" + driver.Result.EnterClosed
                    + " stepDeadline=" + driver.Result.StepDeadlineHit + "/" + driver.Result.StepDeadline
                    + " stepMs=" + driver.Result.StepMs + " fallbackUsed=" + driver.Result.FallbackUsed
                    + " fallbackClosed=" + driver.Result.FallbackClosed
                    + " result=" + driver.Result.DialogResultText + " hint=" + driver.Result.HintAfter);
            }
            return driver.Result;
        }

        static TextBox T297Box(SvBarTimeDialog d, string field)
        {
            return (TextBox)Field(d, field, BindingFlags.Instance | BindingFlags.NonPublic);
        }

        static Button T297Button(SvBarTimeDialog d, string field)
        {
            return (Button)Field(d, field, BindingFlags.Instance | BindingFlags.NonPublic);
        }

        static Label T297Hint(SvBarTimeDialog d)
        {
            return (Label)Field(d, "_hint", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        static bool T297DialogStyles(TextBox box)
        {
            return box != null && ReferenceEquals(box.Font, InputStyle.BoxFont)
                && !box.AutoSize && box.BorderStyle == BorderStyle.FixedSingle
                && box.Height == InputStyle.BoxHeight;
        }

        static bool T297PostKey(Form d, Keys key)
        {
            if (d == null || !d.IsHandleCreated) return false;
            try
            {
                PostMessage(d.Handle, T297WM_KEYDOWN, (IntPtr)(int)key, IntPtr.Zero);
                PostMessage(d.Handle, T297WM_KEYUP, (IntPtr)(int)key, IntPtr.Zero);
                return true;
            }
            catch { return false; }
        }

        static bool T297WaitClosed(Form d, int timeoutMs)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Application.DoEvents();
                if (!d.Visible || d.IsDisposed) return true;
                Thread.Sleep(10);
            }
            return false;
        }

        static void T297SetTimes(SvBarTimeDialog d, double start, double end)
        {
            T297Box(d, "_startBox").Text = start.ToString("R", CultureInfo.InvariantCulture);
            T297Box(d, "_endBox").Text = end.ToString("R", CultureInfo.InvariantCulture);
        }

        static void T297ActionCancel(SvBarTimeDialog d, T297DlgResult r)
        {
            T297Button(d, "_cancel").PerformClick();
            // No test wait/close: driver observes the real product close within 2s.
        }

        static void T297ActionNoChange(SvBarTimeDialog d, T297DlgResult r)
        {
            Button ok = T297Button(d, "_ok");
            r.OkEnabled = ok != null && ok.Enabled;
            if (ok != null) ok.PerformClick();
            // No test wait/close: driver observes the real product close within 2s.
        }

        static void T297ActionCloseX(SvBarTimeDialog d, T297DlgResult r)
        {
            r.XAction = true;
            if (d.IsHandleCreated) PostMessage(d.Handle, T297WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            // No test wait/close: driver observes the real product WM_CLOSE result.
        }

        static void T297ActionEsc(SvBarTimeDialog d, T297DlgResult r)
        {
            r.EscAction = true;
            TextBox s = T297Box(d, "_startBox");
            s.Focus();
            T297PostKey(d, Keys.Escape);
            // No test wait/close: driver observes the real product Esc close.
        }

        static void T297ActionFaultNoClose(SvBarTimeDialog d, T297DlgResult r)
        {
            // Deliberate test-only fault: action succeeds in reaching real controls
            // but leaves the dialog open, so the driver step deadline must fail and
            // then close only this fixture dialog.
            r.HintAfter = T297Hint(d) == null ? "" : T297Hint(d).Text;
        }

        static void T297ActionInvalid(SvBarTimeDialog d, T297DlgResult r, string startText, string endText)
        {
            TextBox s = T297Box(d, "_startBox");
            TextBox e = T297Box(d, "_endBox");
            s.Text = startText;
            e.Text = endText;
            Application.DoEvents();
            // Real disabled OK click plus real Enter WM: if AcceptButton is usable,
            // the production TryCommit -> FocusErrorBox path runs.
            Button ok = T297Button(d, "_ok");
            if (ok != null) ok.PerformClick();
            T297PostKey(d, Keys.Enter);
            for (int i = 0; i < 50; i++) { Application.DoEvents(); Thread.Sleep(10); }
            r.OkEnabled = ok != null && ok.Enabled;
            r.HintAfter = T297Hint(d) == null ? "" : T297Hint(d).Text;
            r.ErrorFocusStart = d.ActiveControl == s;
            r.ErrorFocusEnd = d.ActiveControl == e;
            r.ErrorSelectStart = s.SelectionLength == s.Text.Length;
            r.ErrorSelectEnd = e.SelectionLength == e.Text.Length;
            T297ActionCancel(d, r);
        }

        static void T297ActionMutateThenOk(SvBarTimeDialog d, T297DlgResult r, T297Ctx c,
            Action<T297Ctx> mutate, double start, double end)
        {
            try { mutate(c); } catch (Exception ex) { r.Error = "mutate: " + ex.Message; }
            T297SetTimes(d, start, end);
            Application.DoEvents();
            Button ok = T297Button(d, "_ok");
            r.OkEnabled = ok != null && ok.Enabled;
            if (ok != null) ok.PerformClick();
            r.Committed = d.Committed;
            r.HintAfter = T297Hint(d) == null ? "" : T297Hint(d).Text;
            if (d.Visible) T297ActionCancel(d, r);
        }

        static bool T297ProcessDialogKey(Form d, Keys key)
        {
            try
            {
                MethodInfo m = typeof(Form).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic);
                if (m == null) return false;
                object[] args = new object[] { key };
                return (bool)m.Invoke(d, args);
            }
            catch { return false; }
        }

        static void T297FillAction(SvBarTimeDialog d, T297DlgResult r, double start, double end)
        {
            TextBox s = T297Box(d, "_startBox");
            TextBox e = T297Box(d, "_endBox");
            r.StylesOk = T297DialogStyles(s) && T297DialogStyles(e);
            r.InitialStart = s.Text;
            r.InitialEnd = e.Text;
            for (int i = 0; i < 20 && (d.ActiveControl != s || s.SelectionLength != s.Text.Length); i++)
            { Application.DoEvents(); Thread.Sleep(5); }
            r.FocusOk = d.ActiveControl == s && s.SelectionLength == s.Text.Length;
            d.Activate();
            s.Focus();
            bool tabPosted = T297PostKey(d, Keys.Tab);
            for (int i = 0; i < 40 && d.ActiveControl != e; i++) { Application.DoEvents(); Thread.Sleep(5); }
            r.TabOk = tabPosted && d.ActiveControl == e;
            s.Text = start.ToString("R", CultureInfo.InvariantCulture);
            e.Text = end.ToString("R", CultureInfo.InvariantCulture);
            Button ok = T297Button(d, "_ok");
            r.OkEnabled = ok != null && ok.Enabled;
            r.Dialog = d;
            try { r.Dpi = d.DeviceDpi; } catch { r.Dpi = 0; }
            r.LabelsOk = true;
            foreach (Control ctl in d.Controls)
            {
                Label lab = ctl as Label;
                if (lab == null) continue;
                if (lab.Bottom > d.ClientSize.Height || lab.Right > d.ClientSize.Width
                    || lab.PreferredHeight > lab.Height || lab.PreferredWidth > lab.Width)
                { r.LabelsOk = false; Console.WriteLine("Label: " + lab.Text + " bounds=" + lab.Bounds + " preferred=" + lab.PreferredSize + " client=" + d.ClientSize); }
            }
            bool enterPosted = T297PostKey(d, Keys.Enter);
            r.EnterHandled = enterPosted;
            for (int i = 0; i < 60 && !d.Committed && d.Visible; i++) { Application.DoEvents(); Thread.Sleep(5); }
            if (!d.Committed && d.Visible)
            {
                r.HintAfter = T297Hint(d) == null ? "" : T297Hint(d).Text;
                r.FallbackClosed = true;
                try { d.Close(); } catch { }
            }
            Console.WriteLine("T297 dialog action posted: ok=" + r.OkEnabled + " enterHandled=" + enterPosted
                + " labels=" + r.LabelsOk + " dpi=" + r.Dpi);
        }

        static void T297CheckResult(T297DlgResult r, string label)
        {
            Check("T297 " + label + " dialog reaches real control", r != null && r.Seen,
                r == null ? "null" : r.Error);
        }

        static void RunSection_74()
        {
            Console.WriteLine("---- 74. T297 precise SV bar time dialog ----");
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            try
            {
                // 1) menu actual + dialog standards + precise commit
                SvBarData bar = T297Bar(c, "bar-short-only");
                if (bar == null) { Check("T297 linked fixture", false, ""); return; }
                double oldStart = bar.StartMs, oldEnd = bar.EndMs;
                SvRuleKind oldRule = T297EffectiveRule(c.Doc, bar);
                string oldSource = bar.SourceSheetId;
                bool oldDetached = bar.Detached;
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                c.Project.Dirty = false;
                bool menuSel, itemEnabled;
                T297DlgResult r = T297RunDialog(c, bar.Id, delegate (SvBarTimeDialog d, T297DlgResult rr)
                {
                    T297FillAction(d, rr, 412.3456789, 987.654321);
                }, out menuSel, out itemEnabled);
                bar = T297Bar(c, "bar-short-only");
                Check("T297 menu actual selects bar + global item",
                    menuSel && itemEnabled && r.Seen, "selected=" + menuSel + " enabled=" + itemEnabled + " " + r.Error);
                Check("T297 dialog real TextBox standards",
                    r.StylesOk, "styles=" + r.StylesOk);
                Check("T297 dialog initial R precision",
                    r.InitialStart == oldStart.ToString("R", CultureInfo.InvariantCulture)
                    && r.InitialEnd == oldEnd.ToString("R", CultureInfo.InvariantCulture),
                    "start=" + r.InitialStart + "/" + oldStart.ToString("R", CultureInfo.InvariantCulture)
                    + " end=" + r.InitialEnd + "/" + oldEnd.ToString("R", CultureInfo.InvariantCulture));
                Check("T297 dialog focus/Tab real keys",
                    r.FocusOk && r.TabOk && r.OkEnabled, "focus=" + r.FocusOk + " tab=" + r.TabOk + " ok=" + r.OkEnabled);
                Check("T297 dialog labels unclipped at actual DPI", r.LabelsOk, "labels=" + r.LabelsOk + " dpi=" + r.Dpi);
                Check("T297 Enter key actually handled+closed+committed",
                    r.EnterHandled && r.EnterClosed && r.Committed && !r.FallbackClosed && r.DialogClosed
                    && !r.StepDeadlineHit && !r.FallbackUsed,
                    "enterHandled=" + r.EnterHandled + " enterClosed=" + r.EnterClosed
                    + " committed=" + r.Committed + " fallback=" + r.FallbackClosed + " closed=" + r.DialogClosed
                    + " step=" + r.StepDeadline + " fallbackUsed=" + r.FallbackUsed);
                Check("T297 precise commit exact/Dirty/Undo+1",
                    bar != null && Math.Abs(bar.StartMs - 412.3456789) < 1e-9
                    && Math.Abs(bar.EndMs - 987.654321) < 1e-9
                    && c.Project.Dirty && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    bar == null ? "null" : "start=" + bar.StartMs.ToString("R", CultureInfo.InvariantCulture)
                    + " end=" + bar.EndMs.ToString("R", CultureInfo.InvariantCulture)
                    + " dirty=" + c.Project.Dirty + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undo0);
                Check("T297 rule/source/detached preserved",
                    bar != null && T297EffectiveRule(c.Doc, bar) == oldRule && bar.SourceSheetId == oldSource
                    && bar.Detached == oldDetached,
                    bar == null ? "null" : "rule=" + T297EffectiveRule(c.Doc, bar) + "/" + oldRule
                    + " source=" + bar.SourceSheetId + "/" + oldSource + " detached=" + bar.Detached + "/" + oldDetached);
                string savePath = Path.Combine(Path.GetTempPath(), "t297_precise_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                Doc reopened = ProjectFile.Load(savePath);
                SvBarData rb = null;
                if (reopened != null && reopened.Beatmaps != null && reopened.Beatmaps.Count > 0)
                {
                    foreach (SvLayerData rl in reopened.Beatmaps[0].SvLayers)
                    {
                        if (rl == null || rl.Bars == null) continue;
                        foreach (SvBarData cand in rl.Bars)
                            if (cand != null && cand.Id == "bar-short-only") { rb = cand; break; }
                        if (rb != null) break;
                    }
                }
                Check("T297 save/reopen keeps precise times/rule/source",
                    rb != null && Math.Abs(rb.StartMs - 412.3456789) < 1e-9
                    && Math.Abs(rb.EndMs - 987.654321) < 1e-9
                    && T297EffectiveRule(reopened.Beatmaps[0], rb) == oldRule && rb.SourceSheetId == oldSource,
                    rb == null ? "reopened null" : "start=" + rb.StartMs.ToString("R", CultureInfo.InvariantCulture)
                    + " end=" + rb.EndMs.ToString("R", CultureInfo.InvariantCulture));
            }
            finally { T297Cleanup(c); }
            T297RunCommonCases();
        }

        static void T297RunCommonCases()
        {
            T297RunCancelInvalidCases();
            T297RunModelessApply();
            T297RunMissingDetachedCases();
            T297RunInvalidFixtureBoundary();
            T297RunOverlapCase();
            T297RunDriverFaults();
            T297RunStaleCases();
            T297RunUnsupportedCase();
        }

        static void T297RunModelessApply()
        {
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            const string id = "bar-short-only";
            try
            {
                int undo = c.Undo.Count(c.Project, c.Doc.Id);
                double original = T297Bar(c, id).StartMs;
                bool selected, enabled;
                T297DlgResult result = T297RunDialog(c, id, delegate(SvBarTimeDialog dialog, T297DlgResult step)
                {
                    Check("precise time editor is an owned modeless window above the live preview",
                        dialog.TopMost && !dialog.Modal && c.Mf.Enabled && c.Pv.Enabled && c.Mf.HasMappingEditor, "");
                    string error;
                    Check("precise time editor blocks unrelated commits and undo", !c.Mf.TryUndoBeatmapEdit()
                        && !c.Mf.TryCommitBeatmapEdit(c.Doc.Clone(c.Doc.Name), out error), "");
                    c.Pv.SeekMappingTime(660);
                    T297SetTimes(dialog, 412.125, 975.625);
                    Paint(c.Pv);
                    bool draft = Array.Exists(c.Prod.LastGeometry.Bars,
                        bar => bar != null && bar.Id == id && bar.StartMs == 412.125 && bar.EndMs == 975.625);
                    Check("typing a valid range updates the live preview before committing",
                        draft && T297Bar(c, id).StartMs == original && c.Pv.TimeAtJudgeLine == 660, "");
                    Button apply = T297Button(dialog, "_apply");
                    apply.PerformClick();
                    Check("Apply commits precisely and keeps the editor open", dialog.Visible
                        && T297Bar(c, id).StartMs == 412.125 && c.Undo.Count(c.Project, c.Doc.Id) == undo + 1, "");
                    apply.PerformClick();
                    Check("repeating Apply on the same range does not add history", c.Undo.Count(c.Project, c.Doc.Id) == undo + 1, "");
                    Paint(c.Pv);
                    PreviewBarSnapshot mapping = Array.Find(c.Prod.LastGeometry.Bars, bar => bar != null && bar.Id == id);
                    Rectangle handle = mapping.TailHandleRect;
                    Point press = new Point(handle.Left + handle.Width / 2 - c.Prod.ScrollOffset, handle.Top + handle.Height / 2);
                    Point pull = new Point(press.X, press.Y - 17);
                    c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Down,
                        Buttons = MouseButtons.Left, Location = press });
                    c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Move,
                        Buttons = MouseButtons.Left, Location = pull, Shift = true });
                    int trackOffset = c.Prod.ScrollOffset, beforeWheel = c.Pv.TimeAtJudgeLine;
                    var wheel = new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Wheel, Location = pull,
                        Shift = true, WheelDelta = -120 };
                    bool handled = c.Prod.TryHandlePointer(wheel);
                    RaiseMouse(c.Pv, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, pull.X, pull.Y, -120));
                    c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Up,
                        Buttons = MouseButtons.Left, Location = pull, Shift = true });
                    double draftStart, draftEnd;
                    Check("resizing with Shift uses timeline wheel and exact mouse time",
                        !handled && wheel.UseTimeWheel && c.Prod.ScrollOffset == trackOffset && c.Pv.TimeAtJudgeLine > beforeWheel
                        && dialog.TryReadRange(out draftStart, out draftEnd) && draftStart == 412.125
                        && Math.Abs(draftEnd - c.Pv.TimeAtY(pull.Y)) < 1e-9 && T297Bar(c, id).EndMs == 975.625, "");
                    T297SetTimes(dialog, 413.375, 976.125);
                    apply.PerformClick();
                    Check("the next Apply uses the new revision and adds one history step",
                        dialog.Visible && T297Bar(c, id).StartMs == 413.375 && c.Undo.Count(c.Project, c.Doc.Id) == undo + 2, "");
                    T297SetTimes(dialog, 414.0, 977.0);
                    T297Button(dialog, "_cancel").PerformClick();
                }, out selected, out enabled);
                Check("cancel discards the last draft and unlocks the preview", selected && enabled && result.DialogClosed
                    && !c.Mf.HasMappingEditor && T297Bar(c, id).StartMs == 413.375, result.Error);
                Check("successive applies undo independently", c.Mf.TryUndoBeatmapEdit() && T297Bar(c, id).StartMs == 412.125
                    && c.Mf.TryUndoBeatmapEdit() && T297Bar(c, id).StartMs == original, "");
            }
            finally { T297Cleanup(c); }
        }

        static void T297NoWriteCase(T297Ctx c, string label, Action<SvBarTimeDialog, T297DlgResult> action,
            out T297DlgResult result)
        {
            SvBarData bar = T297Bar(c, "bar-short-only");
            double s0 = bar == null ? 0 : bar.StartMs, e0 = bar == null ? 0 : bar.EndMs;
            int u0 = c.Undo.Count(c.Project, c.Doc.Id);
            bool d0 = c.Project.Dirty;
            bool selected, enabled;
            result = T297RunDialog(c, "bar-short-only", action, out selected, out enabled);
            SvBarData after = T297Bar(c, "bar-short-only");
            Check("T297 " + label + " real dialog reached", result.Seen && selected && enabled,
                "seen=" + result.Seen + " sel=" + selected + " enabled=" + enabled + " " + result.Error);
            Check("T297 " + label + " zero model/Undo/Dirty",
                after != null && after.StartMs == s0 && after.EndMs == e0
                && c.Undo.Count(c.Project, c.Doc.Id) == u0 && c.Project.Dirty == d0,
                after == null ? "bar missing" : "start=" + after.StartMs + " end=" + after.EndMs
                + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + u0 + " dirty=" + c.Project.Dirty + "/" + d0);
            Check("T297 " + label + " no driver step deadline/fallback",
                result.DialogClosed && !result.StepDeadlineHit && !result.FallbackUsed,
                "closed=" + result.DialogClosed + " step=" + result.StepDeadline + "/" + result.StepMs
                + " fallbackUsed=" + result.FallbackUsed + " error=" + result.Error);
        }

        static void T297RunCancelInvalidCases()
        {
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            try
            {
                T297DlgResult r;
                T297NoWriteCase(c, "cancel", T297ActionCancel, out r);
                Check("T297 cancel button closes", !r.Committed, r.DialogResultText);
                T297NoWriteCase(c, "X", T297ActionCloseX, out r);
                Check("T297 X close real", r.XClosed || r.DialogClosed, "xClosed=" + r.XClosed + " closed=" + r.DialogClosed + " " + r.Error);
                T297NoWriteCase(c, "Esc", T297ActionEsc, out r);
                Check("T297 Esc real key closes", r.EscClosed || r.DialogClosed, "escClosed=" + r.EscClosed + " closed=" + r.DialogClosed + " " + r.Error);
                T297NoWriteCase(c, "nochange", T297ActionNoChange, out r);
                Check("T297 nochange no commit", !r.Committed && r.OkEnabled, "ok=" + r.OkEnabled + " committed=" + r.Committed);
                T297NoWriteCase(c, "invalid empty", delegate (SvBarTimeDialog d, T297DlgResult rr) { T297ActionInvalid(d, rr, "", "990"); }, out r);
                Check("T297 invalid empty disabled+reason", !r.OkEnabled && r.HintAfter.IndexOf("空", StringComparison.Ordinal) >= 0, "ok=" + r.OkEnabled + " hint=" + r.HintAfter);
                Check("T297 invalid Start empty focuses/selects Start", r.ErrorFocusStart && r.ErrorSelectStart,
                    "focusStart=" + r.ErrorFocusStart + " selectStart=" + r.ErrorSelectStart
                    + " focusEnd=" + r.ErrorFocusEnd + " selectEnd=" + r.ErrorSelectEnd);
                T297NoWriteCase(c, "invalid empty end", delegate (SvBarTimeDialog d, T297DlgResult rr) { T297ActionInvalid(d, rr, "100", ""); }, out r);
                Check("T297 invalid End empty disabled+reason", !r.OkEnabled && r.HintAfter.IndexOf("空", StringComparison.Ordinal) >= 0, "ok=" + r.OkEnabled + " hint=" + r.HintAfter);
                Check("T297 invalid End empty focuses/selects End", r.ErrorFocusEnd && r.ErrorSelectEnd,
                    "focusEnd=" + r.ErrorFocusEnd + " selectEnd=" + r.ErrorSelectEnd
                    + " focusStart=" + r.ErrorFocusStart + " selectStart=" + r.ErrorSelectStart);
                T297NoWriteCase(c, "invalid NaN", delegate (SvBarTimeDialog d, T297DlgResult rr) { T297ActionInvalid(d, rr, "NaN", "990"); }, out r);
                Check("T297 invalid NaN disabled+reason", !r.OkEnabled && r.HintAfter.IndexOf("有限", StringComparison.Ordinal) >= 0, "ok=" + r.OkEnabled + " hint=" + r.HintAfter);
                Check("T297 invalid NaN focuses/selects Start", r.ErrorFocusStart && r.ErrorSelectStart,
                    "focusStart=" + r.ErrorFocusStart + " selectStart=" + r.ErrorSelectStart);
                T297NoWriteCase(c, "invalid Infinity", delegate (SvBarTimeDialog d, T297DlgResult rr) { T297ActionInvalid(d, rr, "100", "Infinity"); }, out r);
                Check("T297 invalid Infinity disabled+reason", !r.OkEnabled && r.HintAfter.IndexOf("有限", StringComparison.Ordinal) >= 0, "ok=" + r.OkEnabled + " hint=" + r.HintAfter);
                Check("T297 invalid Infinity focuses/selects End", r.ErrorFocusEnd && r.ErrorSelectEnd,
                    "focusEnd=" + r.ErrorFocusEnd + " selectEnd=" + r.ErrorSelectEnd);
                T297NoWriteCase(c, "invalid start>=end", delegate (SvBarTimeDialog d, T297DlgResult rr) { T297ActionInvalid(d, rr, "990", "990"); }, out r);
                Check("T297 invalid Start>=End disabled+reason", !r.OkEnabled && r.HintAfter.IndexOf("Start", StringComparison.Ordinal) >= 0, "ok=" + r.OkEnabled + " hint=" + r.HintAfter);
            }
            finally { T297Cleanup(c); }
        }

        static void T297RunMissingDetachedCases()
        {
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            try
            {
                SvBarData bar = T297Bar(c, "bar-short-only");
                string source0 = bar == null ? "" : bar.SourceSheetId;
                if (bar != null) { bar.SourceSheetId = "t297-missing-source-id"; Paint(c.Pv); }
                bool selected, enabled;
                T297DlgResult r = T297RunDialog(c, "bar-short-only", delegate (SvBarTimeDialog d, T297DlgResult rr)
                {
                    T297FillAction(d, rr, 500.25, 700.75);
                }, out selected, out enabled);
                SvBarData after = T297Bar(c, "bar-short-only");
                Check("T297 missing source time edit allowed/no detach",
                    r.Seen && r.Committed && after != null && Math.Abs(after.StartMs - 500.25) < 1e-9
                    && Math.Abs(after.EndMs - 700.75) < 1e-9 && !after.Detached
                    && after.SourceSheetId == "t297-missing-source-id",
                    r.Error + " " + r.HintAfter + " source=" + (after == null ? "null" : after.SourceSheetId));
            }
            finally { T297Cleanup(c); }

            T297Ctx dctx = T297CreateContext("host_bars_short_only.svproj");
            if (dctx == null) return;
            try
            {
                SvBarData bar = T297Bar(dctx, "bar-short-only");
                if (bar != null)
                {
                    bar.Detached = true;
                    bar.Snapshot = new SvDetachedSnapshot(1.25, new SvSegmentData[]
                    {
                        new SvSegmentData(1.0, 1.5)
                    });
                    bar.RuleOverride = SvRuleKind.KeepBase;
                    Paint(dctx.Pv);
                }
                string source0 = bar == null ? "" : bar.SourceSheetId;
                double base0 = bar == null || bar.Snapshot == null ? 0 : bar.Snapshot.BaseSpeed;
                int seg0 = bar == null || bar.Snapshot == null ? -1 : bar.Snapshot.SegmentCount;
                bool selected, enabled;
                T297DlgResult r = T297RunDialog(dctx, "bar-short-only", delegate (SvBarTimeDialog dd, T297DlgResult rr)
                {
                    T297FillAction(dd, rr, 600.125, 800.875);
                }, out selected, out enabled);
                SvBarData after = T297Bar(dctx, "bar-short-only");
                Check("T297 detached snapshot/rule/source preserved on time edit",
                    r.Seen && r.Committed && after != null && after.Detached
                    && after.Snapshot != null && Math.Abs(after.Snapshot.BaseSpeed - base0) < 1e-9
                    && after.Snapshot.SegmentCount == seg0 && after.SourceSheetId == source0
                    && after.RuleOverride == SvRuleKind.KeepBase
                    && Math.Abs(after.StartMs - 600.125) < 1e-9 && Math.Abs(after.EndMs - 800.875) < 1e-9,
                    r.Error + " " + r.HintAfter + " detached=" + (after == null ? "null" : after.Detached.ToString()));
            }
            finally { T297Cleanup(dctx); }
        }

        static void T297RunInvalidFixtureBoundary()
        {
            T297Ctx c = T297CreateContext("host_bars.svproj");
            if (c == null) return;
            try
            {
                SvBarData bar = T297Bar(c, "bar-linked");
                double s0 = bar == null ? 0 : bar.StartMs, e0 = bar == null ? 0 : bar.EndMs;
                int u0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected, enabled;
                T297DlgResult r = T297RunDialog(c, "bar-linked", delegate (SvBarTimeDialog d, T297DlgResult rr)
                {
                    T297FillAction(d, rr, 412.3456789, 987.654321);
                }, out selected, out enabled);
                SvBarData after = T297Bar(c, "bar-linked");
                Check("T297 invalid fixture snapshot rejected/no write",
                    r.Seen && !r.Committed && r.HintAfter.IndexOf("snapshot", StringComparison.OrdinalIgnoreCase) >= 0
                    && after != null && after.StartMs == s0 && after.EndMs == e0
                    && c.Undo.Count(c.Project, c.Doc.Id) == u0,
                    "committed=" + r.Committed + " hint=" + r.HintAfter + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + u0);
            }
            finally { T297Cleanup(c); }
        }

        static void T297RunOverlapCase()
        {
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            try
            {
                Paint(c.Pv);
                SvBarData first = T297Bar(c, "bar-short-only");
                SvLayerData layer = first == null ? null : T297Layer(c, first.LayerId);
                if (first == null || layer == null) { Check("T297 overlap fixture", false, ""); return; }
                // Select a real source through the production source menu, then create
                // a second real bar by the same BP mouse path as production.
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                MethodInfo rebuild = typeof(SvTrackHost).GetMethod("RebuildSourceMenu", priv);
                if (rebuild != null) rebuild.Invoke(c.Host, null);
                Application.DoEvents();
                foreach (ToolStripItem it in c.Host.SourceMenuForHost.Items)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Enabled && mi.Tag is string && mi.Text.IndexOf("新建 SV 图层", StringComparison.Ordinal) < 0)
                    { mi.PerformClick(); break; }
                }
                Application.DoEvents();
                Paint(c.Pv);
                PreviewGeometrySnapshot g = c.Prod.LastGeometry;
                PatternTrack track = null;
                for (int i = 0; i < g.Tracks.Length; i++) if (g.Tracks[i].TrackId == layer.Id) { track = g.Tracks[i]; break; }
                if (track == null) { Check("T297 overlap track", false, ""); return; }
                int x = track.Rect.Left + track.Rect.Width / 2;
                int y1 = (int)Math.Round(c.Pv.YOf(1100));
                int y2 = (int)Math.Round(c.Pv.YOf(1200));
                RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y1, 0));
                RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                Application.DoEvents(); c.Mf.RefreshSvTrackHost(); Paint(c.Pv);
                layer = T297Layer(c, first.LayerId);
                Check("T297 overlap second bar actual created", layer != null && layer.Bars.Count == 2,
                    layer == null ? "no layer" : "bars=" + layer.Bars.Count);
                first = T297Bar(c, "bar-short-only");
                double s0 = first == null ? 0 : first.StartMs;
                double e0 = first == null ? 0 : first.EndMs;
                int u0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected, enabled;
                T297DlgResult r = T297RunDialog(c, "bar-short-only", delegate (SvBarTimeDialog d, T297DlgResult rr)
                {
                    T297FillAction(d, rr, 1050, 1150);
                }, out selected, out enabled);
                SvBarData after = T297Bar(c, "bar-short-only");
                Check("T297 overlap rejected/no write",
                    r.Seen && !r.Committed && r.HintAfter.IndexOf("重叠", StringComparison.Ordinal) >= 0
                    && after != null && after.StartMs == s0 && after.EndMs == e0
                    && c.Undo.Count(c.Project, c.Doc.Id) == u0,
                    "committed=" + r.Committed + " hint=" + r.HintAfter + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + u0);
            }
            finally { T297Cleanup(c); }
        }

        static void T297RunDriverFaults()
        {
            // Fault 1: real menu item exists but is disabled -> no dialog. The driver
            // must hit its own 2s dialog_not_found deadline, not fake a product close.
            T297Ctx c1 = T297CreateContext("host_bars_short_only.svproj");
            if (c1 != null)
            {
                try
                {
                    c1.Doc.SvUnsupported = true;
                    Paint(c1.Pv);
                    bool selected;
                    ToolStripMenuItem item = T297OpenTimeMenu(c1, "bar-short-only", out selected);
                    Check("T297 fault menu item exists/disabled", item != null && !item.Enabled,
                        item == null ? "missing" : ("enabled=" + item.Enabled));
                    bool faultActionRan = false;
                    T297DlgDriver driver = new T297DlgDriver(delegate (SvBarTimeDialog d, T297DlgResult rr)
                    {
                        faultActionRan = true;
                    });
                    driver.Start();
                    if (item != null) item.PerformClick();
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 3000 && !driver.Result.StepDeadlineHit)
                    { Application.DoEvents(); Thread.Sleep(10); }
                    driver.Stop();
                    Check("T297 fault no dialog hits step_deadline",
                        driver.Result.StepDeadlineHit && driver.Result.StepDeadline == "dialog_not_found"
                        && !driver.Result.FallbackUsed && !faultActionRan && driver.Result.StepMs >= 1900,
                        "hit=" + driver.Result.StepDeadlineHit + " reason=" + driver.Result.StepDeadline
                        + " ms=" + driver.Result.StepMs + " fallback=" + driver.Result.FallbackUsed
                        + " actionRan=" + faultActionRan + " error=" + driver.Result.Error);
                    try { c1.Host.SourceMenuForHost.Close(); } catch { }
                    c1.Doc.SvUnsupported = false;
                }
                finally { T297Cleanup(c1); }
            }

            // Fault 2: action reaches the real dialog but deliberately leaves it open.
            // The driver must hit dialog_not_closed, mark fallback_used, then only close
            // this fixture dialog; model/Undo must remain untouched.
            T297Ctx c2 = T297CreateContext("host_bars_short_only.svproj");
            if (c2 == null) return;
            try
            {
                SvBarData bar = T297Bar(c2, "bar-short-only");
                double s0 = bar == null ? 0 : bar.StartMs, e0 = bar == null ? 0 : bar.EndMs;
                int u0 = c2.Undo.Count(c2.Project, c2.Doc.Id);
                bool selected, enabled;
                T297DlgResult r = T297RunDialog(c2, "bar-short-only", T297ActionFaultNoClose, out selected, out enabled);
                SvBarData after = T297Bar(c2, "bar-short-only");
                Check("T297 fault no-close hits step_deadline/fallback",
                    r.Seen && r.StepDeadlineHit && r.StepDeadline == "dialog_not_closed"
                    && r.FallbackUsed && r.DialogClosed && r.StepMs >= 1900 && !r.Committed,
                    "seen=" + r.Seen + " hit=" + r.StepDeadlineHit + " reason=" + r.StepDeadline
                    + " ms=" + r.StepMs + " fallback=" + r.FallbackUsed + " closed=" + r.DialogClosed
                    + " committed=" + r.Committed + " error=" + r.Error);
                Check("T297 fault no-close zero model/Undo",
                    after != null && after.StartMs == s0 && after.EndMs == e0
                    && c2.Undo.Count(c2.Project, c2.Doc.Id) == u0,
                    after == null ? "bar missing" : "start=" + after.StartMs + " end=" + after.EndMs
                    + " undo=" + c2.Undo.Count(c2.Project, c2.Doc.Id) + "/" + u0);
            }
            finally { T297Cleanup(c2); }
        }

        static void T297RunStaleCases()
        {
            T297RunStaleCase("revision", delegate (T297Ctx c)
            {
                c.Doc.SvLayers.Add(new SvLayerData(Guid.NewGuid().ToString("N"), "T297 stale", c.Doc.SvLayers.Count, true, SvRuleKind.KeepBase));
            });
            T297RunStaleCase("tab", delegate (T297Ctx c)
            {
                MethodInfo m = typeof(MainForm).GetMethod("NewBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (m != null) m.Invoke(c.Mf, null);
            });
            T297RunStaleCase("same-id-copy", delegate (T297Ctx c)
            {
                MethodInfo m = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (m != null) m.Invoke(c.Mf, new object[] { 0 });
            });
            T297RunStaleCase("project", delegate (T297Ctx c)
            {
                MethodInfo m = typeof(MainForm).GetMethod("NewDoc", BindingFlags.Instance | BindingFlags.NonPublic);
                if (m != null) m.Invoke(c.Mf, null);
            });
            T297RunStaleCase("source", delegate (T297Ctx c)
            {
                SvBarData bar = T297Bar(c, "bar-short-only");
                Sheet sh = bar == null ? null : c.Project.FindSheetById(bar.SourceSheetId);
                if (sh != null) sh.Current.Rows.Clear();
            });
        }

        static void T297RunStaleCase(string label, Action<T297Ctx> mutate)
        {
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            try
            {
                SvBarData bar = T297Bar(c, "bar-short-only");
                double s0 = bar == null ? 0 : bar.StartMs, e0 = bar == null ? 0 : bar.EndMs;
                int u0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected, enabled;
                T297DlgResult r = T297RunDialog(c, "bar-short-only", delegate (SvBarTimeDialog d, T297DlgResult rr)
                {
                    T297ActionMutateThenOk(d, rr, c, mutate, 400.5, 800.5);
                }, out selected, out enabled);
                SvBarData after = T297Bar(c, "bar-short-only");
                Check("T297 stale " + label + " zero write/no commit",
                    r.Seen && !r.Committed && after != null && after.StartMs == s0 && after.EndMs == e0
                    && c.Undo.Count(c.Project, c.Doc.Id) == u0,
                    "committed=" + r.Committed + " hint=" + r.HintAfter + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + u0
                    + " error=" + r.Error);
            }
            finally { T297Cleanup(c); }
        }

        static void T297RunUnsupportedCase()
        {
            T297Ctx c = T297CreateContext("host_bars_short_only.svproj");
            if (c == null) return;
            try
            {
                c.Doc.SvUnsupported = true;
                Paint(c.Pv);
                bool selected;
                ToolStripMenuItem item = T297OpenTimeMenu(c, "bar-short-only", out selected);
                Check("T297 unsupported menu time item disabled",
                    item != null && !item.Enabled, item == null ? "item missing" : ("enabled=" + item.Enabled));
                try { c.Host.SourceMenuForHost.Close(); } catch { }
                c.Doc.SvUnsupported = false;
            }
            finally { T297Cleanup(c); }
        }
    }
}
