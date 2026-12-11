"""Download ~2 years of hourly futures prices from Yahoo Finance into OUT_DIR (one CSV per symbol)."""
import sys, os, yfinance as yf
OUT = sys.argv[1] if len(sys.argv) > 1 else "market_data"
os.makedirs(OUT, exist_ok=True)
SYMBOLS = ["NQ=F", "ES=F", "RTY=F", "YM=F", "GC=F", "SI=F", "CL=F", "NG=F", "ZN=F", "6E=F"]
for s in SYMBOLS:
    df = yf.download(s, period="729d", interval="60m", auto_adjust=False, progress=False)
    if df is None or df.empty:
        print(s, "no data"); continue
    if hasattr(df.columns, "levels"):
        df.columns = [c[0] for c in df.columns]
    df.index.name = "Datetime"
    df[["Open", "High", "Low", "Close", "Volume"]].to_csv(os.path.join(OUT, s.replace("=F", "_F") + "_60m.csv"))
    print(s, len(df), df.index[0], df.index[-1])
