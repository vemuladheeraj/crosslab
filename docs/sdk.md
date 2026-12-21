# SDKs

The SDKs start sessions, collect evidence and report runs. They do not drive browsers: use Selenium, Playwright or Appium with the address that a
session gives you.

| | Package | Needs | Guide | Sample |
| --- | --- | --- | --- | --- |
| .NET | `CrossLab.Client` | .NET 10 | [README](../sdk/dotnet/CrossLab.Client/README.md) | [Selenium](../samples/selenium-csharp) |
| TypeScript | `@crosslab/client` | Node.js 20 | [README](../sdk/typescript/README.md) | [Playwright](../samples/playwright-typescript) |
| Python | `crosslab-client` | Python 3.10 | [README](../sdk/python/README.md) | [Selenium](../samples/python), [Appium](../samples/appium-python) |

> The packages are not on NuGet, npm or PyPI yet. The samples use them from this repository. To use one elsewhere, build it with
> `dotnet pack sdk/dotnet/CrossLab.Client` (and `src/ControlPlane/CrossLab.Contracts`), `npm pack` in `sdk/typescript`, or `python -m build sdk/python`.

All three:

- read `CROSSLAB_URL`, `CROSSLAB_API_KEY` and `CROSSLAB_ORGANIZATION`
- stop a session when its block ends, also when a test fails
- repeat reads after a broken connection or `429`, and never repeat changes
- have one error type per kind of problem, with the server's message
- never write keys or session addresses into logs, errors or printed objects

Other languages can use [`crosslab exec`](cli.md#run-tests) or the [REST API](api.md), whose OpenAPI document code generators can read.

An SDK has the version of the CrossLab release it was made for. It works with that release and later ones of the same major version;
before 1.0, of the same minor version ([rules](api.md#versions-and-changes)).
