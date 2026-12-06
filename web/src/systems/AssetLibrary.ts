import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { MeshoptDecoder } from 'three/examples/jsm/libs/meshopt_decoder.module.js';
import { clone as cloneSkinned } from 'three/examples/jsm/utils/SkeletonUtils.js';

export type IslandProp = {
  prefab: string;
  position: [number, number, number];
  rotation: [number, number, number, number];
  scale: [number, number, number];
};

export type IslandFriend = {
  position: [number, number, number];
  rotation: [number, number, number, number];
  scale: [number, number, number];
};

export type IslandTemplate = {
  floorScale: [number, number, number];
  props: IslandProp[];
  friends: IslandFriend[];
};

type UnityMat = {
  shaderKind: string;
  baseColor: [number, number, number, number];
  baseMap: string | null;
};

const PROP_FILES: Record<string, string> = {
  Hill_01: 'props/Hill_01.glb',
  Hill_02: 'props/Hill_02.glb',
  Hill_03: 'props/Hill_03.glb',
  Hill_04: 'props/Hill_04.glb',
  Flower: 'props/Flower.glb',
  Flower_bunch_01: 'props/Flower_bunch_01.glb',
  Flower_bunch_02: 'props/Flower_bunch_02.glb',
  Flower_bunch_03: 'props/Flower_bunch_03.glb',
  Flower_bunch_04: 'props/Flower_bunch_04.glb',
  Flower_Bunch_05: 'props/Flower_Bunch_05.glb',
  Mushroom_Large_01: 'props/Mushroom_Large_01.glb',
  Mushroom_Large_02: 'props/Mushroom_Large_02.glb',
  Mushroom_Large_03: 'props/Mushroom_Large_03.glb',
  Pinwheel_01: 'props/Pinwheel_01.glb',
  Pinwheel_02: 'props/Pinwheel_02.glb',
  Pinwheel_03: 'props/Pinwheel_03.glb',
  Pinwheel_04: 'props/Pinwheel_04.glb',
  Pinwheel_05: 'props/Pinwheel_05.glb',
  Shrooms_01: 'props/Shrooms_01.glb',
  Shrooms_02: 'props/Shrooms_02.glb',
  Shrooms_03: 'props/Shrooms_03.glb',
  Shrooms_04: 'props/Shrooms_04.glb',
  Shrooms_05: 'props/Shrooms_05.glb',
  Tree_01: 'props/Tree_01.glb',
  Tree_02: 'props/Tree_02.glb',
  Tree_03: 'props/Tree_03.glb',
  Single_flower: 'props/Single_flower.glb',
  puntoecologico_1: 'props/puntoecologico_1.glb',
};

/** Prefab → Unity material name for unlit color/atlas (from Correct Prefabs / Reworked). */
const PREFAB_MATERIAL: Record<string, string> = {
  Hill_01: 'Grass_fixed',
  Hill_02: 'Grass_fixed',
  Hill_03: 'Grass_darker',
  Hill_04: 'Grass_fixed',
  Flower: 'Texture Atlas',
  Flower_bunch_01: 'Texture Atlas',
  Flower_bunch_02: 'Texture Atlas',
  Flower_bunch_03: 'Texture Atlas',
  Flower_bunch_04: 'Texture Atlas',
  Flower_Bunch_05: 'Texture Atlas',
  Mushroom_Large_01: 'Texture Atlas',
  Mushroom_Large_02: 'Texture Atlas',
  Mushroom_Large_03: 'Texture Atlas',
  Pinwheel_01: 'Texture Atlas',
  Pinwheel_02: 'Texture Atlas',
  Pinwheel_03: 'Texture Atlas',
  Pinwheel_04: 'Texture Atlas',
  Pinwheel_05: 'Texture Atlas',
  Shrooms_01: 'Texture Atlas',
  Shrooms_02: 'Texture Atlas',
  Shrooms_03: 'Texture Atlas',
  Shrooms_04: 'Texture Atlas',
  Shrooms_05: 'Texture Atlas',
  Tree_01: 'Texture Atlas',
  Tree_02: 'Texture Atlas',
  Tree_03: 'Texture Atlas',
  Single_flower: 'Texture Atlas',
  puntoecologico_1: 'puntoEcologico',
};

export class AssetLibrary {
  readonly templates: Record<string, IslandTemplate> = {};
  readonly islandNames: string[] = [];
  readonly propPrototypes = new Map<string, THREE.Object3D>();
  playerModel: THREE.Group | null = null;
  friendModel: THREE.Group | null = null;
  animations: Record<string, THREE.AnimationClip> = {};
  danceClips: THREE.AnimationClip[] = [];
  floorTexture: THREE.Texture | null = null;
  atlasTexture: THREE.Texture | null = null;
  skyTexture: THREE.Texture | null = null;
  /** Downscaled from Unity `punto ecologicoFEP.png` (not the 53MB duplicate). */
  puntoTexture: THREE.Texture | null = null;
  materials: Record<string, UnityMat> = {};
  floorUnlit: THREE.MeshBasicMaterial | null = null;

