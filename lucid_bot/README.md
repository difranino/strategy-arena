# Lucid system: one Nasdaq breakout trade a day (funded LucidFlex)

- **Automatic:** `ninjatrader/LucidOneTradeBot.cs` (Windows PC or Windows VPS).
- **Phone alerts:** this folder, on Telegram. It never places trades. Change `LUCID_PLAN` in `.github/workflows/lucid-bot.yml` to 50K, 100K or 150K.

## Rules
- Every 30 minutes from 10:00 to 15:30 New York, until one trade is taken.
- Buy above max(open, yesterday's close) x (1 + 1.25 x noise), sell below min(open, yesterday's close) x (1 - 1.25 x noise). Noise = usual move from the open at that time of day, last 14 sessions.
- Stop 0.20 x and take-profit 0.60 x the average daily range. Close at 16:00 New York.

| Funded account | Most MNQ | Max risk per trade | Ask for a payout at | Always leave inside |
|---|---|---|---|---|
| Flex 50K | 1 | $150 (never below 1 MNQ) | $2,500 profit | $2,000 |
| Flex 100K | 1 | $200 (never below 1 MNQ) | $3,500 profit | $3,000 |
| Flex 150K | 2 | $300 | $5,000 profit | $4,500 |

Lucid also needs 5 separate days of $150 / $200 / $250 for each payout. A payout is half the profit at most, up to Lucid's cap.

Why leave money inside: the first payout fixes Lucid's fail line $100 above the start. With a thin cushion, a normal losing run then ends the account.

## Connect Telegram (once, from the phone)
1. In Telegram open **@BotFather**, send `/newbot`, follow the steps, copy the **token**. Never post the token anywhere else.
2. Send any message to your new bot.
3. Open `https://api.telegram.org/bot<TOKEN>/getUpdates` in the browser and copy the number after `"chat":{"id":`.
4. GitHub (browser) -> this repo -> **Settings -> Secrets and variables -> Actions -> New repository secret**. Add `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID`.

## Messages you can send the bot
- `balance 50450` after each session: it tracks your loss limit, your qualifying days and tells you when to withdraw.
- `payout 1000` after Lucid approves a withdrawal.

It reads them only while it is running (US market hours).

## How it was tested
68,736 combinations of entry, filter, stop, take-profit and exit on minute data from Jan 2016 to Nov 2026 (index scaled to 26,000, 1.5 points cost per trade, extra half point on stops), then account setups on LucidFlex and LucidPro, started already funded on every possible date. Parameters were ranked on 2016-2021 and looked at again on 2022-2026. Picking last year's best from all combinations did poorly the next year, so expect real results below these tests. Entering 3 to 10 minutes late cut the 2024-2026 results by more than half in most tests. Past results do not guarantee future results.

**Update, 16 Dec 2026.** The same rules made money on 2005-2015 too, years not used to build them (about $216 a month per MNQ, 9 of 11 years positive). A portfolio was tested on 8 markets with data from 2005: 371,124 combinations. Adding the same breakout on MES, M2K and MGC beat Nasdaq alone in 2006-2020 at equal risk, but in 2026 it blew the 150K test account in July with no payout. Keep those on Sim.
