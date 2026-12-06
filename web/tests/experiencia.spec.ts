import { test, expect } from '@playwright/test';
import path from 'node:path';
import fs from 'node:fs';

const ARTIFACTS = '/opt/cursor/artifacts';

type UMD = {
  injectTouchMove: (a: number, b: number) => void;
  injectJump: () => void;
  teleport: (x: number, y: number, z: number) => void;
  teleportOntoNearestHill: () => { x: number; y: number; z: number } | null;
  prepareIslandLayoutCheck: (name?: string) => { props: { prefab: string; position: number[] }[] };
  getSnapshot: () => any;
};

async function startExperience(page: import('@playwright/test').Page) {
  await page.addInitScript(() => {
    (window as unknown as { __E2E__: boolean }).__E2E__ = true;
  });
  await page.goto('/?e2e=1');
  await page.getByRole('button', { name: /Empezar experiencia/i }).click();
  await page.waitForFunction(() => {
    const w = window as unknown as { __UMD__?: UMD };
    return !!w.__UMD__ && w.__UMD__.getSnapshot().tilesActive > 0;
  }, undefined, { timeout: 60_000 });
}

async function walk(page: import('@playwright/test').Page, x: number, y: number, ms: number) {
  await page.evaluate(({ x, y }) => {
    (window as unknown as { __UMD__: UMD }).__UMD__.injectTouchMove(x, y);
  }, { x, y });
  await page.waitForTimeout(ms);
}

async function stop(page: import('@playwright/test').Page) {
  await page.evaluate(() => {
    (window as unknown as { __UMD__: UMD }).__UMD__.injectTouchMove(0, 0);
  });
}

