using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Accounts;

/// <summary>
/// Making and changing accounts (W-01, W-02). Accounts exist only through first-run setup, a redeemed invite or an administrator
/// (W-01.2). The sign-in half is ASP.NET Core Identity's; the <c>Users</c> row, group memberships and the access that follows from
/// them are the data services'. The two live in separate contexts of one database, so a failure half way undoes the earlier half
/// by hand rather than in one transaction.
/// </summary>
public sealed class AccountService(
    UserManager<ReunionIdentityUser> users,
    InviteService invites,
    UserService userService,
    AdminService admin,
    SetupToken setupToken,
    ICurrentUser currentUser,
    TimeProvider clock) : IAccountManager
{
    /// <summary>
    /// One at a time per process: the checks "this isn't the last administrator" and "no account exists yet" read the accounts and
    /// then change them, so two at once could each pass (the server is one process).
    /// </summary>
    private static readonly SemaphoreSlim AdminGate = new(1, 1);

    /// <summary>Whether no account exists yet, so the server is waiting for first-run setup (W-02.1).</summary>
    public Task<bool> NeedsSetupAsync(CancellationToken ct = default) => users.Users.AnyAsync(ct).ContinueWith(t => !t.Result, ct, TaskContinuationOptions.None, TaskScheduler.Default);

    /// <summary>
    /// First-run setup (W-02.1): makes the first administrator if <paramref name="token"/> is the one printed to the log and there is
    /// still no account.
    /// </summary>
    public async Task<AccountResult> SetupAsync(string? token, string userName, string password, string displayName, CancellationToken ct = default)
    {
        if (!setupToken.Matches(token))
        {
            return AccountResult.Fail("That isn't the setup token. It is printed in the server's log when it starts.");
        }

        await AdminGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!await NeedsSetupAsync(ct).ConfigureAwait(false))
            {
                setupToken.Clear();
                return AccountResult.Fail("This server is already set up.");
            }

            var result = await CreateAccountAsync(userName, password, displayName, isAdmin: true, userId => userService.EnsureAsync(userId, displayName.Trim(), ct), ct).ConfigureAwait(false);
            if (result.Succeeded)
            {
                setupToken.Clear();
            }

            return result;
        }
        finally
        {
            AdminGate.Release();
        }
    }

    /// <summary>The invite a token belongs to, if it can still be used (to show its sign-up page).</summary>
    public Task<InviteInfo?> PeekAsync(string token, CancellationToken ct = default) => invites.PeekAsync(token, ct);

    /// <summary>
    /// Signs up with an invite (W-02.4): uses up the token, makes the account, and gives it the invite's groups. If making the account
    /// fails the token is given back, so a mistyped password doesn't burn the link.
    /// </summary>
    public async Task<AccountResult> RedeemInviteAsync(string token, string userName, string password, string displayName, CancellationToken ct = default)
    {
        var claimed = await invites.ClaimAsync(token, ct).ConfigureAwait(false);
        if (claimed is null || claimed.Kind != InviteKind.Invite)
        {
            if (claimed is not null)
            {
                await invites.ReleaseAsync(claimed.Id, ct).ConfigureAwait(false);
            }

            return AccountResult.Fail("This invite link doesn't work any more. Ask for a new one.");
        }

        // An invite is the authority of whoever made it: if they have since been disabled or removed, it no longer works.
        var creator = await users.FindByIdAsync(claimed.CreatedBy.ToString("D")).ConfigureAwait(false);
        if (creator is null || IsDisabled(creator, clock.GetUtcNow()))
        {
            await invites.ReleaseAsync(claimed.Id, ct).ConfigureAwait(false);
            return AccountResult.Fail("This invite link doesn't work any more. Ask for a new one.");
        }

        var result = await CreateAccountAsync(userName, password, displayName, isAdmin: false, userId => invites.CompleteInviteAsync(claimed, userId, displayName, creator.IsAdmin, ct), ct)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            await invites.ReleaseAsync(claimed.Id, ct).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Sets a new password with an administrator's reset link (W-02.5). The link is used up; every sign-in of the account ends.</summary>
    public async Task<AccountResult> RedeemResetAsync(string token, string newPassword, CancellationToken ct = default)
    {
        var claimed = await invites.ClaimAsync(token, ct).ConfigureAwait(false);
        if (claimed is null)
        {
            return AccountResult.Fail("This reset link doesn't work any more. Ask for a new one.");
        }

        var account = claimed.Kind == InviteKind.PasswordReset && claimed.TargetUserId is { } id
            ? await users.FindByIdAsync(id.ToString("D")).ConfigureAwait(false)
            : null;
        if (account is null)
        {
            await invites.ReleaseAsync(claimed.Id, ct).ConfigureAwait(false);
            return AccountResult.Fail("This reset link doesn't work any more. Ask for a new one.");
        }

        // A disabled account stays disabled: only an administrator enables it (W-02.6), never a link.
        if (IsDisabled(account, clock.GetUtcNow()))
        {
            return AccountResult.Fail("This reset link doesn't work any more. Ask for a new one.");
        }

        var identityToken = await users.GeneratePasswordResetTokenAsync(account).ConfigureAwait(false);
        var reset = await users.ResetPasswordAsync(account, identityToken, newPassword).ConfigureAwait(false);
        if (!reset.Succeeded)
        {
            await invites.ReleaseAsync(claimed.Id, ct).ConfigureAwait(false);
            return Describe(reset);
        }

        // A reset also lifts a lockout from too many wrong passwords.
        await users.SetLockoutEndDateAsync(account, null).ConfigureAwait(false);
        await users.ResetAccessFailedCountAsync(account).ConfigureAwait(false);
        await invites.MarkCompletedAsync(claimed.Id, account.Id, ct).ConfigureAwait(false);
        return AccountResult.Ok;
    }

    /// <summary>Every account with whether it administers or is disabled. Administrators only.</summary>
    public async Task<IReadOnlyList<AccountInfo>> ListAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        var now = clock.GetUtcNow();
        var rows = await users.Users.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        return [.. rows
            .Select(u => new AccountInfo(u.Id, u.UserName ?? string.Empty, u.DisplayName, u.IsAdmin, IsDisabled(u, now), u.CreatedAt))
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>
    /// Disables an account or enables it again (W-02.6): it can't sign in and its open sessions end, but its name stays on what it
    /// wrote. Not your own: that would leave no one to undo it.
    /// </summary>
    public async Task<AccountResult> SetDisabledAsync(Guid userId, bool disabled, CancellationToken ct = default)
    {
        RequireAdmin();
        if (userId == currentUser.UserId)
        {
            return AccountResult.Fail("You can't disable your own account.");
        }

        await AdminGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var account = await users.FindByIdAsync(userId.ToString("D")).ConfigureAwait(false);
            if (account is null)
            {
                return AccountResult.Fail("There is no such account.");
            }

            if (disabled && await WouldLeaveNoAdministratorAsync(account, ct).ConfigureAwait(false))
            {
                return AccountResult.Fail("There must be at least one administrator who can sign in.");
            }

            await users.SetLockoutEnabledAsync(account, true).ConfigureAwait(false);
            var result = await users.SetLockoutEndDateAsync(account, disabled ? DateTimeOffset.MaxValue : null).ConfigureAwait(false);
            if (result.Succeeded)
            {
                // A new security stamp ends the account's signed-in sessions at their next check.
                result = await users.UpdateSecurityStampAsync(account).ConfigureAwait(false);
            }

            if (result.Succeeded && disabled)
            {
                // A reset link or invite made before can't be used after (W-02.5).
                await invites.ExpireLinksOfAsync(userId, ct).ConfigureAwait(false);
                await admin.EndDesignSharesAsync(userId, ct).ConfigureAwait(false);
            }

            return result.Succeeded ? AccountResult.Ok : Describe(result);
        }
        finally
        {
            AdminGate.Release();
        }
    }

    /// <summary>Makes an account an administrator or takes that away. The last administrator who can sign in can't be demoted.</summary>
    public async Task<AccountResult> SetAdminAsync(Guid userId, bool isAdmin, CancellationToken ct = default)
    {
        RequireAdmin();
        await AdminGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var account = await users.FindByIdAsync(userId.ToString("D")).ConfigureAwait(false);
            if (account is null)
            {
                return AccountResult.Fail("There is no such account.");
            }

            if (!isAdmin && await WouldLeaveNoAdministratorAsync(account, ct).ConfigureAwait(false))
            {
                return AccountResult.Fail("There must be at least one administrator who can sign in.");
            }

            account.IsAdmin = isAdmin;
            var result = await users.UpdateAsync(account).ConfigureAwait(false);
            if (result.Succeeded)
            {
                result = await users.UpdateSecurityStampAsync(account).ConfigureAwait(false);
            }

            if (result.Succeeded && !isAdmin)
            {
                // What they made as an administrator (group invites with any role, reset links) goes with the role.
                await invites.ExpireLinksOfAsync(userId, ct).ConfigureAwait(false);
            }

            return result.Succeeded ? AccountResult.Ok : Describe(result);
        }
        finally
        {
            AdminGate.Release();
        }
    }

    /// <summary>
    /// Removes an account for good (W-02.6): refused while it owns a universe; ends its group memberships and grants; deletes its
    /// structure designs (W-14.12) and the sign-in. The <c>Users</c> row stays, so what they wrote still has a name.
    /// </summary>
    public async Task<AccountResult> RemoveAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        await AdminGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var account = await users.FindByIdAsync(userId.ToString("D")).ConfigureAwait(false);
            if (account is null)
            {
                return AccountResult.Fail("There is no such account.");
            }

            if (await WouldLeaveNoAdministratorAsync(account, ct).ConfigureAwait(false))
            {
                return AccountResult.Fail("There must be at least one administrator who can sign in.");
            }

            try
            {
                await admin.RetireUserAsync(userId, ct).ConfigureAwait(false);
            }
            catch (DataException ex)
            {
                return AccountResult.Fail(ex.Message);
            }

            await invites.ExpireLinksOfAsync(userId, ct).ConfigureAwait(false);
            var result = await users.DeleteAsync(account).ConfigureAwait(false);
            return result.Succeeded ? AccountResult.Ok : Describe(result);
        }
        finally
        {
            AdminGate.Release();
        }
    }

    /// <summary>
    /// Whether taking away this account's administrator role or sign-in would leave no administrator who can sign in. Counts only
    /// enabled administrators (a disabled one can't undo anything). Call it holding <see cref="AdminGate"/>.
    /// </summary>
    private async Task<bool> WouldLeaveNoAdministratorAsync(ReunionIdentityUser account, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!account.IsAdmin || IsDisabled(account, now))
        {
            return false;
        }

        var threshold = now.AddYears(50);
        var id = account.Id;
        return !await users.Users.AnyAsync(u => u.IsAdmin && u.Id != id && (u.LockoutEnd == null || u.LockoutEnd <= threshold), ct).ConfigureAwait(false);
    }

    /// <summary>Whether the account is blocked from signing in at <paramref name="now"/> (a lockout that hasn't ended).</summary>
    public static bool IsDisabled(ReunionIdentityUser account, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(account);
        return account.LockoutEnd is { } end && end > now.AddYears(50);
    }

    /// <summary>The identity half then the data half of a new account, undoing the first if the second fails.</summary>
    private async Task<AccountResult> CreateAccountAsync(
        string userName, string password, string displayName, bool isAdmin, Func<Guid, Task> completeData, CancellationToken ct)
    {
        userName = userName?.Trim() ?? string.Empty;
        displayName = displayName?.Trim() ?? string.Empty;
        if (userName.Length == 0 || displayName.Length == 0)
        {
            return AccountResult.Fail("A sign-in name and a display name are both needed.");
        }

        if (!StorableText.IsStorable(userName) || !StorableText.IsStorable(displayName))
        {
            return AccountResult.Fail("A name contains an invisible character that can't be saved. Type it again instead of pasting it.");
        }

        var account = new ReunionIdentityUser
        {
            Id = Ids.New(clock),
            UserName = userName,
            DisplayName = displayName,
            IsAdmin = isAdmin,
            CreatedAt = UtcTime.Now(clock),
            LockoutEnabled = true,
        };
        var created = await users.CreateAsync(account, password).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            return Describe(created);
        }

        try
        {
            await completeData(account.Id).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DataException or DbUpdateException)
        {
            await users.DeleteAsync(account).ConfigureAwait(false);
            _ = ct;
            return AccountResult.Fail("The account couldn't be finished. Nothing was changed; try again.");
        }

        return AccountResult.Ok;
    }

    private void RequireAdmin()
    {
        if (!currentUser.IsServerAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can do this.");
        }
    }

    private static AccountResult Describe(IdentityResult result) => new(false, [.. result.Errors.Select(e => e.Description)]);
}
