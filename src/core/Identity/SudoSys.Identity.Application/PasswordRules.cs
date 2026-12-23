using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

internal static class PasswordRules
{
    public static Error? Check(string? password, AuthenticationOptions options)
    {
        if (password is null || password.EnumerateRunes().Count() < options.MinimumPasswordLength)
        {
            return new Error(
                "auth.password_too_short",
                $"Password must have at least {options.MinimumPasswordLength} characters.");
        }

        return password.Length > options.MaximumPasswordLength
            ? new Error("auth.password_too_long", $"Password cannot exceed {options.MaximumPasswordLength} characters.")
            : null;
    }
}
