namespace JetQueries.Sdk;

/// <summary>
/// Optional feature of an <see cref="IDatabaseConnection"/>: tells whether the connection to the server is gone (the
/// network or VPN dropped, the server restarted, the session was ended), so that the host stops using it, says so and
/// opens another one. Without it a failed statement is taken for an ordinary error. Must not talk to the server.
/// </summary>
/// <remarks>Preview contract: may change until SDK 1.0.</remarks>
public interface IConnectionLossDetector
{
    /// <summary>Whether the connection can no longer be used.</summary>
    /// <param name="exception">What the last call on the connection failed with; <see langword="null"/> to judge by the connection alone.</param>
    bool IsConnectionLost(Exception? exception);
}
