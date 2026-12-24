namespace RightBack.Jellyfin.Api
{
    internal static class AdminRequest
    {
        /// <summary>
        /// True for admin users and for API keys, which are admin-level.
        /// A caller that cannot be determined is not an admin.
        /// </summary>
        public static bool IsAdmin(HostCall call)
        {
            return call != null && call.IsAdmin;
        }
    }
}
