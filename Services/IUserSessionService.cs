namespace compliance.Services
{    
    public interface IUserSessionService
    {
        // Original methods
        Task SaveSessionAsync(string sessionId, string userId, string sessionData);
        Task<string> GetSessionDataAsync(string sessionId);

        // Simplified module-level authentication methods
        int GetCurrentUserId();
        void SetCurrentUserId(int userId);
        bool IsUserAuthenticated();
        bool HasAccessToModule(string moduleName);
        bool IsSuperAdmin();
        void ClearSession();
    }

}
