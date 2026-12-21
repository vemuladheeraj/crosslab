# Templates and settings

A template is a named setup for sessions. Tests refer to the name, so that a change needs no change in the tests.

## Settings

| Setting | Works with | Example |
| --- | --- | --- |
| Screen size | Selenium browsers | `1600x900`, from 320 to 3840 in each direction |
| Language | Automated Chrome and Edge | `de-DE` |
| Time zone | All browsers | `Europe/Berlin` |
| Network speed | Chromium browsers | `slow-3g`, `fast-3g`, `slow-4g`, `offline` |

CrossLab refuses a setting that the environment cannot apply. For Playwright, set the language and the window size in the test itself.

## Create and use one

On the dashboard, fill in **New session** and save it under a name at the end of the form. With the command line:

```json
{
  "environmentId": "chrome",
  "description": "German shop checkout",
  "mode": "Automated",
  "recordVideo": true,
  "settings": { "screenWidth": 1600, "screenHeight": 900, "locale": "de-DE", "timeZone": "Europe/Berlin" }
}
```

```powershell
crosslab templates save checkout-de --file checkout-de.json
```

```powershell
crosslab sessions create --template checkout-de --wait
```

Values that you give when you start a session replace the template's. In the API and the SDKs the field is `template`.

## Versions

Saving a changed template adds a version, and saving the same content does nothing. `checkout-de` means the newest version, `checkout-de@3` always the
third. Deleting a template hides all of them. Changing templates needs the permission `templates:manage`.

## What a session remembers

Each session keeps the template and version, the settings, the exact image, the agent's version and the node's system. Use them to start a similar
session later. It will not be an exact copy: websites, the network and the computer's load differ.
