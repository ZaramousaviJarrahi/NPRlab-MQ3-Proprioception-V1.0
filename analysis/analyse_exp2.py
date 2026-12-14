#!/usr/bin/env python3
"""
Exp 2 analysis: perceived hand position, hand visible vs hidden.

    python3 analyse_exp2.py <session folder>

Reads  <session folder>/raw/   (never writes there)
Writes <session folder>/out/
    exp2_trials.csv        one row per trial, every measure
    exp2_by_condition.csv  Visible / Hidden / ToolCheck side by side
    exp2_by_position.csv   the same, for each of the 9 target positions
    session_summary.txt    everything in one page - read this first

THE THREE ERRORS (per trial, in mm)
    localisation  = dot   - pinch   how well they know where the hand is
    reach         = pinch - target  how well the hand moved
    perceived     = dot   - target  where they think they landed vs the target
    tool check    = dot   - ball    (ball visible, no reach) error of the dot tool itself
    hand check    = localisation with the hand STILL VISIBLE while the dot is placed:
                    which point of the hand the person takes as 'the pinch' (personal bias)
    hand drift    = how far the pinch point moved between the pinch and the dot confirm
                    (from the frames file). Large drift = the hand did not stay still.

FOR EACH ERROR
    distance  : 3D distance, mm (absolute error)
    lateral   : + = to the right   } signed, in the participant's own frame
    vertical  : + = up             } (the way they faced at the start),
    depth     : + = farther away   } so the mean is the BIAS (constant error)
    spread    : variable error = for each target position, the mean distance of the
                repeats from their own average point; then averaged over positions.
                This is PRECISION: how consistent, whatever the bias.
"""
import sys, os, glob, math
import numpy as np
import pandas as pd

ERRORS = {               # name: (from, to)  error = from - to
    "loc":  ("dot", "pinch"),
    "reach": ("pinch", "target"),
    "perc": ("dot", "target"),
}
NAMES = {"loc": "localisation (dot - pinch)", "reach": "reach (pinch - target)",
         "perc": "perceived (dot - target)", "tool": "tool check (dot - ball)"}
SHORT = {"loc": "localisation dot-pinch", "perc": "perceived    dot-target",
         "reach": "reach        pinch-target", "tool": "tool check   dot-ball"}
LONG_REACH_S = 4.0       # go tone -> pinch longer than this is flagged


def one(pattern, raw):
    f = sorted(glob.glob(os.path.join(raw, pattern)))
    return f


def yaw_from_targets(t):
    """The app turns the 9-target layout to the way the head faced at the start.
    Recover that turn from the targets: compare where they are (x, z) with where
    the layout says they should be (col, depth)."""
    t = t.dropna(subset=["col", "depth"]).drop_duplicates("loc_id")
    if len(t) < 3:
        return 0.0
    A = np.array(t[["col", "depth"]], dtype=float);  A -= A.mean(0)
    B = np.array(t[["target_x", "target_z"]], dtype=float);  B -= B.mean(0)
    # best rotation taking A to B (2D Procrustes, no scaling)
    s = (A[:, 0] * B[:, 1] - A[:, 1] * B[:, 0]).sum()
    c = (A * B).sum()
    return math.atan2(s, c)          # radians


def to_participant_frame(dx, dz, yaw):
    """World x/z error -> (lateral, depth) in the participant's frame."""
    c, s = math.cos(yaw), math.sin(yaw)
    lat = c * dx + s * dz
    dep = -s * dx + c * dz
    return lat, dep


