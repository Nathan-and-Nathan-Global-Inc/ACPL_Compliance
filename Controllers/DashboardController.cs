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
        public ActionResult Index(string? finYear)
        {
            var vm = new DashboardViewModel { GeneratedAt = DateTime.Now };
            var today = DateTime.Today;
            var soonLimit = today.AddDays(30);

            var currentFy = CurrentFinYear(today);
            var selectedFy = NormalizeFinYear(finYear);
            if (string.IsNullOrWhiteSpace(selectedFy)) selectedFy = currentFy;
            vm.SelectedFinYear = selectedFy;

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
                    var isPending = string.Equals(c.status?.Trim(), "Pending", StringComparison.OrdinalIgnoreCase);

                    string computedStatus;
                    if (due.HasValue && days < 0 && isPending)
                    {
                        computedStatus = "Overdue";
                        vm.CertOverdue++;
                    }
                    else if (due.HasValue && days >= 0 && days <= 30 && isPending)
                    {
                        computedStatus = "Due soon";
                        vm.CertDueSoon++;
                    }
                    else
                    {
                        computedStatus = "Healthy";
                        vm.CertHealthy++;
                    }

                    var item = new DashboardDueItem
                    {
                        Module = "Certificate",
                        Title = c.equipment ?? "Equipment",
                        Reference = c.certificate_no ?? "-",
                        DueDate = due.HasValue ? due.Value.ToString("dd-MMM-yyyy") : (c.calib_duedt ?? "-"),
                        DaysLeft = days,
                        Status = computedStatus,
                        Link = Url.Action("Details", "CertComplTracker", new { sl = c.slno }) ?? "#"
                    };

                    if (computedStatus == "Overdue")
                    {
                        vm.OverdueItems.Add(item);
                    }
                    else if (computedStatus == "Due soon")
                    {
                        vm.DueSoonItems.Add(item);
                    }
                }

            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Dashboard: certificate metrics failed");
            }

            List<Class_factory_act_hdr> factoryHeadersAll = new List<Class_factory_act_hdr>();
            List<Class_legal_act_hdr> legalHeadersAll = new List<Class_legal_act_hdr>();
            List<Class_factory_act_child> factoryRowsAll = new List<Class_factory_act_child>();
            List<Class_legal_act_child> legalRowsAll = new List<Class_legal_act_child>();

            try
            {
                vm.FactoryMasterCount = SafeCount("select count(*) as cnt from factory_act_master where ISNULL(del_status,0)=0");

                // Submission is FY/entry (header) based; each FY entry contains many requirement rows.
                factoryHeadersAll = Safe(() => _crudRepository.SelectAll<Class_factory_act_hdr>().ToList(), new List<Class_factory_act_hdr>());
                var factoryHeaders = factoryHeadersAll.Where(x => SameFinYear(x.fin_year, selectedFy)).ToList();
                vm.FactoryEntryTotal = factoryHeaders.Count;
                vm.FactoryEntrySubmitted = factoryHeaders.Count(x => string.Equals(x.submit_status, "Y", StringComparison.OrdinalIgnoreCase));
                vm.FactoryEntryPending = vm.FactoryEntryTotal - vm.FactoryEntrySubmitted;

                factoryRowsAll = Safe(() => _crudRepository.SelectAll<Class_factory_act_child>().ToList(), new List<Class_factory_act_child>());
                var factoryRows = factoryRowsAll.Where(x => SameFinYear(x.fin_year, selectedFy)).ToList();
                vm.FactoryRecordCount = factoryRows.Count;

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

                // Submission is month-wise (header per FY+month). A month is submitted only after the user submits it.
                legalHeadersAll = Safe(() => _crudRepository.SelectAll<Class_legal_act_hdr>().ToList(), new List<Class_legal_act_hdr>());
                var legalHeaders = legalHeadersAll.Where(x => SameFinYear(x.fin_year, selectedFy)).ToList();
                vm.LegalMonthTotal = legalHeaders.Count;
                vm.LegalMonthSubmitted = legalHeaders.Count(x => string.Equals(x.submit_status, "Y", StringComparison.OrdinalIgnoreCase));
                vm.LegalMonthPending = vm.LegalMonthTotal - vm.LegalMonthSubmitted;

                legalRowsAll = Safe(() => _crudRepository.SelectAll<Class_legal_act_child>().ToList(), new List<Class_legal_act_child>());
                var legalRows = legalRowsAll.Where(x => SameFinYear(x.fin_year, selectedFy)).ToList();
                vm.LegalRecordCount = legalRows.Count;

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

                vm.LegalMonthWiseData = BuildLegalMonthWiseData(selectedFy, legalHeaders, legalRows);
                var fyAnchor = legalHeaders.OrderByDescending(h => h.legal_act_hdr_slno).FirstOrDefault();
                foreach (var row in vm.LegalMonthWiseData)
                {
                    // prefer header for that month; otherwise use FY anchor so Edit can resolve/open the month
                    var monthHdr = legalHeaders
                        .Where(h => string.Equals(NormalizeMonth(h.month, selectedFy), row.month, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(h => h.legal_act_hdr_slno)
                        .FirstOrDefault();
                    var anchor = monthHdr ?? fyAnchor;
                    if (anchor != null)
                        row.url = Url.Action("Edit", "LegalActTrans", new { sl = anchor.legal_act_hdr_slno, month = row.month }) ?? "#";
                    else
                        row.url = Url.Action("Create", "LegalActTrans") ?? "#";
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

            // FY dropdown values
            var fySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddFy(string? fy) { var n = NormalizeFinYear(fy); if (!string.IsNullOrWhiteSpace(n)) fySet.Add(n); }
            AddFy(currentFy);
            AddFy(selectedFy);
            foreach (var h in factoryHeadersAll) AddFy(h.fin_year);
            foreach (var h in legalHeadersAll) AddFy(h.fin_year);
            foreach (var r in factoryRowsAll) AddFy(r.fin_year);
            foreach (var r in legalRowsAll) AddFy(r.fin_year);
            vm.AvailableFinYears = fySet
                .OrderByDescending(FinYearStart)
                .ThenByDescending(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            vm.CertStatusData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Healthy", val = vm.CertHealthy, color = "#1f9d63" },
                new DashboardChartRow { label = "Due soon (30 days)", val = vm.CertDueSoon, color = "#f2a93b" },
                new DashboardChartRow { label = "Overdue", val = vm.CertOverdue, color = "#e05252" }
            };

            vm.FactoryStatusData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Submitted (FY)", val = vm.FactoryEntrySubmitted, color = "#1f9d63" },
                new DashboardChartRow { label = "Pending (FY)", val = vm.FactoryEntryPending, color = "#f2a93b" }
            };

            vm.LegalStatusData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Submitted (Month)", val = vm.LegalMonthSubmitted, color = "#1f9d63" },
                new DashboardChartRow { label = "Pending (Month)", val = vm.LegalMonthPending, color = "#f2a93b" }
            };

            vm.ModuleMixData = new List<DashboardChartRow>
            {
                new DashboardChartRow { label = "Certificates", val = vm.CertTotal, color = "#0f766e" },
                new DashboardChartRow { label = "Factory rows", val = vm.FactoryRecordCount, color = "#2563eb" },
                new DashboardChartRow { label = "Legal rows", val = vm.LegalRecordCount, color = "#7c3aed" }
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

        private static List<DashboardLegalMonthRow> BuildLegalMonthWiseData(string finYear, List<Class_legal_act_hdr> headers, List<Class_legal_act_child> rows)
        {
            var result = new List<DashboardLegalMonthRow>();
            var months = FinYearMonths(finYear);
            var headerByMonth = headers
                .GroupBy(h => NormalizeMonth(h.month, finYear), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.legal_act_hdr_slno).First(), StringComparer.OrdinalIgnoreCase);

            var countByMonth = rows
                .GroupBy(r => NormalizeMonth(r.month, finYear), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            foreach (var m in months)
            {
                headerByMonth.TryGetValue(m, out var hdr);
                countByMonth.TryGetValue(m, out var cnt);
                var isSubmitted = hdr != null && string.Equals(hdr.submit_status, "Y", StringComparison.OrdinalIgnoreCase);
                var isPending = hdr != null && !isSubmitted;
                result.Add(new DashboardLegalMonthRow
                {
                    month = m,
                    label = LegalMonthLabel(m),
                    recordCount = cnt,
                    submitted = isSubmitted ? 1 : 0,
                    pending = isPending ? 1 : 0,
                    status = hdr == null ? "Not entered" : (isSubmitted ? "Submitted" : "Pending")
                });
            }
            return result;
        }

        private static List<string> FinYearMonths(string finYear)
        {
            var list = new List<string>();
            var start = FinYearStart(finYear);
            if (start <= 0) return list;
            // Apr-Dec of start year, Jan-Mar of next year
            for (int m = 4; m <= 12; m++) list.Add($"{start}-{m:00}");
            for (int m = 1; m <= 3; m++) list.Add($"{start + 1}-{m:00}");
            return list;
        }

        private static string CurrentFinYear(DateTime date)
        {
            var startYear = date.Month >= 4 ? date.Year : date.Year - 1;
            return $"{startYear}-{startYear + 1}";
        }

        private static int FinYearStart(string? finYear)
        {
            var p = (finYear ?? "").Split('-');
            if (p.Length >= 2 && int.TryParse(p[0], out var y)) return y;
            if (p.Length == 1 && int.TryParse(p[0], out y)) return y;
            return 0;
        }

        private static string NormalizeFinYear(string? finYear)
        {
            var s = (finYear ?? "").Trim();
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;
            var p = s.Split('-');
            if (p.Length == 2 && int.TryParse(p[0], out var y1))
            {
                if (int.TryParse(p[1], out var y2))
                {
                    // handle 2026-27 or 2026-2027
                    if (y2 < 100) y2 = (y1 / 100) * 100 + y2;
                    if (y2 == y1 + 1) return $"{y1}-{y2}";
                }
                return $"{y1}-{y1 + 1}";
            }
            return s;
        }

        private static bool SameFinYear(string? a, string? b)
        {
            var na = NormalizeFinYear(a);
            var nb = NormalizeFinYear(b);
            if (string.IsNullOrWhiteSpace(na) || string.IsNullOrWhiteSpace(nb)) return false;
            return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeMonth(string? month, string finYear)
        {
            var m = (month ?? "").Trim();
            if (string.IsNullOrWhiteSpace(m)) return string.Empty;
            // already YYYY-MM
            var p = m.Split('-');
            if (p.Length == 2 && int.TryParse(p[0], out var y) && int.TryParse(p[1], out var mm) && mm >= 1 && mm <= 12)
                return $"{y}-{mm:00}";
            // try month name like Apr/April
            var start = FinYearStart(finYear);
            if (start > 0)
            {
                var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    {"apr",4},{"april",4},{"may",5},{"jun",6},{"june",6},{"jul",7},{"july",7},{"aug",8},{"august",8},
                    {"sep",9},{"sept",9},{"september",9},{"oct",10},{"october",10},{"nov",11},{"november",11},{"dec",12},{"december",12},
                    {"jan",1},{"january",1},{"feb",2},{"february",2},{"mar",3},{"march",3}
                };
                var key = m.ToLowerInvariant();
                if (map.TryGetValue(key, out var mn))
                {
                    var yr = mn >= 4 ? start : start + 1;
                    return $"{yr}-{mn:00}";
                }
            }
            return m;
        }

        private static string LegalMonthLabel(string month)
        {
            var p = (month ?? "").Split('-');
            if (p.Length == 2 && int.TryParse(p[0], out var y) && int.TryParse(p[1], out var m) && m >= 1 && m <= 12)
            {
                return new DateTime(y, m, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);
            }
            return month ?? "";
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
