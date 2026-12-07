using JetQueries.Provider.PostgreSql.Language;
using JetQueries.Providers.Language;
using JetQueries.Sdk;
using Npgsql;

namespace JetQueries.Provider.PostgreSql;

/// <summary>
/// Checks a statement with <c>EXPLAIN</c>, which plans it (syntax, tables, columns, types) without running it. Only
/// queries and DML can be explained; other statements (DDL, <c>EXPLAIN ANALYZE</c>, which would run) are not checked.
/// Inside an open transaction the check runs under a savepoint, so that an error does not abort the transaction.
/// </summary>
internal static class PostgreSqlValidation
{
    private const string Prefix = "EXPLAIN (COSTS OFF) ";
    private const string Savepoint = "jetqueries_check";

    private static readonly HashSet<string> Explainable = new(StringComparer.Ordinal) { "SELECT", "WITH", "INSERT", "UPDATE", "DELETE", "MERGE", "VALUES", "TABLE" };

    public static async Task<SqlValidationResult> ValidateAsync(NpgsqlConnection connection, string sql, IReadOnlyList<QueryParameter> parameters, CancellationToken cancellationToken)
    {
        if (!Explainable.Contains(SqlStatementSplitter.FirstWord(sql, PostgreSqlSyntax.Tokenizer.Tokenize(sql))))
        {
            return SqlValidationResult.NotChecked;
        }

        var savepoint = await TrySavepointAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
#pragma warning disable CA2100 // Checking the user's SQL is this method's purpose; EXPLAIN without ANALYZE does not run it.
                command.CommandText = Prefix + sql.TrimEnd().TrimEnd(';');
#pragma warning restore CA2100
                command.CommandTimeout = 60;
                foreach (var parameter in parameters)
                {
                    command.Parameters.Add(new NpgsqlParameter(parameter.Name, DBNull.Value));
                }

                var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await reader.DisposeAsync().ConfigureAwait(false);
            }

            return SqlValidationResult.Valid;
        }
        catch (PostgresException ex)
        {
            int? line = ex.Position > Prefix.Length ? sql.AsSpan(0, Math.Min(ex.Position - 1 - Prefix.Length, sql.Length)).Count('\n') + 1 : null;
            return new SqlValidationResult(true, [new SqlValidationIssue(ex.SqlState + ": " + ex.MessageText, line)]);
        }
        finally
        {
            if (savepoint)
            {
                await RunAsync(connection, $"ROLLBACK TO SAVEPOINT {Savepoint}; RELEASE SAVEPOINT {Savepoint}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // A savepoint inside a transaction; outside one the server refuses it (25P01) and none is needed.
    private static async Task<bool> TrySavepointAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await RunAsync(connection, "SAVEPOINT " + Savepoint, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.NoActiveSqlTransaction)
        {
            return false;
        }
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
#pragma warning disable CA2100 // Constant text.
            command.CommandText = sql;
#pragma warning restore CA2100
            command.CommandTimeout = 30;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
