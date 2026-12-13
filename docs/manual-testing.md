# Manual testing guide

1. Start the stack: `docker compose up -d --build`.
2. Open http://localhost:8080 → **Environments**. A browser shows *Available* when a node can run it.
3. Choose **New session**, mode **Manual**, set a timeout and create it.
4. Wait for **Ready**. The live view appears; click it and type as in any browser.
5. **Screenshot** saves a PNG under *Evidence*.
6. **Stop session**. CrossLab takes a final screenshot and console log, then removes the container. Evidence stays downloadable for `Artifacts:RetentionDays` (7).

For an **Automated** session the page shows the WebDriver URL once, and **Watch this test run** opens the live view. Interacting there can disturb the test.

The browser starts on a blank page under a "controlled by automated test software" banner, because CrossLab opens it through WebDriver to take screenshots and logs.
