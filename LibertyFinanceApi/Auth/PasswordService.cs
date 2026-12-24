using LibertyFinanceApi.Data;
using Microsoft.AspNetCore.Identity;

namespace LibertyFinanceApi.Auth;

public enum PasswordCheck { Right, Wrong, Locked }

/// <summary>
/// Hashes passwords (PBKDF2 with a random salt per user) and checks them. They are never stored or
/// logged as text. Too many wrong ones lock the account for a while, wherever they were entered: a
/// session left open somewhere is no way to guess the password.
/// </summary>
public sealed class PasswordService(UserStore userStore, IPasswordHasher<User> passwordHasher, TimeProvider clock)
{
    private const int MaximumFailures = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    // Checking the password against this hash when no user matches keeps the
    // response time the same as for a real user with a wrong password.
    private static readonly string UnknownUserPasswordHash =
        new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString());

    public string Hash(string password) => passwordHasher.HashPassword(new User(), password);

    /// <summary>Whether it is the user's password. User: null when the login is unknown.</summary>
    public async Task<PasswordCheck> CheckAsync(User? user, string password)
    {
        if (user is null)
        {
            passwordHasher.VerifyHashedPassword(new User(), UnknownUserPasswordHash, password);
            return PasswordCheck.Wrong;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (user.LockedUntil > now) return PasswordCheck.Locked;

        var verification = password.Length <= RegistrationValidator.MaximumPasswordLength
            ? passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password)
            : PasswordVerificationResult.Failed;
        if (verification == PasswordVerificationResult.Failed)
        {
            await userStore.RecordFailedLoginAsync(user.Id, MaximumFailures, now + LockoutDuration);
            return PasswordCheck.Wrong;
        }

        // The hasher asks for a new hash when its settings got stronger since this one was made.
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            await userStore.UpdatePasswordHashAsync(user.Id, Hash(password));
        return PasswordCheck.Right;
    }
}
