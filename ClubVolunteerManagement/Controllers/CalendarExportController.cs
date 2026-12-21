using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

// CÁCH 1 – Xuất sự kiện ra file .ics để thêm vào Google Calendar / lịch điện thoại.
public class CalendarExportController : Controller
{
    private readonly ApplicationDbContext _db;

    public CalendarExportController(ApplicationDbContext db)
    {
        _db = db;
    }

    // GET: /CalendarExport/Ics/5
    public async Task<IActionResult> Ics(int id)
    {
        var e = await _db.Events
            .Include(x => x.Club)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        // Chỉ xuất sự kiện đã công bố (không xuất bản nháp, chờ duyệt, đã hủy).
        if (e == null ||
            e.Status == EventStatus.Draft ||
            e.Status == EventStatus.PendingApproval ||
            e.Status == EventStatus.Cancelled)
        {
            return NotFound();
        }

        var detailsUrl = Url.Action("Details", "Events", new { id }, Request.Scheme);

        return File(
            CalendarLinkHelper.BuildIcs(e, detailsUrl),
            "text/calendar; charset=utf-8",
            $"su-kien-{id}.ics");
    }
}
