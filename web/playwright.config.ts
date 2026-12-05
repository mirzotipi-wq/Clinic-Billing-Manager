import { defineConfig } from '@playwright/test'

const liveStack = process.env.CLINIC_LIVE_STACK === '1'
const baseURL = liveStack ? 'http://127.0.0.1:5173' : 'http://127.0.0.1:5174'

export default defineConfig({
  testDir: liveStack ? './live-tests' : './tests',
  use: {
    baseURL,
    browserName: 'chromium',
    launchOptions: { executablePath: process.env.CHROMIUM_EXECUTABLE_PATH },
  },
  webServer: liveStack ? undefined : {
    command: 'npm run dev -- --port 5174',
    url: baseURL,
    reuseExistingServer: false,
  },
})
