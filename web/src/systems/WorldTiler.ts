import * as THREE from 'three';
import type { AssetLibrary, IslandTemplate } from './AssetLibrary';
import { applyUnityTransform, unityToThreePosition } from './unityMath';

type CellKey = string;

/**
 * Port of Assets/Scripts/WorldTiler.cs
 * Infinite island tiling; prop transforms match Unity YAML via unityMath.
 */
export class WorldTiler {
  readonly group = new THREE.Group();
  tileSize = 40;
  radiusInTiles = 3;
  /** When true, skip random yaw so island layout matches Unity for verification. */
  lockIslandYaw = false;

  private readonly tiles = new Map<CellKey, THREE.Group>();
  private readonly prefabIndexByCoord = new Map<CellKey, number>();
  private center = new THREE.Vector2(Number.NaN, Number.NaN);
  private readonly floorMat: THREE.MeshBasicMaterial;
  private totalSpawned = 0;
  private totalDestroyed = 0;

  constructor(
    private readonly assets: AssetLibrary,
    _onFriendMarker: (worldPos: THREE.Vector3, islandKey: string) => void,
  ) {
    this.group.name = 'WorldTiler';
    this.floorMat =
      assets.floorUnlit?.clone() ??
      new THREE.MeshBasicMaterial({ color: 0x7dcf6a });
  }

  get stats() {
    return {
      activeTiles: this.tiles.size,
      totalSpawned: this.totalSpawned,
      totalDestroyed: this.totalDestroyed,
      centerX: this.center.x,
      centerZ: this.center.y,
    };
  }