def add_errors(df, yaw):
    for e, (a, b) in ERRORS.items():
        dx = (df[f"{a}_x"] - df[f"{b}_x"]) * 1000
        dy = (df[f"{a}_y"] - df[f"{b}_y"]) * 1000
        dz = (df[f"{a}_z"] - df[f"{b}_z"]) * 1000
        lat, dep = to_participant_frame(dx, dz, yaw)
        df[f"{e}_dist_mm"] = np.sqrt(dx**2 + dy**2 + dz**2)
        df[f"{e}_lat_mm"], df[f"{e}_vert_mm"], df[f"{e}_depth_mm"] = lat, dy, dep
    # tool check: no pinch. The tool error is dot - ball = the 'perc' columns.
    tc = df["condition"] == "ToolCheck"
    for part in ["dist", "lat", "vert", "depth"]:
        df[f"tool_{part}_mm"] = np.where(tc, df[f"perc_{part}_mm"], np.nan)
        for e in ERRORS:
            df.loc[tc, f"{e}_{part}_mm"] = np.nan
    return df


def spread(g, e):
    """Variable error: per target position, mean 3D distance of the repeats from
    their own mean point; then the mean over positions. Needs >= 2 repeats."""
    vals = []
    for _, p in g.groupby("loc_id"):
        P = p[[f"{e}_lat_mm", f"{e}_vert_mm", f"{e}_depth_mm"]].dropna().to_numpy()
        if len(P) >= 2:
            vals.append(np.linalg.norm(P - P.mean(0), axis=1).mean())
    return np.mean(vals) if vals else np.nan


def summarise(g, by_position=False):
    rows = []
    for cond, c in g.groupby("condition", sort=False):
        errs = ["tool"] if cond == "ToolCheck" else list(ERRORS)
        for e in errs:
            r = {"condition": cond, "error": NAMES[e], "n": int(c[f"{e}_dist_mm"].notna().sum()),
                 "distance_mm": c[f"{e}_dist_mm"].mean(),
                 "bias_lateral_mm": c[f"{e}_lat_mm"].mean(),
                 "bias_vertical_mm": c[f"{e}_vert_mm"].mean(),
                 "bias_depth_mm": c[f"{e}_depth_mm"].mean()}
            if not by_position:
                r["spread_mm"] = spread(c, e)
            rows.append(r)
    return pd.DataFrame(rows)


