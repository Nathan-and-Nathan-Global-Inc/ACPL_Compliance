using CommonClassLibrary;
using MasterClass.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using NPoco;
using OfficeOpenXml;
using OfficeOpenXml.FormulaParsing.Excel.Functions.DateTime;
using OfficeOpenXml.Style;
using SupermarketRepository;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace compliance.Controllers
{
    public class LegalActTransController : Controller
    {
        private readonly DBClass _db;
        private readonly ILogger<LegalActTransController> _logger;
        private readonly MasterCrudClass _masterCrudClass;
        public readonly ILogger<MasterRepository> masterlogger;
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;

        public LegalActTransController(ILogger<LegalActTransController> logger, DBClass db, ILogger<MasterRepository> _masterlogger, MasterCrudClass masterClass, IConfiguration config, IWebHostEnvironment env)
        {
            _config = config;
            _env = env;
            _logger = logger;
            _db = db;
            _masterCrudClass = masterClass;
            masterlogger = _masterlogger;
        }

        // =====================================================================
        // Index
        // =====================================================================

        // GET: /LegalActTrans
        public IActionResult Index()
        {
            try
            {
                var Legalacts = _db.SelectAll<Class_legal_act_hdr>()
                    .OrderByDescending(t => t.fin_year)
                    .ThenByDescending(t => t.month)
                    .ToList();
                return View(Legalacts);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Legal Acts");
                TempData["msg"] = "Error loading Legal Acts";
                return View(Enumerable.Empty<Class_legal_act_hdr>());
            }
        }

        // =====================================================================
        // Create
        // =====================================================================

        // GET: /LegalActTrans/Create            (current financial year)
        // GET: /LegalActTrans/Create?fin_year=2027-2028   (next year, opened when the current one is completed)
        public IActionResult Create(string fin_year = null)
        {
            var st = HttpContext.Session.GetString("User");
            Class_employees clsemp = JsonConvert.DeserializeObject<Class_employees>(st);
            ViewBag.entry_by = clsemp.empl_name;

            SetLegalActUploadViewBag();

            var model = new Class_legal_act_hdr { };

            // Only the current or the next financial year can be requested here
            string current = CurrentLegalActFinYear();
            string next = NextLegalActFinYear(current);

            if (fin_year == current || fin_year == next)
                model.fin_year = fin_year;

            ViewBag.NextFinYear = next;

            return View(model);
        }

        private static string CurrentLegalActFinYear()
        {
            int start = DateTime.Today.Month >= 4 ? DateTime.Today.Year : DateTime.Today.Year - 1;
            return $"{start}-{start + 1}";
        }

        // "2026-2027" -> "2027-2028"
        private static string NextLegalActFinYear(string finYear)
        {
            var p = (finYear ?? "").Split('-');
            return p.Length == 2 && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b)
                ? $"{a + 1}-{b + 1}" : null;
        }

        // "2027-2028" -> "2026-2027"
        private static string PreviousLegalActFinYear(string finYear)
        {
            var p = (finYear ?? "").Split('-');
            return p.Length == 2 && int.TryParse(p[0], out int a) && int.TryParse(p[1], out int b)
                ? $"{a - 1}-{b - 1}" : null;
        }

        // POST: /LegalActTrans/SaveLegalAct  (called by the Create page)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveLegalAct(
            [FromForm] string modelJson,
            [FromForm] string fileMapJson,
            [FromForm] List<IFormFile> files)
        {
            var savedPhysicalPaths = new List<string>();   // removed again if the DB save fails

            try
            {
                var st = HttpContext.Session.GetString("User");
                if (string.IsNullOrEmpty(st))
                    return Unauthorized(new { success = false, message = "Session expired. Please login again." });

                Class_employees clsemp = JsonConvert.DeserializeObject<Class_employees>(st);
                if (clsemp == null)
                    return Unauthorized(new { success = false, message = "Invalid user session." });

                var model = JsonConvert.DeserializeObject<LegalActTransSaveModel>(modelJson ?? "");
                var fileMap = JsonConvert.DeserializeObject<List<LegalActFileMap>>(fileMapJson ?? "")
                              ?? new List<LegalActFileMap>();
                files = files ?? new List<IFormFile>();

                // ---------- request validation ----------
                if (model == null || model.children == null || !model.children.Any())
                    return BadRequest(new { success = false, message = "Please add at least one Legal Act record." });

                if (string.IsNullOrWhiteSpace(model.entry_dt))
                    return BadRequest(new { success = false, message = "Entry Date is required." });

                if (string.IsNullOrWhiteSpace(model.fin_year) || string.IsNullOrWhiteSpace(model.month))
                    return BadRequest(new { success = false, message = "Financial Year and Month are required." });

                if (model.submit_status != "N" && model.submit_status != "Y")
                    return BadRequest(new { success = false, message = "Invalid submission status." });

                // Rows the page marked "NA" for the selected month (kept before the browser's file paths are cleared)
                string naMonthField = GetLegalActMonthField(model.month);
                var naPosted = model.children
                    .Select(c => c != null && naMonthField != null &&
                                 GetLegalActMonthFilePath(c, naMonthField) == LegalActNa)
                    .ToList();

                foreach (var child in model.children)
                {
                    if (child == null || child.legal_act_slno <= 0 || child.group_slno <= 0)
                        return BadRequest(new { success = false, message = "Invalid Legal Act or Group selection." });

                    if (string.IsNullOrWhiteSpace(child.activity_description) ||
                        string.IsNullOrWhiteSpace(child.act_law_rules_name) ||
                        string.IsNullOrWhiteSpace(child.rule_section_applicable) ||
                        string.IsNullOrWhiteSpace(child.regulatory_body))
                        return BadRequest(new { success = false, message = "Legal Act master details are missing." });

                    // Never trust month file paths coming from the browser;
                    // they are set below from the uploaded files only.
                    ClearLegalActMonthFilePaths(child);
                }

                // Verify master records
                var actIds = model.children.Select(x => x.legal_act_slno).Distinct().ToList();
                var validIds = _db.SelectAll<Class_legal_act_master>()
                    .Where(x => !x.del_status && actIds.Contains(x.legal_act_slno))
                    .Select(x => x.legal_act_slno).ToList();
                if (actIds.Except(validIds).Any())
                    return BadRequest(new { success = false, message = "One or more selected Legal Act records are invalid or inactive." });

                // "Not Applicable" rows (ticked on the page, or renewal not applicable in the master)
                string naError = ApplyLegalActNotApplicable(model, naPosted, fileMap);
                if (naError != null)
                    return BadRequest(new { success = false, message = naError });

                // The first entry of a financial year is always April
                if (!IsLegalActFirstMonth(model.fin_year, model.month))
                    return BadRequest(new { success = false, message = "The first entry of a financial year must be for April." });

                // One header per financial year; the next months are entered through Edit
                var duplicateHeader = _db.GetDatabase().FirstOrDefault<Class_legal_act_hdr>(
                    "WHERE fin_year = @0", model.fin_year);
                if (duplicateHeader != null)
                    return BadRequest(new { success = false, message = "Data already present for financial year " + model.fin_year + ". Use the next month entry link in the list." });

                // Submit rules: every field except month files and remarks, plus the selected month file for every row
                if (model.submit_status == "Y")
                {
                    string submitError = ValidateLegalActMandatoryFields(model, GetLegalActNonRenewalIds())
                                         ?? ValidateLegalActMonthFilesForSubmit(model, fileMap, null);
                    if (submitError != null)
                        return BadRequest(new { success = false, message = submitError });
                }

                // ---------- file validation + save to disk ----------
                string uploadError = ValidateLegalActUploads(model, fileMap, files);
                if (uploadError != null)
                    return BadRequest(new { success = false, message = uploadError });

                StoreLegalActFiles(model, fileMap, files, savedPhysicalPaths);

                // ---------- header ----------
                var header = new Class_legal_act_hdr
                {
                    entry_by = clsemp.empl_name,
                    entry_dt = model.entry_dt,
                    created_by = clsemp.empl_slno,
                    created_dt = DateTime.Now,
                    fin_year = model.fin_year,
                    month = model.month,
                    submit_status = model.submit_status,
                    is_not_applicable = model.is_not_applicable,// review changes
                    submitted_by = model.submit_status == "Y" ? clsemp.empl_name : "",
                    submitted_dt = model.submit_status == "Y" ? DateTime.Now.ToString("yyyy-MM-dd") : ""
                };

                // ---------- save header + children atomically ----------
                var database = _db.GetDatabase();
                int headerId;

                using (var transaction = database.GetTransaction())
                {
                    headerId = Convert.ToInt32(database.Insert(header));
                    if (headerId <= 0)
                        throw new Exception("Unable to generate Legal Act Header ID.");

                    foreach (var child in model.children)
                    {
                        child.legal_act_hdr_slno = headerId;
                        child.fin_year = model.fin_year;
                        child.month = model.month;
                        child.submit_status = model.submit_status;
                        child.submitted_by = model.submit_status == "Y" ? clsemp.empl_name : "";
                        child.submitted_dt = model.submit_status == "Y" ? DateTime.Now.ToString("yyyy-MM-dd") : "";
                        child.legal_act_chd_slno = 0;   // identity column

                        database.Insert(child);
                    }

                    transaction.Complete();
                }

                return Json(new
                {
                    success = true,
                    headerId = headerId,
                    message = model.submit_status == "Y"
                        ? "Legal Act data submitted successfully."
                        : "Legal Act data saved successfully."
                });
            }
            catch (Exception ex)
            {
                // DB failed -> remove files already written so no orphans remain
                foreach (var p in savedPhysicalPaths)
                {
                    try { if (System.IO.File.Exists(p)) System.IO.File.Delete(p); } catch { }
                }

                _logger.LogError(ex, "Error saving Legal Act transaction");
                return StatusCode(500, new { success = false, message = "Error while saving Legal Act data." });
            }
        }

        // =====================================================================
        // Edit
        // =====================================================================

        // GET: /LegalActTrans/Edit?sl=5
        [HttpGet]
        public IActionResult Edit(int sl, string month)
        {
            var anchor = _db.SelectById<Class_legal_act_hdr>(sl);

            if (anchor == null)
                return NotFound();

            // Every month of a financial year has its own header (oldest -> latest)
            var headers = GetLegalActYearHeaders(anchor.fin_year);
            var latest = headers.Last();
            string latestMonth = LegalActHdrMonth(latest);

            // Month that can be entered now: the draft month, or the month after the last submitted one (null after March)
            string openMonth = latest.submit_status == "Y" ? NextLegalActMonth(latestMonth) : latestMonth;

            string requested = string.IsNullOrWhiteSpace(month) ? (openMonth ?? latestMonth) : month;

            if (!IsLegalActMonthInFinYear(anchor.fin_year, requested))
                requested = openMonth ?? latestMonth;

            if (openMonth != null && string.CompareOrdinal(requested, openMonth) > 0)
                requested = openMonth;

            var target = headers.FirstOrDefault(h => LegalActHdrMonth(h) == requested);

            if (target == null && requested != openMonth)
            {
                requested = openMonth ?? latestMonth;
                target = headers.FirstOrDefault(h => LegalActHdrMonth(h) == requested);
            }

            Class_legal_act_hdr model = target;

            if (model == null)
            {
                // Next month, not entered yet: the header is created when it is first saved
                string entryBy = latest.entry_by;
                var st = HttpContext.Session.GetString("User");
                if (!string.IsNullOrEmpty(st))
                {
                    var emp = JsonConvert.DeserializeObject<Class_employees>(st);
                    if (emp != null) entryBy = emp.empl_name;
                }

                model = new Class_legal_act_hdr
                {
                    legal_act_hdr_slno = latest.legal_act_hdr_slno,   // used to find the financial year's records
                    fin_year = latest.fin_year,
                    month = requested,
                    entry_by = entryBy,
                    entry_dt = DateTime.Today.ToString("yyyy-MM-dd"),
                    submit_status = "N"
                };
            }

            // Only the open month is editable; earlier (submitted) months are view only
            ViewBag.EditMonth = requested;
            ViewBag.ViewOnly = openMonth == null || requested != openMonth;
            SetLegalActUploadViewBag();

            return View(model);
        }

        // POST: /LegalActTrans/UpdateLegalAct  (called by the Edit page)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateLegalAct(
            [FromForm] int id,
            [FromForm] string modelJson,
            [FromForm] string fileMapJson,
            [FromForm] List<IFormFile> files)
        {
            var savedPhysicalPaths = new List<string>();   // new files, removed again if the DB save fails
            var replacedRelPaths = new List<string>();     // old files, removed only after the DB save succeeds

            try
            {
                var st = HttpContext.Session.GetString("User");
                if (string.IsNullOrEmpty(st))
                    return Unauthorized(new { success = false, message = "Session expired. Please login again." });

                Class_employees clsemp = JsonConvert.DeserializeObject<Class_employees>(st);
                if (clsemp == null)
                    return Unauthorized(new { success = false, message = "Invalid user session." });

                var model = JsonConvert.DeserializeObject<LegalActTransSaveModel>(modelJson ?? "");
                var fileMap = JsonConvert.DeserializeObject<List<LegalActFileMap>>(fileMapJson ?? "")
                              ?? new List<LegalActFileMap>();
                files = files ?? new List<IFormFile>();

                // ---------- request validation ----------
                if (model == null || model.children == null || !model.children.Any())
                    return BadRequest(new { success = false, message = "Please add at least one Legal Act record." });

                if (string.IsNullOrWhiteSpace(model.entry_dt))
                    return BadRequest(new { success = false, message = "Entry Date is required." });

                if (string.IsNullOrWhiteSpace(model.fin_year) || string.IsNullOrWhiteSpace(model.month))
                    return BadRequest(new { success = false, message = "Financial Year and Month are required." });

                if (model.submit_status != "N" && model.submit_status != "Y")
                    return BadRequest(new { success = false, message = "Invalid submission status." });

                var anchor = _db.SelectById<Class_legal_act_hdr>(id);
                if (anchor == null)
                    return NotFound(new { success = false, message = "Legal Act record not found." });

                // The financial year cannot be changed on Edit
                if (!string.Equals(anchor.fin_year, model.fin_year, StringComparison.Ordinal))
                    return BadRequest(new { success = false, message = "Financial Year does not match this record." });

                var database = _db.GetDatabase();

                // Every month has its own header: find the open month of this financial year
                var headers = GetLegalActYearHeaders(anchor.fin_year);
                var latest = headers.Last();
                string latestMonth = LegalActHdrMonth(latest);
                string openMonth = latest.submit_status == "Y" ? NextLegalActMonth(latestMonth) : latestMonth;

                if (!string.Equals(openMonth, model.month, StringComparison.Ordinal))
                    return BadRequest(new { success = false, message = "This month is not open for entry." });

                string selectedMonthField = GetLegalActMonthField(model.month);
                if (selectedMonthField == null || !IsLegalActMonthInFinYear(model.fin_year, model.month))
                    return BadRequest(new { success = false, message = "The selected month is outside the financial year." });

                // Rows the page marked "NA" for the selected month (kept before the browser's file paths are cleared)
                string naMonthField = GetLegalActMonthField(model.month);
                var naPosted = model.children
                    .Select(c => c != null && naMonthField != null &&
                                 GetLegalActMonthFilePath(c, naMonthField) == LegalActNa)
                    .ToList();

                foreach (var child in model.children)
                {
                    if (child == null || child.legal_act_slno <= 0 || child.group_slno <= 0)
                        return BadRequest(new { success = false, message = "Invalid Legal Act or Group selection." });

                    if (string.IsNullOrWhiteSpace(child.activity_description) ||
                        string.IsNullOrWhiteSpace(child.act_law_rules_name) ||
                        string.IsNullOrWhiteSpace(child.rule_section_applicable) ||
                        string.IsNullOrWhiteSpace(child.regulatory_body))
                        return BadRequest(new { success = false, message = "Legal Act master details are missing." });

                    // Never trust month file paths coming from the browser;
                    // they are set below from the uploaded files only.
                    ClearLegalActMonthFilePaths(child);
                }

                var actIds = model.children.Select(x => x.legal_act_slno).Distinct().ToList();
                var validIds = _db.SelectAll<Class_legal_act_master>()
                    .Where(x => !x.del_status && actIds.Contains(x.legal_act_slno))
                    .Select(x => x.legal_act_slno).ToList();
                if (actIds.Except(validIds).Any())
                    return BadRequest(new { success = false, message = "One or more selected Legal Act records are invalid or inactive." });

                // "Not Applicable" rows (ticked on the page, or renewal not applicable in the master)
                string naError = ApplyLegalActNotApplicable(model, naPosted, fileMap);
                if (naError != null)
                    return BadRequest(new { success = false, message = naError });

                // This month's header (draft saved earlier) and the previous month's header
                var targetHeader = headers.FirstOrDefault(h => LegalActHdrMonth(h) == model.month);
                var priorHeader = headers
                    .Where(h => string.CompareOrdinal(LegalActHdrMonth(h), model.month) < 0)
                    .LastOrDefault();

                var existingChildren = targetHeader != null
                    ? database.Fetch<Class_legal_act_child>("WHERE legal_act_hdr_slno = @0", targetHeader.legal_act_hdr_slno)
                    : new List<Class_legal_act_child>();

                var priorChildren = priorHeader != null
                    ? database.Fetch<Class_legal_act_child>("WHERE legal_act_hdr_slno = @0", priorHeader.legal_act_hdr_slno)
                    : new List<Class_legal_act_child>();

                // Submit rules: every field except month files and remarks, plus the selected month file for every row
                if (model.submit_status == "Y")
                {
                    string submitError = ValidateLegalActMandatoryFields(model, GetLegalActNonRenewalIds())
                                         ?? ValidateLegalActMonthFilesForSubmit(model, fileMap, existingChildren);
                    if (submitError != null)
                        return BadRequest(new { success = false, message = submitError });
                }

                // ---------- file validation + save to disk ----------
                string uploadError = ValidateLegalActUploads(model, fileMap, files);
                if (uploadError != null)
                    return BadRequest(new { success = false, message = uploadError });

                StoreLegalActFiles(model, fileMap, files, savedPhysicalPaths);

                // ---------- header + children atomically ----------
                int targetId;

                using (var transaction = database.GetTransaction())
                {
                    Class_legal_act_hdr header = targetHeader ?? new Class_legal_act_hdr
                    {
                        entry_by = clsemp.empl_name,
                        entry_dt = model.entry_dt,
                        created_by = clsemp.empl_slno,
                        created_dt = DateTime.Now,
                        fin_year = model.fin_year
                    };

                    header.month = model.month;
                    header.submit_status = model.submit_status;
                    header.is_not_applicable = model.is_not_applicable;
                    header.submitted_by = model.submit_status == "Y" ? clsemp.empl_name : "";
                    header.submitted_dt = model.submit_status == "Y" ? DateTime.Now.ToString("yyyy-MM-dd") : "";

                    if (targetHeader == null)
                    {
                        // First save of this month: a NEW header, earlier months stay untouched
                        targetId = Convert.ToInt32(database.Insert(header));
                        if (targetId <= 0)
                            throw new Exception("Unable to generate Legal Act Header ID.");
                    }
                    else
                    {
                        header.modified_dt = DateTime.Now;
                        database.Update(header);
                        targetId = header.legal_act_hdr_slno;
                    }

                    foreach (var posted in model.children)
                    {
                        var existing = existingChildren
                            .FirstOrDefault(x => x.legal_act_slno == posted.legal_act_slno);

                        string newPath = GetLegalActMonthFilePath(posted, selectedMonthField);

                        if (existing == null)
                        {
                            // New row for this month; the earlier months' files are carried from the previous month
                            var prior = priorChildren.FirstOrDefault(x => x.legal_act_slno == posted.legal_act_slno);
                            if (prior != null)
                                CopyLegalActOtherMonthFiles(prior, posted, selectedMonthField);

                            posted.legal_act_chd_slno = 0;   // identity column
                            posted.legal_act_hdr_slno = targetId;
                            posted.fin_year = model.fin_year;
                            posted.month = model.month;
                            posted.submit_status = header.submit_status;
                            posted.submitted_by = header.submit_status == "Y" ? header.submitted_by : "";
                            posted.submitted_dt = header.submit_status == "Y" ? header.submitted_dt : "";

                            database.Insert(posted);
                            continue;
                        }

                        CopyLegalActEditableFields(posted, existing);

                        // A new upload replaces the old file of the selected month; other months stay as they are
                        string oldPath = GetLegalActMonthFilePath(existing, selectedMonthField);

                        if (!string.IsNullOrEmpty(newPath))
                        {
                            if (!string.IsNullOrEmpty(oldPath) && oldPath != LegalActNa)
                                replacedRelPaths.Add(oldPath);

                            SetLegalActMonthFilePath(existing, selectedMonthField, newPath);
                        }
                        else if (oldPath == LegalActNa)
                        {
                            // "Not Applicable" was un-ticked: back to no file
                            SetLegalActMonthFilePath(existing, selectedMonthField, null);
                        }

                        existing.fin_year = model.fin_year;
                        existing.month = model.month;
                        existing.submit_status = header.submit_status;
                        existing.submitted_by = header.submit_status == "Y" ? header.submitted_by : "";
                        existing.submitted_dt = header.submit_status == "Y" ? header.submitted_dt : "";

                        database.Update(existing);
                    }

                    transaction.Complete();
                }

                // DB committed: now remove the files that were replaced (best effort)
                foreach (var rel in replacedRelPaths)
                {
                    try
                    {
                        string phys = ResolveLegalActPhysicalPath(rel);
                        if (phys != null) System.IO.File.Delete(phys);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not delete replaced file {path}", rel);
                    }
                }

                return Json(new
                {
                    success = true,
                    headerId = targetId,
                    message = model.submit_status == "Y"
                        ? "Legal Act data submitted successfully."
                        : "Legal Act data updated successfully."
                });
            }
            catch (Exception ex)
            {
                foreach (var p in savedPhysicalPaths)
                {
                    try { if (System.IO.File.Exists(p)) System.IO.File.Delete(p); } catch { }
                }

                _logger.LogError(ex, "Error updating Legal Act transaction");
                return StatusCode(500, new { success = false, message = "Error while saving Legal Act data." });
            }
        }

        // =====================================================================
        // Delete
        // =====================================================================
        // POST: /LegalActTrans/Delete   (called by the list page)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Delete(int id)
        {
            var filesToRemove = new List<string>();

            try
            {
                var hdr = _db.SelectById<Class_legal_act_hdr>(id);
                if (hdr == null)
                    return Json(new { success = false, message = "Record not found." });

                if (hdr.submit_status == "Y")
                    return Json(new { success = false, message = "Submitted records cannot be deleted." });

                var database = _db.GetDatabase();

                // Files uploaded for THIS month only (other months' paths on the row are
                // copies of the previous month's files and must stay on disk).
                string monthField = GetLegalActMonthField(LegalActHdrMonth(hdr));
                if (monthField != null)
                {
                    var children = database.Fetch<Class_legal_act_child>(
                        "WHERE legal_act_hdr_slno = @0", id);

                    foreach (var c in children)
                    {
                        string rel = GetLegalActMonthFilePath(c, monthField);
                        if (!string.IsNullOrWhiteSpace(rel)) filesToRemove.Add(rel);
                    }
                }

                using (var tx = database.GetTransaction())
                {
                    // children first, then the header
                    database.Execute("DELETE FROM legal_act_child WHERE legal_act_hdr_slno = @0", id);
                    database.Execute("DELETE FROM legal_act_hdr   WHERE legal_act_hdr_slno = @0", id);
                    tx.Complete();
                }

                //// DB committed: remove this month's uploaded files (best effort)
                //foreach (var rel in filesToRemove)
                //{
                //    try
                //    {
                //        string phys = Path.Combine(_env.WebRootPath,
                //            rel.Replace("/", Path.DirectorySeparatorChar.ToString()));
                //        if (System.IO.File.Exists(phys)) System.IO.File.Delete(phys);
                //    }
                //    catch (Exception ex)
                //    {
                //        _logger.LogWarning(ex, "Could not delete file {path}", rel);
                //    }
                //}

                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting Legal Act {id}", id);
                return Json(new { success = false, message = "Error deleting the record." });
            }
        }

        // =====================================================================
        // Lookups used by the Create / Edit pages
        // =====================================================================

        public List<Class_employees> GetEmployeesList()
        {
            try
            {
                var st = HttpContext.Session.GetString("User");
                Class_employees clsemp = JsonConvert.DeserializeObject<Class_employees>(st);
                using (MasterRepository mr = new MasterRepository(_masterCrudClass, masterlogger))
                {
                    List<Class_employees> lst = mr.EmployeeList((int)clsemp.plant_slno).ToList();
                    return lst;
                }
            }
            catch (Exception ex)
            {
                // Handle error and log it
                ElmahCore.ElmahExtensions.RaiseError(ex);
                throw;
            }
        }

        public List<Class_department> GetDeptList()
        {
            try
            {
                var st = HttpContext.Session.GetString("User");
                Class_employees clsemp = JsonConvert.DeserializeObject<Class_employees>(st);
                using (MasterRepository mr = new MasterRepository(_masterCrudClass, masterlogger))
                {
                    List<Class_department> lst = mr.DepartmentList().ToList();
                    return lst;
                }
            }
            catch (Exception ex)
            {
                // Handle error and log it
                ElmahCore.ElmahExtensions.RaiseError(ex);
                throw;
            }
        }

        [HttpGet]
        public IActionResult GetLegalActMasterList()
        {
            try
            {
                var Legalacts = _db.SelectAll<Class_legal_act_master>()
                    .Where(x => !x.del_status)
                    .Select(x => new
                    {
                        legal_act_slno = x.legal_act_slno,
                        group_slno = x.group_slno,
                        group_desc = x.group_desc,
                        activity_description = x.activity_description,
                        act_law_rules_name = x.act_law_rules_name,
                        amendment_version_date_year = x.amendment_version_date_year,
                        rule_section_applicable = x.rule_section_applicable,
                        regulatory_body = x.regulatory_body,
                        is_renewal_appl = x.is_renewal_appl
                    })
                    .ToList();

                return Json(Legalacts);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Legal Act master records");
                return StatusCode(500, "Error loading Legal Act master records");
            }
        }

        // Create screen: master rows. When the previous financial year has data, the values of its
        // last month are carried into every row (month files, remarks and status start empty).
        // GET: /LegalActTrans/GetLegalActCreateList?fin_year=2027-2028
        [HttpGet]
        public IActionResult GetLegalActCreateList(string fin_year)
        {
            try
            {
                var prevByAct = new Dictionary<int, Class_legal_act_child>();

                string prevFy = PreviousLegalActFinYear(fin_year);
                var prevHeader = prevFy == null ? null : GetLegalActYearHeaders(prevFy).LastOrDefault();

                if (prevHeader != null)
                {
                    foreach (var g in _db.SelectAll<Class_legal_act_child>()
                                 .Where(x => x.legal_act_hdr_slno == prevHeader.legal_act_hdr_slno)
                                 .GroupBy(x => x.legal_act_slno))
                    {
                        prevByAct[g.Key] = g.OrderByDescending(x => x.legal_act_chd_slno).First();
                    }
                }

                var list = _db.SelectAll<Class_legal_act_master>()
                    .Where(x => !x.del_status)
                    .Select(x =>
                    {
                        prevByAct.TryGetValue(x.legal_act_slno, out var p);

                        return new
                        {
                            legal_act_slno = x.legal_act_slno,
                            group_slno = x.group_slno,
                            group_desc = x.group_desc,
                            activity_description = x.activity_description,
                            act_law_rules_name = x.act_law_rules_name,
                            amendment_version_date_year = x.amendment_version_date_year,
                            rule_section_applicable = x.rule_section_applicable,
                            regulatory_body = x.regulatory_body,
                            is_renewal_appl = x.is_renewal_appl,

                            form_no = p?.form_no,
                            freq_renewal = p?.freq_renewal,
                            freq = p?.freq,
                            freq_returns = p?.freq_returns,
                            date_of_filing = p?.date_of_filing,
                            valid_from = p?.valid_from,
                            valid_upto = p?.valid_upto,
                            next_due_date = p?.next_due_date,
                            responsibility = p?.responsibility,
                            responsible_person = p?.responsible_person
                        };
                    })
                    .ToList();

                return Json(list);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Legal Act create list");
                return StatusCode(500, "Error loading Legal Act master records");
            }
        }

        // Saved rows of one header merged with the latest master text.
        // Property names are lower case on purpose so they are identical
        // whatever JSON casing the app uses (the Edit page reads v.apr, v.may ...).
        [HttpGet]
        public IActionResult GetLegalActChildList(int sl, string month = null)
        {
            try
            {
                var anchor = _db.SelectById<Class_legal_act_hdr>(sl);
                if (anchor == null)
                    return NotFound(new { success = false, message = "Legal Act record not found." });

                // Every month has its own header
                var headers = GetLegalActYearHeaders(anchor.fin_year);

                if (string.IsNullOrWhiteSpace(month))
                    month = LegalActHdrMonth(headers.Last());

                // This month's header, else the previous month's (values carried forward)
                var target = headers.FirstOrDefault(h => LegalActHdrMonth(h) == month);
                var source = target ?? headers
                    .Where(h => string.CompareOrdinal(LegalActHdrMonth(h), month) < 0)
                    .LastOrDefault();

                bool isExact = target != null;

                var picked = new Dictionary<int, Class_legal_act_child>();
                if (source != null)
                {
                    foreach (var g in _db.SelectAll<Class_legal_act_child>()
                        .Where(x => x.legal_act_hdr_slno == source.legal_act_hdr_slno)
                        .GroupBy(x => x.legal_act_slno))
                    {
                        picked[g.Key] = g.OrderByDescending(x => x.legal_act_chd_slno).First();
                    }
                }

                var children = (
                    from master in _db.SelectAll<Class_legal_act_master>()
                        .Where(x => !x.del_status)

                    let child = picked.ContainsKey(master.legal_act_slno) ? picked[master.legal_act_slno] : null

                    select new
                    {
                        legal_act_chd_slno = (child != null && isExact) ? child.legal_act_chd_slno : 0,
                        legal_act_hdr_slno = sl,

                        // Always the latest master values
                        group_slno = master.group_slno,
                        group_desc = master.group_desc,
                        activity_description = master.activity_description,
                        act_law_rules_name = master.act_law_rules_name,
                        amendment_version_date_year = master.amendment_version_date_year,
                        rule_section_applicable = master.rule_section_applicable,
                        regulatory_body = master.regulatory_body,

                        // Saved child values (null when this master has no row yet)
                        form_no = child != null ? child.form_no : null,
                        freq_renewal = child != null ? child.freq_renewal : null,
                        freq_returns = child != null ? child.freq_returns : null,
                        freq_entry_submission = child != null ? child.freq_entry_submission : null,
                        freq = child != null ? child.freq : null,
                        date_of_filing = child != null ? child.date_of_filing : null,
                        valid_from = child != null ? child.valid_from : null,
                        valid_upto = child != null ? child.valid_upto : null,
                        next_due_date = child != null ? child.next_due_date : null,

                        responsibility = child != null ? child.responsibility : null,
                        dept_slno = child != null ? child.dept_slno : (int?)null,
                        responsible_person = child != null ? child.responsible_person : null,
                        resp_Slno = child != null ? child.resp_Slno : (int?)null,

                        apr = child != null ? child.Apr : null,
                        may = child != null ? child.May : null,
                        jun = child != null ? child.Jun : null,
                        jul = child != null ? child.Jul : null,
                        aug = child != null ? child.Aug : null,
                        sep = child != null ? child.Sep : null,
                        oct = child != null ? child.Oct : null,
                        nov = child != null ? child.Nov : null,
                        dec = child != null ? child.Dec : null,
                        jan = child != null ? child.Jan : null,
                        feb = child != null ? child.Feb : null,
                        mar = child != null ? child.Mar : null,

                        status = (child != null && isExact) ? child.status : null,
                        remarks = (child != null && isExact) ? child.remarks : null,
                        submit_status = (child != null && isExact) ? child.submit_status : null,

                        legal_act_slno = master.legal_act_slno,
                        is_renewal_appl = master.is_renewal_appl
                    }
                ).ToList();

                return Json(children);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Legal Act child records");

                return StatusCode(500, new
                {
                    success = false,
                    message = "Error loading Legal Act records."
                });
            }
        }

        // GET: /LegalActTrans/CheckFinYear?fin_year=2025-2026
        // Used by the Create page: a year that already has data is opened in Edit instead.
        [HttpGet]
        public IActionResult CheckFinYear(string fin_year)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(fin_year))
                    return Json(new { exists = false });

                var latest = GetLegalActYearHeaders(fin_year).LastOrDefault();

                if (latest == null)
                    return Json(new { exists = false });

                return Json(new
                {
                    exists = true,
                    message = "Data already present for financial year " + fin_year + ". Opening it for editing.",
                    id = latest.legal_act_hdr_slno
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking Legal Act financial year.");
                return StatusCode(500, new { message = "Unable to check the financial year." });
            }
        }

        // =====================================================================
        // Add New (checks that the current financial year has no record yet)
        // =====================================================================

        [HttpGet]
        public IActionResult AddNew()
        {
            try
            {
                DateTime today = DateTime.Today;

                int startYear = today.Month >= 4
                    ? today.Year
                    : today.Year - 1;

                string financialYear = $"{startYear}-{startYear + 1}";

                var database = _db.GetDatabase();

                var existingRecord = GetLegalActYearHeaders(financialYear).LastOrDefault();

                if (existingRecord != null)
                {
                    string editUrl = Url.Action("Edit", "LegalActTrans",
                        new { sl = existingRecord.legal_act_hdr_slno });

                    // Month that can be entered now (null once March is submitted)
                    string editMonth = GetLegalActEditMonth(existingRecord);

                    if (editMonth == null)
                    {
                        // Financial year completed: continue with April of the next year
                        string nextFy = NextLegalActFinYear(financialYear);
                        var nextHeader = GetLegalActYearHeaders(nextFy).LastOrDefault();

                        string nextUrl = nextHeader != null
                            ? Url.Action("Edit", "LegalActTrans", new { sl = nextHeader.legal_act_hdr_slno })
                            : Url.Action("Create", "LegalActTrans", new { fin_year = nextFy });

                        int nextStartYear = int.Parse(nextFy.Split('-')[0]);

                        return Json(new
                        {
                            exists = true,
                            message = "Financial year " + financialYear + " is completed. Click OK to enter April "
                                      + nextStartYear + " (financial year " + nextFy + ").",
                            redirectUrl = nextUrl
                        });
                    }

                    // The current month is still a draft: finish it first
                    if (existingRecord.submit_status != "Y")
                    {
                        return Json(new
                        {
                            exists = true,
                            message = LegalActMonthLabel(editMonth) + " entry is saved as draft. Please complete and submit it first.",
                            redirectUrl = editUrl
                        });
                    }

                    // The previous month is submitted: open the next month with the previous values loaded
                    return Json(new
                    {
                        exists = false,
                        redirectUrl = editUrl
                    });
                }

                return Json(new
                {
                    exists = false,
                    redirectUrl = Url.Action("Create", "LegalActTrans")
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking Legal Act financial year.");

                return StatusCode(500, new
                {
                    message = "Unable to check the financial year."
                });
            }
        }

        // =====================================================================
        // Report
        // =====================================================================

        // GET: /LegalActTrans/DownloadReport?sl=5
        [HttpGet]
        public IActionResult DownloadReport(int sl)
        {
            try
            {
                var header = _db.SelectById<Class_legal_act_hdr>(sl);
                if (header == null)
                    return NotFound();

                // Saved rows of this header, with the latest master text (same as Edit screen)
                var rows = (
                    from master in _db.SelectAll<Class_legal_act_master>().Where(x => !x.del_status)
                    join child in _db.SelectAll<Class_legal_act_child>().Where(x => x.legal_act_hdr_slno == sl)
                        on master.legal_act_slno equals child.legal_act_slno
                    orderby master.legal_act_slno
                    select new { master, child }
                ).ToList();

                // Header values from appsettings.json
                string formatNo = _config["LegalActReport:FormatNo"] ?? "";
                string formatRev = _config["LegalActReport:FormatRevNo"] ?? "";
                string formatRevDt = _config["LegalActReport:FormatRevDate"] ?? "";

                // Format Rev, Date -> "1, 06.12.2019" (date always written as dd.MM.yyyy)
                string[] revDateFormats =
                {
                    "dd.MM.yyyy", "dd-MM-yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "d.M.yyyy", "d-M-yyyy", "d/M/yyyy"
                };
                if (DateTime.TryParseExact(formatRevDt.Trim(), revDateFormats, CultureInfo.InvariantCulture,
                                           DateTimeStyles.None, out var revDt))
                    formatRevDt = revDt.ToString("dd.MM.yyyy");

                string formatRevText = string.IsNullOrWhiteSpace(formatRevDt)
                    ? formatRev.Trim()
                    : $"{formatRev.Trim()}, {formatRevDt}";

                string templateDir = Path.Combine(_env.WebRootPath, "templates");
                string templatePath = Path.Combine(templateDir, "Legal_Act_Report.xlsx");

                if (!System.IO.File.Exists(templatePath))
                    templatePath = Path.Combine(templateDir, "Legal_Act_Report.xlsx");   // older file name

                if (!System.IO.File.Exists(templatePath))
                {
                    _logger.LogError("Legal Act report template not found: {path}", templatePath);
                    return NotFound("Report template not found.");
                }

                // "Updated on" = last modified, else created
                DateTime? updatedOn = header.modified_dt;
                if (updatedOn == null || updatedOn == DateTime.MinValue)
                    updatedOn = header.created_dt;

                string baseUrl = $"{Request.Scheme}://{Request.Host}";

                using (var tplStream = new MemoryStream(System.IO.File.ReadAllBytes(templatePath)))
                using (var package = new ExcelPackage(tplStream))
                {
                    var ws = package.Workbook.Worksheets[0];

                    // ---- header block: values sit right of the labels (AG1:AI1 ... AG4:AI4) ----
                    ws.Cells["AG1"].Value = formatNo;                                  // Format No
                    ws.Cells["AG2"].Value = formatRevText;             // Format Rev, Date
                    ws.Cells["AG3"].Value = updatedOn.Value.ToString("dd.MM.yyyy");    // Updated on (Date)

                    // ---- financial year in the merged cell above the month columns (BK5:CH5) ----
                    ws.Cells["BK5"].Value = "Financial Year : " + header.fin_year;
                    ws.Cells["BK5:CH5"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                    ws.Cells["BK5:CH5"].Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                    ws.Cells["BK5"].Style.Font.Bold = true;

                    // ---- data rows start at row 7 (rows 5-6 are the column headers) ----
                    // Template columns: A:B=1-2  C:H=3-8  I:P=9-16  Q:T=17-20  U:W=21-23  X:Z=24-26
                    // AA:AC=27-29  AD=30  AE:AG=31-33  AH:AJ=34-36  AK:AM=37-39  AN:AP=40-42
                    // AQ:AU=43-47  AV:AZ=48-52  BA:BE=53-57  BF:BJ=58-62  Apr..Mar=63-86 (2 each)  CI=87
                    int r = 7;
                    int sn = 1;

                    string[] monthFields = { "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", "Jan", "Feb", "Mar" };

                    foreach (var x in rows)
                    {
                        var m = x.master;
                        var c = x.child;

                        string freqRenewal = FormatFrequencyOfRenewal(c.freq_renewal, Convert.ToString(c.freq));

                        PutReportCell(ws, r, 1, 2, sn.ToString(), true);
                        PutReportCell(ws, r, 3, 8, m.activity_description, false);
                        PutReportCell(ws, r, 9, 16, m.act_law_rules_name, false);
                        PutReportCell(ws, r, 17, 20, m.amendment_version_date_year, false);
                        PutReportCell(ws, r, 21, 23, m.rule_section_applicable, true);
                        PutReportCell(ws, r, 24, 26, m.regulatory_body, true);
                        PutReportCell(ws, r, 27, 29, c.responsibility, true);
                        PutReportCell(ws, r, 30, 30, c.responsible_person, true);
                        PutReportCell(ws, r, 31, 33, freqRenewal, true);
                        PutReportCell(ws, r, 34, 36, c.freq_returns, true);
                        PutReportCell(ws, r, 37, 39, c.freq_entry_submission, true);
                        PutReportCell(ws, r, 40, 42, c.form_no, true);
                        PutReportCell(ws, r, 43, 47, FormatReportDate(c.date_of_filing), true);
                        PutReportCell(ws, r, 48, 52, FormatReportDate(c.valid_from), true);
                        PutReportCell(ws, r, 53, 57, FormatReportDate(c.valid_upto), true);
                        PutReportCell(ws, r, 58, 62, FormatReportDate(c.next_due_date), true);

                        // month cells: file name, linked to the uploaded file
                        for (int i = 0; i < 12; i++)
                        {
                            int col = 63 + (i * 2);
                            string rel = GetLegalActMonthFilePath(c, monthFields[i]);

                            PutReportCell(ws, r, col, col + 1, ReportFileName(rel), true);

                            if (!string.IsNullOrEmpty(rel) && rel != LegalActNa)
                            {
                                try
                                {
                                    var cell = ws.Cells[r, col];
                                    cell.Hyperlink = new Uri(baseUrl + Url.Action("DownloadFile", "LegalActTrans", new { path = rel }));
                                    cell.Style.Font.Color.SetColor(System.Drawing.Color.Blue);
                                    cell.Style.Font.UnderLine = true;
                                }
                                catch { /* keep the plain file name if the link cannot be built */ }
                            }
                        }

                        PutReportCell(ws, r, 87, 87, c.status, true);

                        // merged cells do not auto-fit, so estimate the row height from the longest text
                        int lines = new[]
                        {
                            LineCount(m.activity_description, 44),
                            LineCount(m.act_law_rules_name, 58),
                            LineCount(m.amendment_version_date_year, 28),
                            LineCount(m.rule_section_applicable, 20),
                            LineCount(m.regulatory_body, 20),
                            LineCount(c.responsible_person, 12),
                            LineCount(c.form_no, 20)
                        }.Max();
                        ws.Row(r).Height = Math.Max(24, lines * 12.5);

                        r++;
                        sn++;
                    }

                    byte[] bytes = package.GetAsByteArray();
                    string finYear = (header.fin_year ?? "").Replace("/", "-").Replace("\\", "-");
                    string fileName = $"Legal_Act_Report_{finYear}.xlsx";
                    return File(bytes,
                        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        fileName);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating Legal Act report");
                TempData["msg"] = "Error generating report";
                return RedirectToAction(nameof(Index));
            }
        }

        // =====================================================================
        // Models
        // =====================================================================

        public class LegalActFileMap
        {
            public int childIndex { get; set; }
            public string monthField { get; set; }
            public int fileIndex { get; set; }
        }

        public class LegalActTransSaveModel
        {
            public string entry_by { get; set; }
            public string entry_dt { get; set; }
            public string fin_year { get; set; }
            public string month { get; set; }
            public string submit_status { get; set; }
            public bool is_not_applicable { get; set; }

            public List<Class_legal_act_child> children { get; set; }
                = new List<Class_legal_act_child>();
        }

        public class LegalActEditViewModel
        {
            public Class_legal_act_hdr Header { get; set; } = new();
            public List<Class_legal_act_child> Children { get; set; } = new();
        }

        // =====================================================================
        // Report helpers
        // =====================================================================

        // "Months"/"Years" + 6  ->  "6 Months";  1 -> "1 Month"
        private static string FormatFrequencyOfRenewal(string unit, string freq)
        {
            unit = (unit ?? "").Trim();
            freq = (freq ?? "").Trim();

            if (unit == "" && freq == "") return "";

            if (decimal.TryParse(freq, NumberStyles.Any, CultureInfo.InvariantCulture, out var n))
            {
                if (n == 1 && unit.EndsWith("s", StringComparison.OrdinalIgnoreCase))
                    unit = unit.Substring(0, unit.Length - 1);          // Months -> Month

                return $"{n.ToString("0.##", CultureInfo.InvariantCulture)} {unit}".Trim();
            }
            return $"{freq} {unit}".Trim();
        }

        // "uploads/legalact/2026-2027/2026-04/12_guid_name.pdf" -> "name.pdf"
        private static string ReportFileName(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";

            string name = path.Split('/').Last();
            var parts = name.Split('_');
            return parts.Length > 2 ? string.Join("_", parts.Skip(2)) : name;
        }

        // dates are stored as text (dd-MM-yyyy from the grid, sometimes yyyy-MM-dd) -> dd-MM-yyyy
        private static string FormatReportDate(string value)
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

            return value;   // unknown format - show as stored
        }

        private static int LineCount(string text, int charsPerLine)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            return text.Split('\n').Sum(p => Math.Max(1, (int)Math.Ceiling(p.Length / (double)charsPerLine)));
        }

        // writes one (optionally merged) bordered data cell in the template's style
        private static void PutReportCell(ExcelWorksheet ws, int row, int fromCol, int toCol,
                                          string text, bool center)
        {
            using (var rng = ws.Cells[row, fromCol, row, toCol])
            {
                if (toCol > fromCol) rng.Merge = true;

                rng.Style.Font.Name = "Calibri";
                rng.Style.Font.Size = 9;
                rng.Style.HorizontalAlignment = center ? ExcelHorizontalAlignment.Center
                                                       : ExcelHorizontalAlignment.Left;
                rng.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
                rng.Style.WrapText = true;
                rng.Style.Border.Top.Style = ExcelBorderStyle.Thin;
                rng.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
                rng.Style.Border.Left.Style = ExcelBorderStyle.Thin;
                rng.Style.Border.Right.Style = ExcelBorderStyle.Thin;
            }

            ws.Cells[row, fromCol].Value = text ?? "";
        }

        // =====================================================================
        // Upload / month-file helpers
        // =====================================================================

        // =====================================================================
        // Not Applicable (NA) month values
        // =====================================================================

        // Stored in the selected month's column instead of a file path
        private const string LegalActNa = "NA";

        // Sets the selected month to "NA" for rows ticked "Not Applicable" on the page and for
        // rows whose master says renewal is not applicable. Returns an error message or null.
        private string ApplyLegalActNotApplicable(
            LegalActTransSaveModel model,
            List<bool> naPosted,
            List<LegalActFileMap> fileMap)
        {
            string monthField = GetLegalActMonthField(model.month);
            if (monthField == null) return "Invalid month.";

            var nonRenewalIds = _db.SelectAll<Class_legal_act_master>()
                .Where(x => !x.del_status && !x.is_renewal_appl)
                .Select(x => x.legal_act_slno)
                .ToList();

            for (int i = 0; i < model.children.Count; i++)
            {
                var child = model.children[i];

                bool na = (i < naPosted.Count && naPosted[i]) ||
                          nonRenewalIds.Contains(child.legal_act_slno);

                if (!na) continue;

                if (fileMap.Any(m => m.childIndex == i))
                    return $"Row {i + 1}: a file cannot be uploaded when the month is Not Applicable.";

                SetLegalActMonthFilePath(child, monthField, LegalActNa);
            }

            return null;
        }

        // ---------------------------------------------------------------------
        // Upload folder (appsettings.json)
        //   "FileUpload": { "LegalActPath": "D:\\AppFiles\\LegalAct" }
        // Absolute path, or relative to the application folder.
        // Default: <app folder>\Uploads\LegalAct
        // The database keeps "uploads/legalact/{FY}/{yyyy-MM}/{file}" as before, so saved rows keep working.
        // ---------------------------------------------------------------------
        private const string LegalActRelPrefix = "uploads/legalact";

        private string LegalActUploadRoot
        {
            get
            {
                string configured = _config["FileUpload:LegalActPath"];

                if (string.IsNullOrWhiteSpace(configured))
                    return Path.Combine(_env.ContentRootPath, "Uploads", "LegalAct");

                configured = configured.Trim();

                return Path.IsPathRooted(configured)
                    ? configured
                    : Path.Combine(_env.ContentRootPath, configured);
            }
        }

        // Saved path -> physical file. Looks in the configured folder first, then in the old
        // wwwroot location (files uploaded before the folder was configured). Null when not found / unsafe.
        private string ResolveLegalActPhysicalPath(string rel)
        {
            if (string.IsNullOrWhiteSpace(rel) || rel == LegalActNa) return null;

            string clean = rel.Replace("\\", "/").TrimStart('/');

            string inner = clean.StartsWith(LegalActRelPrefix + "/", StringComparison.OrdinalIgnoreCase)
                ? clean.Substring(LegalActRelPrefix.Length + 1)
                : clean;

            string root = Path.GetFullPath(LegalActUploadRoot);
            string primary = Path.GetFullPath(Path.Combine(root, inner));

            if (primary.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(primary))
                return primary;

            if (!string.IsNullOrEmpty(_env.WebRootPath))
            {
                string webRoot = Path.GetFullPath(_env.WebRootPath);
                string legacy = Path.GetFullPath(Path.Combine(webRoot, clean));

                if (legacy.StartsWith(webRoot, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(legacy))
                    return legacy;
            }

            return null;
        }

        // GET: /LegalActTrans/DownloadFile?path=uploads/legalact/2026-2027/2026-04/12_guid_name.pdf
        [HttpGet]
        public IActionResult DownloadFile(string path)
        {
            string physical = ResolveLegalActPhysicalPath(path);

            if (physical == null)
                return NotFound("File not found.");

            // "12_guid_name.pdf" -> "name.pdf"
            string stored = Path.GetFileName(physical);
            var parts = stored.Split('_');
            string downloadName = parts.Length > 2 ? string.Join("_", parts.Skip(2)) : stored;

            new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider()
                .TryGetContentType(stored, out var contentType);

            // inline so PDFs and images open in the browser
            Response.Headers["Content-Disposition"] = "inline; filename=\"" + downloadName.Replace("\"", "") + "\"";

            return PhysicalFile(physical, contentType ?? "application/octet-stream");
        }

        // Upload settings for the Create and Edit views
        private void SetLegalActUploadViewBag()
        {
            var allowed = _config.GetSection("FileUpload:AllowedExtensions").Get<string[]>()
                          ?? new[] { ".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx", ".xls", ".xlsx" };

            long maxBytes = _config.GetValue<long?>("FileUpload:MaxFileSizeBytes") ?? 4 * 1024 * 1024;

            ViewBag.AllowedFileExtensionsJson = JsonConvert.SerializeObject(allowed);
            ViewBag.MaxFileSizeBytes = maxBytes;
            ViewBag.MaxFileSizeMb = maxBytes / (1024 * 1024);
        }

        private static bool IsLegalActMonthField(string monthField)
        {
            return new[]
            {
                "Apr", "May", "Jun", "Jul", "Aug", "Sep",
                "Oct", "Nov", "Dec", "Jan", "Feb", "Mar"
            }.Contains(monthField, StringComparer.OrdinalIgnoreCase);
        }

        // "2026-11" -> "Nov"; null when invalid
        private static string GetLegalActMonthField(string month)
        {
            if (string.IsNullOrWhiteSpace(month)) return null;

            var p = month.Split('-');
            if (p.Length != 2 || !int.TryParse(p[1], out int m) || m < 1 || m > 12) return null;

            return new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun",
                           "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }[m - 1];
        }

        private static string GetLegalActMonthFilePath(Class_legal_act_child child, string monthField)
        {
            switch ((monthField ?? "").Trim())
            {
                case "Apr": return child.Apr;
                case "May": return child.May;
                case "Jun": return child.Jun;
                case "Jul": return child.Jul;
                case "Aug": return child.Aug;
                case "Sep": return child.Sep;
                case "Oct": return child.Oct;
                case "Nov": return child.Nov;
                case "Dec": return child.Dec;
                case "Jan": return child.Jan;
                case "Feb": return child.Feb;
                case "Mar": return child.Mar;
                default: return null;
            }
        }

        private static void SetLegalActMonthFilePath(
            Class_legal_act_child child,
            string monthField,
            string filePath)
        {
            switch ((monthField ?? "").Trim())
            {
                case "Apr": child.Apr = filePath; break;
                case "May": child.May = filePath; break;
                case "Jun": child.Jun = filePath; break;
                case "Jul": child.Jul = filePath; break;
                case "Aug": child.Aug = filePath; break;
                case "Sep": child.Sep = filePath; break;
                case "Oct": child.Oct = filePath; break;
                case "Nov": child.Nov = filePath; break;
                case "Dec": child.Dec = filePath; break;
                case "Jan": child.Jan = filePath; break;
                case "Feb": child.Feb = filePath; break;
                case "Mar": child.Mar = filePath; break;
                default:
                    throw new InvalidOperationException("Invalid Legal Act month field.");
            }
        }

        // "2026-04" -> "2026-05"; null after March (end of the financial year)
        private static string NextLegalActMonth(string month)
        {
            if (string.IsNullOrWhiteSpace(month)) return null;

            var p = month.Split('-');
            if (p.Length != 2 ||
                !int.TryParse(p[0], out int y) ||
                !int.TryParse(p[1], out int m) ||
                m < 1 || m > 12)
                return null;

            if (m == 3) return null;
            if (m == 12) return $"{y + 1}-01";

            return $"{y}-{m + 1:00}";
        }

        // "2026-2027" -> "2026-04"
        private static string GetLegalActFirstMonth(string finYear)
        {
            var p = (finYear ?? "").Split('-');
            return p.Length == 2 && int.TryParse(p[0], out int y) ? $"{y}-04" : null;
        }

        private static bool IsLegalActFirstMonth(string finYear, string month)
        {
            return !string.IsNullOrWhiteSpace(month) && month == GetLegalActFirstMonth(finYear);
        }

        // The month that can be entered now for a header:
        //   draft (N)      -> the month saved in the header (continue it)
        //   submitted (Y)  -> the next month; null once March is submitted
        private static string GetLegalActEditMonth(Class_legal_act_hdr header)
        {
            string current = string.IsNullOrWhiteSpace(header.month)
                ? GetLegalActFirstMonth(header.fin_year)
                : header.month;

            if (header.submit_status != "Y") return current;

            return NextLegalActMonth(current);
        }

        // Month a header belongs to (older headers without a month count as the first month)
        private static string LegalActHdrMonth(Class_legal_act_hdr header)
        {
            return string.IsNullOrWhiteSpace(header.month) ? GetLegalActFirstMonth(header.fin_year) : header.month;
        }

        // All month headers of a financial year, oldest first
        private List<Class_legal_act_hdr> GetLegalActYearHeaders(string finYear)
        {
            return _db.GetDatabase()
                .Fetch<Class_legal_act_hdr>("WHERE fin_year = @0", finYear)
                .OrderBy(h => LegalActHdrMonth(h), StringComparer.Ordinal)
                .ToList();
        }

        private static bool IsLegalActMonthInFinYear(string finYear, string month)
        {
            var fy = (finYear ?? "").Split('-');
            var mp = (month ?? "").Split('-');

            return fy.Length == 2 && mp.Length == 2 &&
                   int.TryParse(fy[0], out int fyStart) &&
                   int.TryParse(mp[0], out int y) &&
                   int.TryParse(mp[1], out int m) &&
                   m >= 1 && m <= 12 &&
                   y == (m >= 4 ? fyStart : fyStart + 1);
        }

        // Copies the file paths of every month except the selected one from the previous month's row
        private static void CopyLegalActOtherMonthFiles(Class_legal_act_child prior, Class_legal_act_child target, string selectedMonthField)
        {
            foreach (var f in new[] { "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", "Jan", "Feb", "Mar" })
            {
                if (string.Equals(f, selectedMonthField, StringComparison.OrdinalIgnoreCase)) continue;
                SetLegalActMonthFilePath(target, f, GetLegalActMonthFilePath(prior, f));
            }
        }

        // "2026-05" -> "May 2026"
        private static string LegalActMonthLabel(string month)
        {
            if (!string.IsNullOrWhiteSpace(month) &&
                DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                       DateTimeStyles.None, out var d))
                return d.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

            return month ?? "";
        }

        // Submit rule: every field except the month files and remarks must be filled.
        // Returns null when valid, otherwise the error message.
        // Master rows where renewal is not applicable: Frequency of Renewal Unit, Frequency and
        // Valid Upto are not mandatory for them.
        private List<int> GetLegalActNonRenewalIds()
        {
            return _db.SelectAll<Class_legal_act_master>()
                .Where(x => !x.del_status && !x.is_renewal_appl)
                .Select(x => x.legal_act_slno)
                .ToList();
        }

        private static string ValidateLegalActMandatoryFields(LegalActTransSaveModel model, List<int> nonRenewalIds)
        {
            for (int i = 0; i < model.children.Count; i++)
            {
                var c = model.children[i];
                var missing = new List<string>();

                void Check(object value, string name)
                {
                    if (string.IsNullOrWhiteSpace(Convert.ToString(value))) missing.Add(name);
                }

                Check(c.form_no, "Form Nos");
                bool renewalApplicable = !nonRenewalIds.Contains(c.legal_act_slno);

                if (renewalApplicable) Check(c.freq_renewal, "Frequency of Renewal");
                Check(c.freq_returns, "Frequency of Returns");
                if (renewalApplicable) Check(c.freq, "Frequency");
                Check(c.date_of_filing, "Date of Filing");
                if (renewalApplicable) Check(c.valid_from, "Valid From");
                if (renewalApplicable) Check(c.valid_upto, "Valid Upto");
                Check(c.next_due_date, "Next Due Date");
                Check(c.responsibility, "Responsibility");
                Check(c.responsible_person, "Responsible Person");
                Check(c.status, "Status");

                if (missing.Count > 0)
                    return $"Row {i + 1}: {string.Join(", ", missing)} required for submission.";
            }

            return null;
        }

        // Submit rule: the selected month's file is mandatory for every row
        // (a new upload, or a file already saved for that month).
        private static string ValidateLegalActMonthFilesForSubmit(
            LegalActTransSaveModel model,
            List<LegalActFileMap> fileMap,
            List<Class_legal_act_child> existingChildren)
        {
            string monthField = GetLegalActMonthField(model.month);
            if (monthField == null) return "Invalid month.";

            for (int i = 0; i < model.children.Count; i++)
            {
                bool hasNew = fileMap.Any(m => m.childIndex == i) ||
                              GetLegalActMonthFilePath(model.children[i], monthField) == LegalActNa;

                bool hasSaved = existingChildren != null && existingChildren.Any(e =>
                    e.legal_act_slno == model.children[i].legal_act_slno &&
                    !string.IsNullOrEmpty(GetLegalActMonthFilePath(e, monthField)));

                if (!hasNew && !hasSaved)
                    return $"Row {i + 1}: the {monthField} file is required for submission.";
            }

            return null;
        }

        private static void ClearLegalActMonthFilePaths(Class_legal_act_child child)
        {
            child.Apr = child.May = child.Jun = child.Jul = child.Aug = child.Sep = null;
            child.Oct = child.Nov = child.Dec = child.Jan = child.Feb = child.Mar = null;
        }

        // Copies only the columns the user can edit; keeps ids, created_*, month files, etc. on the saved row
        private static void CopyLegalActEditableFields(Class_legal_act_child src, Class_legal_act_child dst)
        {
            dst.group_slno = src.group_slno;
            dst.group_desc = src.group_desc;
            dst.activity_description = src.activity_description;
            dst.act_law_rules_name = src.act_law_rules_name;
            dst.amendment_version_date_year = src.amendment_version_date_year;
            dst.rule_section_applicable = src.rule_section_applicable;
            dst.regulatory_body = src.regulatory_body;

            dst.form_no = src.form_no;
            dst.freq_renewal = src.freq_renewal;
            dst.freq_returns = src.freq_returns;
            dst.freq_entry_submission = src.freq_entry_submission;
            dst.freq = src.freq;
            dst.date_of_filing = src.date_of_filing;
            dst.valid_from = src.valid_from;
            dst.valid_upto = src.valid_upto;
            dst.next_due_date = src.next_due_date;
            dst.responsibility = src.responsibility;
            dst.responsible_person = src.responsible_person;
            dst.resp_Slno = src.resp_Slno;

            dst.status = src.status;
            dst.remarks = src.remarks;
        }

        // Returns null when everything is valid, otherwise the error message
        private string ValidateLegalActUploads(
            LegalActTransSaveModel model,
            List<LegalActFileMap> fileMap,
            List<IFormFile> files)
        {
            // Only the selected month's column may carry a file
            string selectedMonthField = GetLegalActMonthField(model.month);
            if (selectedMonthField == null) return "Invalid month.";

            string[] allowedExt = _config.GetSection("FileUpload:AllowedExtensions").Get<string[]>()
                ?? new[] { ".pdf", ".jpg", ".jpeg", ".png", ".doc", ".docx", ".xls", ".xlsx" };
            long maxBytes = _config.GetValue<long?>("FileUpload:MaxFileSizeBytes") ?? 4 * 1024 * 1024;

            var usedCells = new HashSet<string>();

            foreach (var map in fileMap)
            {
                if (map.fileIndex < 0 || map.fileIndex >= files.Count ||
                    map.childIndex < 0 || map.childIndex >= model.children.Count)
                    return "Invalid file mapping.";

                if (!IsLegalActMonthField(map.monthField) ||
                    !string.Equals(map.monthField, selectedMonthField, StringComparison.OrdinalIgnoreCase))
                    return "Files can only be uploaded for the selected month.";

                if (!usedCells.Add(map.childIndex + "|" + map.monthField))
                    return "Only one file is allowed per month.";

                var f = files[map.fileIndex];
                string ext = Path.GetExtension(f.FileName ?? "").ToLowerInvariant();

                if (f.Length <= 0) return $"File '{f.FileName}' is empty.";
                if (f.Length > maxBytes) return $"File '{f.FileName}' exceeds {maxBytes / (1024 * 1024)} MB.";
                if (!allowedExt.Contains(ext, StringComparer.OrdinalIgnoreCase)) return $"File type '{ext}' is not allowed.";
            }

            return null;
        }

        // Writes the uploaded files under wwwroot/uploads/legalact/{FY}/{yyyy-MM}/ and
        // puts the web-relative path into the matching month field of each child
        private void StoreLegalActFiles(
            LegalActTransSaveModel model,
            List<LegalActFileMap> fileMap,
            List<IFormFile> files,
            List<string> savedPhysicalPaths)
        {
            if (fileMap.Count == 0) return;

            string finYearFolder = model.fin_year.Replace("/", "-").Replace("\\", "-");
            string relFolder = Path.Combine(LegalActRelPrefix, finYearFolder, model.month);
            string physFolder = Path.Combine(LegalActUploadRoot, finYearFolder, model.month);
            Directory.CreateDirectory(physFolder);

            foreach (var map in fileMap)
            {
                var f = files[map.fileIndex];
                var child = model.children[map.childIndex];

                string safeName = Path.GetFileName(f.FileName);
                string storedName = $"{child.legal_act_slno}_{Guid.NewGuid():N}_{safeName}";
                string physPath = Path.Combine(physFolder, storedName);

                using (var fs = new FileStream(physPath, FileMode.Create))
                {
                    f.CopyTo(fs);
                }
                savedPhysicalPaths.Add(physPath);

                // store web-relative path (forward slashes) in the month column
                string relPath = Path.Combine(relFolder, storedName).Replace("\\", "/");
                SetLegalActMonthFilePath(child, map.monthField, relPath);
            }
        }
    }
}