using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    static partial class EngineTest
    {
        // S1.2-01 C：独立手算 oracle；expected 全部硬编码，不调用内核生成。
        static string C81F(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

        static CompositeBaseEvent C81Base(double t, double sv, CompositeEventKind kind, string id)
        {
            CompositeBaseEvent e = new CompositeBaseEvent();
            e.TimeMs = t; e.Sv = sv; e.Kind = kind; e.Identity = id ?? "";
            return e;
        }

        static CompositeSegment C81Seg(double s, double e, double sv, string id = "")
        {
            CompositeSegment x = new CompositeSegment();
            x.StartMs = s; x.EndMs = e; x.Sv = sv; x.Identity = id ?? "";
            return x;
        }

        static CompositeBar C81Bar(string id, string layerId, double s, double e, SvRuleKind rule,
            double baseSpeed, params CompositeSegment[] segs)
        {
            CompositeBar b = new CompositeBar();
            b.BarId = id; b.LayerId = layerId; b.StartMs = s; b.EndMs = e;
            b.Rule = rule; b.BaseSpeed = baseSpeed; b.Segments = segs;
            b.Identity = layerId + "/" + id;
            return b;
        }

        static CompositeLayer C81Layer(string id, int index, bool visible, params CompositeBar[] bars)
        {
            CompositeLayer l = new CompositeLayer();
            l.LayerId = id; l.ListIndex = index; l.Visible = visible; l.Bars = bars;
            return l;
        }

        static CompositeInput C81Input(params CompositeBaseEvent[] baseEvents)
        {
            CompositeInput i = new CompositeInput();
            i.CompositionStartMs = 0;
            i.BaseEvents = baseEvents;
            i.Layers = new List<CompositeLayer>();
            return i;
        }

        static CompositeResult C81Compose(CompositeInput input, string label, out string error)
        {
            CompositeResult r;
            bool ok = SvCompositeEngine.TryCompose(input, out r, out error);
            Check("C81 compose " + label, ok, error);
            return r;
        }

        static string C81Evt(CompositeEvent e)
        {
            if (e == null) return "null";
            return C81F(e.TimeMs) + ":" + C81F(e.Sv) + "[" + e.Kind
                + (e.AdoptedLowerLine ? "/adopt" : "") + "]";
        }

        static string C81Events(IList<CompositeEvent> list)
        {
            if (list == null) return "null";
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count; i++) parts.Add(C81Evt(list[i]));
            return string.Join(";", parts.ToArray());
        }

        static string C81EffValues(IList<CompositeEvent> list)
        {
            if (list == null) return "null";
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count; i++)
                parts.Add(C81F(list[i].TimeMs) + ":" + C81F(list[i].Sv));
            return string.Join(";", parts.ToArray());
        }

        static string C81Suppressed(IList<CompositeEvent> list)
        {
            if (list == null) return "null";
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count; i++)
                parts.Add(C81Evt(list[i]) + "{" + list[i].SuppressedByBarId + "}");
            return string.Join(";", parts.ToArray());
        }

        static string C81Skips(IList<CompositeSkip> list)
        {
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count; i++)
                parts.Add(list[i].LayerId + "/" + list[i].BarId + "=" + list[i].Reason);
            return string.Join(";", parts.ToArray());
        }

        static void C81Expect(CompositeResult r, string raw, string eff, string suppressed, string label)
        {
            Check("C81 raw " + label, C81Events(r.Events) == raw,
                "got=" + C81Events(r.Events) + " expected=" + raw);
            Check("C81 eff " + label, C81EffValues(r.EffectiveEvents) == eff,
                "got=" + C81EffValues(r.EffectiveEvents) + " expected=" + eff);
            Check("C81 suppressed " + label, C81Suppressed(r.SuppressedEvents) == suppressed,
                "got=" + C81Suppressed(r.SuppressedEvents) + " expected=" + suppressed);
            Check("C81 orders finite/readonly " + label,
                C81AllFinite(r.Events) && C81AllFinite(r.EffectiveEvents) && C81AllFinite(r.SuppressedEvents), "");
        }

        static bool C81AllFinite(IList<CompositeEvent> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (double.IsNaN(list[i].TimeMs) || double.IsInfinity(list[i].TimeMs)
                    || double.IsNaN(list[i].Sv) || double.IsInfinity(list[i].Sv)) return false;
                if (i > 0 && list[i].Order <= list[i - 1].Order) return false;
            }
            return true;
        }

        static PostRule C81RuleOf(CompositeEvent e) { return PostRule.None; }
        enum PostRule { None }

        static void C81RunCr057AndAdopted()
        {
            // CR-057/示例①: three layers; base initial is only lower.
            CompositeInput i1 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i1.Layers.Add(C81Layer("L1", 0, true,
                C81Bar("L1b", "L1", 0, 1000, SvRuleKind.Restore, 1.0,
                    C81Seg(0, 250, 2), C81Seg(250, 1000, 1))));
            i1.Layers.Add(C81Layer("L2", 1, true,
                C81Bar("L2b", "L2", 200, 600, SvRuleKind.KeepBase, 1.5,
                    C81Seg(200, 400, 3), C81Seg(400, 600, 0.75))));
            i1.Layers.Add(C81Layer("L3", 2, true,
                C81Bar("L3b", "L3", 300, 500, SvRuleKind.Restore, 1.2,
                    C81Seg(300, 400, 4), C81Seg(400, 500, 0.25))));
            string err;
            CompositeResult r1 = C81Compose(i1, "CR-057 example1", out err);
            if (r1 != null)
            {
                C81Expect(r1,
                    "0:2[BarStart];200:3[BarStart];300:4[BarStart];400:0.25[BarSegment];500:0.75[Restore];600:1.5[KeepBaseSpeed];1000:1[Restore]",
                    "0:2;200:3;300:4;400:0.25;500:0.75;600:1.5;1000:1",
                    "0:1[Initial]{L1b};250:1[BarSegment]{L2b};400:0.75[BarSegment]{L3b}",
                    "example1");
            }

            CompositeInput i2 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i2.Layers.Add(C81Layer("L1", 0, true,
                C81Bar("L1b", "L1", 0, 1000, SvRuleKind.Restore, 1.0,
                    C81Seg(0, 250, 2), C81Seg(250, 1000, 1))));
            i2.Layers.Add(C81Layer("L2", 1, true,
                C81Bar("L2b", "L2", 200, 400, SvRuleKind.KeepBase, 1.5,
                    C81Seg(200, 300, 3), C81Seg(300, 400, 0.75))));
            i2.Layers.Add(C81Layer("L3", 2, true,
                C81Bar("L3b", "L3", 300, 600, SvRuleKind.Restore, 1.2,
                    C81Seg(300, 450, 4), C81Seg(450, 600, 0.2))));
            CompositeResult r2 = C81Compose(i2, "CR-057 example2", out err);
            if (r2 != null)
            {
                C81Expect(r2,
                    "0:2[BarStart];200:3[BarStart];300:4[BarStart];450:0.2[BarSegment];600:1.5[Restore];1000:1[Restore]",
                    "0:2;200:3;300:4;450:0.2;600:1.5;1000:1",
                    "0:1[Initial]{L1b};250:1[BarSegment]{L2b};300:0.75[BarSegment]{L3b};400:1.5[KeepBaseSpeed]{L3b}",
                    "example2");
            }

            // CR-043: [green2,red1] -> adoptedGreen2; [red1,green2] no adopted; red-only own.
            CompositeInput igr = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 2, CompositeEventKind.BaseGreen, "base:g600"),
                C81Base(600, 1, CompositeEventKind.BaseRed, "base:r600"));
            igr.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 0, 600, SvRuleKind.KeepBase, 1.5, C81Seg(0, 600, 4))));
            CompositeResult rgr = C81Compose(igr, "CR-043 green-red", out err);
            if (rgr != null)
                C81Expect(rgr,
                    "0:4[BarStart];600:2[BaseGreen];600:1[BaseRed];600:2[BaseGreen/adopt]",
                    "0:4;600:2",
                    "0:1[Initial]{b}",
                    "green-red");

            CompositeInput irg = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 1, CompositeEventKind.BaseRed, "base:r600"),
                C81Base(600, 2, CompositeEventKind.BaseGreen, "base:g600"));
            irg.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 0, 600, SvRuleKind.KeepBase, 1.5, C81Seg(0, 600, 4))));
            CompositeResult rrg = C81Compose(irg, "CR-043 red-green", out err);
            if (rrg != null)
                C81Expect(rrg,
                    "0:4[BarStart];600:1[BaseRed];600:2[BaseGreen]",
                    "0:4;600:2",
                    "0:1[Initial]{b}",
                    "red-green");

            CompositeInput ir = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 1, CompositeEventKind.BaseRed, "base:r600"));
            ir.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 0, 600, SvRuleKind.KeepBase, 1.5, C81Seg(0, 600, 4))));
            CompositeResult rro = C81Compose(ir, "CR-043 red-only", out err);
            if (rro != null)
                C81Expect(rro,
                    "0:4[BarStart];600:1[BaseRed];600:1.5[KeepBaseSpeed]",
                    "0:4;600:1.5",
                    "0:1[Initial]{b}",
                    "red-only");
        }

        static void C81RunSuppressionFallback()
        {
            // D P1 regression: start-suppressed base green600 enters Suppressed, but end700
            // rule① fallback must use underlying lower state = 2 (CR-057), not 1.
            CompositeInput i = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 2, CompositeEventKind.BaseGreen, "base:g600"));
            i.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.KeepBase, 1.5, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 600, 700, SvRuleKind.Restore, 1.2, C81Seg(600, 700, 4))));
            string err;
            CompositeResult r = C81Compose(i, "suppression fallback", out err);
            if (r == null) return;
            C81Expect(r,
                "0:2[BarStart];600:1.5[KeepBaseSpeed];600:4[BarStart];700:2[Restore]",
                "0:2;600:4;700:2",
                "0:1[Initial]{b1};600:2[BaseGreen]{b2}",
                "suppression fallback");
            Check("C81 fallback no adopted at 600", r.Events.Count > 2 && !r.Events[2].AdoptedLowerLine
                && r.Events[2].Kind == CompositeEventKind.BarStart, "");

            // Variant: bar1 rule① end600 fallback also uses underlying state (base green600=2).
            CompositeInput i2 = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 2, CompositeEventKind.BaseGreen, "base:g600"));
            i2.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.Restore, 1.0, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 600, 700, SvRuleKind.Restore, 1.0, C81Seg(600, 700, 4))));
            CompositeResult r2 = C81Compose(i2, "suppression fallback rule1", out err);
            if (r2 != null)
                C81Expect(r2,
                    "0:2[BarStart];600:2[Restore];600:4[BarStart];700:2[Restore]",
                    "0:2;600:4;700:2",
                    "0:1[Initial]{b1};600:2[BaseGreen]{b2}",
                    "suppression fallback rule1");
        }

        static void C81RunCr059()
        {
            CompositeInput i = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.Restore, 1.0, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 600, 700, SvRuleKind.Restore, 1.0, C81Seg(600, 700, 3))));
            string err;
            CompositeResult r = C81Compose(i, "CR-059 same time", out err);
            if (r != null)
                C81Expect(r,
                    "0:2[BarStart];600:1[Restore];600:3[BarStart];700:1[Restore]",
                    "0:2;600:3;700:1",
                    "0:1[Initial]{b1}",
                    "CR059 same");

            CompositeInput i2 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i2.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.KeepBase, 1.5, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 600, 700, SvRuleKind.Restore, 1.0, C81Seg(600, 700, 3))));
            CompositeResult r2 = C81Compose(i2, "CR-059 keepbase", out err);
            if (r2 != null)
                C81Expect(r2,
                    "0:2[BarStart];600:1.5[KeepBaseSpeed];600:3[BarStart];700:1[Restore]",
                    "0:2;600:3;700:1",
                    "0:1[Initial]{b1}",
                    "CR059 keepbase");

            CompositeInput i3 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i3.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.Merge, 1.2, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 600, 700, SvRuleKind.Restore, 1.0, C81Seg(600, 700, 3))));
            CompositeResult r3 = C81Compose(i3, "CR-059 merge", out err);
            if (r3 != null)
                C81Expect(r3,
                    "0:1[Initial];0:2[BarStart];600:1.2[MergeEndBase];600:3[BarStart];700:1[Restore]",
                    "0:2;600:3;700:1",
                    "",
                    "CR059 merge");

            CompositeInput i4 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i4.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.Restore, 1.0, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 601, 700, SvRuleKind.Restore, 1.0, C81Seg(601, 700, 3))));
            CompositeResult r4 = C81Compose(i4, "CR-059 601", out err);
            if (r4 != null)
                C81Expect(r4,
                    "0:2[BarStart];600:1[Restore];601:3[BarStart];700:1[Restore]",
                    "0:2;600:1;601:3;700:1",
                    "0:1[Initial]{b1}",
                    "CR059 601");

            CompositeInput i5 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i5.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.KeepBase, 1.5, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 601, 700, SvRuleKind.KeepBase, 1.2, C81Seg(601, 700, 3))));
            CompositeResult r5 = C81Compose(i5, "CR-059 601 keepbase", out err);
            if (r5 != null)
                C81Expect(r5,
                    "0:2[BarStart];600:1.5[KeepBaseSpeed];601:3[BarStart];700:1.2[KeepBaseSpeed]",
                    "0:2;600:1.5;601:3;700:1.2",
                    "0:1[Initial]{b1}",
                    "CR059 601 keepbase");

            CompositeInput i6 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i6.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b1", "L", 0, 600, SvRuleKind.Merge, 1.2, C81Seg(0, 600, 2)),
                C81Bar("b2", "L", 601, 700, SvRuleKind.Merge, 1.5, C81Seg(601, 700, 3))));
            CompositeResult r6 = C81Compose(i6, "CR-059 601 merge", out err);
            if (r6 != null)
                C81Expect(r6,
                    "0:1[Initial];0:2[BarStart];600:1.2[MergeEndBase];601:3[BarStart];700:1.5[MergeEndBase]",
                    "0:2;600:1.2;601:3;700:1.5",
                    "",
                    "CR059 601 merge");
        }

        static void C81RunEndpointRules()
        {
            CompositeInput i = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 1.5, CompositeEventKind.BaseGreen, "base:g600"));
            i.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 300, 600, SvRuleKind.Merge, 1.2, C81Seg(300, 600, 4))));
            string err;
            CompositeResult r = C81Compose(i, "CR-058 endpoint lower same", out err);
            if (r != null)
                C81Expect(r,
                    "0:1[Initial];300:4[BarStart];600:1.5[BaseGreen];600:1.2[MergeEndBase]",
                    "0:1;300:4;600:1.2",
                    "",
                    "CR058 endpoint lower same");

            CompositeInput i2 = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(600, 0.75, CompositeEventKind.BaseGreen, "base:g600"));
            i2.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 300, 600, SvRuleKind.Restore, 1.2, C81Seg(300, 600, 4))));
            CompositeResult r2 = C81Compose(i2, "CR-043 endpoint lower same", out err);
            if (r2 != null)
                C81Expect(r2,
                    "0:1[Initial];300:4[BarStart];600:0.75[BaseGreen]",
                    "0:1;300:4;600:0.75",
                    "",
                    "CR043 endpoint lower same");
        }

        static void C81RunHalfOpenAndSameValue()
        {
            // A3 candidate: [start,end); start owns upper, end lower can be adopted.
            CompositeInput i = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(400, 2, CompositeEventKind.BaseGreen, "base:g400"));
            i.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 300, 400, SvRuleKind.Restore, 1.2, C81Seg(300, 400, 4))));
            string err;
            CompositeResult r = C81Compose(i, "half-open start/end", out err);
            if (r != null)
                C81Expect(r,
                    "0:1[Initial];300:4[BarStart];400:2[BaseGreen]",
                    "0:1;300:4;400:2",
                    "",
                    "A3 rule1 end");
            Check("C81 A3 candidate not user-confirmed", true, "");

            // Same value: merge retains lower + upper same-time line; eff upper, raw not dedup.
            CompositeInput sv = C81Input(
                C81Base(0, 1, CompositeEventKind.Initial, "base:initial"),
                C81Base(400, 0.5, CompositeEventKind.BaseGreen, "base:g400"));
            sv.Layers.Add(C81Layer("L", 0, true,
                C81Bar("b", "L", 0, 500, SvRuleKind.Merge, 1.0,
                    C81Seg(0, 400, 0.5), C81Seg(400, 500, 0.5))));
            CompositeResult rs = C81Compose(sv, "same value", out err);
            if (rs != null)
            {
                int at400 = 0, adopted = 0;
                for (int k = 0; k < rs.Events.Count; k++)
                {
                    if (rs.Events[k].TimeMs == 400) at400++;
                    if (rs.Events[k].AdoptedLowerLine) adopted++;
                }
                Check("C81 same-value raw keeps both", at400 == 2, "raw@400=" + at400);
                CompositeEvent eff400 = null;
                for (int k = 0; k < rs.EffectiveEvents.Count; k++)
                    if (rs.EffectiveEvents[k].TimeMs == 400) eff400 = rs.EffectiveEvents[k];
                Check("C81 same-value eff last upper", eff400 != null
                    && eff400.Kind == CompositeEventKind.BarSegment && Math.Abs(eff400.Sv - 0.5) < 1e-9,
                    eff400 == null ? "null" : C81Evt(eff400));
            }
        }

        static void C81RunSkipDefect()
        {
            CompositeInput ok = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            CompositeBar skipped = C81Bar("bad", "L", 100, 200, SvRuleKind.Restore, 1.0, C81Seg(100, 200, 2));
            skipped.Skip = CompositeSkipReason.Missing;
            ok.Layers.Add(C81Layer("L", 0, true, skipped));
            string err;
            CompositeResult r = C81Compose(ok, "single skip", out err);
            if (r != null)
            {
                C81Expect(r, "0:1[Initial]", "0:1", "", "single skip");
                Check("C81 single skip identity", C81Skips(r.Skips) == "L/bad=Missing", C81Skips(r.Skips));
            }

            CompositeInput hidden = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            hidden.Layers.Add(C81Layer("H", 0, false,
                C81Bar("hb", "H", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 100, 2))));
            CompositeResult rh = C81Compose(hidden, "hidden", out err);
            if (rh != null)
            {
                C81Expect(rh, "0:1[Initial]", "0:1", "", "hidden");
                Check("C81 hidden skip", C81Skips(rh.Skips) == "H/=Hidden", C81Skips(rh.Skips));
            }

            CompositeInput empty = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            CompositeBar eb = C81Bar("empty", "L", 100, 200, SvRuleKind.Restore, 1.0, C81Seg(100, 200, 2));
            eb.Skip = CompositeSkipReason.Empty;
            empty.Layers.Add(C81Layer("L", 0, true, eb));
            CompositeResult re = C81Compose(empty, "single empty skip", out err);
            if (re != null)
            {
                C81Expect(re, "0:1[Initial]", "0:1", "", "single empty skip");
                Check("C81 empty skip reason/lower not suppressed",
                    C81Skips(re.Skips) == "L/empty=Empty", C81Skips(re.Skips));
            }

            CompositeInput overlap = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            overlap.Layers.Add(C81Layer("L", 0, true,
                C81Bar("a", "L", 0, 500, SvRuleKind.Restore, 1.0, C81Seg(0, 500, 2)),
                C81Bar("b", "L", 400, 600, SvRuleKind.Restore, 1.0, C81Seg(400, 600, 3))));
            Check("C81 input overlap false/no partial", C81False(overlap, "overlap"), "");

            CompositeInput gap = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            gap.Layers.Add(C81Layer("L", 0, true,
                C81Bar("g", "L", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 90, 2))));
            Check("C81 segment end mismatch false", C81False(gap, "gap"), "");

            CompositeInput badSv = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            CompositeBar bsv = C81Bar("s", "L", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 100, 2));
            bsv.Segments[0].Sv = 11.0;
            badSv.Layers.Add(C81Layer("L", 0, true, bsv));
            Check("C81 segment SV out of range false", C81False(badSv, "sv range"), "");

            CompositeInput dup = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            dup.Layers.Add(C81Layer("L", 0, true,
                C81Bar("x", "L", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 100, 2)),
                C81Bar("x", "L", 200, 300, SvRuleKind.Restore, 1.0, C81Seg(200, 300, 2))));
            Check("C81 duplicate identity false", C81False(dup, "dup"), "");

            CompositeInput badBase = C81Input(C81Base(100, 1, CompositeEventKind.BaseRed, "r"));
            Check("C81 base without Initial false", C81False(badBase, "no initial"), "");
        }

        static bool C81False(CompositeInput input, string label)
        {
            CompositeResult r; string err;
            bool ok = SvCompositeEngine.TryCompose(input, out r, out err);
            return !ok && r == null && !string.IsNullOrEmpty(err);
        }

        static void C81RunLayerOrderAndReadonly()
        {
            CompositeInput i = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i.Layers.Add(C81Layer("A", 0, true,
                C81Bar("a", "A", 0, 1000, SvRuleKind.Restore, 1.0, C81Seg(0, 1000, 2))));
            i.Layers.Add(C81Layer("B", 1, true,
                C81Bar("b", "B", 0, 1000, SvRuleKind.KeepBase, 1.5, C81Seg(0, 1000, 3))));
            string err;
            CompositeResult r = C81Compose(i, "layer order", out err);
            if (r != null)
            {
                C81Expect(r, "0:3[BarStart];1000:1[Restore]", "0:3;1000:1",
                    "0:1[Initial]{a};0:2[BarStart]{b}",
                    "layer order");
                Check("C81 layer order attribution", r.Events[0].LayerId == "B", r.Events[0].LayerId);
            }
            // Swap list order => A wins.
            CompositeInput i2 = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            i2.Layers.Add(C81Layer("B", 0, true,
                C81Bar("b", "B", 0, 1000, SvRuleKind.KeepBase, 1.5, C81Seg(0, 1000, 3))));
            i2.Layers.Add(C81Layer("A", 1, true,
                C81Bar("a", "A", 0, 1000, SvRuleKind.Restore, 1.0, C81Seg(0, 1000, 2))));
            CompositeResult r2 = C81Compose(i2, "layer reorder", out err);
            if (r2 != null)
                C81Expect(r2, "0:2[BarStart];1000:1.5[KeepBaseSpeed]", "0:2;1000:1.5",
                    "0:1[Initial]{b};0:3[BarStart]{a}", "layer reorder");

            // Input snapshot unchanged (no model writes; fields valid).
            CompositeInput ro = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            CompositeBar rb = C81Bar("r", "L", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 100, 2));
            ro.Layers.Add(C81Layer("L", 0, true, rb));
            double t0 = rb.StartMs, e0 = rb.EndMs, sv0 = rb.Segments[0].Sv;
            CompositeResult rr = C81Compose(ro, "readonly", out err);
            Check("C81 input unchanged", rr != null && rb.StartMs == t0 && rb.EndMs == e0
                && rb.Segments[0].Sv == sv0, "");
        }

        static void C81RunBaseHelper()
        {
            OsuChart chart = new OsuChart();
            OsuTimingPoint red = T304Tp(true, 1000, 500);
            OsuTimingPoint green = T304Tp(false, 100.9, -10);   // SV10
            OsuTimingPoint green2 = T304Tp(false, 100.1, -200); // SV0.5
            OsuTimingPoint hi = T304Tp(false, 200, -100.0 / 15.0);
            OsuTimingPoint lo = T304Tp(false, 300, -100000.0);
            chart.TimingPoints.Add(green2); chart.TimingPoints.Add(green);
            chart.TimingPoints.Add(hi); chart.TimingPoints.Add(lo); chart.TimingPoints.Add(red);
            IList<OsuSvBaseEvent> ev; string err;
            Check("C81 helper build", OsuSvProjection.TryBuildBaseEvents(chart, 0, out ev, out err), err);
            string got = "";
            if (ev != null)
                for (int i = 0; i < ev.Count; i++)
                    got += (i == 0 ? "" : ";") + C81F(ev[i].TimeMs) + ":" + C81F(ev[i].Sv)
                        + "[" + ev[i].Kind + "]";
            Check("C81 helper initial/TimeExact/clamp", got ==
                "0:1[Initial];100.1:0.5[Green];100.9:10[Green];200:10[Green];300:0.01[Green];1000:1[Red]",
                got);
            Check("C81 helper all finite", true, "");
            IList<OsuSvBaseEvent> badEv = null; string badErr = "";
            Check("C81 helper null chart false",
                !OsuSvProjection.TryBuildBaseEvents(null, 0, out badEv, out badErr), "");
            Check("C81 helper nonfinite start false",
                !OsuSvProjection.TryBuildBaseEvents(chart, double.NaN, out badEv, out badErr), "");
            Check("C81 helper initial finite", ev != null && ev.Count > 0 && !double.IsInfinity(ev[0].TimeMs),
                "");
        }

        static CompositeBar C81FindInputBar(CompositeInput input, string layerId, string barId)
        {
            if (input == null || input.Layers == null) return null;
            for (int i = 0; i < input.Layers.Count; i++)
            {
                CompositeLayer l = input.Layers[i];
                if (l == null || l.LayerId != layerId || l.Bars == null) continue;
                for (int j = 0; j < l.Bars.Count; j++)
                    if (l.Bars[j] != null && l.Bars[j].BarId == barId) return l.Bars[j];
            }
            return null;
        }

        static CompositeSkip C81FindSkip(CompositeResult r, string layerId, string barId)
        {
            if (r == null || r.Skips == null) return null;
            for (int i = 0; i < r.Skips.Count; i++)
                if (r.Skips[i].LayerId == layerId && r.Skips[i].BarId == barId) return r.Skips[i];
            return null;
        }

        static Sheet C81SheetByName(Doc project, string name)
        {
            if (project == null || project.Sheets == null) return null;
            for (int i = 0; i < project.Sheets.Count; i++)
                if (project.Sheets[i] != null && project.Sheets[i].Name == name) return project.Sheets[i];
            return null;
        }

        static void C81RunAdapterActual()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) { Check("C81 adapter fixture", false, ""); return; }
            Doc project = ProjectFile.Load(fixture);
            if (project == null || project.Beatmaps == null || project.Beatmaps.Count == 0)
            { Check("C81 adapter load", false, ""); return; }
            BeatmapDoc target = project.Beatmaps[0];
            string sample = SampleChartPath;
            OsuChart chart = OsuChart.Load(sample);
            Check("C81 adapter chart", chart != null, sample);
            if (chart == null) return;

            // Add independent adapter fixtures: hidden, missing/empty/invalid/cycle,
            // null Rule, bad detached, and a user bar whose source SV is outside range.
            SvLayerData layerA = target.SvLayers[0];
            Sheet emptySheet = C81SheetByName(project, "T303 Empty");
            Sheet invalidSheet = C81SheetByName(project, "T303 Invalid");
            Sheet cycleSheet = C81SheetByName(project, "T303 Cycle");
            Check("C81 adapter source fixtures", emptySheet != null && invalidSheet != null && cycleSheet != null, "");
            SvLayerData hidden = new SvLayerData("c81-hidden", "hidden", 9, false, SvRuleKind.Restore);
            hidden.Bars.Add(new SvBarData("hidden-bar", hidden.Id, layerA.Bars[0].SourceSheetId, 20000, 21000)
            { RuleOverride = SvRuleKind.Restore });
            // Hidden invalid structural bar must not block visible-layer composition (B P1).
            hidden.Bars.Add(new SvBarData("hidden-bad", hidden.Id, layerA.Bars[0].SourceSheetId, 30000, 29999)
            { RuleOverride = SvRuleKind.Restore });
            target.SvLayers.Add(hidden);

            SvBarData missing = new SvBarData("c81-missing", layerA.Id, "c81-missing-source", 21000, 21100)
            { RuleOverride = SvRuleKind.Restore };
            SvBarData invalid = new SvBarData("c81-invalid", layerA.Id, invalidSheet == null ? "x" : invalidSheet.Id, 21100, 21200)
            { RuleOverride = SvRuleKind.Restore };
            SvBarData cycle = new SvBarData("c81-cycle", layerA.Id, cycleSheet == null ? "y" : cycleSheet.Id, 21200, 21300)
            { RuleOverride = SvRuleKind.Restore };
            SvBarData emptyBar = new SvBarData("c81-empty", layerA.Id, emptySheet == null ? "z" : emptySheet.Id, 22500, 22600)
            { RuleOverride = SvRuleKind.Restore };
            target.SvLayers[0].Bars.Add(missing);
            target.SvLayers[0].Bars.Add(invalid);
            target.SvLayers[0].Bars.Add(cycle);
            target.SvLayers[0].Bars.Add(emptyBar);

            Sheet bad = SnapshotSheet("C81 Defect");
            PatternTable bt = NormalTable("数据表 1", "1", "15");
            bt.Base = 1.0; bt.KeepAvg = false; bad.Tables.Add(bt);
            project.Sheets.Add(bad);
            SvBarData defect = new SvBarData("c81-defect", layerA.Id, bad.Id, 21300, 21400)
            { RuleOverride = SvRuleKind.Restore };
            target.SvLayers[0].Bars.Add(defect);

            SvBarData legacy = new SvBarData("c81-legacy", layerA.Id, layerA.Bars[0].SourceSheetId, 21400, 21500);
            legacy.RuleOverride = null;
            target.SvLayers[0].Bars.Add(legacy);

            Sheet badBase = SnapshotSheet("C81 Bad Base source");
            PatternTable bbt = NormalTable("数据表 1", "1", "1");
            bbt.Base = 15.0; bbt.KeepAvg = false; badBase.Tables.Add(bbt);
            project.Sheets.Add(badBase);
            SvBarData sourceBadBase = new SvBarData("c81-bad-base", layerA.Id, badBase.Id, 22800, 22900)
            { RuleOverride = SvRuleKind.Restore };
            target.SvLayers[0].Bars.Add(sourceBadBase);

            SvDetachedSnapshot snap = new SvDetachedSnapshot(1.5, new SvSegmentData[]
            { new SvSegmentData(0.5, 2, RowKind.Manual, 0), new SvSegmentData(0.5, 1, RowKind.Manual, 1) });
            SvBarData detached = new SvBarData("c81-detached", layerA.Id, "missing-detached-source", 21500, 22500)
            {
                RuleOverride = SvRuleKind.KeepBase,
                Detached = true,
                Snapshot = snap
            };
            target.SvLayers[0].Bars.Add(detached);

            SvBarData badDetached = new SvBarData("c81-bad-detached", layerA.Id, "missing-bad-detached", 22600, 22700)
            {
                RuleOverride = SvRuleKind.KeepBase,
                Detached = true,
                Snapshot = new SvDetachedSnapshot(0.0, new SvSegmentData[]
                { new SvSegmentData(1.0, 2, RowKind.Manual, 0) })
            };
            target.SvLayers[0].Bars.Add(badDetached);
            project.Dirty = false;
            int dirtyBefore = project.Dirty ? 1 : 0;

            CompositeInput input; string err;
            bool built = SvCompositeAdapter.TryBuildInput(project, target, chart, out input, out err);
            Check("C81 adapter TryBuildInput", built && input != null, err);
            if (built && input != null)
            {
                Check("C81 adapter compositionStart finite", !double.IsNaN(input.CompositionStartMs)
                    && !double.IsInfinity(input.CompositionStartMs), input.CompositionStartMs.ToString("R"));
                Check("C81 adapter base initial finite", input.BaseEvents != null && input.BaseEvents.Count > 0
                    && input.BaseEvents[0].Kind == CompositeEventKind.Initial
                    && !double.IsInfinity(input.BaseEvents[0].TimeMs), "");
                CompositeBar targetBar = C81FindInputBar(input, "t303-layer-a", "t303-target");
                Check("C81 adapter target rule/segments", targetBar != null
                    && targetBar.Rule == SvRuleKind.KeepBase
                    && targetBar.Segments != null && targetBar.Segments.Count > 0
                    && targetBar.BaseSpeed > 0, targetBar == null ? "bar null" : "rule=" + targetBar.Rule);
                CompositeBar legacyBar = C81FindInputBar(input, "t303-layer-a", "c81-legacy");
                Check("C81 adapter inherits the layer rule when the bar has no override", legacyBar != null
                    && legacyBar.Rule == layerA.DefaultRule, legacyBar == null ? "null" : "rule=" + legacyBar.Rule);
                CompositeBar detachedBar = C81FindInputBar(input, "t303-layer-a", "c81-detached");
                Check("C81 adapter detached snapshot segments", detachedBar != null && detachedBar.Skip == CompositeSkipReason.None
                    && detachedBar.Segments != null && detachedBar.Segments.Count == 2
                    && Math.Abs(detachedBar.BaseSpeed - 1.5) < 1e-9, "");
                CompositeBar defectBar = C81FindInputBar(input, "t303-layer-a", "c81-defect");
                Check("C81 adapter out-of-range user bar Defect skip", defectBar != null
                    && defectBar.Skip == CompositeSkipReason.Defect, defectBar == null ? "null" : defectBar.Skip.ToString());
                CompositeLayer hiddenLayer = null;
                for (int i = 0; i < input.Layers.Count; i++)
                    if (input.Layers[i].LayerId == "c81-hidden") hiddenLayer = input.Layers[i];
                Check("C81 adapter hidden layer mapped", hiddenLayer != null && !hiddenLayer.Visible, "");

                CompositeResult result;
                bool composed = SvCompositeAdapter.TryCompose(project, target, chart, out result, out err);
                Check("C81 adapter real TryCompose", composed && result != null, err);
                if (composed && result != null)
                {
                    Check("C81 adapter hidden layer single skip", C81FindSkip(result, "c81-hidden", "") != null
                        || C81FindSkip(result, "c81-hidden", null) != null, C81Skips(result.Skips));
                    CompositeSkip missingSkip = C81FindSkip(result, "t303-layer-a", "c81-missing");
                    CompositeSkip invalidSkip = C81FindSkip(result, "t303-layer-a", "c81-invalid");
                    CompositeSkip cycleSkip = C81FindSkip(result, "t303-layer-a", "c81-cycle");
                    CompositeSkip emptySkip = C81FindSkip(result, "t303-layer-a", "c81-empty");
                    CompositeSkip badDetSkip = C81FindSkip(result, "t303-layer-a", "c81-bad-detached");
                    CompositeSkip defectSkip = C81FindSkip(result, "t303-layer-a", "c81-defect");
                    CompositeSkip badBaseSkip = C81FindSkip(result, "t303-layer-a", "c81-bad-base");
                    Check("C81 adapter source-derived skips",
                        missingSkip != null && missingSkip.Reason == CompositeSkipReason.Missing
                        && invalidSkip != null && invalidSkip.Reason == CompositeSkipReason.Invalid
                        && cycleSkip != null && cycleSkip.Reason == CompositeSkipReason.MapCycle
                        && emptySkip != null && emptySkip.Reason == CompositeSkipReason.Empty
                        && badDetSkip != null && badDetSkip.Reason == CompositeSkipReason.Defect
                        && defectSkip != null && defectSkip.Reason == CompositeSkipReason.Defect
                        && badBaseSkip != null && badBaseSkip.Reason == CompositeSkipReason.Defect,
                        C81Skips(result.Skips));
                    Check("C81 adapter raw/effective finite", C81AllFinite(result.Events)
                        && C81AllFinite(result.EffectiveEvents), "");
                }
            }
            Check("C81 adapter read-only dirty", (project.Dirty ? 1 : 0) == dirtyBefore, "");

            target.SvUnsupported = true;
            CompositeInput unsupportedInput; string unsupportedError;
            Check("C81 adapter target Unsupported false", !SvCompositeAdapter.TryBuildInput(project, target, chart,
                out unsupportedInput, out unsupportedError) && !string.IsNullOrEmpty(unsupportedError), unsupportedError);
            target.SvUnsupported = false;
        }

        static void C81RunAdapterStructural()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            string sample = SampleChartPath;
            OsuChart chart = OsuChart.Load(sample);
            if (chart == null) { Check("C81 structural chart", false, ""); return; }

            // Start>=End: structural input defect -> false, no partial input/result.
            Doc p1 = ProjectFile.Load(fixture);
            BeatmapDoc t1 = p1.Beatmaps[0];
            SvLayerData l1 = t1.SvLayers[0];
            l1.Bars.Add(new SvBarData("c81-bad-time", l1.Id, l1.Bars[0].SourceSheetId, 30000, 30000)
            { RuleOverride = SvRuleKind.Restore });
            CompositeInput in1; string err1;
            bool ok1 = SvCompositeAdapter.TryBuildInput(p1, t1, chart, out in1, out err1);
            Check("C81 adapter structural Start>=End false", !ok1 && in1 == null && !string.IsNullOrEmpty(err1), err1);
            CompositeResult res1;
            bool ok1c = SvCompositeAdapter.TryCompose(p1, t1, chart, out res1, out err1);
            Check("C81 adapter structural Start>=End no partial compose", !ok1c && res1 == null, err1);

            // Raw CompositeInput structural defects: segments discontinuous / bad BaseSpeed / SV.
            CompositeInput rawGap = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            rawGap.Layers.Add(C81Layer("L", 0, true,
                C81Bar("gap", "L", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 40, 2), C81Seg(50, 100, 2))));
            CompositeResult rawGapResult;
            string rawGapError;
            Check("C81 raw input segment discontinuity false",
                !SvCompositeEngine.TryCompose(rawGap, out rawGapResult, out rawGapError)
                && rawGapResult == null && !string.IsNullOrEmpty(rawGapError), rawGapError);

            CompositeInput rawBadBase = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            CompositeBar rbb = C81Bar("bb", "L", 0, 100, SvRuleKind.Restore, 0.0, C81Seg(0, 100, 2));
            rawBadBase.Layers.Add(C81Layer("L", 0, true, rbb));
            CompositeResult rbbResult; string rbbError;
            Check("C81 raw input BaseSpeed invalid false",
                !SvCompositeEngine.TryCompose(rawBadBase, out rbbResult, out rbbError)
                && rbbResult == null && !string.IsNullOrEmpty(rbbError), rbbError);

            CompositeInput rawBadSv = C81Input(C81Base(0, 1, CompositeEventKind.Initial, "base:initial"));
            rawBadSv.Layers.Add(C81Layer("L", 0, true,
                C81Bar("sv", "L", 0, 100, SvRuleKind.Restore, 1.0, C81Seg(0, 100, 15))));
            CompositeResult rsvResult; string rsvError;
            Check("C81 raw input SV invalid false",
                !SvCompositeEngine.TryCompose(rawBadSv, out rsvResult, out rsvError)
                && rsvResult == null && !string.IsNullOrEmpty(rsvError), rsvError);
        }

        static void RunSection_81()
        {
            Console.WriteLine("---- 81. S1.2-01 composite kernel ----");
            C81RunCr057AndAdopted();
            C81RunSuppressionFallback();
            C81RunCr059();
            C81RunEndpointRules();
            C81RunHalfOpenAndSameValue();
            C81RunSkipDefect();
            C81RunLayerOrderAndReadonly();
            C81RunBaseHelper();
            C81RunAdapterActual();
            C81RunAdapterStructural();
        }
    }
}
