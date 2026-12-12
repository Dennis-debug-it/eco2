import { defineConfig, devices } from "@playwright/test";

/**
 * Browser tests of the pilot flow, run against the whole stack (docker compose: PostgreSQL, the API and Nginx serving the
 * built app) after deploy/pilot/pilot.py has loaded a quarter of trading into the tenant in PILOT_TENANT.
 * See e2e/README.md.
 */
export default defineConfig({
  testDir: "./e2e",
  // One story, in order: each step builds on the one before it.
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: !!process.env.CI,
  timeout: 60_000,
  expect: { timeout: 15_000 },
  outputDir: "e2e-results",
  reporter: process.env.CI ? [["list"], ["html", { open: "never", outputFolder: "e2e-report" }]] : "list",
  use: {
    baseURL: process.env.E2E_BASE_URL ?? "http://localhost:8080",
    timezoneId: "Africa/Nairobi",
    locale: "en-KE",
    screenshot: "only-on-failure",
    trace: "retain-on-failure",
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"], viewport: { width: 1440, height: 900 } } }],
});
