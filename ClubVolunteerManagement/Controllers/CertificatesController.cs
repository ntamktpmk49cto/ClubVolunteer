using System.Security.Claims;
using System.Security.Cryptography;

using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Services;
using ClubVolunteerManagement.ViewModels;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

// Quy trình cấp giấy chứng nhận theo TỔNG giờ tình nguyện tích lũy:
// 1. Sinh viên (đủ 5 giờ, là thành viên chính thức của ít nhất 1 CLB) gửi yêu cầu,
//    chọn một CLB đã tổ chức hoạt động tình nguyện mà mình tham gia để xác nhận.
// 2. Ban chủ nhiệm CLB được chọn xác nhận sinh viên đủ tiêu chí.
// 3. Admin duyệt cấp -> sinh viên tải được PDF.
[Authorize]
public class CertificatesController : Controller
{
    // Số giờ tình nguyện tối thiểu để được yêu cầu cấp chứng nhận.
    public const decimal RequiredHours = 5m;

    private readonly ApplicationDbContext _context;
    private readonly CertificatePdfService _pdfService;

    public CertificatesController(
        ApplicationDbContext context,
        CertificatePdfService pdfService)
    {
        _context = context;
        _pdfService = pdfService;
    }

    // =====================================================
    // HÀM HỖ TRỢ
    // =====================================================

    // Giờ tình nguyện hợp lệ: điểm danh hợp lệ, hoạt động tình nguyện, không bị hủy.
    private IQueryable<VolunteerHour> ValidHours()
    {
        return _context.VolunteerHours
            .AsNoTracking()
            .Where(h =>
                h.Hours > 0 &&
                h.Attendance.IsValid &&
                h.Event.Type == EventType.Volunteer &&
                h.Event.Status != EventStatus.Cancelled);
    }

    // Tổng giờ và số hoạt động của một sinh viên.
    private async Task<(decimal Total, int Count)> GetTotalsAsync(string userId)
    {
        var hours = ValidHours().Where(h => h.UserId == userId);

        decimal total = await hours.SumAsync(h => (decimal?)h.Hours) ?? 0m;
        int count = await hours.CountAsync();

        return (total, count);
    }

    // Tổng giờ hiện tại của nhiều sinh viên (dùng cho trang duyệt).
    private async Task<Dictionary<string, decimal>> GetTotalsForUsersAsync(
        List<string> userIds)
    {
        return await ValidHours()
            .Where(h => userIds.Contains(h.UserId))
            .GroupBy(h => h.UserId)
            .Select(g => new { UserId = g.Key, Total = g.Sum(x => x.Hours) })
            .ToDictionaryAsync(x => x.UserId, x => x.Total);
    }

    // Các CLB đã tổ chức hoạt động tình nguyện mà sinh viên tham gia (có giờ hợp lệ).
    private async Task<List<CertificateClubOption>> GetVolunteerClubsAsync(string userId)
    {
        return await ValidHours()
            .Where(h => h.UserId == userId)
            .GroupBy(h => new { h.Event.ClubId, h.Event.Club.Name })
            .Select(g => new CertificateClubOption
            {
                ClubId = g.Key.ClubId,
                ClubName = g.Key.Name,
                Hours = g.Sum(x => x.Hours)
            })
            .OrderByDescending(c => c.Hours)
            .ToListAsync();
    }

    // Sinh viên có là thành viên chính thức của ít nhất 1 CLB không.
    private Task<bool> IsClubMemberAsync(string userId)
    {
        return _context.ClubMembers.AnyAsync(m =>
            m.UserId == userId &&
            m.Status == ClubMemberStatus.Approved);
    }

