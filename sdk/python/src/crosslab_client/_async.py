"""The async client. The blocking one in _sync.py is generated from this file."""

from __future__ import annotations

import asyncio
from collections.abc import AsyncIterator, Callable
from datetime import datetime
from pathlib import Path
from time import monotonic
from types import TracebackType
from typing import Any, BinaryIO, List

import httpx

from . import models as m
from ._common import (
    PAGE_SIZE,
    REPEATABLE,
    Options,
    body,
    check_compatible,
    encode,
    parse,
    problem,
    query,
    retry_after,
    segment,
)
from .errors import CrossLabConnectionError, CrossLabError, CrossLabSessionError


class _Transport:
    """Sends requests: credentials, retries, sign-in renewal and errors are handled here for every operation."""

    def __init__(self, options: Options, http: httpx.AsyncClient | None) -> None:
        self.options = options
        self.owned = http is None
        # Credentials must not follow a redirect to another host, which is httpx's default.
        self.http = http or httpx.AsyncClient(timeout=options.timeout)
        self.organization_id = options.organization_id
        self.sign_in: m.SignInResponse | None = None
        self.on_renewed: Callable[[m.SignInResponse], None] | None = None
        self._renewal = asyncio.Lock()

    async def json(self, kind: Any, method: str, path: str, **request: Any) -> Any:
        response = await self.send(method, path, **request)
        return None if kind is None else parse(kind, response)

    async def send(
        self, method: str, path: str, *, stream: bool = False, anonymous: bool = False, params: dict[str, Any] | None = None, **request: Any
    ) -> httpx.Response:
        url = f"{self.options.base_url}/api/v1/{path}"
        can_repeat = method == "GET"
        renewed = False
        attempt = 0
        while True:
            credential = self.sign_in
            headers: dict[str, str] = dict(request.pop("headers", {}))
            if not anonymous:
                token = self.options.api_key or (credential.access_token if credential else None)
                if token:
                    headers["Authorization"] = f"Bearer {token}"
                if self.organization_id:
                    headers["X-CrossLab-Organization"] = self.organization_id
            try:
                message = self.http.build_request(method, url, params=query(params or {}), headers=headers, **request)
                response = await self.http.send(message, stream=stream)
            except httpx.TransportError as error:
                if can_repeat and attempt < self.options.max_retries:
                    await asyncio.sleep(0.5 * 2**attempt)
                    attempt += 1
                    continue
                if isinstance(error, httpx.TimeoutException):
                    raise CrossLabConnectionError("CrossLab did not answer in time.") from error
                raise CrossLabConnectionError(f"CrossLab at {self.options.origin} could not be reached: {error}") from error

            # A file cannot be sent twice. Uploads renew the sign-in beforehand.
            repeatable_body = "content" not in request and "files" not in request
            if response.status_code == 401 and credential and not self.options.api_key and not renewed and not anonymous and repeatable_body:
                renewed = True
                await response.aclose()
                await self.renew(credential)
                continue
            if can_repeat and attempt < self.options.max_retries and response.status_code in REPEATABLE:
                await response.aclose()
                wait = retry_after(response)
                await asyncio.sleep(0.5 * 2**attempt if wait is None else wait)
                attempt += 1
                continue
            if not response.is_success:
                await response.aread()
                raise problem(response)
            return response

    async def upload(self, kind: Any, path: str, **request: Any) -> Any:
        if self.sign_in and not self.options.api_key and (self.sign_in.access_expires_at.timestamp() - datetime.now().timestamp()) < 60:
            await self.renew(self.sign_in)
        return await self.json(kind, "POST", path, timeout=None, **request)

    async def renew(self, stale: m.SignInResponse) -> None:
        """A refresh token works once, so parallel requests share one renewal."""
        async with self._renewal:
            if self.sign_in is not stale:
                return
            self.sign_in = await self.json(
                m.SignInResponse, "POST", "auth/refresh", params={"tokens": True}, json=body(refresh_token=stale.refresh_token), anonymous=True
            )
            if self.on_renewed and self.sign_in:
                self.on_renewed(self.sign_in)


