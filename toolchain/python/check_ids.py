"""Check Isshin candidate IDs against known base/Kimi/Revenant layers.

Scans character model IDs (chr directory + ChrModelParam) and NPC/boss row IDs
(NpcParam, NpcThinkParam, ScratchedPartsParam, LockCamParam, battle-records).
It is a guard only; it does not replace a full MSB/EMEVD/FMG ID audit.
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[1]

DEFAULT_BASE = Path(r"<PROJECT_ROOT>/tools/NRChrFull")
DEFAULT_KIMI_MOD = Path(r"<NR_MODS_ROOT>/<kimi-mod>/payload/mod/chr")
DEFAULT_KIMI_ROOT = DEFAULT_KIMI_MOD.parent
DEFAULT_KIMI_NAMES = Path(r"<NR_LAUNCHER_WEBROOT>/battle-records/names.en.json")
DEFAULT_REV_MOD = Path(r"<NR_MODS_ROOT>/<revenant-mod>/payload/Revenant-Family-Content-1.1/mod")
DEFAULT_REGS = (
    Path(r"<NR_MODS_ROOT>/<kimi-mod>/payload/mod/regulation.bin"),
    DEFAULT_REV_MOD / "regulation.bin",
)
DEFAULT_PARAMTOOL = PROJECT / "scripts" / "ParamTool" / "bin" / "Release" / "net10.0" / "ParamTool.exe"
DEFAULT_OUTPUT = PROJECT / "S0" / "id_check.txt"

CANDIDATE_CHR = ("c6390", "c6391")
CANDIDATE_NPC = (
    "907030000",
    "907030001",
    "903251700",
    "903251701",
    # NpcParam rows usually follow modelId * 10000 for base characters.
    "63900000",
    "63910000",
)

PARAM_CHECKS = (
    ("ChrModelParam", "ChrModelParam.xml", [int(c[1:]) for c in CANDIDATE_CHR]),
    ("NpcParam", "NpcParam.xml", [int(x) for x in CANDIDATE_NPC]),
    ("NpcThinkParam", "NpcThinkParam.xml", [int(x) for x in CANDIDATE_NPC]),
    ("ScratchedPartsParam", "ScratchedPartsParam.xml", [int(x) for x in CANDIDATE_NPC]),
    ("LockCamParam", "LockCamParam.xml", [int(x) for x in CANDIDATE_NPC]),
)


def collect_chr_ids(directory: Path) -> set[str]:
    ids: set[str] = set()
    if not directory.is_dir():
        return ids
    for path in directory.iterdir():
        match = re.match(r"(?:chr_)?(c\d{4})", path.name, re.IGNORECASE)
        if match:
            ids.add(match.group(1).lower())
    return ids


def collect_param_rows(paramtool: Path, reg: Path, param: str, def_name: str) -> set[int] | None:
    if not paramtool.is_file() or not reg.is_file():
        return None
    proc = subprocess.run(
        [str(paramtool), "ids", str(reg), param, def_name],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if proc.returncode != 0:
        return None
    ids: set[int] = set()
    for line in proc.stdout.splitlines():
        m = re.match(r"^(\d+)\t", line)
        if m:
            ids.add(int(m.group(1)))
    return ids


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", type=Path, default=DEFAULT_BASE)
    parser.add_argument("--kimi-mod", type=Path, default=DEFAULT_KIMI_MOD)
    parser.add_argument("--kimi-root", type=Path, default=DEFAULT_KIMI_ROOT)
    parser.add_argument("--kimi-names", type=Path, default=DEFAULT_KIMI_NAMES)
    parser.add_argument("--rev-mod", type=Path, default=DEFAULT_REV_MOD)
    parser.add_argument("--paramtool", type=Path, default=DEFAULT_PARAMTOOL)
    parser.add_argument("--regs", type=Path, nargs="*", default=list(DEFAULT_REGS))
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    args = parser.parse_args()

    base_ids = collect_chr_ids(args.base)
    kimi_ids = collect_chr_ids(args.kimi_mod)
    rev_ids = collect_chr_ids(args.rev_mod / "chr")

    npc_ids: set[str] = set()
    if args.kimi_names.is_file():
        data = json.loads(args.kimi_names.read_text(encoding="utf-8"))
        npc_ids.update(str(k) for k in data.get("npcs", {}))
        npc_ids.update(str(k) for k in data.get("bossEn", {}))

    lines = []
    lines.append(f"base chr ids: {len(base_ids)}")
    lines.append(f"kimi chr ids: {len(kimi_ids)}")
    lines.append(f"revenant chr ids: {len(rev_ids)}")
    lines.append(f"kimi name ids: {len(npc_ids)}")
    lines.append("")
    lines.append("chr candidates:")
    for candidate in CANDIDATE_CHR:
        in_base = candidate in base_ids
        in_kimi = candidate in kimi_ids
        in_rev = candidate in rev_ids
        files = []
        if (args.kimi_root / "action" / "script" / f"{candidate}.hks").exists():
            files.append("kimi action/script")
        if (args.rev_mod / "action" / "script" / f"{candidate}.hks").exists():
            files.append("revenant action/script")
        occupied = in_base or in_kimi or in_rev or bool(files)
        status = "OCCUPIED" if occupied else "free"
        lines.append(
            f"  {candidate}: {status} (base={in_base}, kimi={in_kimi}, revenant={in_rev}, extra={files})"
        )
    lines.append("")
    lines.append("npc/boss candidates (battle-records):")
    for candidate in CANDIDATE_NPC:
        status = "OCCUPIED" if candidate in npc_ids else "free"
        lines.append(f"  {candidate}: {status}")

    # Param table audit (Kimi + Revenant regulations).
    for reg in args.regs:
        lines.append("")
        lines.append(f"param audit: {reg}")
        if not reg.is_file():
            lines.append("  SKIP (regulation missing)")
            continue
        for param, def_name, ids in PARAM_CHECKS:
            rows = collect_param_rows(args.paramtool, reg, param, def_name)
            if rows is None:
                lines.append(f"  {param}: SKIP (ParamTool or param unavailable)")
                continue
            for rid in ids:
                status = "OCCUPIED" if rid in rows else "free"
                lines.append(f"  {param} {rid}: {status}")

    args.output.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))
    print(f"\nWrote {args.output}")


if __name__ == "__main__":
    main()
