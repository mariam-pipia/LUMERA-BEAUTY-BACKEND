using System.Net.Mail;
using System.Text.RegularExpressions;

namespace LumeraBackend.Services;

public static partial class CustomerValidator
{
    public const int MinimumPasswordLength = 8;
    public const int MaximumPasswordLength = 128;

    public static string CleanName(string? fullName)
    {
        return MultipleSpaces().Replace((fullName ?? "").Trim(), " ");
    }

    public static string CleanEmail(string? email)
    {
        return (email ?? "").Trim();
    }

    public static string? ValidateName(string fullName)
    {
        if (fullName.Length == 0)
        {
            return "Please enter your full name.";
        }

        if (fullName.Length < 2 || fullName.Length > 80)
        {
            return "Full name must be between 2 and 80 characters.";
        }

        if (!fullName.Any(char.IsLetter))
        {
            return "Full name must contain letters.";
        }

        return null;
    }

    public static string? ValidateEmail(string email)
    {
        if (email.Length == 0)
        {
            return "Please enter your email address.";
        }

        if (email.Length > 254 || !EmailPattern().IsMatch(email))
        {
            return "Please enter a valid email address.";
        }

        try
        {
            var address = new MailAddress(email);

            return address.Address == email
                ? null
                : "Please enter a valid email address.";
        }
        catch (FormatException)
        {
            return "Please enter a valid email address.";
        }
    }

    public static string? ValidatePassword(string? password)
    {
        password ??= "";

        if (password.Length == 0)
        {
            return "Please enter a password.";
        }

        if (password.Length < MinimumPasswordLength ||
            password.Length > MaximumPasswordLength)
        {
            return $"Password must be between {MinimumPasswordLength} and {MaximumPasswordLength} characters.";
        }

        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            return "Password must contain at least one letter and one number.";
        }

        return null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultipleSpaces();

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]{2,}$")]
    private static partial Regex EmailPattern();
}
