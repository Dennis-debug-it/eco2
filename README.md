# Ecosys

Ecosys Finance: the financial management module of the Ecosys platform. See the [feature plan](Ecosys_Finance_Module_Plan.md).

| Folder | Contents |
|---|---|
| [`backend/`](backend/README.md) | ASP.NET Core API, EF Core, PostgreSQL. General ledger and posting engine. |
| [`docs/`](docs/decisions.md) | Design decisions taken in the code. |
| `deploy/` | Nginx configuration. |
| `docker-compose.yml` | Local stack: PostgreSQL, API and Nginx. |

The React front end is not started yet.

## Quick start

```bash
docker compose up -d --build
```

The API is then at http://localhost:8080. Health check: http://localhost:8080/health. Getting a development token and making a first posting is described in [backend/README.md](backend/README.md#try-it).
