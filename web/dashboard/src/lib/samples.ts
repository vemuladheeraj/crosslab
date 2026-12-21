/** Working examples for the server the dashboard is open at. They read the key from the environment. */

export const SAMPLE_KINDS = ['Command line', 'Selenium, C#', 'Selenium, Python', 'Playwright, TypeScript', 'Appium, Python', 'curl'] as const
export type SampleKind = (typeof SAMPLE_KINDS)[number]

export interface SampleContext {
  origin: string
  /** Defaults that exist on this installation, so that the example runs as it is. */
  avd?: string
}

export function sample(kind: SampleKind, { origin, avd = 'your_avd' }: SampleContext): string {
  switch (kind) {
    case 'Command line':
      return `crosslab login --url ${origin}
crosslab sessions create chrome --wait
crosslab sessions stop <session id>
crosslab artifacts download <session id> --out evidence`
    case 'Selenium, C#':
      return `// dotnet add package CrossLab.Client && dotnet add package Selenium.WebDriver
using CrossLab.Client;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Remote;

using var crosslab = new CrossLabClient(new CrossLabClientOptions
{
    BaseUrl = new Uri("${origin}"),
    ApiKey = Environment.GetEnvironmentVariable("CROSSLAB_API_KEY"),
});
await using var session = await crosslab.Sessions.StartAsync(new("chrome", "Automated", TestName: "First test"));
using var driver = new RemoteWebDriver(new Uri(session.WebDriverUrl), new ChromeOptions());
driver.Navigate().GoToUrl("https://example.com");
Console.WriteLine(driver.Title);`
    case 'Selenium, Python':
      return `# pip install crosslab-client selenium
import os
from crosslab_client import CrossLab
from selenium import webdriver

with CrossLab("${origin}", os.environ["CROSSLAB_API_KEY"]) as crosslab:
    with crosslab.sessions.start("chrome", test_name="First test") as session:
        driver = webdriver.Remote(session.web_driver_url, options=webdriver.ChromeOptions())
        driver.get("https://example.com")
        print(driver.title)
        driver.quit()`
    case 'Playwright, TypeScript':
      return `// npm install @crosslab/client playwright
import { CrossLab } from "@crosslab/client";
import { chromium } from "playwright";

const crosslab = new CrossLab({ baseUrl: "${origin}", apiKey: process.env.CROSSLAB_API_KEY });
const session = await crosslab.sessions.start({ environmentId: "playwright-chromium", mode: "Automated", testName: "First test" });
try {
  const browser = await chromium.connect(session.playwrightUrl!, { headers: session.playwrightHeaders });
  const page = await browser.newPage();
  await page.goto("https://example.com");
  console.log(await page.title());
  await browser.close();
} finally {
  await session.stop();
}`
    case 'Appium, Python':
      return `# pip install crosslab-client Appium-Python-Client
import os
from appium import webdriver
from appium.options.android import UiAutomator2Options
from crosslab_client import CrossLab

with CrossLab("${origin}", os.environ["CROSSLAB_API_KEY"]) as crosslab:
    with crosslab.sessions.start("android", avd_name="${avd}", test_name="First test") as session:
        driver = webdriver.Remote(session.web_driver_url, options=UiAutomator2Options())
        print(driver.current_package)
        driver.quit()`
    case 'curl':
      return `curl -s -X POST ${origin}/api/v1/sessions \
  -H "Authorization: Bearer $CROSSLAB_API_KEY" -H "Content-Type: application/json" \
  -d '{"environmentId":"chrome","mode":"Automated"}'`
  }
}
