"""
Keltner Bot: 4h Keltner breakout on BTC and ETH, sent to Telegram.
Signals only: it never trades. Runs on GitHub every 4 hours.

Rules (same as the tested strategy):
  * Channel: EMA(20) +/- 2 x ATR(14) on 4-hour candles.
  * LONG when a candle closes above the upper line; SHORT when it closes below the lower line.
  * Enter at the next candle's open (the bot says "now").
  * First stop: signal close -/+ 1 x ATR(14).
  * Trailing stop: best price since entry -/+ 3 x ATR(14), moved only in your favour, each 4h close.
  * No take-profit. Close after 180 candles (30 days) if still open.
  * One trade per coin, so at most 2 open.
  * Size: RISK_PCT % of your loss room (START_ROOM + the bot's results since START_DATE).

Every run replays the rules from REPLAY_FROM, so the bot always agrees with the backtest.
Usage: python keltner_bot/run_keltner.py STATE_DIR [--dry-run] [--csv-dir DIR]
"""
import json, os, sys, time, urllib.request, urllib.parse
from datetime import datetime, timezone
import numpy as np, pandas as pd

COINS = {"BTC": "BTCUSDT", "ETH": "ETHUSDT"}
EMA_LEN, WIDTH, ATR_LEN = 20, 2.0, 14
FIRST_STOP, TRAIL, MAX_BARS = 1.0, 3.0, 180
FEE, SLIP = 0.0005, 0.0002
MIN_MOVE = 0.0025      # only message stop moves of at least 0.25% of price (the newest stop is always sent)
REPLAY_FROM = pd.Timestamp(os.environ.get("REPLAY_FROM", "2026-01-01"), tz="UTC")
START_DATE = pd.Timestamp(os.environ.get("START_DATE", "2026-12-14"), tz="UTC")
START_ROOM = float(os.environ.get("START_ROOM", "1000"))
RISK_PCT = float(os.environ.get("RISK_PCT", "3"))


# ---------------- data ----------------
def get_json(url):
    req = urllib.request.Request(url, headers={"User-Agent": "keltner-bot"})
    with urllib.request.urlopen(req, timeout=30) as r:
        return json.loads(r.read())


def fetch_binance(symbol, since):
    start = int(since.timestamp() * 1000); rows = []
    while True:
        batch = get_json(f"https://data-api.binance.vision/api/v3/klines?symbol={symbol}&interval=4h&limit=1000&startTime={start}")
        if not batch: break
        rows += batch; start = batch[-1][0] + 4 * 3_600_000
        if len(batch) < 1000: break
    df = pd.DataFrame([r[:5] for r in rows], columns=["ts", "open", "high", "low", "close"])
    df["ts"] = pd.to_datetime(df.ts, unit="ms", utc=True)
    return df.set_index("ts").astype(float)


def fetch_coinbase(coin, since):
    end = int(time.time()); out = []
    while end > since.timestamp():
        start = end - 300 * 3600
        q = urllib.parse.urlencode({"granularity": 3600,
                                    "start": datetime.fromtimestamp(start, timezone.utc).isoformat(),
                                    "end": datetime.fromtimestamp(end, timezone.utc).isoformat()})
        out += get_json(f"https://api.exchange.coinbase.com/products/{coin}-USD/candles?{q}")
        end = start; time.sleep(0.4)
    df = pd.DataFrame(out, columns=["ts", "low", "high", "open", "close", "vol"]).drop(columns="vol")
    df["ts"] = pd.to_datetime(df.ts, unit="s", utc=True)
    h = df.drop_duplicates("ts").set_index("ts").sort_index()[["open", "high", "low", "close"]].astype(float)
    return h.resample("4h", label="left", closed="left").agg({"open": "first", "high": "max", "low": "min", "close": "last"}).dropna()


def load(coin, symbol, csv_dir=None):
    since = REPLAY_FROM - pd.Timedelta(days=60)          # warm-up for EMA/ATR
    if csv_dir:
        df = pd.read_csv(os.path.join(csv_dir, f"{coin}_4h.csv"), index_col=0, parse_dates=True); src = "file"
    else:
        try: df = fetch_binance(symbol, since); src = "Binance"
        except Exception as e:
            print("Binance failed:", e); df = fetch_coinbase(coin, since); src = "Coinbase"
    df = df[df.index >= since]
    now = pd.Timestamp.now(tz="UTC") if not csv_dir else df.index[-1] + pd.Timedelta(hours=4)
    return df[df.index + pd.Timedelta(hours=4) <= now], src   # finished candles only


