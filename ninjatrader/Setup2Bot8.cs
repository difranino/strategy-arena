// =====================================================================================================
//  Setup2Bot8  -  8-strategy NQ portfolio, "Setup 2" rules   (NinjaTrader 8 strategy)
// -----------------------------------------------------------------------------------------------------
//  Chart / data:   MNQ (Micro E-mini Nasdaq-100) 60-minute bars, trading hours "CME US Index Futures ETH"
//  Strategies:     8 strategies on the hourly chart, 1 contract each (default)
//                  1 ICT OTE retracement (short)        5 Volume-profile value-area breakout (short)
//                  2 SMC order block (short)            6 20-hour breakdown (short)
//                  3 SMC change of character (short)    7 40-hour breakdown (short)
//                  4 EMA 9/21 cross (long)              8 Volume-profile value-area fade (long)
//  Exits:          initial stop = ATR(14) x strategy multiple; no fixed take-profit;
//                  once a trade is 1R in profit, a 1.5 x ATR trailing stop follows it;
//                  everything is closed at 4:00 PM New York time (Lucid requires flat by 4:45 PM).
//  Holidays:       no trading on US holiday / early-close sessions (list below).
//  Daily rules:    no NEW trades once today's closed trades are +$100 or -$500, or after 4 losses in a row.
//  News days:      no trades on CPI, jobs report (NFP) or Fed decision days (list below - keep it updated).
//
//  How it trades:  every strategy keeps its own "virtual" position and stop. The account holds the SUM of
//                  them (they can offset each other), adjusted with market orders. Stops are watched on
//                  every price change and executed with market orders.
//
//  Back-test of these exact rules (hourly NQ, May 2024 - Dec 2026, costs included) was reproduced trade
//  for trade by a bar-by-bar replica (1,303 trades). Past results do not guarantee future results.
//  Run it on a SIM / Playback account first.
// =====================================================================================================
#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using NinjaTrader.Cbi;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
#endregion

namespace NinjaTrader.NinjaScript.Strategies
{
    public class Setup2Bot8 : Strategy
    {
        // ------------------------------------------------------------------ one strategy's live trade
        private class VTrade
        {
            public int Dir;            // +1 long, -1 short
            public double EntryPx;
            public double Stop;
            public double Sd;          // initial stop distance (1R)
            public double Ext;         // best price reached
            public bool Armed;         // trailing active (after 1R)
            public double Atr;         // ATR at the signal candle
            public bool Real;          // false = "shadow" trade (blocked by daily rules, or opened before the bot went live)
            public bool LastBar;       // exit at the close of the current candle
            public bool PendingOpen;   // signal given, entry at the next candle's open
            public bool HistAllowed;   // (history replay) would have been taken under the daily rules
        }
        private class Strat
        {
            public string Name; public int Dir; public double StopMult;
            public VTrade Trade; public int ExitedOnBar = -1;
            public Strat(string n, int d, double m) { Name = n; Dir = d; StopMult = m; }
        }

        private List<Strat> strats;
        private TimeZoneInfo ny;
        private HashSet<DateTime> newsDays;

        // indicator state (all updated at each closed candle)
        private bool first = true;
        private double atr, e9, e21, prevE9, prevE21; private bool havePrevEma;
        private DateTime curSess = DateTime.MinValue;
        private double sHi, sLo;
        private double lsh = double.NaN, lsl = double.NaN, prevLsh = double.NaN, prevLsl = double.NaN;
        private int trend;
        private double sbl = double.NaN, prevSbl = double.NaN;
        private List<double> tpList = new List<double>(), vList = new List<double>();
        private double poc = double.NaN, vah = double.NaN, val = double.NaN;
        private List<DateTime> sessOfBar = new List<DateTime>();   // session key of each closed candle (by CurrentBar index)
        private List<double> hiOf = new List<double>(), loOf = new List<double>(), opOf = new List<double>(), clOf = new List<double>();
        private int closedCount = 0;          // number of closed candles processed

        // daily counters (closed trades of the current session)
        private double dayReal = 0; private int streak = 0;
        private int expectedPos = 0;           // net contracts we have asked the broker for
        private bool live = false;
        private DateTime lastProcessed = DateTime.MinValue;   // end time of the last candle already processed
        private DateTime resetForSess = DateTime.MinValue;

        // ------------------------------------------------------------------ parameters
        [NinjaScriptProperty][Range(1, 10)]
        [Display(Name = "Contracts per strategy", Order = 1, GroupName = "Setup 2")]
        public int Qty { get; set; }

