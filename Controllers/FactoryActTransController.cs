using CommonClassLibrary;
using MasterClass.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using SupermarketRepository;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;

namespace compliance.Controllers
{
    public class FactoryActTransController : Controller
    {
        private readonly DBClass _db;
        private readonly ILogger<FactoryActTransController> _logger;
        private readonly MasterCrudClass _masterCrudClass;
        public readonly ILogger<MasterRepository> masterlogger;
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;
        public FactoryActTransController(ILogger<FactoryActTransController> logger, DBClass db, ILogger<MasterRepository> _masterlogger, MasterCrudClass masterClass, IConfiguration config, IWebHostEnvironment env)
        {
            _config = config;
            _env = env;
            _logger = logger;
            _db = db;
            _masterCrudClass = masterClass;
            masterlogger = _masterlogger;
        }

        // GET: /Factoryactmaster
        public IActionResult Index()
        {
            try
            {
                var Factoryacts = _db.SelectAll<Class_factory_act_hdr>()
                    .OrderBy(t => t.entry_dt)
                    .ToList();
                return View(Factoryacts);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Factory Acts");
                TempData["msg"] = "Error loading Factory Acts";
                return View(Enumerable.Empty<Class_factory_act_hdr>());
            }
        }

        // GET: /Factory Acts/Create
        public IActionResult Create()
        {
            var st = HttpContext.Session.GetString("User");
            Class_employees clsemp = JsonConvert.DeserializeObject<Class_employees>(st);
            ViewBag.entry_by = clsemp.empl_name;
            return View(new Class_factory_act_hdr { });
        }

        // POST: /Factory Acts/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveFactoryAct([FromBody] FactoryActTransSaveModel model)
        {
            try
            {
                // Get logged-in employee
                var st = HttpContext.Session.GetString("User");

                if (string.IsNullOrEmpty(st))
                {
                    return Unauthorized(new
                    {
                        success = false,
                        message = "Session expired. Please login again."
                    });
                }

                Class_employees clsemp =
                    JsonConvert.DeserializeObject<Class_employees>(st);

                if (clsemp == null)
                {
                    return Unauthorized(new
                    {
                        success = false,
                        message = "Invalid user session."
                    });
                }

                // Validate request
                if (model == null || model.children == null || !model.children.Any())
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Please add at least one Factory Act record."
                    });
                }

