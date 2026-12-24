using System;
using RightBack.Core.LiveTv;

namespace RightBack.Core.HdHomeRun
{
    /// <summary>Works out the tuner address a client used, so every address in the answers works for that client.</summary>
    public static class HdHomeRunUrls
    {
        /// <summary>The tuner's own folder. The same files are also served from the server root.</summary>
        public const string PathPrefix = "/RightBack/hdhr";

        /// <summary>
        /// Address of the folder the requested file is in, without a trailing slash: "http://nas:8096" for /discover.json and
        /// "http://nas:8096/RightBack/hdhr" for /RightBack/hdhr/discover.json. A path before it, such as /emby, is kept. The query is
        /// dropped, so an api_key on the request never gets into an answer.
        /// </summary>
        public static string FromRequest(string absoluteUri, string forwardedProto, string forwardedHost)
        {
            Uri uri;
            if (!Uri.TryCreate(absoluteUri, UriKind.Absolute, out uri))
            {
                return string.Empty;
            }
            var path = uri.AbsolutePath;
            return PublicRequestUrl.Apply(uri.Scheme, uri.Authority, path.Substring(0, path.LastIndexOf('/')), forwardedProto, forwardedHost);
        }
    }
}
