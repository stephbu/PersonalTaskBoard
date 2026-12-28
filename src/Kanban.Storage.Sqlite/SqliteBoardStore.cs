using Kanban.Application;
using Microsoft.Data.Sqlite;
namespace Kanban.Storage.Sqlite;

public sealed class SqliteBoardStore {
    private readonly string connectionString;
    private readonly string? administrator;
    private readonly TimeProvider clock;
    public IBoardStore Transactions { get; }
    public SqliteBoardStore(string databasePath, string? administratorPrincipal, TimeProvider? timeProvider = null) {
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadWrite, ForeignKeys = true, Pooling = false, DefaultTimeout = 1 }.ToString();
        administrator = administratorPrincipal;
        clock = timeProvider ?? TimeProvider.System;
        Transactions = new Runner(this);
    }
    public void Initialize() {
        var path = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (!File.Exists(path)) {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            try { using var file = new FileStream(path, options); }
            catch (IOException) when (File.Exists(path)) { }
        }
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
            UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new InvalidOperationException("Database permissions must be restricted to the owner");
        var builder = new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadWriteCreate };
        using var connection = new SqliteConnection(builder.ToString()); connection.Open();
        using (var settings = connection.CreateCommand()) { settings.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;"; settings.ExecuteNonQuery(); }
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(command.ExecuteScalar());
        if (version == 0) {
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
            if (Convert.ToInt32(command.ExecuteScalar()) != 0) throw new InvalidOperationException("Refusing to initialize an unknown existing database");
            command.CommandText = Schema.Initial + Schema.WorkerProcessing + Schema.HumanSetup + Schema.OAuthSecurity + Schema.PreauthorizedClients + Schema.BehaviorSettings; command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO Installation(Id,Generation,ClockFloor) VALUES(1,$generation,$now)";
            command.Parameters.AddWithValue("$generation", Guid.NewGuid().ToString()); command.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeMilliseconds()); command.ExecuteNonQuery();
            if (administrator is not null) {
                command.Parameters.Clear(); command.CommandText = "INSERT INTO Identities(Id,Enabled) VALUES($id,1)";
                command.Parameters.AddWithValue("$id", administrator); command.ExecuteNonQuery();
            }
        } else if (version != 6) throw new InvalidOperationException("Unsupported schema; initialize only an empty database");
        transaction.Commit();
    }
    sealed class Runner(SqliteBoardStore owner) : IBoardStore {
        public async Task<T> TransactAsync<T>(Func<IBoardTransaction,T> action, CancellationToken cancellationToken = default) {
            for (var attempt = 0; ; attempt++) {
                cancellationToken.ThrowIfCancellationRequested();
                try {
                    // Microsoft.Data.Sqlite is synchronous. Each attempt owns an independent
                    // unpooled connection. BEGIN IMMEDIATE acquires the writer reservation
                    // before authorization/version reads; no in-memory synchronization.
                    return await Task.Run(() => {
                        using var connection = new SqliteConnection(owner.connectionString); connection.Open();
                        connection.CreateFunction<string?,string?,bool>("ptb_equal",(a,b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase),isDeterministic:true);
                        connection.CreateFunction<string?,string?,bool>("ptb_contains",(value,term)=>(value??"").Contains(term??"",StringComparison.OrdinalIgnoreCase),isDeterministic:true);
                        using (var settings = connection.CreateCommand()) { settings.CommandText = "PRAGMA synchronous=FULL;"; settings.ExecuteNonQuery(); }
                        using var transaction = connection.BeginTransaction(deferred: false);
                        using (var schema = connection.CreateCommand()) {
                            schema.Transaction=transaction;schema.CommandText="PRAGMA user_version";
                            if(Convert.ToInt32(schema.ExecuteScalar())!=6) throw new InvalidOperationException("Unsupported schema; initialize only an empty database");
                        }
                        var tx = new SqliteBoardTransaction(connection, transaction, owner.administrator, owner.clock.GetUtcNow());
                        cancellationToken.ThrowIfCancellationRequested();
                        var result = action(tx);
                        cancellationToken.ThrowIfCancellationRequested();
                        transaction.Commit();
                        return result;
                    }, cancellationToken);
                } catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) {
                    if (attempt >= 2) throw new StorageContentionException();
                    await Task.Delay(TimeSpan.FromMilliseconds(10 * (attempt + 1)), cancellationToken);
                }
            }
        }
    }
}
