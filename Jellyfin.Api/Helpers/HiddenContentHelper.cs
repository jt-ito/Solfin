using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Rules for a user's hidden content list and the PIN that protects it.
/// </summary>
public static class HiddenContentHelper
{
    /// <summary>
    /// The most items a user can hide. The list is kept in one preference value, which holds 65535 characters.
    /// </summary>
    public const int MaxItems = 1500;

    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 100_000;
    private const int MaxFailures = 5;
    private static readonly TimeSpan _lockoutTime = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<Guid, (int Failures, DateTime Since)> _failures = new();

    /// <summary>
    /// Checks that a PIN is 4 to 8 digits.
    /// </summary>
    /// <param name="pin">The PIN.</param>
    /// <returns>True if the PIN is acceptable.</returns>
    public static bool IsValidPin(string? pin)
        => pin is not null && pin.Length is >= 4 and <= 8 && pin.All(char.IsAsciiDigit);

    /// <summary>
    /// Hashes a PIN with a random salt.
    /// </summary>
    /// <param name="pin">The PIN.</param>
    /// <returns>The salt and hash, ready to store.</returns>
    public static string HashPin(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
    }

    /// <summary>
    /// Checks a PIN against a stored hash.
    /// </summary>
    /// <param name="pin">The PIN to check.</param>
    /// <param name="stored">The stored salt and hash.</param>
    /// <returns>True if the PIN is the one that was stored.</returns>
    public static bool VerifyPin(string? pin, string stored)
    {
        var parts = stored.Split(':');
        if (pin is null || parts.Length != 2)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[0]);
            var expected = Convert.FromBase64String(parts[1]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Adds an item to the list.
    /// </summary>
    /// <param name="current">The hidden ids.</param>
    /// <param name="id">The id to add.</param>
    /// <returns>The new list, or null if the list is full. An id that is already there changes nothing.</returns>
    public static Guid[]? Add(Guid[] current, Guid id)
    {
        if (current.Contains(id))
        {
            return current;
        }

        return current.Length >= MaxItems ? null : [.. current, id];
    }

    /// <summary>
    /// Tells whether too many wrong PINs were entered for this user lately.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>True while further attempts are refused.</returns>
    public static bool IsLockedOut(Guid userId)
    {
        if (!_failures.TryGetValue(userId, out var state))
        {
            return false;
        }

        if (DateTime.UtcNow - state.Since > _lockoutTime)
        {
            _failures.TryRemove(userId, out _);
            return false;
        }

        return state.Failures >= MaxFailures;
    }

    /// <summary>
    /// Records the result of a PIN entry.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="success">Whether the PIN was right.</param>
    public static void RecordAttempt(Guid userId, bool success)
    {
        if (success)
        {
            _failures.TryRemove(userId, out _);
            return;
        }

        _failures.AddOrUpdate(
            userId,
            _ => (1, DateTime.UtcNow),
            (_, old) => (old.Failures + 1, old.Since));
    }
}
