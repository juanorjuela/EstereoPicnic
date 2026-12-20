import * as THREE from 'three';
import type { GroundSampler } from './GroundSampler';

/**
 * Port of PLAYER_CAMERA_CONTROLLER as configured in TEST_JUAN.unity:
 * distance 5, heightOffset 1, pitchAngle 4, followSmoothTime 3,
 * rotationSmoothTime 3, useMouseOrbit 0, FOV 56.9.
 *
 * Unity math (LateUpdate):
 *   orbitRotation = Quaternion.Euler(pitch, yaw, 0)
 *   cameraDir = orbitRotation * Vector3.forward   // +pitch tilts forward DOWN
 *   desiredPos = targetPos - cameraDir * distance  // camera ends ABOVE look point
 * With useMouseOrbit=0, yaw is seeded once from target.forward and never updated.
 */
export class UnityCameraFollower {
  distance = 5;
  heightOffset = 1;
  pitchAngle = 4;
  followSmooth = 3;
  rotationSmooth = 3;
  /** TEST_JUAN: useMouseOrbit = 0 */
  useMouseOrbit = false;
  collisionRadius = 0.35;
  fov = 56.9;
  near = 0.1;
  far = 600;
  private ground: GroundSampler | null = null;

  private yaw = 0;
  private pitch: number;
  private currentDistance: number;
  private colliders: THREE.Object3D[] = [];
  private readonly raycaster = new THREE.Raycaster();
  private readonly _camDir = new THREE.Vector3();
  private readonly _targetPos = new THREE.Vector3();
  private readonly _desired = new THREE.Vector3();
  private readonly _look = new THREE.Vector3();
  private readonly _up = new THREE.Vector3(0, 1, 0);
  private readonly _quat = new THREE.Quaternion();
  private readonly _mat = new THREE.Matrix4();

  constructor(private readonly camera: THREE.PerspectiveCamera) {
    this.pitch = this.pitchAngle;
    this.currentDistance = this.distance;
    this.camera.fov = this.fov;
    this.camera.near = this.near;
    this.camera.far = this.far;
    this.camera.updateProjectionMatrix();
  }

  setColliders(objects: THREE.Object3D[]): void {
    this.colliders = objects;
  }

  setGroundSampler(sampler: GroundSampler): void {
    this.ground = sampler;
  }

  /** Seed yaw behind the target once (Awake). */
  initBehind(target: THREE.Object3D): void {
    const flat = new THREE.Vector3(0, 0, 1).applyQuaternion(target.quaternion);
    flat.y = 0;
    if (flat.lengthSq() > 1e-6) {
      this.yaw = Math.atan2(flat.x, flat.z) * (180 / Math.PI);
    }
    this.pitch = this.pitchAngle;
    this.currentDistance = this.distance;
    this.snapTo(target);
  }

  /** Instantly place camera (teleport / start) — no lerp lag into hills. */
  snapTo(target: THREE.Object3D): void {
    this.computeDesired(target, this.distance);
    let dist = this.distance;
    const toCam = this._desired.clone().sub(this._targetPos);
    const desiredDist = toCam.length();
    if (desiredDist > 1e-4 && this.colliders.length) {
      dist = this.sphereCastDistance(this._targetPos, toCam.normalize(), desiredDist);
    }
    this.currentDistance = dist;
    this.computeDesired(target, dist);
    this.keepAboveTerrain(this._desired);
    this.camera.position.copy(this._desired);
    this.camera.lookAt(this._targetPos);
  }

  /** Don't let the lens sit under hill surfaces (SphereCast miss on steep crowns). */
  private keepAboveTerrain(pos: THREE.Vector3): void {
    const gy = this.ground?.sample(pos.x, pos.z);
    if (gy == null) return;
    const minY = gy + this.collisionRadius + 0.15;
    if (pos.y < minY) pos.y = minY;
  }

