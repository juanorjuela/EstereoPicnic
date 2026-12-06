import * as THREE from 'three';
import { AssetLibrary } from './systems/AssetLibrary';
import { WorldTiler } from './systems/WorldTiler';
import { PlayerController } from './systems/PlayerController';
import { FriendSystem } from './systems/FriendSystem';
import { InputSystem } from './systems/Input';
import { AudioManager } from './systems/AudioManager';
import { GroundSampler } from './systems/GroundSampler';
import { EdgeDetectionPipeline } from './post/EdgeDetection';
import { unityToThreePosition } from './systems/unityMath';

export class Experience {
  private readonly renderer: THREE.WebGLRenderer;
  private readonly scene = new THREE.Scene();
  private readonly camera: THREE.PerspectiveCamera;
  private readonly clock = new THREE.Clock();
  private readonly assets = new AssetLibrary();
  private readonly input = new InputSystem();
  private readonly audio = new AudioManager();
  private readonly ground = new GroundSampler();
  private tiler!: WorldTiler;
  private player!: PlayerController;
  private friends!: FriendSystem;
  private edges!: EdgeDetectionPipeline;
  private running = false;
  private raf = 0;
  private fps = 0;
  private frames = 0;
  private fpsAccum = 0;
  private readonly camOffset = new THREE.Vector3(0, 3.2, 6.5);
  private readonly lookOffset = new THREE.Vector3(0, 1.4, 0);
  private readonly perfEl: HTMLElement;
  private lastGroundRefresh = 0;
  private baseGround: THREE.Mesh | null = null;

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

