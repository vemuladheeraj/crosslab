import { CrossLab } from "@crosslab/client";
import { chromium, firefox, test as base, webkit } from "@playwright/test";

const browsers = { chromium, firefox, webkit };

/** Playwright's own test function, with a page in a CrossLab session of its own. */
export const test = base.extend({
  page: async ({}, use, testInfo) => {
    const crosslab = new CrossLab(); // Reads CROSSLAB_URL and CROSSLAB_API_KEY.
    const environmentId = testInfo.project.name;
    const session = await crosslab.sessions.start({
      environmentId,
      mode: "Automated",
      testName: testInfo.title,
      testRunId: process.env.CROSSLAB_RUN,
      timeoutMinutes: 5,
    });
    // Links the result to the session when it is imported.
    testInfo.annotations.push({ type: "crosslab-session", description: session.id });
    try {
      const type = browsers[environmentId.replace("playwright-", "") as keyof typeof browsers];
      const browser = await type.connect(session.playwrightUrl!, { headers: session.playwrightHeaders });
      await use(await browser.newPage());
      await browser.close();
    } finally {
      await session.stop();
    }
  },
});

export { expect } from "@playwright/test";
