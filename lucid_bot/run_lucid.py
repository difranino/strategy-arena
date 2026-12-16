"""
Lucid Bot: one Nasdaq breakout trade a day for a funded LucidFlex account. Telegram alerts only, it never trades.
Same rules as ninjatrader/LucidOneTradeBot.cs.

Rules:
  * Every 30 minutes from 10:00 to 15:30 New York, look at QQQ until one trade is taken.
  * "Noise" for that time of day = average of |price / 9:30 open - 1| over the last 14 sessions.
  * Above max(today's open, yesterday's close) x (1 + 1.25 x noise) -> BUY.  Below min(...) x (1 - 1.25 x noise) -> SELL.
  * Stop 0.20 x and take-profit 0.60 x the average daily range (14 sessions). Otherwise close at 16:00 New York.

Telegram replies it understands:  balance 50450   |   payout 1000
Usage: python lucid_bot/run_lucid.py STATE_DIR [--until HH:MM] [--replay YYYY-MM-DD] [--dry-run]
"""
import json, os, re, sys, time, urllib.parse, urllib.request
from datetime import datetime, timedelta
from zoneinfo import ZoneInfo
import numpy as np, pandas as pd

NY, UK = ZoneInfo("America/New_York"), ZoneInfo("Europe/London")
LOOK, WIDTH, STOP_X, TARGET_X = 14, 1.25, 0.20, 0.60
SLOTS = [f"{h:02d}:{m:02d}" for h in range(10, 16) for m in (0, 30)]           # 10:00 ... 15:30
# account sizes: loss room, $ a day must make to count, most you can withdraw, profit to wait for, most contracts (MNQ),
# most $ to risk per trade, profit that must stay in the account after a withdrawal
PLANS = {"50K": (50000, 2000, 150, 2000, 2500, 1, 150, 2000), "100K": (100000, 3000, 200, 2500, 3500, 1, 200, 3000), "150K": (150000, 4500, 250, 3000, 5000, 2, 300, 4500)}
PLAN = os.environ.get("LUCID_PLAN") or "50K"
START, ROOM, QUAL, MAX_PAY, PAY_AT, QTY, RISK, KEEP = PLANS[PLAN]
LOCKED, LOCK_AT = START + 100, START + ROOM + 100
# shortened sessions: no trading (full holidays simply have no prices)
HALF_DAYS = {"2026-12-24", "2027-11-26"}


# ---------------- strategy ----------------
def day_table(bars30):
    """30-minute regular-hours bars (New York time, stamped at their START) -> per-day open, close and |move| at each half hour."""
    b = bars30[(bars30.index.strftime("%H:%M") >= "09:30") & (bars30.index.strftime("%H:%M") < "16:00")]
    rows = {}
    for d, g in b.groupby(b.index.strftime("%Y-%m-%d")):
        if len(g) < 13 or g.index[0].strftime("%H:%M") != "09:30": continue    # half days / holes are ignored
        o = float(g.open.iloc[0]); ends = (g.index + pd.Timedelta(minutes=30)).strftime("%H:%M")
        rows[d] = {"open": o, "close": float(g.close.iloc[-1]), "range": float((g.high.max() - g.low.min()) / g.close.iloc[-1]), **{e: abs(c / o - 1) for e, c in zip(ends, g.close)}}
    return pd.DataFrame.from_dict(rows, orient="index").sort_index()


def bands(table, day, today_open, slot):
    past = table[table.index < day].tail(LOOK)
    if len(past) < LOOK: raise RuntimeError(f"only {len(past)} past sessions available, need {LOOK}")
    noise = WIDTH * float(past[slot].mean()); pc = float(past.close.iloc[-1])
    return max(today_open, pc) * (1 + noise), min(today_open, pc) * (1 - noise)


def target(price, up, lo):
    return 1 if price > up else -1 if price < lo else 0


