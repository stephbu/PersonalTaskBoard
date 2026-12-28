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

    internal const string OAuthSecurity = """
ALTER TABLE Identities ADD COLUMN Kind TEXT NOT NULL DEFAULT 'Human' CHECK(Kind IN ('Human','Agent'));
ALTER TABLE Identities ADD COLUMN DisplayName TEXT;
CREATE TABLE OAuthClients(Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Resource TEXT NOT NULL, PrincipalId TEXT NOT NULL REFERENCES Identities(Id), Confidential INTEGER NOT NULL CHECK(Confidential IN (0,1)), Redirects TEXT NOT NULL, Enabled INTEGER NOT NULL DEFAULT 1 CHECK(Enabled IN (0,1)), Revision INTEGER NOT NULL DEFAULT 1);
CREATE TABLE OAuthCredentials(Id TEXT PRIMARY KEY, ClientId TEXT NOT NULL REFERENCES OAuthClients(Id), SecretHash TEXT NOT NULL UNIQUE, CreatedAt INTEGER NOT NULL, Revoked INTEGER NOT NULL DEFAULT 0 CHECK(Revoked IN (0,1)), Revision INTEGER NOT NULL DEFAULT 1);
CREATE TABLE AccessTokens(Hash TEXT PRIMARY KEY, Generation TEXT NOT NULL, Issuer TEXT NOT NULL, Resource TEXT NOT NULL, PrincipalId TEXT NOT NULL REFERENCES Identities(Id), ClientId TEXT NOT NULL REFERENCES OAuthClients(Id), CredentialId TEXT REFERENCES OAuthCredentials(Id), GrantId TEXT, Scopes TEXT NOT NULL, ExpiresAt INTEGER NOT NULL, Revoked INTEGER NOT NULL DEFAULT 0 CHECK(Revoked IN (0,1)));
CREATE INDEX TokenExpiry ON AccessTokens(ExpiresAt);
CREATE TABLE OAuthPending(Hash TEXT PRIMARY KEY,Generation TEXT NOT NULL,ClientId TEXT NOT NULL REFERENCES OAuthClients(Id),RedirectUri TEXT NOT NULL,Resource TEXT NOT NULL,Scopes TEXT NOT NULL,Challenge TEXT NOT NULL,State TEXT NOT NULL,ExpiresAt INTEGER NOT NULL,HumanId TEXT REFERENCES Identities(Id),HumanSession TEXT,ReviewedBoards TEXT,ReviewHash TEXT,RefreshAllowed INTEGER NOT NULL DEFAULT 0 CHECK(RefreshAllowed IN (0,1)),Completed INTEGER NOT NULL DEFAULT 0 CHECK(Completed IN (0,1)));
CREATE INDEX PendingExpiry ON OAuthPending(ExpiresAt);
CREATE TABLE DelegatedGrants(Id TEXT PRIMARY KEY,Generation TEXT NOT NULL,ClientId TEXT NOT NULL REFERENCES OAuthClients(Id),PrincipalId TEXT NOT NULL REFERENCES Identities(Id),HumanId TEXT NOT NULL REFERENCES Identities(Id),Scopes TEXT NOT NULL,Boards TEXT NOT NULL,AllowRefresh INTEGER NOT NULL DEFAULT 0 CHECK(AllowRefresh IN (0,1)),Revoked INTEGER NOT NULL DEFAULT 0 CHECK(Revoked IN (0,1)),Revision INTEGER NOT NULL DEFAULT 1);
CREATE TABLE AuthorizationCodes(Hash TEXT PRIMARY KEY,Generation TEXT NOT NULL,ClientId TEXT NOT NULL REFERENCES OAuthClients(Id),RedirectUri TEXT NOT NULL,Resource TEXT NOT NULL,Challenge TEXT NOT NULL,GrantId TEXT NOT NULL REFERENCES DelegatedGrants(Id),ExpiresAt INTEGER NOT NULL,Consumed INTEGER NOT NULL DEFAULT 0 CHECK(Consumed IN (0,1)));
ALTER TABLE AccessTokens ADD COLUMN CodeHash TEXT REFERENCES AuthorizationCodes(Hash);
CREATE TABLE RefreshFamilies(Id TEXT PRIMARY KEY,Generation TEXT NOT NULL,ClientId TEXT NOT NULL REFERENCES OAuthClients(Id),GrantId TEXT NOT NULL REFERENCES DelegatedGrants(Id),IdleExpiresAt INTEGER NOT NULL,Revoked INTEGER NOT NULL DEFAULT 0 CHECK(Revoked IN (0,1)));
CREATE TABLE RefreshTokens(Hash TEXT PRIMARY KEY,FamilyId TEXT NOT NULL REFERENCES RefreshFamilies(Id),Scopes TEXT NOT NULL,Consumed INTEGER NOT NULL DEFAULT 0 CHECK(Consumed IN (0,1)));
ALTER TABLE AccessTokens ADD COLUMN FamilyId TEXT REFERENCES RefreshFamilies(Id);
PRAGMA user_version=4;
""";

    internal const string PreauthorizedClients = """
ALTER TABLE OAuthClients ADD COLUMN Preauthorized INTEGER NOT NULL DEFAULT 0 CHECK(Preauthorized IN (0,1));
ALTER TABLE OAuthClients ADD COLUMN OwnerId TEXT REFERENCES Identities(Id) CHECK(Preauthorized=0 OR OwnerId IS NOT NULL);
PRAGMA user_version=5;
""";

    internal const string BehaviorSettings = """
CREATE TABLE BehaviorSettings(Scope TEXT PRIMARY KEY, Mode TEXT NOT NULL CHECK(Mode IN ('inherit','disabled','value')), Hours REAL, Revision INTEGER NOT NULL CHECK(Revision>1),
 CHECK((Mode='value' AND Hours IS NOT NULL AND Hours>0 AND Hours<=87600) OR (Mode<>'value' AND Hours IS NULL)));
PRAGMA user_version=6;
""";
}
