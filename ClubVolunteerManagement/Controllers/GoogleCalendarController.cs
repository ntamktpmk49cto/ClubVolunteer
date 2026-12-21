using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Services;
using ClubVolunteerManagement.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

// CÁCH 2 – Trang quản lý kết nối Google Calendar của sinh viên.
[Authorize]
public class GoogleCalendarController : Controller
{
    private const string StateKey = "GoogleCalendarState";

    private readonly GoogleCalendarService _calendar;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ApplicationDbContext _db;

    public GoogleCalendarController(
        GoogleCalendarService calendar,
        UserManager<ApplicationUser> users,
        ApplicationDbContext db)
    {
        _calendar = calendar;
        _users = users;
        _db = db;
    }

    // Địa chỉ Google gọi về sau khi đăng nhập. Phải khai báo y hệt trong Google Cloud Console.
    private string RedirectUri =>
        Url.Action(nameof(Callback), "GoogleCalendar", null, Request.Scheme)!;

    // GET: /GoogleCalendar
    public async Task<IActionResult> Index()
    {
        var user = await _users.GetUserAsync(User);
        if (user == null)
            return Challenge();

        var now = DateTime.UtcNow;

        return View(new GoogleCalendarStatusViewModel
        {
            IsConfigured = _calendar.IsConfigured,
            IsConnected = !string.IsNullOrEmpty(user.GoogleRefreshToken),
            GoogleEmail = user.GoogleCalendarEmail,
            ConnectedAtUtc = user.GoogleCalendarConnectedAtUtc,
            RedirectUri = RedirectUri,
            SyncedCount = await _db.EventRegistrations.CountAsync(r =>
                r.UserId == user.Id &&
                r.GoogleCalendarEventId != null &&
                r.Event.EndAtUtc > now)
        });
    }

    // POST: /GoogleCalendar/Connect -> chuyển sang trang đăng nhập Google
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Connect()
    {
        if (!_calendar.IsConfigured)
        {
            TempData["Error"] = "Hệ thống chưa cấu hình Google Calendar (thiếu ClientId / ClientSecret).";
            return RedirectToAction(nameof(Index));
        }

        // Mã chống giả mạo yêu cầu (CSRF) cho luồng OAuth.
        var state = Guid.NewGuid().ToString("N");
        TempData[StateKey] = state;

        return Redirect(_calendar.BuildAuthorizeUrl(RedirectUri, state));
    }

    // GET: /GoogleCalendar/Callback?code=...&state=...
    public async Task<IActionResult> Callback(string? code, string? state, string? error)
    {
        var expectedState = TempData[StateKey] as string;

        if (!string.IsNullOrEmpty(error))
        {
            TempData["Error"] = "Bạn đã hủy hoặc từ chối cấp quyền Google Calendar.";
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state) || state != expectedState)
        {
            TempData["Error"] = "Yêu cầu kết nối không hợp lệ hoặc đã hết hạn. Vui lòng thử lại.";
            return RedirectToAction(nameof(Index));
        }

        var userId = _users.GetUserId(User);
        if (userId == null)
            return Challenge();

        bool ok = await _calendar.ConnectAsync(userId, code, RedirectUri);

        TempData[ok ? "Success" : "Error"] = ok
            ? "Đã kết nối Google Calendar. Các sự kiện bạn đã đăng ký sẽ tự động có trên lịch kèm lời nhắc."
            : "Kết nối Google Calendar thất bại. Vui lòng thử lại.";

        return RedirectToAction(nameof(Index));
    }

    // POST: /GoogleCalendar/SyncNow
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncNow()
    {
        var userId = _users.GetUserId(User);
        if (userId == null)
            return Challenge();

        int count = await _calendar.SyncAllForUserAsync(userId);

        TempData["Success"] = $"Đã đồng bộ {count} sự kiện sắp diễn ra lên Google Calendar.";
        return RedirectToAction(nameof(Index));
    }

    // POST: /GoogleCalendar/Disconnect
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Disconnect()
    {
        var userId = _users.GetUserId(User);
        if (userId == null)
            return Challenge();

        await _calendar.DisconnectAsync(userId);

        TempData["Success"] = "Đã ngắt kết nối Google Calendar và gỡ các sự kiện hệ thống đã thêm.";
        return RedirectToAction(nameof(Index));
    }
}
