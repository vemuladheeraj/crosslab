from urllib.parse import quote

from selenium.webdriver.common.by import By

# A small page of its own, so that the sample needs no other site.
PAGE = """
<h1>Sign up</h1>
<input aria-label="Name">
<button onclick="document.querySelector('output').textContent = 'Hello ' + document.querySelector('input').value">Join</button>
<output></output>
"""


def test_signing_up_greets_the_person(driver):
    driver.get("data:text/html;charset=utf-8," + quote(PAGE))  # Your site's address in a real test.
    driver.find_element(By.TAG_NAME, "input").send_keys("Ada")
    driver.find_element(By.TAG_NAME, "button").click()
    assert driver.find_element(By.TAG_NAME, "output").text == "Hello Ada"
