using YaacidNext.Core;

if (default(ConnectionState) != ConnectionState.Disconnected)
    throw new InvalidOperationException("Initial state must be disconnected.");
Console.WriteLine("Smoke test passed (initial state only).");
