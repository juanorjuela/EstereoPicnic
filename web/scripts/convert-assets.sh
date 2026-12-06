#!/usr/bin/env bash
# Regenerate web/public/assets from the Unity project (repo root).
# Requires: assimp, ImageMagick (convert), ffmpeg, python3+PIL
# Optional: scripts/gltfpack (meshopt) — downloaded by this script if missing.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WEB="$(cd "$(dirname "$0")/.." && pwd)"
REWORKED="$ROOT/Assets/Assets/Models/Reworked"
ANIM="$ROOT/Assets/Assets/Animations"
TEX="$ROOT/Assets/Assets/Textures"
OUT="$WEB/public/assets"
RAW="/tmp/umd_glb_raw"
GLTFPACK="$WEB/scripts/gltfpack"

mkdir -p "$OUT"/{models/props,models/chars,models/env,textures,audio} "$RAW"

if [[ ! -x "$GLTFPACK" ]]; then
  echo "Downloading gltfpack…"
  curl -sL -o /tmp/gltfpack-ubuntu.zip \
    "https://github.com/zeux/meshoptimizer/releases/download/v1.3/gltfpack-ubuntu.zip"
  unzip -o /tmp/gltfpack-ubuntu.zip -d "$WEB/scripts"
  chmod +x "$GLTFPACK"
fi

convert_pack() {
  local src="$1" name="$2" dest="$3"
  local raw="$RAW/${name}.glb"
  [[ -f "$src" ]] || { echo "MISSING $src"; return 0; }
  assimp export "$src" "$raw" -fglb2 >/dev/null
  "$GLTFPACK" -i "$raw" -o "$dest/${name}.glb" -c >/dev/null
  echo "  $(du -h "$dest/${name}.glb" | cut -f1) $name"
}

echo "== Props / hills =="
for name in Hill_01 Hill_02 Hill_03 Hill_04; do
  convert_pack "$REWORKED/Environment/${name}.fbx" "$name" "$OUT/models/props"
done
for name in Flower Flower_bunch_01 Flower_bunch_02 Flower_bunch_03 Flower_bunch_04 \
  Mushroom_Large_01 Mushroom_Large_02 Pinwheel_01 Pinwheel_02 Pinwheel_03 Pinwheel_04 Pinwheel_05 \
  Shrooms_01 Shrooms_02 Shrooms_03 Shrooms_04 Shrooms_05 Tree_01 Tree_02 Tree_03 Single_flower; do
  convert_pack "$REWORKED/Props/${name}.fbx" "$name" "$OUT/models/props"
done
convert_pack "$REWORKED/Props/Flower_Bunch_05.fbx" "Flower_Bunch_05" "$OUT/models/props"
convert_pack "$ROOT/Assets/Assets/Models/Mushroom_Large_03 (1).fbx" "Mushroom_Large_03" "$OUT/models/props"
# Punto ecológico booth (cm-authored FBX; runtime applies Unity ×0.01 file scale)
convert_pack "$ROOT/Assets/Assets/Models/Reworked/puntoecologico_1.fbx" "puntoecologico_1" "$OUT/models/props"

echo "== Environment =="
for name in "Clouds Near" "Clouds Far" Sun "Mountain Ring" TreeRing_01 TreeRing_02; do
  safe=${name// /_}
  convert_pack "$REWORKED/Environment/${name}.fbx" "$safe" "$OUT/models/env"
done

echo "== Characters + animations =="
convert_pack "$REWORKED/Characters/female_01.fbx" "female_01" "$OUT/models/chars"
convert_pack "$REWORKED/Characters/female_02.fbx" "female_02" "$OUT/models/chars"
convert_pack "$REWORKED/Characters/male_01.fbx" "male_01" "$OUT/models/chars"
for name in Idle Walking Running Jumping; do
  convert_pack "$ANIM/${name}.fbx" "anim_${name}" "$OUT/models/chars"
done

echo "== Textures =="
convert "$TEX/Reworked/floor_texture.png" -resize 1024x1024 -quality 82 "$OUT/textures/floor.webp"
convert "$TEX/Reworked/floor_texture.png" -resize 1024x1024 -quality 80 "$OUT/textures/floor.jpg"
convert "$TEX/CIELO.png" -resize 1024x1024\> -quality 80 "$OUT/textures/sky.webp"
convert "$TEX/CIELO.png" -resize 1024x1024\> -quality 78 "$OUT/textures/sky.jpg"
convert "$TEX/Reworked/Texture Atlas.jpg" -resize 1024x1024 -quality 85 "$OUT/textures/texture-atlas.webp"
convert "$TEX/Reworked/Texture Atlas.jpg" -resize 1024x1024 -quality 85 "$OUT/textures/texture-atlas.jpg"
convert "$TEX/Reworked/World.png" -resize 512x512 -quality 80 "$OUT/textures/world.webp"
convert "$TEX/Reworked/Leafe.png" "$OUT/textures/leaf.png"
# Prefer the 6.3MB source (not the 53MB duplicate) → 1024 webp for mobile
convert "$TEX/punto ecologicoFEP.png" -resize 1024x1024 -quality 82 "$OUT/textures/punto-ecologico.webp"

echo "== Island layouts from Unity YAML =="
python3 "$WEB/scripts/parse-islands.py"

echo "== Procedural audio (regenerate) =="
python3 "$WEB/scripts/generate-audio.py"

echo "Done. Payload:"
du -sh "$OUT" "$OUT"/*