    // Trả về lý do sinh viên CHƯA được gửi yêu cầu (null = được gửi).
    private async Task<string?> GetCannotRequestReasonAsync(
        string userId,
        decimal totalHours,
        List<CertificateClubOption> clubs)
    {
        if (totalHours < RequiredHours)
        {
            return $"Bạn cần tích lũy đủ {RequiredHours:0.##} giờ tình nguyện " +
                   $"(hiện có {totalHours:0.##} giờ).";
        }

        if (!await IsClubMemberAsync(userId))
        {
            return "Bạn cần là thành viên chính thức của ít nhất 1 câu lạc bộ.";
        }

        if (!clubs.Any())
        {
            return "Bạn chưa có hoạt động tình nguyện nào để CLB xác nhận.";
        }

        bool hasOpenRequest = await _context.CertificateRequests
            .AnyAsync(r =>
                r.UserId == userId &&
                (r.Status == CertificateRequestStatus.Pending ||
                 r.Status == CertificateRequestStatus.ClubConfirmed));

        if (hasOpenRequest)
        {
            return "Bạn đang có một yêu cầu chờ xử lý.";
        }

        // Đã được cấp rồi thì phải tích lũy thêm giờ mới được yêu cầu cấp mới.
        var lastApprovedHours = await _context.CertificateRequests
            .Where(r =>
                r.UserId == userId &&
                r.Status == CertificateRequestStatus.Approved)
            .OrderByDescending(r => r.ApprovedAtUtc)
            .Select(r => (decimal?)r.TotalHours)
            .FirstOrDefaultAsync();

        if (lastApprovedHours.HasValue && totalHours <= lastApprovedHours.Value)
        {
            return $"Bạn đã được cấp chứng nhận cho {lastApprovedHours.Value:0.##} giờ. " +
                   "Hãy tham gia thêm hoạt động để yêu cầu cấp chứng nhận mới.";
        }

        return null;
    }

    private static string NormalizeReason(string? reason)
    {
        reason = (reason ?? string.Empty).Trim();

        if (reason.Length == 0)
            return "Không đủ tiêu chí cấp giấy chứng nhận.";

        return reason.Length > 500 ? reason[..500] : reason;
    }


    // =====================================================
    // 1. SINH VIÊN
    // =====================================================

    // GET: /Certificates/Mine
    public async Task<IActionResult> Mine()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        var (total, count) = await GetTotalsAsync(userId);
        var clubs = await GetVolunteerClubsAsync(userId);
        var reason = await GetCannotRequestReasonAsync(userId, total, clubs);

        var model = new CertificateDashboardViewModel
        {
            RequiredHours = RequiredHours,
            TotalHours = total,
            ActivityCount = count,
            Clubs = clubs,
            CanRequest = reason == null,
            CannotRequestReason = reason,

            Requests = await _context.CertificateRequests
                .AsNoTracking()
                .Where(r => r.UserId == userId)
                .OrderByDescending(r => r.RequestedAtUtc)
                .Select(r => new CertificateRequestItemViewModel
                {
                    Id = r.Id,
                    ClubName = r.Club.Name,
                    TotalHours = r.TotalHours,
                    ActivityCount = r.ActivityCount,
                    Status = r.Status,
                    RequestedAtUtc = r.RequestedAtUtc,
                    ClubConfirmedAtUtc = r.ClubConfirmedAtUtc,
                    ApprovedAtUtc = r.ApprovedAtUtc,
                    RejectReason = r.RejectReason
                })
                .ToListAsync(),

            Activities = await ValidHours()
                .Where(h => h.UserId == userId)
                .OrderByDescending(h => h.Event.StartAtUtc)
                .Select(h => new VolunteerActivityLine
                {
                    EventTitle = h.Event.Title,
                    ClubName = h.Event.Club.Name,
                    EventStartAtUtc = h.Event.StartAtUtc,
                    Hours = h.Hours
                })
                .ToListAsync()
        };

