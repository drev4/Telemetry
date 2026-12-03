"""Load a vehicle profile and fill its TODO fields from simulator/defaults.yaml."""

import sys
from pathlib import Path

import yaml

DEFAULTS_PATH = Path(__file__).resolve().parents[2] / "defaults.yaml"  # shortcut: only works with an editable install or the Dockerfile (copies simulator/); switch to package data for wheels
PROFILE_SECTIONS = ("engine", "drivetrain", "calibration")


def find_vehicles_dir() -> Path:
    here = Path.cwd().resolve()
    for d in (here, *here.parents):
        if (d / "vehicles").is_dir():
            return d / "vehicles"
    sys.exit("error: no vehicles/ directory found above the current directory")


def load(vehicle: str | None, vehicles_dir: Path | None = None, warn=True):
    """Return (profile, p, model): raw profile, resolved profile-level values (flat), model params."""
    vehicles_dir = vehicles_dir or find_vehicles_dir()
    if vehicle is None:
        files = sorted(vehicles_dir.glob("*.yaml"))
        if len(files) != 1:
            sys.exit(f"error: pass --vehicle (found {[f.stem for f in files]})")
        vehicle = files[0].stem
    path = vehicles_dir / f"{vehicle}.yaml"
    if not path.exists():
        sys.exit(f"error: profile not found: {path}")
    profile = yaml.safe_load(path.read_text(encoding="utf-8"))
    if profile.get("id") != vehicle:
        sys.exit(f"error: profile id {profile.get('id')!r} does not match file name {vehicle!r}")
    defaults = yaml.safe_load(DEFAULTS_PATH.read_text(encoding="utf-8"))
    p = {}
    for section in PROFILE_SECTIONS:
        for key, default in defaults[section].items():
            value = (profile.get(section) or {}).get(key, "TODO")
            if value == "TODO" or (isinstance(value, list) and "TODO" in value):
                value = default
                if warn:
                    print(f"warning: {section}.{key} is TODO in profile, using synthetic default {default}",
                          file=sys.stderr)
            p[key] = value
    return profile, p, defaults["model"]
