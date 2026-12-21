# CI systems

Each example runs a test suite with [`crosslab exec`](cli.md#run-tests): it opens a run, starts a browser, imports the results, saves the evidence, and
closes the run even when the tests fail or the job is cancelled.

| System | Example |
| --- | --- |
| GitHub Actions | [github-actions.yml](examples/github-actions.yml) with the [CrossLab action](#github-action) |
| GitLab CI | [gitlab-ci.yml](examples/gitlab-ci.yml) |
| Azure Pipelines | [azure-pipelines.yml](examples/azure-pipelines.yml) |
| Jenkins | [Jenkinsfile](examples/Jenkinsfile) |

> The examples download the `crosslab` command from a release. Until the first release is published, serve the output of
> `scripts/release.ps1` yourself and set `CROSSLAB_DOWNLOAD_URL`, or build the command in the job with `dotnet publish src/Cli/CrossLab.Cli`.

## Prepare

1. The job must reach your server. If it is not on the internet, use a runner in your own network.
2. Create a key for CI only:

   ```powershell
   crosslab keys create ci --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope runs:write --days 90
   ```

3. Store it as a masked secret named `CROSSLAB_API_KEY`, and the address as `CROSSLAB_URL`.
4. For a private authority, store its `ca.crt` as a file and set `CROSSLAB_CA_CERTIFICATE`. Your test library needs it
   [too](installation.md#trust-a-private-authority).

## Security

- Do not give the key to builds of forked pull requests: whoever writes the test could read it. The GitHub example skips them.
- Do not paste branch names or titles into scripts. Pass them as variables, as the action does.
- A session's address contains its secret. `crosslab exec` never prints it, and masks it in GitHub Actions and Azure Pipelines. In GitLab and Jenkins, take
  care that your tests do not print it.

## GitHub action

`integrations/github-action` installs the command, verifies its checksum, and runs your tests.

| Input | Meaning |
| --- | --- |
| `url`, `api-key` | The server and the key. Required. |
| `command` | Your tests. Without it, the action only installs the command and sets it up for later steps. |
| `environment` | Such as `chrome`. Leave it out if your tests start their own sessions. |
| `results` | Reports to import, one path or pattern per line |
| `evidence` | Folder for the evidence, which is uploaded as an artifact |
| `options` | More options of `crosslab exec`, one per line |
| `run-name`, `working-directory`, `version`, `download-url` | See [action.yml](../integrations/github-action/action.yml) |

The output `run` holds the run's ID, and the job's summary links to it.

## Several browsers

Use your CI system's matrix with one `environment` per job, or start the sessions from your tests as the [samples](../samples/README.md) do. The
organization's quota limits how many run at once; further ones wait in the queue.