class AsyncCrossLab:
    """The CrossLab API.

    Without arguments it reads ``CROSSLAB_URL`` and ``CROSSLAB_API_KEY``. Use it in a ``with`` block, or call ``close``.

    :param base_url: The address people open the dashboard at.
    :param api_key: An API key (``clk_...``). Without one, sign in with ``auth.sign_in``.
    :param organization_id: The organization to act in, for people who belong to several.
    :param timeout: Longest time without any answer, in seconds. Uploads and downloads have none.
    :param max_retries: How often a read is repeated after "too many requests", "unavailable" or a broken connection.
        Changes are never repeated.
    :param http_client: Your own httpx client, for example with a proxy or a private certificate authority. You close it.
    """

    def __init__(
        self,
        base_url: str | None = None,
        api_key: str | None = None,
        *,
        organization_id: str | None = None,
        timeout: float = 100.0,
        max_retries: int = 3,
        http_client: httpx.AsyncClient | None = None,
    ) -> None:
        self._transport = _Transport(Options(base_url, api_key, organization_id, timeout, max_retries), http_client)
        self.auth = Auth(self._transport)
        self.organizations = Organizations(self._transport)
        self.projects = Projects(self._transport)
        self.api_keys = ApiKeys(self._transport)
        self.environments = Environments(self._transport)
        self.templates = Templates(self._transport)
        self.nodes = Nodes(self._transport)
        self.reservations = Reservations(self._transport)
        self.sessions = Sessions(self._transport)
        self.android = Android(self._transport)
        self.artifacts = Artifacts(self._transport)
        self.runs = Runs(self._transport)

    def __repr__(self) -> str:
        return f"<{type(self).__name__} {self._transport.options.base_url}>"

    async def __aenter__(self) -> AsyncCrossLab:
        return self

    async def __aexit__(self, kind: type[BaseException] | None, error: BaseException | None, trace: TracebackType | None) -> None:
        await self.aclose()

    async def aclose(self) -> None:
        """Closes the connections."""
        if self._transport.owned:
            await self._transport.http.aclose()

    @property
    def organization_id(self) -> str | None:
        """The organization that requests act in. None uses the person's default."""
        return self._transport.organization_id

    @organization_id.setter
    def organization_id(self, value: str | None) -> None:
        self._transport.organization_id = value

    async def server_info(self) -> m.SystemInfo:
        result: m.SystemInfo = await self._transport.json(m.SystemInfo, "GET", "system/info")
        return result

    async def ensure_compatible(self) -> m.SystemInfo:
        """Fails if the installation is older than this package or has another major version."""
        info = await self.server_info()
        check_compatible(info.version)
        return info

    async def diagnostics(self) -> m.Diagnostics:
        """What is in order on the nodes and what is not, with advice."""
        result: m.Diagnostics = await self._transport.json(m.Diagnostics, "GET", "diagnostics")
        return result


class _Area:
    def __init__(self, transport: _Transport) -> None:
        self._transport = transport


class Auth(_Area):
    """Signing in as a person, and who is signed in. Programs should use an API key instead."""

    async def sign_in(self, email: str, password: str) -> m.SignInResponse:
        """Signs in. Later requests use and renew the sign-in by themselves."""
        result: m.SignInResponse = await self._transport.json(
            m.SignInResponse, "POST", "auth/login", params={"tokens": True}, json=body(email=email, password=password), anonymous=True
        )
        self.resume(result)
        return result

    def resume(self, sign_in: m.SignInResponse, on_renewed: Callable[[m.SignInResponse], None] | None = None) -> None:
        """Continues a stored sign-in. A refresh token works once: store the new sign-in that ``on_renewed`` receives."""
        self._transport.sign_in = sign_in
        self._transport.on_renewed = on_renewed

    async def sign_out(self) -> None:
        """Ends the sign-in on the server and forgets its tokens."""
        if self._transport.sign_in:
            await self._transport.json(None, "POST", "auth/logout", json=body(refresh_token=self._transport.sign_in.refresh_token))
            self._transport.sign_in = None

    async def current(self) -> m.CurrentUser:
        """The person or the owner of the key, their organizations, and what the credential may do."""
        result: m.CurrentUser = await self._transport.json(m.CurrentUser, "GET", "auth/me")
        return result