  constructor(private readonly container: HTMLElement) {
    this.renderer = new THREE.WebGLRenderer({
      antialias: false,
      powerPreference: 'high-performance',
      alpha: false,
    });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.75));
    this.renderer.setSize(window.innerWidth, window.innerHeight, false);
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    // Unlit look: no tone mapping darkening
    this.renderer.toneMapping = THREE.NoToneMapping;
    this.container.appendChild(this.renderer.domElement);

    this.camera = new THREE.PerspectiveCamera(50, window.innerWidth / window.innerHeight, 0.1, 220);
    this.camera.position.copy(this.camOffset);
    this.audio.attach(this.camera);

    this.perfEl = document.querySelector('#perf')!;
    window.addEventListener('resize', this.onResize);
    window.addEventListener('orientationchange', this.onResize);
  }

  async load(onProgress: (msg: string) => void): Promise<void> {
    await this.assets.load(onProgress);
    await this.audio.load();

    this.scene.background = new THREE.Color('#8fd3ea');
    this.scene.fog = new THREE.Fog('#9ad8ec', 80, 160);

    // Minimal ambient only — materials are MeshBasicMaterial (Unity Unlit)
    const amb = new THREE.AmbientLight(0xffffff, 1);
    this.scene.add(amb);

    const groundMat =
      this.assets.floorUnlit?.clone() ??
      new THREE.MeshBasicMaterial({ color: 0x7dcf6a, map: this.assets.floorTexture });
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
    this.tiler.radiusInTiles = 2;
    this.scene.add(this.tiler.group);
    this.scene.add(this.friends.group);

    this.player = new PlayerController(this.assets, this.input, this.audio, () => {
      const f = new THREE.Vector3();
      this.camera.getWorldDirection(f);
      return f;
    });
    this.player.setGroundSampler(this.ground);
    this.scene.add(this.player.root);

    this.edges = new EdgeDetectionPipeline(this.renderer, this.scene, this.camera);
    this.addHorizonRing();

    this.tiler.update(this.player.position);
    this.refreshGround();
    for (const marker of this.tiler.collectNewFriendMarkers()) {
      this.friends.spawnMarker(marker.pos, marker.key, marker.rotation);
    }
    // Demo amigo near a hill on the first island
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
  }

  /** Place player on the highest nearby hill sample for screenshots. */
  teleportOntoNearestHill(): { x: number; y: number; z: number } | null {
    let best: { x: number; y: number; z: number } | null = null;
    for (let x = -18; x <= 18; x += 2) {
      for (let z = -18; z <= 18; z += 2) {
        const y = this.ground.sample(x, z);
        if (y == null) continue;
        if (!best || y > best.y) best = { x, y, z };
      }
    }
    if (best) this.teleport(best.x, best.y, best.z);
    return best;
  }

  /**
   * Rebuild a single island at origin with yaw locked for Unity layout comparison.
   * Returns YAML prop positions converted to Three space for overlay checks.
   */
  prepareIslandLayoutCheck(templateName = 'Hills_Collection_01'): {
    props: { prefab: string; position: number[] }[];
  } {
    this.tiler.lockIslandYaw = true;
    this.tiler.spawnVerificationIsland(templateName);
    this.refreshGround();
    // Top-down orthographic-ish view for layout comparison screenshots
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

  /** Restore third-person camera after layout check. */
  restoreGameplayCamera(): void {
    this.tiler.lockIslandYaw = false;
    this.camera.near = 0.1;
    this.camera.far = 220;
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
      groundY: this.ground.sample(this.player.position.x, this.player.position.z),
    };
  }

  private refreshGround(): void {
    const meshes = this.tiler.collectGroundMeshes();
    if (this.baseGround) meshes.push(this.baseGround);
    this.ground.setColliders(meshes);
  }

  private loop = (): void => {
    if (!this.running) return;
    this.raf = requestAnimationFrame(this.loop);
    const dt = Math.min(this.clock.getDelta(), 0.05);

    const tilesBefore = this.tiler.stats.totalSpawned;
    this.player.update(dt);
    this.tiler.update(this.player.position);
    this.tiler.updateAnimated(dt);
    if (this.tiler.stats.totalSpawned !== tilesBefore) {
      this.refreshGround();
    }
    // Periodic refresh (tile yaw etc.)
    this.lastGroundRefresh += dt;
    if (this.lastGroundRefresh > 1.0) {
      this.refreshGround();
      this.lastGroundRefresh = 0;
    }

    for (const marker of this.tiler.collectNewFriendMarkers()) {
      this.friends.spawnMarker(marker.pos, marker.key, marker.rotation);
    }
    this.friends.update(dt, this.player.position, this.player.quaternion);

    this.updateCamera(dt);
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

  private updateCamera(dt: number): void {
    const forward = new THREE.Vector3(0, 0, 1).applyQuaternion(this.player.quaternion);
    forward.y = 0;
    if (forward.lengthSq() < 1e-6) forward.set(0, 0, 1);
    forward.normalize();

    const desired = this.player.position
      .clone()
      .add(new THREE.Vector3(0, this.camOffset.y, 0))
      .addScaledVector(forward, -this.camOffset.z);

    this.camera.position.lerp(desired, 1 - Math.exp(-4 * dt));
    const lookAt = this.player.position.clone().add(this.lookOffset);
    this.camera.lookAt(lookAt);

    const aspect = window.innerWidth / window.innerHeight;
    this.camera.fov = aspect < 1 ? 58 : 50;
    this.camera.aspect = aspect;
    this.camera.updateProjectionMatrix();
  }

  private addHorizonRing(): void {
    const ring = new THREE.Group();
    const mat = new THREE.MeshBasicMaterial({ color: 0x5fae6a });
    for (let i = 0; i < 16; i++) {
      const ang = (i / 16) * Math.PI * 2;
      const mound = new THREE.Mesh(
        new THREE.ConeGeometry(8 + (i % 3) * 2, 6 + (i % 4), 5),
        mat,
      );
      mound.position.set(Math.cos(ang) * 90, 2, Math.sin(ang) * 90);
      ring.add(mound);
    }
    const sun = new THREE.Mesh(
      new THREE.CircleGeometry(10, 24),
      new THREE.MeshBasicMaterial({ color: 0xffe066 }),
    );
    sun.position.set(-40, 35, -70);
    ring.add(sun);
    this.scene.add(ring);
  }

  private onResize = (): void => {
    const w = window.innerWidth;
    const h = window.innerHeight;
    this.camera.aspect = w / h;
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
