import os

import pytest
from crosslab_client import CrossLab
from selenium import webdriver


@pytest.fixture(scope="session")
def crosslab():
    with CrossLab() as client:  # Reads CROSSLAB_URL and CROSSLAB_API_KEY.
        yield client


@pytest.fixture(params=["chrome", "firefox"])
def driver(crosslab, request, record_property):
    """A browser in a CrossLab session of its own."""
    options = webdriver.FirefoxOptions() if request.param == "firefox" else webdriver.ChromeOptions()
    with crosslab.sessions.start(
        request.param, test_name=request.node.name, test_run_id=os.environ.get("CROSSLAB_RUN"), timeout_minutes=5
    ) as session:
        record_property("crosslab.session", session.id)  # Links the result to the session when it is imported.
        browser = webdriver.Remote(session.web_driver_url, options=options)
        try:
            yield browser
        finally:
            browser.quit()
