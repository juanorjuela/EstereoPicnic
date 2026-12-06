import * as THREE from 'three';
import type { AssetLibrary } from './AssetLibrary';

const TIPS = [
  'Tip 1: Cuidá el agua, cada gota cuenta.',
  'Tip 2: Separá residuos y reciclá siempre que puedas.',
  'Tip 3: Caminá o usá transporte compartido cuando sea posible.',
];

type Friend = {
  root: THREE.Group;
  state: 'idle' | 'following';
  collected: boolean;
  noise: THREE.Vector3;
  mixer: THREE.AnimationMixer | null;
  idle: THREE.AnimationAction | null;
  walk: THREE.AnimationAction | null;
};

/**
 * Amigos mechanic from FriendManager / FriendNPC:
 * approach → tip bubble + join formation + counter.
 */
export class FriendSystem {
  readonly group = new THREE.Group();
  totalCollected = 0;
  private readonly friends: Friend[] = [];
  private readonly activeFollowers: Friend[] = [];
  private readonly maxVisible = 30;
  private readonly collectRadius = 2.2;
  private tipEl: HTMLElement;
  private countEl: HTMLElement;
  private tipTimer = 0;
  private readonly claimedKeys = new Set<string>();

  constructor(private readonly assets: AssetLibrary) {
    this.group.name = 'Friends';
    this.tipEl = document.querySelector('#tip-bubble')!;
    this.countEl = document.querySelector('#friend-count')!;
  }

  spawnMarker(worldPos: THREE.Vector3, key: string): void {
    const spawnKey = `${key}:${worldPos.x.toFixed(1)},${worldPos.z.toFixed(1)}`;
    if (this.claimedKeys.has(spawnKey)) return;
    this.claimedKeys.add(spawnKey);

    const root = new THREE.Group();
    root.position.copy(worldPos);
    root.position.y = 0;
    const model = this.assets.friendModel!.clone(true);
    const box = new THREE.Box3().setFromObject(model);
    const size = new THREE.Vector3();
    box.getSize(size);
    const s = size.y > 0.01 ? 1.6 / size.y : 1;
    model.scale.setScalar(s);
    model.position.set(0, -box.min.y * s, 0);
    model.traverse((c) => {
      const m = c as THREE.Mesh;
      if (!m.isMesh) return;
      m.frustumCulled = false;
      const mats = Array.isArray(m.material) ? m.material : [m.material];
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        if (!std.map) std.color = new THREE.Color('#c8e09a');
        std.needsUpdate = true;
      }
    });
    root.add(model);

    let mixer: THREE.AnimationMixer | null = null;
    let idle: THREE.AnimationAction | null = null;
    let walk: THREE.AnimationAction | null = null;
    mixer = new THREE.AnimationMixer(model);
    if (this.assets.animations.Idle) {
      idle = mixer.clipAction(this.assets.animations.Idle);
      idle.play();
    }
    if (this.assets.animations.Walk) {
      walk = mixer.clipAction(this.assets.animations.Walk);
    }

    this.friends.push({
      root,
      state: 'idle',
      collected: false,
      noise: new THREE.Vector3((Math.random() * 2 - 1) * 0.4, 0, (Math.random() * 2 - 1) * 0.4),
      mixer,
      idle,
      walk,
    });
    this.group.add(root);
  }

  update(dt: number, playerPos: THREE.Vector3, playerQuat: THREE.Quaternion): void {
    if (this.tipTimer > 0) {
      this.tipTimer -= dt;
      if (this.tipTimer <= 0) this.tipEl.classList.remove('visible');
    }

    for (const friend of this.friends) {
      friend.mixer?.update(dt);
      if (!friend.collected) {
        const dist = friend.root.position.distanceTo(playerPos);
        if (dist < this.collectRadius) {
          this.collect(friend);
        }
      } else {
        this.follow(friend, dt, playerPos, playerQuat);
      }
    }
  }

  private collect(friend: Friend): void {
    friend.collected = true;
    friend.state = 'following';
    this.totalCollected++;
    this.countEl.textContent = String(this.totalCollected);

    if (this.activeFollowers.length >= this.maxVisible) {
      const old = this.activeFollowers.shift();
      if (old) {
        this.group.remove(old.root);
        const idx = this.friends.indexOf(old);
        if (idx >= 0) this.friends.splice(idx, 1);
      }
    }
    this.activeFollowers.push(friend);

    const tip = TIPS[Math.floor(Math.random() * TIPS.length)]!;
    this.tipEl.textContent = tip;
    this.tipEl.classList.add('visible');
    this.tipTimer = 4.5;

    friend.idle?.fadeOut(0.2);
    friend.walk?.reset().fadeIn(0.2).play();
  }

  private follow(
    friend: Friend,
    dt: number,
    playerPos: THREE.Vector3,
    playerQuat: THREE.Quaternion,
  ): void {
    const index = this.activeFollowers.indexOf(friend);
    if (index < 0) return;
    const friendsPerRow = 5;
    const row = Math.floor(index / friendsPerRow);
    const col = index % friendsPerRow;
    const middle = (friendsPerRow - 1) / 2;

    const forward = new THREE.Vector3(0, 0, 1).applyQuaternion(playerQuat);
    forward.y = 0;
    forward.normalize();
    const right = new THREE.Vector3().crossVectors(forward, new THREE.Vector3(0, 1, 0)).normalize();
    const back = forward.clone().multiplyScalar(-1);

    const followDistance = 1.5 + row * 1.0;
    const target = playerPos
      .clone()
      .addScaledVector(back, followDistance)
      .addScaledVector(right, (col - middle) * 1.0)
      .add(friend.noise);
    target.y = 0;

    const to = target.clone().sub(friend.root.position);
    to.y = 0;
    const dist = to.length();
    if (dist > 0.3) {
      to.normalize();
      friend.root.position.addScaledVector(to, Math.min(3 * dt, dist));
      const look = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), to);
      friend.root.quaternion.slerp(look, 1 - Math.exp(-10 * dt));
      friend.walk?.setEffectiveWeight(1);
    } else {
      friend.walk?.setEffectiveWeight(0.2);
    }
  }
}
