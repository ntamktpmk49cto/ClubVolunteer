using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Services;

// CÁCH 2 – Đồng bộ tự động với Google Calendar qua Google Calendar API (OAuth 2.0).
//
// Luồng hoạt động:
//   1. Sinh viên bấm "Kết nối Google Calendar" -> đăng nhập Google -> cho phép quyền quản lý sự kiện lịch.
//   2. Google trả về refresh token, hệ thống lưu vào ApplicationUser.GoogleRefreshToken.
//   3. Mỗi khi sinh viên đăng ký / hủy đăng ký, hoặc CLB sửa / hủy sự kiện, hệ thống tự
//      thêm / cập nhật / xóa sự kiện trên lịch Google của sinh viên, kèm lời nhắc:
//        - thông báo trên điện thoại trước 1 ngày và trước 1 giờ
//        - email trước 1 ngày
//   4. Id sự kiện bên Google được lưu ở EventRegistration.GoogleCalendarEventId để cập nhật / xóa sau này.
//
// Cấu hình (User Secrets):  GoogleCalendar:ClientId, GoogleCalendar:ClientSecret
// Lỗi khi gọi Google chỉ được ghi log, KHÔNG làm hỏng thao tác đăng ký sự kiện.
public class GoogleCalendarService
{
    private const string Scope = "openid email https://www.googleapis.com/auth/calendar.events";
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";
    private const string UserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";
    private const string EventsEndpoint = "https://www.googleapis.com/calendar/v3/calendars/primary/events";
    private const string TimeZoneId = "Asia/Ho_Chi_Minh";

    private readonly ApplicationDbContext _db;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IConfiguration _config;
    private readonly IHttpContextAccessor _httpContext;
    private readonly ILogger<GoogleCalendarService> _logger;

    public GoogleCalendarService(
        ApplicationDbContext db,
        IHttpClientFactory httpFactory,
        IConfiguration config,
        IHttpContextAccessor httpContext,
        ILogger<GoogleCalendarService> logger)
    {
        _db = db;
        _httpFactory = httpFactory;
        _config = config;
        _httpContext = httpContext;
        _logger = logger;
    }

    private string? ClientId => _config["GoogleCalendar:ClientId"];
    private string? ClientSecret => _config["GoogleCalendar:ClientSecret"];

