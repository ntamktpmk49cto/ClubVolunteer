using System.Security.Claims;
using ClubVolunteerManagement.Services;
using Microsoft.AspNetCore.Mvc;

namespace ClubVolunteerManagement.ViewComponents;

// Khối "Gợi ý cho bạn" thu gọn, đặt trên bảng tin.
// Dùng trong view: @await Component.InvokeAsync("Recommendations")
public class RecommendationsViewComponent : ViewComponent
{
    private readonly RecommendationService _recommendations;

    public RecommendationsViewComponent(RecommendationService recommendations)
    {
        _recommendations = recommendations;
    }

    public async Task<IViewComponentResult> InvokeAsync(int eventCount = 3)
    {
        if (User.Identity?.IsAuthenticated != true || User.IsInRole("Admin"))
            return Content(string.Empty);

        var userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Content(string.Empty);

        var model = await _recommendations.BuildAsync(userId, eventCount, 0);

        return View(model);
    }
}
