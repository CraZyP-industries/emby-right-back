using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace RightBack.Core.Xtream
{
    /// <summary>
    /// Rules and storage format for the Xtream login. It is separate from every Emby login, and only a salted hash of the password is kept.
    /// </summary>
    public static class XtreamCredentials
    {
        public const int MinUsernameLength = 3;
        public const int MinPasswordLength = 8;
        public const int MaxLength = 64;
        public const int DefaultIterations = 100000;

        private const string Scheme = "pbkdf2-sha256";
        private const int SaltBytes = 16;

        // The credentials are path segments of every stream URL. Emby decodes "+" in a path to a space and leaves "%2F" encoded, so only
        // characters that never need escaping are allowed.
        private static readonly Regex Allowed = new Regex("\\A[A-Za-z0-9][A-Za-z0-9._~-]*\\z", RegexOptions.CultureInvariant);

        public static bool IsValidUsername(string username) => IsValid(username, MinUsernameLength);

        public static bool IsValidPassword(string password) => IsValid(password, MinPasswordLength);

        private static bool IsValid(string value, int minLength)
        {
            return value != null && value.Length >= minLength && value.Length <= MaxLength && Allowed.IsMatch(value);
        }

        /// <summary>The form saved in the settings: scheme$iterations$salt$hash.</summary>
        public static string Hash(string password, int iterations = DefaultIterations)
        {
            if (!IsValidPassword(password))
            {
                throw new ArgumentException("The Xtream password must be " + MinPasswordLength + " to " + MaxLength + " characters: letters, digits and . _ ~ - only, starting with a letter or digit.", nameof(password));
            }
            var salt = new byte[SaltBytes];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(salt);
            }
            return Scheme + "$" + iterations.ToString(CultureInfo.InvariantCulture) + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(Derive(password, salt, iterations));
        }

        public static bool Verify(string password, string storedHash)
        {
            int iterations;
            byte[] salt;
            byte[] expected;
            return password != null && TryParse(storedHash, out iterations, out salt, out expected) && FixedTimeEquals(Derive(password, salt, iterations), expected);
        }

        public static bool IsStoredHash(string storedHash)
        {
            int iterations;
            byte[] salt;
            byte[] expected;
            return TryParse(storedHash, out iterations, out salt, out expected);
        }

        private static bool TryParse(string storedHash, out int iterations, out byte[] salt, out byte[] hash)
        {
            iterations = 0;
            salt = null;
            hash = null;
            var parts = (storedHash ?? string.Empty).Split('$');
            if (parts.Length != 4 || parts[0] != Scheme
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations) || iterations < 1 || iterations > 10000000)
            {
                return false;
            }
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                hash = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }
            return salt.Length >= SaltBytes && hash.Length == 32;
        }

        /// <summary>One 32-byte block of PBKDF2-HMAC-SHA256. netstandard2.0 only offers PBKDF2 with SHA-1.</summary>
        private static byte[] Derive(string password, byte[] salt, int iterations)
        {
            using (var hmac = new HMACSHA256(System.Text.Encoding.UTF8.GetBytes(password)))
            {
                var first = new byte[salt.Length + 4];
                Buffer.BlockCopy(salt, 0, first, 0, salt.Length);
                first[first.Length - 1] = 1;
                var u = hmac.ComputeHash(first);
                var result = (byte[])u.Clone();
                for (int i = 1; i < iterations; i++)
                {
                    u = hmac.ComputeHash(u);
                    for (int k = 0; k < result.Length; k++)
                    {
                        result[k] ^= u[k];
                    }
                }
                return result;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        internal static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }
            int difference = 0;
            for (int i = 0; i < a.Length; i++)
            {
                difference |= a[i] ^ b[i];
            }
            return difference == 0;
        }
    }

    public enum XtreamAccess
    {
        /// <summary>Turned off, or no username and password saved yet. HTTP 403.</summary>
        Disabled,

        /// <summary>Wrong username or password. HTTP 401.</summary>
        Denied,

        Allowed
    }

    /// <summary>
    /// Checks the login sent with each request. The slow hash runs once per login; after that a keyed fingerprint in memory answers, so
    /// HLS players can fetch a segment every two seconds. Thread-safe.
    /// </summary>
    public sealed class XtreamAuthenticator
    {
        // Logins that are not remembered are checked one at a time, so guessing cannot use more than one CPU core.
        private readonly object _slowCheck = new object();
        private readonly byte[] _key = new byte[32];
        private volatile byte[] _verified;

        public XtreamAuthenticator()
        {
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(_key);
            }
        }

        public XtreamAccess Check(bool enabled, string username, string passwordHash, string givenUsername, string givenPassword)
        {
            if (!enabled || !XtreamCredentials.IsValidUsername(username) || !XtreamCredentials.IsStoredHash(passwordHash))
            {
                return XtreamAccess.Disabled;
            }
            if (!XtreamCredentials.IsValidUsername(givenUsername) || !XtreamCredentials.IsValidPassword(givenPassword))
            {
                return XtreamAccess.Denied;
            }
            // The configured username is part of the remembered login, so renaming the account drops the old one at once.
            var fingerprint = Fingerprint(passwordHash, username, givenUsername, givenPassword);
            if (XtreamCredentials.FixedTimeEquals(fingerprint, _verified))
            {
                return XtreamAccess.Allowed;
            }
            // Wait for the one slow check. A correct login must not be refused just because another check is running.
            lock (_slowCheck)
            {
                if (XtreamCredentials.FixedTimeEquals(fingerprint, _verified))
                {
                    return XtreamAccess.Allowed;
                }
                // Both parts are always checked, so the time taken does not tell which one was wrong.
                bool userOk = XtreamCredentials.FixedTimeEquals(Fingerprint(username), Fingerprint(givenUsername));
                bool passwordOk = XtreamCredentials.Verify(givenPassword, passwordHash);
                if (!(userOk & passwordOk))
                {
                    return XtreamAccess.Denied;
                }
                _verified = fingerprint;
                return XtreamAccess.Allowed;
            }
        }

        private byte[] Fingerprint(params string[] values)
        {
            using (var hmac = new HMACSHA256(_key))
            {
                return hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", values)));
            }
        }
    }
}