  update(dt: number, target: THREE.Object3D): void {
    // TEST_JUAN: useMouseOrbit=0 → yaw stays fixed after Awake seed.
    if (this.useMouseOrbit) {
      const flat = new THREE.Vector3(0, 0, 1).applyQuaternion(target.quaternion);
      flat.y = 0;
      if (flat.lengthSq() > 1e-6) {
        const targetYaw = Math.atan2(flat.x, flat.z) * (180 / Math.PI);
        let dy = targetYaw - this.yaw;
        while (dy > 180) dy -= 360;
        while (dy < -180) dy += 360;
        this.yaw += dy * Math.min(1, this.rotationSmooth * dt);
      }
    }

    this.computeDesired(target, this.distance);

    // Collision pull-in — approximate Unity SphereCast with a small ray fan
    const toCam = this._desired.clone().sub(this._targetPos);
    const desiredDist = toCam.length();
    if (desiredDist > 1e-4 && this.colliders.length) {
      const dir = toCam.clone().normalize();
      const blocked = this.sphereCastDistance(this._targetPos, dir, desiredDist);
      if (blocked < desiredDist - 0.01) {
        this.currentDistance = blocked;
      } else {
        // Unity: Lerp(_currentDistance, distance, followSmoothTime * dt)
        this.currentDistance = THREE.MathUtils.lerp(
          this.currentDistance,
          this.distance,
          Math.min(1, this.followSmooth * dt),
        );
      }
    } else {
      this.currentDistance = THREE.MathUtils.lerp(
        this.currentDistance,
        this.distance,
        Math.min(1, this.followSmooth * dt),
      );
    }
    // Unity clamps to 0.5; on dense tiled hills that parks the lens in the
    // character's feet. Mobile compromise: floor at 3m (listed in README).
    this.currentDistance = THREE.MathUtils.clamp(this.currentDistance, 3.0, this.distance);

    this.computeDesired(target, this.currentDistance);
    this.keepAboveTerrain(this._desired);
    // Unity: Vector3.Lerp(position, finalPos, followSmoothTime * dt)
    this.camera.position.lerp(this._desired, Math.min(1, this.followSmooth * dt));
    this.keepAboveTerrain(this.camera.position);

    this._look.copy(this._targetPos).sub(this.camera.position);
    if (this._look.lengthSq() > 1e-4) {
      this._mat.lookAt(this.camera.position, this._targetPos, this._up);
      this._quat.setFromRotationMatrix(this._mat);
      this.camera.quaternion.slerp(this._quat, Math.min(1, this.rotationSmooth * dt));
    }

    const aspect = window.innerWidth / Math.max(1, window.innerHeight);
    this.camera.aspect = aspect;
    this.camera.fov = this.fov;
    this.camera.updateProjectionMatrix();
  }

  /**
   * Unity: cameraDir = Euler(pitch,yaw,0)*forward with +pitch → dir.y negative
   * (forward tilts down), so target - dir*dist places the camera ABOVE.
   * Three.js Y-up right-handed uses the same trig with a negative Y component.
   */
  private computeDesired(target: THREE.Object3D, dist: number): void {
    this._targetPos.copy(target.position).add(new THREE.Vector3(0, this.heightOffset, 0));
    const pitchRad = (this.pitch * Math.PI) / 180;
    const yawRad = (this.yaw * Math.PI) / 180;
    this._camDir.set(
      Math.sin(yawRad) * Math.cos(pitchRad),
      -Math.sin(pitchRad),
      Math.cos(yawRad) * Math.cos(pitchRad),
    ).normalize();
    this._desired.copy(this._targetPos).addScaledVector(this._camDir, -dist);
  }

  /** Ray fan ≈ SphereCast(radius) against ground/prop colliders. */
  private sphereCastDistance(origin: THREE.Vector3, dir: THREE.Vector3, maxDist: number): number {
    const up = new THREE.Vector3(0, 1, 0);
    const right = new THREE.Vector3().crossVectors(dir, up);
    if (right.lengthSq() < 1e-6) right.set(1, 0, 0);
    right.normalize();
    const actualUp = new THREE.Vector3().crossVectors(right, dir).normalize();
    const r = this.collisionRadius;
    const offsets = [
      new THREE.Vector3(0, 0, 0),
      right.clone().multiplyScalar(r),
      right.clone().multiplyScalar(-r),
      actualUp.clone().multiplyScalar(r),
      actualUp.clone().multiplyScalar(-r),
    ];
    let best = maxDist;
    for (const off of offsets) {
      const o = origin.clone().add(off);
      this.raycaster.set(o, dir);
      this.raycaster.far = maxDist;
      const hits = this.raycaster.intersectObjects(this.colliders, true);
      for (const h of hits) {
        best = Math.min(best, Math.max(h.distance - r * 0.25, 3.0));
      }
    }
    return best;
  }
}
