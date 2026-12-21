# Manual testing guide

1. Open the dashboard → **Browsers**. A browser shows *Available* when a node can run it.
2. Choose **New session**, mode **Manual**, set a timeout and create it.
3. Wait for **Ready**. The live view appears; click it and type as in any browser.
4. **Screenshot** saves a PNG under *Files*.
5. **Stop session**. CrossLab takes a final screenshot and console log, then removes the container. Evidence stays downloadable for `Artifacts:RetentionDays` (7).

For an **Automated** session the page shows the WebDriver URL once, and **Watch this test run** opens the live view. Interacting there can disturb the test.

The browser starts on a blank page under a "controlled by automated test software" banner, because CrossLab opens it through WebDriver to take screenshots and logs.