                if (string.IsNullOrWhiteSpace(model.entry_dt))
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Entry Date is required."
                    });
                }

                if (model.submit_status != "N" && model.submit_status != "Y")
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Invalid submission status."
                    });
                }

                // Financial Year: required, current or previous two only, one entry per year
                if (string.IsNullOrWhiteSpace(model.fin_year))
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Please select the Financial Year."
                    });
                }

                int curFyStart = DateTime.Today.Month >= 4 ? DateTime.Today.Year : DateTime.Today.Year - 1;
                var allowedFy = new[]
                {
                    $"{curFyStart}-{curFyStart + 1}",
                    $"{curFyStart - 1}-{curFyStart}",
                    $"{curFyStart - 2}-{curFyStart - 1}"
                };

                if (!allowedFy.Contains(model.fin_year))
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Invalid Financial Year."
                    });
                }

                var existingFyHeader = _db.GetDatabase()
                    .FirstOrDefault<Class_factory_act_hdr>("WHERE fin_year = @0", model.fin_year);

                if (existingFyHeader != null)
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Data already present for financial year " + model.fin_year
                    });
                }

                // Validate child records
                foreach (var child in model.children)
                {
                    if (child.factory_act_slno <= 0)
                    {
                        return BadRequest(new
                        {
                            success = false,
                            message = "Invalid Factory Act selected."
                        });
                    }

                    if (string.IsNullOrWhiteSpace(child.legal_requirement) ||
                        string.IsNullOrWhiteSpace(child.compliance_rule_act_reference) ||
                        string.IsNullOrWhiteSpace(child.compliance_approving_authority) ||
                        string.IsNullOrWhiteSpace(child.appointed_competent_person))
                    {
                        return BadRequest(new
                        {
                            success = false,
                            message = "Factory Act master details are missing."
                        });
                    }
                }

                // Verify selected Factory Act master records
                var factoryActIds = model.children
                    .Select(x => x.factory_act_slno)
                    .Distinct()
                    .ToList();

                var validFactoryActIds = _db.SelectAll<Class_factory_act_master>()
                    .Where(x => !x.del_status && factoryActIds.Contains(x.factory_act_slno))
                    .Select(x => x.factory_act_slno)
                    .ToList();

                if (factoryActIds.Except(validFactoryActIds).Any())
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "One or more selected Factory Act records are invalid or inactive."
                    });
                }

                // Rows still valid beyond this financial year keep the previous year's
                // Frequency of Renewal, Frequency, Valid From and Valid Upto (frozen on screen)
                if (TryGetFactoryFyRange(model.fin_year, out _, out var newFyEnd))
                {
                    var prevRows = GetPreviousFyChildren(model.fin_year);
                    var masterRenewal = _db.SelectAll<Class_factory_act_master>()
                        .ToDictionary(x => x.factory_act_slno, x => x.is_renewal_appl);

                    foreach (var child in model.children)
                    {
                        if (!prevRows.TryGetValue(child.factory_act_slno, out var pc)) continue;
                        if (masterRenewal.TryGetValue(child.factory_act_slno, out var renewal) && !renewal) continue;

                        var pvu = ParseFactoryDate(pc.valid_upto);
                        if (pvu == null || pvu.Value.Date <= newFyEnd) continue;

                        child.freq_renewal = pc.freq_renewal;
                        child.freq = pc.freq;
                        child.valid_from = pc.valid_from;
                        child.valid_upto = pc.valid_upto;
                    }
                }

                // Prepare header
                var header = new Class_factory_act_hdr
                {
                    entry_by = clsemp.empl_name,
                    entry_dt = model.entry_dt,
                    created_by = clsemp.empl_slno,
                    created_dt = DateTime.Now,
                    fin_year = model.fin_year,
                    submit_status = model.submit_status,

                    submitted_by = model.submit_status == "Y"
                        ? clsemp.empl_name
                        : "",

                    submitted_dt = model.submit_status == "Y"
                        ? DateTime.Now.ToString("yyyy-MM-dd")
                        : ""
                };

                // Use one transaction for header and child records
                var database = _db.GetDatabase();

                using (var transaction = database.GetTransaction())
                {
                    // Insert header and retrieve generated identity
                    int headerId = Convert.ToInt32(database.Insert(header));

                    if (headerId <= 0)
                    {
                        throw new Exception("Unable to generate Factory Act Header ID.");
                    }

                    // Insert child records
                    foreach (var child in model.children)
                    {
                        child.fact_act_hdr_slno = headerId;
                        child.submit_status = model.submit_status;

                        child.fin_year = model.fin_year;

                        child.submitted_by = model.submit_status == "Y"
                            ? clsemp.empl_name
                            : "";

                        child.submitted_dt = model.submit_status == "Y"
                            ? DateTime.Now.ToString("yyyy-MM-dd")
                            : "";

                        database.Insert(child);
                    }

                    // Commit header and children together
                    transaction.Complete();
                }

                return Json(new
                {
                    success = true,
                    headerId = header.fact_act_hdr_slno,
                    message = model.submit_status == "Y"
                        ? "Factory Act data submitted successfully."
                        : "Factory Act data saved successfully."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving Factory Act transaction");

                return StatusCode(500, new
                {
                    success = false,
                    message = "Error while saving Factory Act data."
                });
            }
        }

        // GET: /Factory Acts/Edit/5
        [HttpGet]
        public IActionResult Edit(int sl)
        {
            try
            {
                var factoryAct = _db.SelectById<Class_factory_act_hdr>(sl);

                if (factoryAct == null)
                    return NotFound();

                ViewBag.HideSubmitButton = false;

                var parts = (factoryAct.fin_year ?? "").Split('-');

                if (parts.Length == 2 &&
                    int.TryParse(parts[0], out int startYear))
                {
                    string nextFy = $"{startYear + 1}-{startYear + 2}";

                    var nextFyHeader = _db.GetDatabase()
                        .FirstOrDefault<Class_factory_act_hdr>(
                            "WHERE fin_year = @0", nextFy);

                    // Hide previous FY Submit only when next FY is entered
                    if (nextFyHeader != null)
                    {
                        ViewBag.HideSubmitButton = true;
                    }
                }

                // Always display the requested financial year's record
                return View(factoryAct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Factory Act transaction for editing");

                TempData["msg"] = "Error loading Factory Act transaction.";

                return RedirectToAction(nameof(Index));
            }
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateFactoryAct([FromBody] FactoryActTransSaveModel model)
        {
            try
            {
                // Get logged-in user
                var st = HttpContext.Session.GetString("User");

                if (string.IsNullOrEmpty(st))
                {
                    return Unauthorized(new
                    {
                        success = false,
                        message = "Session expired. Please login again."
                    });
                }

                Class_employees clsemp =
                    JsonConvert.DeserializeObject<Class_employees>(st);

                if (clsemp == null)
                {
                    return Unauthorized(new
                    {
                        success = false,
                        message = "Invalid user session."
                    });
                }

                // Validate request
                if (model == null || model.fact_act_hdr_slno <= 0)
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Invalid Factory Act transaction."
                    });
                }

                if (string.IsNullOrWhiteSpace(model.entry_dt))
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Entry Date is required."
                    });
                }

                if (model.submit_status != "N" && model.submit_status != "Y")
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Invalid submission status."
                    });
                }

                if (model.children == null || !model.children.Any())
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "Please add at least one Factory Act record."
                    });
                }

                // Get existing header
                var header = _db.SelectById<Class_factory_act_hdr>(
                    model.fact_act_hdr_slno);

                if (header == null)
                {
                    return NotFound(new
                    {
                        success = false,
                        message = "Factory Act transaction not found."
                    });
                }

                // Validate child records
                foreach (var child in model.children)
                {
                    if (child.factory_act_slno <= 0)
                    {
                        return BadRequest(new
                        {
                            success = false,
                            message = "Invalid Factory Act master selection."
                        });
                    }

                    if (string.IsNullOrWhiteSpace(child.legal_requirement) ||
                        string.IsNullOrWhiteSpace(child.compliance_rule_act_reference) ||
                        string.IsNullOrWhiteSpace(child.compliance_approving_authority) ||
                        string.IsNullOrWhiteSpace(child.appointed_competent_person))
                    {
                        return BadRequest(new
                        {
                            success = false,
                            message = "Required Factory Act details are missing."
                        });
                    }
                }

                // Validate active Factory Act master records
                var factoryActIds = model.children
                    .Select(x => x.factory_act_slno)
                    .Distinct()
                    .ToList();

                var validFactoryActIds = _db.SelectAll<Class_factory_act_master>()
                    .Where(x => !x.del_status &&
                                factoryActIds.Contains(x.factory_act_slno))
                    .Select(x => x.factory_act_slno)
                    .ToList();

                if (factoryActIds.Except(validFactoryActIds).Any())
                {
                    return BadRequest(new
                    {
                        success = false,
                        message = "One or more Factory Act master records are inactive or invalid."
                    });
                }

                // Get existing child records for this header only
                var existingChildren = _db.SelectAll<Class_factory_act_child>()
                    .Where(x => x.fact_act_hdr_slno == model.fact_act_hdr_slno)
                    .ToList();

                // Frozen rows cannot be changed: keep the saved values (status Completed when it expired in this year)
                var prevChildren = GetPreviousFyChildren(header.fin_year);
                var renewalMap = _db.SelectAll<Class_factory_act_master>()
                    .ToDictionary(x => x.factory_act_slno, x => x.is_renewal_appl);

                foreach (var child in model.children)
                {
                    var saved = existingChildren.FirstOrDefault(x => x.factory_act_slno == child.factory_act_slno);
                    if (saved == null) continue;

                    prevChildren.TryGetValue(child.factory_act_slno, out var prevChild);

                    int kind = GetFactoryFreezeKind(
                        header.fin_year,
                        saved.valid_upto,
                        prevChild != null ? prevChild.valid_upto : null,
                        !renewalMap.TryGetValue(child.factory_act_slno, out var ra) || ra);

                    if (kind == 0) continue;

                    // Carried from the previous year and still valid beyond this year:
                    // only these four columns are frozen, everything else (status too) is editable
                    if (kind == 2)
                    {
                        child.freq_renewal = saved.freq_renewal;
                        child.freq = saved.freq;
                        child.valid_from = saved.valid_from;
                        child.valid_upto = saved.valid_upto;
                        continue;
                    }

                    child.form_no = saved.form_no;
                    child.freq_renewal = saved.freq_renewal;
                    child.freq = saved.freq;
                    child.date_of_filing = saved.date_of_filing;
                    child.valid_from = saved.valid_from;
                    child.valid_upto = saved.valid_upto;
                    child.next_due_date = saved.next_due_date;
                    child.responsibility = saved.responsibility;
                    child.dept_slno = saved.dept_slno;
                    child.responsible_person = saved.responsible_person;
                    child.resp_Slno = saved.resp_Slno;
                    child.remarks = saved.remarks;
                    child.file_upload = saved.file_upload;
                    child.status = kind == 1 ? "Completed" : saved.status;
                }

                // Update header details
                header.entry_dt = model.entry_dt;
                header.fin_year = model.fin_year;
                header.modified_by = clsemp.empl_slno;
                header.modified_dt = DateTime.Now;
                header.submit_status = model.submit_status;

                // Update submission details only when submitted
                if (model.submit_status == "Y")
                {
                    header.submitted_by = clsemp.empl_name;
                    header.submitted_dt = DateTime.Now.ToString("yyyy-MM-dd");
                }

                // Database transaction
                var database = _db.GetDatabase();

                using (var transaction = database.GetTransaction())
                {
                    // Update header
                    database.Update(header);

                    // Delete existing child records
                    foreach (var oldChild in existingChildren)
                    {
                        database.Delete(oldChild);
                    }

                    // Insert updated child records
                    foreach (var child in model.children)
                    {
                        child.fact_act_chd_slno = 0;
                        child.fact_act_hdr_slno = model.fact_act_hdr_slno;

                        child.submit_status = model.submit_status;
                        child.fin_year = model.fin_year;

                        child.submitted_by = model.submit_status == "Y"
                            ? clsemp.empl_name
                            : "";

                        child.submitted_dt = model.submit_status == "Y"
                            ? DateTime.Now.ToString("yyyy-MM-dd")
                            : "";

                        database.Insert(child);
                    }

                    transaction.Complete();
                }

                return Json(new
                {
                    success = true,
                    message = model.submit_status == "Y"
                        ? "Factory Act data submitted successfully."
                        : "Factory Act data updated successfully."
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating Factory Act transaction");

                return StatusCode(500, new
                {
                    success = false,
                    message = "Error while updating Factory Act data."
                });
            }
        }

        // GET: /Factory Acts/Delete/5
        public IActionResult Delete(int sl)
        {
            var Factoryact = _db.SelectById<Class_factory_act_hdr>(sl);
            if (Factoryact == null)
            {
                return NotFound();
            }
            return View(Factoryact);
        }

        // POST: /Factory Acts/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteConfirmed(int id)
        {
            try
            {
                var hdr = _db.SelectById<Class_factory_act_hdr>(id);
                if (hdr == null)
                    return Json(new { success = false, message = "Record not found." });

                if (hdr.submit_status == "Y")
                    return Json(new { success = false, message = "Submitted records cannot be deleted." });

                var db = _db.GetDatabase();
                using (var tx = db.GetTransaction())
                {
                    // children first, then header
                    db.Execute("DELETE FROM factory_act_child WHERE fact_act_hdr_slno = @0", id);
                    db.Execute("DELETE FROM factory_act_hdr   WHERE fact_act_hdr_slno = @0", id);
                    tx.Complete();
                }

                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting factory act {id}", id);
                return Json(new { success = false, message = "Error deleting the record." });
            }
        }

        // ---------------- File upload (optional file per requirement row) ----------------
        // appsettings.json -> "FileUpload": { "FactoryActPath": "D:\\AppFiles\\FactoryAct" }
        // Absolute path, or relative to the application folder. Default: <app folder>\Uploads\FactoryAct
        private string UploadFolder
        {
            get
            {
                string configured = _config["FileUpload:FactoryActPath"];

                if (string.IsNullOrWhiteSpace(configured))
                    return Path.Combine(_env.ContentRootPath, "Uploads", "FactoryAct");

                configured = configured.Trim();

                return Path.IsPathRooted(configured)
                    ? configured
                    : Path.Combine(_env.ContentRootPath, configured);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UploadFile(IFormFile file)
        {
            try
            {
                if (file == null || file.Length == 0)
                {
                    return BadRequest(new { success = false, message = "Please choose a file." });
                }

                if (file.Length > 10 * 1024 * 1024)
                {
                    return BadRequest(new { success = false, message = "File size must be 10 MB or less." });
                }

                string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                var allowed = new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".jpg", ".jpeg", ".png", ".zip" };

                if (!allowed.Contains(ext))
                {
                    return BadRequest(new { success = false, message = "This file type is not allowed." });
                }

                // clean original name, keep it short (column is varchar(300))
                string original = Path.GetFileNameWithoutExtension(file.FileName);
                foreach (char ch in Path.GetInvalidFileNameChars())
                {
                    original = original.Replace(ch.ToString(), "");
                }
                original = original.Replace("_", " ").Trim();
                if (original.Length == 0) original = "file";
                if (original.Length > 150) original = original.Substring(0, 150);

                string storedName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{original}{ext}";

                Directory.CreateDirectory(UploadFolder);

                using (var stream = new FileStream(Path.Combine(UploadFolder, storedName), FileMode.Create))
                {
                    file.CopyTo(stream);
                }

                return Json(new { success = true, fileName = storedName });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error uploading Factory Act file");
                return StatusCode(500, new { success = false, message = "Error while uploading the file." });
            }
        }

        [HttpGet]
        public IActionResult DownloadFile(string filename)
        {
            if (string.IsNullOrWhiteSpace(filename))
            {
                return NotFound();
            }

            // Path.GetFileName blocks any folder traversal
            string safeName = Path.GetFileName(filename);
            string fullPath = Path.Combine(UploadFolder, safeName);

            if (!System.IO.File.Exists(fullPath))
            {
                return NotFound("File not found.");
            }

            int i = safeName.IndexOf('_');
            string downloadName = i > -1 ? safeName.Substring(i + 1) : safeName;

            new FileExtensionContentTypeProvider().TryGetContentType(safeName, out var contentType);

            return PhysicalFile(fullPath, contentType ?? "application/octet-stream", downloadName);
        }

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
        public IActionResult GetFactoryActMasterList()
        {
            try
            {
                var factoryActs = _db.SelectAll<Class_factory_act_master>()
                    .Where(x => !x.del_status)
                    .Select(x => new
                    {
                        factory_act_slno = x.factory_act_slno,
                        legal_requirement = x.legal_requirement,
                        compliance_rule_act_reference = x.compliance_rule_act_reference,
                        compliance_approving_authority = x.compliance_approving_authority,
                        appointed_competent_person = x.appointed_competent_person,
                        is_renewal_appl = x.is_renewal_appl
                    })
                    .ToList();

                return Json(factoryActs);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Factory Act master records");
                return StatusCode(500, "Error loading Factory Act master records");
            }
        }

        // ---------------- Freeze rules ----------------
        //  1 = valid upto fell inside this financial year and is already past -> frozen, status Completed
        //  2 = carried forward from the previous financial year, unchanged and still valid beyond this
        //      financial year -> only Frequency of Renewal, Frequency, Valid From, Valid Upto are frozen
        //  0 = editable
        private static int GetFactoryFreezeKind(string finYear, string validUpto, string prevValidUpto, bool renewalApplicable)
        {
            if (!renewalApplicable) return 0;

            var vu = ParseFactoryDate(validUpto);
            if (vu == null || !TryGetFactoryFyRange(finYear, out var fyStart, out var fyEnd)) return 0;

            DateTime d = vu.Value.Date;

            if (d >= fyStart && d < DateTime.Today) return 1;

            if (d > fyEnd)
            {
                var pv = ParseFactoryDate(prevValidUpto);
                if (pv != null && pv.Value.Date == d) return 2;
            }

            return 0;
        }

        private static DateTime? ParseFactoryDate(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            string[] formats =
            {
                "dd-MM-yyyy", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss",
                "dd/MM/yyyy", "dd.MM.yyyy"
            };

            return DateTime.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture,
                                          DateTimeStyles.None, out var d) ? d : (DateTime?)null;
        }

        // "2026-2027" -> 01-04-2026 .. 31-03-2027
        private static bool TryGetFactoryFyRange(string finYear, out DateTime start, out DateTime end)
        {
            start = end = DateTime.MinValue;

            var p = (finYear ?? "").Split('-');
            if (p.Length != 2 || !int.TryParse(p[0], out int y1) || !int.TryParse(p[1], out int y2))
                return false;

            start = new DateTime(y1, 4, 1);
            end = new DateTime(y2, 3, 31);
            return true;
        }

        // Saved rows of the financial year before the given one, by Factory Act master id
        private Dictionary<int, Class_factory_act_child> GetPreviousFyChildren(string finYear)
        {
            var result = new Dictionary<int, Class_factory_act_child>();

            var p = (finYear ?? "").Split('-');
            if (p.Length != 2 || !int.TryParse(p[0], out int y)) return result;

            string prevFy = $"{y - 1}-{y}";

            var prevHdr = _db.GetDatabase()
                .FirstOrDefault<Class_factory_act_hdr>("WHERE fin_year = @0", prevFy);
            if (prevHdr == null) return result;

            foreach (var g in _db.SelectAll<Class_factory_act_child>()
                .Where(x => x.fact_act_hdr_slno == prevHdr.fact_act_hdr_slno)
                .GroupBy(x => x.factory_act_slno))
            {
                result[g.Key] = g.OrderByDescending(x => x.fact_act_chd_slno).First();
            }

            return result;
        }

        [HttpGet]
        public IActionResult GetFactoryActChildList(int sl)
        {
            try
            {
                var hdr = _db.SelectById<Class_factory_act_hdr>(sl);
                string finYear = hdr != null ? hdr.fin_year : null;
                var prev = GetPreviousFyChildren(finYear);

                var joined = (
                    from master in _db.SelectAll<Class_factory_act_master>()
                        .Where(x => !x.del_status)

                    join child in _db.SelectAll<Class_factory_act_child>()
                        .Where(x => x.fact_act_hdr_slno == sl)
                        on master.factory_act_slno equals child.factory_act_slno
                        into childGroup

                    from child in childGroup.DefaultIfEmpty()

                    select new { master, child }
                ).ToList();

                var children = joined.Select(x =>
                {
                    var master = x.master;
                    var child = x.child;

                    prev.TryGetValue(master.factory_act_slno, out var prevChild);

                    int kind = child != null
                        ? GetFactoryFreezeKind(finYear, child.valid_upto,
                                               prevChild != null ? prevChild.valid_upto : null,
                                               master.is_renewal_appl)
                        : 0;

                    return new
                    {
                        fact_act_chd_slno = child != null
                            ? child.fact_act_chd_slno : 0,

                        fact_act_hdr_slno = sl,

                        // Always fetch latest master values
                        legal_requirement = master.legal_requirement,
                        compliance_rule_act_reference = master.compliance_rule_act_reference,
                        compliance_approving_authority = master.compliance_approving_authority,
                        appointed_competent_person = master.appointed_competent_person,
                        is_renewal_appl = master.is_renewal_appl,

                        // Existing child values, otherwise empty
                        form_no = child != null ? child.form_no : null,
                        freq_renewal = child != null ? child.freq_renewal : null,
                        freq = child != null ? child.freq : null,
                        date_of_filing = child != null ? child.date_of_filing : null,
                        valid_from = child != null ? child.valid_from : null,
                        valid_upto = child != null ? child.valid_upto : null,
                        next_due_date = child != null ? child.next_due_date : null,

                        responsibility = child != null ? child.responsibility : null,
                        dept_slno = child != null ? child.dept_slno : (int?)null,
                        responsible_person = child != null ? child.responsible_person : null,
                        resp_Slno = child != null ? child.resp_Slno : (int?)null,

                        status = kind == 1 ? "Completed" : (child != null ? child.status : "Pending"),
                        remarks = child != null ? child.remarks : null,
                        file_upload = child != null ? child.file_upload : null,

                        submit_status = child != null ? child.submit_status : null,

                        is_frozen = kind == 1,
                        is_dates_frozen = kind == 2,

                        factory_act_slno = master.factory_act_slno
                    };
                }).ToList();

                return Json(children);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading Factory Act child records");

                return StatusCode(500, new
                {
                    success = false,
                    message = "Error loading Factory Act records."
                });
            }
        }

        // GET: /FactoryActTrans/GetFactoryActCarryForward?fin_year=2027-2028
        // Create screen for a new financial year: every row is filled with the previous year's values.
        // Every row starts with status Pending. Rows still valid beyond the new year have only
        // Frequency of Renewal, Frequency, Valid From and Valid Upto frozen.
        [HttpGet]
        public IActionResult GetFactoryActCarryForward(string fin_year)
        {
            try
            {
                var prev = GetPreviousFyChildren(fin_year);
                bool haveRange = TryGetFactoryFyRange(fin_year, out var fyStart, out var fyEnd);

                var masters = _db.SelectAll<Class_factory_act_master>()
                    .Where(x => !x.del_status)
                    .ToList();

                var rows = new List<object>();

                foreach (var master in masters)
                {
                    prev.TryGetValue(master.factory_act_slno, out var c);

                    var vu = c != null ? ParseFactoryDate(c.valid_upto) : null;

                    bool frozen = c != null && haveRange && master.is_renewal_appl &&
                                  vu != null && vu.Value.Date > fyEnd;

                    rows.Add(new
                    {
                        factory_act_slno = master.factory_act_slno,
                        legal_requirement = master.legal_requirement,
                        compliance_rule_act_reference = master.compliance_rule_act_reference,
                        compliance_approving_authority = master.compliance_approving_authority,
                        appointed_competent_person = master.appointed_competent_person,
                        is_renewal_appl = master.is_renewal_appl,

                        form_no = c != null ? c.form_no : null,
                        freq_renewal = c != null ? c.freq_renewal : null,
                        freq = c != null ? c.freq : null,
                        date_of_filing = c != null ? c.date_of_filing : null,
                        valid_from = c != null ? c.valid_from : null,
                        valid_upto = c != null ? c.valid_upto : null,
                        next_due_date = c != null ? c.next_due_date : null,
                        responsibility = c != null ? c.responsibility : null,
                        responsible_person = c != null ? c.responsible_person : null,
                        remarks = c != null ? c.remarks : null,
                        file_upload = c != null ? c.file_upload : null,

                        // every row starts as Pending (rows Completed last year too)
                        status = "Pending",

                        is_frozen = false,
                        is_dates_frozen = frozen
                    });
                }

                return Json(rows);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading previous financial year values");
                return StatusCode(500, new { message = "Unable to load the previous financial year values." });
            }
        }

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

                var existingRecord = database.FirstOrDefault<Class_factory_act_hdr>(
                    "WHERE fin_year = @0",
                    financialYear
                );

                if (existingRecord != null)
                {
                    if (existingRecord.submit_status != "Y")
                    {
                        return Json(new
                        {
                            exists = true,
                            redirectUrl = Url.Action(
                                "Edit",
                                "FactoryActTrans",
                                new { sl = existingRecord.fact_act_hdr_slno })
                        });
                    }

                    return Json(new
                    {
                        exists = true,
                        submitted = true,
                        message = "Data already submitted for financial year " + financialYear
                    });
                }

                return Json(new
                {
                    exists = false,
                    redirectUrl = Url.Action("Create", "FactoryActTrans")
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking Factory Act financial year.");

                return StatusCode(500, new
                {
                    message = "Unable to check the financial year."
                });
            }
        }

        // GET: /FactoryActTrans/CheckFinYear?fin_year=2026-2027
        [HttpGet]
        public IActionResult CheckFinYear(string fin_year)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(fin_year))
                {
                    return Json(new { exists = false });
                }

                var existing = _db.GetDatabase()
                    .FirstOrDefault<Class_factory_act_hdr>("WHERE fin_year = @0", fin_year);

                if (existing != null)
                {
                    return Json(new
                    {
                        exists = true,
                        message = "Data already present for financial year " + fin_year + ". Opening it for editing.",
                        id = existing.fact_act_hdr_slno
                    });
                }

                return Json(new { exists = false });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking Factory Act financial year.");
                return StatusCode(500, new { message = "Unable to check the financial year." });
            }
        }

        // GET: /FactoryActTrans/DownloadReport?sl=5
        [HttpGet]
        public IActionResult DownloadReport(int sl)
        {
            try
            {
                var header = _db.SelectById<Class_factory_act_hdr>(sl);
                if (header == null)
                    return NotFound();

                // Saved rows of this header, with the latest master text (same as Edit screen)
                var rows = (
                    from master in _db.SelectAll<Class_factory_act_master>().Where(x => !x.del_status)
                    join child in _db.SelectAll<Class_factory_act_child>().Where(x => x.fact_act_hdr_slno == sl)
                        on master.factory_act_slno equals child.factory_act_slno
                    orderby master.factory_act_slno
                    select new { master, child }
                ).ToList();

                // Header values from appsettings.json
                string formatNo = _config["FactoryActReport:FormatNo"] ?? "";
                string formatRev = _config["FactoryActReport:FormatRevNo"] ?? "";
                string formatRevDt = _config["FactoryActReport:FormatRevDate"] ?? "";

                string templatePath = Path.Combine(
                    _env.WebRootPath,
                    "templates",
                    "Factory_Act_Report.xlsx"
                );

                if (!System.IO.File.Exists(templatePath))
                {
                    _logger.LogError("Factory Act report template not found: {path}", templatePath);
                    return NotFound("Report template not found.");
                }

                // "Updated on" = last modified, else created
                DateTime? updatedOn = header.modified_dt;
                if (updatedOn == null || updatedOn == DateTime.MinValue)
                    updatedOn = header.created_dt;

                using (var tplStream = new MemoryStream(System.IO.File.ReadAllBytes(templatePath)))
                using (var package = new ExcelPackage(tplStream))
                {
                    var ws = package.Workbook.Worksheets[0];

                    // ---- header block (template cells) ----
                    ws.Cells["N1"].Value = formatNo;                                  // Format No
                    ws.Cells["N2"].Value = $"{formatRev}, {formatRevDt}";             // Format Rev, Date
                    ws.Cells["N3"].Value = updatedOn.Value.ToString("dd.MM.yyyy");    // Updated on (Date)

                    // ---- data rows start at row 8 (rows 6-7 are the column headers) ----
                    int r = 8;
                    int sn = 1;

                    foreach (var x in rows)
                    {
                        var m = x.master;
                        var c = x.child;

                        string freqRenewal = FormatFrequencyOfRenewal(c.freq_renewal, Convert.ToString(c.freq));

                        // col numbers: A=1 B:C=2-3 D:E=4-5 F:G=6-7 H:I=8-9 J:K=10-11 L:M=12-13
                        //              N:O=14-15 P:Q=16-17 R:S=18-19 T:U=20-21 V=22 W=23 X=24 Y=25
                        PutReportCell(ws, r, 1, 1, sn.ToString(), true);
                        PutReportCell(ws, r, 2, 3, m.legal_requirement, false);
                        PutReportCell(ws, r, 4, 5, m.compliance_rule_act_reference, false);
                        PutReportCell(ws, r, 6, 7, m.compliance_approving_authority, false);
                        PutReportCell(ws, r, 8, 9, m.appointed_competent_person, false);
                        PutReportCell(ws, r, 10, 11, c.form_no, true);
                        PutReportCell(ws, r, 12, 13, freqRenewal, true);
                        PutReportCell(ws, r, 14, 15, FormatReportDate(c.date_of_filing), true);
                        PutReportCell(ws, r, 16, 17, FormatReportDate(c.valid_from), true);
                        PutReportCell(ws, r, 18, 19, FormatReportDate(c.valid_upto), true);
                        PutReportCell(ws, r, 20, 21, FormatReportDate(c.next_due_date), true);
                        PutReportCell(ws, r, 22, 22, c.responsibility, true);
                        PutReportCell(ws, r, 23, 23, c.responsible_person, true);
                        PutReportCell(ws, r, 24, 24, c.status, true);
                        PutReportCell(ws, r, 25, 25, c.remarks, false);

                        // merged cells do not auto-fit, so estimate the row height from the longest text
                        int lines = new[]
                        {
                            LineCount(m.legal_requirement, 18),
                            LineCount(m.compliance_rule_act_reference, 18),
                            LineCount(m.compliance_approving_authority, 18),
                            LineCount(m.appointed_competent_person, 18),
                            LineCount(c.responsible_person, 9),
                            LineCount(c.remarks, 10)
                        }.Max();
                        ws.Row(r).Height = Math.Max(24, lines * 12.5);

                        r++;
                        sn++;
                    }

                    {
                        byte[] bytes = package.GetAsByteArray();
                        string finYear = (header.fin_year ?? "").Replace("/", "-").Replace("\\", "-");
                        string fileName = $"Factory_Act_Report_{finYear}.xlsx";
                        return File(bytes,
                            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                            fileName);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating Factory Act report");
                TempData["msg"] = "Error generating report";
                return RedirectToAction(nameof(Index));
            }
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
                    unit = unit.Substring(0, unit.Length - 1);          // Months -> Month

                return $"{n.ToString("0.##", CultureInfo.InvariantCulture)} {unit}".Trim();
            }
            return $"{freq} {unit}".Trim();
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
    }
}