def main(session):
    raw, out = os.path.join(session, "raw"), os.path.join(session, "out")
    trials_files = one("trials_log_P*.csv", raw)
    if not trials_files:
        sys.exit(f"No trials_log_P*.csv in {raw}")
    os.makedirs(out, exist_ok=True)
    lines = []
    say = lambda s="": lines.append(s)

    say("Exp 2 session summary")
    say("=" * 60)
    say(f"folder: {session}")
    if len(trials_files) > 1:
        say(f"NOTE: {len(trials_files)} trial files (app restarted?). All are analysed together:")
        for f in trials_files: say("   " + os.path.basename(f))
    t = pd.concat([pd.read_csv(f).assign(source=os.path.basename(f)) for f in trials_files],
                  ignore_index=True)
    t["condition"] = t["condition"].astype(str)

    first = t.iloc[0]
    for k in ["participant", "order", "exp1_id", "code_version", "config_source", "confirm_with"]:
        if k in t.columns:
            v = first[k]
            say(f"{k:15s}{'' if pd.isna(v) else v}")

    yaw = yaw_from_targets(t[t["condition"] != "ToolCheck"])
    say(f"{'start heading':15s}{-math.degrees(yaw):.1f} deg (+ = turned right; errors are in the participant's own frame)")
    t = add_errors(t, yaw)

    # timing
    t["rt_s"] = t["t_left_home_s"] - t["t_go_s"]            # go tone -> hand leaves home
    t["mt_s"] = t["t_pinch_s"] - t["t_left_home_s"]         # leaves home -> pinch
    t["reach_total_s"] = t["t_pinch_s"] - t["t_go_s"]
    t["dot_time_s"] = np.where(t["condition"] == "ToolCheck",
                               t["t_dot_s"] - t["t_target_s"], t["t_dot_s"] - t["t_pinch_s"])

    # ---------------------------------------------------------------- frames
    frames_files = one("frames_P*.csv", raw)
    qc_frames = None
    if frames_files:
        f = pd.concat([pd.read_csv(x) for x in frames_files], ignore_index=True)
        r = f[f["phase"] == "reach"]
        qc_frames = r.groupby(["block", "trial"]).agg(
            reach_frames=("frame", "size"), tracked_pct=("tracked", "mean"),
            hand_visible_frames=("hand_visible", "sum")).reset_index()
        qc_frames["tracked_pct"] *= 100
        t = t.merge(qc_frames, on=["block", "trial"], how="left")
        # where the pinch point was at the dot confirm: last tracked frame of the dot phase
        d = f[(f["phase"] == "dot") & (f["tracked"] == 1)].dropna(subset=["pinch_x"])
        last = d.groupby(["block", "trial"]).tail(1)[["block", "trial", "pinch_x", "pinch_y", "pinch_z"]]
        last = last.rename(columns={"pinch_x": "pinch_end_x", "pinch_y": "pinch_end_y", "pinch_z": "pinch_end_z"})
        t = t.merge(last, on=["block", "trial"], how="left")
        t["hand_drift_mm"] = np.sqrt((t.pinch_end_x - t.pinch_x)**2 + (t.pinch_end_y - t.pinch_y)**2
                                     + (t.pinch_end_z - t.pinch_z)**2) * 1000
        t["loc_end_dist_mm"] = np.sqrt((t.dot_x - t.pinch_end_x)**2 + (t.dot_y - t.pinch_end_y)**2
                                       + (t.dot_z - t.pinch_end_z)**2) * 1000
        # HAND CHECK: the hand is still visible, so the person matches the hand they SEE at the
        # confirm, not where it was at the pinch. Its localisation = dot - hand at confirm.
        hc = (t.condition == "HandCheck") & t.pinch_end_x.notna()
        if hc.any():
            dx = (t.dot_x - t.pinch_end_x) * 1000; dy = (t.dot_y - t.pinch_end_y) * 1000
            dz = (t.dot_z - t.pinch_end_z) * 1000
            lat, dep = to_participant_frame(dx, dz, yaw)
            t.loc[hc, "loc_dist_mm"] = np.sqrt(dx**2 + dy**2 + dz**2)[hc]
            t.loc[hc, "loc_lat_mm"], t.loc[hc, "loc_vert_mm"], t.loc[hc, "loc_depth_mm"] = lat[hc], dy[hc], dep[hc]

    # ---------------------------------------------------------------- QC
    say()
    say("CHECKS")
    say("-" * 60)
    blocks = t.groupby(["block", "condition"], sort=True).size()
    for (b, c), n in blocks.items():
        exp = "" if b == 0 else ("  (45 expected)" if n != 45 else "  ok")
        say(f"block {b}  {c:10s} {n:3d} trials{exp}")
    if "order" in t.columns and pd.notna(first.get("order")):
        seen = "".join("A" if c == "Visible" else "B"
                       for b, c in t[t.block > 0].groupby("block")["condition"].first().items())
        planned = str(first["order"])
        verdict = ("ok" if seen == planned else
                   f"INCOMPLETE ({len(seen)} of {len(planned)} blocks)" if planned.startswith(seen) else "DIFFERENT")
        say(f"order planned {planned}, ran {seen}  {verdict}")
    if qc_frames is not None:
        hid = t[t["condition"] == "Hidden"]
        leaks = int((hid["hand_visible_frames"] > 0).sum())
        say(f"MANIPULATION CHECK: hidden trials with the hand visible in the reach: {leaks}"
            f"  {'ok' if leaks == 0 else 'PROBLEM'}")
        vis = t[t["condition"] == "Visible"]
        if len(vis):
            nv = int((vis["hand_visible_frames"] > 0).sum())
            say(f"                    visible trials with the hand shown:            {nv} of {len(vis)}")
        tr = t.loc[t.condition != "ToolCheck", "tracked_pct"]
        low = int((tr < 90).sum())
        say(f"hand tracking in the reach: median {tr.median():.0f}%, trials below 90%: {low}")
    else:
        say("no frames file: manipulation check and tracking NOT checked")
    if "hand_drift_mm" in t.columns:
        for cond, c in t[t.condition != "ToolCheck"].groupby("condition", sort=False):
            dr = c["hand_drift_mm"].dropna()
            if len(dr):
                say(f"hand drift during dot ({cond}): median {dr.median():.0f} mm, max {dr.max():.0f} mm"
                    + ("" if cond != "HandCheck" else
                       f"   (dot vs hand at confirm: {c['loc_end_dist_mm'].mean():.1f} mm)"))
    longr = t[(t.condition != "ToolCheck") & (t.reach_total_s > LONG_REACH_S)]
    say(f"long reaches (go -> pinch > {LONG_REACH_S:.0f} s): {len(longr)}"
        + ("" if longr.empty else "  trials " + ", ".join(
            f"{int(b)}/{int(n)} ({s:.1f} s)" for b, n, s in longr[["block", "trial", "reach_total_s"]].values)))

    # ---------------------------------------------------------------- results
    byc = summarise(t)
    byp = pd.concat([summarise(g, by_position=True).assign(loc_id=l, col=g.col.iloc[0], depth=g.depth.iloc[0])
                     for l, g in t.groupby("loc_id")], ignore_index=True)
    byp = byp[["loc_id", "col", "depth"] + [c for c in byp.columns if c not in ("loc_id", "col", "depth")]]

    say()
    say("ERRORS, mm   (bias: + right / + up / + farther)")
    say("-" * 60)
    say(f"{'':34s}{'n':>4s}{'dist':>7s}{'spread':>8s}{'lat':>7s}{'vert':>7s}{'depth':>7s}")
    for e in ["loc", "perc", "reach", "tool"]:
        sub = byc[byc.error == NAMES[e]]
        order = {"HandCheck": 0, "Visible": 1, "Hidden": 2, "ToolCheck": 3}
        sub = sub.sort_values("condition", key=lambda x: x.map(order))
        for _, r in sub.iterrows():
            say(f"{SHORT[e]:24s}{r.condition:>10s}{r.n:4d}{r.distance_mm:7.1f}{r.spread_mm:8.1f}"
                f"{r.bias_lateral_mm:7.1f}{r.bias_vertical_mm:7.1f}{r.bias_depth_mm:7.1f}")
    if (t.condition == "HandCheck").any():
        say("HandCheck localisation = dot vs the hand at the confirm (the hand is visible then)")
    if not (t.condition == "ToolCheck").any():
        say("tool check: none in this session (Run Tool Check was off)")

    say()
    say("TIMING, s (median)")
    say("-" * 60)
    for cond, c in t.groupby("condition", sort=False):
        if cond == "ToolCheck":
            say(f"{cond:10s} dot time {c.dot_time_s.median():.2f}")
        else:
            say(f"{cond:10s} reaction {c.rt_s.median():.2f}   movement {c.mt_s.median():.2f}"
                f"   dot time {c.dot_time_s.median():.2f}")

    say()
    say("Files in out/: exp2_trials.csv, exp2_by_condition.csv, exp2_by_position.csv")

    t.to_csv(os.path.join(out, "exp2_trials.csv"), index=False, float_format="%.4f")
    byc.to_csv(os.path.join(out, "exp2_by_condition.csv"), index=False, float_format="%.2f")
    byp.to_csv(os.path.join(out, "exp2_by_position.csv"), index=False, float_format="%.2f")
    with open(os.path.join(out, "session_summary.txt"), "w") as fh:
        fh.write("\n".join(lines) + "\n")
    print("\n".join(lines))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("usage: python3 analyse_exp2.py <session folder>")
    main(sys.argv[1])
