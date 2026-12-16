# Lucid system

| Account | Bot | Size | Ask for a payout at | Always leave inside |
|---|---|---|---|---|
| **150K evaluation** | `ninjatrader/LucidPortfolioBot.cs` on 3 charts, "Evaluation account" ticked | 3 MNQ, 2 MES, 2 M2K | target is $9,000 profit | - |
| **150K funded** | same bot, "Evaluation account" unticked | 2 MNQ, 1 MES, 1 M2K | **$7,500 profit: request $3,000** | $4,500 |
| **50K funded** | `ninjatrader/LucidOneTradeBot.cs`, or phone alerts | 1 MNQ | $2,500 profit | $2,000 |

Each payout also needs 5 separate days of $250+ (150K) or $150+ (50K). Lucid allows 5 payouts per account, so on the 150K wait for the full $3,000 each time.

**Phone alerts** (Telegram) send the 50K's trades and keep the books for both accounts. They never place trades. The 150K portfolio trades at night too, so it needs the NinjaTrader bot on a Windows computer or server.

## The 150K portfolio
1. **Nasdaq breakout (MNQ):** the rules below.
2. **S&P dip (MES):** if the last session (18:00 to 16:00) closed in the lowest 20% of its range, buy at 18:30, sell at 16:00 the next day. Stop = average session range of the last 14 sessions.
3. **Russell night drift (M2K):** buy at midnight New York, sell at 9:00. Stop = average session range of the last 14 sessions.

Dip and drift both buy stocks, so they can lose together in a crash.

## Nasdaq breakout rules
- Every 30 minutes from 10:00 to 15:30 New York, until one trade is taken.
- Buy above max(open, yesterday's close) x (1 + 1.25 x noise), sell below min(open, yesterday's close) x (1 - 1.25 x noise). Noise = usual move from the open at that time of day, last 14 sessions.
- Stop 0.20 x and take-profit 0.60 x the average daily range. Close at 16:00 New York.

Why leave money inside: the first payout fixes Lucid's fail line $100 above the start. With a thin cushion, a normal losing run then ends the account.

## Connect Telegram (once, from the phone)
1. In Telegram open **@BotFather**, send `/newbot`, follow the steps, copy the **token**. Never post the token anywhere else.
2. Send any message to your new bot.
3. Open `https://api.telegram.org/bot<TOKEN>/getUpdates` in the browser and copy the number after `"chat":{"id":`.
4. GitHub (browser) -> this repo -> **Settings -> Secrets and variables -> Actions -> New repository secret**. Add `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID`.

## Messages you can send the bot
- `balance 50450` or `balance 153200`: funded account, after the session. It knows which account by the number.
- `eval 152300`: 150K evaluation, after the session.
- `funded 150k`: the evaluation passed; starts the funded account from zero.
- `payout 150k 3000`: Lucid approved a withdrawal.

It reads them only while it is running (US market hours).

## How it was tested
68,736 combinations of entry, filter, stop, take-profit and exit on minute data from Jan 2016 to Nov 2026 (index scaled to 26,000, 1.5 points cost per trade, extra half point on stops), then account setups on LucidFlex and LucidPro, started already funded on every possible date. Parameters were ranked on 2016-2021 and looked at again on 2022-2026. Picking last year's best from all combinations did poorly the next year, so expect real results below these tests. Entering 3 to 10 minutes late cut the 2024-2026 results by more than half in most tests. Past results do not guarantee future results.

**Update, 16 Dec 2026.** The same rules made money on 2005-2015 too, years not used to build them (about $216 a month per MNQ, 9 of 11 years positive). A portfolio was tested on 8 markets with data from 2005: 371,124 combinations. Adding the same breakout on MES, M2K and MGC beat Nasdaq alone in 2006-2020 at equal risk, but in 2026 it blew the 150K test account in July with no payout. Keep those on Sim.

**150K portfolio, 16 Dec 2026.** 14 documented strategy types on 8 markets, 2005-2026, chosen on 2005-2015; these three also held up in 2016-2020 and 2024-2026 and under different times, stops and double costs. Replaying this bot's own trades for 2006-2020, funded from zero with the $7,500 rule: about $6,700 paid per account over 24 months, 78% got at least one payout, 41% of accounts failed within the 24 months. 2026 was far better than average.
