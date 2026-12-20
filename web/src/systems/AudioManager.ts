import * as THREE from 'three';

/**
 * Ambient loop + footstep/jump SFX.
 * Must call unlock() from a user gesture (iOS autoplay policy).
 * Audio is procedurally generated (see public/assets/audio and README licenses).
 */
export class AudioManager {
  private readonly listener = new THREE.AudioListener();
  private readonly loader = new THREE.AudioLoader();
  private ambient: THREE.Audio | null = null;
  private footstep: THREE.Audio | null = null;
  private jump: THREE.Audio | null = null;
  private unlocked = false;
  private footstepCooldown = 0;

  attach(camera: THREE.Camera): void {
    camera.add(this.listener);
  }

  async load(): Promise<void> {
    const [ambientBuf, footBuf, jumpBuf] = await Promise.all([
      this.loadBuffer('assets/audio/ambient.ogg'),
      this.loadBuffer('assets/audio/footstep.ogg'),
      this.loadBuffer('assets/audio/jump.ogg'),
    ]);

    this.ambient = new THREE.Audio(this.listener);
    this.ambient.setBuffer(ambientBuf);
    this.ambient.setLoop(true);
    this.ambient.setVolume(0.35);

    this.footstep = new THREE.Audio(this.listener);
    this.footstep.setBuffer(footBuf);
    this.footstep.setVolume(0.45);

    this.jump = new THREE.Audio(this.listener);
    this.jump.setBuffer(jumpBuf);
    this.jump.setVolume(0.5);
  }

  async unlock(): Promise<void> {
    if (this.unlocked) return;
    const ctx = this.listener.context;
    if (ctx.state === 'suspended') {
      await ctx.resume();
    }
    this.unlocked = true;
    this.ambient?.play();
  }

  playFootstep(dt: number, moving: boolean): void {
    if (!this.unlocked || !moving || !this.footstep) return;
    this.footstepCooldown -= dt;
    if (this.footstepCooldown > 0) return;
    if (this.footstep.isPlaying) this.footstep.stop();
    this.footstep.play();
    this.footstepCooldown = 0.38;
  }

  playJump(): void {
    if (!this.unlocked || !this.jump) return;
    if (this.jump.isPlaying) this.jump.stop();
    this.jump.play();
  }

  private loadBuffer(url: string): Promise<AudioBuffer> {
    return new Promise((resolve, reject) => {
      this.loader.load(url, resolve, undefined, reject);
    });
  }
}
