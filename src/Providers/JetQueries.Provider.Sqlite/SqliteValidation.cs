using JetQueries.Provider.Sqlite.Language;
using JetQueries.Providers.Language;
using JetQueries.Sdk;
using Microsoft.Data.Sqlite;

namespace JetQueries.Provider.Sqlite;

/// <summary>
/// Checks a statement with <c>EXPLAIN</c>: SQLite compiles it (syntax, tables, columns) into its program and lists
/// that program instead of running it, for every kind of statement, DDL included.
/// </summary>
internal static class SqliteValidation
{
    public static async Task<SqlValidationResult> ValidateAsync(SqliteConnection connection, string sql, IReadOnlyList<QueryParameter> parameters, CancellationToken cancellationToken)
    {
        // An EXPLAIN of its own is only listed, never run.
        var explained = SqlStatementSplitter.FirstWord(sql, SqliteSyntax.Tokenizer.Tokenize(sql)) == "EXPLAIN";
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
#pragma warning disable CA2100 // Checking the user's SQL is this method's purpose; EXPLAIN does not run it.
            command.CommandText = explained ? sql : "EXPLAIN " + sql;
#pragma warning restore CA2100
            foreach (var parameter in parameters)
            {
                command.Parameters.AddWithValue("@" + parameter.Name, DBNull.Value);
            }

            try
            {
                var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await reader.DisposeAsync().ConfigureAwait(false);
                return SqlValidationResult.Valid;
            }
            catch (SqliteException ex)
            {
                return new SqlValidationResult(true, [new SqlValidationIssue(ex.Message)]);
            }
        }
    }
}
