import * as THREE from 'three';
import { AssetLibrary } from './systems/AssetLibrary';
import { WorldTiler } from './systems/WorldTiler';
import { PlayerController } from './systems/PlayerController';
import { FriendSystem } from './systems/FriendSystem';
import { InputSystem } from './systems/Input';
import { AudioManager } from './systems/AudioManager';
import { GroundSampler } from './systems/GroundSampler';
import { UnityCameraFollower } from './systems/UnityCamera';
import { EdgeDetectionPipeline } from './post/EdgeDetection';
import { unityToThreePosition } from './systems/unityMath';

/** TEST_JUAN.unity Camera m_BackGroundColor (sRGB bytes → hex). */
const UNITY_BG = new THREE.Color(0x314c79);
const UNITY_AMB_SKY = new THREE.Color(0x363a42);
const UNITY_AMB_GROUND = new THREE.Color(0x0c0b09);
export class Experience {
  private readonly renderer: THREE.WebGLRenderer;
  private readonly scene = new THREE.Scene();
  private readonly camera: THREE.PerspectiveCamera;
  private readonly clock = new THREE.Clock();
  private readonly assets = new AssetLibrary();
  private readonly input = new InputSystem();
  private readonly audio = new AudioManager();
  private readonly ground = new GroundSampler();
  private unityCam!: UnityCameraFollower;
  private tiler!: WorldTiler;
  private player!: PlayerController;
  private friends!: FriendSystem;
  private edges!: EdgeDetectionPipeline;
  private running = false;
  private raf = 0;
  private fps = 0;
  private frames = 0;
  private fpsAccum = 0;
  private readonly perfEl: HTMLElement;
  private lastGroundRefresh = 0;
  private baseGround: THREE.Mesh | null = null;
  private sky: THREE.Mesh | null = null;

  debug = {
    tilesSpawned: 0,
    tilesActive: 0,
    friends: 0,
    player: { x: 0, y: 0, z: 0 },
    fps: 0,
    jumped: false,
    movedCells: 0,
  };

  private lastCell = { x: 0, z: 0 };
  private didJump = false;

