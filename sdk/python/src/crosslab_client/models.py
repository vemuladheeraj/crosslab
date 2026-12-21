# Generated from docs/api/openapi.v1.json by sdk/generate.mjs. Do not edit.
"""What the CrossLab API sends and receives. Times are aware datetimes, ids are strings."""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime

__all__ = [
    "AndroidAppActionRequest",
    "AndroidAppActionResult",
    "AndroidAppInfo",
    "AndroidAppInstallResult",
    "AndroidDeviceInfo",
    "AndroidDeviceSettingsRequest",
    "AndroidDeviceSettingsResult",
    "AndroidRecordingStartRequest",
    "AndroidRecordingStatus",
    "AndroidSessionInfo",
    "AndroidStreamConnection",
    "ApiKey",
    "Artifact",
    "ArtifactListItem",
    "AuditEvent",
    "AuthSession",
    "AuthStatus",
    "ChangePasswordRequest",
    "ChangeRoleRequest",
    "CompleteTestRunRequest",
    "CreateApiKeyRequest",
    "CreateApiKeyResponse",
    "CreateInvitationRequest",
    "CreateInvitationResponse",
    "CreateOrganizationRequest",
    "CreateReservationRequest",
    "CreateSessionRequest",
    "CreateSessionResponse",
    "CreateTestRunRequest",
    "CurrentUser",
    "Device",
    "DiagnosticCheck",
    "Diagnostics",
    "Environment",
    "Extension",
    "ForgotPasswordRequest",
    "ImportResultsResponse",
    "Invitation",
    "InvitationPreview",
    "InvitationTokenRequest",
    "LoginRequest",
    "Member",
    "Membership",
    "Node",
    "Organization",
    "Overview",
    "PairingCode",
    "Project",
    "RefreshRequest",
    "RegisterRequest",
    "Reservation",
    "ResetPasswordRequest",
    "SaveProjectRequest",
    "SaveTemplateRequest",
    "SecretLink",
    "Session",
    "SessionConfiguration",
    "SessionConnection",
    "SessionEvent",
    "SessionSettings",
    "SetMemberProjectsRequest",
    "SetNetworkProfileRequest",
    "SetUserStatusRequest",
    "SignInResponse",
    "SystemInfo",
    "Template",
    "TestComparisonItem",
    "TestReport",
    "TestResult",
    "TestResultCounts",
    "TestResultPage",
    "TestRun",
    "TestRunComparison",
    "TestRunDetail",
    "TransferOwnershipRequest",
    "UpdateNodeRequest",
    "UpdateOrganizationRequest",
    "UpdateProfileRequest",
    "User",
]


@dataclass(slots=True)
class AndroidAppActionRequest:
    package_name: str
    activity: str | None = None


@dataclass(slots=True)
class AndroidAppActionResult:
    succeeded: bool
    package_name: str
    message: str


@dataclass(slots=True)
class AndroidAppInfo:
    package_name: str
    installed: bool
    version_name: str | None = None
    version_code: str | None = None
    apk_path: str | None = None


@dataclass(slots=True)
class AndroidAppInstallResult:
    installed: bool
    package_name: str | None
    version_name: str | None
    version_code: str | None
    sha256: str
    size_bytes: int
    message: str | None = None


@dataclass(slots=True)
class AndroidDeviceInfo:
    model: str | None
    android_version: str | None
    api_level: str | None
    abi: str | None
    width: int
    height: int
    density: int
    rotation: int
    is_television: bool
    airplane_mode: bool
    time_zone: str | None
    locale: str | None
    battery_percent: int | None
    focused_app: str | None
    installed_apps: list[str]


@dataclass(slots=True)
class AndroidDeviceSettingsRequest:
    """Changes to a running emulator. Only the fields that are set are applied."""

    # Quarter turns, 0 to 3. Apps that fix their orientation do not turn.
    rotation: int | None = None
    # A name from NetworkProfiles, or "none" for the full connection.
    network_profile: str | None = None
    latitude: float | None = None
    longitude: float | None = None
    # An IANA name such as `Europe/Berlin`.
    time_zone: str | None = None
    # A BCP 47 tag such as `de-DE` for the app in PackageName, Android 13 and later.
    locale: str | None = None
    package_name: str | None = None


