using compliance.Services;
using compliance.models;
using CommonClassLibrary;
using MasterClass.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json;
using NPoco;
using SupermarketRepository;
using System.Diagnostics;
using System.Text;

namespace compliance.Controllers
{
    public class HomeController : Controller
    {
        public readonly DBClass _crudRepository;
        public readonly ILogger<HomeController> logger;
        public readonly ILogger<MasterRepository> masterlogger;
        private readonly MasterCrudClass _masterCrudClass;
        private readonly IConfiguration _configuration;
        private readonly IUserSessionService _userSessionService;
        public HomeController(ILogger<HomeController> _logger, DBClass _db,
            ILogger<MasterRepository> _masterlogger, MasterCrudClass masterClass,
            IConfiguration configuration, IUserSessionService userSessionService)
        {
            logger = _logger;
            masterlogger = _masterlogger;
            _crudRepository = _db;
            _crudRepository.LogLastCommand = true;
            _userSessionService = userSessionService;
            _crudRepository.GetCommand += Dbc_GetCommand;
            _crudRepository.MailSendingRequested += Dbc_MailSendingRequested;
            _crudRepository.UseExperimentalFeature = true;
            _masterCrudClass = masterClass;
            _configuration = configuration;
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

        public async Task<IActionResult> Index(int? sl)
        {
            try
            {
                int userId = 0;

                // Try to get user ID
                if (sl.HasValue && sl.Value > 0)
                {
                    userId = sl.Value;
                }
                else if (_userSessionService.IsUserAuthenticated())
                {
                    userId = _userSessionService.GetCurrentUserId();
                }
                else if (Request.Cookies.TryGetValue("empl_slno", out string cookieUserId) &&
                    int.TryParse(cookieUserId, out int parsedId))
                {
                    userId = parsedId;
                }
                else if (!string.IsNullOrWhiteSpace(_configuration["AppSettings:EmpSl"]) &&
                    int.TryParse(_configuration["AppSettings:EmpSl"], out int configUserId))
                {
                    userId = configUserId;
                }
                else
                {
                    return Redirect(_configuration["AppSettings:StartupUrl"] ?? "/");
                }
                //userId = 124;
                int? plantslno = 1;
                using (MasterRepository mr = new MasterRepository(_masterCrudClass, masterlogger))
                {
                    Class_employees clsemp = mr.EmployeeDetails(userId);
                    if (clsemp != null)
                    {
                        plantslno = clsemp.plant_slno;

                        HttpContext.Session.SetString("User", JsonConvert.SerializeObject(clsemp));
                        HttpContext.Session.SetString("_Name", clsemp.empl_name);
                        HttpContext.Session.SetString("UserSlno", clsemp.empl_slno.ToString());
                        HttpContext.Session.SetString("plantslno", clsemp.plant_slno.ToString());

                        await _userSessionService.SaveSessionAsync(
                            HttpContext.Session.Id,
                            clsemp.empl_slno.ToString(),
                            JsonConvert.SerializeObject(clsemp));

                        await SetupUserAccessRightsAsync(clsemp.empl_slno);

                        // Set cookie for future cross-module navigation
                        Response.Cookies.Append("empl_slno", clsemp.empl_slno.ToString(), new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = true,
                            SameSite = SameSiteMode.Lax,
                            Expires = DateTimeOffset.Now.AddDays(1)
                        });
                        return RedirectToAction("Index", "Dashboard");
                    }
                    return Redirect(_configuration["AppSettings:StartupUrl"] ?? "/");
                }
            }
            catch (Exception ex)
            {
                ElmahCore.ElmahExtensions.RaiseError(ex);
                return View();
            }
        }

        private async Task SetupUserAccessRightsAsync(int userId)
        {
            try
            {
                using (MasterRepository mr = new MasterRepository(_masterCrudClass, masterlogger))
                {
                    var userAccess = mr.UserAccessList(userId).ToList();

                    if (userAccess != null && userAccess.Count > 0)
                    {
                        HttpContext.Session.SetString("UserAccessRights",
                            JsonConvert.SerializeObject(userAccess));
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error setting up user access rights for user {UserId}", userId);
            }
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
        public IActionResult ShowUi()
        {
            return View();
        }
    }
}
