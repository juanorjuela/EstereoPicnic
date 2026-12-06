# Un Mundo Distinto — WebGL móvil (demo privada)

Demo **privada** de la experiencia 3D de Festival Estéreo Picnic (cliente Un Mundo Distinto), portada a navegador móvil con Three.js.  
Convención: en textos de UI se usa **experiencia**, nunca «juego».

> No modificar archivos Unity del repo. Todo el trabajo web vive solo en `web/`.

## Requisitos

- Node.js 20+
- Para regenerar assets: `assimp-utils`, ImageMagick (`convert`), `ffmpeg`, `python3` (+ Pillow opcional), y `scripts/gltfpack` (se descarga solo)

Unity **no** está disponible en este entorno de build; no se generó un export Unity WebGL de comparación.

## Cómo correr

```bash
cd web
npm install
npm run dev          # http://localhost:5173
npm run build        # salida estática en web/dist
npm run preview      # sirve dist
npm run test:e2e     # Playwright (Pixel 7 + iPhone 13, touch)
```

Abrí en el teléfono (misma red) o con emulación móvil. El audio y el gesto de inicio se desbloquean con **Empezar experiencia** (política de iOS).

## Qué está portado vs. simplificado

| Área | Estado |
|---|---|
| `WorldTiler` (tileSize 40, radio 3, recycle, prefab pick) | Portado desde `Assets/Scripts/WorldTiler.cs` + escena `TEST_JUAN` |
| Islas desde `Hills_Collection_01..10` | Layout parseado del YAML de prefabs → `public/assets/islands.json` |
| Props (hills, flowers, mushrooms, pinwheels, trees, shrooms) | FBX → GLB meshopt |
| Personaje 3ª persona + salto | Lógica tipo `PLAYER_CONTROLLER` (walk/run/jump) |
| Amigos + tips + contador + formación | Portado en lo esencial (`FriendManager` / `FriendNPC`); tips placeholder en español |
| Controles táctiles | Joystick virtual izq. + botón salto der.; WASD/flechas + Space de respaldo |
| Outline / edge look | Aproximación Sobel post-proceso (inspirada en `EdgeDetectionFeature`) |
| Cielo / piso | `CIELO.png` y `floor_texture.png` reducidos a WebP/JPG |
| Audio | Original no tenía audio en el repo; loop ambient + SFX **procedurales** (ver licencias) |
| Animaciones Mixamo | Reexportadas con Blender; Idle/Walk/Run/Jump re-bound al personaje |
| NPCs | Bailan (clips Hip Hop / Rumba / Dancing_*) sobre suelo/punto; altura por raycast |
| Unlit | `MeshBasicMaterial` con `_BaseColor` / atlas de `.mat` URP Unlit |
| Anillos lejanos / sol Unity | Simplificados a geometría estilizada |
| Punto ecológico textura 53 MB | Omitida; mesh ligero si convierte |
| Partículas Leaves | Omitidas |
| Ground-follow | Raycast a floors + hills (prioridad A) |

## Pipeline de assets

```bash
npm run assets:convert   # Blender FBX→GLB (ejes Unity) + islas + audio
npm run assets:islands   # solo reparsear prefabs Unity → islands.json
npm run assets:materials # dump de .mat Unlit/colores → materials.json
```

Detalle:

1. **Modelos**:
   - **Props/hills**: Assimp FBX→GLB (geometría Z-up como el FBX de Unity) + `gltfpack -c`. Las rotaciones del prefab YAML (p. ej. −90° X del importador) se aplican en runtime (`unityMath.ts`) para que queden de pie.
   - **Personajes/clips Mixamo**: Blender headless (`scripts/blender_fbx_to_glb.py`) para jerarquía limpia y animaciones que sí re-bindean.
2. **Texturas**: ImageMagick downscale → WebP/JPG (piso 1024, cielo ≤1024, atlas 1024). No se incluye el PNG de 53.5 MB.
3. **Islas**: `scripts/parse-islands.py` lee `Assets/Assets/Prefabs/Collections/*.prefab` y escribe `public/assets/islands.json`. Transforms Unity→Three en `src/systems/unityMath.ts`.
4. **Materiales**: la mayoría de Reworked usan **URP Unlit** (`guid 650dd952…`); el runtime usa `MeshBasicMaterial` con `_BaseColor` / atlas de `materials.json`.
5. **Audio**: `scripts/generate-audio.py` sintetiza WAV→OGG.
6. **Suelo**: raycast hacia abajo sobre floors + hills (`GroundSampler`) para caminar encima de las montañas.

### Licencias / fuentes de audio

| Archivo | Origen | Licencia |
|---|---|---|
| `ambient.ogg`, `footstep.ogg`, `jump.ogg` | Generados por `scripts/generate-audio.py` (síntesis propia, sin samples de terceros) | Dominio público / CC0 para esta demo |
| Personajes + animaciones Mixamo | Assets del proyecto Unity; **autorizados** para este uso según el dueño | Mixamo / Adobe (uso permitido declarado) |
| Props / hills / texturas del festival | Del repo Unity EstereoPicnic | Uso interno demo privada; no publicar sin OK del cliente |

## Controles

- **Móvil**: joystick abajo-izquierda (mover), botón SALTO abajo-derecha.
- **Escritorio (dev)**: WASD / flechas + Space.
- Pantalla completa `100dvh`, safe-area insets, portrait y landscape.

## Payload

Tras `npm run build`, medí con:

```bash
du -sh public/assets dist
find public/assets -type f -exec du -h {} + | sort -h
```

Meta de esta demo: assets iniciales del orden de **~2–4 MB** (modelos meshopt + texturas web + audio ogg), más el bundle JS de Three.

## Verificación Playwright

`npm run test:e2e` emula Pixel 7 e iPhone 13, usa touch, camina en varias direcciones lo suficiente para generar/reciclaje de islas, salta, mueve el joystick y espera ≥1 amigo. Artefactos (screenshots / video / notas FPS) se escriben en `/opt/cursor/artifacts` cuando corre en el entorno Cloud Agent.

## Notas

- Escena de referencia: `Assets/Scenes/TEST_JUAN.unity` (Build Settings). `Final Scene.unity` es anterior.
- Unity WebGL de comparación: **no posible** aquí (Unity Editor no instalado).
- No hay credenciales ni deploy público en este PR.
