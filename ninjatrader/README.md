# Setup2Bot8 (NinjaTrader 8)

8 hourly NQ strategies with Setup 2 rules: 1 MNQ each, 1.5×ATR trailing runners (no fixed take-profit), no new trades after +$100 or −$500 closed P&L or 4 losses in a row, no trading on CPI / jobs / Fed / holiday days, flat at 4:00 PM New York.

## Install
1. NinjaTrader 8 → **New → NinjaScript Editor** → right-click **Strategies** → **New Strategy** → name it `Setup2Bot8` → Finish.
2. Select all the text in the new file, paste the contents of `Setup2Bot8.cs` over it, and press **F5** to compile. If errors show at the bottom, screenshot them.
3. Open an **MNQ 60-minute** chart with trading hours **CME US Index Futures ETH**, and at least 60 days loaded.
4. Right-click the chart → **Strategies** → add **Setup2Bot8** → choose the account → **Enabled** → OK.
5. Watch **New → NinjaScript Output** for ENTER / EXIT / NET POSITION lines.

Start on a **Sim101** or **Playback** account for a week before using the Lucid account. Keep the news-day list at the top of the file updated each year.

# Setup1LadderBot8 (NinjaTrader 8) — recommended

Same 8 strategies with **Setup 1** exits (each strategy's own stop and take-profit) plus the **daily profit ladder**: at +$100 for the day the day's stop moves to $0, at +$400 to +$250; if the day falls back to that level everything is closed and the bot stops for the day. No new trades after −$500 closed or 3 losses in a row. Same CPI / jobs / Fed / holiday skip list and 4:00 PM flat.

Install exactly like Setup2Bot8 (name the new strategy `Setup1LadderBot8`). Use one bot per account; don't run both bots, or Orion, on the same account.