# ---------------- prices ----------------
def yahoo(interval, rng, symbol="QQQ"):
    last = None
    for attempt in range(6):
        host = ("query1", "query2")[attempt % 2]
        try:
            u = f"https://{host}.finance.yahoo.com/v8/finance/chart/{symbol}?interval={interval}&range={rng}&includePrePost=false"
            req = urllib.request.Request(u, headers={"User-Agent": "Mozilla/5.0"})
            r = json.loads(urllib.request.urlopen(req, timeout=20).read())["chart"]["result"][0]
            q = r["indicators"]["quote"][0]
            df = pd.DataFrame({k: q[k] for k in ("open", "high", "low", "close")},
                              index=pd.to_datetime(r["timestamp"], unit="s", utc=True).tz_convert(NY))
            return df.dropna()
        except Exception as e:
            last = e; time.sleep(5)
    try:                                                          # second route to the same prices
        import yfinance as yf
        df = yf.Ticker(symbol.replace("%3D", "=")).history(period=rng, interval=interval, prepost=False, auto_adjust=False)
        df.columns = [c.lower() for c in df.columns]
        if len(df): return df[["open", "high", "low", "close"]].tz_convert(NY).dropna()
    except Exception as e: last = e
    raise RuntimeError(f"Yahoo prices unavailable: {last}")


def price_at(bars1, day, slot):
    """last traded price before `slot`, and today's 9:30 open. None if today has no fresh prices."""
    t = pd.Timestamp(f"{day} {slot}", tz=NY)
    g = bars1[(bars1.index >= pd.Timestamp(f"{day} 09:30", tz=NY)) & (bars1.index < t)]
    if g.empty or g.index[0].strftime("%H:%M") > "09:32" or t - g.index[-1] > pd.Timedelta(minutes=6): return None
    return float(g.open.iloc[0]), float(g.close.iloc[-1])


# ---------------- telegram ----------------
DRY = "--dry-run" in sys.argv


def tg(method, **kw):
    tok = os.environ.get("TELEGRAM_BOT_TOKEN")
    if not tok: return None
    return json.loads(urllib.request.urlopen(f"https://api.telegram.org/bot{tok}/{method}", data=urllib.parse.urlencode(kw).encode(), timeout=30).read())


def send(text):
    print("\n--- MESSAGE ---\n" + text, flush=True)
    chat = os.environ.get("TELEGRAM_CHAT_ID")
    if DRY or not chat or not os.environ.get("TELEGRAM_BOT_TOKEN"):
        print("(not sent)"); return
    for i in range(4):
        try: tg("sendMessage", chat_id=chat, text=text); return
        except Exception as e: print("Telegram error:", type(e).__name__); time.sleep(3 * (i + 1))


def read_replies(st):
    """balance / payout messages typed to the bot by the owner"""
    chat = os.environ.get("TELEGRAM_CHAT_ID")
    if DRY or not chat: return
    try: ups = (tg("getUpdates", timeout=0) or {}).get("result", [])
    except Exception as e: print("getUpdates error:", type(e).__name__); return
    for u in ups:
        m = u.get("message") or {}
        if u["update_id"] <= st.get("last_update", 0) or str(m.get("chat", {}).get("id")) != str(chat): continue
        st["last_update"] = u["update_id"]
        when = datetime.fromtimestamp(m["date"], NY)
        # a message before the 9:30 open reports the previous session
        day = (when if when.strftime("%H:%M") >= "09:30" else when - timedelta(days=1)).strftime("%Y-%m-%d")
        note = apply_reply(st["acct"], (m.get("text") or ""), day)
        if note: send(note)


# ---------------- LucidFlex 50K account ----------------
def new_account():
    return {"balance": START, "floor": START - ROOM, "qual": [], "payouts": 0, "known": False, "last_day": None, "prev": START}