# ---------------- rules ----------------
def indicators(d):
    pc = d.close.shift(1)
    tr = pd.concat([d.high - d.low, (d.high - pc).abs(), (d.low - pc).abs()], axis=1).max(axis=1)
    atr = tr.ewm(alpha=1 / ATR_LEN, adjust=False).mean()
    mid = d.close.ewm(span=EMA_LEN, adjust=False).mean()
    up, lo = mid + WIDTH * atr, mid - WIDTH * atr
    longsig = (d.close > up) & (d.close.shift(1) <= up.shift(1))
    shortsig = (d.close < lo) & (d.close.shift(1) >= lo.shift(1))
    return atr, np.where(longsig, 1, np.where(shortsig, -1, 0))


def replay(d):
    """Returns closed trades and the open trade (if any), exactly like the backtest engine."""
    atr, side = indicators(d)
    o, h, l, c, a = d.open.values, d.high.values, d.low.values, d.close.values, atr.values
    t = d.index; n = len(d); trades = []; free = 0; open_trade = None
    first = int(np.searchsorted(t, REPLAY_FROM))
    for s in range(first, n):
        k = side[s]
        if k == 0 or s < free or not a[s] > 0: continue
        if s + 1 >= n:                                   # signal on the newest candle: enter now
            open_trade = {"side": int(k), "signal_time": str(t[s]), "entry_time": None, "entry": float(c[s]),
                          "first_stop": float(c[s] - k * FIRST_STOP * a[s]), "stop": float(c[s] - k * FIRST_STOP * a[s]),
                          "bars": 0, "pending": True}
            break
        e = s + 1; entry = o[e]; st = c[s] - k * FIRST_STOP * a[s]
        if (entry - st) * k <= 0 or (entry - st) * k / entry < 0.001: continue
        stop, ext = st, entry; closed = False
        for j in range(e, min(n, e + MAX_BARS)):
            if (k == 1 and l[j] <= stop) or (k == -1 and h[j] >= stop):
                px = (min(o[j], stop) if k == 1 else max(o[j], stop)) if j > e else stop
                trades.append(dict(side=int(k), entry_time=str(t[e]), exit_time=str(t[j]), entry=float(entry),
                                   first_stop=float(st), exit=float(px), reason="stop")); free = j; closed = True; break
            if k == 1: ext = max(ext, h[j]); stop = max(stop, ext - TRAIL * a[j])
            else: ext = min(ext, l[j]); stop = min(stop, ext + TRAIL * a[j])
        if not closed:
            j = min(n, e + MAX_BARS) - 1
            if j - e + 1 >= MAX_BARS:
                trades.append(dict(side=int(k), entry_time=str(t[e]), exit_time=str(t[j]), entry=float(entry),
                                   first_stop=float(st), exit=float(c[j]), reason="time")); free = j
            else:
                open_trade = {"side": int(k), "signal_time": str(t[s]), "entry_time": str(t[e]), "entry": float(entry),
                              "first_stop": float(st), "stop": float(stop), "bars": int(j - e + 1), "pending": False,
                              "last_close": float(c[j])}
                break
    return trades, open_trade


def r_multiple(tr):
    k = tr["side"]; ef = tr["entry"] * (1 + k * SLIP); sf = tr["first_stop"] * (1 - k * SLIP)
    xf = tr["exit"] * (1 - k * SLIP)
    unit = abs(ef - sf) + FEE * (ef + sf)
    return ((xf - ef) * k - FEE * (ef + xf)) / unit


def size_for(risk, entry, stop):
    unit = abs(entry - stop) + FEE * (entry + stop) + SLIP * (entry + stop)
    return risk / unit


# ---------------- telegram ----------------
def send(text, dry):
    print("\n--- MESSAGE ---\n" + text)
    if dry: return
    tok, chat = os.environ.get("TELEGRAM_BOT_TOKEN"), os.environ.get("TELEGRAM_CHAT_ID")
    if not tok or not chat:
        print("No Telegram secrets set; message not sent."); return
    data = urllib.parse.urlencode({"chat_id": chat, "text": text}).encode()
    urllib.request.urlopen(f"https://api.telegram.org/bot{tok}/sendMessage", data=data, timeout=30)


def money(x): return f"${x:,.2f}" if abs(x) < 100 else f"${x:,.0f}"


