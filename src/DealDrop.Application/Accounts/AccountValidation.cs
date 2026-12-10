using System.Net.Mail;
using System.Text;

namespace DealDrop.Application.Accounts;

public static class AccountValidation
{
    public const int MaxEmailLength = 254;
    public const int MaxPasswordLength = 128;
    public const int MaxPasswordCodeUnits = MaxPasswordLength * 2;

    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456789012345", "1234567890123456", "passwordpassword", "password12345678",
        "letmeinletmeinletmein", "qwertyuiopasdfghjkl", "correct horse battery staple"
    };

    public static string NormalizeEmail(string email) => email.Trim().Normalize().ToUpperInvariant();

    public static string RequireEmail(string? email)
    {
        email = email?.Trim();
        if (email is null || email.Length > MaxEmailLength || !MailAddress.TryCreate(email, out var parsed)
            || !string.Equals(parsed.Address, email, StringComparison.Ordinal) || email.Any(char.IsWhiteSpace))
        {
            throw Invalid("Enter a valid email address.");
        }

        return email.Normalize();
    }

    public static string RequireFullName(string? fullName)
    {
        fullName = fullName?.Trim();
        if (string.IsNullOrEmpty(fullName) || fullName.Length > 120 || fullName.Any(char.IsControl))
        {
            throw Invalid("Enter a full name of 1 to 120 characters.");
        }

        return fullName;
    }

    public static string RequirePassword(string? password, bool forNewAccount)
    {
        if (string.IsNullOrEmpty(password) || password.Length > MaxPasswordCodeUnits)
        {
            throw Invalid("Enter a password of at most 128 characters.");
        }

        var length = password.EnumerateRunes().Count();
        if (length > MaxPasswordLength || (forNewAccount && length < 15))
        {
            throw Invalid(forNewAccount ? "Enter a password of 15 to 128 characters." : "Enter a password of at most 128 characters.");
        }

        if (forNewAccount && CommonPasswords.Contains(password.Trim()))
        {
            throw Invalid("Choose a less common password.");
        }

        return password;
    }

    public static string RequireRole(string? role) => BusinessRoles.IsValid(role)
        ? role!
        : throw Invalid("Choose Admin, DealManager or Customer.");

    public static void RequirePagination(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue)
        {
            throw Invalid("Provide a positive page number and a page size from 1 to 100.");
        }
    }

    public static AccountException Invalid(string message) => new("VALIDATION_FAILED", message);
}