@dataclass(slots=True)
class AndroidDeviceSettingsResult:
    succeeded: bool
    message: str


@dataclass(slots=True)
class AndroidRecordingStartRequest:
    max_duration_seconds: int | None = None


@dataclass(slots=True)
class AndroidRecordingStatus:
    recording: bool
    state: str | None = None
    file_name: str | None = None
    started_at: datetime | None = None


@dataclass(slots=True)
class AndroidSessionInfo:
    """The emulator behind an Android session. The serial identifies it on its node only; clients are not given ADB
    access, and UiAutomator2 system ports are never exposed publicly.
    """

    avd_name: str
    emulator_instance_id: str | None = None
    adb_serial: str | None = None
    appium_session_id: str | None = None
    appium_state: str | None = None


@dataclass(slots=True)
class AndroidStreamConnection:
    """A short-lived invitation to the live stream of an Android session."""

    url: str
    # `control` or `view`. The server enforces it, whatever the client does.
    mode: str
    expires_at: datetime


@dataclass(slots=True)
class ApiKey:
    id: str
    name: str
    prefix: str
    scopes: list[str]
    project_id: str | None
    created_by: str
    created_at: datetime
    expires_at: datetime | None
    last_used_at: datetime | None
    status: str


@dataclass(slots=True)
class Artifact:
    id: str
    kind: str
    file_name: str
    content_type: str
    size_bytes: int
    sha256: str
    created_at: datetime


@dataclass(slots=True)
class ArtifactListItem:
    """Evidence together with the session it came from, for browsing across sessions."""

    artifact: Artifact
    session_id: str
    environment_id: str
    test_name: str | None
    project_id: str | None


@dataclass(slots=True)
class AuditEvent:
    id: str
    at: datetime
    actor: str
    via_api_key: bool
    action: str
    target_type: str | None
    target_id: str | None
    detail: str | None
    ip_address: str | None


@dataclass(slots=True)
class AuthSession:
    id: str
    client: str | None
    ip_address: str | None
    created_at: datetime
    last_used_at: datetime
    expires_at: datetime
    is_current: bool


@dataclass(slots=True)
class AuthStatus:
    """What the sign-in page needs to know before anybody is signed in."""

    setup_required: bool
    registration: str
    min_password_length: int


@dataclass(slots=True)
class ChangePasswordRequest:
    current_password: str
    new_password: str


@dataclass(slots=True)
class ChangeRoleRequest:
    role: str


@dataclass(slots=True)
class CompleteTestRunRequest:
    status: str | None = None
    summary: str | None = None


@dataclass(slots=True)
class CreateApiKeyRequest:
    name: str
    scopes: list[str]
    project_id: str | None = None
    expires_in_days: int | None = None


@dataclass(slots=True)
class CreateApiKeyResponse:
    """The key itself is shown only here."""

    api_key: ApiKey
    key: str


@dataclass(slots=True)
class CreateInvitationRequest:
    email: str
    role: str
    project_ids: list[str] | None = None


@dataclass(slots=True)
class CreateInvitationResponse:
    invitation: Invitation
    link: SecretLink


@dataclass(slots=True)
class CreateOrganizationRequest:
    name: str


@dataclass(slots=True)
class CreateReservationRequest:
    node_id: str
    starts_at: datetime
    ends_at: datetime
    # Null reserves the whole node.
    avd_name: str | None = None
    project_id: str | None = None
    note: str | None = None


@dataclass(slots=True)
class CreateSessionRequest:
    # From the catalogue, or `android`. May be empty when Template is given.
    environment_id: str = ""
    # Automated or Manual. May be empty when Template is given.
    mode: str = ""
    timeout_minutes: int | None = None
    cpu: float | None = None
    memory_mb: int | None = None
    record_video: bool = False
    test_run_id: str | None = None
    test_name: str | None = None
    tags: list[str] | None = None
    avd_name: str | None = None
    project_id: str | None = None
    capture_network: bool = False
    network_profile: str | None = None
    # `name` for the newest version or `name@version`. Values given in the request win over the template's.
    template: str | None = None
    settings: SessionSettings | None = None


@dataclass(slots=True)
class CreateSessionResponse:
    """Returned once on creation. The access token, the WebDriver address and the Playwright address are never
    shown again: they contain the credential of the session.
    """

    session: Session
    access_token: str
    web_driver_url: str
    playwright_url: str | None = None


