# system-database

Everything database-related for PlantReport.

PlantReport uses two kinds of database:

| Database | Engine | Access | Purpose |
| --- | --- | --- | --- |
| Source databases (e.g. `CHTQ007`) | SQL Server | **Read-only** | Data written by Beijer Data Collector; read by Reports and the Data Explorer |
| Application database `plantreport.db` | SQLite, in `%ProgramData%\PlantReport` | Read/write | Users, settings, tamper-evident audit trail, license, saved Data Explorer connections |

## Files

| File | What it is |
| --- | --- |
| `app-database/schema.sql` | Schema of the SQLite application database. Embedded into the server and applied on every start (idempotent). |
| `seed-sample-db.sql` | Synthetic BDC-style `CHTQ007` database for development and tests. |
| `seed-large-schema.sql` | 55 databases, a 120-column table and a 1,000,000-row table for Data Explorer QA. |
| `create-readonly-login.sql` | Creates a least-privilege login (`db_datareader` + `db_denydatawriter`) for PlantReport. |
| `docker-compose.yml` | Development SQL Server 2022. |

## Local SQL Server

```bash
export MSSQL_SA_PASSWORD='<strong-password>'
docker compose -f system-database/docker-compose.yml up -d
SQLCMD="docker exec -i plantreport-mssql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P $MSSQL_SA_PASSWORD"
$SQLCMD -v DbName=CHTQ007 -i /seed/seed-sample-db.sql
$SQLCMD -i /seed/seed-large-schema.sql                       # optional, Data Explorer QA
$SQLCMD -v LoginName=plantreport_reader LoginPassword='<another-strong-password>' DbName=CHTQ007 -i /seed/create-readonly-login.sql
```
