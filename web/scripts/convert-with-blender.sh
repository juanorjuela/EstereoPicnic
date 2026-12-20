#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WEB="$(cd "$(dirname "$0")/.." && pwd)"
REWORKED="$ROOT/Assets/Assets/Models/Reworked"
ANIM="$ROOT/Assets/Assets/Animations"
OUT="$WEB/public/assets/models"
RAW="/tmp/umd_blender_glb"
BLENDER_PY="$WEB/scripts/blender_fbx_to_glb.py"
GLTFPACK="$WEB/scripts/gltfpack"

mkdir -p "$RAW" "$OUT"/{props,chars,env}

if [[ ! -x "$GLTFPACK" ]]; then
  curl -sL -o /tmp/gltfpack-ubuntu.zip \
    "https://github.com/zeux/meshoptimizer/releases/download/v1.3/gltfpack-ubuntu.zip"
  unzip -qo /tmp/gltfpack-ubuntu.zip -d "$WEB/scripts"
  chmod +x "$GLTFPACK"
fi

blend() {
  local src="$1" name="$2" dest="$3"
  local anim_flag="${4:-}"
  local raw="$RAW/${name}.glb"
  [[ -f "$src" ]] || { echo "MISSING $src"; return 0; }
  if [[ -n "$anim_flag" ]]; then
    blender -b -P "$BLENDER_PY" -- "$src" "$raw" --anim >/tmp/blend_${name}.log 2>&1 || {
      echo "BLENDER FAIL $name"; tail -5 /tmp/blend_${name}.log; return 0;
    }
  else
    blender -b -P "$BLENDER_PY" -- "$src" "$raw" >/tmp/blend_${name}.log 2>&1 || {
      echo "BLENDER FAIL $name"; tail -5 /tmp/blend_${name}.log; return 0;
    }
  fi
  "$GLTFPACK" -i "$raw" -o "$dest/${name}.glb" -c >/dev/null 2>&1 || cp "$raw" "$dest/${name}.glb"
  echo "  $(du -h "$dest/${name}.glb" | cut -f1) $name"
}

echo "== Hills / props =="
for name in Hill_01 Hill_02 Hill_03 Hill_04; do
  blend "$REWORKED/Environment/${name}.fbx" "$name" "$OUT/props"
done
for name in Flower Flower_bunch_01 Flower_bunch_02 Flower_bunch_03 Flower_bunch_04 \
  Mushroom_Large_01 Mushroom_Large_02 Pinwheel_01 Pinwheel_02 Pinwheel_03 Pinwheel_04 Pinwheel_05 \
  Shrooms_01 Shrooms_02 Shrooms_03 Shrooms_04 Shrooms_05 Tree_01 Tree_02 Tree_03 Single_flower; do
  blend "$REWORKED/Props/${name}.fbx" "$name" "$OUT/props"
done
blend "$REWORKED/Props/Flower_Bunch_05.fbx" "Flower_Bunch_05" "$OUT/props"
blend "$ROOT/Assets/Assets/Models/Mushroom_Large_03 (1).fbx" "Mushroom_Large_03" "$OUT/props"
blend "$REWORKED/puntoecologico_1.fbx" "puntoecologico_1" "$OUT/props"

echo "== Characters + Mixamo clips =="
blend "$REWORKED/Characters/female_01.fbx" "female_01" "$OUT/chars" --anim
blend "$REWORKED/Characters/female_02.fbx" "female_02" "$OUT/chars" --anim
blend "$REWORKED/Characters/male_01.fbx" "male_01" "$OUT/chars" --anim
for name in Idle Walking Running Jumping; do
  blend "$ANIM/${name}.fbx" "anim_${name}" "$OUT/chars" --anim
done
for name in "Rumba Dancing" "Arms Hip Hop Dance" Dancing_02 Dancing_03y Dancing_04; do
  safe=${name// /_}
  blend "$ANIM/${name}.fbx" "anim_${safe}" "$OUT/chars" --anim
done

echo "Done."
du -sh "$OUT"/*
