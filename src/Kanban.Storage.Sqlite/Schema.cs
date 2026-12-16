namespace Kanban.Storage.Sqlite;
internal static class Schema {
    internal const string Initial = """
CREATE TABLE Installation(Id INTEGER PRIMARY KEY CHECK(Id=1), Generation TEXT NOT NULL, ChangeSequence INTEGER NOT NULL DEFAULT 0, ClockFloor INTEGER NOT NULL);
CREATE TABLE Identities(Id TEXT PRIMARY KEY, Issuer TEXT, Subject TEXT, Enabled INTEGER NOT NULL CHECK(Enabled IN (0,1)), Revision INTEGER NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IdentitySubject ON Identities(Issuer,Subject) WHERE Subject IS NOT NULL;
CREATE TABLE Boards(Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Revision INTEGER NOT NULL DEFAULT 1);
CREATE TABLE Columns(Id TEXT PRIMARY KEY, BoardId TEXT NOT NULL REFERENCES Boards(Id), Name TEXT NOT NULL, Kind TEXT NOT NULL CHECK(Kind IN ('Ready','Intermediate','Done')), Revision INTEGER NOT NULL DEFAULT 1, OrderRevision INTEGER NOT NULL DEFAULT 1, UNIQUE(Id,BoardId));
CREATE UNIQUE INDEX OneReady ON Columns(BoardId) WHERE Kind='Ready';
CREATE UNIQUE INDEX OneDone ON Columns(BoardId) WHERE Kind='Done';
CREATE TABLE BoardGrants(PrincipalId TEXT NOT NULL REFERENCES Identities(Id), BoardId TEXT NOT NULL REFERENCES Boards(Id), Role INTEGER NOT NULL CHECK(Role BETWEEN 1 AND 2), AllColumns INTEGER NOT NULL CHECK(AllColumns IN (0,1)), Revision INTEGER NOT NULL DEFAULT 1, PRIMARY KEY(PrincipalId,BoardId));
CREATE TABLE ColumnGrants(PrincipalId TEXT NOT NULL, BoardId TEXT NOT NULL, ColumnId TEXT NOT NULL, PRIMARY KEY(PrincipalId,BoardId,ColumnId), FOREIGN KEY(PrincipalId,BoardId) REFERENCES BoardGrants(PrincipalId,BoardId) ON DELETE CASCADE, FOREIGN KEY(ColumnId,BoardId) REFERENCES Columns(Id,BoardId));
CREATE TABLE Cards(Id TEXT PRIMARY KEY, BoardId TEXT NOT NULL, ColumnId TEXT NOT NULL, Title TEXT NOT NULL CHECK(length(Title) BETWEEN 1 AND 200), Description TEXT, Deleted INTEGER NOT NULL DEFAULT 0 CHECK(Deleted IN (0,1)), ContentRevision INTEGER NOT NULL DEFAULT 1, MetadataRevision INTEGER NOT NULL DEFAULT 1, Rank INTEGER NOT NULL, ChangedAt INTEGER NOT NULL, FOREIGN KEY(ColumnId,BoardId) REFERENCES Columns(Id,BoardId));
CREATE INDEX CardPriority ON Cards(ColumnId,Deleted,Rank,Id);
CREATE TABLE Tags(Name TEXT PRIMARY KEY);
CREATE TABLE CardTags(CardId TEXT NOT NULL REFERENCES Cards(Id), Tag TEXT NOT NULL REFERENCES Tags(Name), PRIMARY KEY(CardId,Tag));
CREATE INDEX TagRouting ON CardTags(Tag,CardId);
CREATE TABLE Sessions(InstanceId TEXT PRIMARY KEY, PrincipalId TEXT NOT NULL REFERENCES Identities(Id), NormalizedName TEXT NOT NULL, DisplayName TEXT NOT NULL, HandleHash BLOB NOT NULL UNIQUE, DefaultTags TEXT NOT NULL DEFAULT '[]', LastActivity INTEGER NOT NULL, Status TEXT NOT NULL CHECK(Status IN ('Active','Ended','Expired')), UNIQUE(InstanceId,PrincipalId,NormalizedName));
CREATE UNIQUE INDEX ActiveWorkerName ON Sessions(PrincipalId,NormalizedName) WHERE Status='Active';
CREATE TABLE Claims(Id TEXT PRIMARY KEY, CardId TEXT NOT NULL REFERENCES Cards(Id), SessionInstanceId TEXT NOT NULL, PrincipalId TEXT NOT NULL, NormalizedName TEXT NOT NULL, ExpiresAt INTEGER NOT NULL, LeaseRevision INTEGER NOT NULL DEFAULT 1, Status TEXT NOT NULL CHECK(Status IN ('Live','Released','Finished','Recovered','Expired')), FOREIGN KEY(SessionInstanceId,PrincipalId,NormalizedName) REFERENCES Sessions(InstanceId,PrincipalId,NormalizedName));
CREATE UNIQUE INDEX LiveCardClaim ON Claims(CardId) WHERE Status='Live';
CREATE UNIQUE INDEX WorkerCapacity ON Claims(PrincipalId,NormalizedName) WHERE Status='Live';
CREATE INDEX ClaimAvailability ON Claims(CardId,Status,ExpiresAt);
CREATE TABLE OperationResults(Scope TEXT NOT NULL, Nonce TEXT NOT NULL, InputHash TEXT NOT NULL, Result TEXT NOT NULL, Access TEXT NOT NULL, RetainUntil INTEGER NOT NULL, PRIMARY KEY(Scope,Nonce));
CREATE INDEX ResultCleanup ON OperationResults(RetainUntil);
CREATE TABLE EnvelopeKeys(KeyId TEXT PRIMARY KEY, LastIssuedDeadline INTEGER NOT NULL);
CREATE TABLE History(Ordinal INTEGER PRIMARY KEY AUTOINCREMENT, Generation TEXT NOT NULL, ChangeNumber INTEGER NOT NULL, EventIndex INTEGER NOT NULL, BoardId TEXT NOT NULL REFERENCES Boards(Id), ResourceId TEXT NOT NULL, ActorId TEXT NOT NULL, EventType TEXT NOT NULL, Reason TEXT, At INTEGER NOT NULL, UNIQUE(Generation,ChangeNumber,EventIndex));
CREATE INDEX HistoryPage ON History(BoardId,ChangeNumber DESC,EventIndex DESC);
CREATE TABLE Audit(Generation TEXT NOT NULL, ChangeNumber INTEGER NOT NULL, EventIndex INTEGER NOT NULL, ActorId TEXT NOT NULL, EventType TEXT NOT NULL, Reason TEXT, At INTEGER NOT NULL, PRIMARY KEY(Generation,ChangeNumber,EventIndex));
CREATE TRIGGER HistoryNoUpdate BEFORE UPDATE ON History BEGIN SELECT RAISE(ABORT,'immutable history'); END;
CREATE TRIGGER HistoryNoDelete BEFORE DELETE ON History BEGIN SELECT RAISE(ABORT,'immutable history'); END;
CREATE TRIGGER AuditNoUpdate BEFORE UPDATE ON Audit BEGIN SELECT RAISE(ABORT,'immutable audit'); END;
CREATE TRIGGER AuditNoDelete BEFORE DELETE ON Audit BEGIN SELECT RAISE(ABORT,'immutable audit'); END;
CREATE TRIGGER ResultNoUpdate BEFORE UPDATE ON OperationResults BEGIN SELECT RAISE(ABORT,'immutable result'); END;
CREATE TRIGGER ResultRetention BEFORE DELETE ON OperationResults WHEN OLD.RetainUntil > (SELECT ClockFloor FROM Installation WHERE Id=1) BEGIN SELECT RAISE(ABORT,'result still retained'); END;
PRAGMA user_version=1;
""";
    // Defined separately for future gated upgrades. Initialize applies it only to
    // an empty disposable installation, never to an existing version-1 database.
    internal const string WorkerProcessing = """
ALTER TABLE Sessions ADD COLUMN IdleTimeoutMs INTEGER NOT NULL DEFAULT 86400000 CHECK(IdleTimeoutMs>0);
ALTER TABLE BoardGrants ADD COLUMN ClaimAllColumns INTEGER NOT NULL DEFAULT 1 CHECK(ClaimAllColumns IN (0,1));
ALTER TABLE BoardGrants ADD COLUMN DestinationAllColumns INTEGER NOT NULL DEFAULT 1 CHECK(DestinationAllColumns IN (0,1));
CREATE TABLE ClaimSourceGrants(PrincipalId TEXT NOT NULL, BoardId TEXT NOT NULL, ColumnId TEXT NOT NULL, PRIMARY KEY(PrincipalId,BoardId,ColumnId), FOREIGN KEY(PrincipalId,BoardId) REFERENCES BoardGrants(PrincipalId,BoardId) ON DELETE CASCADE, FOREIGN KEY(ColumnId,BoardId) REFERENCES Columns(Id,BoardId));
CREATE TABLE MoveDestinationGrants(PrincipalId TEXT NOT NULL, BoardId TEXT NOT NULL, ColumnId TEXT NOT NULL, PRIMARY KEY(PrincipalId,BoardId,ColumnId), FOREIGN KEY(PrincipalId,BoardId) REFERENCES BoardGrants(PrincipalId,BoardId) ON DELETE CASCADE, FOREIGN KEY(ColumnId,BoardId) REFERENCES Columns(Id,BoardId));
ALTER TABLE History ADD COLUMN WorkerName TEXT;
ALTER TABLE History ADD COLUMN SessionInstanceId TEXT;
ALTER TABLE Audit ADD COLUMN WorkerName TEXT;
ALTER TABLE Audit ADD COLUMN SessionInstanceId TEXT;
CREATE TABLE CardCompletions(Id TEXT PRIMARY KEY, CardId TEXT NOT NULL REFERENCES Cards(Id), PrincipalId TEXT NOT NULL REFERENCES Identities(Id), WorkerName TEXT NOT NULL, SessionInstanceId TEXT NOT NULL REFERENCES Sessions(InstanceId), Summary TEXT, Links TEXT NOT NULL, At INTEGER NOT NULL);
CREATE INDEX CompletionHistory ON CardCompletions(CardId,At);
CREATE TRIGGER CompletionNoUpdate BEFORE UPDATE ON CardCompletions BEGIN SELECT RAISE(ABORT,'immutable completion'); END;
CREATE TRIGGER CompletionNoDelete BEFORE DELETE ON CardCompletions BEGIN SELECT RAISE(ABORT,'immutable completion'); END;
PRAGMA user_version=2;
""";

    internal const string HumanSetup = """
CREATE TABLE OwnerSetup(Id INTEGER PRIMARY KEY CHECK(Id=1), BoardId TEXT NOT NULL REFERENCES Boards(Id));
PRAGMA user_version=3;
""";

}
