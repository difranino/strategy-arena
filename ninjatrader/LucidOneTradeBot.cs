// =====================================================================================================
//  LucidOneTradeBot  -  one Nasdaq breakout trade a day, for funded LucidFlex accounts   (NinjaTrader 8)
// -----------------------------------------------------------------------------------------------------
//  Chart:   MNQ (micro Nasdaq), 30-minute bars, trading hours "CME US Index Futures ETH", at least 60 days loaded.
//  Entry:   every 30 minutes from 10:00 to 15:30 New York, until one trade is taken:
//             noise = average of |price / 9:30 open - 1| at this time of day over the last 14 sessions
//             price above max(open, yesterday's 16:00 close) x (1 + 1.25 x noise)  -> BUY
//             price below min(open, yesterday's 16:00 close) x (1 - 1.25 x noise)  -> SELL SHORT
//  Exit:    stop 0.20 x and take-profit 0.60 x the average daily range (last 14 sessions, 9:30-16:00),
//           or 16:00 New York. Stop and target are real orders placed with the entry. One trade a day.
//  Size:    "Contracts" is the most it may trade; "Max risk per trade" cuts that when stops are wide (never below 1).
//             LucidFlex 50K: 1 contract, $150.   100K: 1 contract, $200.   150K: 2 contracts, $300.
//  Markets: MNQ with the day starting at 9:30 is the tested main strategy. MES and M2K (9:30) and MGC (8:30) also
//           work in this bot, but ONLY use them on Sim: adding them made the 2026 account test fail.
//  Past results do not guarantee future results. Run it on SIM first.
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
    public class LucidOneTradeBot : Strategy
    {
        private const int Look = 14;
        private const string Sig = "Lucid trade";
        private TimeZoneInfo ny;
        private HashSet<string> skipDays;
        private List<double[]> past;          // last sessions: |move| at every half hour
        private List<double> ranges;          // last sessions: (high - low) / close
        private double prevClose, dayOpen, dayHigh, dayLow;
        private double[] today;
        private int seen;
        private DateTime curDay;
        private bool traded;
        private int openMin, slots;           // day start in minutes, half hours until 16:00

        [NinjaScriptProperty][Range(1, 10)]
        [Display(Name = "Contracts (maximum)", Order = 1, GroupName = "Lucid")]
        public int Qty { get; set; }

        [NinjaScriptProperty][Range(0.5, 3.0)]
        [Display(Name = "Breakout width (x noise)", Order = 2, GroupName = "Lucid")]
        public double Width { get; set; }

        [NinjaScriptProperty][Range(0.05, 3.0)]
        [Display(Name = "Stop (x daily range)", Order = 3, GroupName = "Lucid")]
        public double StopX { get; set; }

        [NinjaScriptProperty][Range(0.05, 5.0)]
        [Display(Name = "Take-profit (x daily range)", Order = 4, GroupName = "Lucid")]
        public double TargetX { get; set; }

        [NinjaScriptProperty][Range(10, 5000)]
        [Display(Name = "Max risk per trade ($)", Order = 5, GroupName = "Lucid")]
        public int MaxRisk { get; set; }

        [NinjaScriptProperty][Range(800, 1000)]
        [Display(Name = "Day starts (New York, 930 = 9:30)", Order = 6, GroupName = "Lucid")]
        public int DayStart { get; set; }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "LucidOneTradeBot";
                Description = "One Nasdaq noise-breakout trade a day with stop and take-profit, flat at 4 PM New York.";
                Calculate = Calculate.OnBarClose;
                EntriesPerDirection = 1;
                EntryHandling = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy = true;
                ExitOnSessionCloseSeconds = 1500;             // safety: 4:35 PM New York, before Lucid's 4:45 PM
                BarsRequiredToTrade = 0;
                StartBehavior = StartBehavior.WaitUntilFlat;
                RealtimeErrorHandling = RealtimeErrorHandling.StopCancelClose;
                Qty = 1; Width = 1.25; StopX = 0.20; TargetX = 0.60; MaxRisk = 300; DayStart = 930;
            }
            else if (State == State.Configure)
            {
                ny = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
                past = new List<double[]>(); ranges = new List<double>(); openMin = DayStart / 100 * 60 + DayStart % 100; slots = (960 - openMin) / 30; today = new double[slots];
                seen = 0; curDay = DateTime.MinValue; prevClose = double.NaN; dayOpen = double.NaN; traded = false;
                // US stock-market holidays and short days: no trading (update every year)
                skipDays = new HashSet<string>(("2026-12-24 2026-12-25 2027-01-01 2027-01-18 2027-02-15 2027-03-26 2027-05-31 2027-06-18 "
                    + "2027-07-05 2027-09-06 2027-11-25 2027-11-26 2027-12-24").Split(' '));
            }
        }

        protected override void OnBarUpdate()
        {
            if (BarsInProgress != 0) return;
            if (BarsPeriod.BarsPeriodType != BarsPeriodType.Minute || BarsPeriod.Value != 30)
            { if (CurrentBar == 0) Print("LucidOneTradeBot: use a 30-minute chart."); return; }

            DateTime end = TimeZoneInfo.ConvertTime(Time[0], NinjaTrader.Core.Globals.GeneralOptions.TimeZoneInfo, ny);   // bar END time in New York
            int mins = end.Hour * 60 + end.Minute;
            if (mins <= openMin || mins > 960 || mins % 30 != 0)                        // outside the trading day
            {
                if (Position.MarketPosition != MarketPosition.Flat) Flatten("outside hours");
                return;
            }
            int k = (mins - openMin) / 30 - 1;                                          // 0 = first half hour ... slots - 1 = 16:00
            if (end.Date != curDay) { curDay = end.Date; seen = 0; dayOpen = double.NaN; traded = false; }
            if (k == 0) { dayOpen = Open[0]; dayHigh = High[0]; dayLow = Low[0]; }
            if (double.IsNaN(dayOpen)) return;
            dayHigh = Math.Max(dayHigh, High[0]); dayLow = Math.Min(dayLow, Low[0]);
            today[k] = Math.Abs(Close[0] / dayOpen - 1); seen++;
            bool skip = skipDays.Contains(end.ToString("yyyy-MM-dd"));

            if (k == slots - 1)                                                                // 16:00: flat, store the day
            {
                Flatten("4 PM");
                if (seen == slots && !skip)
                {
                    past.Add((double[])today.Clone()); if (past.Count > Look) past.RemoveAt(0);
                    ranges.Add((dayHigh - dayLow) / Close[0]); if (ranges.Count > Look) ranges.RemoveAt(0);
                    prevClose = Close[0];
                }
                return;
            }
            if (skip || traded || past.Count < Look || double.IsNaN(prevClose)) return;

            double noise = past.Average(d => d[k]) * Width;
            double up = Math.Max(dayOpen, prevClose) * (1 + noise), lo = Math.Min(dayOpen, prevClose) * (1 - noise);
            int want = Close[0] > up ? 1 : Close[0] < lo ? -1 : 0;
            if (want == 0) return;
            traded = true;
            if (Position.MarketPosition != MarketPosition.Flat) return;

            double range = ranges.Average() * prevClose;                                // average daily range in points
            int stopTicks = Math.Max(4, (int)Math.Round(StopX * range / TickSize)), targetTicks = Math.Max(4, (int)Math.Round(TargetX * range / TickSize));
            double stopCash = stopTicks * TickSize * Instrument.MasterInstrument.PointValue;   // $ at risk on one contract
            int size = Math.Max(1, Math.Min(Qty, (int)Math.Floor(MaxRisk / stopCash)));
            SetStopLoss(Sig, CalculationMode.Ticks, stopTicks, false);
            SetProfitTarget(Sig, CalculationMode.Ticks, targetTicks);
            Print(string.Format("{0:yyyy-MM-dd HH:mm} NY  {1} {2}  price {3:F2}  stop {4:F2} pts  target {5:F2} pts", end, want > 0 ? "BUY" : "SELL", size, Close[0], stopTicks * TickSize, targetTicks * TickSize));
            if (want == 1) EnterLong(size, Sig); else EnterShort(size, Sig);
        }

        private void Flatten(string why)
        {
            if (Position.MarketPosition == MarketPosition.Long) ExitLong(why, Sig);
            else if (Position.MarketPosition == MarketPosition.Short) ExitShort(why, Sig);
        }
    }
}