class Organizations(_Area):
    async def list(self) -> List[m.Membership]:
        """The organizations of the signed-in person."""
        current: m.CurrentUser = await self._transport.json(m.CurrentUser, "GET", "auth/me")
        return current.organizations

    async def current(self) -> m.Organization:
        """The organization that requests act in."""
        result: m.Organization = await self._transport.json(m.Organization, "GET", "organization")
        return result

    async def create(self, name: str) -> m.Organization:
        result: m.Organization = await self._transport.json(m.Organization, "POST", "organizations", json=body(name=name))
        return result

    async def members(self) -> List[m.Member]:
        result: List[m.Member] = await self._transport.json(list[m.Member], "GET", "organization/members")
        return result


class Projects(_Area):
    async def list(self) -> List[m.Project]:
        result: List[m.Project] = await self._transport.json(list[m.Project], "GET", "projects")
        return result

    async def create(self, name: str, *, description: str | None = None, max_concurrent_sessions: int | None = None) -> m.Project:
        request = body(name=name, description=description, max_concurrent_sessions=max_concurrent_sessions)
        result: m.Project = await self._transport.json(m.Project, "POST", "projects", json=request)
        return result

    async def update(self, project_id: str, request: m.SaveProjectRequest) -> m.Project:
        """Replaces name, description and limit. ``archived`` takes the project out of use."""
        result: m.Project = await self._transport.json(m.Project, "PUT", f"projects/{segment(project_id)}", json=encode(request))
        return result


class ApiKeys(_Area):
    """API keys. A key cannot create other keys: this needs a person's sign-in."""

    async def list(self) -> List[m.ApiKey]:
        result: List[m.ApiKey] = await self._transport.json(list[m.ApiKey], "GET", "api-keys")
        return result

    async def create(
        self, name: str, scopes: List[str], *, project_id: str | None = None, expires_in_days: int | None = None
    ) -> m.CreateApiKeyResponse:
        """The key itself is in the result, and only there."""
        request = body(name=name, scopes=scopes, project_id=project_id, expires_in_days=expires_in_days)
        result: m.CreateApiKeyResponse = await self._transport.json(m.CreateApiKeyResponse, "POST", "api-keys", json=request)
        return result

    async def revoke(self, key_id: str) -> None:
        await self._transport.json(None, "DELETE", f"api-keys/{segment(key_id)}")


class Environments(_Area):
    """Which browsers and engines this installation offers."""

    async def list(self) -> List[m.Environment]:
        result: List[m.Environment] = await self._transport.json(list[m.Environment], "GET", "environments")
        return result

    async def devices(self) -> List[m.Device]:
        """Android devices on the nodes, and whether each is free."""
        result: List[m.Device] = await self._transport.json(list[m.Device], "GET", "devices")
        return result


class Templates(_Area):
    """Named, versioned ways to start a session."""

    async def list(self) -> List[m.Template]:
        """The newest version of each template."""
        result: List[m.Template] = await self._transport.json(list[m.Template], "GET", "templates")
        return result

    async def get(self, reference: str) -> m.Template:
        """:param reference: ``name``, or ``name@version`` for a fixed version."""
        result: m.Template = await self._transport.json(m.Template, "GET", f"templates/{segment(reference)}")
        return result

    async def versions(self, name: str) -> List[m.Template]:
        result: List[m.Template] = await self._transport.json(list[m.Template], "GET", f"templates/{segment(name)}/versions")
        return result

    async def save(self, name: str, request: m.SaveTemplateRequest) -> m.Template:
        """Adds the next version. Saving the newest version again changes nothing."""
        result: m.Template = await self._transport.json(m.Template, "PUT", f"templates/{segment(name)}", json=encode(request))
        return result

    async def delete(self, name: str) -> None:
        await self._transport.json(None, "DELETE", f"templates/{segment(name)}")


class Nodes(_Area):
    async def list(self) -> List[m.Node]:
        result: List[m.Node] = await self._transport.json(list[m.Node], "GET", "nodes")
        return result

    async def get(self, node_id: str) -> m.Node:
        result: m.Node = await self._transport.json(m.Node, "GET", f"nodes/{segment(node_id)}")
        return result

    async def create_pairing_code(self) -> m.PairingCode:
        """A one-time code with which a new node joins. Treat it like a password."""
        result: m.PairingCode = await self._transport.json(m.PairingCode, "POST", "nodes/pairing-codes")
        return result

    async def drain(self, node_id: str) -> m.Node:
        """Lets running sessions finish and gives the node no new ones."""
        result: m.Node = await self._transport.json(m.Node, "POST", f"nodes/{segment(node_id)}/drain")
        return result

    async def resume(self, node_id: str) -> m.Node:
        """Ends draining or maintenance."""
        result: m.Node = await self._transport.json(m.Node, "POST", f"nodes/{segment(node_id)}/undrain")
        return result


