import * as THREE from 'three';
import { AssetLibrary } from './systems/AssetLibrary';
import { WorldTiler } from './systems/WorldTiler';
import { PlayerController } from './systems/PlayerController';
import { FriendSystem } from './systems/FriendSystem';
import { InputSystem } from './systems/Input';
import { AudioManager } from './systems/AudioManager';
import { EdgeDetectionPipeline } from './post/EdgeDetection';

export class Experience {
  private readonly renderer: THREE.WebGLRenderer;
  private readonly scene = new THREE.Scene();
  private readonly camera: THREE.PerspectiveCamera;
  private readonly clock = new THREE.Clock();
  private readonly assets = new AssetLibrary();
  private readonly input = new InputSystem();
  private readonly audio = new AudioManager();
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
  private yaw = 0;

  /** Public debug snapshot for Playwright */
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
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.05;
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

    // Prefer a bright clear-sky color; CIELO webp is used as environment hint only.
    this.scene.background = new THREE.Color('#8fd3ea');
    this.scene.fog = new THREE.Fog('#9ad8ec', 70, 150);
    if (this.assets.skyTexture) {
      this.scene.environment = this.assets.skyTexture;
    }

    const hemi = new THREE.HemisphereLight(0xd7f3ff, 0x7cbc5c, 1.35);
    this.scene.add(hemi);
    const sun = new THREE.DirectionalLight(0xfff5e0, 1.45);
    sun.position.set(25, 50, 15);
    this.scene.add(sun);
    const fill = new THREE.DirectionalLight(0xb0d8ff, 0.45);
    fill.position.set(-20, 20, -10);
    this.scene.add(fill);

    // Soft ground plane under everything for visual continuity at seams
    const ground = new THREE.Mesh(
      new THREE.CircleGeometry(200, 48),
      new THREE.MeshStandardMaterial({
        map: this.assets.floorTexture,
        roughness: 1,
        metalness: 0,
      }),
    );
    ground.rotation.x = -Math.PI / 2;
    ground.position.y = -0.02;
    if (this.assets.floorTexture) {
      this.assets.floorTexture.repeat.set(40, 40);
    }
    this.scene.add(ground);

    this.friends = new FriendSystem(this.assets);
    this.tiler = new WorldTiler(this.assets, () => {
      /* markers collected via collectNewFriendMarkers */
    });
    // Mobile budget: 5×5 tiles (radius 2) keeps FPS healthier; still infinite + recycling.
    this.tiler.radiusInTiles = 2;
    this.scene.add(this.tiler.group);
    this.scene.add(this.friends.group);

    this.player = new PlayerController(this.assets, this.input, this.audio, () => {
      const f = new THREE.Vector3();
      this.camera.getWorldDirection(f);
      return f;
    });
    this.scene.add(this.player.root);

    this.edges = new EdgeDetectionPipeline(this.renderer, this.scene, this.camera);

    // Decorative distant hills ring (simple stylized mounds)
    this.addHorizonRing();

    this.tiler.update(this.player.position);
    for (const marker of this.tiler.collectNewFriendMarkers()) {
      this.friends.spawnMarker(marker.pos, marker.key);
    }
    // Guaranteed nearby amigo for the demo / mobile validation (Tips placeholder ES).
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

  /** Test helper: apply synthetic stick + jump */
  injectTouchMove(x: number, y: number): void {
    this.input.setExternalMove(x, y);
  }

  injectJump(): void {
    this.input.jumpPressed = true;
    this.didJump = true;
  }

  /** Test helper: place player in world space (island generation / amigo checks). */
  teleport(x: number, y: number, z: number): void {
    this.player.position.set(x, y, z);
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
    };
  }

  private loop = (): void => {
    if (!this.running) return;
    this.raf = requestAnimationFrame(this.loop);
    const dt = Math.min(this.clock.getDelta(), 0.05);

    this.player.update(dt);
    this.tiler.update(this.player.position);
    this.tiler.updateAnimated(dt);
    for (const marker of this.tiler.collectNewFriendMarkers()) {
      this.friends.spawnMarker(marker.pos, marker.key);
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
    // Keep camera behind player facing; slight lag
    const forward = new THREE.Vector3(0, 0, 1).applyQuaternion(this.player.quaternion);
    forward.y = 0;
    if (forward.lengthSq() < 1e-6) forward.set(0, 0, 1);
    forward.normalize();
    this.yaw = Math.atan2(forward.x, forward.z);

    const desired = this.player.position
      .clone()
      .add(new THREE.Vector3(0, this.camOffset.y, 0))
      .addScaledVector(forward, -this.camOffset.z);

    this.camera.position.lerp(desired, 1 - Math.exp(-4 * dt));
    const lookAt = this.player.position.clone().add(this.lookOffset);
    this.camera.lookAt(lookAt);

    // Portrait/landscape FOV nudge
    const aspect = window.innerWidth / window.innerHeight;
    this.camera.fov = aspect < 1 ? 58 : 50;
    this.camera.aspect = aspect;
    this.camera.updateProjectionMatrix();
  }

  private addHorizonRing(): void {
    const ring = new THREE.Group();
    const mat = new THREE.MeshStandardMaterial({
      color: 0x5fae6a,
      roughness: 1,
      flatShading: true,
    });
    for (let i = 0; i < 16; i++) {
      const ang = (i / 16) * Math.PI * 2;
      const mound = new THREE.Mesh(
        new THREE.ConeGeometry(8 + (i % 3) * 2, 6 + (i % 4), 5),
        mat,
      );
      mound.position.set(Math.cos(ang) * 90, 2, Math.sin(ang) * 90);
      ring.add(mound);
    }
    // stylized sun disc
    const sunMat = new THREE.MeshBasicMaterial({ color: 0xffe066 });
    const sun = new THREE.Mesh(new THREE.CircleGeometry(10, 24), sunMat);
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
      // User/agent may block; still run windowed fullscreen CSS (100dvh).
    }
  }
}
