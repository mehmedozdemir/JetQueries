namespace JetQueries.Sdk;

/// <summary>
/// Optional feature of an <see cref="IDatabaseProvider"/>: writes a value as a literal of its SQL dialect, so that a
/// statement the host runs with parameters can be shown, copied or saved as a script that reads like the one that ran.
/// Only for showing: the host always runs statements with parameters. Without it the host writes plain ANSI literals.
/// </summary>
/// <remarks>Preview contract: may change until SDK 1.0.</remarks>
public interface ISqlLiteralScripting
{
    /// <summary>The value as a literal: <c>NULL</c>, a number, quoted text with its quotes doubled, a date, binary.</summary>
    /// <param name="value">A value as a reader returns it (string, number, bool, date and time types, Guid, byte[]), or <see langword="null"/>.</param>
    string Literal(object? value);
}
