import { defineConfig } from '@playwright/test';

export default defineConfig({
  testDir: './tests',
  fullyParallel: true,
  workers: 4,
  use: {
    baseURL: 'http://127.0.0.1:3000',
    viewport: { width: 390, height: 844 },
    trace: 'retain-on-failure',
  },
  webServer: {
    command: 'npm run dev',
    env: { TRIPSPLIT_API_URL: 'http://127.0.0.1:5089' },
    url: 'http://127.0.0.1:3000',
    reuseExistingServer: !process.env.CI,
  },
});
