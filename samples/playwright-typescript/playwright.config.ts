import { defineConfig } from "@playwright/test";

export default defineConfig({
  testDir: "tests",
  timeout: 300_000, // The first session downloads the browser image.
  workers: 2, // How many sessions run at the same time.
  reporter: [["list"], ["json", { outputFile: "results.json" }]],
  projects: [
    { name: "playwright-chromium" }, // The names of CrossLab environments.
    { name: "playwright-firefox" },
  ],
});
