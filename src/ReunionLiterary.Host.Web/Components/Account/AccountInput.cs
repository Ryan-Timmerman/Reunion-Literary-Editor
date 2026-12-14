using System.ComponentModel.DataAnnotations;

namespace ReunionLiterary.Host.Web.Components.Account;

/// <summary>The fields of the sign-in pages' forms. Passwords are never logged or echoed back.</summary>
public sealed class AccountInput
{
    [Required(ErrorMessage = "Enter your sign-in name.")]
    public string UserName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a password.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [DataType(DataType.Password)]
    public string ConfirmPassword { get; set; } = string.Empty;

    public string SetupToken { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}
