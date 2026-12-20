#!/usr/bin/env python3
"""Parse Unity Hills_Collection_*.prefab YAML into web/public/assets/islands.json."""
from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "Assets"
COLLECTIONS = ASSETS / "Assets" / "Prefabs" / "Collections"
OUT = Path(__file__).resolve().parents[1] / "public" / "assets" / "islands.json"

COLLECTIONS_ORDER = [
    "Hills_Collection_01",
    "Hills_Collection_02",
    "Hills_Collection_03",
    "Hill_Collection_04",
    "Hills_Collection_05",
    "Hills_Collection_06",
    "Hills_Collection_07",
    "Hills_Collection_08",
    "Hills_Collection_09",
    "Hills_Collection_10",
]


def build_guid_map() -> dict[str, str]:
    guid_map: dict[str, str] = {}
    for meta in ASSETS.rglob("*.meta"):
        text = meta.read_text(errors="ignore")
        m = re.search(r"^guid:\s*([a-f0-9]+)", text, re.M)
        if m:
            guid_map[m.group(1)] = str(meta)[:-5]
    return guid_map


def prefab_name(path: str) -> str:
    return Path(path).name.replace(".prefab", "")


def parse_collection(path: Path, guid_map: dict[str, str], prefer_correct: dict[str, str]) -> dict:
    text = path.read_text(errors="ignore")
    all_prefabs = {
        g: prefab_name(p) for g, p in guid_map.items() if p.endswith(".prefab")
    }
    instances: list[dict] = []
    for block in re.split(r"--- !u!1001 &\d+", text)[1:]:
        src = re.search(
            r"m_SourcePrefab:\s*\{fileID:\s*\d+,\s*guid:\s*([a-f0-9]+)", block
        )
        if not src:
            continue
        guid = src.group(1)
        name = prefer_correct.get(guid) or all_prefabs.get(guid) or guid[:8]
        props: dict[str, float] = {}
        for axis in ("x", "y", "z"):
            m = re.search(
                rf"propertyPath:\s*m_LocalPosition\.{axis}\s*\n\s*value:\s*([-\d.eE+]+)",
                block,
            )
            if m:
                props[f"pos_{axis}"] = float(m.group(1))
            m = re.search(
                rf"propertyPath:\s*m_LocalRotation\.{axis}\s*\n\s*value:\s*([-\d.eE+]+)",
                block,
            )
            if m:
                props[f"rot_{axis}"] = float(m.group(1))
            m = re.search(
                rf"propertyPath:\s*m_LocalScale\.{axis}\s*\n\s*value:\s*([-\d.eE+]+)",
                block,
            )
            if m:
                props[f"scale_{axis}"] = float(m.group(1))
        m = re.search(
            r"propertyPath:\s*m_LocalRotation\.w\s*\n\s*value:\s*([-\d.eE+]+)", block
        )
        if m:
            props["rot_w"] = float(m.group(1))
        instances.append(
            {
                "prefab": name,
                "position": [
                    props.get("pos_x", 0.0),
                    props.get("pos_y", 0.0),
                    props.get("pos_z", 0.0),
                ],
                "rotation": [
                    props.get("rot_x", 0.0),
                    props.get("rot_y", 0.0),
                    props.get("rot_z", 0.0),
                    props.get("rot_w", 1.0),
                ],
                "scale": [
                    props.get("scale_x", 1.0),
                    props.get("scale_y", 1.0),
                    props.get("scale_z", 1.0),
                ],
            }
        )

    floor = re.search(
        r"m_Name:\s*floor\n[\s\S]*?m_LocalScale:\s*\{x:\s*([-\d.]+),\s*y:\s*([-\d.]+),\s*z:\s*([-\d.]+)\}",
        text,
    )
    floor_scale = (
        [float(floor.group(1)), float(floor.group(2)), float(floor.group(3))]
        if floor
        else [5.0, 1.0, 5.0]
    )

    props_out = []
    friends = []
    for inst in instances:
        if inst["prefab"] == "Leaves":
            continue
        if inst["prefab"] == "NPCs_1":
            friends.append(
                {
                    "position": inst["position"],
                    "rotation": inst["rotation"],
                    "scale": inst["scale"],
                }
            )
            continue
        props_out.append(inst)

    return {"floorScale": floor_scale, "props": props_out, "friends": friends}


def main() -> None:
    guid_map = build_guid_map()
    prefer_correct = {
        g: prefab_name(p)
        for g, p in guid_map.items()
        if p.endswith(".prefab") and "/Correct Prefabs/" in p.replace("\\", "/")
    }
    islands: dict[str, dict] = {}
    for name in COLLECTIONS_ORDER:
        path = COLLECTIONS / f"{name}.prefab"
        if not path.exists():
            print("MISSING", path)
            continue
        islands[name] = parse_collection(path, guid_map, prefer_correct)
        print(
            name,
            "props",
            len(islands[name]["props"]),
            "friends",
            len(islands[name]["friends"]),
        )
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(islands, separators=(",", ":")))
    print("wrote", OUT, OUT.stat().st_size, "bytes")


if __name__ == "__main__":
    main()
