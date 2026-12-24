"""Read-only SHA-256 inventory for Isshin-related Sekiro character files.

Usage:
    python inventory_isshin.py
    python inventory_isshin.py --source "<SEKIRO_ROOT>/chr"
"""

from __future__ import annotations

import argparse
import csv
import hashlib
from pathlib import Path

DEFAULT_SOURCE = Path(r"<SEKIRO_ROOT>/chr")
DEFAULT_OUTPUT = Path(__file__).resolve().parents[1] / "S0" / "source_manifest.csv"

# Main target + related Isshin/Genichiro variants.
PREFIXES = ("c5400.", "c5401.", "c5403.", "c5408.", "c5409.",
            "c5410.", "c5420.", "c5430.", "c5440.",
            "c7100.", "c7101.", "c7102.", "c7103.", "c7109.",
            "c7110.", "c7111.")


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=DEFAULT_SOURCE)
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    args = parser.parse_args()

    source: Path = args.source
    if not source.is_dir():
        raise SystemExit(f"Source directory not found: {source}")

    files = sorted(
        p for p in source.iterdir()
        if p.is_file() and any(p.name.startswith(prefix) for prefix in PREFIXES)
    )

    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["file", "size", "sha256"])
        for path in files:
            writer.writerow([path.name, path.stat().st_size, sha256(path)])

    print(f"Wrote {len(files)} files to {args.output}")
    for path in files:
        print(f"  {path.name}")


if __name__ == "__main__":
    main()
