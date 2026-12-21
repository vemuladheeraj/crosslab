# Extensions

An extension is a JSON file that adds browsers, templates or event receivers to an installation. It contains no code. Whatever has to run, runs in your own
service: it receives events and answers over the [REST API](api.md). There is no marketplace.

## Example

[samples/webhook-receiver](../samples/webhook-receiver) contains a [manifest](../samples/webhook-receiver/acme.run-notifier.json) and a small receiver that
checks the events' signature.

| Field | Meaning |
| --- | --- |
| `manifestVersion` | `1` |
| `id` | Your name for it, such as `acme.run-notifier` |
| `version` | The extension's own version |
| `minCrossLab`, `maxCrossLab` | The first version it works with, and the first it no longer works with |
| `environments` | More browsers by ID, each with a pinned image that the nodes' `AllowedImagePrefixes` accept |
| `templates` | Read-only [templates](templates.md) for every organization |
| `webhooks` | A name, an address, and the events to send. With `organizationId`, only that organization's. |

## Install

Only the server's operator can. Put the manifests into a folder, for example `extensions/`, and add this `deploy/compose.extensions.yml`:

```yaml
services:
  api:
    volumes:
      - ./extensions:/etc/crosslab/extensions:ro
    environment:
      Extensions__Directory: /etc/crosslab/extensions
      # Needed for webhooks, 16 characters or more. The receiver uses the same.
      Extensions__Secrets__acme.run-notifier: ${ACME_WEBHOOK_SECRET}
```

Add the file to `COMPOSE_FILE` in `.env`, separated by a colon, and run `docker compose up -d api`. Manifests are read when the API starts.

An extension with a mistake, an unknown field, or a version that does not fit is left out as a whole. CrossLab and the other extensions keep running. The
reason is on the **Diagnostics** page and in `crosslab doctor`.

## Events

| Event | When |
| --- | --- |
| `session.ready`, `session.ended` | A session can be used, or is over |
| `artifact.created` | A file was saved as evidence |
| `run.completed`, `results.imported` | A run was closed, or a report imported |

The body has `id`, `type`, `at`, `organizationId`, `projectId` and `data` with IDs and states. It never contains credentials or file contents: load
those over the API with a key of your own.

**Check the signature.** `X-CrossLab-Signature` is `sha256=` and the HMAC-SHA256 of `<X-CrossLab-Timestamp>.<body>` with the secret. Refuse messages that are
older than five minutes.

**Answer quickly** with a `2xx` status. CrossLab tries three times in total, so the same `id` can arrive twice. Events wait only in memory: a restart or
a receiver that is down for long loses some. Read the API if you must not miss anything.

Addresses must use `https://`. For a receiver in the same private network, `Extensions__AllowHttpWebhooks=true` allows `http://`.
