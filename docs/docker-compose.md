# Docker Compose guide

```powershell
docker compose up -d --build     # postgres, api, dashboard, node agent
docker compose ps
docker compose logs -f api node-agent
docker compose down              # keeps the database and artifacts
docker compose down -v           # deletes them too
```

Dashboard: http://localhost:8080 · API: http://localhost:5080

Stop your sessions before `down`. Session containers are not Compose services: any left over end at their expiry and are removed when the agent next starts. To see them: `docker ps -a --filter label=crosslab.managed=true`.

## Settings (`.env`)

Copy `.env.example` to `.env`. `POSTGRES_PORT` changes the database's host port (useful if a local PostgreSQL already owns 5432). `CROSSLAB_ALLOWED_HOSTS` lists the host names the API answers to; requests for any other name get `400`.

## The node agent and the Docker socket

The `node-agent` service mounts `/var/run/docker.sock` and runs as root so that it can create session containers. That is control of the Docker host. Run the stack only where you accept that. Browser containers never get the socket. To run without browser sessions, start only the other services: `docker compose up -d postgres api dashboard`.

## Volumes and networks

| Name | Holds |
|---|---|
| `postgres-data` | Database |
| `artifacts` | Screenshots, logs, videos and traces (`Artifacts__Directory`) |
| `agent-state` | Node id and secret |
| `crosslab-net-<session>` | One network per session, created and removed by the agent |
