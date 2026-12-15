# Lucid Bot: alerts for ONE LucidFlex 50K account

Phone alerts on Telegram. It never places trades: you tap them in. The automatic version is `ninjatrader/LucidFlexNoiseBot.cs`.

## The system
- **Strategy:** noise-area momentum on the Nasdaq. Every 30 minutes from 10:00 to 15:30 New York (normally 15:00 to 20:30 UK), price above its normal range = long, below = short, inside = flat.
- **Size:** 1 MNQ. Always.
- **Emergency stop:** 750 points from entry ($1,500 on 1 MNQ).
- **End of day:** flat at 16:00 New York (normally 21:00 UK).
- **Withdraw:** when profit is $4,000 or more and you have 5 days of $150+. Request $2,000.
- **No** profit ladder and no tight daily stop: both reduced the results in testing.

## Connect Telegram (once, from the phone)
1. In Telegram open **@BotFather**, send `/newbot`, follow the steps, copy the **token**. Never post the token anywhere else.
2. Send any message to your new bot.
3. Open `https://api.telegram.org/bot<TOKEN>/getUpdates` in the browser and copy the number after `"chat":{"id":`.
4. GitHub (browser) -> this repo -> **Settings -> Secrets and variables -> Actions -> New repository secret**. Add `TELEGRAM_BOT_TOKEN` and `TELEGRAM_CHAT_ID`.

## Messages you can send the bot
- `balance 50450` after each session: it tracks your loss limit, your $150+ days and tells you when to withdraw.
- `payout 2000` after Lucid approves a withdrawal.

It reads them only while it is running (US market hours).

## How it was tested
Minute data, Jan 2016 to Nov 2026, index scaled to 26,000, 1.5 points cost per round trip, LucidFlex 50K rules (end-of-day trailing $2,000, lock at $50,100, 5 days of $150, 50% of profit up to $2,000, 90/10). An account was started on every possible date. Strategy settings are the published defaults. It was the strongest of 39 ideas tried, and all periods had been seen when the strategy and the account rules were picked, so expect real results to be somewhat worse. Figures exclude evaluation fees. Acting a few minutes late on alerts lowered the 2024-2026 result to roughly half in some tests. Past results do not guarantee future results.