        [NinjaScriptProperty][Range(0, 100000)]
        [Display(Name = "Daily profit stop ($, 0 = off)", Order = 2, GroupName = "Setup 2")]
        public double DayTarget { get; set; }

        [NinjaScriptProperty][Range(0, 100000)]
        [Display(Name = "Daily loss stop ($, 0 = off)", Order = 3, GroupName = "Setup 2")]
        public double DayLoss { get; set; }

        [NinjaScriptProperty][Range(0, 20)]
        [Display(Name = "Stop after N losses in a row (0 = off)", Order = 4, GroupName = "Setup 2")]
        public int MaxStreak { get; set; }

        [NinjaScriptProperty][Range(0.1, 10)]
        [Display(Name = "Trailing stop (x ATR)", Order = 5, GroupName = "Setup 2")]
        public double TrailAtr { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Skip CPI / jobs / Fed days", Order = 6, GroupName = "Setup 2")]
        public bool SkipNews { get; set; }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "Setup2Bot8";
                Description = "8-strategy NQ hourly portfolio with Setup 2 rules (runners, +$100 / -$500 / 4 losses).";
                Calculate = Calculate.OnPriceChange;
                IsUnmanaged = true;
                EntriesPerDirection = 1;
                IsExitOnSessionCloseStrategy = false;   // the bot flattens itself at 4:00 PM (and 4:30 PM safety)
                BarsRequiredToTrade = 0;
                StartBehavior = StartBehavior.ImmediatelySubmit;
                RealtimeErrorHandling = RealtimeErrorHandling.StopCancelClose;
                Qty = 1; DayTarget = 100; DayLoss = 500; MaxStreak = 4; TrailAtr = 1.5; SkipNews = true;
            }
            else if (State == State.Configure)
            {
                strats = new List<Strat> {
                    new Strat("ICT OTE short", -1, 1.0),
                    new Strat("SMC order block short", -1, 0.5),
                    new Strat("SMC CHoCH short", -1, 2.0),
                    new Strat("EMA 9/21 long", 1, 2.0),
                    new Strat("VP value-area breakout short", -1, 2.0),
                    new Strat("20-hour breakdown short", -1, 1.0),
                    new Strat("40-hour breakdown short", -1, 1.0),
                    new Strat("VP value-area fade long", 1, 0.5) };
                ny = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
                newsDays = new HashSet<DateTime>();
                // CPI release days
                AddDays("2026-12-10 2027-01-13 2027-02-11 2027-03-10 2027-04-13 2027-05-12 2027-06-10 2027-07-14 2027-08-11 2027-09-14 2027-10-14 2027-11-10 2027-12-10");
                // Jobs report (NFP) days
                AddDays("2026-12-04 2027-01-08 2027-02-05 2027-03-05 2027-04-02 2027-05-07 2027-06-04 2027-07-02 2027-08-06 2027-09-03 2027-10-08 2027-11-05 2027-12-03");
                // Fed (FOMC) decision days
                AddDays("2026-12-09 2027-01-27 2027-03-17 2027-04-28 2027-06-09 2027-07-28 2027-09-15 2027-11-17");
                // US holidays / early-close days (shortened CME sessions): no trading
                AddDays("2026-12-24 2026-12-25 2026-12-31 2027-01-01 2027-01-18 2027-02-15 2027-03-26 2027-05-31 2027-06-18 2027-07-05 2027-09-06 2027-11-25 2027-11-26 2027-12-24 2027-12-31");
            }
            else if (State == State.Realtime)
            {
                // anything opened while replaying history stays virtual: the bot only trades new signals
                foreach (var s in strats) if (s.Trade != null) s.Trade.Real = false;
                expectedPos = 0;
                live = true;
                if (Position.MarketPosition != MarketPosition.Flat)
                    Print("Setup2Bot8 WARNING: account already has a position in this instrument. Flatten it first.");
                Print(string.Format("Setup2Bot8 live. Contracts/strategy {0}, day +{1}/-{2}, {3} losses, trail {4}xATR",
                    Qty, DayTarget, DayLoss, MaxStreak, TrailAtr));
            }
        }