def apply_reply(a, text, day):
    m = re.search(r"\b(balance|saldo|payout|saque)\b\D{0,5}([\d.,]+)", text.lower())
    if not m: return None
    v = float(re.sub(r"[.,](?=\d{3}\b)", "", m.group(2)).replace(",", "."))
    if m.group(1) in ("payout", "saque"):
        if not 500 <= v <= MAX_PAY: return f"LUCID: a {PLAN} payout is between $500 and ${MAX_PAY:,}. I got ${v:,.0f}, so I changed nothing."
        a["balance"] -= v; a["prev"] = a["balance"]; a["floor"] = LOCKED; a["qual"] = []; a["payouts"] += 1
        return f"LUCID: payout #{a['payouts']} of ${v:,.0f} noted (about ${v * .9:,.0f} to you).\n" + status(a)
    if not START * .9 <= v <= START * 1.6: return f"LUCID: that balance (${v:,.0f}) doesn't look like a {PLAN} account, so I changed nothing."
    if a["last_day"] != day: a["prev"] = a["balance"] if a["known"] else None
    a["last_day"] = day; a["balance"] = v
    won = a["prev"] is not None and v - a["prev"] >= QUAL
    a["qual"] = [d for d in a["qual"] if d != day] + ([day] if won else [])
    a["known"] = True
    a["floor"] = max(a["floor"], LOCKED if v > LOCK_AT else v - ROOM)
    return "LUCID: balance saved.\n" + status(a)


def status(a):
    if not a["known"]:
        return f"Account: I don't know your balance yet. Reply: balance {START} (your real number)."
    profit, room = a["balance"] - START, a["balance"] - a["floor"]
    s = (f"Balance ${a['balance']:,.0f} | profit ${profit:,.0f}\nAccount fails at ${a['floor']:,.0f} | room ${room:,.0f}\n"
         f"Days of ${QUAL}+: {min(len(a['qual']), 5)}/5 | payouts: {a['payouts']}/5")
    if room <= 0: s += "\n⛔ By my numbers this account is past its loss limit. Check Lucid before trading."
    elif room < 250 * QTY: s += "\n⚠️ Very little room left: one or two losing days can end this account."
    pay = int(min(MAX_PAY, profit / 2, profit - KEEP))
    if len(a["qual"]) >= 5 and profit >= PAY_AT and pay >= 500:
        s += f"\n💰 PAYOUT READY: request ${pay:,} in Lucid, then reply: payout {pay}\nThis leaves ${KEEP:,}+ profit inside as protection."
    elif len(a["qual"]) >= 5 and profit >= 1000: s += f"\nDon't withdraw yet: wait for ${PAY_AT:,} profit, so ${KEEP:,} can stay inside as protection."
    return s


# ---------------- messages ----------------
def uk(day, slot):
    return pd.Timestamp(f"{day} {slot}", tz=NY).tz_convert(UK).strftime("%H:%M")


def points(table, day, qqq):
    """stop and target distance in MNQ points (daily range in % x the Nasdaq futures price)"""
    rng = float(table[table.index < day].tail(LOOK)["range"].mean())
    try: nq = float(yahoo("5m", "5d", "NQ%3DF").close.iloc[-1])
    except Exception: nq = qqq * 41.5                            # rough QQQ -> futures ratio, only if futures prices are missing
    return round(STOP_X * rng * nq), round(TARGET_X * rng * nq)


