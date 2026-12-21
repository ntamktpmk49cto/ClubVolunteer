
using System.Security.Claims;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

public class HomeController : Controller
{
    private readonly ApplicationDbContext _context;

    public HomeController(ApplicationDbContext context)
    {
        _context = context;
    }

    // =====================================================
    // BẢNG TIN SỰ KIỆN
    // =====================================================

    public async Task<IActionResult> Index()
    {
        var currentUserId =
            User.FindFirstValue(ClaimTypes.NameIdentifier);

        // Tải bài viết cùng:
        // - Người đăng
        // - Sự kiện liên quan
        // - Danh sách đăng ký
        // - Lượt thích
        // - Bình luận và người bình luận
        var posts = await _context.Posts
            .Include(p => p.User)
            .Include(p => p.Event)
                .ThenInclude(e => e!.Registrations)
            .Include(p => p.Likes)
            .Include(p => p.Comments)
                .ThenInclude(c => c.User)
            .Where(p => p.EventId != null)
            .OrderByDescending(p => p.CreatedAtUtc)
            .AsSplitQuery()
            .ToListAsync();

        // Các sự kiện mà Admin / Ban chủ nhiệm có quyền đăng bài.
        List<Event> availableEvents = new List<Event>();

        if (!string.IsNullOrEmpty(currentUserId))
        {
            if (User.IsInRole("Admin"))
            {
                availableEvents = await _context.Events
                    .Where(e =>
                        e.Status == EventStatus.Published ||
                        e.Status == EventStatus.InProgress)
                    .OrderByDescending(e => e.StartAtUtc)
                    .ToListAsync();
            }
            else
            {
                var managedClubIds = await _context.ClubMembers
                    .Where(m =>
                        m.UserId == currentUserId &&
                        m.Role == ClubRole.Manager &&
                        m.Status == ClubMemberStatus.Approved)
                    .Select(m => m.ClubId)
                    .ToListAsync();

                if (managedClubIds.Any())
                {
                    availableEvents = await _context.Events
                        .Where(e =>
                            (e.Status == EventStatus.Published ||
                             e.Status == EventStatus.InProgress) &&
                            managedClubIds.Contains(e.ClubId))
                        .OrderByDescending(e => e.StartAtUtc)
                        .ToListAsync();
                }
            }
        }

        ViewBag.AvailableEvents = availableEvents;
        ViewBag.CurrentUserId = currentUserId;

        return View(posts);
    }

    // =====================================================
    // TRANG TỔNG QUAN
    // =====================================================

    public async Task<IActionResult> Overview()
    {
        ViewBag.TotalClubs =
            await _context.Clubs.CountAsync();

        ViewBag.TotalEvents =
            await _context.Events.CountAsync(e =>
                e.Status == EventStatus.Published ||
                e.Status == EventStatus.Completed);

        ViewBag.TotalVolunteerHours =
            await _context.VolunteerHours
                .SumAsync(v => (decimal?)v.Hours) ?? 0m;

        var upcomingEvents = await _context.Events
            .Include(e => e.Club)
            .Where(e =>
                e.Status == EventStatus.Published &&
                e.EndAtUtc >= DateTime.UtcNow)
            .OrderBy(e => e.StartAtUtc)
            .Take(6)
            .ToListAsync();

        if (!upcomingEvents.Any())
        {
            upcomingEvents = await _context.Events
                .Include(e => e.Club)
                .Where(e =>
                    e.Status == EventStatus.Published ||
                    e.Status == EventStatus.Completed)
                .OrderByDescending(e => e.StartAtUtc)
                .Take(6)
                .ToListAsync();
        }

        return View(upcomingEvents);
    }

    // =====================================================
    // QUYỀN RIÊNG TƯ
    // =====================================================

    public IActionResult Privacy()
    {
        return View();
    }
}
