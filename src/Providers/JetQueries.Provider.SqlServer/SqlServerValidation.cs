using System.Globalization;
using System.Text;
using JetQueries.Sdk;
using Microsoft.Data.SqlClient;

namespace JetQueries.Provider.SqlServer;

/// <summary>
/// Checks a batch the way SSMS's "Parse" and "Check" do, under <c>SET NOEXEC ON</c>: the server parses and compiles
/// it (wrong syntax, unknown columns of existing tables, undeclared variables) but runs nothing. Tables that do not
/// exist yet are not errors (deferred name resolution), as in SSMS.
/// </summary>
internal static class SqlServerValidation
{
    public static async Task<SqlValidationResult> ValidateAsync(SqlConnection connection, string sql, IReadOnlyList<QueryParameter> parameters, CancellationToken cancellationToken)
    {
        // A batch that switches NOEXEC (or PARSEONLY) itself could turn it off and run what follows.
        if (sql.Contains("NOEXEC", StringComparison.OrdinalIgnoreCase) || sql.Contains("PARSEONLY", StringComparison.OrdinalIgnoreCase))
        {
            return SqlValidationResult.NotChecked;
        }

        // Parameters are declared in the text, on its first line so that line numbers stay: values sent as
        // parameters would make SqlClient call sp_executesql, a procedure call that NOEXEC does not hold back.
        var text = parameters.Count == 0
            ? sql
            : "DECLARE " + string.Join(", ", parameters.Select(static p => "@" + p.Name + " sql_variant")) + "; " + sql;
        var database = connection.Database;
        await RunAsync(connection, "SET NOEXEC ON", cancellationToken).ConfigureAwait(false);
        try
        {
            var command = connection.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
#pragma warning disable CA2100 // Checking the user's SQL is this method's purpose; under NOEXEC it is not run.
                command.CommandText = text;
#pragma warning restore CA2100
                command.CommandTimeout = 60;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            return SqlValidationResult.Valid;
        }
        catch (SqlException ex) when (ex.Class > 10)
        {
            var issues = ex.Errors.Cast<SqlError>()
                .Where(static e => e.Class > 10)
                .Select(static e => new SqlValidationIssue(Describe(e), e.LineNumber > 0 ? e.LineNumber : null))
                .ToList();
            return new SqlValidationResult(true, issues);
        }
        finally
        {
            // Always back to normal, even when canceled: the window's next query must run.
            await RunAsync(connection, "SET NOEXEC OFF", CancellationToken.None).ConfigureAwait(false);
            if (!string.Equals(connection.Database, database, StringComparison.Ordinal))
            {
                await connection.ChangeDatabaseAsync(database, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static string Describe(SqlError error)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Msg {error.Number}, Level {error.Class}: ").Append(error.Message);
        return text.ToString();
    }

    private static async Task RunAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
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
