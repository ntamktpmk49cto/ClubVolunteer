using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Controllers;

[Authorize]
public class GoogleCalendarController : Controller
{
    private const string CalendarEventsScope =
        "https://www.googleapis.com/auth/calendar.events.owned";

    private const string UserEmailScope =
        "https://www.googleapis.com/auth/userinfo.email";

    private const string OAuthStateKey = "GoogleCalendar.OAuthState";
    private const string OAuthUserKey = "GoogleCalendar.OAuthUserId";

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IGoogleCalendarSyncService _calendarSync;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GoogleCalendarController> _logger;

    public GoogleCalendarController(
        ApplicationDbContext db,
        UserManager<ApplicationUser> users,
        IGoogleCalendarSyncService calendarSync,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<GoogleCalendarController> logger)
    {
        _db = db;
        _users = users;
        _calendarSync = calendarSync;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<IActionResult> Index()
    {
        var userId = _users.GetUserId(User);

        if (userId == null)
            return Challenge();

        var connection = await _calendarSync.GetConnectionAsync(userId);

        ViewData["LinkedEventsCount"] =
            await _db.GoogleCalendarEventLinks.CountAsync(
                x => x.UserId == userId);

        return View(connection);
    }

    [HttpGet]
    public IActionResult Connect()
    {
        var clientId = _configuration["GoogleCalendar:ClientId"];

        if (string.IsNullOrWhiteSpace(clientId))
        {
            TempData["Error"] =
                "Chưa cấu hình Google OAuth Client ID. Hãy thực hiện bước cấu hình Google Cloud và User Secrets.";
            return RedirectToAction(nameof(Index));
        }

        var userId = _users.GetUserId(User);

        if (userId == null)
            return Challenge();

        var state = Convert.ToHexString(
            RandomNumberGenerator.GetBytes(32));

        // TempData được ASP.NET Core bảo vệ bằng Data Protection.
        // State chỉ dùng một lần trong callback để chống CSRF.
        TempData[OAuthStateKey] = state;
        TempData[OAuthUserKey] = userId;

        var redirectUri = GetRedirectUri();

        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = string.Join(
                " ",
                "openid",
                UserEmailScope,
                CalendarEventsScope),
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["include_granted_scopes"] = "true",
            ["state"] = state
        };

        var url =
            "https://accounts.google.com/o/oauth2/v2/auth?"
            + string.Join(
                "&",
                query.Select(x =>
                    Uri.EscapeDataString(x.Key)
                    + "="
                    + Uri.EscapeDataString(x.Value)));

        return Redirect(url);
    }

    [HttpGet]
    public async Task<IActionResult> Callback(
        string? code,
        string? state,
        string? error)
    {
        var expectedState = TempData[OAuthStateKey] as string;
        var expectedUserId = TempData[OAuthUserKey] as string;
        var currentUserId = _users.GetUserId(User);

        if (string.IsNullOrWhiteSpace(expectedState) ||
            string.IsNullOrWhiteSpace(state) ||
            string.IsNullOrWhiteSpace(expectedUserId) ||
            string.IsNullOrWhiteSpace(currentUserId) ||
            !string.Equals(expectedUserId, currentUserId, StringComparison.Ordinal))
        {
            TempData["Error"] =
                "Phiên kết nối Google không hợp lệ hoặc đã hết hạn. Hãy thử kết nối lại.";
            return RedirectToAction(nameof(Index));
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expectedState);
        var suppliedBytes = Encoding.UTF8.GetBytes(state);

        if (expectedBytes.Length != suppliedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(
                expectedBytes,
                suppliedBytes))
        {
            TempData["Error"] =
                "Không xác thực được phiên OAuth. Hãy thử kết nối lại.";
            return RedirectToAction(nameof(Index));
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            TempData["Error"] =
                error == "access_denied"
                    ? "Bạn đã từ chối cấp quyền Google Calendar."
                    : "Google không thể hoàn tất quá trình cấp quyền: " + error;

            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            TempData["Error"] =
                "Google không trả về authorization code.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var clientId = _configuration["GoogleCalendar:ClientId"];
            var clientSecret = _configuration["GoogleCalendar:ClientSecret"];

            if (string.IsNullOrWhiteSpace(clientId) ||
                string.IsNullOrWhiteSpace(clientSecret))
            {
                throw new InvalidOperationException(
                    "Thiếu Google OAuth Client ID hoặc Client Secret.");
            }

            var redirectUri = GetRedirectUri();

            using var client = _httpClientFactory.CreateClient();

            using var tokenResponse = await client.PostAsync(
                "https://oauth2.googleapis.com/token",
                new FormUrlEncodedContent(
                    new Dictionary<string, string>
                    {
                        ["code"] = code,
                        ["client_id"] = clientId,
                        ["client_secret"] = clientSecret,
                        ["redirect_uri"] = redirectUri,
                        ["grant_type"] = "authorization_code"
                    }));

            var tokenJson =
                await tokenResponse.Content.ReadAsStringAsync();

            if (!tokenResponse.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Google OAuth token exchange failed with status {StatusCode}.",
                    (int)tokenResponse.StatusCode);

                throw new InvalidOperationException(
                    "Google không chấp nhận mã xác thực. Hãy kiểm tra Redirect URI trong Google Cloud Console.");
            }

            using var document = JsonDocument.Parse(tokenJson);
            var root = document.RootElement;

            var accessToken =
                root.GetProperty("access_token").GetString();

            var refreshToken =
                root.TryGetProperty("refresh_token", out var refreshElement)
                    ? refreshElement.GetString()
                    : null;

            var expiresIn =
                root.TryGetProperty("expires_in", out var expiresElement)
                    ? expiresElement.GetInt32()
                    : 3600;

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                throw new InvalidOperationException(
                    "Google không trả về access token.");
            }