def main():
    state_dir = sys.argv[1] if len(sys.argv) > 1 else "keltner_state"
    dry = "--dry-run" in sys.argv
    csv_dir = sys.argv[sys.argv.index("--csv-dir") + 1] if "--csv-dir" in sys.argv else None
    os.makedirs(state_dir, exist_ok=True)
    path = os.path.join(state_dir, "keltner_state.json")
    old = json.load(open(path)) if os.path.exists(path) else {}

    # 1) replay every coin
    results = {}
    for coin, sym in COINS.items():
        d, src = load(coin, sym, csv_dir)
        trades, open_t = replay(d)
        for tr in trades: tr["R"] = r_multiple(tr); tr["coin"] = coin
        results[coin] = (trades, open_t, d, src)

    # 2) your loss room: start room + results of trades closed since START_DATE, each at the risk it had
    closed = sorted([t for c in results.values() for t in c[0]], key=lambda x: x["exit_time"])
    room = START_ROOM; ytd_R = 0.0
    for t in closed:
        ytd_R += t["R"]
        if pd.Timestamp(t["entry_time"]) >= START_DATE:
            t["risk"] = RISK_PCT / 100 * room; room += t["risk"] * t["R"]
    risk_now = RISK_PCT / 100 * room

    # 3) messages: compare with what the bot told you last time
    new_state = {"updated": str(pd.Timestamp.now(tz="UTC")), "room": room, "ytd_R": ytd_R, "coins": {}}
    for coin, (trades, open_t, d, src) in results.items():
        prev = old.get("coins", {}).get(coin, {})
        prev_open = prev.get("open")
        price = float(d.close.iloc[-1])
        # trades that finished since last run
        seen = set(prev.get("closed_ids", []))
        ids = [t["entry_time"] for t in trades]
        for t in trades:
            if old and t["entry_time"] not in seen and t["exit_time"] >= prev.get("last_candle", ""):
                why = "STOP HIT" if t["reason"] == "stop" else "30-DAY TIME LIMIT: close at market now"
                usd = t.get("risk", risk_now) * t["R"]
                send(f"{coin} {'LONG' if t['side'] == 1 else 'SHORT'} CLOSED - {why}\n"
                     f"Exit about {money(t['exit'])} (entry {money(t['entry'])})\n"
                     f"Result: {t['R']:+.2f}R, about {usd:+,.0f} dollars at your risk size\n"
                     f"Your room now: {money(room)}. 2026 so far: {ytd_R:+.1f}R", dry)
        if open_t:
            k = open_t["side"]; word = "LONG (buy)" if k == 1 else "SHORT (sell)"
            if not prev_open or prev_open.get("signal_time") != open_t["signal_time"]:
                entry = open_t["entry"] if open_t["pending"] else price
                stop = open_t["stop"]
                q = size_for(risk_now, entry, stop)
                send(f"NEW TRADE: {coin} {word} now at market, about {money(entry)}\n"
                     f"Stop loss: {money(stop)} ({abs(entry - stop) / entry * 100:.1f}% away)\n"
                     f"Size: {q:.4f} {coin} (about {money(q * entry)}) = risking {money(risk_now)}\n"
                     f"No take-profit. I'll tell you every 4h when to move the stop.", dry)
            elif abs(prev_open.get("stop", 0) - open_t["stop"]) >= MIN_MOVE * price and not open_t["pending"]:
                locked = (open_t["stop"] - open_t["entry"]) * k / abs(open_t["entry"] - open_t["first_stop"])
                send(f"{coin}: MOVE STOP to {money(open_t['stop'])} (was {money(prev_open['stop'])})\n"
                     f"Price now {money(price)}. Stop now locks in {locked:+.1f}R.", dry)
            if open_t["bars"] == MAX_BARS - 6 and not open_t["pending"]:
                send(f"{coin}: this trade hits its 30-day limit within a day. Be ready to close it.", dry)
        if open_t and prev_open and prev_open.get("signal_time") == open_t["signal_time"] and not open_t["pending"] \
                and abs(prev_open.get("stop", 0) - open_t["stop"]) < MIN_MOVE * price:
            open_t = dict(open_t, stop=prev_open["stop"])   # remember the stop you were last told
        new_state["coins"][coin] = {"open": open_t, "closed_ids": ids, "price": price, "source": src,
                                    "last_candle": str(d.index[-1])}

    # 4) Monday summary
    now = pd.Timestamp.now(tz="UTC")
    if old and now.dayofweek == 0 and now.hour < 4:
        lines = [f"{c}: " + (f"in a {'LONG' if v['open']['side'] == 1 else 'SHORT'}, stop {money(v['open']['stop'])}" if v["open"] else "no trade")
                 for c, v in new_state["coins"].items()]
        send("WEEKLY CHECK-IN\n" + "\n".join(lines) + f"\nRoom: {money(room)}. Risk per trade now: {money(risk_now)}.\n2026 so far: {ytd_R:+.1f}R", dry)
    if not old:
        lines = [f"{c}: " + (f"in a {'LONG' if v['open']['side'] == 1 else 'SHORT'} since {v['open']['entry_time'][:10]}, stop {money(v['open']['stop'])}" if v["open"] else "no trade open")
                 for c, v in new_state["coins"].items()]
        send("Keltner Bot is on. It checks BTC and ETH every 4 hours.\n" + "\n".join(lines) +
             f"\nRisk per trade: {RISK_PCT:g}% of your {money(START_ROOM)} room = {money(risk_now)}.\n"
             f"2026 so far (backtest of these rules): {ytd_R:+.1f}R", dry)

    json.dump(new_state, open(path, "w"), indent=1, default=str)


if __name__ == "__main__":
    main()
