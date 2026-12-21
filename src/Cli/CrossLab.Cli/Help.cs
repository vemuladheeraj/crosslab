namespace CrossLab.Cli;

internal sealed partial class CliApp
{
    private const string Help = """
        crosslab: run browser and Android sessions on a CrossLab server.

        Sign in
          login --url <server> [--email <address>] [--password-stdin | --api-key-stdin]
                                       Without --email, asks for an API key.
          logout                       Forgets the saved credential and ends a password sign-in.
          whoami                       Shows the account, organization and permissions in use.
          orgs [list] | orgs use <name|id>
          projects [list] | projects use <name|id|none>

        Fleet
          status                       Sessions, nodes and devices at a glance.
          envs                         Browsers and engines that sessions can use.
          nodes [list] | nodes show <id> | nodes diagnose
          devices                      Android emulators and who uses them.

        Sessions
          sessions [list] [--state <state>] [--engine <engine>] [--run <id>] [--limit <n>]
          sessions create <environment> [--mode Automated|Manual] [--avd <name>] [--name <test>] [--tag <tag>]...
                          [--network slow-3g|fast-3g|slow-4g|offline] [--capture-network] [--record-video]
                          [--timeout <minutes>] [--run <id>] [--wait] [--wait-timeout <seconds>]
          sessions show <id> | sessions wait <id> [--timeout <seconds>] | sessions stop <id> | sessions events <id>
          artifacts <session> | artifacts download <session> [<artifact>] [--out <folder>]

        Test runs and keys
          runs [list] | runs show <id> | runs create <name> [--branch <b>] [--commit <sha>] [--tag <t>]...
          runs complete <id> [--status Completed|Failed|Aborted] [--summary <text>]
          keys [list] | keys create <name> --scope <scope>... [--project <id>] [--days <n>] | keys revoke <id>

        Everywhere
          --json                       Machine-readable output.
          --url <server>               Overrides the saved server.

        In CI, set CROSSLAB_URL and CROSSLAB_API_KEY instead of logging in. CROSSLAB_PROJECT and
        CROSSLAB_ORGANIZATION choose a project and organization; CROSSLAB_CONFIG_DIR moves the saved login.
        Exit codes: 0 done, 1 failed, 2 usage, 3 sign-in needed, 4 not allowed, 5 not found.

        """;
}
