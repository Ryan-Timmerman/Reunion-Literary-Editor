namespace ReunionLiterary.Data.Access;

/// <summary>What an account operation did: it worked, or why not, in words safe to show (no secrets, never a password).</summary>
public sealed record AccountResult(bool Succeeded, IReadOnlyList<string> Errors)
{
    public static AccountResult Ok { get; } = new(true, []);

    public static AccountResult Fail(params string[] errors) => new(false, errors);
}

/// <summary>An account as an administrator lists it.</summary>
public sealed record AccountInfo(Guid Id, string UserName, string DisplayName, bool IsAdmin, bool IsDisabled, DateTime CreatedAt);

/// <summary>
/// Managing sign-in accounts (W-02.6). Only the web host has accounts, so only it registers one; the shared UI offers the user
/// pages when it finds one. Every operation is for administrators.
/// </summary>
public interface IAccountManager
{
    Task<IReadOnlyList<AccountInfo>> ListAsync(CancellationToken ct = default);

    /// <summary>Disables an account or enables it again; its sessions end.</summary>
    Task<AccountResult> SetDisabledAsync(Guid userId, bool disabled, CancellationToken ct = default);

    /// <summary>Makes an account an administrator, or takes that away (never from the last one).</summary>
    Task<AccountResult> SetAdminAsync(Guid userId, bool isAdmin, CancellationToken ct = default);

    /// <summary>Removes an account that owns no universe.</summary>
    Task<AccountResult> RemoveAsync(Guid userId, CancellationToken ct = default);
}
