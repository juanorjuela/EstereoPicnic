import * as THREE from 'three';

/**
 * Port of PLAYER_CAMERA_CONTROLLER as configured in TEST_JUAN.unity:
 * distance 5, heightOffset 1, pitchAngle 4, followSmoothTime 3,
 * rotationSmoothTime 3, useMouseOrbit 0, FOV 56.9.
 */
export class UnityCameraFollower {
  distance = 5;
  heightOffset = 1;
  pitchAngle = 4;
  followSmooth = 3;
  rotationSmooth = 3;
  fov = 56.9;
  near = 0.1;
  far = 600;

  private yaw = 0;
  private pitch: number;
  private currentDistance: number;

  constructor(private readonly camera: THREE.PerspectiveCamera) {
    this.pitch = this.pitchAngle;
    this.currentDistance = this.distance;
    this.camera.fov = this.fov;
    this.camera.near = this.near;
    this.camera.far = this.far;
    this.camera.updateProjectionMatrix();
  }

  /** Call once when player exists to seed yaw behind them. */
  initBehind(target: THREE.Object3D): void {
    const flat = new THREE.Vector3(0, 0, 1).applyQuaternion(target.quaternion);
    flat.y = 0;
    if (flat.lengthSq() > 1e-6) {
      this.yaw = Math.atan2(flat.x, flat.z) * (180 / Math.PI);
    }
    this.pitch = this.pitchAngle;
  }

  update(dt: number, target: THREE.Object3D): void {
    // Without mouse orbit, yaw gently tracks target facing (festival follow).
    const flat = new THREE.Vector3(0, 0, 1).applyQuaternion(target.quaternion);
    flat.y = 0;
    if (flat.lengthSq() > 1e-6) {
      const targetYaw = Math.atan2(flat.x, flat.z) * (180 / Math.PI);
      // Smooth yaw toward target facing
      let dy = targetYaw - this.yaw;
      while (dy > 180) dy -= 360;
      while (dy < -180) dy += 360;
      this.yaw += dy * (1 - Math.exp(-this.rotationSmooth * dt));
    }

    const pitchRad = (this.pitch * Math.PI) / 180;
    const yawRad = (this.yaw * Math.PI) / 180;
    // Unity: Quaternion.Euler(pitch, yaw, 0) * Vector3.forward
    const cameraDir = new THREE.Vector3(
      Math.sin(yawRad) * Math.cos(pitchRad),
      Math.sin(pitchRad),
      Math.cos(yawRad) * Math.cos(pitchRad),
    ).normalize();

    const targetPos = target.position.clone().add(new THREE.Vector3(0, this.heightOffset, 0));
    this.currentDistance = THREE.MathUtils.lerp(
      this.currentDistance,
      this.distance,
      1 - Math.exp(-this.followSmooth * dt),
    );
    const desired = targetPos.clone().addScaledVector(cameraDir, -this.currentDistance);

    this.camera.position.lerp(desired, 1 - Math.exp(-this.followSmooth * dt));
    const look = targetPos.clone().sub(this.camera.position);
    if (look.lengthSq() > 1e-4) {
      const targetRot = new THREE.Quaternion().setFromRotationMatrix(
        new THREE.Matrix4().lookAt(this.camera.position, targetPos, new THREE.Vector3(0, 1, 0)),
      );
      this.camera.quaternion.slerp(targetRot, 1 - Math.exp(-this.rotationSmooth * dt));
    }

    const aspect = window.innerWidth / Math.max(1, window.innerHeight);
    this.camera.aspect = aspect;
    // Keep Unity FOV; slight portrait bump only if extremely tall
    this.camera.fov = aspect < 0.6 ? this.fov + 2 : this.fov;
    this.camera.updateProjectionMatrix();
  }
}
