"""CLI: --file writes {session}.ndjson.gz fast; --live also publishes to MQTT in (accelerated) real time."""

import argparse
import gzip
import json
import os
import signal
import sys
import threading
import time
from pathlib import Path

from . import profile, sim

FW = "0.0.0-sim"


def dumps(obj) -> str:
    return json.dumps(obj, separators=(",", ":"))


def parse_dropout(text: str) -> tuple[int, int]:
    try:
        a, b = (int(x) for x in text.split("-"))
    except ValueError:
        raise argparse.ArgumentTypeError("expected START-END in seconds, e.g. 30-90") from None
    if not 0 <= a < b:
        raise argparse.ArgumentTypeError("START must be below END")
    return a, b


def in_dropout(seq: int, window) -> bool:
    """Message seq covers simulated second [seq, seq+1); 30-90 drops 60 messages."""
    return window is not None and window[0] <= seq < window[1]


def positive(text: str) -> float:
    x = float(text)
    if x <= 0:
        raise argparse.ArgumentTypeError("must be > 0")
    return x


def load_dotenv(path: Path = Path(".env")) -> None:
    """Read KEY=VALUE lines from ./.env like compose's env_file; real environment variables win."""
    if not path.is_file():
        return
    for line in path.read_text(encoding="utf-8").splitlines():
        key, sep, value = line.strip().partition("=")
        if sep and key and not key.startswith("#"):
            os.environ.setdefault(key.strip(), value.strip().strip("\"'"))


def main(argv=None):
    load_dotenv()
    ap =argparse.ArgumentParser(prog="simulator", description="Synthetic ride following docs/data-contract.md")
    ap.add_argument("--live", action="store_true", help="publish to MQTT (and also write the file)")
    ap.add_argument("--file", action="store_true", help="write {session}.ndjson.gz to ./out, no MQTT, full speed")
    ap.add_argument("--vehicle", help="profile id in vehicles/ (default: the only one)")
    ap.add_argument("--device", default="sim-01")
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--duration-min", type=float, default=5.0)
    ap.add_argument("--speed", type=positive, default=1.0, help="live time acceleration, e.g. 10")
    ap.add_argument("--fault", action="append", choices=sim.FAULTS, default=[], help="repeatable")
    ap.add_argument("--dropout", type=parse_dropout, metavar="START-END",
                    help="live: no publishing between these simulated seconds (e.g. 30-90); the file is still written")
    args = ap.parse_args(argv)
    if not (args.live or args.file):
        ap.error("choose --live and/or --file")
    if args.dropout and not args.live:
        ap.error("--dropout needs --live")

    prof, p, model = profile.load(args.vehicle)
    vehicle = prof["id"]
    channels = {n: c for n, c in prof["channels"].items() if c.get("enabled")}
    start_ms = int(time.time() * 1000)
    session = sim.new_session(start_ms)
    duration_s = round(args.duration_min * 60)
    out = Path("out")
    out.mkdir(exist_ok=True)
    path = out / f"{session}.ndjson.gz"
    topic = f"{vehicle}/{args.device}"

    client = None

    def status(online, ts):
        return dumps({"v": 1, "device": args.device, "online": online, "fw": FW, "session": session, "ts": ts})

    if args.live:
        import paho.mqtt.client as mqtt

        client = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id=f"sim-{args.device}-{session[-6:]}")
        if os.environ.get("MQTT_USER"):
            client.username_pw_set(os.environ["MQTT_USER"], os.environ.get("MQTT_PASSWORD"))
        client.will_set(f"{topic}/status", status(False, start_ms), qos=1, retain=True)
        connected, result = threading.Event(), []

        def on_connect(_c, _u, _flags, reason_code, _props):
            result.append(reason_code)
            connected.set()

        client.on_connect = on_connect
        host, port = os.environ.get("MQTT_HOST", "localhost"), int(os.environ.get("MQTT_PORT", "1883"))
        try:
            client.connect(host, port)
        except OSError as e:
            sys.exit(f"error: cannot reach MQTT broker {host}:{port}: {e}")
        client.loop_start()
        if not connected.wait(5) or result[0].is_failure:
            client.loop_stop()
            sys.exit(f"error: MQTT connection to {host}:{port} failed ({result[0] if result else 'timeout'}); "
                     "check MQTT_USER / MQTT_PASSWORD")
        client.publish(f"{topic}/status", status(True, start_ms), qos=1, retain=True)

    signal.signal(signal.SIGTERM, signal.default_int_handler)  # same clean exit as Ctrl+C
    wall0, sent, n = time.monotonic(), 0, 0
    with gzip.open(path, "wt", encoding="utf-8") as f:
        f.write(dumps({"type": "header", "v": 1, "vehicle": vehicle, "device": args.device, "session": session,
                       "started_at": start_ms, "fw": FW}) + "\n")
        try:
            for msg in sim.messages(args.device, session, p, model, channels, args.seed, duration_s,
                                    args.fault, start_ms):
                line = dumps(msg)
                f.write(line + "\n")  # the file always gets everything, like the SD card
                n += 1
                if client:
                    t_end = msg["seq"] + 1
                    delay = wall0 + t_end / args.speed - time.monotonic()
                    if delay > 0:
                        time.sleep(delay)
                    if not in_dropout(msg["seq"], args.dropout):
                        client.publish(f"{topic}/telemetry", line, qos=1)
                        sent += 1
        except KeyboardInterrupt:
            print("interrupted, closing", file=sys.stderr)
        finally:
            if client:
                try:
                    client.publish(f"{topic}/status", status(False, int(time.time() * 1000)), qos=1,
                                   retain=True).wait_for_publish(5)
                except (RuntimeError, ValueError):
                    print("warning: could not publish final status (not connected)", file=sys.stderr)
                finally:
                    client.loop_stop()
                    client.disconnect()
    print(f"{path}: {n} messages" + (f", {sent} published" if client else ""), file=sys.stderr)


if __name__ == "__main__":
    main()
