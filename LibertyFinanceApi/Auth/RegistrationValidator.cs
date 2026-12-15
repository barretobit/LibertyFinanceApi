using System.Net.Mail;
using System.Text.RegularExpressions;

namespace LibertyFinanceApi.Auth;

/// <summary>Checks sign-up input. Values arrive already trimmed and, for email and username, lowercased.</summary>
public static partial class RegistrationValidator
{
    public const int MaximumNameLength = 100;
    public const int MaximumEmailLength = 254;
    public const int MinimumPasswordLength = 12;
    // The cap stops huge inputs from making the password hasher slow.
    public const int MaximumPasswordLength = 128;

    // No "@" allowed, so a login with "@" is always an email.
    [GeneratedRegex("^[a-z0-9_.-]{3,32}$")]
    private static partial Regex UsernamePattern();

    public static Dictionary<string, string[]> Validate(string name, string email, string username, string password)
    {
        var errors = new Dictionary<string, string[]>();

        if (name.Length == 0 || name.Length > MaximumNameLength)
            errors["name"] = ["Name must be 1 to " + MaximumNameLength + " characters."];

        if (email.Length > MaximumEmailLength || !IsEmail(email))
            errors["email"] = ["Email is not valid."];

        if (!UsernamePattern().IsMatch(username))
            errors["username"] = ["Username must be 3 to 32 characters: letters, numbers, _ . or -."];

        if (password.Length < MinimumPasswordLength || password.Length > MaximumPasswordLength)
            errors["password"] = ["Password must be " + MinimumPasswordLength + " to " + MaximumPasswordLength + " characters."];

        return errors;
    }

    private static bool IsEmail(string email) =>
        MailAddress.TryCreate(email, out var address) && address.Address == email;
}
