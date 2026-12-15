// =====================================================================================================
//  LucidFlexNoiseBot  -  noise-area momentum on MNQ for ONE LucidFlex 50K account   (NinjaTrader 8)
// -----------------------------------------------------------------------------------------------------
//  Chart:   MNQ, 30-minute bars, trading hours "CME US Index Futures ETH", at least 60 days loaded.
//  Rules:   every 30 minutes from 10:00 to 15:30 New York:
//             noise = average of |price / 9:30 open - 1| at this time of day over the last 14 sessions
//             above max(open, yesterday's 16:00 close) x (1 + noise)  -> LONG
//             below min(open, yesterday's 16:00 close) x (1 - noise)  -> SHORT
//             in between                                              -> FLAT
//           Flat at 16:00 New York. Emergency stop 750 points from entry.
//  Size:    1 MNQ. Bigger sizes blew the account more often in testing.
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
    public class LucidFlexNoiseBot : Strategy
    {
        private const int Look = 14;
        private TimeZoneInfo ny;
        private HashSet<string> skipDays;
        private List<double[]> past;          // last sessions: |move| at 10:00, 10:30 ... 16:00 (13 values)
        private double prevClose, dayOpen;
        private double[] today;
        private int seen;                     // half-hour bars seen today
        private DateTime curDay;

        [NinjaScriptProperty][Range(1, 10)]
        [Display(Name = "Contracts (MNQ)", Order = 1, GroupName = "Lucid")]
        public int Qty { get; set; }

        [NinjaScriptProperty][Range(50, 5000)]
        [Display(Name = "Emergency stop (points)", Order = 2, GroupName = "Lucid")]
        public int StopPoints { get; set; }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "LucidFlexNoiseBot";
                Description = "Noise-area momentum, 30-minute MNQ, 1 contract, flat at 4 PM New York.";
                Calculate = Calculate.OnBarClose;
                EntriesPerDirection = 1;
                EntryHandling = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy = true;
                ExitOnSessionCloseSeconds = 1500;             // safety: 4:35 PM New York, before Lucid's 4:45 PM
                BarsRequiredToTrade = 0;
                StartBehavior = StartBehavior.WaitUntilFlat;
                RealtimeErrorHandling = RealtimeErrorHandling.StopCancelClose;
                Qty = 1; StopPoints = 750;
            }
            else if (State == State.Configure)
            {
                ny = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
                past = new List<double[]>(); today = new double[13]; seen = 0; curDay = DateTime.MinValue; prevClose = double.NaN; dayOpen = double.NaN;
                // US stock-market holidays and short days: no trading (update every year)
                skipDays = new HashSet<string>(("2026-12-24 2026-12-25 2027-01-01 2027-01-18 2027-02-15 2027-03-26 2027-05-31 2027-06-18 "
                    + "2027-07-05 2027-09-06 2027-11-25 2027-11-26 2027-12-24").Split(' '));
                SetStopLoss(CalculationMode.Ticks, StopPoints * 4);
            }
        }

        protected override void OnBarUpdate()
        {
            if (BarsInProgress != 0) return;
            if (BarsPeriod.BarsPeriodType != BarsPeriodType.Minute || BarsPeriod.Value != 30)
            { if (CurrentBar == 0) Print("LucidFlexNoiseBot: use a 30-minute chart."); return; }

            DateTime end = TimeZoneInfo.ConvertTime(Time[0], TimeZoneInfo.Local, ny);   // bar END time in New York
            int mins = end.Hour * 60 + end.Minute;
            if (mins < 600 || mins > 960 || mins % 30 != 0)                             // outside 9:30 - 16:00
            {
                if (Position.MarketPosition != MarketPosition.Flat) Flatten("outside hours");
                return;
            }
            int k = (mins - 600) / 30;                                                  // 0 = 10:00 ... 12 = 16:00
            if (end.Date != curDay) { curDay = end.Date; seen = 0; dayOpen = double.NaN; }
            if (k == 0) dayOpen = Open[0];
            if (double.IsNaN(dayOpen)) return;
            today[k] = Math.Abs(Close[0] / dayOpen - 1); seen++;
            bool skip = skipDays.Contains(end.ToString("yyyy-MM-dd"));

            if (k == 12)                                                                // 16:00: flat, store the day
            {
                Flatten("4 PM");
                if (seen == 13 && !skip)
                {
                    past.Add((double[])today.Clone()); if (past.Count > Look) past.RemoveAt(0);
                    prevClose = Close[0];
                }
                return;
            }
            if (skip || past.Count < Look || double.IsNaN(prevClose)) return;

            double noise = past.Average(d => d[k]);
            double up = Math.Max(dayOpen, prevClose) * (1 + noise), lo = Math.Min(dayOpen, prevClose) * (1 - noise);
            int want = Close[0] > up ? 1 : Close[0] < lo ? -1 : 0;
            int have = Position.MarketPosition == MarketPosition.Long ? 1 : Position.MarketPosition == MarketPosition.Short ? -1 : 0;
            if (want == have) return;
            Print(string.Format("{0:yyyy-MM-dd HH:mm} NY  price {1:F2}  lines {2:F2} / {3:F2}  position {4} -> {5}", end, Close[0], lo, up, have, want));
            if (want == 1) EnterLong(Qty, "Noise long");            // also closes an open short
            else if (want == -1) EnterShort(Qty, "Noise short");    // also closes an open long
            else Flatten("back inside range");
        }

        private void Flatten(string why)
        {
            if (Position.MarketPosition == MarketPosition.Long) ExitLong(why, "Noise long");
            else if (Position.MarketPosition == MarketPosition.Short) ExitShort(why, "Noise short");
        }
    }
}
