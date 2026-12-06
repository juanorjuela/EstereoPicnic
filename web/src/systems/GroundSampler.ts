import * as THREE from 'three';

/**
 * Raycast down onto island floors + hill meshes so the player walks on
 * mountain surfaces (priority A).
 */
export class GroundSampler {
  private readonly raycaster = new THREE.Raycaster();
  private readonly down = new THREE.Vector3(0, -1, 0);
  private readonly origin = new THREE.Vector3();
  private colliders: THREE.Object3D[] = [];

  setColliders(objects: THREE.Object3D[]): void {
    this.colliders = objects;
  }

  /** Sample highest ground Y at (x,z). Returns null if nothing hit. */
  sample(x: number, z: number, topY = 80): number | null {
    this.origin.set(x, topY, z);
    this.raycaster.set(this.origin, this.down);
    this.raycaster.far = topY + 20;
    const hits = this.raycaster.intersectObjects(this.colliders, true);
    if (!hits.length) return null;
    // Prefer first hit (closest from above)
    return hits[0]!.point.y;
  }
}
