"""
Trend Bot: BTC + ETH long/short trend portfolio (20 trend rules, volatility-sized).
Runs every 4 hours on GitHub. Works out the position you should hold in each coin,
and sends a Telegram message whenever it changes. Signals only: it never trades.

Usage: python trend_bot/run_bot.py STATE_DIR
"""
import json, os, sys, time, urllib.request, urllib.parse
from datetime import datetime, timezone
import numpy as np, pandas as pd

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import botcore

COINS = {"BTC": "BTCUSDT", "ETH": "ETHUSDT"}
DAYS = 160          # enough history for the 90-day rule + 60-day volatility
EXAMPLE_BALANCE = 1000
MODE = os.environ.get("BOT_MODE", "long_only")   # "long_only" (Kraken Pro spot) or "long_short" (futures)


def get_json(url):
    req = urllib.request.Request(url, headers={"User-Agent": "trend-bot"})
    with urllib.request.urlopen(req, timeout=30) as r:
        return json.loads(r.read())


def fetch_binance(symbol):
    start = int((time.time() - DAYS * 86400) * 1000)
    rows = []
    while True:
        batch = get_json(f"https://data-api.binance.vision/api/v3/klines?symbol={symbol}&interval=1h&limit=1000&startTime={start}")
        if not batch:
            break
        rows += batch
        start = batch[-1][0] + 3_600_000
        if len(batch) < 1000:
            break
    df = pd.DataFrame([r[:5] for r in rows], columns=["ts", "open", "high", "low", "close"])
    df["ts"] = pd.to_datetime(df.ts, unit="ms", utc=True)
    return df.set_index("ts").astype(float)


def fetch_coinbase(coin):
    """Backup source: Coinbase hourly candles (300 per request)."""
    end = int(time.time()); out = []
    while end > time.time() - DAYS * 86400:
        start = end - 300 * 3600
        q = urllib.parse.urlencode({"granularity": 3600,
                                    "start": datetime.fromtimestamp(start, timezone.utc).isoformat(),
                                    "end": datetime.fromtimestamp(end, timezone.utc).isoformat()})
        out += get_json(f"https://api.exchange.coinbase.com/products/{coin}-USD/candles?{q}")
        end = start
        time.sleep(0.4)
    df = pd.DataFrame(out, columns=["ts", "low", "high", "open", "close", "vol"]).drop(columns="vol")
    df["ts"] = pd.to_datetime(df.ts, unit="s", utc=True)
    return df.drop_duplicates("ts").set_index("ts").sort_index()[["open", "high", "low", "close"]].astype(float)


def load(coin, symbol):
    try:
        df = fetch_binance(symbol); src = "Binance"
    except Exception as e:
        print("Binance failed:", e); df = fetch_coinbase(coin); src = "Coinbase"
    now = pd.Timestamp.now(tz="UTC")
    df = df[df.index + pd.Timedelta(hours=1) <= now]          # only finished hourly candles
    # keep whole finished 4h blocks only, so the last 4h candle is complete
    last_full = (df.index[-1] + pd.Timedelta(hours=1)).floor("4h")
    return df[df.index < last_full], src


def live_targets(hourly, last_close):
    """Position to hold from `last_close` on. A placeholder candle at last_close makes the 4h/daily
    grids include the new bar; every rule only uses candles that closed before it."""
    h = {}
    for c, df in hourly.items():
        df = df[df.index < last_close]
        px = df.close.iloc[-1]
        h[c] = pd.concat([df, pd.DataFrame({"open": px, "high": px, "low": px, "close": px}, index=[last_close])])
    T, scale, _ = botcore.targets(h)
    return T.loc[last_close], scale.loc[last_close]


def live_long_only(hourly, last_close):
    h = {}
    for c, df in hourly.items():
        df = df[df.index < last_close]
        px = df.close.iloc[-1]
        h[c] = pd.concat([df, pd.DataFrame({"open": px, "high": px, "low": px, "close": px}, index=[last_close])])
    T, V = botcore.long_only_targets(h)
    return T.loc[last_close], V.loc[last_close]


def describe_lo(x):
    return "HOLD (half your pot in this coin)" if x > 0 else "CASH (none of this coin)"


def describe(x):
    if x == 0:
        return "FLAT (no position)"
    side = "LONG" if x > 0 else "SHORT"
    return f"{side} {abs(x):g}x balance"


def send_telegram(text):
    tok, chat = os.environ.get("TELEGRAM_BOT_TOKEN"), os.environ.get("TELEGRAM_CHAT_ID")
    if not tok or not chat:
        print("Telegram not set up; message would be:\n" + text); return
    data = urllib.parse.urlencode({"chat_id": chat, "text": text}).encode()
    urllib.request.urlopen(f"https://api.telegram.org/bot{tok}/sendMessage", data=data, timeout=30)


