using System.Data;
using System.Globalization;
using JetQueries.Provider.Oracle.Language;
using JetQueries.Sdk;
using Oracle.ManagedDataAccess.Client;

namespace JetQueries.Provider.Oracle;

/// <summary>
/// Checks a query or DML statement with <c>DBMS_SQL.PARSE</c>: the server parses and resolves it (syntax, tables,
/// columns, privileges) without running it, and tells where the error is. DDL is not checked: Oracle runs DDL as it
/// parses it. PL/SQL blocks and other statements are not checked either.
/// </summary>
internal static class OracleValidation
{
    private const string Block = """
        DECLARE
          c INTEGER := DBMS_SQL.OPEN_CURSOR;
        BEGIN
          :pos := -1;
          BEGIN
            DBMS_SQL.PARSE(c, :sql, DBMS_SQL.NATIVE);
          EXCEPTION WHEN OTHERS THEN
            :pos := DBMS_SQL.LAST_ERROR_POSITION;
            :msg := SQLERRM;
          END;
          DBMS_SQL.CLOSE_CURSOR(c);
        END;
        """;

    public static async Task<SqlValidationResult> ValidateAsync(OracleConnection connection, string sql, CancellationToken cancellationToken)
    {
        if (new PlLexer(sql).Next().Keyword is not (PlKeyword.Select or PlKeyword.With or PlKeyword.Insert or PlKeyword.Update or PlKeyword.Delete or PlKeyword.Merge))
        {
            return SqlValidationResult.NotChecked;
        }

        var statement = sql.TrimEnd().TrimEnd(';');
        var command = connection.CreateCommand();
        await using (command.ConfigureAwait(false))
        {
            command.CommandText = Block;
            command.BindByName = true;
            command.CommandTimeout = 60;
            var position = command.Parameters.Add("pos", OracleDbType.Int32, ParameterDirection.Output);
            command.Parameters.Add("sql", OracleDbType.Clob, statement, ParameterDirection.Input);
            var message = command.Parameters.Add("msg", OracleDbType.Varchar2, 4000, null, ParameterDirection.Output);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            if (message.Value is not global::Oracle.ManagedDataAccess.Types.OracleString { IsNull: false } text)
            {
                return SqlValidationResult.Valid;
            }

            var offset = Convert.ToInt32(position.Value.ToString(), CultureInfo.InvariantCulture);
            int? line = offset >= 0 ? statement.AsSpan(0, Math.Min(offset, statement.Length)).Count('\n') + 1 : null;
            return new SqlValidationResult(true, [new SqlValidationIssue(text.Value, line)]);
        }
    }
}