  private readonly gltf = new GLTFLoader();
  private readonly textures = new THREE.TextureLoader();

  constructor() {
    this.gltf.setMeshoptDecoder(MeshoptDecoder);
  }

  async load(onProgress: (msg: string) => void): Promise<void> {
    onProgress('Plantillas de islas…');
    const [islands, mats] = await Promise.all([
      fetch('assets/islands.json').then((r) => r.json()) as Promise<Record<string, IslandTemplate>>,
      fetch('assets/materials.json').then((r) => r.json()) as Promise<Record<string, UnityMat>>,
    ]);
    Object.assign(this.templates, islands);
    this.islandNames.push(...Object.keys(islands));
    this.materials = mats;

    onProgress('Texturas…');
    const [floor, atlas, sky, punto] = await Promise.all([
      this.loadTexture('assets/textures/floor.webp', true),
      this.loadTexture('assets/textures/texture-atlas.webp', false),
      this.loadTexture('assets/textures/sky.webp', false),
      this.loadTexture('assets/textures/punto-ecologico.webp', true),
    ]);
    this.floorTexture = floor;
    this.floorTexture.wrapS = this.floorTexture.wrapT = THREE.RepeatWrapping;
    this.floorTexture.repeat.set(2, 2);
    this.floorTexture.colorSpace = THREE.SRGBColorSpace;

    this.atlasTexture = atlas;
    this.atlasTexture.colorSpace = THREE.SRGBColorSpace;
    this.atlasTexture.flipY = false;

    this.skyTexture = sky;
    this.skyTexture.colorSpace = THREE.SRGBColorSpace;

    this.puntoTexture = punto;
    this.puntoTexture.colorSpace = THREE.SRGBColorSpace;
    this.puntoTexture.wrapS = this.puntoTexture.wrapT = THREE.ClampToEdgeWrapping;

    const grass = this.materials['Grass_plane']?.baseColor ?? [1, 1, 1, 1];
    this.floorUnlit = new THREE.MeshBasicMaterial({
      map: this.floorTexture,
      color: new THREE.Color(grass[0], grass[1], grass[2]),
    });

    onProgress('Props del mundo…');
    const needed = new Set<string>();
    for (const t of Object.values(this.templates)) {
      for (const p of t.props) needed.add(p.prefab);
    }
    needed.add('puntoecologico_1');
    await Promise.all(
      [...needed].map(async (name) => {
        const file = PROP_FILES[name];
        if (!file) return;
        try {
          const obj = await this.loadGltf(`assets/models/${file}`);
          this.prepareProp(obj, name);
          this.propPrototypes.set(name, obj);
        } catch (e) {
          console.warn('prop load failed', name, e);
        }
      }),
    );

    onProgress('Personaje y animaciones Mixamo…');
    const [
      playerGltf,
      friendGltf,
      idle,
      walk,
      run,
      jump,
      dance1,
      dance2,
      dance3,
    ] = await Promise.all([
      this.loadGltfFull('assets/models/chars/female_01.glb'),
      this.loadGltfFull('assets/models/chars/male_01.glb'),
      this.loadGltfFull('assets/models/chars/anim_Idle.glb'),
      this.loadGltfFull('assets/models/chars/anim_Walking.glb'),
      this.loadGltfFull('assets/models/chars/anim_Running.glb'),
      this.loadGltfFull('assets/models/chars/anim_Jumping.glb'),
      this.loadGltfFull('assets/models/chars/anim_Arms_Hip_Hop_Dance.glb'),
      this.loadGltfFull('assets/models/chars/anim_Dancing_02.glb'),
      this.loadGltfFull('assets/models/chars/anim_Rumba_Dancing.glb'),
    ]);

    this.playerModel = playerGltf.scene;
    this.applyCharacterUnlit(this.playerModel);
    this.friendModel = friendGltf.scene;
    this.applyCharacterUnlit(this.friendModel);

    const take = (g: Awaited<ReturnType<typeof this.loadGltfFull>>, key: string) => {
      const clip = g.animations[0];
      if (!clip) return;
      const cleaned = this.stripRootMotionXZ(clip.clone());
      cleaned.name = key;
      this.animations[key] = cleaned;
    };
    take(idle, 'Idle');
    take(walk, 'Walk');
    take(run, 'Run');
    take(jump, 'Jump');

    for (const g of [dance1, dance2, dance3]) {
      if (g.animations[0]) {
        const c = this.stripRootMotionXZ(g.animations[0].clone());
        c.name = g.animations[0].name || 'Dance';
        this.danceClips.push(c);
      }
    }

    onProgress('Assets listos');
  }

  cloneProp(name: string): THREE.Object3D | null {
    const proto = this.propPrototypes.get(name);
    if (!proto) return null;
    return proto.clone(true);
  }

  cloneCharacter(kind: 'player' | 'friend'): THREE.Object3D {
    const src = kind === 'player' ? this.playerModel! : this.friendModel!;
    return cloneSkinned(src);
  }

