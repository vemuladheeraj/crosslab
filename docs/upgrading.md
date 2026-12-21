# Upgrading

An upgrade takes about a minute. During it the API is down and running sessions end, so choose a quiet time. Uploaded evidence, accounts, keys, paired nodes
and settings stay.

```powershell
crosslab upgrade
```

Run it in the installation's folder with the version of `crosslab` that you want to install. In a checkout, update the source with `git pull` first. The
command:

1. shows the change and asks for your agreement (`--yes` skips the question)
2. backs up the database and the evidence
3. adds secrets that the new version needs, and never replaces existing ones
4. updates the Compose files and keeps your old ones as `*.previous`
5. builds or downloads the images and starts them; the API then changes the database
6. waits until the new version answers

Then run `crosslab doctor`, and [upgrade the other nodes](#nodes).

## Go back

Database changes only go forward. To return to the old version, restore the backup that the upgrade made, with the old version of the command:

```powershell
crosslab restore <backup> --version <old version>
```

In a checkout, check out the old source first and leave `--version` away. Whatever happened after the backup is lost.

## Nodes

Upgrade the control plane first, then the nodes. A node works with a control plane of the same or a newer version with the same major version (before 1.0:
one minor version apart). Features that the older agent does not know, such as screen settings, are used only on newer nodes. The **Nodes** page shows
each agent's version, and **Diagnostics** warns about old ones.

Drain the node, wait until its sessions end, replace the program or image, and resume it. It keeps its identity in its state folder.

## Backups

```powershell
crosslab backup --out D:/backups
```

A backup holds a dump of the database, the evidence files and a manifest with the dump's checksum. `crosslab restore <backup>` checks it, restores it into a
second database, and exchanges the two only when that worked.

Backups do not contain `deploy/secrets/`. Keep a copy of it elsewhere, because encrypted evidence cannot be read without `artifact_key`. Try a restore once
before you need it. The scripts `scripts/backup.ps1` and `scripts/restore.ps1` do the same without the command.

## From 0.1 to 0.2

- New tables for templates and test results are added at the first start. No data changes.
- `crosslab` has more exit codes: wrong usage is now 2 (was 1), an unreachable server 6 (was 1), a reached limit 7 (was 1).
- With `--json`, errors are JSON on standard error.
- An installation from before `crosslab setup` keeps its `.env`. Upgrade it with `docker compose up -d --build`, as before.
