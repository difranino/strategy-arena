"""Exact rules the bot uses. Input: dict coin -> hourly OHLC DataFrame (UTC index). Output: target exposure per coin (x balance) on a 4h grid."""
import numpy as np, pandas as pd
LOOKBACKS=(20,30,60,90); SLEEVE_VOL=0.4; SLEEVE_CAP=3.0; PORT_VOL=0.4; PORT_CAP=5.0; STEP=0.5
def _res(h1,rule):
    return h1.resample(rule,label='left',closed='left').agg({'open':'first','high':'max','low':'min','close':'last'}).dropna()
def _donch(c,hi20,lo20,hi10,lo10):
    p=0; out=np.zeros(len(c))
    for i,(cv,a,b,x,y) in enumerate(zip(c,hi20,lo20,hi10,lo10)):
        if p==0: p=1 if cv>a else (-1 if cv<b else 0)
        elif p==1 and cv<y: p=0
        elif p==-1 and cv>x: p=0
        out[i]=p
    return out
def coin_exposure(h1, n_total_sleeves):
    """Sum of vol-scaled sleeve weights for one coin / total sleeves, on 4h grid; value at t = decided at the close BEFORE t."""
    g=_res(h1,'4h').index; parts=[]
    for tf,per in (('4h',6),('1D',1)):
        df=_res(h1,tf); c=df.close; r=c.pct_change()
        vol=r.rolling(30*per).std()*np.sqrt(365*per)
        sig=[np.sign(c/c.shift(N*per)-1) for N in LOOKBACKS]
        sig.append(pd.Series(_donch(c.values,df.high.rolling(20*per).max().shift(1).values,df.low.rolling(20*per).min().shift(1).values,
                                     df.high.rolling(10*per).max().shift(1).values,df.low.rolling(10*per).min().shift(1).values),index=c.index))
        for s in sig:
            w=(s*(SLEEVE_VOL/vol)).clip(-SLEEVE_CAP,SLEEVE_CAP).shift(1)   # known after the bar closes
            parts.append(w.reindex(g,method='ffill'))
    return pd.concat(parts,axis=1).fillna(0).sum(axis=1)/n_total_sleeves
def targets(hourly):
    coins=list(hourly); n=10*len(coins)
    E=pd.DataFrame({k:coin_exposure(v,n) for k,v in hourly.items()}).dropna()
    px=pd.DataFrame({k:_res(v,'4h').close for k,v in hourly.items()}).reindex(E.index)
    raw=(E*px.pct_change().shift(-1)).sum(axis=1)       # raw portfolio return of each 4h bar held
    daily=raw.resample('1D').apply(lambda x:(1+x).prod()-1)
    pv=daily.rolling(60).std().shift(1)*np.sqrt(365)    # uses complete past days only
    scale=(PORT_VOL/pv).clip(0,PORT_CAP).reindex(E.index,method='ffill')
    # today's bars use yesterday's scale: shift by one day already done above; ffill within the day
    T=E.mul(scale,axis=0)
    return (np.round(T/STEP)*STEP).fillna(0), scale, E


# ---------------------------------------------------------------- long-only (spot, e.g. Kraken Pro)
def long_only_votes(h1):
    """Share (0..1) of the 10 trend rules that say 'up' for one coin, on a 4h grid.
    Value at t = known after the candle that closed at t (decided at the close BEFORE t)."""
    g = _res(h1, '4h').index; votes = []
    for tf, per in (('4h', 6), ('1D', 1)):
        df = _res(h1, tf); c = df.close
        vs = [(c > c.shift(N * per)).astype(float).where(c.shift(N * per).notna()) for N in LOOKBACKS]
        hi20, lo10 = df.high.rolling(20 * per).max().shift(1), df.low.rolling(10 * per).min().shift(1)
        p = 0; pos = []
        for cv, h, l in zip(c.values, hi20.values, lo10.values):
            if p == 0 and cv > h: p = 1
            elif p == 1 and cv < l: p = 0
            pos.append(p)
        vs.append(pd.Series(pos, index=c.index, dtype=float))
        votes += [v.shift(1) for v in vs]
    return pd.concat([v.reindex(g, method='ffill') for v in votes], axis=1).mean(axis=1)


def long_only_targets(hourly, threshold=0.5):
    """1 = hold this coin (its share of the pot), 0 = cash."""
    return pd.DataFrame({k: (long_only_votes(v) >= threshold).astype(float) for k, v in hourly.items()}), \
           pd.DataFrame({k: long_only_votes(v) for k, v in hourly.items()})