class Reservations(_Area):
    """Bookings of nodes and Android devices."""

    async def list(self) -> List[m.Reservation]:
        result: List[m.Reservation] = await self._transport.json(list[m.Reservation], "GET", "reservations")
        return result

    async def create(
        self,
        node_id: str,
        starts_at: datetime,
        ends_at: datetime,
        *,
        avd_name: str | None = None,
        project_id: str | None = None,
        note: str | None = None,
    ) -> m.Reservation:
        """:param avd_name: One device of the node. None books the whole node."""
        request = body(node_id=node_id, starts_at=starts_at, ends_at=ends_at, avd_name=avd_name, project_id=project_id, note=note)
        result: m.Reservation = await self._transport.json(m.Reservation, "POST", "reservations", json=request)
        return result

    async def cancel(self, reservation_id: str) -> None:
        await self._transport.json(None, "DELETE", f"reservations/{segment(reservation_id)}")


class Sessions(_Area):
    """Browser and Android sessions. For Android use the environment ``android`` and give an ``avd_name``."""

    async def list(
        self,
        *,
        state: str | None = None,
        browser: str | None = None,
        engine: str | None = None,
        test_run_id: str | None = None,
        project_id: str | None = None,
        before: datetime | None = None,
        limit: int = PAGE_SIZE,
    ) -> List[m.Session]:
        """One page, newest first. Pass the last ``created_at`` as ``before`` for the next one."""
        params = {
            "state": state, "browser": browser, "engine": engine, "testRunId": test_run_id, "projectId": project_id,
            "before": before, "limit": limit,
        }  # fmt: skip
        result: List[m.Session] = await self._transport.json(list[m.Session], "GET", "sessions", params=params)
        return result

    async def list_all(self, **filters: Any) -> AsyncIterator[m.Session]:
        """All that match, newest first, fetched page by page as you read. Takes the filters of ``list``."""
        while True:
            page = await self.list(**filters)
            for session in page:
                yield session
            if len(page) < PAGE_SIZE:
                return
            filters["before"] = page[-1].created_at

    async def get(self, session_id: str) -> m.Session:
        result: m.Session = await self._transport.json(m.Session, "GET", f"sessions/{segment(session_id)}")
        return result

    async def create(
        self,
        environment_id: str | None = None,
        *,
        template: str | None = None,
        mode: str | None = None,
        test_name: str | None = None,
        test_run_id: str | None = None,
        tags: List[str] | None = None,
        timeout_minutes: int | None = None,
        cpu: float | None = None,
        memory_mb: int | None = None,
        record_video: bool = False,
        capture_network: bool = False,
        network_profile: str | None = None,
        settings: m.SessionSettings | None = None,
        avd_name: str | None = None,
        project_id: str | None = None,
    ) -> m.CreateSessionResponse:
        """Asks for a session and returns at once, before it can be used.

        The addresses in the result contain the session's credential and are not shown again.

        :param environment_id: From ``environments.list``, or ``android``. Not needed with a template.
        :param template: ``name`` or ``name@version``. Values given here win over the template's.
        :param mode: ``Automated``, the default, or ``Manual``.
        """
        request = body(
            environment_id=environment_id, template=template, mode=mode or (None if template else "Automated"), test_name=test_name,
            test_run_id=test_run_id, tags=tags, timeout_minutes=timeout_minutes, cpu=cpu, memory_mb=memory_mb, record_video=record_video,
            capture_network=capture_network, network_profile=network_profile, settings=settings, avd_name=avd_name, project_id=project_id,
        )  # fmt: skip
        result: m.CreateSessionResponse = await self._transport.json(m.CreateSessionResponse, "POST", "sessions", json=request)
        return result

    async def start(self, environment_id: str | None = None, *, ready_timeout: float = 300.0, **settings: Any) -> AsyncRunningSession:
        """Starts a session and waits until it can be used. Leaving its ``with`` block stops it.

        Takes the arguments of ``create``. If waiting fails or is interrupted, the session is stopped first.

        :param ready_timeout: Seconds. A node may first have to download an image or boot an emulator.
        """
        created = await self.create(environment_id, **settings)
        running = AsyncRunningSession(self, created)
        try:
            running.session = await self.wait_until_ready(created.session.id, ready_timeout)
        except BaseException:
            await running.stop()
            raise
        return running

    async def wait_until_ready(self, session_id: str, timeout: float = 300.0) -> m.Session:
        """Waits until the session is ready or already in use."""
        end = monotonic() + timeout
        while True:
            session = await self.get(session_id)
            if session.ended_at:
                reason = session.failure_reason or "no reason given"
                raise CrossLabSessionError(f"Session {session_id} ended before it was ready ({session.state}): {reason}", session)
            if session.state in ("Ready", "Running"):
                return session
            await self._pause(session, end, timeout, "ready")

    async def wait_until_ended(self, session_id: str, timeout: float = 300.0) -> m.Session:
        """Waits until the session has ended and its evidence is stored."""
        end = monotonic() + timeout
        while True:
            session = await self.get(session_id)
            if session.ended_at and session.cleanup_state != "Pending":
                return session
            await self._pause(session, end, timeout, "finished")

    async def _pause(self, session: m.Session, end: float, timeout: float, goal: str) -> None:
        left = end - monotonic()
        if left <= 0:
            raise CrossLabSessionError(f"Session {session.id} was not {goal} after {timeout:g} seconds; it is {session.state}.", session)
        await asyncio.sleep(min(1.0, left))

    async def stop(self, session_id: str) -> m.Session:
        """Stops the session. CrossLab then stores its evidence and removes the browser or emulator."""
        result: m.Session = await self._transport.json(m.Session, "POST", f"sessions/{segment(session_id)}/stop")
        return result

    async def events(self, session_id: str) -> List[m.SessionEvent]:
        """What happened to the session, oldest first."""
        result: List[m.SessionEvent] = await self._transport.json(list[m.SessionEvent], "GET", f"sessions/{segment(session_id)}/events")
        return result

    async def set_network_profile(self, session_id: str, profile: str | None) -> m.Session:
        """Slows down or cuts the connection of a running Chromium session. None restores it."""
        result: m.Session = await self._transport.json(m.Session, "PUT", f"sessions/{segment(session_id)}/network", json={"profile": profile})
        return result

    async def screenshot(self, session_id: str) -> m.Artifact:
        """Takes a screenshot and stores it with the session."""
        result: m.Artifact = await self._transport.json(m.Artifact, "POST", f"sessions/{segment(session_id)}/screenshots")
        return result


