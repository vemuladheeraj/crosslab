# Roadmap

| Phase | Scope | Status |
|---|---|---|
| 1. Foundation | Repo structure, control plane, PostgreSQL, node registration and heartbeats, health API, dashboard shell, Docker Compose, CI | **Done** |
| 2. Desktop browsers | Session model and scheduling, per-session Selenium containers (Chrome, Firefox, Edge), WebDriver endpoint, live view, screenshots/logs (incl. on timeout), node draining, retention tests | **Done** for local use ([details](status.md)) |
| 3. Playwright & evidence | Playwright server execution, MP4 video recording sidecar, Playwright trace upload, local artifact storage, test run history & session filtering | **Implemented** (real-container E2E pending) |
| 4. Android | 4.1: host capability discovery (**done**); 4.2.1: AVD profile management (**done**); 4.2.2: emulator provisioning & startup (**done**); 4.2.3: boot readiness & health monitoring (**done**); 4.2.4: Android sessions & cleanup (**done**); 4.2.5: E2E validation & hardening (**done**, [details](android-runtime-validation.md)); 4.3.1: Appium server & UiAutomator2 driver management (**done — live validated on Windows, Linux live pending**, [details](android-appium.md)); later: UiAutomator2 sessions, Appium gateway, APK install, logcat, screen recording, manual control | **In progress** (4.1–4.3.1 done; ready for 4.3.2) |
| 5. Hybrid fleet | Remote Linux and Windows nodes over TLS, capacity-aware scheduling, user authentication and roles | Planned |
| Later | macOS nodes, Safari, iOS simulators, Kubernetes deployment | Ideas |
