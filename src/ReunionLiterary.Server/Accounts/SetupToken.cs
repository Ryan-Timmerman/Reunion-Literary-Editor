using System.Security.Cryptography;
using System.Text;

namespace ReunionLiterary.Server.Accounts;

/// <summary>
/// The one-time token that proves the person at the keyboard installed the server (W-02.1). Made at startup while there is no
/// account, written to the log, held in memory only, and gone once the first administrator exists.
/// </summary>
public sealed class SetupToken
{
    private readonly Lock _lock = new();
    private string? _token;

    /// <summary>Whether first-run setup is waiting for its token.</summary>
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _token is not null;
            }
        }
    }

    /// <summary>Makes a fresh token (replacing any) and returns it, for the log.</summary>
    public string Create()
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        lock (_lock)
        {
            _token = token;
        }

        return token;
    }

    /// <summary>Whether <paramref name="candidate"/> is the current token (compared in constant time).</summary>
    public bool Matches(string? candidate)
    {
        string? token;
        lock (_lock)
        {
            token = _token;
        }

        return token is not null && candidate is not null
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(candidate.Trim()));
    }

    /// <summary>Retires the token: setup is done.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _token = null;
        }
    }
}