test.describe('experiencia móvil WebGL', () => {
  test('hills, transforms, anims, dancing NPC', async ({ page }, testInfo) => {
    fs.mkdirSync(ARTIFACTS, { recursive: true });
    const project = testInfo.project.name;
    const isPixel = project.includes('Pixel');

    await startExperience(page);

    await page.setViewportSize(
      isPixel ? { width: 412, height: 915 } : { width: 390, height: 844 },
    );
    await page.waitForTimeout(400);
    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-portrait.png`),
      fullPage: true,
    });

    await page.setViewportSize(
      isPixel ? { width: 915, height: 412 } : { width: 844, height: 390 },
    );
    await page.waitForTimeout(300);
    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-landscape.png`),
      fullPage: true,
    });

    await page.setViewportSize(
      isPixel ? { width: 412, height: 915 } : { width: 390, height: 844 },
    );

    // --- A: stand on hilltop ---
    const hill = await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.teleportOntoNearestHill();
    });
    expect(hill).toBeTruthy();
    expect(hill!.y).toBeGreaterThan(0.2);
    await page.waitForTimeout(500);
    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-hilltop.png`),
      fullPage: true,
    });

    // Mid-slope: walk down a bit from peak
    await walk(page, 0.6, 0.2, 1800);
    await stop(page);
    const mid = await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
    });
    expect(mid.player.y).toBeGreaterThan(0.05);
    expect(mid.groundY).not.toBeNull();
    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-midslope.png`),
      fullPage: true,
    });

    // --- Animations while walking ---
    await walk(page, 0, 1, 800);
    const frames: string[] = [];
    for (let i = 0; i < 4; i++) {
      await page.waitForTimeout(180);
      const snap = await page.evaluate(() => {
        return (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
      });
      frames.push(String(snap.currentAnim));
      await page.screenshot({
        path: path.join(ARTIFACTS, `${project}-walk-frame-${i}.png`),
        fullPage: true,
      });
    }
    await stop(page);
    expect(frames.some((f) => f === 'Walk' || f === 'Run')).toBeTruthy();
    const animSnap = await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
    });
    expect(animSnap.hasAnimations).toBeTruthy();

    // Jump then wait until feet are back on the sampled surface
    const yBeforeJump = (await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
    })).player.y as number;
    await page.evaluate(() => (window as unknown as { __UMD__: UMD }).__UMD__.injectJump());
    // jumpHeight 9 (TEST_JUAN) → long air time
    await page.waitForFunction(() => {
      const s = (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
      return s.player.y > (s.groundY ?? 0) + 0.5;
    }, undefined, { timeout: 3000 });
    await page.waitForFunction(() => {
      const s = (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
      const gy = s.groundY;
      if (gy == null || !s.grounded) return false;
      return Math.abs(s.player.y - gy) < 0.5;
    }, undefined, { timeout: 12_000 });
    // Settle a couple frames after first contact (steep hills + jumpHeight 9)
    await page.waitForTimeout(250);
    const afterJump = await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
    });
    expect(afterJump.jumped).toBeTruthy();
    expect(afterJump.grounded).toBeTruthy();
    expect(afterJump.groundY).not.toBeNull();
    expect(Math.abs(afterJump.player.y - (afterJump.groundY as number))).toBeLessThan(0.5);
    void yBeforeJump;

    // --- Island layout check vs YAML ---
    const layout = await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.prepareIslandLayoutCheck(
        'Hills_Collection_01',
      );
    });
    expect(layout.props.length).toBeGreaterThan(5);
    // Top-down camera for comparison
    await page.evaluate(() => {
      const w = window as unknown as { __UMD__: UMD & { camera?: any } };
      // teleport camera via player behind origin looking down-ish
      w.__UMD__.teleport(0, 25, 0);
    });
    await page.waitForTimeout(400);
    // Use page evaluate to move three camera — expose helper via snapshot only;
    // screenshot from current third-person is ok; also write YAML positions artifact
    fs.writeFileSync(
      path.join(ARTIFACTS, `${project}-island-layout.json`),
      JSON.stringify(layout, null, 2),
    );
    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-island-layout.png`),
      fullPage: true,
    });

    // Restore playable tiles (tiler regenerates around player)
    await page.evaluate(() => {
      const w = window as unknown as { __UMD__: UMD & { restoreGameplayCamera?: () => void } };
      w.__UMD__.restoreGameplayCamera?.();
      w.__UMD__.teleport(0, 0, 0);
    });
    await walk(page, 1, 0, 2000);
    await page.evaluate(() => {
      (window as unknown as { __UMD__: UMD }).__UMD__.teleport(90, 0, 40);
    });
    await page.waitForTimeout(1500);

    // Joystick touch
    const joy = page.getByTestId('joystick');
    const box = await joy.boundingBox();
    expect(box).toBeTruthy();
    if (box) {
      const cx = box.x + box.width / 2;
      const cy = box.y + box.height / 2;
      await page.touchscreen.tap(cx, cy);
    }

    // Friend / dancing NPC
    await page.evaluate(() => {
      (window as unknown as { __UMD__: UMD }).__UMD__.teleport(3.5, 0, -2.5);
    });
    await walk(page, 0.3, -0.2, 2000);
    await stop(page);
    await page.waitForTimeout(600);
    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-npc-dance.png`),
      fullPage: true,
    });

    const finalSnap = await page.evaluate(() => {
      return (window as unknown as { __UMD__: UMD }).__UMD__.getSnapshot();
    });
    expect(finalSnap.friends).toBeGreaterThanOrEqual(1);
    expect(finalSnap.tilesActive).toBeGreaterThan(10);
    expect(finalSnap.hasAnimations).toBeTruthy();

    fs.writeFileSync(
      path.join(ARTIFACTS, `${project}-perf.txt`),
      [
        `project=${project}`,
        `fps=${finalSnap.fps}`,
        `tilesActive=${finalSnap.tilesActive}`,
        `tilesSpawned=${finalSnap.tilesSpawned}`,
        `friends=${finalSnap.friends}`,
        `hasAnimations=${finalSnap.hasAnimations}`,
        `currentAnim=${finalSnap.currentAnim}`,
        `player=${JSON.stringify(finalSnap.player)}`,
        `hilltopY=${hill?.y}`,
        `walkFrames=${frames.join(',')}`,
      ].join('\n'),
    );

    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-after-walk.png`),
      fullPage: true,
    });
  });
});
