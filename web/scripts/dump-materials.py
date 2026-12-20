#!/usr/bin/env python3
import json, re
from pathlib import Path
ASSETS = Path(__file__).resolve().parents[2] / "Assets"
OUT = Path(__file__).resolve().parents[1] / "public" / "assets" / "materials.json"
UNLIT = "650dd9526735d5b46b79224bc6e94025"
LIT = "933532a4fcc9baf4fa0491de14d08ed7"

def main():
    guid_map = {}
    for meta in ASSETS.rglob("*.meta"):
        t = meta.read_text(errors="ignore")
        m = re.search(r"^guid:\s*([a-f0-9]+)", t, re.M)
        if m:
            guid_map[m.group(1)] = str(meta)[:-5]
    mats = {}
    for mat_path in ASSETS.rglob("*.mat"):
        t = mat_path.read_text(errors="ignore")
        sg = re.search(r"m_Shader: \{fileID: \d+, guid: ([a-f0-9]+)", t)
        shader_guid = sg.group(1) if sg else ""
        bc = re.search(
            r"_BaseColor: \{r: ([-\d.]+), g: ([-\d.]+), b: ([-\d.]+), a: ([-\d.]+)\}", t
        )
        bm = re.search(
            r"_BaseMap:\n\s*m_Texture: \{fileID: \d+, guid: ([a-f0-9]+)", t
        ) or re.search(
            r"_MainTex:\n\s*m_Texture: \{fileID: \d+, guid: ([a-f0-9]+)", t
        )
        tex = None
        if bm:
            tp = guid_map.get(bm.group(1), "")
            tex = Path(tp).name if tp else bm.group(1)
        kind = "unlit" if shader_guid == UNLIT else ("lit" if shader_guid == LIT else "other")
        color = [float(x) for x in bc.groups()] if bc else [1, 1, 1, 1]
        mats[mat_path.stem] = {"shaderKind": kind, "baseColor": color, "baseMap": tex}
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(mats, indent=2))
    print("wrote", OUT, len(mats))

if __name__ == "__main__":
    main()
