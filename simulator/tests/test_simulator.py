import gzip
import json
import os
import statistics
import uuid
from pathlib import Path

import pytest

from simulator import profile, sim

START = 1_767_225_600_000
FIXTURES = Path(__file__).parent / "fixtures" / "vehicles"
SESSION = "0193a7c2-5f1e-7b3a-9d10-2c4e8f6a1b00"
SIGNAL_NAMES = {"rpm", "battery_v", "temp_engine_c", "temp_egt_c", "lat", "lon", "alt_m", "speed_kmh",
                "heading_deg", "accel_x_g", "accel_y_g", "accel_z_g", "roll_deg", "pitch_deg", "throttle_pct",
                "wheel_speed_kmh", "temp_oil_c"}
RANGES = { "battery_v": (11, 15), "temp_engine_c": (0, 130), "temp_egt_c": (0, 1000),
          "lat": (-0.1, 0.1), "lon": (-0.1, 0.1), "alt_m": (0, 100), "speed_kmh": (0, 100),
          "heading_deg": (0, 360), "accel_x_g": (-2, 2), "accel_y_g": (-2, 2), "accel_z_g": (-1, 6.5),
          "roll_deg": (-60, 60), "pitch_deg": (-60, 60)}


@pytest.fixture(scope="module")
def setup():
    prof, p, model = profile.load("test", FIXTURES, warn=False)
    channels = {n: c for n, c in prof["channels"].items() if c.get("enabled")}
    return prof, p, model, channels


def run(setup, seconds=60, seed=1, faults=(), glitch=0.0):
    _, p, model, channels = setup
    return list(sim.messages("sim-01", SESSION, p, model, channels, seed, seconds, faults, START, glitch))


@pytest.fixture(scope="module")
def long_run(setup):
    return run(setup, seconds=360)


def values(msgs, sig):
    return [s[2] for m in msgs for s in m["samples"] if s[0] == sig]


def test_message_format(setup, long_run):
    prof, *_ = setup
    enabled = {s for c in prof["channels"].values() if c["enabled"] for s in c["signals"]}
    msg = long_run[5]
    assert set(msg) == {"v", "device", "session", "seq", "t0", "samples"}
    assert msg["v"] == 1 and msg["device"] == "sim-01"
    assert uuid.UUID(msg["session"]).version == 7
    assert msg["t0"] == START + 5000
    offsets = [s[1] for s in msg["samples"]]
    assert offsets == sorted(offsets) and 0 <= offsets[0] and offsets[-1] < 1000
    assert {s[0] for s in msg["samples"]} == enabled  # disabled channels (oil, throttle...) are not emitted
    for sig, hz in (("rpm", 20), ("battery_v", 1), ("temp_egt_c", 2), ("lat", 10), ("accel_z_g", 100)):
        assert len(values([msg], sig)) == hz


def test_seq_continuous_and_deterministic(setup):
    a, b = run(setup, 20, seed=3), run(setup, 20, seed=3)
    assert [m["seq"] for m in a] == list(range(20))
    assert a == b
    assert a != run(setup, 20, seed=4)


def test_physical_ranges(setup, long_run):
    for sig, (lo, hi) in RANGES.items():
        vals = values(long_run, sig)
        assert vals and lo <= min(vals) and max(vals) <= hi, sig
    redline = setup[1]["redline_rpm"]
    assert 0 <= min(values(long_run, "rpm")) and max(values(long_run, "rpm")) <= redline
    assert max(values(long_run, "rpm")) > 4000 and min(values(long_run, "rpm")) >= 1000


def test_landing_peaks(long_run):
    assert 3.0 <= max(values(long_run, "accel_z_g")) <= 6.5


def test_glitches_are_impossible_values(setup):
    vals = values(run(setup, 30, glitch=0.05), "rpm")
    assert any(v in (-999, 99999) for v in vals)


def test_fault_stator(setup):
    _, _, model, _ = setup
    ok, bad = run(setup, 120), run(setup, 120, faults=["stator"])
    assert max(values(ok, "rpm")) > model["charge_rpm"]
    assert max(values(ok, "battery_v")) > 14.0
    assert max(values(bad, "battery_v")) <= model["stator_max_v"] + 4 * model["noise"]["battery_v"]


def test_fault_air_filter(setup):
    ok, bad = run(setup, 120), run(setup, 120, faults=["air-filter"])
    diff = statistics.mean(values(bad, "temp_egt_c")[-60:]) - statistics.mean(values(ok, "temp_egt_c")[-60:])
    assert 35 < diff < 45


def test_fault_cooling(setup):
    ok, bad = run(setup, 120), run(setup, 120, faults=["cooling"])
    assert values(bad, "temp_engine_c")[-1] > values(ok, "temp_engine_c")[-1] + 5


def test_dropout_window():
    from simulator.cli import in_dropout

    assert sum(in_dropout(s, (30, 90)) for s in range(120)) == 60
    assert not in_dropout(29, (30, 90)) and in_dropout(30, (30, 90)) and not in_dropout(90, (30, 90))
    assert not in_dropout(5, None)


def test_session_is_unique_uuid7():
    a, b = sim.new_session(START), sim.new_session(START)
    assert a != b and uuid.UUID(a).version == 7


def test_file_header_and_cli(tmp_path, monkeypatch, capsys):
    from simulator import cli

    monkeypatch.chdir(tmp_path)
    monkeypatch.setattr(profile, "find_vehicles_dir", lambda: FIXTURES)
    cli.main(["--file", "--vehicle", "test", "--duration-min", "0.1", "--seed", "1"])
    [f] = (tmp_path / "out").glob("*.ndjson.gz")
    with gzip.open(f, "rt") as fh:
        lines = [json.loads(x) for x in fh]
    head = lines[0]
    assert set(head) == {"type", "v", "vehicle", "device", "session", "started_at", "fw"}
    assert f.name == f"{head['session']}.ndjson.gz" and head["vehicle"] == "test"
    assert [m["seq"] for m in lines[1:]] == list(range(6))


def test_load_dotenv_keeps_real_env(tmp_path, monkeypatch):
    from simulator import cli

    env = tmp_path / ".env"
    env.write_text("# comment\nSIM_T_A=from_file\nSIM_T_B='quoted'\nSIM_T_C=from_file\n", encoding="utf-8")
    monkeypatch.setenv("SIM_T_C", "real")
    for k in ("SIM_T_A", "SIM_T_B"):
        monkeypatch.delenv(k, raising=False)
    cli.load_dotenv(env)
    assert (os.environ["SIM_T_A"], os.environ["SIM_T_B"], os.environ["SIM_T_C"]) == ("from_file", "quoted", "real")
    for k in ("SIM_T_A", "SIM_T_B"):
        monkeypatch.delenv(k)
