import { expect, test } from "./crosslab.ts";

test("signing up greets the person", async ({ page }) => {
  // A small page of its own, so that the sample needs no other site. Use page.goto(...) in a real test.
  await page.setContent(`
    <h1>Sign up</h1>
    <input aria-label="Name">
    <button onclick="document.querySelector('output').textContent = 'Hello ' + document.querySelector('input').value">Join</button>
    <output></output>
  `);

  await page.getByLabel("Name").fill("Ada");
  await page.getByRole("button", { name: "Join" }).click();
  await expect(page.getByRole("status")).toHaveText("Hello Ada");
});
