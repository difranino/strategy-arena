# LucidPortfolioBot (NinjaTrader 8): for LucidFlex 150K

One file, three charts. It looks at the chart's market and picks its strategy. Sizes and withdrawal plan: `lucid_bot/README.md`.

1. NinjaTrader 8 -> **New -> NinjaScript Editor** -> right-click **Strategies** -> **New Strategy** -> name it `LucidPortfolioBot` -> Finish.
2. Paste the contents of `LucidPortfolioBot.cs` over everything, press **F5**.
3. Open three **30-minute** charts: **MNQ**, **MES** and **M2K**. Trading hours **CME US Index Futures ETH**, 60 days loaded.
4. Add the strategy to each chart. Account **Sim101** first. Tick **Evaluation account** for an evaluation, untick it when funded. Tick **Enabled**.
5. Leave it running day and night from Sunday evening to Friday evening. After each trade, check that a stop order shows on the chart (MNQ also has a take-profit).

Every quarter, move all three charts to the new contract month. Every year, update the holiday list in the code. Never use it on a 50K, and don't run LucidOneTradeBot on the same account.

# LucidOneTradeBot (NinjaTrader 8): for LucidFlex 50K

One Nasdaq breakout trade a day with its own stop and take-profit, flat at 4:00 PM New York. Rules and account table: `lucid_bot/README.md`.

1. NinjaTrader 8 -> **New -> NinjaScript Editor** -> right-click **Strategies** -> **New Strategy** -> name it `LucidOneTradeBot` -> Finish.
2. Paste the contents of `LucidOneTradeBot.cs` over everything, press **F5**.
3. Open an **MNQ 30-minute** chart, trading hours **CME US Index Futures ETH**, 60 days loaded.
4. Add the strategy to the chart, choose **Sim101** first, set **Contracts** and **Max risk per trade** from the table in `lucid_bot/README.md`, tick **Enabled**.
5. After a trade, check that the stop and the take-profit both show on the chart.

To test the portfolio on Sim only: add the bot to its own 30-minute chart of MES (start 930), M2K (start 930) and MGC (start 830).

Change the contract month every quarter and update the holiday list in the code every year. One bot per account.

> **Warning about the two older bots below (Dec 2026):** tested on 2016 to May 2024, years they were not tuned on, their 8 strategies lost money. Don't use them on a paid account.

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