class AsyncRunningSession:
    """A session that can be used. Leaving its ``with`` block stops it."""

    def __init__(self, sessions: Sessions, created: m.CreateSessionResponse) -> None:
        self._sessions = sessions
        self._created = created
        self.session = created.session

    def __repr__(self) -> str:
        return f"<Session {self.id} ({self.session.environment_id})>"  # Without the addresses, which are secret.

    @property
    def id(self) -> str:
        return self.session.id

    @property
    def web_driver_url(self) -> str:
        """For Selenium and Appium clients. Contains the session's credential: do not log it."""
        return self._created.web_driver_url

    @property
    def playwright_url(self) -> str | None:
        """For Playwright's ``connect``, together with ``playwright_headers``. None for other engines."""
        return self._created.playwright_url

    @property
    def playwright_headers(self) -> dict[str, str]:
        """The headers that ``connect`` must send. They contain the session's credential: do not log them."""
        return {"Authorization": f"Bearer {self._created.access_token}"}

    @property
    def report_line(self) -> str:
        """The line that connects a test to this session in an imported report. Print it from the test."""
        return f"crosslab-session: {self.id}"

    async def stop(self) -> None:
        """Stops the session. A failure to stop is ignored, so that it does not hide a test's own failure."""
        try:
            await self._sessions.stop(self.id)
        except CrossLabError:
            pass

    async def __aenter__(self) -> AsyncRunningSession:
        return self

    async def __aexit__(self, kind: type[BaseException] | None, error: BaseException | None, trace: TracebackType | None) -> None:
        await self.stop()


