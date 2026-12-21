"""Starts an emulator, installs an app if one is given, and reads the screen with Appium."""

import os
import sys

from appium import webdriver
from appium.options.android import UiAutomator2Options
from crosslab_client import CrossLab

avd = os.environ.get("CROSSLAB_AVD") or sys.exit("Set CROSSLAB_AVD to a name from 'crosslab devices'.")
apk = os.environ.get("CROSSLAB_APK")

with CrossLab() as crosslab:  # Reads CROSSLAB_URL and CROSSLAB_API_KEY.
    print(f"Starting {avd}. A cold boot can take minutes.")
    with crosslab.sessions.start("android", avd_name=avd, test_name="Appium smoke test", ready_timeout=600) as session:
        if apk:
            print("Installed", crosslab.android.install_app(session.id, apk).package_name)
        driver = webdriver.Remote(session.web_driver_url, options=UiAutomator2Options())
        try:
            print("Screen:", driver.get_window_size())
            print("In front:", driver.current_package)
            assert "hierarchy" in driver.page_source
        finally:
            driver.quit()
print("Done")
