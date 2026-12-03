"""Physical model: closed track, speed profile, drivetrain, thermal, battery, IMU, GPS.

Runs at a fixed 5 ms step (200 Hz, the fastest signal in the contract); each channel samples at its profile hz.
"""

import bisect
import math
import os
import random
import time
import uuid

G = 9.81
DT = 0.005
STEPS_PER_S = 200
FAULTS = ("stator", "air-filter", "cooling")


def new_session(start_ms: int) -> str:
    """UUIDv7 by hand: 48-bit ms timestamp, version 7, variant 10, rest from os.urandom (never seeded)."""
    r = int.from_bytes(os.urandom(10), "big")
    n = (start_ms << 80) | (0x7 << 76) | (((r >> 62) & 0xFFF) << 64) | (0b10 << 62) | (r & (2**62 - 1))
    return str(uuid.UUID(int=n))


def _wrap(a: float) -> float:
    return (a + math.pi) % (2 * math.pi) - math.pi


class Track:
    """Star-shaped closed curve r(theta) (cannot self-intersect), scaled to the target length, at 3 m spacing."""

    def __init__(self, rng: random.Random, tp: dict):
        self.length = tp["length_m"]
        harmonics = [(k, rng.uniform(0.5, 1.0) * 0.3 / k, rng.uniform(0, 2 * math.pi)) for k in range(2, 6)]
        n = 6000
        raw = []
        for i in range(n):
            th = 2 * math.pi * i / n
            r = 1 + sum(a * math.cos(k * th + ph) for k, a, ph in harmonics)
            raw.append((r * math.cos(th), r * math.sin(th)))
        cum = [0.0]
        for i in range(n):
            (x0, y0), (x1, y1) = raw[i], raw[(i + 1) % n]
            cum.append(cum[-1] + math.hypot(x1 - x0, y1 - y0))
        scale = self.length / cum[-1]
        self.m = round(self.length / 3)
        self.ds = self.length / self.m
        self.xy = []
        for j in range(self.m):
            target = j * self.ds / scale
            i = min(bisect.bisect_right(cum, target) - 1, n - 1)
            f = (target - cum[i]) / (cum[i + 1] - cum[i])
            (x0, y0), (x1, y1) = raw[i], raw[(i + 1) % n]
            self.xy.append(((x0 + f * (x1 - x0)) * scale, (y0 + f * (y1 - y0)) * scale))
        # heading (math angle) of each segment; curvature (+ = left) smoothed over 5 points
        self.hdg = [
            math.atan2(self.xy[(j + 1) % self.m][1] - self.xy[j][1], self.xy[(j + 1) % self.m][0] - self.xy[j][0])
            for j in range(self.m)
        ]
        k0 = [_wrap(self.hdg[j] - self.hdg[j - 1]) / self.ds for j in range(self.m)]
        self.kappa = [sum(k0[(j + o) % self.m] for o in range(-2, 3)) / 5 for j in range(self.m)]
        # jumps on the straightest spots, one per quarter, away from each other
        n_j = tp["jumps"]
        self.jumps = []
        for q in range(n_j):
            lo, hi = q * self.m // n_j, (q + 1) * self.m // n_j
            best = min(range(lo + 10, hi - 10), key=lambda j: sum(abs(self.kappa[(j + o) % self.m]) for o in range(-8, 9)))
            self.jumps.append(best * self.ds)
        # speed profile: curvature/jump caps, then braking (backward) and acceleration (forward) passes, 2 laps
        v = [min(tp["max_speed_kmh"] / 3.6, math.sqrt(tp["lat_g_max"] * G / max(abs(k), 1e-6))) for k in self.kappa]
        for sj in self.jumps:
            for j in range(self.m):
                d = min(abs(j * self.ds - sj), self.length - abs(j * self.ds - sj))
                if d < 8:
                    v[j] = min(v[j], tp["jump_speed_kmh"] / 3.6)
        v = [max(x, 3.0) for x in v]
        for _ in range(2):
            for j in range(self.m - 1, -2, -1):
                v[j] = min(v[j], math.sqrt(v[(j + 1) % self.m] ** 2 + 2 * tp["brake_ms2"] * self.ds))
            for j in range(self.m + 1):
                v[j % self.m] = min(v[j % self.m], math.sqrt(v[j - 1] ** 2 + 2 * tp["accel_ms2"] * self.ds))
        self.profile = v

    def at(self, s: float):
        """(x, y, index) at arc length s, linear interpolation between points."""
        f, i = math.modf((s % self.length) / self.ds)
        i = int(i)
        (x0, y0), (x1, y1) = self.xy[i], self.xy[(i + 1) % self.m]
        return x0 + f * (x1 - x0), y0 + f * (y1 - y0), i