class Android(_Area):
    """Apps and settings of the device behind an Android session."""

    async def install_app(self, session_id: str, apk: str | Path) -> m.AndroidAppInstallResult:
        """Installs an APK from a file."""
        path = Path(apk)
        with path.open("rb") as file:  # noqa: ASYNC230
            files = {"file": (path.name, file.read(), "application/vnd.android.package-archive")}
        result: m.AndroidAppInstallResult = await self._transport.upload(
            m.AndroidAppInstallResult, f"sessions/{segment(session_id)}/android/apps", files=files
        )
        return result

    async def launch_app(self, session_id: str, package_name: str, activity: str | None = None) -> m.AndroidAppActionResult:
        """:param activity: Without one, the app's main activity starts."""
        path = f"sessions/{segment(session_id)}/android/apps/launch"
        result: m.AndroidAppActionResult = await self._transport.json(
            m.AndroidAppActionResult, "POST", path, json=body(package_name=package_name, activity=activity)
        )
        return result

    async def terminate_app(self, session_id: str, package_name: str) -> m.AndroidAppActionResult:
        path = f"sessions/{segment(session_id)}/android/apps/terminate"
        result: m.AndroidAppActionResult = await self._transport.json(
            m.AndroidAppActionResult, "POST", path, json=body(package_name=package_name)
        )
        return result

    async def get_app(self, session_id: str, package_name: str) -> m.AndroidAppInfo:
        path = f"sessions/{segment(session_id)}/android/apps/{segment(package_name)}"
        result: m.AndroidAppInfo = await self._transport.json(m.AndroidAppInfo, "GET", path)
        return result

    async def uninstall_app(self, session_id: str, package_name: str) -> m.AndroidAppActionResult:
        path = f"sessions/{segment(session_id)}/android/apps/{segment(package_name)}"
        result: m.AndroidAppActionResult = await self._transport.json(m.AndroidAppActionResult, "DELETE", path)
        return result

    async def device(self, session_id: str) -> m.AndroidDeviceInfo:
        result: m.AndroidDeviceInfo = await self._transport.json(m.AndroidDeviceInfo, "GET", f"sessions/{segment(session_id)}/android/device")
        return result

    async def change_device(self, session_id: str, request: m.AndroidDeviceSettingsRequest) -> m.AndroidDeviceSettingsResult:
        """Changes rotation, network, location, time zone or an app's language."""
        result: m.AndroidDeviceSettingsResult = await self._transport.json(
            m.AndroidDeviceSettingsResult, "PUT", f"sessions/{segment(session_id)}/android/device", json=encode(request)
        )
        return result

    async def capture_logcat(self, session_id: str, lines: int | None = None) -> m.Artifact:
        """Stores the device's log as evidence."""
        result: m.Artifact = await self._transport.json(
            m.Artifact, "POST", f"sessions/{segment(session_id)}/android/logcat", params={"lines": lines}
        )
        return result


class Artifacts(_Area):
    """Screenshots, videos, logs and other files of sessions."""

    async def list(self, session_id: str) -> List[m.Artifact]:
        result: List[m.Artifact] = await self._transport.json(list[m.Artifact], "GET", f"sessions/{segment(session_id)}/artifacts")
        return result

    async def list_recent(
        self, *, kind: str | None = None, project_id: str | None = None, before: datetime | None = None, limit: int = 50
    ) -> List[m.ArtifactListItem]:
        """The newest evidence across sessions."""
        params = {"kind": kind, "projectId": project_id, "before": before, "limit": limit}
        result: List[m.ArtifactListItem] = await self._transport.json(list[m.ArtifactListItem], "GET", "artifacts", params=params)
        return result

    async def download(self, session_id: str, artifact_id: str, destination: str | Path | BinaryIO) -> None:
        """Copies a file without holding it in memory.

        :param destination: A path, which must not exist yet, or a file opened for writing bytes.
        """
        if isinstance(destination, (str, Path)):
            with Path(destination).open("xb") as file:  # noqa: ASYNC230
                await self.download(session_id, artifact_id, file)
            return
        response = await self._transport.send("GET", f"sessions/{segment(session_id)}/artifacts/{segment(artifact_id)}", stream=True)
        try:
            async for chunk in response.aiter_bytes():
                destination.write(chunk)
        except httpx.TransportError as error:
            raise CrossLabConnectionError("The download was interrupted.") from error
        finally:
            await response.aclose()

    async def upload(self, session_id: str, kind: str, file_name: str, content: bytes) -> m.Artifact:
        """Adds a file to a session's evidence, for example a Playwright trace."""
        result: m.Artifact = await self._transport.upload(
            m.Artifact,
            f"sessions/{segment(session_id)}/artifacts",
            params={"kind": kind, "fileName": file_name},
            content=content,
            headers={"Content-Type": "application/octet-stream"},
        )
        return result


