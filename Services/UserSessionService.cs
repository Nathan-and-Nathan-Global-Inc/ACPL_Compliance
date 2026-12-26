using compliance.Services;
using CommonClassLibrary;
using MasterClass.Models;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace compliance.Services
{
    public class UserSessionService : IUserSessionService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly MasterCrudClass _masterCrudClass;
        private const string UserIdKey = "UserSlno";
        private const string UserAccessRightsKey = "UserAccessRights";
        private const string UserDataKey = "User";
        private const string IsSuperAdminKey = "IsSuperAdmin";

        public UserSessionService(IHttpContextAccessor httpContextAccessor, MasterCrudClass masterCrudClass = null)
        {
            _httpContextAccessor = httpContextAccessor;
            _masterCrudClass = masterCrudClass;
        }
        public Task<string> GetSessionDataAsync(string sessionId)
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            string data = session?.GetString($"Session_{sessionId}") ?? string.Empty;
            return Task.FromResult(data);
        }
        // New interface implementation
        public int GetCurrentUserId()
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session == null)
                return 0;

            string userIdStr = session.GetString(UserIdKey);
            if (string.IsNullOrEmpty(userIdStr))
                return 0;

            return int.TryParse(userIdStr, out int userId) ? userId : 0;
        }

        public void SetCurrentUserId(int userId)
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session != null)
            {
                session.SetString(UserIdKey, userId.ToString());

                // Cache user access rights if possible
                if (_masterCrudClass != null)
                {
                    _ = CacheUserAccessRightsAsync(userId);
                }
            }
        }

        public bool IsUserAuthenticated()
        {
            return GetCurrentUserId() > 0;
        }

        public bool HasAccessToModule(string moduleName)
        {
            // Super admin has access to all modules
            if (IsSuperAdmin())
                return true;

            var userAccess = GetUserAccessRights();
            if (userAccess == null || userAccess.Count == 0)
                return false;

            return userAccess.Any(x => x.module_name.Equals(moduleName, StringComparison.OrdinalIgnoreCase));
        }

        public bool IsSuperAdmin()
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session == null)
                return false;

            string isSuperAdminStr = session.GetString(IsSuperAdminKey);
            return !string.IsNullOrEmpty(isSuperAdminStr) && isSuperAdminStr.Equals("true", StringComparison.OrdinalIgnoreCase);
        }



        public void ClearSession()
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session != null)
            {
                session.Clear();
            }
        }

        private List<Class_UserScreenAccess> GetUserAccessRights_old()
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session == null)
                return new List<Class_UserScreenAccess>();

            var accessRightsJson = session.GetString(UserAccessRightsKey);
            if (string.IsNullOrEmpty(accessRightsJson))
                return new List<Class_UserScreenAccess>();

            try
            {
                return JsonConvert.DeserializeObject<List<Class_UserScreenAccess>>(accessRightsJson)
                    ?? new List<Class_UserScreenAccess>();
            }
            catch
            {
                return new List<Class_UserScreenAccess>();
            }
        }
        private List<Class_UserScreenAccess> GetUserAccessRights()
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session == null)
            {
                Console.WriteLine("Session is null.");
                return new List<Class_UserScreenAccess>();
            }

            var accessRightsJson = session.GetString(UserAccessRightsKey);
            if (string.IsNullOrEmpty(accessRightsJson))
            {
                Console.WriteLine("UserAccessRightsKey is not set in session.");
                return new List<Class_UserScreenAccess>();
            }

            try
            {
                return JsonConvert.DeserializeObject<List<Class_UserScreenAccess>>(accessRightsJson)
                       ?? new List<Class_UserScreenAccess>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Deserialization error: {ex.Message}");
                return new List<Class_UserScreenAccess>();
            }
        }
        // Original interface implementation
        public async Task SaveSessionAsync(string sessionId, string userId, string sessionData)
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session != null)
            {
                session.SetString($"Session_{sessionId}", sessionData);
                session.SetString(UserIdKey, userId);

                // If we have the master crud class, fetch and cache user access rights
                if (_masterCrudClass != null && int.TryParse(userId, out int userIdInt))
                {
                    await CacheUserAccessRightsAsync(userIdInt);
                }
            }
        }

        private async Task CacheUserAccessRightsAsync(int userId)
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            if (session == null || _masterCrudClass == null)
                return;

            try
            {
                using var mr = new MasterRepository(_masterCrudClass, null);
                var userAccessList = mr.UserAccessList(userId).ToList();

                if (userAccessList != null && userAccessList.Count > 0)
                {
                    session.SetString(UserAccessRightsKey, JsonConvert.SerializeObject(userAccessList));
                }
            }
            catch (Exception ex)
            {
                // Log the exception if a logger is available
                // _logger?.LogError(ex, "Error caching user access rights for user {UserId}", userId);
            }
        }
    }
}