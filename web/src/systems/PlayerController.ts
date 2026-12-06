import * as THREE from 'three';
import type { AssetLibrary } from './AssetLibrary';
import type { InputSystem } from './Input';
import type { AudioManager } from './AudioManager';
import type { GroundSampler } from './GroundSampler';

/**
 * PLAYER_CONTROLLER as in TEST_JUAN.unity:
 * walkSpeed 3, runSpeed 12, jumpHeight 9, gravityMultiplier 3, rotationSmoothSpeed 30.
 * CharacterController height 2, radius 0.2.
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
  /** Scene overrides (not script defaults). */
  private readonly walkSpeed = 3;
  private readonly runSpeed = 12;
  private readonly jumpHeight = 9;
  private readonly gravityMultiplier = 3;
  private readonly rotationSmooth = 30;
  private readonly gravity = -9.81 * 3;
  private groundSampler: GroundSampler | null = null;
  private animReady = false;

  constructor(
    assets: AssetLibrary,
    private readonly input: InputSystem,
    private readonly audio: AudioManager,
    private readonly getCameraForward: () => THREE.Vector3,
  ) {
    this.root.name = 'Player';
    this.model = assets.cloneCharacter('player');

    // Unity player localScale (1,1,1); CharacterController height 2 → normalize mesh to ~2m
    const box = new THREE.Box3().setFromObject(this.model);
    const size = new THREE.Vector3();
    box.getSize(size);
    const targetH = 2.0;
    const s = size.y > 0.01 ? targetH / size.y : 1;
    this.model.scale.setScalar(s);
    this.model.position.set(0, -box.min.y * s, 0);
    this.model.traverse((c) => {
      const m = c as THREE.Mesh;
      if (m.isMesh) m.frustumCulled = false;
    });
    this.root.add(this.model);

    this.mixer = new THREE.AnimationMixer(this.model);
    let bound = 0;
    for (const [name, clip] of Object.entries(assets.animations)) {
      try {
        const action = this.mixer.clipAction(clip);
        action.enabled = true;
        this.actions[name] = action;
        bound++;
      } catch (err) {
        console.warn('[Player] clip bind failed', name, err);
      }
    }
    this.animReady = bound > 0;
    if (this.animReady) this.play('Idle');
  }

  setGroundSampler(sampler: GroundSampler): void {
    this.groundSampler = sampler;
  }

  get hasAnimations(): boolean {
    return this.animReady;
  }

  get currentAnim(): string | null {
    return this.currentAction;
  }

  update(dt: number): void {
    this.input.updateKeyboardMove();
    const move = this.input.move;
    const inputMag = Math.hypot(move.x, move.y);

    if (this.grounded && this.input.consumeJump()) {
      // Unity: sqrt(2 * jumpHeight * |g| * gravityMultiplier) with g already * multiplier in integrate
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
    const dir = new THREE.Vector3()
      .addScaledVector(camF, move.y)
      .addScaledVector(camR, move.x);
    if (dir.lengthSq() > 1e-6) dir.normalize();

    // Unity: sprint only when Shift; on touch, stick magnitude > 0.85 ≈ run
    const sprint = inputMag > 0.85;
    const speed = inputMag < 0.001 ? 0 : sprint ? this.runSpeed : this.walkSpeed;

    this.root.position.x += dir.x * speed * dt;
    this.root.position.z += dir.z * speed * dt;

    const sampleY = this.groundSampler?.sample(this.root.position.x, this.root.position.z);
    const groundY = sampleY ?? 0;

    this.velocityY += this.gravity * dt;
    this.root.position.y += this.velocityY * dt;

    if (this.root.position.y <= groundY) {
      this.root.position.y = groundY;
      this.velocityY = 0;
      this.grounded = true;
    } else {
      this.grounded = false;
    }

    if (dir.lengthSq() > 1e-6) {
      const target = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), dir);
      this.root.quaternion.slerp(target, 1 - Math.exp(-this.rotationSmooth * dt));
    }

    if (this.grounded) {
      if (speed <= 0.01) this.play('Idle');
      else if (sprint) this.play('Run');
      else this.play('Walk');
      this.audio.playFootstep(dt, speed > 0.01);
    }

    this.mixer?.update(dt);
  }

  private play(name: string): void {
    if (this.currentAction === name) return;
    const next = this.actions[name] || this.actions.Idle;
    if (!next) {
      this.currentAction = name;
      return;
    }
    const prev = this.currentAction ? this.actions[this.currentAction] : null;
    next.reset().setEffectiveWeight(1).fadeIn(0.12).play();
    if (name === 'Jump') {
      next.setLoop(THREE.LoopOnce, 1);
      next.clampWhenFinished = true;
    } else {
      next.setLoop(THREE.LoopRepeat, Infinity);
    }
    prev?.fadeOut(0.12);
    this.currentAction = name;
  }
}
