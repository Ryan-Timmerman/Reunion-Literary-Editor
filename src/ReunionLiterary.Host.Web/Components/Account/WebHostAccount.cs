using ReunionLiterary.Server.Accounts;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.Host.Web.Components.Account;

/// <summary>The signed-in account of a server with accounts (the UI shows it and the sign-out button).</summary>
public sealed class WebHostAccount(WebCurrentUser user) : IHostAccount
{
    public bool HasAccounts => true;

    public string DisplayName => user.DisplayName;

    public string SignOutPath => "/logout";

    public bool IsGuest => user.IsGuest;
}
