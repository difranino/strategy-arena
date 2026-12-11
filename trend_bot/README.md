# Trend Bot (BTC + ETH)

A signal bot. Every 4 hours, GitHub works out the position to hold in BTC and ETH and sends a Telegram message **only when it changes**. It never trades for you.

## Mode in use: long-only on Kraken Pro (spot)

- Each coin has 10 trend rules (price vs 20/30/60/90 days ago and a 20/10 breakout, on 4h and daily charts).
- **HOLD** when at least 5 of 10 say up: keep half your pot in that coin. **CASH** otherwise.
- The message tells you exactly what to do: "BUY BTC with half your pot" or "SELL all your ETH to cash". Use limit orders on Kraken Pro.
- Backtest (hourly data, trading at the next 4h open, 0.4% fee per trade, £1,000 + £500/month from Jan 2022): £30,500 in, about £42,900 at 11 Dec 2026. Worst fall about £15,000. Buying and holding instead: about £26,300, worst fall about £40,000. Fees matter a lot: at 1% (eToro) it lost money.
- About 6 trades a month.

The long/short mode below needs a crypto futures account (not available to UK retail clients). Set `BOT_MODE: long_short` in `.github/workflows/trend-bot.yml` to use it.

## Long/short mode

## The rules

- **20 trend rules:** for each coin, on the 4h and daily charts:
  - price vs 20, 30, 60 and 90 days ago
  - a 20/10 Donchian breakout
- **Each rule:** long when the trend is up, short when it's down, sized so every rule carries similar risk (40% yearly volatility, max 3x).
- **Whole portfolio:** scaled to about 40% yearly volatility, capped at 5x.
- **Positions:** rounded to steps of 0.5x your balance per coin.
- **No fixed take-profit or stop loss.** A position shrinks, closes or flips when the trend rules change.

## Backtest

Hourly Binance data, trading at the next 4h open, costs of 0.07% per side plus funding.

| | Result |
|---|---|
| 2022 / 2023 / 2024 / 2025 (no deposits) | +21% / +10% / +23% / +23% |
| Worst fall, 2022-2025 | -50% |
| 2026 to 11 Dec | +85% (worst fall -23%) |
| £1,000 + £500/month from Jan 2022 | £30,500 in, about £74,000 at 11 Dec 2026 |
| Position changes | about 17 per month |

Past results don't guarantee future ones. Not financial advice.

## Setup

1. In Telegram, message **@BotFather**, send `/newbot` and copy the token it gives you.
2. Send any message to your new bot, then open `https://api.telegram.org/bot<TOKEN>/getUpdates` and copy the `chat` → `id` number.
3. In this repo: **Settings → Secrets and variables → Actions → New repository secret**:
   - `TELEGRAM_BOT_TOKEN` = the token
   - `TELEGRAM_CHAT_ID` = the chat id
4. **Actions → Trend Bot → Run workflow** to send the first message.

Current positions are also on the `trend-bot-data` branch in `STATUS.md`.
