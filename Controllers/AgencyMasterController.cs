using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using MasterClass.Models;
using System;
using System.Linq;
using System.Threading.Tasks;
using SupermarketRepository;

namespace compliance.Controllers
{
    public class AgencyMasterController : Controller
    {
        private readonly DBClass _db;
        private readonly ILogger<AgencyMasterController> _logger;

        public AgencyMasterController(ILogger<AgencyMasterController> logger, DBClass db)
        {
            _logger = logger;
            _db = db;
        }

        // GET: /agencies
        public IActionResult Index()
        {
            try
            {
                var agencies = _db.SelectAll<Class_agency_master>()
                    .Where(t => t.del_status == false)
                    .OrderBy(t => t.agency_desc)
                    .ToList();
                return View(agencies);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading agencies");
                TempData["msg"] = "Error loading agencies";
                return View(Enumerable.Empty<Class_agency_master>());
            }
        }

        // GET: /agencies/Details/5
        public IActionResult Details(int sl)
        {
            var Agency = _db.SelectById<Class_agency_master>(sl);
            if (Agency == null || Agency.del_status)
            {
                return NotFound();
            }
            return View(Agency);
        }

        // GET: /agencies/Create
        public IActionResult Create()
        {
            return View(new Class_agency_master { del_status = false });
        }

        // POST: /agencies/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Create(Class_agency_master model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // Check for uniqueness
            var existingAgency = _db.SelectAll<Class_agency_master>()
                .Any(t => t.del_status == false 
                    && t.agency_desc != null 
                    && t.agency_desc.Trim().Equals(model.agency_desc?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (existingAgency)
            {
                ModelState.AddModelError(nameof(model.agency_desc), "Agency desc already exists");
                return View(model);
            }

            try
            {
                model.agency_desc= model.agency_desc?.Trim();
                model.del_status = false;
                _db.AddNew<Class_agency_master>(model);
                TempData["msg"] = "Data Submitted";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating Agency");
                ModelState.AddModelError(string.Empty, "Error creating Agency");
                return View(model);
            }
        }

        // GET: /agencies/Edit/5
        public IActionResult Edit(int sl)
        {
            var Agency = _db.SelectById<Class_agency_master>(sl);
            if (Agency == null || Agency.del_status)
            {
                return NotFound();
            }
            return View(Agency);
        }

        // POST: /agencies/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Edit(int sl, Class_agency_master model)
        {
            if (sl != model.id)
            {
                return BadRequest();
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // Check for uniqueness (excluding current record)
            var existingAgency = _db.SelectAll<Class_agency_master>()
                .Any(t => t.del_status == false 
                    && t.agency_desc != null 
                    && t.agency_desc.Trim().Equals(model.agency_desc?.Trim(), StringComparison.OrdinalIgnoreCase)
                    && t.id != sl);

            if (existingAgency)
            {
                ModelState.AddModelError(nameof(model.agency_desc), "Agency desc already exists");
                return View(model);
            }

            try
            {
                var existing = _db.SelectById<Class_agency_master>(sl);
                if (existing == null)
                {
                    return NotFound();
                }

                existing.agency_desc = model.agency_desc?.Trim();
                _db.Update<Class_agency_master>(existing);
                TempData["msg"] = "Data Saved";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating Agency {AgencyId}", sl);
                ModelState.AddModelError(string.Empty, "Error updating Agency");
                return View(model);
            }
        }

        // GET: /agencies/Delete/5
        public IActionResult Delete(int sl)
        {
            var Agency = _db.SelectById<Class_agency_master>(sl);
            if (Agency == null || Agency.del_status)
            {
                return NotFound();
            }

            if (IsAgencyInUse(sl))
            {
                TempData["msg"] = "AgencyInUse";
                return RedirectToAction(nameof(Index));
            }

            return View(Agency);
        }

        // POST: /agencies/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteConfirmed(int sl)
        {
            try
            {
                var Agency = _db.SelectById<Class_agency_master>(sl);
                if (Agency == null)
                {
                    return NotFound();
                }

                if (IsAgencyInUse(sl))
                {
                    TempData["msg"] = "AgencyInUse";
                    return RedirectToAction(nameof(Index));
                }

                Agency.del_status = true;
                _db.Update<Class_agency_master>(Agency);
                TempData["msg"] = "Data Deleted";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting Agency {AgencyId}", sl);
                TempData["msg"] = "Error deleting Agency";
                return RedirectToAction(nameof(Index));
            }
        }

        // GET: /agencies/CheckNameUnique?name=XYZ&excludeId=1
        [HttpGet]
        public JsonResult CheckNameUnique(string name, int? excludeId)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return Json(new { unique = false, message = "Agency desc is required" });
            }

            var trimmed = name.Trim();
            var exists = _db.SelectAll<Class_agency_master>()
                .Any(t => t.del_status == false 
                    && t.agency_desc != null 
                    && t.agency_desc.Trim().Equals(trimmed, StringComparison.OrdinalIgnoreCase)
                    && (!excludeId.HasValue || t.id != excludeId.Value));

            return Json(new { unique = !exists, message = exists ? "Agency desc already exists" : "" });
        }

        private bool IsAgencyInUse(int AgencyId)
        {
            return _db.SelectAll<Class_certi_comp_tracker>()
                .Any(t => t.del_status == false && t.agency_slno == AgencyId);
        }
    }
}
