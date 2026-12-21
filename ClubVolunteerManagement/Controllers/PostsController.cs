
using System.Security.Claims;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

[Authorize]
public class PostsController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly IWebHostEnvironment _environment;

    public PostsController(
        ApplicationDbContext context,
        IWebHostEnvironment environment)
    {
        _context = context;
        _environment = environment;
    }

    // =====================================================
    // XEM CHI TIẾT MỘT BÀI VIẾT
    // Cho phép người chưa đăng nhập xem bài được chia sẻ.
    // URL: /Posts/Details/25
    // =====================================================

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var post = await _context.Posts
            .Include(p => p.User)

            .Include(p => p.Event)
                .ThenInclude(e => e!.Club)

            .Include(p => p.Event)
                .ThenInclude(e => e!.Registrations)

            .Include(p => p.Likes)

            .Include(p => p.Comments)
                .ThenInclude(c => c.User)

            .AsSplitQuery()
            .FirstOrDefaultAsync(p =>
                p.Id == id && p.EventId != null);

        if (post == null || post.Event == null)
        {
            return NotFound();
        }

        ViewData["Title"] = "Chi tiết bài viết";

        return View(post);
    }

    // =====================================================
    // TẠO BÀI ĐĂNG SỰ KIỆN
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        string content,
        int? eventId,
        IFormFile? imageFile)
    {
        var userId = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        if (!eventId.HasValue || eventId.Value <= 0)
        {
            TempData["Error"] =
                "Bài đăng trang chủ bắt buộc phải chọn Sự kiện.";

            return RedirectToAction("Index", "Home");
        }

        bool canManage =
            await AuthorizationHelper.CanManageEventAsync(
                _context, User, eventId.Value);

        if (!canManage)
        {
            TempData["Error"] =
                "Bạn không có quyền đăng bài cho sự kiện này.";

            return RedirectToAction("Index", "Home");
        }

        if (string.IsNullOrWhiteSpace(content) && imageFile == null)
        {
            TempData["Error"] =
                "Nội dung hoặc hình ảnh bài đăng không được để trống.";

            return RedirectToAction("Index", "Home");
        }

        if (content != null && content.Length > 2000)
        {
            TempData["Error"] =
                "Nội dung bài đăng không được vượt quá 2000 ký tự.";

            return RedirectToAction("Index", "Home");
        }

        string? imageUrl = null;

        if (imageFile != null && imageFile.Length > 0)
        {
            var uploadsFolder = Path.Combine(
                _environment.WebRootPath,
                "uploads",
                "posts");

            if (!Directory.Exists(uploadsFolder))
                Directory.CreateDirectory(uploadsFolder);

            var uniqueFileName =
                $"{Guid.NewGuid()}_{Path.GetFileName(imageFile.FileName)}";

            var filePath = Path.Combine(
                uploadsFolder,
                uniqueFileName);

            using (var stream = new FileStream(
                filePath, FileMode.Create))
            {
                await imageFile.CopyToAsync(stream);
            }

            imageUrl = $"/uploads/posts/{uniqueFileName}";
        }

        var post = new Post
        {
            UserId = userId,
            EventId = eventId.Value,
            Content = content ?? string.Empty,
            ImageUrl = imageUrl,
            CreatedAtUtc = DateTime.UtcNow
        };

        _context.Posts.Add(post);

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Đã đăng bài thông báo sự kiện thành công!";

        return RedirectToAction("Index", "Home");
    }

    // =====================================================
    // THÍCH / BỎ THÍCH BÀI VIẾT
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleLike(
        int postId,
        string? returnUrl)
    {
        var userId = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        bool postExists = await _context.Posts
            .AnyAsync(p => p.Id == postId);

        if (!postExists)
            return NotFound();

        var existingLike = await _context.PostLikes
            .FirstOrDefaultAsync(x =>
                x.PostId == postId &&
                x.UserId == userId);

        if (existingLike != null)
        {
            _context.PostLikes.Remove(existingLike);

            TempData["Info"] = "Đã bỏ lượt thích.";
        }
        else
        {
            _context.PostLikes.Add(new PostLike
            {
                PostId = postId,
                UserId = userId,
                CreatedAtUtc = DateTime.UtcNow
            });

            TempData["Info"] = "Đã thích bài viết.";
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            TempData["Error"] =
                "Không thể cập nhật lượt thích. Vui lòng thử lại.";
        }

        return RedirectToPost(postId, returnUrl);
    }

    // =====================================================
    // THÊM BÌNH LUẬN
    // =====================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddComment(
        int postId,
        string content,
        string? returnUrl)
    {
        var userId = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        bool postExists = await _context.Posts
            .AnyAsync(p => p.Id == postId);

        if (!postExists)
            return NotFound();

        content = (content ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(content))
        {
            TempData["Error"] =
                "Vui lòng nhập nội dung bình luận.";

            return RedirectToPost(postId, returnUrl);
        }

        if (content.Length > 1000)
        {
            TempData["Error"] =
                "Bình luận không được vượt quá 1000 ký tự.";

            return RedirectToPost(postId, returnUrl);
        }

        var comment = new PostComment
        {
            PostId = postId,
            UserId = userId,
            Content = content,
            CreatedAtUtc = DateTime.UtcNow
        };

        _context.PostComments.Add(comment);

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Đã đăng bình luận thành công!";

        return RedirectToPost(postId, returnUrl);
    }

    // =====================================================
    // QUAY VỀ ĐÚNG TRANG SAU KHI THÍCH / BÌNH LUẬN
    // Chỉ chấp nhận returnUrl nội bộ để tránh open redirect.
    // =====================================================

    private IActionResult RedirectToPost(
        int postId,
        string? returnUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) &&
            Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        var homeUrl = Url.Action("Index", "Home") ?? "/";

        return Redirect($"{homeUrl}#post-{postId}");
    }
}
