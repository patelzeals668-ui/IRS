-- PlantReport application database (SQLite, %ProgramData%\PlantReport\plantreport.db).
-- Embedded into PlantReport.Server and applied on every start; every statement must be idempotent.
-- The source SQL Server databases are never written.
CREATE TABLE IF NOT EXISTS Users (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    UserName TEXT NOT NULL UNIQUE COLLATE NOCASE,
    DisplayName TEXT NOT NULL,
    Role TEXT NOT NULL,
    PasswordHash TEXT NOT NULL,
    IsDisabled INTEGER NOT NULL DEFAULT 0,
    FailedLogins INTEGER NOT NULL DEFAULT 0,
    LockoutUntilUtc TEXT NULL,
    CreatedUtc TEXT NOT NULL,
    LastLoginUtc TEXT NULL
);
CREATE TABLE IF NOT EXISTS Settings (
    Key TEXT PRIMARY KEY,
    Value TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS AuditEvents (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    TsUtc TEXT NOT NULL,
    UserName TEXT NOT NULL,
    Action TEXT NOT NULL,
    Details TEXT NOT NULL,
    ClientIp TEXT NULL,
    PrevHash TEXT NOT NULL,
    Hash TEXT NOT NULL
);
CREATE TRIGGER IF NOT EXISTS AuditEvents_NoUpdate BEFORE UPDATE ON AuditEvents
BEGIN SELECT RAISE(ABORT, 'Audit events are append-only'); END;
CREATE TRIGGER IF NOT EXISTS AuditEvents_NoDelete BEFORE DELETE ON AuditEvents
BEGIN SELECT RAISE(ABORT, 'Audit events are append-only'); END;

-- Data Explorer: SQL Server connections saved per user. Passwords are encrypted with ASP.NET Core
-- Data Protection (AES-256-CBC + HMACSHA256) and never returned by the API.
CREATE TABLE IF NOT EXISTS ExplorerConnections (
    Id TEXT PRIMARY KEY,
    Owner TEXT NOT NULL COLLATE NOCASE,
    Name TEXT NOT NULL,
    Host TEXT NOT NULL,
    Port INTEGER NULL,
    DatabaseName TEXT NULL,
    AuthMode TEXT NOT NULL,
    UserName TEXT NULL,
    ProtectedPassword TEXT NULL,
    Encrypt INTEGER NOT NULL,
    TrustServerCertificate INTEGER NOT NULL,
    CreatedUtc TEXT NOT NULL,
    LastUsedUtc TEXT NULL
);
CREATE INDEX IF NOT EXISTS ExplorerConnections_Owner ON ExplorerConnections (Owner);
CREATE TABLE IF NOT EXISTS SharedSources (
    SourceId TEXT PRIMARY KEY REFERENCES ExplorerConnections(Id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS SourceTimeouts (
    SourceId TEXT PRIMARY KEY REFERENCES ExplorerConnections(Id) ON DELETE CASCADE,
    Seconds INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS SourceDefaults (
    Owner TEXT PRIMARY KEY COLLATE NOCASE,
    SourceId TEXT NOT NULL REFERENCES ExplorerConnections(Id) ON DELETE CASCADE
);
