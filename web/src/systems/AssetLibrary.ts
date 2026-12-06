import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { MeshoptDecoder } from 'three/examples/jsm/libs/meshopt_decoder.module.js';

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
};

export class AssetLibrary {
  readonly templates: Record<string, IslandTemplate> = {};
  readonly islandNames: string[] = [];
  readonly propPrototypes = new Map<string, THREE.Object3D>();
  playerModel: THREE.Group | null = null;
  friendModel: THREE.Group | null = null;
  animations: Record<string, THREE.AnimationClip> = {};
  floorTexture: THREE.Texture | null = null;
  atlasTexture: THREE.Texture | null = null;
  skyTexture: THREE.Texture | null = null;

  private readonly gltf = new GLTFLoader();
  private readonly textures = new THREE.TextureLoader();

  constructor() {
    this.gltf.setMeshoptDecoder(MeshoptDecoder);
  }

  async load(onProgress: (msg: string) => void): Promise<void> {
    onProgress('Plantillas de islas…');
    const islands = (await fetch('assets/islands.json').then((r) => r.json())) as Record<
      string,
      IslandTemplate
    >;
    Object.assign(this.templates, islands);
    this.islandNames.push(...Object.keys(islands));

    onProgress('Texturas…');
    const [floor, atlas, sky] = await Promise.all([
      this.loadTexture('assets/textures/floor.webp', true),
      this.loadTexture('assets/textures/texture-atlas.webp', false),
      this.loadTexture('assets/textures/sky.webp', false),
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
    this.skyTexture.mapping = THREE.EquirectangularReflectionMapping;

    onProgress('Props del mundo…');
    const needed = new Set<string>();
    for (const t of Object.values(this.templates)) {
      for (const p of t.props) needed.add(p.prefab);
    }
    await Promise.all(
      [...needed].map(async (name) => {
        const file = PROP_FILES[name];
        if (!file) return;
        const obj = await this.loadGltf(`assets/models/${file}`);
        this.prepareProp(obj, name);
        this.propPrototypes.set(name, obj);
      }),
    );

    onProgress('Personaje y animaciones…');
    const [playerGltf, friendGltf, idle, walk, run, jump] = await Promise.all([
      this.loadGltfFull('assets/models/chars/female_01.glb'),
      this.loadGltfFull('assets/models/chars/male_01.glb'),
      this.loadGltfFull('assets/models/chars/anim_Idle.glb'),
      this.loadGltfFull('assets/models/chars/anim_Walking.glb'),
      this.loadGltfFull('assets/models/chars/anim_Running.glb'),
      this.loadGltfFull('assets/models/chars/anim_Jumping.glb'),
    ]);

    this.playerModel = playerGltf.scene;
    this.applyAtlas(this.playerModel);
    this.friendModel = friendGltf.scene;
    this.applyAtlas(this.friendModel);

    const pick = (g: Awaited<ReturnType<typeof this.loadGltfFull>>, key: string) => {
      const clip = g.animations[0];
      if (clip) {
        clip.name = key;
        this.animations[key] = clip;
      }
    };
    // Prefer clips embedded in character if present, else Mixamo anim GLBs
    if (playerGltf.animations[0]) {
      playerGltf.animations[0].name = 'Idle';
      this.animations.Idle = playerGltf.animations[0];
    }
    pick(idle, 'Idle');
    pick(walk, 'Walk');
    pick(run, 'Run');
    pick(jump, 'Jump');

    onProgress('Assets listos');
  }

  cloneProp(name: string): THREE.Object3D | null {
    const proto = this.propPrototypes.get(name);
    if (!proto) return null;
    return proto.clone(true);
  }

  private prepareProp(root: THREE.Object3D, name: string): void {
    root.name = name;
    root.traverse((child) => {
      const mesh = child as THREE.Mesh;
      if (!mesh.isMesh) return;
      mesh.castShadow = false;
      mesh.receiveShadow = false;
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        const m = mat as THREE.MeshStandardMaterial;
        if (m.map) {
          m.map.colorSpace = THREE.SRGBColorSpace;
          m.map.flipY = false;
        } else if (this.atlasTexture && /Flower|Shroom|Mushroom|Pinwheel|Tree|Hill/i.test(name)) {
          m.map = this.atlasTexture;
          m.needsUpdate = true;
        }
        if ('metalness' in m) m.metalness = 0.05;
        if ('roughness' in m) m.roughness = 0.85;
        m.side = THREE.DoubleSide;
      }
    });
  }

  private applyAtlas(root: THREE.Object3D): void {
    root.traverse((child) => {
      const mesh = child as THREE.Mesh;
      if (!mesh.isMesh) return;
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        const m = mat as THREE.MeshStandardMaterial;
        if (this.atlasTexture) {
          m.map = this.atlasTexture;
          m.needsUpdate = true;
        }
        if ('metalness' in m) m.metalness = 0.0;
        if ('roughness' in m) m.roughness = 0.8;
      }
    });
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
