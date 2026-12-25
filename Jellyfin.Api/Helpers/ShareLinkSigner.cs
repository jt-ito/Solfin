using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Signs links to one file, so that a link somebody passes on does not carry the sharer's login.
/// </summary>
public static class ShareLinkSigner
{
    // ponytail: a key per server run, so a restart ends all links. Store it if links ever need to outlive one.
    private static readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// Signs an item, a user and an expiry time.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="userId">The user who shares it.</param>
    /// <param name="expires">When the link stops working, in Unix seconds.</param>
    /// <returns>The signature.</returns>
    public static string Sign(Guid itemId, Guid userId, long expires)
        => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{itemId:N}|{userId:N}|{expires}"))));

    /// <summary>
    /// Checks a link.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="userId">The user who shares it.</param>
    /// <param name="expires">When the link stops working, in Unix seconds.</param>
    /// <param name="signature">The signature in the link.</param>
    /// <returns>True when the link is genuine and has not run out.</returns>
    public static bool IsValid(Guid itemId, Guid userId, long expires, string signature)
        => expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(itemId, userId, expires)), Encoding.ASCII.GetBytes(signature));
}
