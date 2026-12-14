using CommonClassLibrary;
using MasterClass.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using NPoco;
using SupermarketRepository;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ams.Controllers
{
    public class DashboardController : Controller
    {
        public readonly DBClass _crudRepository;
        public readonly ILogger<DashboardController> logger;
        public readonly ILogger<MasterRepository> masterlogger;
        private readonly MasterCrudClass _masterCrudClass;
        public DashboardController(ILogger<DashboardController> _logger, DBClass _db, ILogger<MasterRepository> _masterlogger, MasterCrudClass masterClass)
        {
            logger = _logger;
            masterlogger = _masterlogger;
            _crudRepository = _db;
            _crudRepository.LogLastCommand = true;
            _crudRepository.GetCommand += Dbc_GetCommand;
            _crudRepository.MailSendingRequested += Dbc_MailSendingRequested;
            _crudRepository.UseExperimentalFeature = true;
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

        // GET: DashboardController
        public ActionResult Index()
        {
            var vm = new DashboardViewModel { GeneratedAt = DateTime.Now };
            var today = DateTime.Today;
            var soonLimit = today.AddDays(30);

            try
            {
                var certs = Safe(() => _crudRepository.SelectAll<Class_certi_comp_tracker>()
                    .Where(x => !x.del_status)
                    .ToList(), new List<Class_certi_comp_tracker>());

                vm.CertTotal = certs.Count;
                foreach (var c in certs)
                {
                    var due = ParseDate(c.calib_duedt);
                    var days = due.HasValue ? (int)Math.Floor((due.Value.Date - today).TotalDays) : 9999;
                    var item = new DashboardDueItem
                    {
                        Module = "Certificate",
                        Title = c.equipment ?? "Equipment",
                        Reference = c.certificate_no ?? "-",
                        DueDate = due.HasValue ? due.Value.ToString("dd-MMM-yyyy") : (c.calib_duedt ?? "-"),
                        DaysLeft = days,
                        Status = days < 0 ? "Overdue" : (days <= 30 ? "Due soon" : "Healthy"),
                        Link = Url.Action("Details", "CertComplTracker", new { sl = c.slno }) ?? "#"
                    };

                    if (!due.HasValue)
                    {
                        vm.CertHealthy++;
                    }
                    else if (due.Value.Date < today)
                    {
                        vm.CertOverdue++;
                        vm.OverdueItems.Add(item);
                    }
                    else if (due.Value.Date <= soonLimit)
                    {
                        vm.CertDueSoon++;
                        vm.DueSoonItems.Add(item);
                    }
                    else
                    {
                        vm.CertHealthy++;
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Dashboard: certificate metrics failed");
            }

            try
            {
                vm.FactoryMasterCount = SafeCount("select count(*) as cnt from factory_act_master where ISNULL(del_status,0)=0");
                var factoryRows = Safe(() => _crudRepository.SelectAll<Class_factory_act_child>().ToList(), new List<Class_factory_act_child>());
                vm.FactoryTotal = factoryRows.Count;
                vm.FactorySubmitted = factoryRows.Count(x => string.Equals(x.submit_status, "Y", StringComparison.OrdinalIgnoreCase));
                vm.FactoryPending = vm.FactoryTotal - vm.FactorySubmitted;

                foreach (var r in factoryRows)
                {
                    var due = ParseDate(r.next_due_date) ?? ParseDate(r.valid_upto);
                    if (!due.HasValue) continue;
                    var days = (int)Math.Floor((due.Value.Date - today).TotalDays);
                    var item = new DashboardDueItem
                    {
                        Module = "Factory Act",
                        Title = string.IsNullOrWhiteSpace(r.legal_requirement) ? "Factory act requirement" : r.legal_requirement,
                        Reference = r.form_no ?? r.compliance_rule_act_reference ?? "-",
                        DueDate = due.Value.ToString("dd-MMM-yyyy"),
                        DaysLeft = days,
                        Status = days < 0 ? "Overdue" : "Due soon",
                        Link = Url.Action("Index", "FactoryActTrans") ?? "#"
                    };
                    if (due.Value.Date < today) { vm.FactoryOverdue++; vm.OverdueItems.Add(item); }
                    else if (due.Value.Date <= soonLimit) { vm.FactoryDueSoon++; vm.DueSoonItems.Add(item); }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Dashboard: factory act metrics failed");
            }

            try
            {
                vm.LegalMasterCount = SafeCount("select count(*) as cnt from legal_act_master where ISNULL(del_status,0)=0");
                var legalRows = Safe(() => _crudRepository.SelectAll<Class_legal_act_child>().ToList(), new List<Class_legal_act_child>());
                vm.LegalTotal = legalRows.Count;
                vm.LegalSubmitted = legalRows.Count(x => string.Equals(x.submit_status, "Y", StringComparison.OrdinalIgnoreCase));
                vm.LegalPending = vm.LegalTotal - vm.LegalSubmitted;

                foreach (var r in legalRows)
                {
                    var due = ParseDate(r.next_due_date) ?? ParseDate(r.valid_upto);
                    if (!due.HasValue) continue;
                    var days = (int)Math.Floor((due.Value.Date - today).TotalDays);
                    var item = new DashboardDueItem
                    {
                        Module = "Legal Act",
                        Title = string.IsNullOrWhiteSpace(r.act_law_rules_name) ? (r.activity_description ?? "Legal act requirement") : r.act_law_rules_name,
                        Reference = r.form_no ?? r.rule_section_applicable ?? "-",
                        DueDate = due.Value.ToString("dd-MMM-yyyy"),
                        DaysLeft = days,
                        Status = days < 0 ? "Overdue" : "Due soon",
                        Link = Url.Action("Index", "LegalActTrans") ?? "#"
                    };
                    if (due.Value.Date < today) { vm.LegalOverdue++; vm.OverdueItems.Add(item); }
                    else if (due.Value.Date <= soonLimit) { vm.LegalDueSoon++; vm.DueSoonItems.Add(item); }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Dashboard: legal act metrics failed");
            }

            try
            {
                vm.GroupCount = SafeCount("select count(*) as cnt from group_master where ISNULL(del_status,0)=0");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Dashboard: group count failed");
            }

            vm.CertStatusData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Healthy", val = vm.CertHealthy, color = "#1f9d63" },
                new DashboardChartRow { label = "Due soon (30 days)", val = vm.CertDueSoon, color = "#f2a93b" },
                new DashboardChartRow { label = "Overdue", val = vm.CertOverdue, color = "#e05252" }
            };

            vm.FactoryStatusData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Submitted", val = vm.FactorySubmitted, color = "#1f9d63" },
                new DashboardChartRow { label = "Pending", val = vm.FactoryPending, color = "#f2a93b" }
            };

            vm.LegalStatusData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Submitted", val = vm.LegalSubmitted, color = "#1f9d63" },
                new DashboardChartRow { label = "Pending", val = vm.LegalPending, color = "#f2a93b" }
            };

            vm.ModuleMixData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Certificates", val = vm.CertTotal, color = "#0f766e" },
                new DashboardChartRow { label = "Factory Act", val = vm.FactoryTotal, color = "#2563eb" },
                new DashboardChartRow { label = "Legal Act", val = vm.LegalTotal, color = "#7c3aed" }
            };

            vm.OverdueItems = vm.OverdueItems
                .OrderBy(x => x.DaysLeft)
                .ThenBy(x => x.Module)
                .Take(8)
                .ToList();

            vm.DueSoonItems = vm.DueSoonItems
                .OrderBy(x => x.DaysLeft)
                .ThenBy(x => x.Module)
                .Take(8)
                .ToList();

            return View(vm);
        }

        private int GetCount(string sql)
        {
            var row = _crudRepository.SelectBySQL<DashboardCountRow>(sql).FirstOrDefault();
            return row == null ? 0 : (int)Math.Round(row.cnt);
        }

        private int SafeCount(string sql)
        {
            try { return GetCount(sql); }
            catch (Exception ex) { logger.LogWarning(ex, "Dashboard count failed: {Sql}", sql); return 0; }
        }

        private static T Safe<T>(Func<T> fn, T fallback)
        {
            try { return fn(); } catch { return fallback; }
        }

        private static DateTime? ParseDate(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var s = value.Trim();
            string[] formats = { "yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy/MM/dd", "dd-MMM-yyyy", "dd MMM yyyy", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss" };
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return dt;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt)) return dt;
            if (DateTime.TryParse(s, out dt)) return dt;
            return null;
        }

        // GET: DashboardController/Details/5
        public ActionResult Details(int id)
        {
            return View();
        }

        // GET: DashboardController/Create
        public ActionResult Create()
        {
            return View();
        }

        // POST: DashboardController/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Create(IFormCollection collection)
        {
            try
            {
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                return View();
            }
        }

        // GET: DashboardController/Edit/5
        public ActionResult Edit(int id)
        {
            return View();
        }

        // POST: DashboardController/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(int id, IFormCollection collection)
        {
            try
            {
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                return View();
            }
        }

        // GET: DashboardController/Delete/5
        public ActionResult Delete(int id)
        {
            return View();
        }

        // POST: DashboardController/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(int id, IFormCollection collection)
        {
            try
            {
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                return View();
            }
        }
    }
}