  /** Make a MeshBasicMaterial from Unity .mat dump (unlit solid / atlas). */
  makeUnlitForPrefab(prefab: string): THREE.MeshBasicMaterial {
    const matName = PREFAB_MATERIAL[prefab] || 'Texture Atlas';
    const um = this.materials[matName];
    const color = um?.baseColor ?? [1, 1, 1, 1];
    const usePunto = /puntoecologico/i.test(prefab) || matName === 'puntoEcologico';
    const wantsAtlas =
      !usePunto &&
      (!um?.baseMap ||
        /Texture Atlas|Sprites|World/i.test(um.baseMap) ||
        matName.includes('Texture Atlas'));
    const useFloor = /Grass|floor/i.test(matName) || /floor_texture/i.test(um?.baseMap || '');
    return new THREE.MeshBasicMaterial({
      color: new THREE.Color(color[0], color[1], color[2]),
      map: usePunto
        ? this.puntoTexture
        : useFloor
          ? this.floorTexture
          : wantsAtlas
            ? this.atlasTexture
            : null,
      side: THREE.DoubleSide,
    });
  }

  private prepareProp(root: THREE.Object3D, name: string): void {
    root.name = name;
    /**
     * Unity ModelImporter useFileScale: this FBX is authored in cm
     * (assimp bounds ±50/±35/±30). Unity applies ×0.01 → ~1×0.7×0.6 m booth;
     * Assimp/gltf keep raw cm, which painted a ~100 m white cube over the scene.
     */
    if (/puntoecologico/i.test(name)) {
      root.scale.setScalar(0.01);
      root.updateMatrixWorld(true);
      const box = new THREE.Box3().setFromObject(root);
      root.position.y -= box.min.y;
      root.updateMatrixWorld(true);
    }

    const unlit = this.makeUnlitForPrefab(name);
    root.traverse((child) => {
      const mesh = child as THREE.Mesh;
      if (!mesh.isMesh) return;
      mesh.castShadow = false;
      mesh.receiveShadow = true;
      mesh.material = unlit.clone();
      // Mark hills for ground raycasts
      if (/^Hill_/i.test(name)) {
        mesh.userData.ground = true;
      }
    });
    root.userData.prefab = name;
    root.userData.isHill = /^Hill_/i.test(name);
  }

  private applyCharacterUnlit(root: THREE.Object3D): void {
    // Exact Unity Unlit _BaseColor values from Old/*.mat (URP Unlit guid 650dd952…)
    const skin = this.materials['Skin']?.baseColor ?? [1, 0.8, 0.7, 1];
    const clothes = this.materials['Clothes']?.baseColor ?? [0.2364455, 0.16233535, 0.6037736, 1];
    const hair = this.materials['Hair and Face']?.baseColor ?? [1, 0.2783019, 0.3345999, 1];
    const body = this.materials['Ch46_body_mod']?.baseColor ?? [1, 1, 1, 1];
    let meshIndex = 0;
    root.traverse((child) => {
      const mesh = child as THREE.Mesh;
      if (!mesh.isMesh) return;
      const matName =
        (Array.isArray(mesh.material) ? mesh.material[0]?.name : mesh.material?.name) || '';
      const n = `${mesh.name} ${matName}`.toLowerCase();
      let c = body;
      if (/hair|face|head|brows/.test(n)) c = hair;
      else if (/skin|arm|leg|hand|foot|body/.test(n)) c = skin;
      else if (/cloth|shirt|pant|shoe|dress|ch46/.test(n)) c = clothes;
      else {
        // Mixamo often has a single skinned mesh — tint clothes/skin by index heuristic
        c = meshIndex === 0 ? clothes : skin;
      }
      meshIndex++;
      // Prefer solid Unlit colors (readable vs green hills). Keep atlas if clearly textured.
      const hasMap = !!(Array.isArray(mesh.material)
        ? (mesh.material[0] as THREE.MeshStandardMaterial)?.map
        : (mesh.material as THREE.MeshStandardMaterial)?.map);
      mesh.material = new THREE.MeshBasicMaterial({
        color: new THREE.Color(c[0], c[1], c[2]),
        map: hasMap && this.atlasTexture ? this.atlasTexture : null,
        side: THREE.DoubleSide,
      });
    });
  }

  /** Keep feet planted: remove hips translation (root motion X/Y/Z) from Mixamo clips. */
  private stripRootMotionXZ(clip: THREE.AnimationClip): THREE.AnimationClip {
    clip.tracks = clip.tracks.filter((track) => {
      return !/Hips\.position$/.test(track.name);
    });
    return clip;
  }

  private loadTexture(url: string, flipY: boolean): Promise<THREE.Texture> {
    return new Promise((resolve, reject) => {
      this.textures.load(
        url,
        (tex) => {
          tex.flipY = flipY;
          resolve(tex);
        },
        undefined,
        reject,
      );
    });
  }

  private async loadGltf(url: string): Promise<THREE.Object3D> {
    const gltf = await this.loadGltfFull(url);
    return gltf.scene;
  }

  private loadGltfFull(url: string) {
    return this.gltf.loadAsync(url);
  }
}
