using System;
using System.Net;

namespace RightBack.Core.HdHomeRun
{
    /// <summary>
    /// Decides who may use the tuner. Tuner clients cannot log in, so the check is where the request comes from.
    /// </summary>
    public static class HdHomeRunAccess
    {
        /// <summary>
        /// True only when the connection and every address named in the proxy headers are on the local network. The headers can take access
        /// away but never give it: anyone can send X-Forwarded-For, and Emby itself believes the first address in it.
        /// </summary>
        /// <param name="connection">Address of the actual connection. Null (unknown) is refused.</param>
        /// <param name="forwardedFor">X-Forwarded-For header, or null.</param>
        /// <param name="realIp">X-Real-IP header, or null.</param>
        /// <param name="isLocal">Emby's local network test, which follows the server's LAN Networks setting.</param>
        public static bool IsAllowed(IPAddress connection, string forwardedFor, string realIp, Func<IPAddress, bool> isLocal)
        {
            return connection != null && isLocal(Unmap(connection)) && AllLocal(forwardedFor, isLocal) && AllLocal(realIp, isLocal);
        }

        private static bool AllLocal(string header, Func<IPAddress, bool> isLocal)
        {
            if (string.IsNullOrWhiteSpace(header))
            {
                return true;
            }
            foreach (var part in header.Split(','))
            {
                IPAddress address;
                if (!TryParse(part.Trim(), out address) || !isLocal(Unmap(address)))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Accepts an address with or without a port: "10.0.0.5", "10.0.0.5:4711", "fe80::1", "[fe80::1]:4711".</summary>
        private static bool TryParse(string text, out IPAddress address)
        {
            int colon = text.IndexOf(':');
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                int end = text.IndexOf(']');
                text = end > 0 ? text.Substring(1, end - 1) : string.Empty;
            }
            else if (colon > 0 && colon == text.LastIndexOf(':'))
            {
                text = text.Substring(0, colon);
            }
            return IPAddress.TryParse(text, out address);
        }

        private static IPAddress Unmap(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }
}
