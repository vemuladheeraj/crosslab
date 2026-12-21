namespace CrossLab.Cli;

internal sealed partial class CliApp
{
    private const string Help = """
        crosslab: run browser and Android sessions on a CrossLab server.

        Install and look after CrossLab on this computer
          setup [--profile local|single-node|multi-node|production] [--domain <name>] [--internal-tls]
                [--directory <folder>] [--stack <name>] [--port <n>] [--https-port <n>] [--email <address>]
                [--password-stdin] [--dry-run] [--no-start] [--yes]
                                       Checks the computer, writes settings and secrets, starts CrossLab and
                                       creates the first account. Never deletes data. Run it again to repair.
          doctor [--directory <folder>]
                                       Finds problems on this computer, the connection and the server's nodes.
          upgrade [--out <folder>] [--yes] | backup [--out <folder>] | restore <backup> [--yes] [--version <v>]
          support-bundle [--out <file>]
                                       Versions, node states and failures for a bug report, without secrets.

        Sign in
          login --url <server> [--email <address>] [--password-stdin | --api-key-stdin] [--ca-certificate <file>]
                                       Without --email, asks for an API key.
          logout                       Forgets the saved credential and ends a password sign-in.
          whoami                       Shows the account, organization and permissions in use.
          orgs [list] | orgs use <name|id> | orgs create <name>
          projects [list] | projects use <name|id|none> | projects create <name> [--description <text>] [--limit <n>]
          config [show] | config set url|ca-certificate|organization|project <value>

        Fleet
          status                       Sessions, nodes and devices at a glance.
          envs                         Browsers and engines that sessions can use.
          nodes [list] | nodes show <id> | nodes diagnose | nodes drain <id> | nodes resume <id>
          nodes pair                   Prints a one-time code for a new node.
          devices                      Android emulators and who uses them.
          reservations [list] | reservations cancel <id>
          reservations create --node <id> [--avd <name>] [--from <time>] [--hours <n>] [--note <text>]

        Sessions
          sessions [list] [--state <state>] [--engine <engine>] [--run <id>] [--limit <n>]
          sessions create <environment> [--mode Automated|Manual] [--avd <name>] [--name <test>] [--tag <tag>]...
                          [--network slow-3g|fast-3g|slow-4g|offline] [--capture-network] [--record-video]
                          [--screen 1600x900] [--locale de-DE] [--time-zone Europe/Berlin]
                          [--timeout <minutes>] [--run <id>] [--wait] [--wait-timeout <seconds>]
          sessions create --template <name|name@version> [the same options]
          sessions show <id> | sessions wait <id> [--timeout <seconds>] | sessions stop <id> | sessions events <id>
          exec [<environment>] [the options of sessions create] [--results <report>]... [--evidence <folder>]
               [--run <id> | --run-name <name>] -- <command>
                                       Runs your tests with a session: opens a run, starts the session, sets
                                       CROSSLAB_WEBDRIVER_URL (also SELENIUM_REMOTE_URL), CROSSLAB_PLAYWRIGHT_URL,
                                       CROSSLAB_PLAYWRIGHT_TOKEN (send it as Bearer token), CROSSLAB_SESSION and CROSSLAB_RUN for the command, then collects the
                                       evidence, imports the reports and closes the run. Without an environment,
                                       your tests start their own sessions. Ends with the command's exit code.
          templates [list] | templates show <name> | templates save <name> --file <json> | templates delete <name>
          artifacts <session> | artifacts download <session> [<artifact>] [--out <folder>]

        Test runs and keys
          runs [list] [--status <s>] [--branch <b>] [--search <text>] | runs show <id>
          runs create <name> [--branch <b>] [--commit <sha>] [--tag <t>]...
          runs complete <id> [--status Completed|Failed|Aborted] [--summary <text>]
          runs import <id> <report>... [--format junit|nunit|trx|playwright]
          runs results <id> [--outcome Failed] [--category <c>] [--search <text>] | runs compare <earlier> <later>
          keys [list] | keys create <name> --scope <scope>... [--project <id>] [--days <n>] | keys revoke <id>

        Everywhere
          --json                       Machine-readable output, for problems too.
          --url <server>               Overrides the saved server.
          version [--check]            Shows this version; with --check also the server's and the latest release.
          completion powershell|bash|zsh|fish

        In CI, set CROSSLAB_URL and CROSSLAB_API_KEY instead of logging in. CROSSLAB_PROJECT and
        CROSSLAB_ORGANIZATION choose a project and organization; CROSSLAB_CA_CERTIFICATE names a private
        certificate authority; CROSSLAB_CONFIG_DIR moves the saved login.
        Exit codes: 0 done, 1 failed, 2 usage, 3 sign-in needed, 4 not allowed, 5 not found,
        6 server not reachable, 7 a limit is reached, 130 cancelled.

        """;
}
