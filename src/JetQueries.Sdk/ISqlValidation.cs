namespace JetQueries.Sdk;

/// <summary>
/// Optional feature of an <see cref="IDatabaseConnection"/>: checks SQL on the server without running it (SSMS's
/// "Parse"), so that misspelt columns and wrong syntax show before anything changes. The check must never run the
/// statement, change data or structure, or leave anything behind on the connection (settings, an aborted
/// transaction); a statement it cannot check safely is reported as not checked instead. The host sends one batch at
/// a time, as <see cref="IScriptSplitter"/> cuts the script, and serializes calls with the connection's queries.
/// </summary>
/// <remarks>Preview contract: may change until SDK 1.0.</remarks>
public interface ISqlValidation
{
    /// <summary>Checks one batch without running it.</summary>
    /// <param name="sql">The batch's text.</param>
    /// <param name="parameters">The batch's parameters, with null values (only their names matter to the check).</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Whether the server checked the batch, and what it found.</returns>
    Task<SqlValidationResult> ValidateAsync(string sql, IReadOnlyList<QueryParameter> parameters, CancellationToken cancellationToken);
}

/// <summary>What the server found in a batch.</summary>
/// <param name="Checked">
/// The server checked the batch; false when it could not be checked without running it (Oracle and PostgreSQL DDL),
/// in which case <paramref name="Issues"/> is empty.
/// </param>
/// <param name="Issues">The errors found; empty when the batch is valid.</param>
public sealed record SqlValidationResult(bool Checked, IReadOnlyList<SqlValidationIssue> Issues)
{
    /// <summary>The batch is valid.</summary>
    public static SqlValidationResult Valid { get; } = new(true, []);

    /// <summary>The batch could not be checked without running it.</summary>
    public static SqlValidationResult NotChecked { get; } = new(false, []);
}

/// <summary>An error the server found.</summary>
/// <param name="Message">The server's message.</param>
/// <param name="Line">One-based line in the batch the error refers to, if known.</param>
public sealed record SqlValidationIssue(string Message, int? Line = null);
