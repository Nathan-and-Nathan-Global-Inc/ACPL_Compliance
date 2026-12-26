using CommonClassLibrary;
using MasterClass.Models;
using SupermarketRepository;
using System.Collections.Generic;
using System.Security.Claims;

namespace compliance.Services
{
    public class UserAccessService
    {
        public readonly DBClass dbc;
        public readonly ILogger<UserAccessService> logger;
        public readonly ILogger<MasterRepository> masterlogger;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly MasterCrudClass _masterCrudClass;

        public UserAccessService(ILogger<UserAccessService> _logger, DBClass _db,
            ILogger<MasterRepository> _masterlogger, IHttpContextAccessor httpContextAccessor,
            MasterCrudClass masterClass)
        {
            logger = _logger;
            masterlogger = _masterlogger;
            dbc = _db;
            dbc.LogLastCommand = true;
            dbc.GetCommand += Dbc_GetCommand;
            dbc.MailSendingRequested += Dbc_MailSendingRequested;
            dbc.UseExperimentalFeature = true;
            _httpContextAccessor = httpContextAccessor;
            _masterCrudClass = masterClass;
        }

        private void Dbc_MailSendingRequested(object? sender, bool e)
        {
            if (e)
            {
                logger.LogInformation("Mail Sending event triggered");
            }
        }

        private void Dbc_GetCommand(object? sender, DbCommandEventArgs e)
        {
            logger.LogInformation(e.CommandText);
        }

        public async Task<List<Class_UserScreenAccess>> GetUserModuleAccessAsync(int userId)
        {
            var context = _httpContextAccessor.HttpContext;

            string sql = "SELECT TOP 1 * FROM settings";
            var settingsList = _masterCrudClass.SelectBySQL<Class_settings>(sql).ToList();

            if (settingsList.Count > 0)
            {
                context.Session.SetString("MainDashboard", settingsList[0].base_url + "dqms/Dashboard");
                context.Session.SetString("TimeOutMins", settingsList[0].sessionTimeOut_mins.ToString());
                context.Session.SetString("LogoutUrl", settingsList[0].base_url + "dqms/Logout");
                context.Session.SetString("ChangePasswordUrl", settingsList[0].base_url + "dqms/ChangePassword");
                context.Session.SetString("MainHome", settingsList[0].base_url + "dqms/Home?sl=" + userId);
            }

            using (MasterRepository mr = new MasterRepository(_masterCrudClass, masterlogger))
            {
                List<Class_UserScreenAccess> lst = mr.UserAccessList(userId).ToList();
                return lst;
            }
        }
    }
}
