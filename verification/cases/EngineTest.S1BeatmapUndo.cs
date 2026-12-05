using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static bool HasUndoTestInitialLayer(BeatmapDoc doc, string id, int count)
        {
            return doc != null && doc.SvLayers.Count == count && doc.SvLayers[0].Id == id
                && doc.SvLayers[0].Name == "图层1" && doc.SvLayers[0].MappingItemCount == 0;
        }

        static void RunSection_66()
        {
            string sample = SampleChartPath;
            if (!System.IO.File.Exists(sample))
            {
                Check("03B: sample_4k.osu fixture exists", false, sample);
                return;
            }
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "s103b_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            MainForm mf = new MainForm();
            int originalUndoLimit = GlobalSettings.UndoLimit;
            try
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);
                mf.Show();
                Application.DoEvents();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                MethodInfo load = typeof(MainForm).GetMethod("LoadBeatmapFile",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                load.Invoke(mf, new object[] { sample });
                Application.DoEvents();

                // 真实生产路由：加载实际谱面 → 候选提交 → Undo。
                BeatmapDoc target = (BeatmapDoc)typeof(MainForm).GetMethod("CurrentBeatmapDoc",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(mf, null);
                Check("03B: current beatmap doc exists", target != null, "");
                if (target == null) return;
                string initialLayerId = target.SvLayers.Count == 1 ? target.SvLayers[0].Id : null;
                bool hasInitialLayer = initialLayerId != null && HasUndoTestInitialLayer(target, initialLayerId, 1);
                Check("03B: imported chart keeps its blank starting layer", hasInitialLayer, "");
                if (!hasInitialLayer) return;
                Sheet source = new Sheet("03B源");
                mf.GetType().GetProperty("Current", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(mf, null);
                Doc project = (Doc)typeof(MainForm).GetProperty("Current",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mf, null);
                project.Sheets.Add(source);
                target.PositionMs = 1500;
                target.BeatDivisor = 6;
                target.PlaybackSpeed = 0.7;
                target.ZoomSpanMs = 4000;

                BeatmapDoc candidate = target.Clone("候选");
                SvLayerData layer = new SvLayerData("l1", "层1", 1, true, SvRuleKind.Restore);
                SvBarData b1 = new SvBarData("b1", "l1", source.Id, 0, 100);
                b1.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                layer.Bars.Add(b1);
                candidate.SvLayers.Add(layer);
                string error;
                Check("03B: production commit ok", mf.TryCommitBeatmapEdit(candidate, out error), error);
                Check("03B: commit writes layers only", HasUndoTestInitialLayer(target, initialLayerId, 2)
                    && target.SvLayers[1].Id == layer.Id && target.SvLayers[1].Bars.Count == 1
                    && target.SvLayers[1].Bars[0].SourceSheetId == source.Id, "");
                Check("03B: commit keeps view fields", target.PositionMs == 1500 && target.BeatDivisor == 6
                    && Math.Abs(target.PlaybackSpeed - 0.7) < 1e-9 && Math.Abs(target.ZoomSpanMs - 4000) < 0.5, "");
                Check("03B: commit marks dirty", project.Dirty, "");

                Check("03B: production undo ok", mf.TryUndoBeatmapEdit(), "");
                Check("03B: undo removes edit data", HasUndoTestInitialLayer(target, initialLayerId, 1), "");
                Check("03B: undo keeps view fields", target.PositionMs == 1500 && target.BeatDivisor == 6
                    && Math.Abs(target.PlaybackSpeed - 0.7) < 1e-9 && Math.Abs(target.ZoomSpanMs - 4000) < 0.5, "");

                // 失败不得推进 Undo/部分写入；先制造一个可撤销提交，再失败提交，Undo 必须仍回到该提交前。
                BeatmapDoc ok1 = target.Clone("ok1");
                ok1.SvLayers.Add(new SvLayerData("a", "A", 1, true, SvRuleKind.Restore));
                Check("03B: second commit ok", mf.TryCommitBeatmapEdit(ok1, out error), error);
                BeatmapDoc bad = target.Clone("bad");
                SvLayerData ol = new SvLayerData("bad", "bad", 1, true, SvRuleKind.Restore);
                SvBarData badX = new SvBarData("x", "bad", source.Id, 0, 100);
                badX.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                ol.Bars.Add(badX);
                SvBarData badY = new SvBarData("y", "bad", source.Id, 50, 150);
                badY.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                ol.Bars.Add(badY);
                bad.SvLayers.Clear(); bad.SvLayers.Add(ol);
                Check("03B: invalid candidate rejected", !mf.TryCommitBeatmapEdit(bad, out error), error);
                Check("03B: failed commit no partial write", HasUndoTestInitialLayer(target, initialLayerId, 2)
                    && target.SvLayers[1].Id == "a", "");
                Check("03B: failed commit not pushed", mf.TryUndoBeatmapEdit(), "");
                Check("03B: undo after failed commit correct", HasUndoTestInitialLayer(target, initialLayerId, 1), "");

                // 同项目不同 BeatmapDoc Id 的 Undo 隔离（同路径也隔离）。
                BeatmapDoc other = target.Clone("other");
                other.Id = Guid.NewGuid().ToString("N");
                project.Beatmaps.Add(other);
                BeatmapEditUndo manager = new BeatmapEditUndo();
                manager.Push(project, target);
                BeatmapEditSnapshot snap;
                Check("03B: undo manager doc isolation", !manager.TryPop(project, other.Id, out snap), "");

                // 替换目标缺失/重复拒绝。
                Doc p = new Doc();
                BeatmapDoc t = new BeatmapDoc("t");
                p.Beatmaps.Add(t);
                BeatmapDoc c = t.Clone("c");
                BeatmapDoc applied;
                string e2;
                Check("03B: missing replace target rejected",
                    !BeatmapEditCommit.TryCommitForEdit(p, new BeatmapDoc("missing"), c, out applied, out e2), e2);
                p.Beatmaps.Add(t); // 同 Id 重复
                Check("03B: duplicate replace target rejected",
                    !BeatmapEditCommit.TryCommitForEdit(p, t, c, out applied, out e2), e2);
                BeatmapDoc nullLayers = t.Clone("null");
                Doc pNull = new Doc();
                BeatmapDoc tNull = new BeatmapDoc("null-target");
                pNull.Beatmaps.Add(tNull);
                nullLayers.Id = tNull.Id;
                nullLayers.SvLayers = null;
                string e6;
                BeatmapDoc a6;
                Check("03B: null layers rejected",
                    !BeatmapEditCommit.TryCommitForEdit(pNull, tNull, nullLayers, out a6, out e6), e6);

                // 多步/限长与项目隔离。
                BeatmapEditUndo limited = new BeatmapEditUndo();
                limited.Limit = 2;
                Doc project2 = new Doc();
                BeatmapDoc doc2 = new BeatmapDoc("doc2");
                project2.Beatmaps.Add(doc2);
                for (int i = 0; i < 5; i++) limited.Push(project2, doc2);
                Check("03B: undo limit", limited.Count(project2, doc2.Id) == 2, "");
                Doc otherProject = new Doc();
                otherProject.Beatmaps.Add(new BeatmapDoc("other"));
                Check("03B: project isolation", limited.Count(otherProject, doc2.Id) == 0, "");
                BeatmapEditSnapshot dummy;
                Check("03B: pop isolated", !limited.TryPop(otherProject, doc2.Id, out dummy), "");
                limited.ClearDoc(project2, doc2.Id);
                Check("03B: clear doc", limited.Count(project2, doc2.Id) == 0, "");

                // 新选缺源拒绝，既有缺源尸体放行。
                Doc srcProj = new Doc();
                Sheet known = new Sheet("已知源");
                srcProj.Sheets.Add(known);
                BeatmapDoc oldDoc = new BeatmapDoc("旧文档");
                SvLayerData oldLayer = new SvLayerData("old", "旧", 1, true, SvRuleKind.Restore);
                oldLayer.Bars.Add(new SvBarData("oldBar", "old", "deleted-sheet", 0, 100));
                oldDoc.SvLayers.Add(oldLayer);
                srcProj.Beatmaps.Add(oldDoc);
                BeatmapDoc keepMissing = oldDoc.Clone("keep");
                BeatmapDoc keepApplied;
                Check("03B: existing missing corpse allowed",
                    BeatmapEditCommit.TryCommitForEdit(srcProj, oldDoc, keepMissing, out keepApplied, out e2), e2);
                BeatmapDoc newMissing = oldDoc.Clone("new");
                SvBarData newMissingBar = new SvBarData("newBar", "old", "another-missing", 200, 300);
                newMissingBar.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                newMissing.SvLayers[0].Bars.Add(newMissingBar);
                string e5;
                BeatmapDoc a5;
                Check("03B: new missing source rejected",
                    !BeatmapEditCommit.TryCommitForEdit(srcProj, oldDoc, newMissing, out a5, out e5) && a5 == null, e5);

                // 编辑提交不回滚源图案内容/视角，保存后编辑数据正确。
                int sheetsBefore = project.Sheets.Count;
                BeatmapDoc saveDoc = target.Clone("save");
                saveDoc.SvLayers.Add(new SvLayerData("saveLayer", "保存层", 1, true, SvRuleKind.Restore));
                Check("03B: commit before save", mf.TryCommitBeatmapEdit(saveDoc, out error), error);
                string savePath = System.IO.Path.Combine(dir, "03b.svproj");
                ProjectFile.Save(project, savePath);
                Doc re = ProjectFile.Load(savePath);
                BeatmapDoc reDoc = re.FindBeatmapById(target.Id);
                Check("03B: saved edit data survives reopen", HasUndoTestInitialLayer(reDoc, initialLayerId, 2)
                    && reDoc.SvLayers[1].Id == "saveLayer", "");
                Check("03B: pattern content unchanged", project.Sheets.Count == sheetsBefore, "");

                // 真实 ProcessCmdKey Ctrl+Z 路由：谱面视图必须走 Beatmap 编辑 Undo，而非图案 Undo。
                BeatmapDoc routeDoc = target.Clone("route");
                routeDoc.SvLayers.Add(new SvLayerData("routeLayer", "路由层", 1, true, SvRuleKind.Restore));
                Check("03B: route commit", mf.TryCommitBeatmapEdit(routeDoc, out error), error);
                Message msg = new Message();
                object handledObj = typeof(MainForm).GetMethod("ProcessCmdKey",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mf, new object[] { msg, Keys.Control | Keys.Z });
                Check("03B: Ctrl+Z routed to beatmap undo", handledObj is bool && (bool)handledObj
                    && HasUndoTestInitialLayer(target, initialLayerId, 2) && target.SvLayers[1].Id == "saveLayer", "");
                while (mf.TryUndoBeatmapEdit()) { }
                mf.TryUndoBeatmapEdit();
                Label status = (Label)typeof(MainForm).GetField("_status",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mf);
                Check("03B: undo empty keeps preview status", status != null
                    && status.Text.Contains("谱面预览"), status == null ? "no status" : status.Text);

                // 写入阶段注入失败：target/Undo/Dirty/Path 均不得部分改变。
                BeatmapDoc baseDoc = target.Clone("base");
                baseDoc.SvLayers.Add(new SvLayerData("baseLayer", "基线层", 1, true, SvRuleKind.Restore));
                Check("03B: atomic baseline commit", mf.TryCommitBeatmapEdit(baseDoc, out error), error);
                project.Dirty = false;
                BeatmapDoc failDoc = target.Clone("fail");
                failDoc.SvLayers.Add(new SvLayerData("failLayer", "失败层", 1, true, SvRuleKind.Restore));
                string failError;
                bool failOk = mf.TryCommitBeatmapEdit(failDoc, delegate { throw new InvalidOperationException("inject"); }, out failError);
                Check("03B: injected write failure rejected", !failOk && !string.IsNullOrEmpty(failError), failError);
                Check("03B: injected failure atomic target", HasUndoTestInitialLayer(target, initialLayerId, 2)
                    && target.SvLayers[1].Id == "baseLayer", "");
                Check("03B: injected failure dirty unchanged", !project.Dirty, "");
                Check("03B: injected failure path unchanged", target.ChartPath == sample, "");
                Check("03B: injected failure doesn't consume undo", mf.TryUndoBeatmapEdit()
                    && HasUndoTestInitialLayer(target, initialLayerId, 1), "");

                // A failed write at capacity must preserve every old state, including the bottom.
                GlobalSettings.UndoLimit = 3;
                for (int i = 0; i < 3; i++)
                {
                    BeatmapDoc h = target.Clone("history");
                    h.SvLayers.Clear();
                    h.SvLayers.Add(new SvLayerData("h" + i, "history", i, true, SvRuleKind.Restore));
                    Check("03B: fill history " + i, mf.TryCommitBeatmapEdit(h, out error), error);
                }
                BeatmapEditUndo liveUndo = (BeatmapEditUndo)typeof(MainForm).GetField("_beatmapEditUndo",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mf);
                List<SvLayerData> beforeLayers = target.SvLayers;
                project.Dirty = false;
                typeof(MainForm).GetMethod("RefreshDocTabs", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mf, null);
                typeof(MainForm).GetMethod("UpdateTitle", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mf, null);
                ProjectTabs projectTabs = (ProjectTabs)typeof(MainForm).GetField("_docTabs",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mf);
                string cleanTitle = mf.Text;
                string cleanTabs = string.Join("|", projectTabs.Names.ToArray());
                Check("03B: rollback UI baseline clean", !cleanTitle.Contains(" *") && !cleanTabs.Contains(" *"), "");
                Check("03B: full history write failure", !mf.TryCommitBeatmapEdit(failDoc,
                    delegate { throw new InvalidOperationException("full-stack"); }, out error), error);
                Check("03B: full history retained count and identity", liveUndo.Count(project, target.Id) == 3
                    && object.ReferenceEquals(beforeLayers, target.SvLayers) && !project.Dirty && target.ChartPath == sample, "");
                Check("03B: dirty refresh failure rejected", !mf.TryCommitBeatmapEdit(failDoc, null,
                    delegate { throw new InvalidOperationException("after-dirty-refresh"); }, out error), error);
                Check("03B: dirty refresh failure restores all", liveUndo.Count(project, target.Id) == 3
                    && object.ReferenceEquals(beforeLayers, target.SvLayers) && !project.Dirty && target.ChartPath == sample, "");
                Check("03B: failed commit restores title and project tab indicators", mf.Text == cleanTitle
                    && string.Join("|", projectTabs.Names.ToArray()) == cleanTabs, mf.Text);
                Check("03B: undo refresh failure rejected", !mf.TryUndoBeatmapEdit(
                    delegate { throw new InvalidOperationException("undo-refresh"); }), "");
                Check("03B: failed undo preserves snapshot and target", liveUndo.Count(project, target.Id) == 3
                    && object.ReferenceEquals(beforeLayers, target.SvLayers) && !project.Dirty && target.ChartPath == sample, "");
                Check("03B: failed undo restores title and project tab indicators", mf.Text == cleanTitle
                    && string.Join("|", projectTabs.Names.ToArray()) == cleanTabs, mf.Text);
                for (int i = 1; i >= -1; i--)
                {
                    Check("03B: history order after failures " + i, mf.TryUndoBeatmapEdit()
                        && (i < 0 ? HasUndoTestInitialLayer(target, initialLayerId, 1) : target.SvLayers.Count == 1
                            && target.SvLayers[0].Id == "h" + i), "");
                }
                Check("03B: history exhausted exactly", !mf.TryUndoBeatmapEdit(), "");
                Check("03B: redo failure preserves both stacks", !mf.TransferBeatmapHistory(true,
                    delegate { throw new InvalidOperationException("redo-refresh"); }) && liveUndo.Count(project, target.Id, true) == 3
                    && liveUndo.Count(project, target.Id) == 0, "");
                for (int i = 0; i < 3; i++)
                    Check("03B: redo order " + i, mf.TransferBeatmapHistory(true, null) && target.SvLayers[0].Id == "h" + i, "");
                Check("03B: redo exhausted", !mf.TransferBeatmapHistory(true, null), "");
                while (mf.TryUndoBeatmapEdit()) { }

                // Existing corpse identity is retained; it is not a document-wide source exemption.
                Sheet deletedSource = new Sheet("deleted source");
                project.Sheets.Add(deletedSource);
                BeatmapDoc corpses = target.Clone("corpses");
                SvLayerData corpseLayer = new SvLayerData("corpse-layer", "corpse", 1, true, SvRuleKind.Restore);
                SvBarData corpseA = new SvBarData("corpse-A", corpseLayer.Id, deletedSource.Id, 0, 100);
                corpseA.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                corpseLayer.Bars.Add(corpseA);
                SvBarData liveB = new SvBarData("live-B", corpseLayer.Id, source.Id, 200, 300);
                liveB.RuleOverride = SvRuleKind.KeepBase;     // CR-077：新 bar 必须显式规则
                corpseLayer.Bars.Add(liveB);
                corpses.SvLayers.Add(corpseLayer);
                bool sourceCommitted = mf.TryCommitBeatmapEdit(corpses, out error);
                Check("03B: source baseline commit", sourceCommitted, error);
                if (!sourceCommitted) return;
                project.Sheets.Remove(deletedSource);
                beforeLayers = target.SvLayers;
                int beforeCount = liveUndo.Count(project, target.Id);
                project.Dirty = false;
                BeatmapDoc changedSource = target.Clone("changed-source");
                changedSource.SvLayers.Find(l => l.Id == corpseLayer.Id).Bars[1].SourceSheetId = deletedSource.Id;
                Check("03B: selecting existing corpse source rejected", !mf.TryCommitBeatmapEdit(changedSource, out error), error);
                BeatmapDoc addedCorpse = target.Clone("added-corpse");
                SvBarData newCorpse = new SvBarData("new-corpse", corpseLayer.Id, deletedSource.Id, 400, 500);
                newCorpse.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                addedCorpse.SvLayers.Find(l => l.Id == corpseLayer.Id).Bars.Add(newCorpse);
                Check("03B: new bar cannot reuse corpse source", !mf.TryCommitBeatmapEdit(addedCorpse, out error), error);
                BeatmapDoc duplicateCorpse = target.Clone("duplicate-corpse");
                SvBarData duplicateCorpseBar = new SvBarData("corpse-A", corpseLayer.Id, deletedSource.Id, 400, 500);
                duplicateCorpseBar.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                duplicateCorpse.SvLayers.Find(l => l.Id == corpseLayer.Id).Bars.Add(duplicateCorpseBar);
                Check("03B: duplicate corpse identity rejected", !mf.TryCommitBeatmapEdit(duplicateCorpse, out error), error);
                Check("03B: rejected sources preserve data dirty path history", object.ReferenceEquals(beforeLayers, target.SvLayers)
                    && !project.Dirty && target.ChartPath == sample && liveUndo.Count(project, target.Id) == beforeCount, "");
                BeatmapDoc movedCorpse = target.Clone("moved-corpse");
                SvLayerData sourceLayer = movedCorpse.SvLayers.Find(l => l.Id == corpseLayer.Id);
                SvBarData moving = sourceLayer.Bars[0];
                sourceLayer.Bars.RemoveAt(0);
                SvLayerData destination = new SvLayerData("destination", "destination", 2, true, SvRuleKind.Restore);
                moving.LayerId = destination.Id; moving.StartMs = 10; moving.EndMs = 110;
                destination.Bars.Add(moving); movedCorpse.SvLayers.Add(destination);
                bool moveCommitted = mf.TryCommitBeatmapEdit(movedCorpse, out error);
                Check("03B: existing corpse can move across layers", moveCommitted, error);
                if (!moveCommitted) return;
                BeatmapDoc detachedCorpse = target.Clone("detached-corpse");
                SvBarData detached = detachedCorpse.SvLayers.Find(l => l.Id == destination.Id).Bars[0];
                detached.Detached = true;
                detached.Snapshot = new SvDetachedSnapshot(1, new SvSegmentData[] { new SvSegmentData(1, 1) });
                Check("03B: existing deleted source permits detached snapshot", mf.TryCommitBeatmapEdit(detachedCorpse, out error), error);
                BeatmapDoc validSource = target.Clone("valid-source");
                validSource.SvLayers.Find(l => l.Id == destination.Id).Bars[0].SourceSheetId = source.Id;
                Check("03B: existing bar can choose valid source", mf.TryCommitBeatmapEdit(validSource, out error), error);

                // Duplicate old identity cannot authorize a newly selected missing source either.
                SvBarData duplicateOldBar = new SvBarData("oldBar", "old", "second-missing", 200, 300);
                duplicateOldBar.RuleOverride = SvRuleKind.KeepBase;   // CR-077：新 bar 必须显式规则
                oldDoc.SvLayers[0].Bars.Add(duplicateOldBar);
                BeatmapDoc ambiguousOld = oldDoc.Clone("ambiguous");
                ambiguousOld.SvLayers[0].Bars.RemoveAt(1);
                Check("03B: ambiguous old corpse identity not exempt",
                    !BeatmapEditCommit.TryCommitForEdit(srcProj, oldDoc, ambiguousOld, out keepApplied, out e2), e2);

                var preview = (BeatmapPreview)typeof(MainForm).GetField("_beatmapPreview",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mf);
                OsuChart beforeFailedOpen = preview.Chart;
                load.Invoke(mf, new object[] { System.IO.Path.Combine(dir, "missing.osu") });
                typeof(MainForm).GetMethod("BeatmapStatusWithPrefix", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(mf, new object[] { "03B status" });
                Check("03B: prefix preserves load failure warning", status.ForeColor == Ui.Warn
                    && status.Text.StartsWith("打开谱面失败", StringComparison.Ordinal)
                    && object.ReferenceEquals(beforeFailedOpen, preview.Chart), status.Text);


            }
            finally
            {
                GlobalSettings.UndoLimit = originalUndoLimit;
                try
                {
                    BindingFlags p = BindingFlags.Instance | BindingFlags.NonPublic;
                    List<Doc> docs = (List<Doc>)typeof(MainForm).GetField("_docs", p).GetValue(mf);
                    foreach (Doc d in docs) d.Dirty = false;
                }
                catch { }
                try { mf.Dispose(); } catch { }
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