@dataclass(slots=True)
class CreateTestRunRequest:
    name: str
    branch: str | None = None
    commit_sha: str | None = None
    external_id: str | None = None
    tags: list[str] | None = None
    project_id: str | None = None


@dataclass(slots=True)
class CurrentUser:
    """The signed-in actor, their organizations, and what they may do in the selected one."""

    user: User
    organizations: list[Membership]
    organization_id: str | None
    role: str | None
    permissions: list[str]


@dataclass(slots=True)
class Device:
    """One virtual device offered by a node."""

    avd_name: str
    node_id: str
    node_name: str
    # Available, InUse, Reserved or Unavailable.
    state: str
    node_status: str
    appium_available: bool
    # The session using it, if the caller may see it.
    session_id: str | None
    reserved_until: datetime | None


@dataclass(slots=True)
class DiagnosticCheck:
    # Stable, for scripts and documentation, e.g. `node.disk`.
    id: str
    area: str
    # What was checked: a node's name, or null for the installation.
    subject: str | None
    status: str
    summary: str
    # What to do about it. Null when there is nothing to do.
    action: str | None = None


@dataclass(slots=True)
class Diagnostics:
    # The worst status of all checks.
    status: str
    version: str
    checked_at: datetime
    checks: list[DiagnosticCheck]


@dataclass(slots=True)
class Environment:
    """A browser offered in the catalogue."""

    id: str
    display_name: str
    browser: str
    browser_version: str
    image: str
    modes: list[str]
    vnc: bool
    web_driver: bool
    cpu: float
    memory_mb: int
    required_capabilities: list[str]
    available: bool
    compatible_nodes: int
    engine: str = "Selenium"


@dataclass(slots=True)
class Extension:
    """What the operator sees of an extension."""

    id: str
    version: str | None
    # Active, or Rejected with the reasons in Problems.
    status: str
    description: str | None
    problems: list[str]
    environments: list[str]
    templates: list[str]
    webhooks: list[str]


@dataclass(slots=True)
class ForgotPasswordRequest:
    email: str


@dataclass(slots=True)
class ImportResultsResponse:
    report: TestReport
    # The same file was imported before; nothing was added.
    already_imported: bool


@dataclass(slots=True)
class Invitation:
    id: str
    email: str
    role: str
    status: str
    created_at: datetime
    expires_at: datetime


@dataclass(slots=True)
class InvitationPreview:
    """Enough for the invited person to decide, shown only to holders of the invitation link."""

    organization_name: str
    email: str
    role: str
    expires_at: datetime
    has_account: bool


@dataclass(slots=True)
class InvitationTokenRequest:
    """An invitation token, sent in the body so that it never appears in a URL or log."""

    token: str


@dataclass(slots=True)
class LoginRequest:
    email: str
    password: str


@dataclass(slots=True)
class Member:
    user_id: str
    email: str
    display_name: str
    role: str
    status: str
    joined_at: datetime
    last_login_at: datetime | None
    project_ids: list[str]


@dataclass(slots=True)
class Membership:
    organization_id: str
    name: str
    role: str


@dataclass(slots=True)
class Node:
    """Read model of a node for the dashboard and API consumers."""

    id: str
    name: str
    status: str
    operating_system: str
    architecture: str
    agent_version: str
    cpu_count: int
    memory_mb: int
    capabilities: list[str]
    registered_at: datetime
    last_heartbeat_at: datetime
    cpu_percent: float | None = None
    memory_used_mb: int | None = None
    disk_free_mb: int | None = None
    active_sessions: int = 0
    reserved_cpu: float = 0
    reserved_memory_mb: int = 0
    max_sessions: int | None = None
    is_shared: bool = False
    secret_rotated_at: datetime | None = None
    rotation_pending: bool = False
    # How the control plane reaches the node: PinnedTls, Tls or Http. Null without a session gateway.
    transport: str | None = None


@dataclass(slots=True)
class Organization:
    id: str
    name: str
    max_concurrent_sessions: int | None
    retention_days: int | None
    warm_pool: list[str]
    created_at: datetime


