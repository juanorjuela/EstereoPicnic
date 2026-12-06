import * as THREE from 'three';
import type { AssetLibrary } from './AssetLibrary';
import type { InputSystem } from './Input';
import type { AudioManager } from './AudioManager';

/**
 * Third-person walk/jump approximating PLAYER_CONTROLLER.cs
 * walkSpeed 3, run when stick fully pressed, jumpHeight 1.5.
 */
export class PlayerController {
  readonly root = new THREE.Group();
  readonly position = this.root.position;
  readonly quaternion = this.root.quaternion;

  private readonly model: THREE.Object3D;
  private mixer: THREE.AnimationMixer | null = null;
  private actions: Record<string, THREE.AnimationAction> = {};
  private currentAction: string | null = null;
  private velocityY = 0;
  private grounded = true;
  private readonly walkSpeed = 5.5;
  private readonly runSpeed = 9.5;
  private readonly jumpHeight = 1.5;
  private readonly gravity = -9.81 * 2;
  private readonly radius = 0.35;
  private readonly height = 1.7;

  constructor(
    assets: AssetLibrary,
    private readonly input: InputSystem,
    private readonly audio: AudioManager,
    private readonly getCameraForward: () => THREE.Vector3,
  ) {
    this.root.name = 'Player';
    this.model = assets.playerModel!.clone(true);
    // Assimp/Mixamo FBX often imports tiny or odd-oriented; normalize height ~1.7m
    const box = new THREE.Box3().setFromObject(this.model);
    const size = new THREE.Vector3();
    box.getSize(size);
    const targetH = 1.7;
    const s = size.y > 0.01 ? targetH / size.y : 1;
    this.model.scale.setScalar(s);
    this.model.position.set(0, -box.min.y * s, 0);
    this.model.traverse((c) => {
      const m = c as THREE.Mesh;
      if (!m.isMesh) return;
      m.frustumCulled = false;
      const mats = Array.isArray(m.material) ? m.material : [m.material];
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        if (!std.map) {
          std.color = new THREE.Color('#f0c8a0');
        }
        std.emissive = new THREE.Color('#221100');
        std.emissiveIntensity = 0.08;
        std.needsUpdate = true;
      }
    });
    this.root.add(this.model);

    this.mixer = new THREE.AnimationMixer(this.model);
    for (const [name, clip] of Object.entries(assets.animations)) {
      try {
        // Retarget only if track bones exist on this model; otherwise skip quietly.
        const action = this.mixer.clipAction(clip);
        this.actions[name] = action;
      } catch {
        // Skeleton mismatch between character and Mixamo clip — skip
      }
    }
    if (Object.keys(this.actions).length) this.play('Idle');
  }

  update(dt: number): void {
    this.input.updateKeyboardMove();
    const move = this.input.move;
    const inputMag = Math.hypot(move.x, move.y);

    if (this.grounded && this.input.consumeJump()) {
      this.velocityY = Math.sqrt(2 * this.jumpHeight * Math.abs(this.gravity));
      this.grounded = false;
      this.audio.playJump();
      this.play('Jump');
    }

    const camF = this.getCameraForward();
    camF.y = 0;
    if (camF.lengthSq() < 1e-6) camF.set(0, 0, -1);
    camF.normalize();
    const camR = new THREE.Vector3().crossVectors(camF, new THREE.Vector3(0, 1, 0)).normalize();
    // Camera-relative: stick y = forward
    const dir = new THREE.Vector3()
      .addScaledVector(camF, move.y)
      .addScaledVector(camR, move.x);
    if (dir.lengthSq() > 1e-6) dir.normalize();

    const sprint = inputMag > 0.85;
    const speed = inputMag < 0.001 ? 0 : sprint ? this.runSpeed : this.walkSpeed;

    this.root.position.x += dir.x * speed * dt;
    this.root.position.z += dir.z * speed * dt;

    this.velocityY += this.gravity * dt;
    this.root.position.y += this.velocityY * dt;
    if (this.root.position.y <= 0) {
      this.root.position.y = 0;
      this.velocityY = 0;
      this.grounded = true;
    }

    if (dir.lengthSq() > 1e-6) {
      const target = new THREE.Quaternion().setFromUnitVectors(
        new THREE.Vector3(0, 0, 1),
        dir,
      );
      this.root.quaternion.slerp(target, 1 - Math.exp(-10 * dt));
    }

    if (this.grounded) {
      if (speed <= 0.01) this.play('Idle');
      else if (sprint) this.play('Run');
      else this.play('Walk');
      this.audio.playFootstep(dt, speed > 0.01);
    }

    this.mixer?.update(dt);
  }

  get collider(): { center: THREE.Vector3; radius: number; height: number } {
    return {
      center: this.root.position.clone().add(new THREE.Vector3(0, this.height * 0.5, 0)),
      radius: this.radius,
      height: this.height,
    };
  }

  private play(name: string): void {
    if (this.currentAction === name) return;
    const next = this.actions[name] || this.actions.Idle;
    if (!next) {
      // Soft procedural bob when clips cannot bind (assimp/Mixamo mismatch).
      if (name === 'Walk' || name === 'Run') this.model.position.y = Math.sin(performance.now() * 0.02) * 0.04;
      else this.model.position.y = 0;
      this.currentAction = name;
      return;
    }
    const prev = this.currentAction ? this.actions[this.currentAction] : null;
    next.reset().fadeIn(0.15).play();
    if (name === 'Jump') next.setLoop(THREE.LoopOnce, 1);
    else next.setLoop(THREE.LoopRepeat, Infinity);
    prev?.fadeOut(0.15);
    this.currentAction = name;
  }
}