def messages(device, session, p, m, channels, seed, duration_s, faults=(), start_ms=None,
             glitch_rate=0.0005):
    """Yield one telemetry message per simulated second. `channels` = enabled channels of the profile."""
    start_ms = int(time.time() * 1000) if start_ms is None else start_ms
    rng = random.Random(seed)
    noise_rng = random.Random(f"noise-{seed}")
    tp, noise = m["track"], m["noise"]
    track = Track(rng, tp)
    alt_phase = rng.uniform(0, 2 * math.pi)
    idle, redline = p["idle_rpm"], p["redline_rpm"]
    n_air = round(tp["air_time_s"] / DT)
    total = [p["primary_ratio"] * g * p["final_ratio"] for g in p["gear_ratios"]]
    if m["charge_rpm"] <= idle:
        raise ValueError(f"charge_rpm ({m['charge_rpm']}) must be above idle_rpm ({idle})")
    for ch in channels.values():
        if STEPS_PER_S % ch["hz"]:
            raise ValueError(f"hz {ch['hz']} does not divide {STEPS_PER_S}")
    tc = {"engine": (m["temp_engine"], "temp_engine_c"), "egt": (m["temp_egt"], "temp_egt_c"),
          "oil": (m["temp_oil"], "temp_oil_c")}
    temps = {k: m["ambient_c"] for k in tc}
    s = v = a_f = 0.0
    rpm_f = float(idle)
    takeoff = land = None
    seq, batch = 0, []
    lat0 = 111320.0  # m per degree of latitude; coordinates are around (0, 0), cos(lat) ~ 1

    for k in range(duration_s * STEPS_PER_S):
        t = k * DT
        # speed follows the profile with acceleration limits
        s_prev = s
        dv = max(-tp["brake_ms2"] * DT, min(tp["accel_ms2"] * DT, track.profile[track.at(s)[2]] - v))
        a_f += ((dv / DT) - a_f) * DT / 0.3
        v += dv
        s += v * DT
        x, y, i = track.at(s)
        if takeoff is None:
            for sj in track.jumps:
                if math.floor((s - sj) / track.length) != math.floor((s_prev - sj) / track.length):
                    takeoff, land = k, k + n_air + (k + n_air) % 2  # landing on an IMU sample (even step)
                    peak = rng.uniform(tp["landing_g_min"], tp["landing_g_max"])
        air = takeoff is not None and k < land
        since = (k - land) * DT if takeoff is not None and k >= land else None
        if since is not None and since > 0.5:
            takeoff = land = None
            since = None

        # drivetrain
        wheel_rpm = v / p["wheel_circumference_m"] * 60
        gear = next((g for g, r in enumerate(total) if wheel_rpm * r <= m["shift_rpm_frac"] * redline),
                    len(total) - 1)
        rpm_f += (max(idle, wheel_rpm * total[gear]) - rpm_f) * DT / m["rpm_tau_s"]
        rpm = min(rpm_f, redline)
        load = max(0.0, min(1.0, 0.6 * (rpm - idle) / (redline - idle) + 0.4 * max(0.0, a_f) / tp["accel_ms2"]))

        # thermal: first-order response towards a load-dependent equilibrium
        for name, (c, _) in tc.items():
            eq = c["eq_idle"] + (c["eq_full"] - c["eq_idle"]) * load
            tau = c["tau_s"]
            if name == "egt" and "air-filter" in faults:
                eq += m["fault_air_filter_egt_c"]
            if name == "engine" and "cooling" in faults:
                eq += m["fault_cooling_eq_c"]
                tau *= m["fault_cooling_tau_factor"]
            temps[name] += (eq - temps[name]) * DT / tau
        batt = m["battery_rest_v"] + (m["battery_charge_v"] - m["battery_rest_v"]) * max(
            0.0, min(1.0, (rpm - idle) / (m["charge_rpm"] - idle)))
        if "stator" in faults:
            batt = min(batt, m["stator_max_v"])

        # IMU: longitudinal/lateral from motion, weightless in the air, damped spike on landing, vibration ~ rpm
        lat_g = v * v * track.kappa[i] / G
        ax, ay, az = a_f / G, lat_g, 1.0
        alt = m["altitude_base_m"] + m["altitude_swing_m"] * math.sin(2 * math.pi * s / track.length + alt_phase)
        if air:
            ax, ay, az = 0.0, 0.0, 0.05
            f = (k - takeoff) / (land - takeoff)
            alt += 4 * (G * tp["air_time_s"] ** 2 / 8) * f * (1 - f)
        elif since is not None:
            az += (peak - 1) * math.exp(-since / 0.05) * math.cos(2 * math.pi * 8 * since)
        vib = m["vibration_g"] * rpm / redline
        phase = 2 * math.pi * (rpm / 60) * t
        ax += vib * math.sin(phase)
        ay += vib * math.sin(phase + 1.0)
        az += vib * math.cos(phase)
        susp = 100 - 30 * (az - 1)
        truth = {
            "rpm": rpm, "battery_v": batt, "temp_engine_c": temps["engine"], "temp_egt_c": temps["egt"],
            "temp_oil_c": temps["oil"], "lat": y / lat0, "lon": x / lat0, "alt_m": alt, "speed_kmh": v * 3.6,
            "heading_deg": (90 - math.degrees(track.hdg[i])) % 360, "accel_x_g": ax, "accel_y_g": ay,
            "accel_z_g": az, "roll_deg": math.degrees(math.atan(lat_g)), "pitch_deg": -0.3 * math.degrees(math.atan(ax)),
            "throttle_pct": 100 * load, "wheel_speed_kmh": v * 3.6,
            "susp_fl_mm": susp + 20 * ay, "susp_fr_mm": susp - 20 * ay,
            "susp_rl_mm": susp + 20 * ay, "susp_rr_mm": susp - 20 * ay,
        }

        off = (k % STEPS_PER_S) * 5
        for ch in channels.values():
            if k % (STEPS_PER_S // ch["hz"]):
                continue
            for sig in ch["signals"]:
                if sig not in truth:
                    raise ValueError(f"signal {sig} is not modelled by the simulator")
                sigma = noise.get(sig, noise["susp_mm"] if sig.startswith("susp") else noise["default"])
                val = truth[sig] + noise_rng.gauss(0, sigma)
                if sig == "rpm":
                    val = round(max(0.0, min(redline, val)))
                else:
                    val = round(val, 6 if sig in ("lat", "lon") else 3 if sig.startswith("accel") else 2)
                if sig == "heading_deg":
                    val %= 360
                if sig in ("speed_kmh", "wheel_speed_kmh", "throttle_pct"):
                    val = max(0.0, val)
                if glitch_rate and noise_rng.random() < glitch_rate:
                    val = noise_rng.choice([-999, 99999])  # impossible on purpose: ingestion must filter
                batch.append([sig, off, val])

        if (k + 1) % STEPS_PER_S == 0:
            yield {"v": 1, "device": device, "session": session, "seq": seq, "t0": start_ms + seq * 1000,
                   "samples": batch}
            seq += 1
            batch = []