  /** Collect meshes used for ground raycasts (floors + hills). */
  collectGroundMeshes(): THREE.Object3D[] {
    const out: THREE.Object3D[] = [];
    this.group.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (!mesh.isMesh) return;
      if (mesh.userData.ground || mesh.name === 'IslandFloor' || mesh.userData.isFloor) {
        out.push(mesh);
      }
    });
    return out;
  }

  update(playerPos: THREE.Vector3): void {
    const gx = Math.floor(playerPos.x / this.tileSize + 0.5);
    const gz = Math.floor(playerPos.z / this.tileSize + 0.5);
    if (gx === this.center.x && gz === this.center.y) return;
    this.center.set(gx, gz);
    this.regenerate(gx, gz);
  }

  clearAllTiles(): void {
    for (const tile of this.tiles.values()) {
      this.group.remove(tile);
      this.disposeObject(tile);
    }
    this.tiles.clear();
    this.prefabIndexByCoord.clear();
    this.center.set(Number.NaN, Number.NaN);
  }

  /** Force a specific template at origin with yaw=0 for layout comparison. */
  spawnVerificationIsland(templateName: string): THREE.Group {
    const template = this.assets.templates[templateName];
    if (!template) throw new Error(`Unknown island ${templateName}`);
    this.clearAllTiles();
    const tile = this.buildIsland(template, templateName, 0, 0);
    tile.position.set(0, 0, 0);
    tile.rotation.set(0, 0, 0);
    this.group.add(tile);
    this.tiles.set('0,0', tile);
    this.prefabIndexByCoord.set('0,0', this.assets.islandNames.indexOf(templateName));
    this.totalSpawned++;
    this.center.set(0, 0);
    return tile;
  }

  private regenerate(cx: number, cz: number): void {
    for (const [key, tile] of [...this.tiles.entries()]) {
      const [x, z] = key.split(',').map(Number);
      const chebyshev = Math.max(Math.abs(x - cx), Math.abs(z - cz));
      if (chebyshev > this.radiusInTiles) {
        this.group.remove(tile);
        this.disposeObject(tile);
        this.tiles.delete(key);
        this.prefabIndexByCoord.delete(key);
        this.totalDestroyed++;
      }
    }

    for (let x = cx - this.radiusInTiles; x <= cx + this.radiusInTiles; x++) {
      for (let z = cz - this.radiusInTiles; z <= cz + this.radiusInTiles; z++) {
        const key = `${x},${z}`;
        if (this.tiles.has(key)) continue;
        this.spawnTile(x, z, key);
      }
    }
  }

  private spawnTile(gx: number, gz: number, key: CellKey): void {
    const names = this.assets.islandNames;
    if (!names.length) return;
    const prefabIndex = this.choosePrefabIndex(gx, gz, names.length);
    const templateName = names[prefabIndex]!;
    const template = this.assets.templates[templateName]!;
    const tile = this.buildIsland(template, templateName, gx, gz);
    tile.position.set(gx * this.tileSize, 0, gz * this.tileSize);
    if (!this.lockIslandYaw) {
      const rotIndex = Math.floor(Math.random() * 4);
      tile.rotation.y = rotIndex * (Math.PI / 2);
    }
    this.group.add(tile);
    this.tiles.set(key, tile);
    this.prefabIndexByCoord.set(key, prefabIndex);
    this.totalSpawned++;
  }

  private buildIsland(template: IslandTemplate, name: string, gx: number, gz: number): THREE.Group {
    const root = new THREE.Group();
    root.name = `${name}@${gx},${gz}`;

    const [sx, , sz] = template.floorScale;
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(10 * sx, 10 * sz), this.floorMat);
    floor.name = 'IslandFloor';
    floor.userData.isFloor = true;
    floor.userData.ground = true;
    floor.rotation.x = -Math.PI / 2;
    root.add(floor);

    for (const prop of template.props) {
      const obj = this.assets.cloneProp(prop.prefab);
      if (!obj) continue;
      applyUnityTransform(obj, prop.position, prop.rotation, prop.scale);
      if (obj.userData.isHill) {
        obj.traverse((c) => {
          const m = c as THREE.Mesh;
          if (m.isMesh) m.userData.ground = true;
        });
      }
      root.add(obj);
      if (/Pinwheel/i.test(prop.prefab)) {
        obj.userData.spin = 1.2 + Math.random();
      }
    }

    for (const friend of template.friends) {
      const local = unityToThreePosition(
        friend.position[0],
        friend.position[1],
        friend.position[2],
      );
      root.userData.friendLocals = root.userData.friendLocals || [];
      (root.userData.friendLocals as THREE.Vector3[]).push(local);
      root.userData.friendRots = root.userData.friendRots || [];
      (root.userData.friendRots as [number, number, number, number][]).push(friend.rotation);
    }

    root.userData.islandKey = `${name}:${gx},${gz}`;
    return root;
  }

  collectNewFriendMarkers(): {
    pos: THREE.Vector3;
    key: string;
    rotation: [number, number, number, number];
  }[] {
    const out: {
      pos: THREE.Vector3;
      key: string;
      rotation: [number, number, number, number];
    }[] = [];
    for (const tile of this.tiles.values()) {
      if (tile.userData.friendsReported) continue;
      const locals = (tile.userData.friendLocals as THREE.Vector3[] | undefined) || [];
      const rots =
        (tile.userData.friendRots as [number, number, number, number][] | undefined) || [];
      tile.updateMatrixWorld(true);
      locals.forEach((local, i) => {
        const world = local.clone();
        tile.localToWorld(world);
        out.push({
          pos: world,
          key: String(tile.userData.islandKey),
          rotation: rots[i] ?? [0, 0, 0, 1],
        });
      });
      tile.userData.friendsReported = true;
    }
    return out;
  }

  private choosePrefabIndex(gx: number, gz: number, count: number): number {
    if (count <= 1) return 0;
    const neighbors = [
      this.prefabIndexByCoord.get(`${gx},${gz + 1}`) ?? -1,
      this.prefabIndexByCoord.get(`${gx},${gz - 1}`) ?? -1,
      this.prefabIndexByCoord.get(`${gx - 1},${gz}`) ?? -1,
      this.prefabIndexByCoord.get(`${gx + 1},${gz}`) ?? -1,
    ];
    for (let attempt = 0; attempt < 10; attempt++) {
      const candidate = Math.floor(Math.random() * count);
      if (!neighbors.includes(candidate)) return candidate;
    }
    return Math.floor(Math.random() * count);
  }

  updateAnimated(dt: number): void {
    this.group.traverse((obj) => {
      if (obj.userData.spin) {
        obj.rotation.y += obj.userData.spin * dt;
      }
    });
  }

  private disposeObject(obj: THREE.Object3D): void {
    obj.traverse((child) => {
      const mesh = child as THREE.Mesh;
      if (mesh.isMesh) {
        mesh.geometry?.dispose();
      }
    });
  }
}