@dataclass(slots=True)
class Overview:
    running_sessions: int
    queued_sessions: int
    starting_sessions: int
    failed_last24_hours: int
    finished_last24_hours: int
    median_startup_seconds: float | None
    online_nodes: int
    total_nodes: int
    total_cpu: int
    reserved_cpu: float
    total_memory_mb: int
    reserved_memory_mb: int
    devices_available: int
    devices_total: int
    running_test_runs: int


@dataclass(slots=True)
class PairingCode:
    """Shown once. The code works for one agent."""

    code: str
    expires_at: datetime


@dataclass(slots=True)
class Project:
    id: str
    name: str
    description: str | None
    max_concurrent_sessions: int | None
    created_at: datetime
    archived_at: datetime | None


@dataclass(slots=True)
class RefreshRequest:
    # For clients without cookies. Browsers send it as a cookie.
    refresh_token: str | None = None


@dataclass(slots=True)
class RegisterRequest:
    email: str
    password: str
    display_name: str
    # Needed only for the first account of an installation.
    setup_token: str | None = None
    # Needed when registration is by invitation.
    invitation_token: str | None = None
    # Names the organization created for the account when it joins by itself.
    organization_name: str | None = None


@dataclass(slots=True)
class Reservation:
    id: str
    project_id: str
    created_by: str
    node_id: str
    avd_name: str | None
    starts_at: datetime
    ends_at: datetime
    note: str | None
    # Upcoming, Active, Ended or Cancelled.
    status: str
    created_at: datetime


@dataclass(slots=True)
class ResetPasswordRequest:
    token: str
    new_password: str


@dataclass(slots=True)
class SaveProjectRequest:
    name: str
    description: str | None = None
    max_concurrent_sessions: int | None = None
    archived: bool = False


@dataclass(slots=True)
class SaveTemplateRequest:
    """A named, versioned way to start a session. Saving again under the same name adds a version; versions never
    change, so `checkout@3` always means the same thing.
    """

    # An environment from the catalogue, or `android`.
    environment_id: str
    description: str | None = None
    # The emulator image, for Android templates.
    avd_name: str | None = None
    mode: str | None = None
    timeout_minutes: int | None = None
    cpu: float | None = None
    memory_mb: int | None = None
    record_video: bool = False
    capture_network: bool = False
    network_profile: str | None = None
    settings: SessionSettings | None = None


@dataclass(slots=True)
class SecretLink:
    """Contains a secret. Shown once, to the person who created it."""

    url: str
    expires_at: datetime
    emailed: bool


@dataclass(slots=True)
class SessionConfiguration:
    """What the session ran with, kept to start a comparable one later. The same image, settings and resources make
    a run comparable, not identical: page content, timing and the host's load still differ.
    """

    # The container image, including its version. Null for Android.
    image: str | None
    timeout_minutes: int
    # The template and version it was started from, e.g. `checkout@3`.
    template: str | None
    settings: SessionSettings | None
    # The version of the node agent that started it.
    agent_version: str | None
    # Operating system and architecture of that node.
    node_system: str | None


@dataclass(slots=True)
class SessionConnection:
    """How to watch a running session. The ticket expires after a few minutes."""

    viewer_path: str
    viewer_password: str
    expires_at: datetime


@dataclass(slots=True)
class Session:
    id: str
    environment_id: str
    browser: str
    browser_version: str
    mode: str
    state: str
    node_id: str | None
    node_name: str | None
    cpu: float
    memory_mb: int
    created_at: datetime
    expires_at: datetime
    ready_at: datetime | None
    ended_at: datetime | None
    cleanup_state: str
    failure_reason: str | None
    engine: str = "Selenium"
    record_video: bool = False
    test_run_id: str | None = None
    test_name: str | None = None
    tags: list[str] | None = None
    android: AndroidSessionInfo | None = None
    project_id: str | None = None
    owner_user_id: str | None = None
    is_warm: bool = False
    capture_network: bool = False
    network_profile: str | None = None
    can_control: bool = False
    configuration: SessionConfiguration | None = None


@dataclass(slots=True)
class SessionEvent:
    at: datetime
    type: str
    message: str


@dataclass(slots=True)
class SessionSettings:
    """How a session's browser is set up, apart from its version and resources. Every value is optional."""

    # Pixels. Selenium environments only; Playwright tests set their own viewport.
    screen_width: int | None = None
    # Pixels.
    screen_height: int | None = None
    # Language tag such as `de-DE`. Chrome and Edge with WebDriver only.
    locale: str | None = None
    # IANA name such as `Europe/Berlin`.
    time_zone: str | None = None
    # Display variables of the browser image: `SE_SCREEN_DEPTH` and `SE_SCREEN_DPI`.
    variables: dict[str, str] | None = None


