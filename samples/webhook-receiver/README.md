# Webhook receiver

An [extension](../../docs/extensions.md) in two parts: `acme.run-notifier.json` tells CrossLab what to send, and `receiver.mjs` receives it, checks the
signature and prints it. The manifest also adds a template named `small-screen`.

You need Node.js 20 or newer, and access to the computer that runs CrossLab.

1. Choose a secret of 16 characters or more and start the receiver:

   ```powershell
   $env:CROSSLAB_WEBHOOK_SECRET = "<your secret>"
   ```

   ```powershell
   node samples/webhook-receiver/receiver.mjs
   ```

2. [Install the manifest](../../docs/extensions.md#install) with the same secret. The address in it is for a receiver on the same computer as Docker Desktop;
   it uses `http`, so set `Extensions__AllowHttpWebhooks: "true"` too.
3. Create and complete a test run. The receiver prints `run.completed` with the run's ID and status.

If nothing arrives, look at `docker compose logs api` for "did not accept", and at the **Diagnostics** page for a rejected manifest. An answer of 401 means that
the secrets differ or the computers' clocks are more than five minutes apart.
