# Keltner Bot (BTC + ETH, 4-hour)

A signal bot. Every 4 hours GitHub checks BTC and ETH and sends a Telegram message when you need to act. It never trades for you.

## Messages you'll get

- **NEW TRADE:** coin, long or short, rough price, stop loss, and the size to use for your risk.
- **MOVE STOP:** the new trailing stop. Only sent when it moves at least 0.25% of the price.
- **CLOSED:** the stop was hit (or the 30-day limit), with the result in R and dollars.
- **WEEKLY CHECK-IN:** on Monday mornings, what's open and your current room.

About 85 trades and 190 stop moves a year: roughly 1-2 messages a day.

## The rules

- Channel: EMA(20) +/- 2 x ATR(14) on 4-hour candles.
- Long when a candle closes above the upper line; short when it closes below the lower line. Enter at the next open.
- First stop: 1 x ATR from the signal close. Trailing stop: 3 x ATR behind the best price, moved only in your favour.
- No take-profit. Close after 30 days if still open. One trade per coin.
- Size: 3% of your loss room per trade (room = balance minus the Vest floor).

## Settings

In `.github/workflows/keltner-bot.yml`:

- `START_ROOM`: your loss room in dollars when you start (e.g. 200 for a Vest $5k Instant, 2000 for a $50k).
- `RISK_PCT`: % of room risked per trade (3 recommended).
- `START_DATE`: the day you start following it.

It uses the same `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID` secrets as the Trend Bot.

## Backtest

Binance 4h data, 0.05% fee and 0.02% slippage per side plus funding. Picked from 4,995 variants on 2018-2023 and checked on hidden 2024-2026 data.

| | Result |
|---|---|
| 2026 to 13 Dec | +66R. Run every 4h from 28 Jan with a $1,000 room at 3%: room grew to about $3,270 |
| 2024-2026 (hidden years) | about +0.36R per trade; plan on +0.28R |
| Win rate | about 30%; losing streaks up to 22 trades |

Past results don't guarantee future ones. Not financial advice.
