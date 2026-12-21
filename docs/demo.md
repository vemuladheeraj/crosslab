# Demo

`scripts/demo.ps1` shows CrossLab's main features in about five minutes, against a server of your own. It creates one test run with a few sessions, stops
everything that it started, and deletes nothing. It needs the `crosslab` command, Node.js 20, and Python 3.10 with `selenium`.

Use a server without real data: the audience sees names of nodes, projects and sessions. `crosslab setup --stack crosslab-demo --port 8090 --directory demo` makes a
separate one.

```powershell
crosslab login --url http://localhost:8090 --email you@example.com
```

```powershell
./scripts/demo.ps1
```

With a node that has an Android emulator, add `-Avd <name>`. `-Pause` waits for Enter between the steps, so that you can talk.

| Step | Shows |
| --- | --- |
| 1 | Who is signed in, the nodes, and the checks of `crosslab doctor` |
| 2 | A Chrome session to use by hand: open its page and type into the live view |
| 3 | A Selenium test with video, its imported result, and the evidence |
| 4 | An AI agent's MCP calls |
| 5 | With `-Avd`: an emulator to touch on the dashboard, and an Appium test on it |
| 6 | The run with its results |

The script asks for a key that ends after one day and revokes it when it is done.
