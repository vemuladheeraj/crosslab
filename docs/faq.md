# Questions and answers

**Does CrossLab replace Selenium Grid, Playwright or Appium?**
No. It starts them, isolates them, and adds accounts, evidence and scheduling. Your tests keep using their usual libraries.

**Does anything leave my network?**
CrossLab sends nothing about you anywhere. Docker downloads images, the browsers open the pages that you test, and
`crosslab version --check` asks GitHub for the latest version.

**Can I test real phones, iPhones or Safari?**
No. Android runs in emulators. Playwright's WebKit uses Safari's engine but is not Safari.

**Why does the first session take so long?**
The node downloads the browser's image, which has 1 to 3 GB. Later sessions start in seconds.

**Why can the browser not open my local application?**
Private addresses are blocked. [Allow the host](getting-started.md#test-an-application-on-your-own-computer).

**How many sessions can run at once?**
As many as fit into the nodes' free CPUs and memory (2 CPUs and 2 GB per browser by default), and into your organization's quota. More wait in the queue.

**Can two teams use one server?**
Yes. Organizations see nothing of each other. Projects divide one organization.

**I lost the owner's password.**
Another owner or administrator can create a reset link under **Team members**. If you configured mail, use **Forgot password**.

**How long is evidence kept?**
7 days unless the organization's settings say otherwise ([all periods](deployment.md#data-lifecycle)).

**Can I run it on Kubernetes?**
There is no support for it. The node agent needs a Docker engine.

**Is it ready for production?**
It is a beta without an external security audit. [What was tested](status.md) helps you decide.

**What may I do with it?**
It is under the [Apache License 2.0](../LICENSE). The browsers, Android images and Appium have licenses of their own.
