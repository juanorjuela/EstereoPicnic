import { test, expect, devices } from '@playwright/test';
import path from 'node:path';
import fs from 'node:fs';

const ARTIFACTS = '/opt/cursor/artifacts';

async function startExperience(page: import('@playwright/test').Page) {
  await page.addInitScript(() => {
    (window as unknown as { __E2E__: boolean }).__E2E__ = true;
  });
  await page.goto('/?e2e=1');
  await page.getByRole('button', { name: /Empezar experiencia/i }).click();
  await page.waitForFunction(() => {
    const w = window as unknown as { __UMD__?: { getSnapshot: () => { tilesActive: number } } };
    return !!w.__UMD__ && w.__UMD__.getSnapshot().tilesActive > 0;
  }, undefined, { timeout: 60_000 });
}

async function walk(page: import('@playwright/test').Page, x: number, y: number, ms: number) {
  await page.evaluate(
    ({ x, y }) => {
      const w = window as unknown as { __UMD__: { injectTouchMove: (a: number, b: number) => void } };
      w.__UMD__.injectTouchMove(x, y);
    },
    { x, y },
  );
  await page.waitForTimeout(ms);
}

async function stop(page: import('@playwright/test').Page) {
  await page.evaluate(() => {
    const w = window as unknown as { __UMD__: { injectTouchMove: (a: number, b: number) => void } };
    w.__UMD__.injectTouchMove(0, 0);
  });
}

test.describe('experiencia móvil WebGL', () => {
  test('walk, jump, islands, friend — touch + screenshots', async ({ page }, testInfo) => {
    fs.mkdirSync(ARTIFACTS, { recursive: true });
    const project = testInfo.project.name;
    const isPixel = project.includes('Pixel');

    await startExperience(page);

    // Portrait screenshot
    await page.setViewportSize(
      isPixel
        ? { width: 412, height: 915 }
        : { width: 390, height: 844 },
    );
    await page.waitForTimeout(500);
    const portraitPath = path.join(ARTIFACTS, `${project}-portrait.png`);
    await page.screenshot({ path: portraitPath, fullPage: true });

    // Landscape
    await page.setViewportSize(
      isPixel
        ? { width: 915, height: 412 }
        : { width: 844, height: 390 },
    );
    await page.waitForTimeout(400);
    const landscapePath = path.join(ARTIFACTS, `${project}-landscape.png`);
    await page.screenshot({ path: landscapePath, fullPage: true });

    // Back to portrait for interaction
    await page.setViewportSize(
      isPixel
        ? { width: 412, height: 915 }
        : { width: 390, height: 844 },
    );

    const before = await page.evaluate(() => {
      const w = window as unknown as { __UMD__: { getSnapshot: () => Record<string, unknown> } };
      return w.__UMD__.getSnapshot();
    });

    // Joystick touch: tap + drag on joystick zone (pointer events)
    const joy = page.getByTestId('joystick');
    const box = await joy.boundingBox();
    expect(box).toBeTruthy();
    if (box) {
      const cx = box.x + box.width / 2;
      const cy = box.y + box.height / 2;
      await page.touchscreen.tap(cx, cy);
      await page.dispatchEvent('#joystick-zone', 'pointerdown', {
        bubbles: true,
        cancelable: true,
        clientX: cx,
        clientY: cy,
        pointerId: 1,
        pointerType: 'touch',
      } as any);
      await page.dispatchEvent('#joystick-zone', 'pointermove', {
        bubbles: true,
        cancelable: true,
        clientX: cx,
        clientY: cy - 45,
        pointerId: 1,
        pointerType: 'touch',
      } as any);
      await page.waitForTimeout(1200);
      await page.dispatchEvent('#joystick-zone', 'pointerup', {
        bubbles: true,
        cancelable: true,
        clientX: cx,
        clientY: cy - 45,
        pointerId: 1,
        pointerType: 'touch',
      } as any);
    }

    // Walk in several directions (scripted stick — reliable under headless)
    await walk(page, 0, 1, 4000);
    await walk(page, 1, 0, 4000);
    await walk(page, 0, -1, 3500);
    await walk(page, -1, 0.4, 3500);
    await stop(page);

    // Cross multiple island cells so WorldTiler spawns + recycles
    await page.evaluate(() => {
      const w = window as unknown as {
        __UMD__: { teleport: (x: number, y: number, z: number) => void; injectTouchMove: (a: number, b: number) => void };
      };
      w.__UMD__.teleport(85, 0, 40);
      w.__UMD__.injectTouchMove(1, 0.2);
    });
    await page.waitForTimeout(3500);
    await page.evaluate(() => {
      const w = window as unknown as { __UMD__: { teleport: (x: number, y: number, z: number) => void } };
      w.__UMD__.teleport(-60, 0, 90);
    });
    await page.waitForTimeout(2000);
    await stop(page);

    // Jump via button + inject
    const jump = page.getByTestId('jump');
    const jb = await jump.boundingBox();
    if (jb) {
      await page.touchscreen.tap(jb.x + jb.width / 2, jb.y + jb.height / 2);
    }
    await page.evaluate(() => {
      const w = window as unknown as { __UMD__: { injectJump: () => void } };
      w.__UMD__.injectJump();
    });
    await page.waitForTimeout(500);

    // Collect the demo amigo near spawn
    await page.evaluate(() => {
      const w = window as unknown as {
        __UMD__: { teleport: (x: number, y: number, z: number) => void; injectTouchMove: (a: number, b: number) => void };
      };
      w.__UMD__.teleport(3.5, 0, -2.5);
      w.__UMD__.injectTouchMove(0.4, -0.3);
    });
    await page.waitForTimeout(2500);
    await stop(page);

    const after = await page.evaluate(() => {
      const w = window as unknown as { __UMD__: { getSnapshot: () => any } };
      return w.__UMD__.getSnapshot();
    });

    expect(after.tilesActive).toBeGreaterThanOrEqual(15); // radius 2 → 5x5 = 25
    expect(after.tilesSpawned).toBeGreaterThan(before.tilesSpawned as number);
    expect(after.movedCells).toBeGreaterThan(0);
    expect(after.jumped || after.player.y > 0.01).toBeTruthy();

    const finalSnap = await page.evaluate(() => {
      const w = window as unknown as { __UMD__: { getSnapshot: () => any } };
      return w.__UMD__.getSnapshot();
    });

    // Write perf note
    const note = [
      `project=${project}`,
      `fps=${finalSnap.fps}`,
      `tilesActive=${finalSnap.tilesActive}`,
      `tilesSpawned=${finalSnap.tilesSpawned}`,
      `tilesDestroyed=${finalSnap.tilesDestroyed}`,
      `friends=${finalSnap.friends}`,
      `movedCells=${finalSnap.movedCells}`,
      `player=${JSON.stringify(finalSnap.player)}`,
      `jumped=${finalSnap.jumped}`,
    ].join('\n');
    fs.writeFileSync(path.join(ARTIFACTS, `${project}-perf.txt`), note);

    expect(finalSnap.tilesActive).toBeGreaterThan(10);
    expect(finalSnap.friends).toBeGreaterThanOrEqual(1);
    expect(finalSnap.fps).toBeGreaterThan(15);

    await page.screenshot({
      path: path.join(ARTIFACTS, `${project}-after-walk.png`),
      fullPage: true,
    });
  });
});
