import { defineConfig, devices } from '@playwright/test'

// Two suites share the Vite dev server (which proxies /api to the real API):
//   e2e   — UI behaviour against an in-browser mock of the API (deterministic, no Docker needed)
//   smoke — read-mostly checks against the running Docker API with real data (needs SMOKE_* env)
export default defineConfig({
  timeout: 30_000,
  fullyParallel: true,
  workers: 4,
  retries: 0,
  reporter: [['list']],
  use: { baseURL: 'http://localhost:5173', trace: 'retain-on-failure', locale: 'vi-VN' },
  projects: [
    { name: 'e2e', testDir: './e2e', use: { ...devices['Desktop Chrome'] } },
    { name: 'smoke', testDir: './smoke', fullyParallel: false, workers: 1, use: { ...devices['Desktop Chrome'], trace: 'off', screenshot: 'off', video: 'off' } },
  ],
  webServer: { command: 'npm run dev', url: 'http://localhost:5173', reuseExistingServer: true, timeout: 60_000 },
})
