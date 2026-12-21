package com.crosslab.samples;

import static org.junit.jupiter.api.Assertions.assertEquals;

import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.util.Base64;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.openqa.selenium.By;
import org.openqa.selenium.WebDriver;
import org.openqa.selenium.chrome.ChromeOptions;
import org.openqa.selenium.remote.RemoteWebDriver;

/** An ordinary Selenium test. "crosslab exec" starts the session and passes its address on. */
class ExampleTest {
    private WebDriver driver;

    @BeforeEach
    void connect() throws Exception {
        String address = System.getenv("CROSSLAB_WEBDRIVER_URL");
        if (address == null) {
            throw new IllegalStateException("Run this with: crosslab exec chrome -- mvn test");
        }

        // Links the result to the session when it is imported.
        System.out.println("crosslab-session: " + System.getenv("CROSSLAB_SESSION"));
        driver = new RemoteWebDriver(URI.create(address).toURL(), new ChromeOptions());
    }

    @AfterEach
    void quit() {
        if (driver != null) {
            driver.quit();
        }
    }

    @Test
    void signingUpGreetsThePerson() {
        // Your site's address in a real test.
        driver.get("data:text/html;base64," + Base64.getEncoder().encodeToString(PAGE.getBytes(StandardCharsets.UTF_8)));
        driver.findElement(By.tagName("input")).sendKeys("Ada");
        driver.findElement(By.tagName("button")).click();
        assertEquals("Hello Ada", driver.findElement(By.tagName("output")).getText());
    }

    /** A small page of its own, so that the sample needs no other site. */
    private static final String PAGE = """
            <h1>Sign up</h1>
            <input aria-label="Name">
            <button onclick="document.querySelector('output').textContent = 'Hello ' + document.querySelector('input').value">Join</button>
            <output></output>
            """;
}
