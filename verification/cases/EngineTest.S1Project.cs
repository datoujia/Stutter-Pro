using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_65()
        {
            // 源查找只按稳定 Id，不回退 Name。
            Doc sourceDoc = new Doc();
            Sheet s1 = new Sheet("同名");
            Sheet s2 = new Sheet("同名");
            sourceDoc.Sheets.Add(s1);
            sourceDoc.Sheets.Add(s2);
            Check("03: source lookup by id", sourceDoc.FindSheetById(s2.Id) == s2, "");
            Check("03: source lookup does not fallback name", sourceDoc.FindSheetById("同名") == null, "");

            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "s1103_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "tabs.svproj");
            try
            {
                // 同 .osu 路径的两个独立 BeatmapDoc + 页签 identity/order/active 持久化。
                Doc d = new Doc();
                d.Sheets.Add(s1);
                BeatmapDoc b1 = new BeatmapDoc("页签一");
                b1.ChartPath = "C:\\谱面\\same.osu";
                BeatmapDoc b2 = new BeatmapDoc("页签二");
                b2.ChartPath = "C:\\谱面\\same.osu";
                d.Beatmaps.Add(b1);
                d.Beatmaps.Add(b2);
                d.BeatmapTabs.Add(new BeatmapTabRef(b1.Id, b1.Name, b1.ChartPath));
                d.BeatmapTabs.Add(new BeatmapTabRef(b2.Id, b2.Name, b2.ChartPath));
                d.ActiveBeatmapTab = 1;
                ProjectFile.Save(d, path);
                string text = System.IO.File.ReadAllText(path, Encoding.UTF8);
                Check("03: beatmaptabs written", text.Contains("beatmaptabs="), "");
                Doc loaded = ProjectFile.Load(path);
                Check("03: tab count/active", loaded.BeatmapTabs.Count == 2 && loaded.ActiveBeatmapTab == 1,
                    loaded.BeatmapTabs.Count + "/" + loaded.ActiveBeatmapTab);
                Check("03: tab ids/order", loaded.BeatmapTabs[0].BeatmapId == b1.Id
                    && loaded.BeatmapTabs[1].BeatmapId == b2.Id, "");
                Check("03: same path remains two identities",
                    loaded.BeatmapTabs[0].Path == loaded.BeatmapTabs[1].Path
                    && loaded.BeatmapTabs[0].BeatmapId != loaded.BeatmapTabs[1].BeatmapId, "");
                Check("03: docs by id", loaded.FindBeatmapById(b1.Id) != null
                    && loaded.FindBeatmapById(b2.Id) != null, "");

                // P068 的简式单谱面记录没有 ID 和页签目录。
                string oldPath = System.IO.Path.Combine(dir, "old.svproj");
                System.IO.File.WriteAllText(oldPath, "svproj 1\nactive=0\nbeatmapactive=0\nbeatmap=谱面\n"
                    + "bmpchart=\nbmpaudio=\nbmpzoom=2000\nbmplevel=10\nbmpsub=4\nbmppos=800\nbmpspeed=1\n"
                    + "bmpbpm=0\nbmpctl=\nsheet=图案\n", new UTF8Encoding(false));
                Doc old = ProjectFile.Load(oldPath);
                Check("03: P068 single tab gets one stable identity", old.BeatmapTabs.Count == 1
                    && old.BeatmapTabs[0].BeatmapId == old.Beatmaps[0].Id && old.Beatmaps[0].PositionMs == 800, "");
                ProjectFile.Save(old, oldPath);
                Doc oldReopened = ProjectFile.Load(oldPath);
                Check("03: resaved tab and pattern identities persist", oldReopened.BeatmapTabs[0].BeatmapId == old.Beatmaps[0].Id
                    && oldReopened.Sheets[0].Id == old.Sheets[0].Id, "");

                // 单页签但有 SV 数据：也必须写页签 identity/active。
                string singlePath = System.IO.Path.Combine(dir, "single.svproj");
                Doc single = new Doc();
                Sheet singleSheet = new Sheet("源");
                single.Sheets.Add(singleSheet);
                BeatmapDoc singleBm = new BeatmapDoc("单页签谱面");
                singleBm.ChartPath = "C:\\谱面\\single.osu";
                SvLayerData sl = new SvLayerData("sl", "层", 1, true, SvRuleKind.Restore);
                sl.Bars.Add(new SvBarData("sb", "sl", singleSheet.Id, 0, 100));
                singleBm.SvLayers.Add(sl);
                single.Beatmaps.Add(singleBm);
                single.BeatmapTabs.Add(new BeatmapTabRef(singleBm.Id, singleBm.Name, singleBm.ChartPath));
                ProjectFile.Save(single, singlePath);
                Doc singleLoaded = ProjectFile.Load(singlePath);
                Check("03: single tab with sv persists tabs", singleLoaded.BeatmapTabs.Count == 1
                    && singleLoaded.BeatmapTabs[0].BeatmapId == singleBm.Id, "");

                // 悬空页签引用应拒绝保存或打开。
                string badTabsPath = System.IO.Path.Combine(dir, "badtabs.svproj");
                Doc badTabs = new Doc();
                badTabs.Sheets.Add(new Sheet("源2"));
                BeatmapDoc bmReal = new BeatmapDoc("真实");
                badTabs.Beatmaps.Add(bmReal);
                badTabs.BeatmapTabs.Add(new BeatmapTabRef("missing-tab-id", "坏", "x.osu"));
                badTabs.BeatmapTabs.Add(new BeatmapTabRef(bmReal.Id, bmReal.Name, ""));
                bool rejectedBadSave = false;
                try { ProjectFile.Save(badTabs, badTabsPath); }
                catch (InvalidDataException) { rejectedBadSave = true; }
                Check("03: broken tab references rejected before save", rejectedBadSave && !File.Exists(badTabsPath), "");
                File.WriteAllText(badTabsPath, text.Replace("beatmapid=" + b1.Id, "beatmapid=missing-tab-id"));
                Check("03: broken tab references rejected on load", ProjectLoadRejected(badTabsPath, "对应的谱面"), "");

                // 程序构造的谱面项目由已有谱面生成目录。
                string synthPath = System.IO.Path.Combine(dir, "synth.svproj");
                Doc synth = new Doc();
                Sheet synthSheet = new Sheet("源3");
                synth.Sheets.Add(synthSheet);
                BeatmapDoc synthBm = new BeatmapDoc("合成页签");
                SvLayerData synthLayer = new SvLayerData("sl3", "层", 1, true, SvRuleKind.Restore);
                synthLayer.Bars.Add(new SvBarData("sb3", "sl3", synthSheet.Id, 0, 100));
                synthBm.SvLayers.Add(synthLayer);
                synth.Beatmaps.Add(synthBm);
                ProjectFile.Save(synth, synthPath);
                Doc synthLoaded = ProjectFile.Load(synthPath);
                Check("03: sv without tabs synthesized", synthLoaded.BeatmapTabs.Count == 1
                    && synthLoaded.BeatmapTabs[0].BeatmapId == synthBm.Id, "");

                // 无法解析的目录不得覆盖。
                string malformedPath = System.IO.Path.Combine(dir, "malformed.svproj");
                System.IO.File.WriteAllText(malformedPath,
                    "svproj 1\nactive=0\nbeatmaptabs=1|2|0|bad\nbeatmap=坏页签\n",
                    new System.Text.UTF8Encoding(false));
                Check("03: malformed tab list rejected", ProjectLoadRejected(malformedPath, "页签记录"), "");

                // 恶意 count 不得 int 溢出绕过长度校验（最小 5 字段、count=1431655766）。
                string overflowPath = System.IO.Path.Combine(dir, "overflow.svproj");
                Func<string, string> b64 = delegate(string s) {
                    return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
                };
                string overflowLine = "beatmaptabs=" + b64("1") + "|" + b64("1431655766") + "|"
                    + b64("0") + "|" + b64("a") + "|" + b64("b");
                System.IO.File.WriteAllText(overflowPath,
                    "svproj 1\nactive=0\n" + overflowLine + "\nbeatmap=坏计数\n",
                    new UTF8Encoding(false));
                Check("03: overflow tab count rejected", ProjectLoadRejected(overflowPath, "页签记录"), "");

                // 保存失败不得改动已持久化的页签/active/Path/Dirty。
                string failPath = System.IO.Path.Combine(dir, "tabfail.svproj");
                Doc failTabs = new Doc();
                Sheet failSheet = new Sheet("失败源");
                failTabs.Sheets.Add(failSheet);
                BeatmapDoc f1 = new BeatmapDoc("一");
                BeatmapDoc f2 = new BeatmapDoc("二");
                failTabs.Beatmaps.Add(f1);
                failTabs.Beatmaps.Add(f2);
                failTabs.BeatmapTabs.Add(new BeatmapTabRef(f1.Id, "一", "same.osu"));
                failTabs.BeatmapTabs.Add(new BeatmapTabRef(f2.Id, "二", "same.osu"));
                failTabs.ActiveBeatmapTab = 1;
                ProjectFile.Save(failTabs, failPath);
                failTabs.Dirty = true;
                string oldTabId = failTabs.BeatmapTabs[0].BeatmapId;
                ProjectFile.SaveTestAfterTempWrite = delegate(string t) { throw new IOException("inject save fail"); };
                bool failSave = false;
                try { ProjectFile.Save(failTabs, failPath); }
                catch (IOException) { failSave = true; }
                finally { ProjectFile.SaveTestAfterTempWrite = null; }
                Check("03: save failure keeps tabs/active", failSave
                    && failTabs.BeatmapTabs.Count == 2 && failTabs.BeatmapTabs[0].BeatmapId == oldTabId
                    && failTabs.ActiveBeatmapTab == 1 && failTabs.Dirty && failTabs.Path == failPath, "");

                // 03A：真实 MainForm 页签复制/身份/保存重开/关闭不复活。
                MainForm mfA = new MainForm();
                bool visible03A = Environment.GetEnvironmentVariable("SP_VISIBLE_03A") == "1";
                try
                {
                    if (visible03A)
                    {
                        mfA.Show();
                        Application.DoEvents();
                        string sample03A = SampleChartPath;
                        MethodInfo loadVisible = typeof(MainForm).GetMethod("LoadBeatmapFile",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (System.IO.File.Exists(sample03A))
                        {
                            loadVisible.Invoke(mfA, new object[] { sample03A });
                            Application.DoEvents();
                            mfA.SwitchView(MainForm.EditorView.Beatmap);
                            Application.DoEvents();
                        }
                        Check("03A: real window visible", mfA.Visible, "visible=" + mfA.Visible);
                    }
                    BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
                    MethodInfo dupTab = typeof(MainForm).GetMethod("DuplicateBeatmapTab", priv);
                    MethodInfo delTab = typeof(MainForm).GetMethod("DeleteBeatmapTabAt", priv);
                    MethodInfo syncTabs = typeof(MainForm).GetMethod("SyncBeatmapTabsToDoc", priv);
                    PropertyInfo curProp = typeof(MainForm).GetProperty("Current", priv);
                    dupTab.Invoke(mfA, new object[] { 0 });
                    Application.DoEvents();
                    if (syncTabs != null) syncTabs.Invoke(mfA, null);
                    Doc curA = (Doc)curProp.GetValue(mfA, null);
                    Check("03A: tab change marks dirty", curA.Dirty, "");
                    List<BeatmapTabRef> uiTabs = (List<BeatmapTabRef>)typeof(Doc).GetField("BeatmapTabs", BindingFlags.Public | BindingFlags.Instance).GetValue(curA);
                    Check("03A: duplicate creates two tabs", uiTabs != null && uiTabs.Count == 2, "");
                    BeatmapDoc d1 = curA.FindBeatmapById(uiTabs[0].BeatmapId);
                    BeatmapDoc d2 = curA.FindBeatmapById(uiTabs[1].BeatmapId);
                    Check("03A: duplicate has distinct doc ids", d1 != null && d2 != null && d1.Id != d2.Id, "");
                    SvLayerData l1 = new SvLayerData("u1", "层1", 1, true, SvRuleKind.Restore);
                    SvLayerData l2 = new SvLayerData("u2", "层2", 1, true, SvRuleKind.Restore);
                    d1.SvLayers.Add(l1);
                    d2.SvLayers.Add(l2);
                    Check("03A: duplicated layers independent", d1.SvLayers.Count == 2 && d2.SvLayers.Count == 2
                        && !object.ReferenceEquals(d1.SvLayers[0], d2.SvLayers[0])
                        && d1.SvLayers[0].Id == d2.SvLayers[0].Id && d1.SvLayers[0].Name == "图层1"
                        && d1.SvLayers[1].Id == "u1" && d2.SvLayers[1].Id == "u2", "");

                    if (visible03A)
                    {
                        mfA.SwitchView(MainForm.EditorView.Beatmap);
                        Application.DoEvents();
                        mfA.Location = new Point(0, 0);
                        mfA.Size = new Size(700, 600);
                        mfA.PerformLayout();
                        mfA.TopMost = true;
                        mfA.Activate();
                        Application.DoEvents();
                        string shotDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "screenshots");
                        Directory.CreateDirectory(shotDir);
                        string shot = System.IO.Path.Combine(shotDir, "03a_visible_tabs.png");
                        using (Bitmap bmp = new Bitmap(Math.Max(1, mfA.Width), Math.Max(1, mfA.Height)))
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.CopyFromScreen(mfA.Left, mfA.Top, 0, 0, bmp.Size);
                            bmp.Save(shot, ImageFormat.Png);
                            Check("03A: visible screenshot", File.Exists(shot) && new FileInfo(shot).Length > 1000,
                                "dpi=" + g.DpiX.ToString("0", CultureInfo.InvariantCulture));
                        }
                        // 单独抓底部谱面页签控件与预览控件，避免项目页签/桌面遮挡混淆。
                        Control sheetTabsCtl = (Control)typeof(MainForm).GetField("_beatmapTabs",
                            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mfA);
                        Control previewCtl = (Control)typeof(MainForm).GetField("_beatmapPreview",
                            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mfA);
                        if (sheetTabsCtl != null)
                        {
                            sheetTabsCtl.BringToFront();
                            sheetTabsCtl.Invalidate();
                            Application.DoEvents();
                            Check("03A: bottom sheet-tabs visible", sheetTabsCtl.Visible
                                && sheetTabsCtl.Width > 100 && sheetTabsCtl.Height > 10,
                                "vis=" + sheetTabsCtl.Visible + " bounds=" + sheetTabsCtl.Bounds);
                            Console.WriteLine("03A_TABS_SCREEN=" + sheetTabsCtl.PointToScreen(Point.Empty)
                                + " BOUNDS=" + sheetTabsCtl.Bounds + " VIS=" + sheetTabsCtl.Visible);
                            string tabShot = System.IO.Path.Combine(shotDir, "03a_visible_sheet_tabs.png");
                            Point scr = sheetTabsCtl.PointToScreen(Point.Empty);
                            using (Bitmap bmp = new Bitmap(Math.Max(1, sheetTabsCtl.Width), Math.Max(1, sheetTabsCtl.Height)))
                            using (Graphics g = Graphics.FromImage(bmp))
                            {
                                g.CopyFromScreen(scr.X, scr.Y, 0, 0, bmp.Size);
                                bmp.Save(tabShot, ImageFormat.Png);
                                Check("03A: bottom sheet-tabs screenshot", File.Exists(tabShot)
                                    && new FileInfo(tabShot).Length > 1000, tabShot);
                            }
                            using (Bitmap bmp = new Bitmap(Math.Max(1, sheetTabsCtl.Width), Math.Max(1, sheetTabsCtl.Height)))
                            {
                                sheetTabsCtl.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                                bmp.Save(System.IO.Path.Combine(shotDir, "03a_visible_sheet_tabs_render.png"), ImageFormat.Png);
                            }
                        }
                        if (previewCtl != null)
                        {
                            string chartShot = System.IO.Path.Combine(shotDir, "03a_visible_preview.png");
                            Point scr = previewCtl.PointToScreen(Point.Empty);
                            using (Bitmap bmp = new Bitmap(Math.Max(1, previewCtl.Width), Math.Max(1, previewCtl.Height)))
                            using (Graphics g = Graphics.FromImage(bmp))
                            {
                                g.CopyFromScreen(scr.X, scr.Y, 0, 0, bmp.Size);
                                bmp.Save(chartShot, ImageFormat.Png);
                                Check("03A: preview screenshot", File.Exists(chartShot)
                                    && new FileInfo(chartShot).Length > 1000, chartShot);
                            }
                        }
                        mfA.TopMost = false;
                    }

                    syncTabs.Invoke(mfA, null);
                    string uiPath = System.IO.Path.Combine(dir, "ui03a.svproj");
                    MethodInfo saveDoc = typeof(MainForm).GetMethod("SaveDocCore", priv);
                    curA.Path = uiPath;
                    curA.Dirty = true;
                    bool uiSaved = (bool)saveDoc.Invoke(mfA, new object[] { curA, false });
                    Check("03A: UI save path writes tabs", uiSaved, "");
                    Doc uiLoaded = ProjectFile.Load(uiPath);
                    Check("03A: save/reload tab order/active", uiLoaded.BeatmapTabs.Count == 2
                        && uiLoaded.BeatmapTabs[0].BeatmapId == uiTabs[0].BeatmapId
                        && uiLoaded.BeatmapTabs[1].BeatmapId == uiTabs[1].BeatmapId
                        && uiLoaded.ActiveBeatmapTab == 1, "");

                    // 关闭一个页签后保存重开不得从旧缓存复活。
                    string removedTabId = uiTabs[0].BeatmapId;
                    delTab.Invoke(mfA, new object[] { 0 });
                    Application.DoEvents();
                    curA.Dirty = true;
                    bool closedSaved = (bool)saveDoc.Invoke(mfA, new object[] { curA, false });
                    Check("03A: UI close save path", closedSaved, "");
                    Doc closedLoaded = ProjectFile.Load(uiPath);
                    Check("03A: closed tab not revived", closedLoaded.BeatmapTabs.Count == 1
                        && closedLoaded.BeatmapTabs[0].BeatmapId != removedTabId,
                        "count=" + closedLoaded.BeatmapTabs.Count
                        + " ids=" + (closedLoaded.BeatmapTabs.Count > 0 ? closedLoaded.BeatmapTabs[0].BeatmapId : "none")
                        + " old=" + removedTabId);
                }
                finally
                {
                    try { foreach (Doc dd in mfA != null ? (List<Doc>)typeof(MainForm).GetField("_docs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mfA) : null) dd.Dirty = false; }
                    catch { }
                    if (visible03A) { try { mfA.Close(); } catch { } }
                    mfA.Dispose();
                }

                // 跨项目 A/B 不同谱 + 各自视角状态：切回必须载入对应谱面，不能被旧控件状态反写。
                string osuSample3 = SampleChartPath;
                if (System.IO.File.Exists(osuSample3))
                {
                    string chartA3 = System.IO.Path.Combine(dir, "cross_a.osu");
                    string chartB3 = System.IO.Path.Combine(dir, "cross_b.osu");
                    System.IO.File.Copy(osuSample3, chartA3, true);
                    string[] rawLines = System.IO.File.ReadAllLines(osuSample3, Encoding.UTF8);
                    bool inHitObjects = false;
                    bool shifted = false;
                    for (int i = 0; i < rawLines.Length; i++)
                    {
                        string ln = rawLines[i];
                        if (ln.Trim() == "[HitObjects]") { inHitObjects = true; continue; }
                        if (!inHitObjects || string.IsNullOrEmpty(ln.Trim()) || ln.TrimStart().StartsWith("//")) continue;
                        string[] cols = ln.Split(',');
                        if (cols.Length > 2)
                        {
                            int t0;
                            if (int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out t0))
                            {
                                cols[2] = (t0 + 1000).ToString(CultureInfo.InvariantCulture);
                                rawLines[i] = string.Join(",", cols);
                                shifted = true;
                            }
                        }
                        break;
                    }
                    System.IO.File.WriteAllLines(chartB3, rawLines, new UTF8Encoding(false));
                    Check("03A: two different osu fixtures", shifted, "");

                    MainForm mfCross = new MainForm();
                    try
                    {
                        BindingFlags p = BindingFlags.NonPublic | BindingFlags.Instance;
                        mfCross.StartPosition = FormStartPosition.Manual;
                        mfCross.Location = new Point(-20000, -20000);
                        mfCross.Show();
                        Application.DoEvents();
                        mfCross.SwitchView(MainForm.EditorView.Beatmap);
                        Application.DoEvents();
                        MethodInfo loadB = typeof(MainForm).GetMethod("LoadBeatmapFile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        MethodInfo captureB = typeof(MainForm).GetMethod("CaptureActiveBeatmapStateToDoc", p);
                        MethodInfo makeDocB = typeof(MainForm).GetMethod("MakeDoc", p);
                        MethodInfo switchDocB = typeof(MainForm).GetMethod("SwitchDoc", p);
                        MethodInfo refreshDocB = typeof(MainForm).GetMethod("RefreshDocTabs", p);
                        BeatmapPreview pvB = (BeatmapPreview)typeof(MainForm).GetField("_beatmapPreview", p).GetValue(mfCross);
                        List<Doc> docsB = (List<Doc>)typeof(MainForm).GetField("_docs", p).GetValue(mfCross);

                        loadB.Invoke(mfCross, new object[] { chartA3 });
                        Application.DoEvents();
                        BeatmapPreviewState stA3 = new BeatmapPreviewState();
                        stA3.PositionMs = 1111; stA3.BeatDivisor = 4; stA3.PlaybackSpeed = 0.6; stA3.ZoomSpanMs = 5000;
                        pvB.ApplyState(stA3); Application.DoEvents(); captureB.Invoke(mfCross, null);
                        int noteA = pvB.Chart == null || pvB.Chart.HitObjects.Count == 0 ? -1 : pvB.Chart.HitObjects[0].Time;

                        Doc dNewB = (Doc)makeDocB.Invoke(mfCross, null);
                        docsB.Add(dNewB);
                        refreshDocB.Invoke(mfCross, null);
                        switchDocB.Invoke(mfCross, new object[] { docsB.Count - 1 });
                        Application.DoEvents();
                        loadB.Invoke(mfCross, new object[] { chartB3 });
                        Application.DoEvents();
                        BeatmapPreviewState stB3 = new BeatmapPreviewState();
                        stB3.PositionMs = 2222; stB3.BeatDivisor = 8; stB3.PlaybackSpeed = 0.8; stB3.ZoomSpanMs = 7000;
                        pvB.ApplyState(stB3); Application.DoEvents(); captureB.Invoke(mfCross, null);
                        int noteB = pvB.Chart == null || pvB.Chart.HitObjects.Count == 0 ? -1 : pvB.Chart.HitObjects[0].Time;

                        switchDocB.Invoke(mfCross, new object[] { 0 });
                        Application.DoEvents();
                        int noteABack = pvB.Chart == null || pvB.Chart.HitObjects.Count == 0 ? -1 : pvB.Chart.HitObjects[0].Time;
                        BeatmapPreviewState backA3 = pvB.CaptureState();
                        Check("03A: cross-project loads target chart", noteA != -1 && noteB != -1
                            && noteABack == noteA && noteA != noteB, "A=" + noteA + " B=" + noteB + " back=" + noteABack);
                        Check("03A: cross-project restores target state", Math.Abs(backA3.PositionMs - 1111) <= 2
                            && backA3.BeatDivisor == 4 && Math.Abs(backA3.PlaybackSpeed - 0.6) < 1e-6
                            && Math.Abs(backA3.ZoomSpanMs - BeatmapZoom.SnapSpan(stA3.ZoomSpanMs)) < 0.5, "");

                        switchDocB.Invoke(mfCross, new object[] { docsB.Count - 1 });
                        Application.DoEvents();
                        int noteBBack = pvB.Chart == null || pvB.Chart.HitObjects.Count == 0 ? -1 : pvB.Chart.HitObjects[0].Time;
                        BeatmapPreviewState backB3 = pvB.CaptureState();
                        Check("03A: cross-project B state not polluted", noteBBack == noteB
                            && Math.Abs(backB3.PositionMs - 2222) <= 2 && backB3.BeatDivisor == 8
                            && Math.Abs(backB3.PlaybackSpeed - 0.8) < 1e-6
                            && Math.Abs(backB3.ZoomSpanMs - BeatmapZoom.SnapSpan(stB3.ZoomSpanMs)) < 0.5, "");

                        // 原谱文件在切走后被移除：返回时使用目标页签内嵌的谱面与视角。
                        Doc projectB3 = docsB[docsB.Count - 1];
                        BeatmapDoc savedB3 = projectB3.CurrentBeatmap;
                        int savedPosition = savedB3.PositionMs;
                        int savedDivisor = savedB3.BeatDivisor;
                        double savedSpeed = savedB3.PlaybackSpeed;
                        double savedZoom = savedB3.ZoomSpanMs;
                        switchDocB.Invoke(mfCross, new object[] { 0 });
                        System.IO.File.Delete(chartB3);
                        switchDocB.Invoke(mfCross, new object[] { docsB.Count - 1 });
                        Application.DoEvents();
                        Label failureStatus = (Label)typeof(MainForm).GetField("_status", p).GetValue(mfCross);
                        Check("03A: missing original opens the target embedded chart", pvB.HasBeatmap
                            && pvB.Chart.HitObjects[0].Time == noteB && pvB.Chart.SourceText == savedB3.ChartText
                            && !failureStatus.Text.Contains("打开谱面失败"), failureStatus.Text);
                        BeatmapPreviewState offline = pvB.CaptureState();
                        Check("03A: embedded chart restores its preview and document state", savedB3.PositionMs == savedPosition
                            && savedB3.BeatDivisor == savedDivisor && savedB3.PlaybackSpeed == savedSpeed
                            && savedB3.ZoomSpanMs == savedZoom && savedB3.ChartPath == chartB3
                            && Math.Abs(offline.PositionMs - savedPosition) <= 2 && offline.BeatDivisor == savedDivisor
                            && Math.Abs(offline.PlaybackSpeed - savedSpeed) < 1e-6
                            && Math.Abs(offline.ZoomSpanMs - savedZoom) < 0.5, "");
                        switchDocB.Invoke(mfCross, new object[] { 0 });
                        Application.DoEvents();
                        Check("03A: successful chart load clears stale failure", pvB.HasBeatmap
                            && !failureStatus.Text.Contains("打开谱面失败"), failureStatus.Text);
                        switchDocB.Invoke(mfCross, new object[] { docsB.Count - 1 });
                        typeof(MainForm).GetMethod("NewBeatmapTab", p).Invoke(mfCross, null);
                        Application.DoEvents();
                        Check("03A: blank tab clears stale failure", !pvB.HasBeatmap
                            && !failureStatus.Text.Contains("打开谱面失败"), failureStatus.Text);

                        string pathOnlyProject = Path.Combine(dir, "path-only.svproj");
                        File.WriteAllText(pathOnlyProject,
                            "svproj 1\nactive=0\nbeatmap=路径页签\nbmpchart=" + chartA3 + "\nbmppos=800\n",
                            new UTF8Encoding(false));
                        Doc pathOnly = ProjectFile.Load(pathOnlyProject);
                        BeatmapDoc pathOnlyTab = pathOnly.CurrentBeatmap;
                        docsB.Add(pathOnly);
                        int pathOnlyIndex = docsB.Count - 1;
                        switchDocB.Invoke(mfCross, new object[] { pathOnlyIndex });
                        Application.DoEvents();
                        Check("03A: stored path alone prompts explicit import", !pvB.HasBeatmap
                            && File.Exists(chartA3) && failureStatus.Text.Contains("没有内嵌原谱"), failureStatus.Text);

                        MethodInfo saveB = typeof(MainForm).GetMethod("SaveDocCore", p);
                        bool pathOnlySaved = (bool)saveB.Invoke(mfCross, new object[] { pathOnly, false });
                        Check("03A: save leaves path-only chart intact without auto-import", pathOnlySaved
                            && string.IsNullOrEmpty(pathOnlyTab.ChartText)
                            && ProjectFile.Load(pathOnlyProject).CurrentBeatmap.ChartPath == chartA3
                            && !File.ReadAllText(pathOnlyProject).Contains("bmpcharttext="), "");

                        bool imported = (bool)loadB.Invoke(mfCross, new object[] { chartA3 });
                        Application.DoEvents();
                        Check("03A: explicit import fills the same tab", imported && pvB.HasBeatmap
                            && pathOnly.Beatmaps.Count == 1 && pathOnly.CurrentBeatmap == pathOnlyTab
                            && pathOnlyTab.ChartText == pvB.Chart.SourceText && pathOnlyTab.PositionMs == 800, "");
                        bool importedSaved = (bool)saveB.Invoke(mfCross, new object[] { pathOnly, false });
                        switchDocB.Invoke(mfCross, new object[] { 0 });
                        File.Delete(chartA3);
                        Doc importedReopened = ProjectFile.Load(pathOnlyProject);
                        docsB.Add(importedReopened);
                        switchDocB.Invoke(mfCross, new object[] { docsB.Count - 1 });
                        Application.DoEvents();
                        Check("03A: explicitly imported chart reopens from project after source removal", importedSaved
                            && pvB.HasBeatmap && importedReopened.CurrentBeatmap.Id == pathOnlyTab.Id
                            && pvB.Chart.SourceText == pathOnlyTab.ChartText, failureStatus.Text);
                    }
                    finally
                    {
                        try { foreach (Doc dd in (List<Doc>)typeof(MainForm).GetField("_docs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mfCross)) dd.Dirty = false; } catch { }
                        try { mfCross.Close(); } catch { }
                        mfCross.Dispose();
                    }
                }

                MainForm legacyMf = new MainForm();
                try
                {
                    BindingFlags p = BindingFlags.NonPublic | BindingFlags.Instance;
                    Doc legacy = (Doc)typeof(MainForm).GetProperty("Current", p).GetValue(legacyMf, null);
                    legacy.Beatmaps.Clear();
                    legacy.BeatmapTabs.Clear();
                    BeatmapDoc oldBm = new BeatmapDoc("旧谱面");
                    oldBm.ChartPath = "C:\\旧\\legacy.osu";
                    legacy.Beatmaps.Add(oldBm);
                    legacy.ActiveBeatmap = 0;
                    MethodInfo loadTabs = typeof(MainForm).GetMethod("LoadBeatmapTabsFromDoc", p);
                    loadTabs.Invoke(legacyMf, null);
                    List<string> ids = (List<string>)typeof(MainForm).GetField("_beatmapTabIds", p).GetValue(legacyMf);
                    Check("03A: legacy doc not duplicated", legacy.Beatmaps.Count == 1
                        && ids.Count == 1 && ids[0] == oldBm.Id, "docs=" + legacy.Beatmaps.Count
                        + " ids=" + (ids.Count > 0 ? ids[0] : "none") + " old=" + oldBm.Id);
                }
                finally
                {
                    try
                    {
                        Doc dd = (Doc)typeof(MainForm).GetProperty("Current", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(legacyMf, null);
                        dd.Dirty = false;
                    }
                    catch { }
                    legacyMf.Dispose();
                }





                // 候选校验：有效提交返回独立副本；同层重叠/缺源拒绝。
                Doc project = new Doc();
                Sheet src = new Sheet("源");
                project.Sheets.Add(src);
                SvLayerData layer = new SvLayerData("l1", "层", 1, true, SvRuleKind.Restore);
                layer.Bars.Add(new SvBarData("b1", "l1", src.Id, 0, 100));
                BeatmapDoc candidate = new BeatmapDoc("候选");
                candidate.SvLayers.Add(layer);
                BeatmapDoc applied;
                string error;
                Check("03: candidate commit ok", BeatmapEditCommit.TryCommit(project, candidate, out applied, out error), error);
                Check("03: commit returns independent copy", applied != null
                    && !object.ReferenceEquals(applied.SvLayers[0], layer)
                    && applied.SvLayers[0].Bars[0].Id == "b1", "");

                SvLayerData overlap = new SvLayerData("l2", "层2", 2, true, SvRuleKind.Restore);
                overlap.Bars.Add(new SvBarData("b2", "l2", src.Id, 0, 100));
                overlap.Bars.Add(new SvBarData("b3", "l2", src.Id, 50, 150));
                BeatmapDoc bad = new BeatmapDoc("重叠");
                bad.SvLayers.Add(overlap);
                string e2;
                BeatmapDoc a2;
                Check("03: overlap rejected", !BeatmapEditCommit.TryCommit(project, bad, out a2, out e2) && a2 == null, e2);

                SvLayerData missing = new SvLayerData("l3", "层3", 3, true, SvRuleKind.Restore);
                missing.Bars.Add(new SvBarData("b4", "l3", "missing-sheet-id", 0, 100));
                BeatmapDoc missDoc = new BeatmapDoc("缺源");
                missDoc.SvLayers.Add(missing);
                string e3;
                BeatmapDoc a3;
                Check("03: existing missing source allowed", BeatmapEditCommit.TryCommit(project, missDoc, out a3, out e3) && a3 != null, e3);

                // 候选 Id 与项目已有文档冲突必须拒绝（编辑现有文档用 replaceExistingId）。
                BeatmapDoc existing = new BeatmapDoc("已有");
                project.Beatmaps.Add(existing);
                BeatmapDoc sameId = missDoc.Clone("同Id");
                sameId.Id = existing.Id;
                string e4;
                BeatmapDoc a4;
                Check("03: duplicate candidate id rejected", !BeatmapEditCommit.TryCommit(project, sameId, out a4, out e4) && a4 == null, e4);

                var stack = new BeatmapEditUndo { Limit = 2 };
                var owner = new Doc();
                BeatmapDoc original = candidate.Clone("原");
                stack.Push(owner, original);
                original.SvLayers[0].Bars[0].StartMs = 999;
                BeatmapEditSnapshot undone;
                Check("03: undo stores an isolated snapshot", stack.TryPeek(owner, original.Id, out undone)
                    && undone.Layers[0].Bars[0].StartMs == 0, "");
                stack.Transfer(owner, original.Id, false, BeatmapEditSnapshot.Capture(original));
                BeatmapEditSnapshot edited;
                Check("03: redo stores an isolated inverse", stack.TryPeek(owner, original.Id, out edited, true)
                    && edited.Layers[0].Bars[0].StartMs == 999, "");
                Check("03: undo empty", !stack.TryPop(owner, original.Id, out undone), "");

                System.IO.File.Delete(oldPath);
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
