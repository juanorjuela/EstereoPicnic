# Un Mundo Distinto — Estéreo Picnic

Proyecto Unity 3D de Ringlete Interactivo para Estéreo Picnic. Experiencia interactiva "Un Mundo Distinto", con la versión del festival que incluye el contador de amigos, NPCs y EcoTips.

## Requisitos

- Unity `6000.3.11f1` (URP `17.3.0`, Input System `1.19.0`)
- Git LFS (`git lfs install`)

## Escena principal

Escena activa en Build Settings: `Assets/Scenes/TEST_JUAN.unity`.

## Estructura

- `Assets/`: proyecto Unity (escenas, scripts, prefabs, arte y configuración).
- `Packages/` y `ProjectSettings/`: paquetes y ajustes del proyecto.
- `web/`: demo móvil en Three.js presente en `origin/main`. No forma parte del proyecto fuente de Unity.

## Flujo de Git

- No hacer push directo a `main`.
- Trabajar siempre en ramas y abrir un Pull Request para integrar cambios.
- No commitear builds compilados (`Build/`, `Builds/`), `Library/`, ni `Assets/_Recovery/`.
- Los binarios pesados (texturas, modelos, audio, fuentes y video) se versionan con Git LFS cuando está instalado.
