using System;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;

namespace RightBack.Emby.Api
{
    internal static class AdminRequest
    {
        /// <summary>
        /// True for admin users and for API keys (no user attached), which are admin-level.
        /// A caller that cannot be determined is not an admin.
        /// </summary>
        public static bool IsAdmin(IAuthorizationContext context, IRequest request)
        {
            try
            {
                var auth = context?.GetAuthorizationInfo(request);
                if (auth == null)
                {
                    return false;
                }
                if (auth.User == null)
                {
                    return true;
                }
                return auth.User.Policy != null && auth.User.Policy.IsAdministrator;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