def main(state_dir):
    os.makedirs(state_dir, exist_ok=True)
    hourly, srcs = {}, set()
    for coin, sym in COINS.items():
        hourly[coin], src = load(coin, sym); srcs.add(src)
    last_close = min(df.index[-1] for df in hourly.values()) + pd.Timedelta(hours=1)
    if MODE == "long_only":
        T, votes = live_long_only(hourly, last_close)
        scale = None
        desc = describe_lo
    else:
        T, scale = live_targets(hourly, last_close)
        votes = None
        desc = describe
    now_t = {c: float(T[c]) + 0.0 for c in COINS}
    prices = {c: float(hourly[c].close.iloc[-1]) for c in COINS}
    state_file = os.path.join(state_dir, "last.json")
    prev = json.load(open(state_file)) if os.path.exists(state_file) else None
    if prev and prev.get("mode", "long_short") != MODE:
        prev = None   # mode changed: start fresh
    changed = prev is None or any(prev["targets"].get(c) != now_t[c] for c in COINS)

    stamp = last_close.strftime("%a %d %b %H:%M UTC")
    lines = [f"Trend Bot ({'long-only, Kraken Pro' if MODE == 'long_only' else 'long/short'}) - {stamp}"]
    actions = []
    for c in COINS:
        was = prev["targets"].get(c) if prev else None
        extra = f"  [{int(round(votes[c] * 10))}/10 rules up]" if votes is not None else ""
        lines.append(f"{c}: {desc(now_t[c])}  price ${prices[c]:,.0f}{extra}")
        if MODE == "long_only" and was is not None and was != now_t[c]:
            actions.append(f"BUY {c} with half your pot (limit order near ${prices[c]:,.0f})" if now_t[c] > 0
                           else f"SELL all your {c} to cash (limit order near ${prices[c]:,.0f})")
    if MODE == "long_only":
        lines.append("Rule: each coin gets half of your pot when it says HOLD. New monthly money goes into the coins on HOLD, else stays cash.")
        lines.append("On Kraken Pro use LIMIT orders (lower maker fee).")
    else:
        total = sum(abs(v) for v in now_t.values())
        lines.append(f"Total exposure: {total:g}x balance")
        ex = ", ".join(f"{c} £{abs(now_t[c]) * EXAMPLE_BALANCE:,.0f} {'long' if now_t[c] > 0 else 'short' if now_t[c] < 0 else ''}".strip()
                       for c in COINS)
        lines.append(f"Example with £{EXAMPLE_BALANCE:,}: {ex}")
        lines.append("Use cross margin. Change your positions to match, then do nothing until the next message.")
    msg = "\n".join((["DO THIS NOW: " + a for a in actions] + [""] if actions else []) + lines)

    if changed:
        send_telegram(("POSITION CHANGE\n" if prev else "BOT STARTED\n") + msg)
    print(msg)

    json.dump({"time": stamp, "mode": MODE, "targets": now_t, "prices": prices}, open(state_file, "w"), indent=1)
    hist = os.path.join(state_dir, "history.csv")
    new = not os.path.exists(hist)
    same_candle = (not new) and pd.read_csv(hist).time.iloc[-1] == last_close.isoformat()
    with open(hist, "a") as f:
        if new:
            f.write("time,btc_target,eth_target,btc_price,eth_price,changed\n")
        if not same_candle:
          f.write(f"{last_close.isoformat()},{now_t['BTC']},{now_t['ETH']},{prices['BTC']},{prices['ETH']},{int(changed)}\n")
    with open(os.path.join(state_dir, "STATUS.md"), "w") as f:
        f.write("# Trend Bot - current positions\n\n")
        f.write(f"Updated after the 4h candle that closed **{stamp}** (data: {', '.join(sorted(srcs))}).\n\n")
        f.write("| Coin | Hold now | Price |\n|---|---|---|\n")
        for c in COINS:
            f.write(f"| {c} | **{desc(now_t[c])}** | ${prices[c]:,.0f} |\n")
        if MODE == "long_only":
            f.write("\nMode: long-only (Kraken Pro spot). HOLD = half your pot in that coin, CASH = none.\n\n")
        else:
            f.write(f"\nTotal exposure: {sum(abs(v) for v in now_t.values()):g}x balance. Volatility scale: {float(scale):.2f}. Use cross margin.\n\n")
        f.write("Last 10 changes:\n\n")
        h = pd.read_csv(hist)
        for _, r in h[h.changed == 1].tail(10).iloc[::-1].iterrows():
            f.write(f"- {r.time[:16]}: BTC {desc(r.btc_target)}, ETH {desc(r.eth_target)}\n")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "trend_state")
