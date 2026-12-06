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
    this.raycaster.far = topY + 40;
    // Prefer facing-up triangles so we land on hill crowns, not undersides.
    this.raycaster.layers.set(0);
    const hits = this.raycaster.intersectObjects(this.colliders, true);
    if (!hits.length) return null;
    let best = -Infinity;
    for (const h of hits) {
      // Skip near-vertical faces (walls); keep slopes & tops
      if (h.face) {
        const n = h.face.normal.clone();
        n.transformDirection(h.object.matrixWorld);
        if (n.y < 0.15) continue;
      }
      if (h.point.y > best) best = h.point.y;
    }
    if (!Number.isFinite(best) || best === -Infinity) {
      return hits[0]!.point.y;
    }
    return best;
  }
}
