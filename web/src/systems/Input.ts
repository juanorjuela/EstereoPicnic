export type MoveInput = { x: number; y: number };

/**
 * Touch virtual joystick (bottom-left) + jump button (bottom-right),
 * with WASD/arrows + Space as desktop fallback.
 */
export class InputSystem {
  readonly move: MoveInput = { x: 0, y: 0 };
  jumpPressed = false;

  private readonly zone: HTMLElement;
  private readonly knob: HTMLElement;
  private readonly jumpBtn: HTMLElement;
  private pointerId: number | null = null;
  private readonly keys = new Set<string>();
  private readonly maxRadius = 48;
  /** When true, scripted/e2e stick values are preserved until cleared. */
  private externalDrive = false;

  constructor() {
    this.zone = document.querySelector('#joystick-zone')!;
    this.knob = document.querySelector('#joystick-knob')!;
    this.jumpBtn = document.querySelector('#jump-btn')!;

    this.zone.addEventListener('pointerdown', this.onStickDown);
    this.zone.addEventListener('pointermove', this.onStickMove);
    this.zone.addEventListener('pointerup', this.onStickUp);
    this.zone.addEventListener('pointercancel', this.onStickUp);

    const pressJump = (e: Event) => {
      e.preventDefault();
      this.jumpPressed = true;
      this.jumpBtn.classList.add('pressed');
    };
    const releaseJump = () => this.jumpBtn.classList.remove('pressed');
    this.jumpBtn.addEventListener('pointerdown', pressJump);
    this.jumpBtn.addEventListener('pointerup', releaseJump);
    this.jumpBtn.addEventListener('pointercancel', releaseJump);
    this.jumpBtn.addEventListener('pointerleave', releaseJump);

    window.addEventListener('keydown', this.onKeyDown);
    window.addEventListener('keyup', this.onKeyUp);
  }

  consumeJump(): boolean {
    if (!this.jumpPressed) return false;
    this.jumpPressed = false;
    return true;
  }

  /** Used by Playwright / debug harness. */
  setExternalMove(x: number, y: number): void {
    this.externalDrive = Math.hypot(x, y) > 1e-5;
    this.move.x = x;
    this.move.y = y;
  }

  updateKeyboardMove(): void {
    if (this.pointerId !== null) return;
    if (this.externalDrive && this.keys.size === 0) return;
    let x = 0;
    let y = 0;
    if (this.keys.has('KeyA') || this.keys.has('ArrowLeft')) x -= 1;
    if (this.keys.has('KeyD') || this.keys.has('ArrowRight')) x += 1;
    if (this.keys.has('KeyW') || this.keys.has('ArrowUp')) y += 1;
    if (this.keys.has('KeyS') || this.keys.has('ArrowDown')) y -= 1;
    const len = Math.hypot(x, y);
    if (len > 1e-5) {
      this.externalDrive = false;
      this.move.x = x / len;
      this.move.y = y / len;
    } else if (!this.externalDrive) {
      this.move.x = 0;
      this.move.y = 0;
    }
  }

  dispose(): void {
    window.removeEventListener('keydown', this.onKeyDown);
    window.removeEventListener('keyup', this.onKeyUp);
  }

  private onStickDown = (e: PointerEvent) => {
    e.preventDefault();
    this.zone.setPointerCapture(e.pointerId);
    this.pointerId = e.pointerId;
    this.updateStick(e);
  };

  private onStickMove = (e: PointerEvent) => {
    if (e.pointerId !== this.pointerId) return;
    this.updateStick(e);
  };

  private onStickUp = (e: PointerEvent) => {
    if (e.pointerId !== this.pointerId) return;
    this.pointerId = null;
    this.move.x = 0;
    this.move.y = 0;
    this.knob.style.left = '42px';
    this.knob.style.top = '42px';
  };

  private updateStick(e: PointerEvent): void {
    const rect = this.zone.getBoundingClientRect();
    const cx = rect.left + rect.width / 2;
    const cy = rect.top + rect.height / 2;
    let dx = e.clientX - cx;
    let dy = e.clientY - cy;
    const len = Math.hypot(dx, dy);
    if (len > this.maxRadius) {
      dx = (dx / len) * this.maxRadius;
      dy = (dy / len) * this.maxRadius;
    }
    this.knob.style.left = `${42 + dx}px`;
    this.knob.style.top = `${42 + dy}px`;
    this.move.x = dx / this.maxRadius;
    this.move.y = -dy / this.maxRadius;
  }

  private onKeyDown = (e: KeyboardEvent) => {
    this.keys.add(e.code);
    if (e.code === 'Space') {
      e.preventDefault();
      this.jumpPressed = true;
    }
  };

  private onKeyUp = (e: KeyboardEvent) => {
    this.keys.delete(e.code);
  };
}