@dataclass(slots=True)
class SetMemberProjectsRequest:
    project_ids: list[str]


@dataclass(slots=True)
class SetNetworkProfileRequest:
    # A name from NetworkProfiles, or null for the real connection.
    profile: str | None


@dataclass(slots=True)
class SetUserStatusRequest:
    status: str


@dataclass(slots=True)
class SignInResponse:
    """Tokens are included only for clients that ask for them with `?tokens=true`. Browsers receive HttpOnly
    cookies and see only the times.
    """

    user: User
    access_expires_at: datetime
    refresh_expires_at: datetime
    access_token: str | None = None
    refresh_token: str | None = None


@dataclass(slots=True)
class SystemInfo:
    name: str
    version: str
    environment: str
    server_time: datetime


@dataclass(slots=True)
class Template:
    name: str
    version: int
    # "organization", or "extension:&lt;id&gt;" for read-only templates of the installation.
    source: str
    definition: SaveTemplateRequest
    created_at: datetime | None
    created_by: str | None


@dataclass(slots=True)
class TestComparisonItem:
    suite: str
    name: str
    # Null if the test was not in the base run.
    base_outcome: str | None
    # Null if the test was not in the head run.
    head_outcome: str | None
    base_duration_ms: float | None
    head_duration_ms: float | None
    category: str | None
    message: str | None
    session_id: str | None


@dataclass(slots=True)
class TestReport:
    id: str
    format: str
    file_name: str | None
    imported_at: datetime
    counts: TestResultCounts


@dataclass(slots=True)
class TestResultCounts:
    """Counts from imported reports. A run without any import has none: CrossLab never guesses them."""

    total: int
    passed: int
    failed: int
    skipped: int
    other: int
    duration_ms: float


@dataclass(slots=True)
class TestResult:
    id: str
    suite: str
    name: str
    # Passed, Failed, Skipped or Other (for example inconclusive or not run), as the report says.
    outcome: str
    duration_ms: float | None
    # For failures: a guess from the error text, to group them. See the documentation.
    category: str | None
    message: str | None
    details: str | None
    # The session the test used, if the report names it or exactly one session has the test's name.
    session_id: str | None


@dataclass(slots=True)
class TestResultPage:
    total: int
    items: list[TestResult]


@dataclass(slots=True)
class TestRunComparison:
    """What changed between two runs that both have imported results."""

    base: TestRun
    head: TestRun
    new_failures: list[TestComparisonItem]
    still_failing: list[TestComparisonItem]
    fixed: list[TestComparisonItem]
    added: list[TestComparisonItem]
    removed: list[TestComparisonItem]
    unchanged: int


@dataclass(slots=True)
class TestRunDetail:
    run: TestRun
    sessions: list[Session]
    reports: list[TestReport] | None = None


@dataclass(slots=True)
class TestRun:
    id: str
    name: str
    branch: str | None
    commit_sha: str | None
    external_id: str | None
    tags: list[str]
    status: str
    summary: str | None
    started_at: datetime
    ended_at: datetime | None
    total_sessions: int
    completed_sessions: int
    failed_sessions: int
    active_sessions: int
    project_id: str | None = None
    results: TestResultCounts | None = None


@dataclass(slots=True)
class TransferOwnershipRequest:
    user_id: str


@dataclass(slots=True)
class UpdateNodeRequest:
    # Null leaves CPU and memory as the only limits.
    max_sessions: int | None = None
    # Lets other organizations run sessions here. Only an administrator of the installation may change it.
    is_shared: bool | None = None


@dataclass(slots=True)
class UpdateOrganizationRequest:
    name: str
    max_concurrent_sessions: int | None = None
    retention_days: int | None = None
    warm_pool: list[str] | None = None


@dataclass(slots=True)
class UpdateProfileRequest:
    display_name: str | None = None
    default_organization_id: str | None = None


@dataclass(slots=True)
class User:
    id: str
    email: str
    display_name: str
    status: str
    is_platform_admin: bool
    created_at: datetime
    last_login_at: datetime | None
