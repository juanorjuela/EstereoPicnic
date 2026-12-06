import * as THREE from 'three';
import type { AssetLibrary } from './AssetLibrary';
import type { GroundSampler } from './GroundSampler';
import { unityToThreeQuaternion } from './unityMath';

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
  dance: THREE.AnimationAction | null;
  walk: THREE.AnimationAction | null;
};

/**
 * NPCs dance on puntos ecológicos until collected, then follow in formation.
 */
export class FriendSystem {
  readonly group = new THREE.Group();
  totalCollected = 0;
  private readonly friends: Friend[] = [];
  private readonly activeFollowers: Friend[] = [];
  private readonly maxVisible = 30;
  private readonly collectRadius = 2.4;
  private tipEl: HTMLElement;
  private countEl: HTMLElement;
  private tipTimer = 0;
  private readonly claimedKeys = new Set<string>();
  private ground: GroundSampler | null = null;
  private danceIndex = 0;

  constructor(private readonly assets: AssetLibrary) {
    this.group.name = 'Friends';
    this.tipEl = document.querySelector('#tip-bubble')!;
    this.countEl = document.querySelector('#friend-count')!;
  }

  setGroundSampler(sampler: GroundSampler): void {
    this.ground = sampler;
  }

  spawnMarker(
    worldPos: THREE.Vector3,
    key: string,
    rotation: [number, number, number, number] = [0, 0, 0, 1],
  ): void {
    const spawnKey = `${key}:${worldPos.x.toFixed(1)},${worldPos.z.toFixed(1)}`;
    if (this.claimedKeys.has(spawnKey)) return;
    this.claimedKeys.add(spawnKey);

    const root = new THREE.Group();
    const gy = this.ground?.sample(worldPos.x, worldPos.z) ?? worldPos.y;
    root.position.set(worldPos.x, gy ?? 0, worldPos.z);
    unityToThreeQuaternion(rotation[0], rotation[1], rotation[2], rotation[3], root.quaternion);

    // Optional punto ecológico platform under the NPC
    const punto = this.assets.cloneProp('puntoecologico_1');
    if (punto) {
      punto.position.set(0, 0.02, 0);
      punto.scale.setScalar(1);
      root.add(punto);
    }

    const model = this.assets.cloneCharacter('friend');
    model.updateMatrixWorld(true);
    const boneY = (re: RegExp): number[] => {
      const ys: number[] = [];
      model.traverse((o) => {
        if (!re.test(o.name)) return;
        const w = new THREE.Vector3();
        o.getWorldPosition(w);
        ys.push(w.y);
      });
      return ys;
    };
    const headYs = boneY(/HeadTop_End$/i);
    const footYs = boneY(/Foot$/i);
    const headY = headYs.length ? Math.max(...headYs) : 1.7;
    const footY = footYs.length ? Math.min(...footYs) : 0;
    const naturalH = Math.min(2.4, Math.max(1.2, headY - footY));
    const s = 1.65 / naturalH;
    model.scale.setScalar(s);
    model.updateMatrixWorld(true);
    const foot2 = boneY(/Foot$/i);
    model.position.y -= (foot2.length ? Math.min(...foot2) : 0) - 0.05;
    model.traverse((c) => {
      const m = c as THREE.Mesh;
      if (m.isMesh) m.frustumCulled = false;
    });
    root.add(model);

    const mixer = new THREE.AnimationMixer(model);
    let dance: THREE.AnimationAction | null = null;
    let walk: THREE.AnimationAction | null = null;

    const clips = this.assets.danceClips;
    if (clips.length) {
      const clip = clips[this.danceIndex % clips.length]!;
      this.danceIndex++;
      dance = mixer.clipAction(clip);
      dance.setLoop(THREE.LoopRepeat, Infinity);
      dance.play();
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
      dance,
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
        // Keep dancing NPCs glued to ground / hill surface
        const gy = this.ground?.sample(friend.root.position.x, friend.root.position.z);
        if (gy != null) friend.root.position.y = gy;
        const dist = friend.root.position.distanceTo(playerPos);
        if (dist < this.collectRadius) this.collect(friend);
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

    friend.dance?.fadeOut(0.25);
    friend.walk?.reset().fadeIn(0.25).play();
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

    const gy = this.ground?.sample(target.x, target.z);
    target.y = gy ?? playerPos.y;

    const to = target.clone().sub(friend.root.position);
    const dist = to.length();
    if (dist > 0.3) {
      to.normalize();
      friend.root.position.addScaledVector(to, Math.min(3.5 * dt, dist));
      const flat = new THREE.Vector3(to.x, 0, to.z);
      if (flat.lengthSq() > 1e-6) {
        flat.normalize();
        const look = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), flat);
        friend.root.quaternion.slerp(look, 1 - Math.exp(-10 * dt));
      }
      friend.walk?.setEffectiveWeight(1);
    } else {
      friend.walk?.setEffectiveWeight(0.2);
    }
  }
}
