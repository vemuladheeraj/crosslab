# Roadmap

| Phase | Scope | Status |
|---|---|---|
| 1. Foundation | Repo structure, control plane, PostgreSQL, node registration and heartbeats, health API, dashboard shell, Docker Compose, CI | **Done** |
| 2. Desktop browsers | Session model and scheduling, per-session Selenium containers (Chrome, Firefox, Edge), WebDriver endpoint, live view, screenshots/logs (incl. on timeout), node draining, retention tests | **Done** for local use ([details](status.md)) |
| 3. Playwright & evidence | Playwright server execution, MP4 video recording sidecar, Playwright trace upload, local artifact storage, test run history & session filtering | **Done** |
| 4. Android | 4.1: host capability discovery (**done**); 4.2.1: AVD profile management (**done**); 4.2.2: emulator provisioning & startup (**done**); 4.2.3: boot readiness & health monitoring (**done**); 4.2.4: Android sessions & cleanup (**done**); 4.2.5: E2E validation & hardening (**done**, [details](android-runtime-validation.md)); 4.3.1: Appium server & UiAutomator2 driver management (**done**); 4.3.2: UiAutomator2 session lifecycle & Appium WebDriver gateway (**done**); 4.3.3: APK upload, app lifecycle, `Appium.WebDriver` C# sample, screenshots, redacted Logcat, `screenrecord` MP4, dashboard controls & security review (**done — live validated on Windows WHPX and WSL2 Ubuntu 24.04 KVM; live streaming deferred**, [details](android-apps-and-evidence.md)) | **Complete (live-validated on Windows and WSL2 Ubuntu 24.04)** |
| 5. Hybrid fleet | Remote Linux and Windows nodes over TLS, capacity-aware scheduling, user authentication and roles, CLI, MCP, live Android view | **Implemented and hardened** ([Phase 5](phase-5-report.md), [Phase 5.1](phase-5.1-report.md)); a node on a separate machine, a public certificate and GitHub-hosted CI are still to be tried |
| 6. Public beta | Installer, onboarding, diagnostics, SDKs for .NET, TypeScript and Python, CI integrations, templates, test results, extensions, release automation, documentation | **Implemented** ([details](phase-6-report.md)). Nothing is published yet. |
| Later | macOS nodes, Safari, iOS simulators, Kubernetes deployment | Ideas |
