import { defineConfig, devices } from '@playwright/test';

const PORT = 4173;
const BASE = `http://127.0.0.1:${PORT}`;

export default defineConfig({
  testDir: './tests',
  timeout: 120_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  use: {
    baseURL: BASE,
    trace: 'on-first-retry',
    video: 'on',
    screenshot: 'on',
  },
  webServer: {
    command: `npm run preview -- --host 127.0.0.1 --port ${PORT}`,
    url: BASE,
    reuseExistingServer: false,
    timeout: 120_000,
  },
  projects: [
    {
      name: 'Pixel7',
      use: {
        ...devices['Pixel 7'],
        browserName: 'chromium',
        hasTouch: true,
        isMobile: true,
      },
    },
    {
      name: 'iPhone13',
      use: {
        ...devices['iPhone 13'],
        browserName: 'chromium',
        hasTouch: true,
        isMobile: true,
      },
    },
  ],
});
