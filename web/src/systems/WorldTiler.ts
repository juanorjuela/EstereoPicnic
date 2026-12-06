import * as THREE from 'three';
import type { AssetLibrary, IslandTemplate } from './AssetLibrary';

type CellKey = string;

/**
 * Port of Assets/Scripts/WorldTiler.cs
 * Infinite island tiling around the player with recycle outside Chebyshev radius.
 * Scene TEST_JUAN: tileSize=40, radiusInTiles=3, Hills_Collection_* prefabs.
 */
export class WorldTiler {
  readonly group = new THREE.Group();
  tileSize = 40;
  radiusInTiles = 3;

  private readonly tiles = new Map<CellKey, THREE.Group>();
  private readonly prefabIndexByCoord = new Map<CellKey, number>();
  private center = new THREE.Vector2(Number.NaN, Number.NaN);
  private readonly floorMat: THREE.MeshStandardMaterial;
  private totalSpawned = 0;
  private totalDestroyed = 0;

  constructor(
    private readonly assets: AssetLibrary,
    private readonly onFriendMarker: (worldPos: THREE.Vector3, islandKey: string) => void,
  ) {
    this.group.name = 'WorldTiler';
    this.floorMat = new THREE.MeshStandardMaterial({
      map: assets.floorTexture,
      color: new THREE.Color('#7dcf6a'),
      roughness: 1,
      metalness: 0,
    });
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

  update(playerPos: THREE.Vector3): void {
    const gx = Math.floor(playerPos.x / this.tileSize + 0.5);
    const gz = Math.floor(playerPos.z / this.tileSize + 0.5);
    if (gx === this.center.x && gz === this.center.y) return;
    this.center.set(gx, gz);
    this.regenerate(gx, gz);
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
    // Random 90° yaw like Unity WorldTiler
    const rotIndex = Math.floor(Math.random() * 4);
    tile.rotation.y = rotIndex * (Math.PI / 2);
    this.group.add(tile);
    this.tiles.set(key, tile);
    this.prefabIndexByCoord.set(key, prefabIndex);
    this.totalSpawned++;
  }

  private buildIsland(template: IslandTemplate, name: string, gx: number, gz: number): THREE.Group {
    const root = new THREE.Group();
    root.name = `${name}@${gx},${gz}`;

    // Unity Plane default is 10x10; floorScale ~5 => ~50 world units (tileSize 40 overlaps slightly).
    const [sx, , sz] = template.floorScale;
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(10 * sx, 10 * sz), this.floorMat);
    floor.rotation.x = -Math.PI / 2;
    floor.receiveShadow = true;
    root.add(floor);

    for (const prop of template.props) {
      const obj = this.assets.cloneProp(prop.prefab);
      if (!obj) continue;
      // Unity left-handed → Three right-handed: keep X/Y, flip Z for positions from YAML.
      obj.position.set(prop.position[0], prop.position[1], -prop.position[2]);
      obj.quaternion.set(prop.rotation[0], prop.rotation[1], prop.rotation[2], prop.rotation[3]);
      // Compensate handedness on rotation roughly by conjugating Y
      obj.scale.set(prop.scale[0], prop.scale[1], prop.scale[2]);
      root.add(obj);

      if (/Pinwheel/i.test(prop.prefab)) {
        obj.userData.spin = 1.2 + Math.random();
      }
    }

    for (const friend of template.friends) {
      const local = new THREE.Vector3(friend.position[0], friend.position[1], -friend.position[2]);
      // Defer world-space registration after tile transform is applied by caller;
      // we store local and convert in Experience after add — here notify with grid hint.
      root.userData.friendLocals = root.userData.friendLocals || [];
      (root.userData.friendLocals as THREE.Vector3[]).push(local);
    }

    // After parent transform, Experience will call collectFriendMarkers
    root.userData.islandKey = `${name}:${gx},${gz}`;
    return root;
  }

  collectNewFriendMarkers(): { pos: THREE.Vector3; key: string }[] {
    const out: { pos: THREE.Vector3; key: string }[] = [];
    for (const tile of this.tiles.values()) {
      if (tile.userData.friendsReported) continue;
      const locals = (tile.userData.friendLocals as THREE.Vector3[] | undefined) || [];
      tile.updateMatrixWorld(true);
      for (const local of locals) {
        const world = local.clone();
        tile.localToWorld(world);
        out.push({ pos: world, key: String(tile.userData.islandKey) });
        this.onFriendMarker(world, String(tile.userData.islandKey));
      }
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
        // shared materials/textures kept
      }
    });
  }
}
