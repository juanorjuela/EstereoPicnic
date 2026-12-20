# Un Mundo Distinto — WebGL móvil (demo privada)

Demo **privada** de la experiencia 3D de Festival Estéreo Picnic (cliente Un Mundo Distinto), portada a navegador móvil con Three.js.  
Convención: en textos de UI se usa **experiencia**, nunca «juego».

> No modificar archivos Unity del repo. Todo el trabajo web vive solo en `web/`.

## Requisitos

- Node.js 20+
- Para regenerar assets: Blender (personajes), `assimp-utils` (props), ImageMagick, `ffmpeg`, `python3`, `scripts/gltfpack`

Unity **no** está en este VM; no hubo export Unity WebGL de comparación.

## Cómo correr

```bash
cd web
npm install
npm run dev          # http://localhost:5173
npm run build        # salida estática en web/dist
npm run preview
npm run test:e2e     # Playwright Pixel 7 + iPhone 13 (touch)
```

## Fidelidad a `TEST_JUAN.unity`

Valores de la escena (no defaults del `.cs`):

| Parámetro | Valor |
|---|---|
| walk / run / jump | **3 / 12 / 9** |
| gravityMultiplier / rotationSmooth | **3 / 30** |
| Camera distance / height / pitch | **5 / 1 / 4°** |
| FOV / near / far | **56.9 / 0.1 / 600** |
| follow / rot smooth; orbit | **3 / 3**; mouse orbit **off** |
| Fog | **off** |
| Camera background | RGB(0.192, 0.302, 0.475) |
| Ambient sky / ground | (0.212,0.227,0.259) / (0.047,0.043,0.035) |
| Directional Light | GO **inactive** in scene |
| EdgeDetection (Mobile_Renderer) | black, intensity 1, thickness 1, depthTh 0.01, normalTh 0.4 |
| WorldTiler | tileSize **40** (Unity radius 3) |
| CharacterController | height **2**, radius 0.2 |

Prioridad A: raycast ground-follow sobre floors + hills (caminar encima de montañas, saltar y aterrizar en la superficie).

### Compromisos móviles (solo los necesarios)

1. **`radiusInTiles = 2`** vs Unity 3 — ~20 FPS en e2e headless con islas 5×5.
2. **`pixelRatio ≤ 1.75`** (Unity Mobile renderScale 0.8).
3. **Outline** = Sobel de luma (aprox. de depth+normals URP EdgeDetectionFeature).
4. **Skybox** procedural de Unity → color sólido del Camera background + sky dome (CIELO/CustomSkybox no activos en TEST_JUAN).
5. **Textura punto ecológico** 11k/53MB → **1024 webp** (~55 KB) desde `punto ecologicoFEP.png`.
6. **Partículas Leaves** omitidas.
7. **Directional Light** inactivo en TEST_JUAN; solo hemisphere + fill suave para legibilidad Unlit.
8. **Camera collision min distance 3** vs Unity 0.5 — evita lente dentro del personaje en coronas densas.

## Pipeline de assets

```bash
npm run assets:convert   # props Assimp + chars Blender + islas + audio
npm run assets:islands
npm run assets:materials
```

1. **Props/hills**: Assimp (Z-up como el FBX) + quaternions del prefab YAML (incl. −90° X del import Unity).
2. **Personajes/clips Mixamo**: Blender headless → GLB limpio; rebind Idle/Walk/Run/Jump; NPCs con clips de baile.
3. **Materiales**: dump URP Unlit `_BaseColor` → `MeshBasicMaterial`.
4. **Islas**: `parse-islands.py` → `islands.json`; transforms en `unityMath.ts`.

## Licencias audio

`ambient.ogg` / `footstep.ogg` / `jump.ogg`: generados por `scripts/generate-audio.py` (CC0 / dominio público para esta demo). Mixamo cleared for use (owner).