        return View(model);
    }

    // POST: /Certificates/SendRequest
    // Sinh viên gửi yêu cầu cấp chứng nhận, chọn CLB để xác nhận.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendRequest(int clubId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Challenge();

        var (total, count) = await GetTotalsAsync(userId);
        var clubs = await GetVolunteerClubsAsync(userId);
        var reason = await GetCannotRequestReasonAsync(userId, total, clubs);

        if (reason != null)
        {
            TempData["Error"] = reason;
            return RedirectToAction(nameof(Mine));
        }

        // Chỉ được chọn CLB đã tổ chức hoạt động tình nguyện mà mình tham gia.
        if (!clubs.Any(c => c.ClubId == clubId))
        {
            TempData["Error"] = "Vui lòng chọn câu lạc bộ bạn đã tham gia hoạt động tình nguyện.";
            return RedirectToAction(nameof(Mine));
        }

        _context.CertificateRequests.Add(new CertificateRequest
        {
            UserId = userId,
            ClubId = clubId,
            TotalHours = total,
            ActivityCount = count,
            Status = CertificateRequestStatus.Pending,
            RequestedAtUtc = DateTime.UtcNow
        });

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Đã gửi yêu cầu cấp giấy chứng nhận. " +
            "Vui lòng chờ Ban chủ nhiệm CLB xác nhận và Admin duyệt.";

        return RedirectToAction(nameof(Mine));
    }

    // GET: /Certificates/DownloadRequest/5
    // Tải giấy chứng nhận đã được Admin duyệt.
    [HttpGet]
    public async Task<IActionResult> DownloadRequest(int id)
    {
        var request = await _context.CertificateRequests
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.Club)
            .FirstOrDefaultAsync(r => r.Id == id);

        if (request == null)
            return NotFound();

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        // Chủ sở hữu, Admin hoặc Ban chủ nhiệm CLB xác nhận được tải.
        if (request.UserId != currentUserId &&
            !await AuthorizationHelper.CanManageClubAsync(_context, User, request.ClubId))
        {
            return Forbid();
        }

        if (request.Status != CertificateRequestStatus.Approved ||
            string.IsNullOrEmpty(request.VerificationCode))
        {
            return BadRequest("Giấy chứng nhận chưa được duyệt cấp.");
        }

        var verificationUrl = Url.Action(
            nameof(Verify),
            "Certificates",
            new { code = request.VerificationCode },
            Request.Scheme,
            Request.Host.Value);

        if (string.IsNullOrWhiteSpace(verificationUrl))
            return BadRequest("Không thể tạo đường dẫn xác thực.");

        // Danh sách hoạt động tính đến thời điểm được duyệt.
        var approvedAt = request.ApprovedAtUtc ?? DateTime.UtcNow;

        var activities = await ValidHours()
            .Where(h =>
                h.UserId == request.UserId &&
                h.GrantedAtUtc <= approvedAt)
            .OrderBy(h => h.Event.StartAtUtc)
            .Select(h => new CertificateActivityLine
            {
                EventTitle = h.Event.Title,
                ClubName = h.Event.Club.Name,
                EventStartAtLocal = h.Event.StartAtUtc.AddHours(7),
                Hours = h.Hours
            })
            .ToListAsync();

        var pdfBytes = _pdfService.GenerateSummary(new CertificateSummaryPdfData
        {
            FullName = request.User.FullName ?? "Chưa cập nhật",
            StudentCode = request.User.StudentCode ?? "Chưa cập nhật",
            ConfirmedByClubName = request.Club.Name,
            TotalHours = request.TotalHours,
            Activities = activities,
            IssuedAtLocal = approvedAt.AddHours(7),
            VerificationCode = request.VerificationCode,
            VerificationUrl = verificationUrl
        });

        return File(
            pdfBytes,
            "application/pdf",
            $"ChungNhan_TinhNguyen_{request.User.StudentCode ?? request.Id.ToString()}.pdf");
    }


    // =====================================================
    // 2. BAN CHỦ NHIỆM CLB XÁC NHẬN
    // =====================================================

    // GET: /Certificates/ClubRequests?clubId=1
    [HttpGet]
    public async Task<IActionResult> ClubRequests(int clubId)
    {
        var club = await _context.Clubs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == clubId);

        if (club == null)
            return NotFound();

        if (!await AuthorizationHelper.CanManageClubAsync(_context, User, clubId))
            return Forbid();

        var pending = await _context.CertificateRequests
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.Club)
            .Where(r =>
                r.ClubId == clubId &&
                r.Status == CertificateRequestStatus.Pending)
            .OrderBy(r => r.RequestedAtUtc)
            .ToListAsync();

        var history = await _context.CertificateRequests
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.Club)
            .Where(r =>
                r.ClubId == clubId &&
                r.Status != CertificateRequestStatus.Pending)
            .OrderByDescending(r =>
                r.ApprovedAtUtc ?? r.RejectedAtUtc ?? r.ClubConfirmedAtUtc ?? r.RequestedAtUtc)
            .Take(30)
            .ToListAsync();

        return View("Review", await BuildReviewModelAsync(
            isAdminStep: false, club, pending, history));
    }

    // POST: /Certificates/ClubConfirm
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClubConfirm(int id)
    {
        var request = await _context.CertificateRequests.FindAsync(id);

        if (request == null)
            return NotFound();

        if (!await AuthorizationHelper.CanManageClubAsync(_context, User, request.ClubId))
            return Forbid();

        if (request.Status != CertificateRequestStatus.Pending)
        {
            TempData["Error"] = "Yêu cầu này đã được xử lý.";
            return RedirectToAction(nameof(ClubRequests), new { clubId = request.ClubId });
        }

        // Kiểm tra lại tiêu chí tại thời điểm xác nhận.
        var (total, count) = await GetTotalsAsync(request.UserId);

        // Sinh viên phải có giờ tình nguyện ở hoạt động do CLB này tổ chức.
        bool joinedClubActivity = await ValidHours().AnyAsync(h =>
            h.UserId == request.UserId &&
            h.Event.ClubId == request.ClubId);

        if (total < RequiredHours || !joinedClubActivity)
        {
            TempData["Error"] = !joinedClubActivity
                ? "Sinh viên chưa tham gia hoạt động tình nguyện nào của CLB."
                : $"Sinh viên chưa đủ {RequiredHours:0.##} giờ tình nguyện.";

            return RedirectToAction(nameof(ClubRequests), new { clubId = request.ClubId });
        }

        request.Status = CertificateRequestStatus.ClubConfirmed;
        request.ClubConfirmedById = User.FindFirstValue(ClaimTypes.NameIdentifier);
        request.ClubConfirmedAtUtc = DateTime.UtcNow;
        request.TotalHours = total;
        request.ActivityCount = count;

        await _context.SaveChangesAsync();

        TempData["Success"] = "Đã xác nhận đủ tiêu chí. Yêu cầu được chuyển cho Admin duyệt.";

        return RedirectToAction(nameof(ClubRequests), new { clubId = request.ClubId });
    }

    // POST: /Certificates/ClubReject
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClubReject(int id, string? reason)
    {
        var request = await _context.CertificateRequests.FindAsync(id);

        if (request == null)
            return NotFound();

        if (!await AuthorizationHelper.CanManageClubAsync(_context, User, request.ClubId))
            return Forbid();

        if (request.Status != CertificateRequestStatus.Pending)
        {
            TempData["Error"] = "Yêu cầu này đã được xử lý.";
            return RedirectToAction(nameof(ClubRequests), new { clubId = request.ClubId });
        }

        request.Status = CertificateRequestStatus.Rejected;
        request.RejectedById = User.FindFirstValue(ClaimTypes.NameIdentifier);
        request.RejectedAtUtc = DateTime.UtcNow;
        request.RejectReason = NormalizeReason(reason);

        await _context.SaveChangesAsync();

        TempData["Success"] = "Đã từ chối yêu cầu.";

        return RedirectToAction(nameof(ClubRequests), new { clubId = request.ClubId });
    }


    // =====================================================
    // 3. ADMIN DUYỆT CẤP
    // =====================================================

    // GET: /Certificates/AdminRequests
    [Authorize(Roles = "Admin")]
    [HttpGet]
    public async Task<IActionResult> AdminRequests()
    {
        var pending = await _context.CertificateRequests
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.Club)
            .Where(r => r.Status == CertificateRequestStatus.ClubConfirmed)
            .OrderBy(r => r.ClubConfirmedAtUtc)
            .ToListAsync();

        var history = await _context.CertificateRequests
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.Club)
            .Where(r =>
                r.Status == CertificateRequestStatus.Approved ||
                r.Status == CertificateRequestStatus.Rejected)
            .OrderByDescending(r => r.ApprovedAtUtc ?? r.RejectedAtUtc)
            .Take(30)
            .ToListAsync();

        return View("Review", await BuildReviewModelAsync(
            isAdminStep: true, null, pending, history));
    }

    // POST: /Certificates/AdminApprove
    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdminApprove(int id)
    {
        var request = await _context.CertificateRequests.FindAsync(id);

        if (request == null)
            return NotFound();

        if (request.Status != CertificateRequestStatus.ClubConfirmed)
        {
            TempData["Error"] = "Chỉ duyệt được yêu cầu đã được CLB xác nhận.";
            return RedirectToAction(nameof(AdminRequests));
        }

        var (total, count) = await GetTotalsAsync(request.UserId);

        if (total < RequiredHours)
        {
            TempData["Error"] = $"Sinh viên chưa đủ {RequiredHours:0.##} giờ tình nguyện.";
            return RedirectToAction(nameof(AdminRequests));
        }

        request.Status = CertificateRequestStatus.Approved;
        request.ApprovedById = User.FindFirstValue(ClaimTypes.NameIdentifier);
        request.ApprovedAtUtc = DateTime.UtcNow;
        request.TotalHours = total;
        request.ActivityCount = count;

        // Sinh mã xác thực ngẫu nhiên 64 ký tự hex.
        request.VerificationCode = Convert.ToHexString(
            RandomNumberGenerator.GetBytes(32));

        await _context.SaveChangesAsync();

        TempData["Success"] = "Đã duyệt cấp giấy chứng nhận.";

        return RedirectToAction(nameof(AdminRequests));
    }

    // POST: /Certificates/AdminReject
    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdminReject(int id, string? reason)
    {
        var request = await _context.CertificateRequests.FindAsync(id);

        if (request == null)
            return NotFound();

        if (request.Status != CertificateRequestStatus.ClubConfirmed)
        {
            TempData["Error"] = "Yêu cầu này không ở bước chờ Admin duyệt.";
            return RedirectToAction(nameof(AdminRequests));
        }

        request.Status = CertificateRequestStatus.Rejected;
        request.RejectedById = User.FindFirstValue(ClaimTypes.NameIdentifier);
        request.RejectedAtUtc = DateTime.UtcNow;
        request.RejectReason = NormalizeReason(reason);

        await _context.SaveChangesAsync();

        TempData["Success"] = "Đã từ chối yêu cầu.";

        return RedirectToAction(nameof(AdminRequests));
    }

    // Tạo dữ liệu cho trang duyệt (dùng chung cho CLB và Admin).
    private async Task<CertificateReviewViewModel> BuildReviewModelAsync(
        bool isAdminStep,
        Club? club,
        List<CertificateRequest> pending,
        List<CertificateRequest> history)
    {
        var userIds = pending.Select(r => r.UserId)
            .Concat(history.Select(r => r.UserId))
            .Distinct()
            .ToList();

        var currentTotals = await GetTotalsForUsersAsync(userIds);

        // Giờ của từng sinh viên tại CLB xác nhận (khóa: UserId|ClubId).
        var clubIds = pending.Select(r => r.ClubId)
            .Concat(history.Select(r => r.ClubId))
            .Distinct()
            .ToList();

        var hoursInClub = (await ValidHours()
                .Where(h =>
                    userIds.Contains(h.UserId) &&
                    clubIds.Contains(h.Event.ClubId))
                .GroupBy(h => new { h.UserId, h.Event.ClubId })
                .Select(g => new { g.Key.UserId, g.Key.ClubId, Hours = g.Sum(x => x.Hours) })
                .ToListAsync())
            .ToDictionary(x => $"{x.UserId}|{x.ClubId}", x => x.Hours);

        CertificateReviewItemViewModel Map(CertificateRequest r) => new()
        {
            Id = r.Id,
            StudentName = r.User.FullName ?? r.User.UserName ?? "",
            StudentCode = r.User.StudentCode ?? "",
            Email = r.User.Email ?? "",
            ClubName = r.Club.Name,
            RequestedHours = r.TotalHours,
            CurrentHours = currentTotals.TryGetValue(r.UserId, out var h) ? h : 0m,
            HoursInClub = hoursInClub.TryGetValue($"{r.UserId}|{r.ClubId}", out var hc) ? hc : 0m,
            ActivityCount = r.ActivityCount,
            Status = r.Status,
            RequestedAtUtc = r.RequestedAtUtc,
            ClubConfirmedAtUtc = r.ClubConfirmedAtUtc,
            ApprovedAtUtc = r.ApprovedAtUtc,
            RejectReason = r.RejectReason
        };

        return new CertificateReviewViewModel
        {
            IsAdminStep = isAdminStep,
            ClubId = club?.Id,
            ClubName = club?.Name,
            RequiredHours = RequiredHours,
            Pending = pending.Select(Map).ToList(),
            History = history.Select(Map).ToList()
        };
    }


    // =====================================================
    // GIẤY CHỨNG NHẬN THEO TỪNG SỰ KIỆN (DỮ LIỆU CŨ)
    // Giữ lại để những giấy đã cấp trước đây vẫn tải/xác thực được.
    // =====================================================

    // GET: /Certificates/Download/1
    // Chủ sở hữu, Admin hoặc Ban chủ nhiệm CLB tổ chức được tải PDF.
    [HttpGet]
    public async Task<IActionResult> Download(int id)
    {
        var currentUserId = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        var certificate = await _context.Certificates
            .AsNoTracking()
            .Include(c => c.User)
            .Include(c => c.Event)
                .ThenInclude(e => e.Club)
            .Include(c => c.Attendance)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (certificate == null)
            return NotFound();

        if (certificate.UserId != currentUserId &&
            !await AuthorizationHelper.CanManageEventAsync(
                _context, User, certificate.EventId))
        {
            return Forbid();
        }

        if (certificate.IsRevoked ||
            !certificate.Attendance.IsValid ||
            certificate.Event.Type != EventType.Volunteer ||
            certificate.Event.Status == EventStatus.Cancelled)
        {
            return BadRequest(
                "Chứng nhận không còn hợp lệ.");
        }

        var volunteerHour = await _context.VolunteerHours
            .AsNoTracking()
            .FirstOrDefaultAsync(h =>
                h.AttendanceId == certificate.AttendanceId &&
                h.UserId == certificate.UserId &&
                h.Hours > 0);

        if (volunteerHour == null)
            return BadRequest("Không có giờ tình nguyện hợp lệ.");

        // Tạo URL tuyệt đối để QR truy cập được từ thiết bị khác.
        var verificationUrl = Url.Action(
            nameof(Verify),
            "Certificates",
            new { code = certificate.VerificationCode },
            Request.Scheme,
            Request.Host.Value);

        if (string.IsNullOrWhiteSpace(verificationUrl))
            return BadRequest("Không thể tạo đường dẫn xác thực.");

        // Chuẩn bị dữ liệu PDF.
        var pdfData = new CertificatePdfData
        {
            FullName =
                certificate.User.FullName ?? "Chưa cập nhật",

            StudentCode =
                certificate.User.StudentCode ?? "Chưa cập nhật",

            EventTitle = certificate.Event.Title,

            ClubName = certificate.Event.Club.Name,

            Location = certificate.Event.Location,

            Hours = volunteerHour.Hours,

            EventStartAtLocal =
                certificate.Event.StartAtUtc.AddHours(7),

            EventEndAtLocal =
                certificate.Event.EndAtUtc.AddHours(7),

            IssuedAtLocal =
                certificate.IssuedAtUtc.AddHours(7),

            VerificationCode =
                certificate.VerificationCode,

            VerificationUrl = verificationUrl
        };

        // Tạo file PDF.
        var pdfBytes = _pdfService.Generate(pdfData);

        return File(
            pdfBytes,
            "application/pdf",
            $"ChungNhan_TinhNguyen_{certificate.Id}.pdf");
    }


    // GET: /Certificates/Verify?code=...
    // Cho phép người ngoài tra cứu chứng nhận.
    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Verify(string? code)
    {
        var model = new CertificateVerifyViewModel
        {
            VerificationCode = code ?? string.Empty
        };

        if (string.IsNullOrWhiteSpace(code))
            return View(model);

        // Ưu tiên tra cứu giấy chứng nhận theo tổng giờ tích lũy.
        var summary = await _context.CertificateRequests
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.Club)
            .FirstOrDefaultAsync(r => r.VerificationCode == code);

        if (summary != null)
        {
            model.Found = true;
            model.IsValid = summary.Status == CertificateRequestStatus.Approved;
            model.RecipientName = summary.User.FullName ?? "Chưa cập nhật";
            model.EventTitle = $"Tổng hợp {summary.ActivityCount} hoạt động tình nguyện";
            model.ClubName = summary.Club.Name;
            model.Hours = summary.TotalHours;
            model.IssuedAtUtc = summary.ApprovedAtUtc ?? summary.RequestedAtUtc;

            return View(model);
        }

        var certificate = await _context.Certificates
            .AsNoTracking()
            .Include(c => c.User)
            .Include(c => c.Event)
                .ThenInclude(e => e.Club)
            .Include(c => c.Attendance)
            .FirstOrDefaultAsync(c =>
                c.VerificationCode == code);

        if (certificate == null)
            return View(model);

        var volunteerHour = await _context.VolunteerHours
            .AsNoTracking()
            .FirstOrDefaultAsync(h =>
                h.AttendanceId == certificate.AttendanceId &&
                h.UserId == certificate.UserId &&
                h.Hours > 0);

        model.Found = true;

        model.IsValid =
            !certificate.IsRevoked &&
            certificate.Attendance.IsValid &&
            certificate.Event.Type == EventType.Volunteer &&
            certificate.Event.Status != EventStatus.Cancelled &&
            volunteerHour != null;

        model.RecipientName =
            certificate.User.FullName ?? "Chưa cập nhật";

        model.EventTitle = certificate.Event.Title;

        model.ClubName = certificate.Event.Club.Name;

        model.Hours = volunteerHour?.Hours ?? 0;

        model.IssuedAtUtc = certificate.IssuedAtUtc;

        return View(model);
    }
}
