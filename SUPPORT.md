# Support

CrossLab is maintained by volunteers. There is no guaranteed response time and no paid support.

## Look first

1. Run `crosslab doctor`. It explains most installation problems.
2. Read [troubleshooting](docs/troubleshooting.md) and the [questions and answers](docs/faq.md).
3. Search the [issues](https://github.com/vemuladheeraj/crosslab/issues).

## Where to ask

| You have | Use |
| --- | --- |
| A question, an idea, or something to show | [Discussions](https://github.com/vemuladheeraj/crosslab/discussions), if they are turned on; otherwise an issue |
| Something that does not work | An issue with the bug or installation template |
| A wrong or missing explanation | An issue with the documentation template |
| A security problem | **Not an issue.** Follow [SECURITY.md](SECURITY.md). |

In Discussions, use *Q&A* for questions and mark the answer that helped, *Ideas* for suggestions before they become an issue, and *Show and tell* for
extensions and setups.

## What to include

- the output of `crosslab version --check`, and the system and Docker version
- what you did, what you expected, and what happened
- the `failureReason` of a session, or the output of `crosslab doctor`

`crosslab support-bundle` collects much of this without secrets. Read it before you attach it, because names of nodes and projects are in it.

**Never post** passwords, API keys, session addresses, `.env`, anything from `deploy/secrets/`, or evidence from private applications. If a key got out, revoke
it at once with `crosslab keys revoke <id>`.