            var googleEmail =
                await GetGoogleEmailAsync(client, accessToken);

            await _calendarSync.SaveConnectionAsync(
                currentUserId,
                accessToken,
                refreshToken,
                DateTime.UtcNow.AddSeconds(expiresIn),
                googleEmail);

            // Tự đồng bộ toàn bộ sự kiện mà người dùng đã đăng ký được xác nhận.
            // Các liên kết cũ không còn đăng ký sẽ được gỡ khỏi Google Calendar.
            var syncResult =
                await SyncRegisteredEventsForUserAsync(currentUserId);

            TempData["Success"] =
                "Đã kết nối Google Calendar thành công. "
                + $"Đã tự đồng bộ {syncResult.SyncedCount} sự kiện đã đăng ký.";

            if (syncResult.RemovedCount > 0)
            {
                TempData["Success"] +=
                    $" Đã xóa {syncResult.RemovedCount} sự kiện không còn đăng ký.";
            }

            if (syncResult.Errors.Count > 0)
            {
                TempData["Warning"] =
                    "Một số sự kiện chưa đồng bộ được: "
                    + string.Join(" | ", syncResult.Errors.Take(3));
            }

            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Google Calendar OAuth callback failed for user {UserId}.",
                currentUserId);

            TempData["Error"] =
                "Không thể kết nối Google Calendar: " + ex.Message;

            return RedirectToAction(nameof(Index));
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Disconnect()
    {
        var userId = _users.GetUserId(User);

        if (userId == null)
            return Challenge();

        await _calendarSync.DisconnectAsync(userId);

        TempData["Success"] =
            "Đã ngắt kết nối Google Calendar. Những sự kiện đã thêm trước đây vẫn nằm trong Google Calendar, nhưng sẽ không tiếp tục được hệ thống cập nhật cho đến khi bạn kết nối lại.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncNow()
    {
        var userId = _users.GetUserId(User);

        if (userId == null)
            return Challenge();

        var connection = await _calendarSync.GetConnectionAsync(userId);

        if (connection == null || !connection.IsConnected)
        {
            TempData["Error"] =
                "Bạn chưa kết nối Google Calendar.";
            return RedirectToAction(nameof(Index));
        }

        var syncResult = await SyncRegisteredEventsForUserAsync(userId);

        TempData["Success"] =
            $"Đã tự đồng bộ {syncResult.SyncedCount} sự kiện đã đăng ký với Google Calendar.";

        if (syncResult.RemovedCount > 0)
        {
            TempData["Success"] +=
                $" Đã xóa {syncResult.RemovedCount} sự kiện không còn đăng ký.";
        }

        if (syncResult.Errors.Count > 0)
        {
            TempData["Warning"] =
                "Một số sự kiện chưa đồng bộ được: "
                + string.Join(" | ", syncResult.Errors.Take(3));
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddEvent(int eventId)
    {
        var userId = _users.GetUserId(User);

        if (userId == null)
            return Challenge();

        var connection = await _calendarSync.GetConnectionAsync(userId);

        if (connection == null || !connection.IsConnected)
        {
            TempData["Info"] =
                "Hãy kết nối tài khoản Google Calendar trước khi thêm sự kiện.";
            return RedirectToAction(nameof(Index));
        }

        var result =
            await _calendarSync.AddEventForUserAsync(userId, eventId);

        if (result.Success)
            TempData["Success"] = result.Message;
        else
            TempData["Error"] = result.Message;

        return RedirectToAction(
            "Details",
            "Events",
            new { id = eventId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveEvent(int eventId)
    {
        var userId = _users.GetUserId(User);

        if (userId == null)
            return Challenge();

        var result =
            await _calendarSync.RemoveEventForUserAsync(userId, eventId);

        if (result.Success)
            TempData["Success"] = result.Message;
        else
            TempData["Error"] = result.Message;

        return RedirectToAction(
            "Details",
            "Events",
            new { id = eventId });
    }

    private async Task<(int SyncedCount, int RemovedCount, List<string> Errors)>
        SyncRegisteredEventsForUserAsync(string userId)
    {
        // Chỉ lấy các lượt đăng ký đã được xác nhận hoặc đã tham dự.
        // Người đang ở danh sách chờ chưa được thêm vào lịch cá nhân.
        var registeredEventIds = await _db.EventRegistrations
            .AsNoTracking()
            .Where(x =>
                x.UserId == userId &&
                (x.Status == RegistrationStatus.Confirmed ||
                 x.Status == RegistrationStatus.Attended) &&
                (x.Event.Status == EventStatus.Published ||
                 x.Event.Status == EventStatus.InProgress ||
                 x.Event.Status == EventStatus.Completed))
            .Select(x => x.EventId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync();

        var registeredEventIdSet = registeredEventIds.ToHashSet();

        var errors = new List<string>();
        var removedCount = 0;
        var syncedCount = 0;

        // Xóa những liên kết cũ mà người dùng không còn đăng ký tham gia.
        var linkedEventIds = await _db.GoogleCalendarEventLinks
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.EventId)
            .Distinct()
            .ToListAsync();

        foreach (var eventId in linkedEventIds.Where(x => !registeredEventIdSet.Contains(x)))
        {
            var removeResult =
                await _calendarSync.RemoveEventForUserAsync(userId, eventId);

            if (removeResult.Success)
            {
                removedCount++;
            }
            else
            {
                errors.Add($"Sự kiện #{eventId}: {removeResult.Message}");
            }
        }

        // Thêm hoặc cập nhật những sự kiện người dùng đang đăng ký.
        // AddEventForUserAsync kiểm tra liên kết hiện có để không tạo bản sao trùng.
        foreach (var eventId in registeredEventIds)
        {
            var addResult =
                await _calendarSync.AddEventForUserAsync(userId, eventId);

            if (addResult.Success)
            {
                syncedCount++;
            }
            else
            {
                errors.Add($"Sự kiện #{eventId}: {addResult.Message}");
            }
        }

        return (syncedCount, removedCount, errors);
    }

    private string GetRedirectUri()
    {
        var configured = _configuration["GoogleCalendar:RedirectUri"];

        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        return Url.Action(
            nameof(Callback),
            "GoogleCalendar",
            values: null,
            protocol: Request.Scheme)
            ?? throw new InvalidOperationException(
                "Không thể tạo Google OAuth Redirect URI.");
    }

    private static async Task<string?> GetGoogleEmailAsync(
        HttpClient client,
        string accessToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "https://openidconnect.googleapis.com/v1/userinfo");

        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                accessToken);

        using var response = await client.SendAsync(request);

        if (!response.IsSuccessStatusCode)
            return null;

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        return document.RootElement.TryGetProperty("email", out var email)
            ? email.GetString()
            : null;
    }
}