def check(st, day, slot, table, bars1):
    got = price_at(bars1, day, slot)
    if got is None: return False
    if st["pos"]: return True                                    # today's trade is already taken
    op, px = got; up, lo = bands(table, day, op, slot); side = target(px, up, lo)
    print(f"{day} {slot} NY  QQQ {px:.2f}  lines {lo:.2f} / {up:.2f}  -> {side:+d}", flush=True)
    if side:
        sl, tp = points(table, day, px); n = max(1, min(QTY, int(RISK // (sl * 2)))); d = ("below", "above") if side > 0 else ("above", "below")
        send(f"LUCID {PLAN} · {uk(day, slot)} UK\n{'🟢 BUY' if side > 0 else '🔴 SELL'} {n} MNQ at market\n"
             f"Stop: {sl} points {d[0]} your entry (about -${sl * 2 * n:,})\nTake-profit: {tp} points {d[1]} your entry (about +${tp * 2 * n:,})\n"
             f"Put both orders in with the trade. It's the only trade today.\nMore than 15 min late? Skip it.")
        st["pos"] = side; st["log"].append([day, slot, side, px])
    return True


# ---------------- state ----------------
def load_state(path):
    st = {"day": None, "pos": 0, "done": [], "log": [], "acct": new_account()}
    if os.path.exists(path): st.update(json.load(open(path)))
    return st


def save(st, path):
    st["log"] = st["log"][-400:]; json.dump(st, open(path, "w"), indent=1)


def start_day(st, day, quiet=False):
    if st["day"] == day: return
    if st["pos"] and not quiet: send(f"LUCID {PLAN} · ⚠️ I was cut off last session before the close message. Make sure you have NO open trade before today starts.")
    st.update(day=day, pos=0, done=[])
    if not quiet: send(f"LUCID {PLAN} · ready for today\nAt most one trade today, between {uk(day, '10:00')} and {uk(day, '15:30')} UK.\n" + status(st["acct"]))


def finish_day(st, day):
    if "close" in st["done"]: return
    st["done"].append("close")
    if st["pos"]:
        send(f"LUCID {PLAN} · {uk(day, '16:00')} UK\n⚪ If today's trade is still open, CLOSE it now and cancel its stop and take-profit.")
        st["pos"] = 0; st["log"].append([day, "16:00", 0, None])
    send(f"LUCID {PLAN} · day finished. Reply with your closing balance, for example: balance {START + 450}")


# ---------------- run ----------------
def arg(name):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else None


def main():
    folder = sys.argv[1]; os.makedirs(folder, exist_ok=True); path = os.path.join(folder, "lucid_state.json")
    if arg("--replay"):                                          # test: run a past day straight through, sends nothing
        global DRY; DRY = True; day = arg("--replay"); st = load_state(os.devnull + "x")
        table, b1 = day_table(yahoo("30m", "60d")), yahoo("1m", "7d"); start_day(st, day)
        for s in SLOTS: print(s, "ok" if check(st, day, s, table, b1) else "NO PRICE")
        finish_day(st, day); return
    st = load_state(path); now = datetime.now(NY); day = now.strftime("%Y-%m-%d"); hm = now.strftime("%H:%M")
    until = arg("--until") or "16:05"
    if now.weekday() > 4 or day in HALF_DAYS or hm < "09:00" or hm >= "16:05":
        print("Nothing to do now (New York time", now, ")"); return
    read_replies(st)
    table = day_table(yahoo("30m", "60d"))
    while True:
        now = datetime.now(NY); hm = now.strftime("%H:%M")
        if hm >= "15:57" and st["day"] == day: finish_day(st, day); save(st, path)
        if hm >= until or hm >= "15:57": break
        due = [s for s in SLOTS if s <= hm and (st["day"] != day or s not in st["done"])]
        if due:
            slot = due[-1]                                       # if the job started late, only the newest check matters
            late = (now - datetime.strptime(f"{day} {slot}", "%Y-%m-%d %H:%M").replace(tzinfo=NY)).total_seconds() / 60
            if late < 0.15: time.sleep(8)
            try: b1 = yahoo("1m", "1d")
            except RuntimeError as e: print(e); b1 = None
            if b1 is None:
                if late > 8:
                    st["done"] += due
                    if not st["pos"]: send(f"LUCID {PLAN} · I couldn't get a price for the {uk(day, slot)} UK check. Next check in 30 min.")
            elif b1.empty or b1.index[-1].strftime("%Y-%m-%d") != day:
                if hm >= "10:20": print("Market closed today."); break
            else:
                start_day(st, day)
                if check(st, day, slot, table, b1): st["done"] += due
                elif late > 8:
                    st["done"] += due
                    if not st["pos"]: send(f"LUCID {PLAN} · I couldn't get a price for the {uk(day, slot)} UK check. Next check in 30 min.")
            save(st, path)
        read_replies(st); time.sleep(20)
    save(st, path)


if __name__ == "__main__":
    main()
