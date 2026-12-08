using MasterClass.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using SupermarketRepository;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace compliance.Controllers
{
    // ---------------------------------------------------------------------
    // View models
    // ---------------------------------------------------------------------

    public class LegalActReportRow
    {
        public int legal_act_slno { get; set; }
        public string group_desc { get; set; }
        public string activity_description { get; set; }
        public string act_law_rules_name { get; set; }
        public string amendment_version_date_year { get; set; }
        public string rule_section_applicable { get; set; }
        public string regulatory_body { get; set; }
        public string responsibility { get; set; }
        public string responsible_person { get; set; }
        public string freq_renewal { get; set; }
        public string freq_returns { get; set; }
        public string freq_entry_submission { get; set; }
        public string form_no { get; set; }
        public string date_of_filing { get; set; }
        public string valid_from { get; set; }
        public string valid_upto { get; set; }
        public string next_due_date { get; set; }

        // Apr, May, Jun, Jul, Aug, Sep, Oct, Nov, Dec, Jan, Feb, Mar  (web-relative file paths)
        public string[] month_files { get; set; } = new string[12];

        public string status { get; set; }
    }

    public class LegalActReportResult
    {
        public string fin_year { get; set; }
        public string month { get; set; }            // latest month entered, e.g. 2026-05
        public DateTime? updated_on { get; set; }
        public List<LegalActReportRow> rows { get; set; } = new List<LegalActReportRow>();
    }

    public class LegalActReportController : Controller
    {
        private readonly DBClass _db;
        private readonly ILogger<LegalActReportController> _logger;
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;

        public LegalActReportController(ILogger<LegalActReportController> logger, DBClass db,
                                        IConfiguration config, IWebHostEnvironment env)
        {
            _logger = logger;
            _db = db;
            _config = config;
            _env = env;
        }

        // =====================================================================
        // Screen
        // =====================================================================

        // GET: /LegalActReport/ViewReport   (opens with the current financial year)
        public IActionResult ViewReport()
        {
            string currentFy = CurrentFinancialYear();

            LoadFilters(currentFy);

            return View(BuildReport(currentFy, 0, null));
        }

        // POST: refreshes the table for the chosen filters
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Report(string fin_year, int group_slno, string status)
        {
            if (string.IsNullOrWhiteSpace(fin_year))
                return BadRequest("Financial Year is mandatory.");

            return PartialView("DisplayLegalActReport", BuildReport(fin_year, group_slno, status));
        }

        // POST: Excel from the template, same data as the screen
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Download(string fin_year, int group_slno, string status)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(fin_year))
                    return BadRequest("Financial Year is mandatory.");

                var result = BuildReport(fin_year, group_slno, status);

                if (result.rows.Count == 0)
                    return NotFound("No data exists for the selected filter.");

                string templateDir = Path.Combine(_env.WebRootPath, "templates");
                string templatePath = Path.Combine(templateDir, "Legal_Act_Report_Template.xlsx");

                if (!System.IO.File.Exists(templatePath))
                    templatePath = Path.Combine(templateDir, "Legal_Act_Report.xlsx");   // older file name

                if (!System.IO.File.Exists(templatePath))
                {
                    _logger.LogError("Legal Act report template not found: {path}", templatePath);
                    return NotFound("Report template not found.");
                }

                // Header values from appsettings.json  ->  "1, 06.12.2019"
                string formatNo = _config["LegalActReport:FormatNo"] ?? "";
                string formatRev = (_config["LegalActReport:FormatRevNo"] ?? "").Trim();
                string formatRevDt = (_config["LegalActReport:FormatRevDate"] ?? "").Trim();

                if (DateTime.TryParseExact(formatRevDt,
                        new[] { "dd.MM.yyyy", "dd-MM-yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "d.M.yyyy", "d-M-yyyy", "d/M/yyyy" },
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var revDt))
                    formatRevDt = revDt.ToString("dd.MM.yyyy");

                string formatRevText = string.IsNullOrWhiteSpace(formatRevDt) ? formatRev : $"{formatRev}, {formatRevDt}";

                string baseUrl = $"{Request.Scheme}://{Request.Host}";

                byte[] bytes = BuildExcel(templatePath, result, formatNo, formatRevText, baseUrl);

                string fy = (fin_year ?? "").Replace("/", "-").Replace("\\", "-");
                return File(bytes,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"Legal_Act_Report_{fy}.xlsx");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating Legal Act report");
                return StatusCode(500, "Error generating report");
            }
        }

        // =====================================================================
        // Data
        // =====================================================================

        // Financial year runs April - March: Dec 2026 -> "2026-2027", Feb 2027 -> "2026-2027"
        private static string CurrentFinancialYear()
        {
            DateTime today = DateTime.Today;
            int startYear = today.Month >= 4 ? today.Year : today.Year - 1;
            return $"{startYear}-{startYear + 1}";
        }

        // Financial year dropdown: every year that has data, plus the current one (selected by default)
        private void LoadFilters(string selectedFy)
        {
            var years = _db.SelectAll<Class_legal_act_hdr>()
                .Select(h => h.fin_year)
                .Where(y => !string.IsNullOrWhiteSpace(y))
                .Distinct()
                .ToList();

            if (!years.Contains(CurrentFinancialYear()))
                years.Add(CurrentFinancialYear());

            ViewBag.FinYears = years.OrderByDescending(y => y, StringComparer.Ordinal).ToList();
            ViewBag.SelectedFinYear = selectedFy;

            ViewBag.groups = _db.SelectAll<Class_group_master>()
                .Where(t => t.del_status == false)
                .ToList();
        }

        private static string HdrMonth(Class_legal_act_hdr h)
        {
            if (!string.IsNullOrWhiteSpace(h.month)) return h.month;

            var p = (h.fin_year ?? "").Split('-');
            return p.Length == 2 && int.TryParse(p[0], out int y) ? $"{y}-04" : "";
        }

        // The latest month entered for the financial year (it carries every earlier month's file),
        // joined with the latest master text and filtered by group / status.
        private LegalActReportResult BuildReport(string finYear, int groupSlno, string status)
        {
            var result = new LegalActReportResult { fin_year = finYear };

            var header = _db.GetDatabase()
                .Fetch<Class_legal_act_hdr>("WHERE fin_year = @0", finYear)
                .OrderBy(h => HdrMonth(h), StringComparer.Ordinal)
                .LastOrDefault();

            if (header == null)
                return result;

            result.month = HdrMonth(header);
            result.updated_on = (header.modified_dt != null && header.modified_dt != DateTime.MinValue)
                ? header.modified_dt
                : header.created_dt;

            var children = _db.SelectAll<Class_legal_act_child>()
                .Where(x => x.legal_act_hdr_slno == header.legal_act_hdr_slno)
                .GroupBy(x => x.legal_act_slno)
                .Select(g => g.OrderByDescending(x => x.legal_act_chd_slno).First())
                .ToList();

            var query =
                from master in _db.SelectAll<Class_legal_act_master>().Where(x => !x.del_status)
                join child in children on master.legal_act_slno equals child.legal_act_slno
                select new { master, child };

            if (groupSlno > 0)
                query = query.Where(x => x.master.group_slno == groupSlno);

            if (!string.IsNullOrWhiteSpace(status) && status != "0")
                query = query.Where(x => string.Equals(x.child.status, status, StringComparison.OrdinalIgnoreCase));

            foreach (var x in query.OrderBy(x => x.master.legal_act_slno))
            {
                var m = x.master;
                var c = x.child;

                result.rows.Add(new LegalActReportRow
                {
                    legal_act_slno = m.legal_act_slno,
                    group_desc = m.group_desc,
                    activity_description = m.activity_description,
                    act_law_rules_name = m.act_law_rules_name,
                    amendment_version_date_year = m.amendment_version_date_year,
                    rule_section_applicable = m.rule_section_applicable,
                    regulatory_body = m.regulatory_body,
                    responsibility = c.responsibility,
                    responsible_person = c.responsible_person,
                    freq_renewal = FormatFrequencyOfRenewal(c.freq_renewal, Convert.ToString(c.freq)),
                    freq_returns = c.freq_returns,
                    freq_entry_submission = c.freq_entry_submission,
                    form_no = c.form_no,
                    date_of_filing = FormatDate(c.date_of_filing),
                    valid_from = FormatDate(c.valid_from),
                    valid_upto = FormatDate(c.valid_upto),
                    next_due_date = FormatDate(c.next_due_date),
                    month_files = new[]
                    {
                        c.Apr, c.May, c.Jun, c.Jul, c.Aug, c.Sep,
                        c.Oct, c.Nov, c.Dec, c.Jan, c.Feb, c.Mar
                    },
                    status = c.status
                });
            }

            return result;
        }

        // "Months"/"Years" + 6  ->  "6 Months";  1 -> "1 Month"
        private static string FormatFrequencyOfRenewal(string unit, string freq)
        {
            unit = (unit ?? "").Trim();
            freq = (freq ?? "").Trim();

            if (unit == "" && freq == "") return "";

            if (decimal.TryParse(freq, NumberStyles.Any, CultureInfo.InvariantCulture, out var n))
            {
                if (n == 1 && unit.EndsWith("s", StringComparison.OrdinalIgnoreCase))
                    unit = unit.Substring(0, unit.Length - 1);

                return $"{n.ToString("0.##", CultureInfo.InvariantCulture)} {unit}".Trim();
            }

            return $"{freq} {unit}".Trim();
        }

        // dates are stored as text -> dd-MM-yyyy
        private static string FormatDate(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";

            string[] formats =
            {
                "dd-MM-yyyy", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss",
                "dd/MM/yyyy", "dd.MM.yyyy"
            };

            if (DateTime.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture,
                                       DateTimeStyles.None, out var d))
                return d.ToString("dd-MM-yyyy");

            return value;
        }

        // =====================================================================
        // Excel (template: Legal_Act_Report_Template.xlsx)
        // =====================================================================

        private byte[] BuildExcel(string templatePath, LegalActReportResult data,
                                  string formatNo, string formatRevText, string baseUrl)
        {
            using (var tplStream = new MemoryStream(System.IO.File.ReadAllBytes(templatePath)))
            using (var package = new ExcelPackage(tplStream))
            {
                var ws = package.Workbook.Worksheets[0];

                // header block (values sit right of the labels)
                ws.Cells["AG1"].Value = formatNo;
                ws.Cells["AG2"].Value = formatRevText;
                ws.Cells["AG3"].Value = (data.updated_on ?? DateTime.Today).ToString("dd.MM.yyyy");

                // financial year in the merged cell above the months
                ws.Cells["BK5"].Value = "Financial Year : " + data.fin_year;
                ws.Cells["BK5:CH5"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                ws.Cells["BK5:CH5"].Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                ws.Cells["BK5"].Style.Font.Bold = true;

                // data rows start at row 7
                // A:B=1-2  C:H=3-8  I:P=9-16  Q:T=17-20  U:W=21-23  X:Z=24-26  AA:AC=27-29  AD=30
                // AE:AG=31-33  AH:AJ=34-36  AK:AM=37-39  AN:AP=40-42  AQ:AU=43-47  AV:AZ=48-52
                // BA:BE=53-57  BF:BJ=58-62  Apr..Mar=63-86 (2 each)  CI=87
                int r = 7;
                int sn = 1;

                foreach (var x in data.rows)
                {
                    Put(ws, r, 1, 2, sn.ToString(), true);
                    Put(ws, r, 3, 8, x.activity_description, false);
                    Put(ws, r, 9, 16, x.act_law_rules_name, false);
                    Put(ws, r, 17, 20, x.amendment_version_date_year, false);
                    Put(ws, r, 21, 23, x.rule_section_applicable, true);
                    Put(ws, r, 24, 26, x.regulatory_body, true);
                    Put(ws, r, 27, 29, x.responsibility, true);
                    Put(ws, r, 30, 30, x.responsible_person, true);
                    Put(ws, r, 31, 33, x.freq_renewal, true);
                    Put(ws, r, 34, 36, x.freq_returns, true);
                    Put(ws, r, 37, 39, x.freq_entry_submission, true);
                    Put(ws, r, 40, 42, x.form_no, true);
                    Put(ws, r, 43, 47, x.date_of_filing, true);
                    Put(ws, r, 48, 52, x.valid_from, true);
                    Put(ws, r, 53, 57, x.valid_upto, true);
                    Put(ws, r, 58, 62, x.next_due_date, true);

                    for (int i = 0; i < 12; i++)
                    {
                        int col = 63 + (i * 2);
                        string rel = x.month_files[i];

                        Put(ws, r, col, col + 1, FileName(rel), true);

                        if (!string.IsNullOrEmpty(rel))
                        {
                            try
                            {
                                var cell = ws.Cells[r, col];
                                cell.Hyperlink = new Uri(baseUrl + Url.Content("~/" + rel.TrimStart('/')));
                                cell.Style.Font.Color.SetColor(System.Drawing.Color.Blue);
                                cell.Style.Font.UnderLine = true;
                            }
                            catch { /* keep the plain file name */ }
                        }
                    }

                    Put(ws, r, 87, 87, x.status, true);

                    int lines = new[]
                    {
                        Lines(x.activity_description, 44),
                        Lines(x.act_law_rules_name, 58),
                        Lines(x.amendment_version_date_year, 28),
                        Lines(x.rule_section_applicable, 20),
                        Lines(x.regulatory_body, 20),
                        Lines(x.responsible_person, 12),
                        Lines(x.form_no, 20)
                    }.Max();
                    ws.Row(r).Height = Math.Max(24, lines * 12.5);

                    r++;
                    sn++;
                }

                return package.GetAsByteArray();
            }
        }

        // "uploads/legalact/2026-2027/2026-04/12_guid_name.pdf" -> "name.pdf"
        private static string FileName(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";

            string name = path.Split('/').Last();
            var parts = name.Split('_');
            return parts.Length > 2 ? string.Join("_", parts.Skip(2)) : name;
        }

        private static int Lines(string text, int charsPerLine)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            return text.Split('\n').Sum(p => Math.Max(1, (int)Math.Ceiling(p.Length / (double)charsPerLine)));
        }

        private static void Put(ExcelWorksheet ws, int row, int fromCol, int toCol, string text, bool center)
        {
            using (var rng = ws.Cells[row, fromCol, row, toCol])
            {
                if (toCol > fromCol) rng.Merge = true;

                rng.Style.Font.Name = "Calibri";
                rng.Style.Font.Size = 9;
                rng.Style.HorizontalAlignment = center ? ExcelHorizontalAlignment.Center : ExcelHorizontalAlignment.Left;
                rng.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                rng.Style.WrapText = true;
                rng.Style.Border.Top.Style = ExcelBorderStyle.Thin;
                rng.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                rng.Style.Border.Left.Style = ExcelBorderStyle.Thin;
                rng.Style.Border.Right.Style = ExcelBorderStyle.Thin;
            }

            ws.Cells[row, fromCol].Value = text ?? "";
        }
    }
}