class Runs(_Area):
    """Test runs: they group the sessions and results of one execution of a test suite."""

    async def list(
        self,
        *,
        status: str | None = None,
        branch: str | None = None,
        search: str | None = None,
        project_id: str | None = None,
        before: datetime | None = None,
        limit: int = PAGE_SIZE,
    ) -> List[m.TestRun]:
        """One page, newest first. Pass the last ``started_at`` as ``before`` for the next one."""
        params = {"status": status, "branch": branch, "search": search, "projectId": project_id, "before": before, "limit": limit}
        result: List[m.TestRun] = await self._transport.json(list[m.TestRun], "GET", "runs", params=params)
        return result

    async def list_all(self, **filters: Any) -> AsyncIterator[m.TestRun]:
        """All that match, newest first, fetched page by page as you read. Takes the filters of ``list``."""
        while True:
            page = await self.list(**filters)
            for run in page:
                yield run
            if len(page) < PAGE_SIZE:
                return
            filters["before"] = page[-1].started_at

    async def get(self, run_id: str) -> m.TestRunDetail:
        """A run with its sessions and imported reports."""
        result: m.TestRunDetail = await self._transport.json(m.TestRunDetail, "GET", f"runs/{segment(run_id)}")
        return result

    async def create(
        self,
        name: str,
        *,
        branch: str | None = None,
        commit_sha: str | None = None,
        external_id: str | None = None,
        tags: List[str] | None = None,
        project_id: str | None = None,
    ) -> m.TestRun:
        """Starts a run. Pass its id as ``test_run_id`` of the sessions that belong to it."""
        request = body(name=name, branch=branch, commit_sha=commit_sha, external_id=external_id, tags=tags, project_id=project_id)
        result: m.TestRun = await self._transport.json(m.TestRun, "POST", "runs", json=request)
        return result

    async def complete(self, run_id: str, status: str | None = None, summary: str | None = None) -> m.TestRun:
        """:param status: ``Completed``, ``Failed`` or ``Aborted``. None: it fails if a session or an imported test failed."""
        result: m.TestRun = await self._transport.json(
            m.TestRun, "POST", f"runs/{segment(run_id)}/complete", json=body(status=status, summary=summary)
        )
        return result

    async def import_results(
        self, run_id: str, report: str | Path | bytes, *, file_name: str | None = None, format: str | None = None
    ) -> m.ImportResultsResponse:
        """Imports a report. Importing the same file again adds nothing.

        :param report: The path of a file, or its bytes: JUnit XML, NUnit 3 XML, TRX or Playwright JSON.
        :param format: ``junit``, ``nunit``, ``trx`` or ``playwright``. None recognizes it.
        """
        if not isinstance(report, bytes):
            path = Path(report)
            report, file_name = path.read_bytes(), file_name or path.name  # noqa: ASYNC240
        result: m.ImportResultsResponse = await self._transport.upload(
            m.ImportResultsResponse,
            f"runs/{segment(run_id)}/results",
            params={"format": format, "fileName": file_name},
            content=report,
            headers={"Content-Type": "application/octet-stream"},
        )
        return result

    async def results(
        self,
        run_id: str,
        *,
        outcome: str | None = None,
        category: str | None = None,
        search: str | None = None,
        offset: int = 0,
        limit: int = 100,
    ) -> m.TestResultPage:
        """Imported results, failures first."""
        params = {"outcome": outcome, "category": category, "search": search, "offset": offset, "limit": limit}
        result: m.TestResultPage = await self._transport.json(m.TestResultPage, "GET", f"runs/{segment(run_id)}/results", params=params)
        return result

    async def compare(self, base_run_id: str, head_run_id: str) -> m.TestRunComparison:
        """What changed since an earlier run. Both need imported results."""
        result: m.TestRunComparison = await self._transport.json(
            m.TestRunComparison, "GET", f"runs/{segment(head_run_id)}/compare/{segment(base_run_id)}"
        )
        return result