        private void AddDays(string s)
        {
            foreach (var d in s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                newsDays.Add(DateTime.ParseExact(d, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).Date);
        }

        // candle START time in New York (NinjaTrader stamps candles with their END time, in the PC's time zone)
        private DateTime StartNY(int barsAgo)
        {
            DateTime endLocal = Time[barsAgo];
            DateTime endNy = TimeZoneInfo.ConvertTime(endLocal, TimeZoneInfo.Local, ny);
            return endNy.AddMinutes(-60);
        }
        private static DateTime SessKey(DateTime startNy) { return startNy.AddHours(6).Date; }

        protected override void OnBarUpdate()
        {
            if (BarsInProgress != 0) return;
            if (BarsPeriod.BarsPeriodType != BarsPeriodType.Minute || BarsPeriod.Value != 60)
            { if (CurrentBar == 0) Print("Setup2Bot8: use a 60-minute chart."); return; }

            if (State == State.Historical)
            {
                // historical candles arrive once, at their close
                OnCandleClosed(0, false);
                return;
            }
            // real-time: process the candle that just closed when a new one opens
            if (IsFirstTickOfBar && CurrentBar > 0)
                OnCandleClosed(1, true);
            CheckStopsOnTick();
            SafetyFlat();
        }

        // ------------------------------------------------------------------ the bar-close routine
        // b = bars-ago index of the candle that just closed (0 when historical, 1 in real time)
        private void OnCandleClosed(int b, bool realtime)
        {
            if (Time[b] <= lastProcessed) return;          // never process the same candle twice
            lastProcessed = Time[b];
            double o = Open[b], hi = High[b], lo = Low[b], c = Close[b], vol = Volume[b];
            DateTime st = StartNY(b);
            DateTime sk = SessKey(st);
            if (sk != curSess && resetForSess != sk) { dayReal = 0; streak = 0; resetForSess = sk; }
            int hr = st.Hour;
            double pc = closedCount > 0 ? clOf[closedCount - 1] : double.NaN;
            int i = closedCount;   // index of this candle in our own arrays

            // ATR (Wilder 14)
            double tr = closedCount == 0 ? hi - lo : Math.Max(hi - lo, Math.Max(Math.Abs(hi - pc), Math.Abs(lo - pc)));
            atr = first ? tr : atr + (tr - atr) / 14.0;

            // ---- 1) manage open trades on this candle
            foreach (var s in strats)
            {
                var t = s.Trade; if (t == null) continue;
                if (t.PendingOpen) StartTrade(s, o);       // history replay: entry at this candle's open
                double exitPx = double.NaN;
                if (t.Dir == 1)
                {
                    if (lo <= t.Stop) exitPx = Math.Min(o, t.Stop);
                    else { t.Ext = Math.Max(t.Ext, hi); if (t.Ext - t.EntryPx >= t.Sd) t.Armed = true; if (t.Armed) t.Stop = Math.Max(t.Stop, t.Ext - TrailAtr * t.Atr); }
                }
                else
                {
                    if (hi >= t.Stop) exitPx = Math.Max(o, t.Stop);
                    else { t.Ext = Math.Min(t.Ext, lo); if (t.EntryPx - t.Ext >= t.Sd) t.Armed = true; if (t.Armed) t.Stop = Math.Min(t.Stop, t.Ext + TrailAtr * t.Atr); }
                }
                if (double.IsNaN(exitPx) && t.LastBar) exitPx = c;
                if (!double.IsNaN(exitPx)) CloseTrade(s, exitPx, i, realtime ? "stop/4PM at candle close" : "hist");
            }

            // ---- 2) session bookkeeping and indicators
            bool newSess = sk != curSess;
            double sblNow;
            if (newSess)
            {
                if (curSess != DateTime.MinValue) ValueArea(tpList, vList, out poc, out vah, out val);
                tpList.Clear(); vList.Clear(); curSess = sk; sHi = hi; sLo = lo; trend = 0;
                lsh = double.NaN; lsl = double.NaN; sblNow = double.NaN;
            }
            else { sHi = Math.Max(sHi, hi); sLo = Math.Min(sLo, lo); sblNow = sbl; }
            tpList.Add((hi + lo + c) / 3.0); vList.Add(vol > 0 ? vol : 1.0);

            sessOfBar.Add(sk); hiOf.Add(hi); loOf.Add(lo); opOf.Add(o); clOf.Add(c);

            // swing points: the candle 2 back is a swing if it is the extreme of the last 5 (all in this session)
            if (i >= 4 && sessOfBar[i - 4] == sk)
            {
                double h2 = hiOf[i - 2], l2 = loOf[i - 2]; bool isH = true, isL = true;
                for (int k = i - 4; k <= i; k++) { if (hiOf[k] > h2) isH = false; if (loOf[k] < l2) isL = false; }
                if (isH) lsh = h2; if (isL) lsl = l2;
            }
            bool bosUp = !double.IsNaN(prevLsh) && c > prevLsh && pc <= prevLsh;
            bool bosDn = !double.IsNaN(prevLsl) && c < prevLsl && pc >= prevLsl;
            int trendBefore = trend;
            if (bosUp) trend = 1; else if (bosDn) trend = -1;

            double rng = hi - lo;
            if (i >= 1 && !newSess && rng > 1.5 * atr && c < o && c < loOf[i - 1] && clOf[i - 1] > opOf[i - 1]) sblNow = loOf[i - 1];
            bool obShort = !double.IsNaN(prevSbl) && hi >= prevSbl && c < prevSbl && c < o;
            sbl = sblNow;

            if (first) { e9 = c; e21 = c; havePrevEma = false; }
            else { prevE9 = e9; prevE21 = e21; havePrevEma = true; e9 = e9 + (c - e9) * 2.0 / 10.0; e21 = e21 + (c - e21) * 2.0 / 22.0; }
            first = false;

            double mn20 = double.NaN, mn40 = double.NaN;
            if (i >= 20) { mn20 = double.MaxValue; for (int k = i - 20; k < i; k++) mn20 = Math.Min(mn20, loOf[k]); }
            if (i >= 40) { mn40 = double.MaxValue; for (int k = i - 40; k < i; k++) mn40 = Math.Min(mn40, loOf[k]); }
            double leg = sHi - sLo; double pos = leg > 0 ? (c - sLo) / leg : 0.5;
            bool ny9to14 = hr >= 9 && hr <= 14;

            bool[] sig = new bool[8];
            sig[0] = leg > 2 * atr && pos > 0.62 && pos < 0.79 && c < o && trendBefore <= 0;          // ICT OTE short
            sig[1] = obShort;                                                                        // SMC order block short
            sig[2] = bosDn && trendBefore == 1;                                                      // SMC CHoCH short
            sig[3] = havePrevEma && e9 > e21 && prevE9 <= prevE21;                                   // EMA 9/21 long
            sig[4] = !double.IsNaN(val) && pc >= val && c < val && ny9to14;                          // VP breakout short
            sig[5] = !double.IsNaN(mn20) && c < mn20;                                                // 20-hour breakdown short
            sig[6] = !double.IsNaN(mn40) && c < mn40;                                                // 40-hour breakdown short
            sig[7] = !double.IsNaN(val) && pc < val && c > val && c < poc;                           // VP fade long

            prevLsh = lsh; prevLsl = lsl; prevSbl = sbl;
            closedCount++;

            // ---- 3) new signals -> enter at the next candle's open
            DateTime nextStart = st.AddMinutes(60);
            DateTime nextSk = SessKey(nextStart);
            bool nextNewSess = nextSk != sk || nextStart.Hour == 17;    // the 4 PM candle is the session's last
            bool lastBar = hr == 15 || nextNewSess;
            int nh = nextStart.Hour;
            bool canNext = (nh >= 18 || nh <= 15) && !(SkipNews && newsDays.Contains(nextSk));
            if (nextNewSess) { dayReal = 0; streak = 0; resetForSess = nextSk; }
            for (int k = 0; k < 8; k++)
            {
                var s = strats[k];
                if (s.Trade != null || s.ExitedOnBar == i || !sig[k] || lastBar || !canNext || atr * s.StopMult <= 0) continue;
                bool allowed = (DayTarget <= 0 || dayReal < DayTarget) && (DayLoss <= 0 || dayReal > -DayLoss) && (MaxStreak <= 0 || streak < MaxStreak);
                double entry = realtime ? Close[0] : double.NaN;    // real time: price now (= the new candle's open)
                s.Trade = new VTrade { Dir = s.Dir, Sd = atr * s.StopMult, Atr = atr, Armed = false, Real = allowed && realtime, LastBar = false };
                s.Trade.PendingOpen = true;
                if (realtime) StartTrade(s, entry);
                else s.Trade.HistAllowed = allowed;
            }
            // the trade is closed at the close of the candle starting 3 PM (= 4:00 PM New York)
            bool nbLast = nh == 15;
            foreach (var s in strats) if (s.Trade != null) s.Trade.LastBar = nbLast;
            SyncPosition();
        }

        // fills the entry of a trade opened at the previous close (historical: next candle's open)
        private void StartTrade(Strat s, double px)
        {
            var t = s.Trade;
            t.EntryPx = px; t.Ext = px; t.Stop = px - t.Dir * t.Sd; t.PendingOpen = false;
            if (t.Real) Print(string.Format("{0}  ENTER {1} {2} @ {3:F2}  stop {4:F2}", Time[0], s.Name, t.Dir > 0 ? "LONG" : "SHORT", px, t.Stop));
        }

        private void CloseTrade(Strat s, double px, int barIndex, string why)
        {
            var t = s.Trade; if (t == null) return;
            if (t.Real || t.HistAllowed)
            {
                double usd = t.Dir * (px - t.EntryPx) * Instrument.MasterInstrument.PointValue * Qty - 1.5 * Instrument.MasterInstrument.PointValue * Qty;
                dayReal += usd; streak = usd < 0 ? streak + 1 : 0;
                if (t.Real) Print(string.Format("{0}  EXIT  {1} @ {2:F2}  ${3:F0}  ({4})  day ${5:F0}, losses in a row {6}", Time[0], s.Name, px, usd, why, dayReal, streak));
            }
            s.Trade = null; s.ExitedOnBar = barIndex;
        }

        // ------------------------------------------------------------------ real-time stop checks
        private void CheckStopsOnTick()
        {
            if (!live) return;
            double p = Close[0]; bool changed = false;
            foreach (var s in strats)
            {
                var t = s.Trade; if (t == null || t.PendingOpen) continue;
                bool hit = t.Dir == 1 ? p <= t.Stop : p >= t.Stop;
                if (hit) { CloseTrade(s, p, closedCount, "stop"); changed = true; }
            }
            if (changed) SyncPosition();
        }

        // safety: never hold anything during the 4 PM - 5 PM New York candle (Lucid closes positions at 4:45 PM)
        private void SafetyFlat()
        {
            if (!live) return;
            if (StartNY(0).Hour == 16)
            {
                bool any = false;
                foreach (var s in strats) if (s.Trade != null) { CloseTrade(s, Close[0], closedCount, "4 PM safety"); any = true; }
                if (any) SyncPosition();
            }
        }

        // ------------------------------------------------------------------ account = sum of the strategies
        private void SyncPosition()
        {
            if (!live) return;
            int target = 0;
            foreach (var s in strats) if (s.Trade != null && s.Trade.Real) target += s.Trade.Dir * Qty;
            int delta = target - expectedPos;
            if (delta == 0) return;
            if (delta > 0)
            {
                int cover = expectedPos < 0 ? Math.Min(-expectedPos, delta) : 0;
                if (cover > 0) SubmitOrderUnmanaged(0, OrderAction.BuyToCover, OrderType.Market, cover, 0, 0, "", "S2 cover");
                if (delta - cover > 0) SubmitOrderUnmanaged(0, OrderAction.Buy, OrderType.Market, delta - cover, 0, 0, "", "S2 buy");
            }
            else
            {
                int d = -delta;
                int sell = expectedPos > 0 ? Math.Min(expectedPos, d) : 0;
                if (sell > 0) SubmitOrderUnmanaged(0, OrderAction.Sell, OrderType.Market, sell, 0, 0, "", "S2 sell");
                if (d - sell > 0) SubmitOrderUnmanaged(0, OrderAction.SellShort, OrderType.Market, d - sell, 0, 0, "", "S2 short");
            }
            Print(string.Format("{0}  NET POSITION {1} -> {2}", Time[0], expectedPos, target));
            expectedPos = target;
        }

        // ------------------------------------------------------------------ volume profile (70% value area, 40 price bins)
        private static void ValueArea(List<double> p, List<double> v, out double poc, out double vah, out double val)
        {
            poc = vah = val = double.NaN;
            if (p.Count < 3 || v.Sum() <= 0) return;
            const int bins = 40;
            double mn = p.Min(), mx = p.Max() + 1e-9;
            double[] edges = new double[bins + 1];
            for (int k = 0; k <= bins; k++) edges[k] = mn + (mx - mn) * k / bins;
            double[] hist = new double[bins];
            for (int k = 0; k < p.Count; k++)
            {
                int ix = Array.BinarySearch(edges, p[k]);
                if (ix < 0) ix = ~ix;            // first edge >= price
                ix = Math.Max(0, Math.Min(bins - 1, ix - 1));
                hist[ix] += v[k];
            }
            int pk = 0; for (int k = 1; k < bins; k++) if (hist[k] > hist[pk]) pk = k;
            int a = pk, b = pk; double tot = hist.Sum(), acc = hist[pk];
            while (acc < 0.7 * tot && (a > 0 || b < bins - 1))
            {
                double x = a > 0 ? hist[a - 1] : -1, y = b < bins - 1 ? hist[b + 1] : -1;
                if (y >= x) { b++; acc += y; } else { a--; acc += x; }
            }
            poc = (edges[pk] + edges[pk + 1]) / 2.0; vah = edges[b + 1]; val = edges[a];
        }
    }
}
