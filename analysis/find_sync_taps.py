#!/usr/bin/env python3
"""
Find the sync taps (tap-tap ... tap on the table) in the Quest frame log and in the
Vicon export, and check them against the cross-correlation alignment.

    python3 find_sync_taps.py SESSION_frames.csv --vicon vicon.csv
    python3 find_sync_taps.py SESSION_frames.csv --vicon vicon.csv --scan-all

WHY
  The two systems are aligned by cross-correlating hand speed (analyse_session.py,
  estimate_lag). The taps are an independent check on that, made from three events
  instead of the whole session:
    - offset from the START taps should equal the cross-correlation offset
    - offset from the END taps should equal the START offset; the difference is
      clock drift over the session
  Added 23 Dec 2026, with SyncTaps.cs and FingertipFrameLogger.OnSync.

WHERE THE QUEST TAPS ARE
  SyncTaps.cs opens a frame window marked trial_number 0, with one event row
  'sync_start' (before trial 1) or 'sync_end' (after the last trial). Only those rows
  are searched on the Quest side.

HOW A TAP IS FOUND - in each system separately, on fingertip HEIGHT
  Quest height is right_tip_y; Vicon height is RFIN Z. A tap is a dip: the fingertip
  goes down and comes back up by at least MIN_DIP_QUEST_M / MIN_DIP_VICON_M within DIP_HALF_WINDOW_S each side.
  The pattern is three dips with uneven spacing:
      gap 1 (tap to tap)   GAP1_S
      gap 2 (the pause)    at least GAP2_MIN_RATIO x gap 1, within GAP2_S
  and the hand must stay roughly in one place (horizontal spread < MAX_SPREAD_M),
  which is what separates tapping from reaching. The tap time is the LOWEST point of
  each dip: the moment the finger meets the table.

  NOTE: RFIN sits on the back of the hand, not the fingertip. It still rises and
  falls with each tap, but by less, so its threshold is smaller. Tell the participant to tap with the
  whole hand moving from the wrist, lifting a few centimetres, not just the finger.

--scan-all
  Searches the WHOLE Quest file and the WHOLE Vicon file for the pattern, ignoring the
  sync rows. On a session recorded before sync taps existed it should find nothing:
  that is the check that reaching movements are not mistaken for taps.
"""
import argparse
import sys
import os

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyse_session import read_csv, read_vicon_rfin, estimate_lag   # noqa: E402

RATE = 100.0                 # both signals are resampled to this
# Down-and-back-up needed to count as a tap. Set on 23 Dec 2026 from five old sessions
# with no taps (--scan-all): at 8 mm the Quest found 4 false patterns in small hand
# movements during the foreperiods; at 12 mm and above, none. 15 mm keeps a margin.
# RFIN is on the back of the hand and moves less than the fingertip; 8 mm found no
# false patterns in any Vicon file.
MIN_DIP_QUEST_M = 0.015
MIN_DIP_VICON_M = 0.008
DIP_HALF_WINDOW_S = 0.35
# A tap lifts the hand a few centimetres. Deeper 'dips' are reaches or tracking jumps:
# the three false patterns left in P60 15 Oct at 15 mm all had dips of 7-39 cm.
MAX_DIP_M = 0.08
GAP1_S = (0.12, 0.70)
GAP2_MIN_RATIO = 1.5
GAP2_S = (0.40, 2.50)
MAX_SPREAD_M = 0.06


def resample(t, y):
    t = np.asarray(t, float)
    y = np.asarray(y, float)
    if len(t) < 10:
        return None, None
    tt = np.arange(t[0], t[-1], 1.0 / RATE)
    return tt, np.interp(tt, t, y)


def dips(t, h, min_dip):
    """Indexes of local minima that drop min_dip below the highest point on each side."""
    w = int(DIP_HALF_WINDOW_S * RATE)
    # The lowest-point test uses a NARROW window. With the rise window (w) the two quick
    # taps, ~0.3 s apart, compete and only the deeper one survives - found by a synthetic
    # test on 23 Dec 2026 before any real tap data existed.
    m = int(0.10 * RATE)
    k = np.ones(3) / 3.0
    hs = np.convolve(h, k, "same")
    out = []
    for i in range(w, len(hs) - w):
        if hs[i] != hs[i - m:i + m + 1].min():
            continue
        left = hs[i - w:i].max() - hs[i]
        right = hs[i + 1:i + w + 1].max() - hs[i]
        if min_dip <= left <= MAX_DIP_M and min_dip <= right <= MAX_DIP_M:
            if not out or i - out[-1] > 3:
                out.append(i)
    return out


def find_patterns(t, h, horiz, min_dip):
    """All tap-tap ... tap patterns. Returns [(t1, t2, t3, depth_score)]."""
    idx = dips(t, h, min_dip)
    found = []
    for a in range(len(idx) - 2):
        i1, i2, i3 = idx[a], idx[a + 1], idx[a + 2]
        g1 = t[i2] - t[i1]
        g2 = t[i3] - t[i2]
        if not (GAP1_S[0] <= g1 <= GAP1_S[1]):
            continue
        if not (GAP2_S[0] <= g2 <= GAP2_S[1] and g2 >= GAP2_MIN_RATIO * g1):
            continue
        seg = horiz[i1:i3 + 1]
        spread = float(np.max(np.linalg.norm(seg - seg.mean(axis=0), axis=1)))
        if spread > MAX_SPREAD_M:
            continue
        found.append((t[i1], t[i2], t[i3], spread))
    return found


