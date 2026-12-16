// =====================================================================================================
//  LucidPortfolioBot  -  three small strategies for LucidFlex 150K accounts   (NinjaTrader 8)
// -----------------------------------------------------------------------------------------------------
//  Put this SAME bot on THREE charts of the same account. It looks at the chart's market and picks its job:
//     MNQ  Nasdaq breakout      one trade a day, 10:00-15:30 New York, own stop and take-profit, flat 16:00
//     MES  S&P dip              buys at 18:30 the evening after a weak close, stop, flat 16:00 next day
//     M2K  Russell night drift  buys at midnight New York, stop, flat 9:00
//  Every chart: 30-minute bars, trading hours "CME US Index Futures ETH", at least 60 days loaded.
//  Contracts:   "Evaluation account" ticked   -> 3 MNQ, 2 MES, 2 M2K
//               "Evaluation account" unticked -> 2 MNQ, 1 MES, 1 M2K   (funded)
//  Only for 150K accounts. It is too big for a 50K. Past results do not guarantee future results. SIM first.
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
    public class LucidPortfolioBot : Strategy
    {
        private const int Look = 14;
        private const string Sig = "Lucid portfolio";
        private TimeZoneInfo ny;
        private HashSet<string> skipDays;
        private int job;                      // 1 breakout (MNQ), 2 dip (MES), 3 night drift (M2K), 0 wrong chart
        private DateTime curDay;
        private bool traded;

        // breakout memory (9:30 - 16:00)
        private List<double[]> past;          // |move from the open| at every half hour, last sessions
        private List<double> dayRanges;
        private double dayOpen, dayHigh, dayLow, prevClose;
        private double[] today;
        private int seen;

        // dip and drift memory (whole session, 18:00 - 16:00)
        private List<double> sesRanges;
        private double sesHigh, sesLow, lastClose, lastPlace;   // lastPlace: 0 = closed at the low, 1 = at the high
        private int lateBars;                                    // bars seen from 6:00 to 16:00, to ignore short days

        [NinjaScriptProperty]
        [Display(Name = "Evaluation account (untick when funded)", Order = 1, GroupName = "Lucid")]
        public bool Evaluation { get; set; }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "LucidPortfolioBot";
                Description = "Nasdaq breakout on MNQ, S&P dip on MES, Russell night drift on M2K. For LucidFlex 150K.";
                Calculate = Calculate.OnBarClose;
                EntriesPerDirection = 1;
                EntryHandling = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy = true;
                ExitOnSessionCloseSeconds = 1500;             // safety: 4:35 PM New York, before Lucid's 4:45 PM
                BarsRequiredToTrade = 0;
                StartBehavior = StartBehavior.WaitUntilFlat;
                RealtimeErrorHandling = RealtimeErrorHandling.StopCancelClose;
                Evaluation = false;
            }
            else if (State == State.Configure)
            {
                ny = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
                past = new List<double[]>(); dayRanges = new List<double>(); sesRanges = new List<double>(); today = new double[13];
                curDay = DateTime.MinValue; dayOpen = prevClose = lastClose = lastPlace = double.NaN;
                sesHigh = double.MinValue; sesLow = double.MaxValue; job = -1;
                // US stock-market holidays and short days: no new trades (update every year)
                skipDays = new HashSet<string>(("2026-12-24 2026-12-25 2027-01-01 2027-01-18 2027-02-15 2027-03-26 2027-05-31 2027-06-18 "
                    + "2027-07-05 2027-09-06 2027-11-25 2027-11-26 2027-12-24").Split(' '));
            }
        }

        protected override void OnBarUpdate()
        {
            if (BarsInProgress != 0) return;
            if (job < 0)
            {
                string m = Instrument.MasterInstrument.Name;
                job = m == "MNQ" ? 1 : m == "MES" ? 2 : m == "M2K" ? 3 : 0;
                if (BarsPeriod.BarsPeriodType != BarsPeriodType.Minute || BarsPeriod.Value != 30) job = 0;
                if (job == 0) Print("LucidPortfolioBot: use a 30-minute chart of MNQ, MES or M2K. It will not trade here.");
            }
            if (job == 0) return;

            DateTime end = TimeZoneInfo.ConvertTime(Time[0], NinjaTrader.Core.Globals.GeneralOptions.TimeZoneInfo, ny);   // bar END, New York
            DateTime day = end.AddMinutes(-30).AddHours(6).Date;                         // trading day: 18:00 belongs to tomorrow
            int mins = end.Hour * 60 + end.Minute;                                       // 0 = midnight
            if (mins % 30 != 0) return;
            if (day != curDay)
            {
                curDay = day; traded = false; seen = 0; lateBars = 0; dayOpen = double.NaN;
                sesHigh = double.MinValue; sesLow = double.MaxValue;
            }
            bool skip = skipDays.Contains(day.ToString("yyyy-MM-dd"));
            if (job == 1) Breakout(end, mins, skip); else DipOrDrift(end, mins, skip);
        }

        // ------------------------------------------------------------------ MNQ
        private void Breakout(DateTime end, int mins, bool skip)
        {
            if (mins < 600 || mins > 960) { if (Position.MarketPosition != MarketPosition.Flat) Flatten("outside hours"); return; }
            int k = (mins - 600) / 30;                                                   // 0 = 10:00 ... 12 = 16:00
            if (k == 0) { dayOpen = Open[0]; dayHigh = High[0]; dayLow = Low[0]; }
            if (double.IsNaN(dayOpen)) return;
            dayHigh = Math.Max(dayHigh, High[0]); dayLow = Math.Min(dayLow, Low[0]);
            today[k] = Math.Abs(Close[0] / dayOpen - 1); seen++;
            if (k == 12)
            {
                Flatten("4 PM");
                if (seen == 13 && !skip)
                {
                    past.Add((double[])today.Clone()); if (past.Count > Look) past.RemoveAt(0);
                    Keep(dayRanges, (dayHigh - dayLow) / Close[0]); prevClose = Close[0];
                }
                return;
            }
            if (skip || traded || past.Count < Look || double.IsNaN(prevClose)) return;
            double noise = past.Average(d => d[k]) * 1.25;
            double up = Math.Max(dayOpen, prevClose) * (1 + noise), lo = Math.Min(dayOpen, prevClose) * (1 - noise);
            int want = Close[0] > up ? 1 : Close[0] < lo ? -1 : 0;
            if (want == 0) return;
            double range = dayRanges.Average() * prevClose;
            Enter(end, want, Evaluation ? 3 : 2, 0.20 * range, 0.60 * range);
        }

        // ------------------------------------------------------------------ MES and M2K
        private void DipOrDrift(DateTime end, int mins, bool skip)
        {
            if (mins > 960 && mins <= 1080) { if (Position.MarketPosition != MarketPosition.Flat) Flatten("outside hours"); return; }
            sesHigh = Math.Max(sesHigh, High[0]); sesLow = Math.Min(sesLow, Low[0]);
            if (mins > 360 && mins <= 960) lateBars++;

            if (job == 3 && mins >= 540 && mins <= 960 && Position.MarketPosition != MarketPosition.Flat) Flatten("9 AM");
            if (mins == 960)                                                             // 16:00: flat, store the session
            {
                Flatten("4 PM");
                if (lateBars >= 18 && sesHigh > sesLow)
                {
                    Keep(sesRanges, (sesHigh - sesLow) / Close[0]);
                    lastPlace = (Close[0] - sesLow) / (sesHigh - sesLow); lastClose = Close[0];
                }
                return;
            }
            if (skip || traded || sesRanges.Count < Look || double.IsNaN(lastClose)) return;
            bool go = job == 2 ? (mins == 1110 && lastPlace < 0.2)                       // 18:30 after a weak close
                               : (mins == 0);                                            // midnight, every night
            if (go) Enter(end, 1, Evaluation ? 2 : 1, sesRanges.Average() * lastClose, 0);
        }

        // ------------------------------------------------------------------ shared
        private void Keep(List<double> list, double v) { list.Add(v); if (list.Count > Look) list.RemoveAt(0); }

        private void Enter(DateTime end, int side, int qty, double stopPts, double targetPts)
        {
            traded = true;
            if (Position.MarketPosition != MarketPosition.Flat) return;
            int stopTicks = Math.Max(4, (int)Math.Round(stopPts / TickSize));
            SetStopLoss(Sig, CalculationMode.Ticks, stopTicks, false);
            if (targetPts > 0) SetProfitTarget(Sig, CalculationMode.Ticks, Math.Max(4, (int)Math.Round(targetPts / TickSize)));
            Print(string.Format("{0:yyyy-MM-dd HH:mm} NY  {1} {2} {3}  price {4:F2}  stop {5:F2} pts  about ${6:F0} at risk", end, side > 0 ? "BUY" : "SELL",
                qty, Instrument.MasterInstrument.Name, Close[0], stopTicks * TickSize, stopTicks * TickSize * Instrument.MasterInstrument.PointValue * qty));
            if (side > 0) EnterLong(qty, Sig); else EnterShort(qty, Sig);
        }

        private void Flatten(string why)
        {
            if (Position.MarketPosition == MarketPosition.Long) ExitLong(why, Sig);
            else if (Position.MarketPosition == MarketPosition.Short) ExitShort(why, Sig);
        }
    }
}