  /**
   * Mobile compromises (only when required). Listed for Juan:
   * - WorldTiler radiusInTiles: Unity=3 (7×7); we use 2 (5×5) while headless e2e sits ~20 FPS.
   * - pixelRatio capped at 1.75 (Unity Mobile_RPAsset renderScale 0.8).
   * - Outline is luma-Sobel approx of depth+normals EdgeDetectionFeature (no MRT depth/normal on all mobiles).
   * - Default Unity procedural skybox → solid Camera.backgroundColor (CIELO/CustomSkybox not active in TEST_JUAN).
   * - Directional Light GameObject is inactive in TEST_JUAN; we keep a very soft fill only so Unlit atlas reads, intensity << Unity sun.
   */
  constructor(private readonly container: HTMLElement) {
    this.renderer = new THREE.WebGLRenderer({
      antialias: false,
      powerPreference: 'high-performance',
      alpha: false,
    });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.75));
    this.renderer.setSize(window.innerWidth, window.innerHeight, false);
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.toneMapping = THREE.NoToneMapping;
    this.renderer.setClearColor(UNITY_BG, 1);
    this.container.appendChild(this.renderer.domElement);

    this.camera = new THREE.PerspectiveCamera(56.9, window.innerWidth / window.innerHeight, 0.1, 600);
    this.audio.attach(this.camera);
    this.unityCam = new UnityCameraFollower(this.camera);

    this.perfEl = document.querySelector('#perf')!;
    window.addEventListener('resize', this.onResize);
    window.addEventListener('orientationchange', this.onResize);
  }

  async load(onProgress: (msg: string) => void): Promise<void> {
    await this.assets.load(onProgress);
    await this.audio.load();

    // Fog OFF in TEST_JUAN (m_Fog: 0). Background = Camera m_BackGroundColor.
    // EffectComposer RTs often ignore scene.background → clearColor + sky dome.
    this.scene.background = UNITY_BG.clone();
    this.scene.fog = null;
    this.renderer.setClearColor(UNITY_BG, 1);
    this.sky = new THREE.Mesh(
      new THREE.SphereGeometry(400, 16, 12),
      new THREE.MeshBasicMaterial({
        color: UNITY_BG,
        side: THREE.BackSide,
        depthWrite: false,
        depthTest: false,
      }),
    );
    this.sky.name = 'UnityClearSky';
    this.sky.frustumCulled = false;
    this.sky.renderOrder = -1000;
    this.scene.add(this.sky);

    // Ambient from RenderSettings (AmbientMode Skybox/trilight approximated)
    const hemi = new THREE.HemisphereLight(UNITY_AMB_SKY, UNITY_AMB_GROUND, 1.0);
    this.scene.add(hemi);
    // Directional Light GO is inactive in scene — omit hard sun. Tiny fill only for atlas readability.
    const fill = new THREE.AmbientLight(0xffffff, 0.35);
    this.scene.add(fill);

    const groundMat =
      this.assets.floorUnlit?.clone() ??
      new THREE.MeshBasicMaterial({ color: 0xffffff, map: this.assets.floorTexture });
    if (groundMat.map) {
      groundMat.map = groundMat.map.clone();
      groundMat.map.wrapS = groundMat.map.wrapT = THREE.RepeatWrapping;
      groundMat.map.repeat.set(40, 40);
      groundMat.map.needsUpdate = true;
    }
    this.baseGround = new THREE.Mesh(new THREE.CircleGeometry(200, 48), groundMat);
    this.baseGround.rotation.x = -Math.PI / 2;
    this.baseGround.position.y = -0.05;
    this.baseGround.userData.ground = true;
    this.scene.add(this.baseGround);

    this.friends = new FriendSystem(this.assets);
    this.friends.setGroundSampler(this.ground);
    this.tiler = new WorldTiler(this.assets, () => undefined);
    // Compromise: radius 2 vs Unity 3 — see constructor doc.
    this.tiler.radiusInTiles = 2;
    this.tiler.tileSize = 40;
    this.scene.add(this.tiler.group);
    this.scene.add(this.friends.group);

    this.player = new PlayerController(this.assets, this.input, this.audio, () => {
      const f = new THREE.Vector3();
      this.camera.getWorldDirection(f);
      return f;
    });
    this.player.setGroundSampler(this.ground);
    this.unityCam.setGroundSampler(this.ground);
    this.scene.add(this.player.root);

    this.edges = new EdgeDetectionPipeline(
      this.renderer,
      this.scene,
      this.camera,
      UNITY_BG,
    );

    this.tiler.update(this.player.position);
    this.refreshGround();
    // Prefer a low, clear patch near origin (avoid spawning inside Hill_04 at 0,0)
    let spawn = { x: 0, y: this.ground.sample(0, 0) ?? 0, z: 0 };
    let bestScore = Infinity;
    for (let x = -6; x <= 6; x += 1.5) {
      for (let z = -6; z <= 6; z += 1.5) {
        const y = this.ground.sample(x, z);
        if (y == null) continue;
        const score = y + Math.hypot(x, z) * 0.05;
        if (score < bestScore) {
          bestScore = score;
          spawn = { x, y, z };
        }
      }
    }
    this.player.position.set(spawn.x, spawn.y, spawn.z);
    this.unityCam.initBehind(this.player.root);

    for (const marker of this.tiler.collectNewFriendMarkers()) {
      this.friends.spawnMarker(marker.pos, marker.key, marker.rotation);
    }
    // Ensure at least one dancing amigo near spawn for the demo
    this.friends.spawnMarker(new THREE.Vector3(4.5, 0, -3.5), 'demo:spawn-friend');
  }

  async start(): Promise<void> {
    await this.audio.unlock();
    const params = new URLSearchParams(window.location.search);
    const skipFs = params.has('e2e') || (window as unknown as { __E2E__?: boolean }).__E2E__;
    if (!skipFs) await this.requestFullscreen();
    this.running = true;
    this.clock.start();
    this.loop();
  }

  injectTouchMove(x: number, y: number): void {
    this.input.setExternalMove(x, y);
  }

  injectJump(): void {
    this.input.jumpPressed = true;
    this.didJump = true;
  }

  teleport(x: number, y: number, z: number): void {
    const gy = this.ground.sample(x, z) ?? y;
    this.player.position.set(x, gy, z);
    this.tiler.update(this.player.position);
    this.refreshGround();
    // Snap camera so follow lerp doesn't leave the lens inside hills / at old cell
    this.unityCam.snapTo(this.player.root);
  }

  teleportOntoNearestHill(): { x: number; y: number; z: number } | null {
    let best: { x: number; y: number; z: number } | null = null;
    // Prefer true hill crowns (above flat floor ~0) so e2e stands on mountains
    for (let x = -18; x <= 18; x += 1.0) {
      for (let z = -18; z <= 18; z += 1.0) {
        const y = this.ground.sample(x, z);
        if (y == null || y < 0.5) continue;
        if (!best || y > best.y) best = { x, y, z };
      }
    }
    if (!best) {
      for (let x = -18; x <= 18; x += 1.5) {
        for (let z = -18; z <= 18; z += 1.5) {
          const y = this.ground.sample(x, z);
          if (y == null) continue;
          if (!best || y > best.y) best = { x, y, z };
        }
      }
    }
    if (best) this.teleport(best.x, best.y, best.z);
    return best;
  }

  prepareIslandLayoutCheck(templateName = 'Hills_Collection_01'): {
    props: { prefab: string; position: number[] }[];
  } {
    this.tiler.lockIslandYaw = true;
    this.tiler.spawnVerificationIsland(templateName);
    this.refreshGround();
    this.camera.position.set(0, 55, 0.01);
    this.camera.near = 0.5;
    this.camera.far = 200;
    this.camera.fov = 50;
    this.camera.lookAt(0, 0, 0);
    this.camera.updateProjectionMatrix();
    const template = this.assets.templates[templateName]!;
    return {
      props: template.props.map((p) => ({
        prefab: p.prefab,
        position: unityToThreePosition(p.position[0], p.position[1], p.position[2]).toArray(),
      })),
    };
  }

  restoreGameplayCamera(): void {
    this.tiler.lockIslandYaw = false;
    this.camera.near = 0.1;
    this.camera.far = 600;
    this.camera.fov = 56.9;
    this.camera.updateProjectionMatrix();
    this.unityCam.initBehind(this.player.root);
  }

  getSnapshot() {
    const s = this.tiler.stats;
    return {
      ...this.debug,
      tilesSpawned: s.totalSpawned,
      tilesActive: s.activeTiles,
      tilesDestroyed: s.totalDestroyed,
      friends: this.friends.totalCollected,
      player: {
        x: this.player.position.x,
        y: this.player.position.y,
        z: this.player.position.z,
      },
      fps: this.fps,
      jumped: this.didJump || this.player.position.y > 0.05,
      center: { x: s.centerX, z: s.centerZ },
      hasAnimations: this.player.hasAnimations,
      currentAnim: this.player.currentAnim,
      grounded: this.player.isGrounded,
      groundY: this.ground.sample(this.player.position.x, this.player.position.z),
    };
  }

  private refreshGround(): void {
    const meshes = this.tiler.collectGroundMeshes();
    if (this.baseGround) meshes.push(this.baseGround);
    this.ground.setColliders(meshes);
    this.unityCam.setColliders(meshes);
  }

  private loop = (): void => {
    if (!this.running) return;
    this.raf = requestAnimationFrame(this.loop);
    const dt = Math.min(this.clock.getDelta(), 0.05);

    const tilesBefore = this.tiler.stats.totalSpawned;
    this.player.update(dt);
    this.tiler.update(this.player.position);
    this.tiler.updateAnimated(dt);
    if (this.tiler.stats.totalSpawned !== tilesBefore) this.refreshGround();
    this.lastGroundRefresh += dt;
    if (this.lastGroundRefresh > 1.0) {
      this.refreshGround();
      this.lastGroundRefresh = 0;
    }

    for (const marker of this.tiler.collectNewFriendMarkers()) {
      this.friends.spawnMarker(marker.pos, marker.key, marker.rotation);
    }
    this.friends.update(dt, this.player.position, this.player.quaternion);

    this.unityCam.update(dt, this.player.root);
    if (this.sky) this.sky.position.copy(this.camera.position);
    this.renderer.setClearColor(UNITY_BG, 1);
    this.edges.render();

    const cellX = Math.floor(this.player.position.x / this.tiler.tileSize + 0.5);
    const cellZ = Math.floor(this.player.position.z / this.tiler.tileSize + 0.5);
    if (cellX !== this.lastCell.x || cellZ !== this.lastCell.z) {
      this.debug.movedCells++;
      this.lastCell = { x: cellX, z: cellZ };
    }

    this.frames++;
    this.fpsAccum += dt;
    if (this.fpsAccum >= 0.5) {
      this.fps = Math.round(this.frames / this.fpsAccum);
      this.frames = 0;
      this.fpsAccum = 0;
      const s = this.tiler.stats;
      this.perfEl.textContent = `FPS ${this.fps} · islas ${s.activeTiles} · amigos ${this.friends.totalCollected}`;
      this.debug.fps = this.fps;
      this.debug.tilesActive = s.activeTiles;
      this.debug.tilesSpawned = s.totalSpawned;
      this.debug.friends = this.friends.totalCollected;
    }
  };

  private onResize = (): void => {
    const w = window.innerWidth;
    const h = window.innerHeight;
    this.camera.aspect = w / Math.max(1, h);
    this.camera.updateProjectionMatrix();
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.75));
    this.renderer.setSize(w, h, false);
    this.edges?.setSize(w, h, this.renderer.getPixelRatio());
  };

  private async requestFullscreen(): Promise<void> {
    const el = document.documentElement as HTMLElement & {
      webkitRequestFullscreen?: () => Promise<void> | void;
    };
    try {
      if (!document.fullscreenElement) {
        if (el.requestFullscreen) await el.requestFullscreen();
        else el.webkitRequestFullscreen?.();
      }
    } catch {
      /* ignore */
    }
  }
}