def quest_signal(rows):
    t, h, xz, last = [], [], [], None
    for r in rows:
        if (r.get("right_confidence") or "").strip() in ("", "-1"):
            continue
        smp = r.get("right_sample_t")
        if smp == last:
            continue
        last = smp
        t.append(float(r["t_session_s"]))
        h.append(float(r["right_tip_y"]))
        xz.append((float(r["right_tip_x"]), float(r["right_tip_z"])))
    if len(t) < 10:
        return None
    tt, hh = resample(t, h)
    xz = np.asarray(xz)
    hx = np.column_stack([np.interp(tt, t, xz[:, 0]), np.interp(tt, t, xz[:, 1])])
    return tt, hh, hx


def vicon_signal(vt, vp, lo=None, hi=None):
    vt = np.asarray(vt)
    vp = np.asarray(vp)
    m = np.ones(len(vt), bool)
    if lo is not None:
        m &= (vt >= lo) & (vt <= hi)
    if m.sum() < 10:
        return None
    t, p = vt[m], vp[m]
    tt, hh = resample(t, p[:, 2])                  # Vicon Z is up
    hx = np.column_stack([np.interp(tt, t, p[:, 0]), np.interp(tt, t, p[:, 1])])
    return tt, hh, hx


def sync_windows(frames):
    """{label: [rows]} for every sync window in the file (trial_number 0)."""
    out, cur = {}, None
    for r in frames:
        if (r.get("trial_number") or "").strip() != "0":
            cur = None
            continue
        ev = (r.get("event") or "").strip()
        if ev.startswith("sync_"):
            cur = ev
            out[cur] = []
        if cur:
            out[cur].append(r)
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("frames_csv")
    ap.add_argument("--vicon", required=True)
    ap.add_argument("--scan-all", action="store_true")
    a = ap.parse_args()

    frames = read_csv(a.frames_csv)
    v = read_vicon_rfin(a.vicon)
    if v is None:
        sys.exit("No RFIN trajectory in the Vicon file.")
    vt, vp, vrate = v

    lag, z = estimate_lag(vt, vp, vrate, frames)
    qt0 = min(float(r["t_session_s"]) for r in frames
              if (r.get("right_confidence") or "").strip() not in ("", "-1"))
    # vicon_time = quest_t_session - qt0 + lag  (same mapping as validate_systems.v_at)
    xc_offset = (lag - qt0) if lag is not None else None
    print("SYNC TAPS")
    print("  cross-correlation: Vicon time = Quest t_session %+.3f s   (peak z = %.1f)"
          % (xc_offset if xc_offset is not None else float("nan"), z))
    print()

    if a.scan_all:
        q = quest_signal(frames)
        qn = len(find_patterns(*q, MIN_DIP_QUEST_M)) if q else 0
        vv = vicon_signal(vt, vp)
        vpat = find_patterns(*vv, MIN_DIP_VICON_M) if vv else []
        print("  --scan-all (whole files, sync rows ignored)")
        print("    Quest: %d tap patterns found" % qn)
        print("    Vicon: %d tap patterns found" % len(vpat))
        for p in vpat[:10]:
            print("      at Vicon %.2f s  (gaps %.2f, %.2f s, spread %.0f mm)"
                  % (p[0], p[1] - p[0], p[2] - p[1], p[3] * 1000))
        print("    On a session with no taps both should be 0.")
        return

    wins = sync_windows(frames)
    if not wins:
        print("  No sync rows in this frame file (trial_number 0, event sync_start/sync_end).")
        print("  Recorded before sync taps existed, or SyncTaps was switched off.")
        return

    offsets = {}
    for label in ("sync_start", "sync_end"):
        if label not in wins:
            print("  %s: not in the file" % label)
            continue
        q = quest_signal(wins[label])
        qp = find_patterns(*q, MIN_DIP_QUEST_M) if q else []
        print("  %s" % label)
        if len(qp) != 1:
            print("    Quest: %d tap patterns (need exactly 1)" % len(qp))
            continue
        q1 = qp[0]
        print("    Quest taps at t_session %.3f, %.3f, %.3f  (gaps %.2f, %.2f s)"
              % (q1[0], q1[1], q1[2], q1[1] - q1[0], q1[2] - q1[1]))
        if xc_offset is None:
            continue
        lo, hi = q1[0] + xc_offset - 3.0, q1[2] + xc_offset + 3.0
        vv = vicon_signal(vt, vp, lo, hi)
        vpat = find_patterns(*vv, MIN_DIP_VICON_M) if vv else []
        if len(vpat) != 1:
            print("    Vicon: %d tap patterns near the expected time (need exactly 1)" % len(vpat))
            continue
        v1 = vpat[0]
        d = [v1[i] - q1[i] for i in range(3)]
        off = float(np.mean(d))
        offsets[label] = off
        print("    Vicon taps at %.3f, %.3f, %.3f" % v1[:3])
        print("    offset from taps %+.3f s  (three taps agree within %.0f ms)"
              % (off, (max(d) - min(d)) * 1000))
        print("    vs cross-correlation: %+.0f ms" % ((off - xc_offset) * 1000))

    if len(offsets) == 2:
        print()
        print("  clock drift, end minus start: %+.0f ms" %
              ((offsets["sync_end"] - offsets["sync_start"]) * 1000))


if __name__ == "__main__":
    main()