    // Đã khai báo ClientId / ClientSecret chưa.
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);

    // ================== KẾT NỐI / NGẮT KẾT NỐI ==================

    // Link đưa người dùng sang trang đăng nhập và cấp quyền của Google.
    public string BuildAuthorizeUrl(string redirectUri, string state)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = ClientId!,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = Scope,
            ["access_type"] = "offline",   // để nhận refresh token
            ["prompt"] = "consent",        // luôn trả refresh token kể cả khi kết nối lại
            ["include_granted_scopes"] = "true",
            ["state"] = state
        };

        return AuthEndpoint + "?" + string.Join("&",
            query.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)));
    }

    // Đổi mã "code" Google trả về lấy token, lưu lại và đồng bộ các sự kiện sắp tới.
    public async Task<bool> ConnectAsync(string userId, string code, string redirectUri)
    {
        var http = _httpFactory.CreateClient();

        var response = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = ClientId!,
                ["client_secret"] = ClientSecret!,
                ["redirect_uri"] = redirectUri,
                ["grant_type"] = "authorization_code"
            }));

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Google token exchange failed: {Body}",
                await response.Content.ReadAsStringAsync());
            return false;
        }

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();

        if (string.IsNullOrEmpty(token?.RefreshToken) || string.IsNullOrEmpty(token.AccessToken))
            return false;

        // Lấy email tài khoản Google để hiển thị "Đã kết nối với ...".
        string? email = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, UserInfoEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

            using var infoResponse = await http.SendAsync(request);
            if (infoResponse.IsSuccessStatusCode)
                email = (await infoResponse.Content.ReadFromJsonAsync<UserInfo>())?.Email;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không lấy được email Google.");
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null)
            return false;

        user.GoogleRefreshToken = token.RefreshToken;
        user.GoogleCalendarEmail = email;
        user.GoogleCalendarConnectedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        // Đưa luôn các sự kiện đã đăng ký (sắp diễn ra) lên lịch.
        await SyncAllForUserAsync(userId);

        return true;
    }

    // Ngắt kết nối: xóa các sự kiện hệ thống đã thêm, thu hồi quyền và xóa token.
    public async Task DisconnectAsync(string userId)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null || string.IsNullOrEmpty(user.GoogleRefreshToken))
            return;

        var registrations = await _db.EventRegistrations
            .Where(r => r.UserId == userId && r.GoogleCalendarEventId != null)
            .ToListAsync();

        try
        {
            var accessToken = await GetAccessTokenAsync(user);

            if (accessToken != null)
            {
                var http = CreateApiClient(accessToken);

                foreach (var reg in registrations)
                    await http.DeleteAsync($"{EventsEndpoint}/{Uri.EscapeDataString(reg.GoogleCalendarEventId!)}");
            }

            await _httpFactory.CreateClient().PostAsync(RevokeEndpoint,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["token"] = user.GoogleRefreshToken!
                }));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lỗi khi ngắt kết nối Google Calendar.");
        }

        foreach (var reg in registrations)
            reg.GoogleCalendarEventId = null;

        user.GoogleRefreshToken = null;
        user.GoogleCalendarEmail = null;
        user.GoogleCalendarConnectedAtUtc = null;

        await _db.SaveChangesAsync();
    }

    // ================== ĐỒNG BỘ ==================

    // Đồng bộ 1 lượt đăng ký (gọi sau khi sinh viên đăng ký / hủy đăng ký).
    public async Task SyncRegistrationAsync(int eventId, string userId)
    {
        if (!IsConfigured)
            return;

        try
        {
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null || string.IsNullOrEmpty(user.GoogleRefreshToken))
                return;

            var reg = await _db.EventRegistrations
                .Include(r => r.Event).ThenInclude(e => e.Club)
                .FirstOrDefaultAsync(r => r.EventId == eventId && r.UserId == userId);

            if (reg == null)
                return;

            var accessToken = await GetAccessTokenAsync(user);
            if (accessToken == null)
                return;

            await SyncOneAsync(reg, CreateApiClient(accessToken));
            await _db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không đồng bộ được Google Calendar (event {EventId}).", eventId);
        }
    }

    // Đồng bộ một sự kiện cho mọi sinh viên đã kết nối (gọi sau khi CLB sửa / hủy sự kiện).
    public async Task SyncEventAsync(int eventId)
    {
        if (!IsConfigured)
            return;

        var registrations = await _db.EventRegistrations
            .Include(r => r.Event).ThenInclude(e => e.Club)
            .Include(r => r.User)
            .Where(r => r.EventId == eventId && r.User.GoogleRefreshToken != null)
            .ToListAsync();

        foreach (var reg in registrations)
        {
            try
            {
                var accessToken = await GetAccessTokenAsync(reg.User);
                if (accessToken != null)
                    await SyncOneAsync(reg, CreateApiClient(accessToken));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không đồng bộ được Google Calendar cho {UserId}.", reg.UserId);
            }
        }

        await _db.SaveChangesAsync();
    }

    // Đồng bộ tất cả sự kiện sắp diễn ra của một sinh viên (sau khi kết nối, hoặc bấm "Đồng bộ lại").
    public async Task<int> SyncAllForUserAsync(string userId)
    {
        if (!IsConfigured)
            return 0;

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null || string.IsNullOrEmpty(user.GoogleRefreshToken))
            return 0;

        var now = DateTime.UtcNow;

        var registrations = await _db.EventRegistrations
            .Include(r => r.Event).ThenInclude(e => e.Club)
            .Where(r => r.UserId == userId && r.Event.EndAtUtc > now)
            .ToListAsync();

        var accessToken = await GetAccessTokenAsync(user);
        if (accessToken == null)
            return 0;

        var http = CreateApiClient(accessToken);
        int count = 0;

        foreach (var reg in registrations)
        {
            try
            {
                await SyncOneAsync(reg, http);
                if (reg.GoogleCalendarEventId != null)
                    count++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không đồng bộ được sự kiện {EventId}.", reg.EventId);
            }
        }

        await _db.SaveChangesAsync();
        return count;
    }

    // Thêm / cập nhật / xóa đúng 1 sự kiện trên lịch Google (chưa SaveChanges).
    private async Task SyncOneAsync(EventRegistration reg, HttpClient http)
    {
        var e = reg.Event;

        // Không động vào sự kiện đã kết thúc (giữ lại làm lịch sử trên lịch của sinh viên).
        if (e.EndAtUtc <= DateTime.UtcNow)
            return;

        bool shouldBeOnCalendar =
            (reg.Status == RegistrationStatus.Confirmed || reg.Status == RegistrationStatus.Waitlisted) &&
            e.Status != EventStatus.Cancelled;

        if (shouldBeOnCalendar)
        {
            var body = BuildGoogleEvent(reg);

            if (reg.GoogleCalendarEventId != null)
            {
                var update = await http.PutAsJsonAsync(
                    $"{EventsEndpoint}/{Uri.EscapeDataString(reg.GoogleCalendarEventId)}", body);

                if (update.IsSuccessStatusCode)
                    return;

                // Sinh viên đã tự xóa sự kiện trên Google -> tạo lại.
                if (update.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    reg.GoogleCalendarEventId = null;
                else
                    update.EnsureSuccessStatusCode();
            }

            var create = await http.PostAsJsonAsync(EventsEndpoint, body);
            create.EnsureSuccessStatusCode();

            reg.GoogleCalendarEventId =
                (await create.Content.ReadFromJsonAsync<GoogleEventResponse>())?.Id;
        }
        else if (reg.GoogleCalendarEventId != null)
        {
            var delete = await http.DeleteAsync(
                $"{EventsEndpoint}/{Uri.EscapeDataString(reg.GoogleCalendarEventId)}");

            if (delete.IsSuccessStatusCode ||
                delete.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                reg.GoogleCalendarEventId = null;
            }
        }
    }

    // Nội dung sự kiện gửi lên Google Calendar (kèm lời nhắc).
    private object BuildGoogleEvent(EventRegistration reg)
    {
        var e = reg.Event;
        var description = new StringBuilder();

        if (reg.Status == RegistrationStatus.Waitlisted)
            description.AppendLine("Bạn đang ở DANH SÁCH CHỜ của sự kiện này.");

        if (!string.IsNullOrWhiteSpace(e.Club?.Name))
            description.AppendLine($"Đơn vị tổ chức: {e.Club.Name}");

        if (e.Type == EventType.Volunteer && e.VolunteerHours > 0)
            description.AppendLine($"Giờ tình nguyện: {e.VolunteerHours:0.##} giờ");

        if (!string.IsNullOrWhiteSpace(e.Description))
        {
            description.AppendLine();
            description.AppendLine(e.Description.Trim());
        }

        var request = _httpContext.HttpContext?.Request;
        if (request != null)
        {
            description.AppendLine();
            description.AppendLine($"Chi tiết: {request.Scheme}://{request.Host}/Events/Details/{e.Id}");
        }

        return new
        {
            summary = (reg.Status == RegistrationStatus.Waitlisted ? "[Danh sách chờ] " : "") + e.Title,
            location = e.Location,
            description = description.ToString().Trim(),
            start = new { dateTime = ToIso(e.StartAtUtc), timeZone = TimeZoneId },
            end = new { dateTime = ToIso(e.EndAtUtc), timeZone = TimeZoneId },
            reminders = new
            {
                useDefault = false,
                overrides = new[]
                {
                    new { method = "popup", minutes = 24 * 60 }, // trước 1 ngày
                    new { method = "popup", minutes = 60 },      // trước 1 giờ
                    new { method = "email", minutes = 24 * 60 }  // email trước 1 ngày
                }
            }
        };
    }

    // ================== HÀM PHỤ ==================

    // Dùng refresh token để lấy access token mới (hết hạn sau khoảng 1 giờ).
    private async Task<string?> GetAccessTokenAsync(ApplicationUser user)
    {
        if (string.IsNullOrEmpty(user.GoogleRefreshToken))
            return null;

        var response = await _httpFactory.CreateClient().PostAsync(TokenEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId!,
                ["client_secret"] = ClientSecret!,
                ["refresh_token"] = user.GoogleRefreshToken,
                ["grant_type"] = "refresh_token"
            }));

        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<TokenResponse>())?.AccessToken;

        var body = await response.Content.ReadAsStringAsync();
        _logger.LogWarning("Google refresh token failed: {Body}", body);

        // Sinh viên đã thu hồi quyền hoặc token hết hạn -> coi như ngắt kết nối.
        if (body.Contains("invalid_grant"))
        {
            user.GoogleRefreshToken = null;
            user.GoogleCalendarConnectedAtUtc = null;
            await _db.SaveChangesAsync();
        }

        return null;
    }

    private HttpClient CreateApiClient(string accessToken)
    {
        var http = _httpFactory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return http;
    }

    private static string ToIso(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc)
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; set; }
    }

    private sealed class GoogleEventResponse
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }
    }

    private sealed class UserInfo
    {
        [JsonPropertyName("email")]
        public string? Email { get; set; }
    }
}
