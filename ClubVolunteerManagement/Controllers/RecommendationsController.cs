using System.Security.Claims;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Services;
using ClubVolunteerManagement.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

[Authorize]
public class RecommendationsController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly RecommendationService _recommendations;

    public RecommendationsController(
        ApplicationDbContext context,
        RecommendationService recommendations)
    {
        _context = context;
        _recommendations = recommendations;
    }

    // GET: /Recommendations
    // Trang "Gợi ý cho bạn": sự kiện và CLB phù hợp.
    public async Task<IActionResult> Index()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        return View(await _recommendations.BuildAsync(userId));
    }

    // GET: /Recommendations/Interests?onboarding=true
    // Chọn sở thích / tính cách / mối quan tâm (hiện ngay sau khi đăng ký tài khoản).
    [HttpGet]
    public async Task<IActionResult> Interests(bool onboarding = false, string? returnUrl = null)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        var raw = await _context.Users
            .Where(u => u.Id == userId)
            .Select(u => u.InterestTags)
            .FirstOrDefaultAsync();

        return View(new InterestFormViewModel
        {
            Selected = InterestCatalog.Parse(raw),
            IsOnboarding = onboarding,
            ReturnUrl = returnUrl
        });
    }

    // POST: /Recommendations/Interests
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Interests(
        string[]? tags, bool onboarding = false, string? returnUrl = null)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null)
            return NotFound();

        user.InterestTags = InterestCatalog.Join(tags);

        await _context.SaveChangesAsync();

        TempData["Success"] = user.InterestTags == null
            ? "Đã xóa sở thích. Bạn có thể chọn lại bất cứ lúc nào."
            : "Đã lưu sở thích. Dưới đây là các CLB và sự kiện phù hợp với bạn.";

        if (!onboarding && !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);

        return RedirectToAction(nameof(Index));
    }
}
