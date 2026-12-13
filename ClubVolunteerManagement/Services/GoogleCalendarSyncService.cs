using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Services;

public class GoogleCalendarSyncService : IGoogleCalendarSyncService
{
    private const string CalendarApiBase =
        "https://www.googleapis.com/calendar/v3/calendars/";

    private const string TokenEndpoint =
        "https://oauth2.googleapis.com/token";

    private const string RevokeEndpoint =
        "https://oauth2.googleapis.com/revoke";

    private readonly ApplicationDbContext _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly IDataProtector _tokenProtector;
    private readonly ILogger<GoogleCalendarSyncService> _logger;

    public GoogleCalendarSyncService(
        ApplicationDbContext db,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IDataProtectionProvider dataProtectionProvider,
        ILogger<GoogleCalendarSyncService> logger)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _tokenProtector = dataProtectionProvider.CreateProtector(
            "ClubVolunteer.GoogleCalendar.Token.v1");
        _logger = logger;
    }

    public Task<GoogleCalendarConnection?> GetConnectionAsync(string userId)
    {
        return _db.GoogleCalendarConnections
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId);
    }

    public async Task SaveConnectionAsync(
        string userId,
        string accessToken,
        string? refreshToken,
        DateTime accessTokenExpiresUtc,
        string? googleEmail)
    {
        var connection = await _db.GoogleCalendarConnections
            .FirstOrDefaultAsync(x => x.UserId == userId);

        if (connection == null)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                throw new InvalidOperationException(
                    "Google không trả về refresh token. Hãy ngắt kết nối ứng dụng trong tài khoản Google rồi kết nối lại.");
            }

            connection = new GoogleCalendarConnection
            {
                UserId = userId,
                CreatedAtUtc = DateTime.UtcNow
            };

            _db.GoogleCalendarConnections.Add(connection);
        }

        // Google có thể không gửi refresh_token trong những lần cấp quyền tiếp theo.
        // Khi đó phải giữ refresh token cũ, không ghi đè bằng chuỗi rỗng.
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            connection.RefreshTokenProtected =
                _tokenProtector.Protect(refreshToken);
        }

        if (string.IsNullOrWhiteSpace(connection.RefreshTokenProtected))
        {
            throw new InvalidOperationException(
                "Không có refresh token để duy trì kết nối Google Calendar.");
        }

        connection.AccessTokenProtected =
            _tokenProtector.Protect(accessToken);

        connection.AccessTokenExpiresUtc = accessTokenExpiresUtc;
        connection.GoogleEmail = googleEmail;
        connection.IsConnected = true;
        connection.UpdatedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync();
    }

    public async Task DisconnectAsync(string userId)
    {
        var connection = await _db.GoogleCalendarConnections
            .FirstOrDefaultAsync(x => x.UserId == userId);

        if (connection == null)
            return;

        // Cố gắng thu hồi quyền OAuth ở Google. Dù bước này lỗi,
        // người dùng vẫn có thể ngắt liên kết trong hệ thống.
        try
        {
            if (!string.IsNullOrWhiteSpace(connection.RefreshTokenProtected))
            {
                var refreshToken =
                    _tokenProtector.Unprotect(connection.RefreshTokenProtected);

                using var client = _httpClientFactory.CreateClient();

                using var response = await client.PostAsync(
                    RevokeEndpoint,
                    new FormUrlEncodedContent(
                        new Dictionary<string, string>
                        {
                            ["token"] = refreshToken
                        }));

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Google OAuth revoke returned status {StatusCode} for user {UserId}.",
                        (int)response.StatusCode,
                        userId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Could not revoke Google OAuth token for user {UserId}.",
                userId);
        }

        // Giữ các GoogleCalendarEventLinks để khi người dùng kết nối lại,
        // hệ thống có thể tiếp tục cập nhật các sự kiện đã thêm trước đó.
        _db.GoogleCalendarConnections.Remove(connection);
        await _db.SaveChangesAsync();
    }

    public async Task<(bool Success, string Message, bool AlreadyLinked)>
        AddEventForUserAsync(string userId, int eventId)
    {
        var connection = await _db.GoogleCalendarConnections
            .FirstOrDefaultAsync(x =>
                x.UserId == userId && x.IsConnected);

        if (connection == null)
        {
            return (
                false,
                "Bạn chưa kết nối Google Calendar. Hãy kết nối trước khi thêm sự kiện.",
                false);
        }

        var eventItem = await _db.Events
            .Include(x => x.Club)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == eventId);

        if (eventItem == null)
            return (false, "Không tìm thấy sự kiện.", false);

        if (eventItem.Status == EventStatus.Cancelled)
            return (false, "Sự kiện đã bị hủy, không thể thêm vào lịch.", false);

        if (eventItem.Status != EventStatus.Published &&
            eventItem.Status != EventStatus.InProgress &&
            eventItem.Status != EventStatus.Completed)
        {
            return (
                false,
                "Chỉ sự kiện đã công bố, đang diễn ra hoặc đã hoàn thành mới có thể thêm vào lịch cá nhân.",
                false);
        }

        var link = await _db.GoogleCalendarEventLinks
            .FirstOrDefaultAsync(x =>
                x.UserId == userId && x.EventId == eventId);

        bool alreadyLinked =
            link != null &&
            !string.IsNullOrWhiteSpace(link.GoogleEventId);

        if (link == null)
        {
            link = new GoogleCalendarEventLink
            {
                UserId = userId,
                EventId = eventId,
                CalendarId = "primary"
            };

            _db.GoogleCalendarEventLinks.Add(link);
            await _db.SaveChangesAsync();
        }

        try
        {
            var googleEventId =
                await UpsertGoogleEventAsync(connection, eventItem, link);

            link.GoogleEventId = googleEventId;
            link.LastSyncedAtUtc = DateTime.UtcNow;
            link.LastSyncError = null;

            await _db.SaveChangesAsync();

            return (
                true,
                alreadyLinked
                    ? "Sự kiện đã có trong Google Calendar. Thông tin mới nhất đã được đồng bộ."
                    : "Đã thêm sự kiện vào Google Calendar cá nhân.",
                alreadyLinked);
        }
        catch (Exception ex)
        {
            link.LastSyncError = Truncate(ex.Message, 1500);
            await _db.SaveChangesAsync();

            _logger.LogWarning(
                ex,
                "Could not add event {EventId} to Google Calendar for user {UserId}.",
                eventId,
                userId);

            return (
                false,
                "Không thể đồng bộ sự kiện với Google Calendar: " + ex.Message,
                alreadyLinked);
        }
    }

    public async Task<int> SyncEventAsync(int eventId)
    {
        var eventItem = await _db.Events
            .Include(x => x.Club)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == eventId);

        if (eventItem == null)
            return 0;

        var links = await _db.GoogleCalendarEventLinks
            .Where(x => x.EventId == eventId)
            .ToListAsync();

        int successCount = 0;

        foreach (var link in links)
        {
            var connection = await _db.GoogleCalendarConnections
                .FirstOrDefaultAsync(x =>
                    x.UserId == link.UserId && x.IsConnected);

            // Người dùng đã ngắt kết nối: giữ liên kết để thử lại sau khi kết nối lại.
            if (connection == null)
                continue;

            try
            {
                if (eventItem.Status == EventStatus.Cancelled)
                {
                    // Sự kiện đã hủy: xóa bản sao trong lịch Google cá nhân.
                    await DeleteGoogleEventAsync(connection, link);

                    _db.GoogleCalendarEventLinks.Remove(link);
                    successCount++;
                }
                else
                {
                    var googleEventId =
                        await UpsertGoogleEventAsync(connection, eventItem, link);

                    link.GoogleEventId = googleEventId;
                    link.LastSyncedAtUtc = DateTime.UtcNow;
                    link.LastSyncError = null;
                    successCount++;
                }
            }
            catch (Exception ex)
            {
                link.LastSyncError = Truncate(ex.Message, 1500);

                _logger.LogWarning(
                    ex,
                    "Could not sync event {EventId} for Google user {UserId}.",
                    eventId,
                    link.UserId);
            }

            await _db.SaveChangesAsync();
        }

        return successCount;
    }

    public async Task<int> SyncAllForUserAsync(string userId)
    {
        var links = await _db.GoogleCalendarEventLinks
            .Where(x => x.UserId == userId)
            .ToListAsync();

        int successCount = 0;

        foreach (var link in links)
        {
            var connection = await _db.GoogleCalendarConnections
                .FirstOrDefaultAsync(x =>
                    x.UserId == userId && x.IsConnected);

            if (connection == null)
                break;

            var eventItem = await _db.Events
                .Include(x => x.Club)
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == link.EventId);

            if (eventItem == null)
                continue;

            try
            {
                if (eventItem.Status == EventStatus.Cancelled)
                {
                    // Dọn các sự kiện đã bị hủy trong lần kết nối lại/đồng bộ lại.
                    await DeleteGoogleEventAsync(connection, link);

                    _db.GoogleCalendarEventLinks.Remove(link);
                    successCount++;
                }
                else
                {
                    var googleEventId =
                        await UpsertGoogleEventAsync(connection, eventItem, link);

                    link.GoogleEventId = googleEventId;
                    link.LastSyncedAtUtc = DateTime.UtcNow;
                    link.LastSyncError = null;
                    successCount++;
                }
            }
            catch (Exception ex)
            {
                link.LastSyncError = Truncate(ex.Message, 1500);

                _logger.LogWarning(
                    ex,
                    "Could not resync event {EventId} for Google user {UserId}.",
                    link.EventId,
                    userId);
            }

            await _db.SaveChangesAsync();
        }

        return successCount;
    }

    public async Task<(bool Success, string Message)>
        RemoveEventForUserAsync(string userId, int eventId)
    {
        var link = await _db.GoogleCalendarEventLinks
            .FirstOrDefaultAsync(x =>
                x.UserId == userId && x.EventId == eventId);

        if (link == null)
            return (true, "Sự kiện chưa được liên kết với Google Calendar.");

        var connection = await _db.GoogleCalendarConnections
            .FirstOrDefaultAsync(x =>
                x.UserId == userId && x.IsConnected);

        if (connection == null &&
            !string.IsNullOrWhiteSpace(link.GoogleEventId))
        {
            return (
                false,
                "Hãy kết nối lại Google Calendar trước khi xóa sự kiện đã đồng bộ.");
        }

        if (connection != null &&
            !string.IsNullOrWhiteSpace(link.GoogleEventId))
        {
            try
            {
                var url =
                    CalendarApiBase
                    + Uri.EscapeDataString(link.CalendarId)
                    + "/events/"
                    + Uri.EscapeDataString(link.GoogleEventId);

                using var response = await SendCalendarRequestAsync(
                    connection,
                    HttpMethod.Delete,
                    url,
                    null);

                if (response.StatusCode != HttpStatusCode.NotFound &&
                    response.StatusCode != HttpStatusCode.Gone &&
                    !response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    return (
                        false,
                        "Google Calendar không thể xóa sự kiện: " +
                        Truncate(error, 700));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Could not remove Google event for user {UserId}, event {EventId}.",
                    userId,
                    eventId);

                return (false, "Không thể xóa sự kiện trên Google Calendar: " + ex.Message);
            }
        }

        _db.GoogleCalendarEventLinks.Remove(link);
        await _db.SaveChangesAsync();

        return (true, "Đã xóa sự kiện khỏi Google Calendar cá nhân.");
    }

    private async Task DeleteGoogleEventAsync(
        GoogleCalendarConnection connection,
        GoogleCalendarEventLink link)
    {
        if (string.IsNullOrWhiteSpace(link.GoogleEventId))
            return;

        var calendarId = string.IsNullOrWhiteSpace(link.CalendarId)
            ? "primary"
            : link.CalendarId;

        var url =
            CalendarApiBase
            + Uri.EscapeDataString(calendarId)
            + "/events/"
            + Uri.EscapeDataString(link.GoogleEventId);

        using var response = await SendCalendarRequestAsync(
            connection,
            HttpMethod.Delete,
            url,
            null);

        if (response.StatusCode == HttpStatusCode.NotFound ||
            response.StatusCode == HttpStatusCode.Gone ||
            response.IsSuccessStatusCode)
        {
            return;
        }

        var error = await response.Content.ReadAsStringAsync();

        throw new InvalidOperationException(
            "Google Calendar không thể xóa sự kiện đã hủy: " +
            Truncate(error, 700));
    }

    private async Task<string> UpsertGoogleEventAsync(
        GoogleCalendarConnection connection,
        Event eventItem,
        GoogleCalendarEventLink link)
    {
        var calendarId = string.IsNullOrWhiteSpace(link.CalendarId)
            ? "primary"
            : link.CalendarId;

        var payload = BuildGoogleEventPayload(eventItem);

        if (!string.IsNullOrWhiteSpace(link.GoogleEventId))
        {
            var updateUrl =
                CalendarApiBase
                + Uri.EscapeDataString(calendarId)
                + "/events/"
                + Uri.EscapeDataString(link.GoogleEventId);

            using var updateResponse = await SendCalendarRequestAsync(
                connection,
                new HttpMethod("PATCH"),
                updateUrl,
                payload);

            if (updateResponse.IsSuccessStatusCode)
                return link.GoogleEventId;

            if (updateResponse.StatusCode != HttpStatusCode.NotFound &&
                (int)updateResponse.StatusCode != 410)
            {
                var error = await updateResponse.Content.ReadAsStringAsync();

                throw new InvalidOperationException(
                    "Google Calendar từ chối cập nhật sự kiện: " +
                    Truncate(error, 700));
            }

            // Người dùng có thể đã xóa sự kiện trực tiếp trên Google.
            // Khi đó tạo lại một bản sao mới.
        }

        var insertUrl =
            CalendarApiBase
            + Uri.EscapeDataString(calendarId)
            + "/events";

        using var insertResponse = await SendCalendarRequestAsync(
            connection,
            HttpMethod.Post,
            insertUrl,
            payload);

        var responseBody =
            await insertResponse.Content.ReadAsStringAsync();

        if (!insertResponse.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                "Google Calendar từ chối tạo sự kiện: " +
                Truncate(responseBody, 700));
        }

        using var document = JsonDocument.Parse(responseBody);

        if (!document.RootElement.TryGetProperty("id", out var idElement))
            throw new InvalidOperationException(
                "Google Calendar không trả về mã sự kiện.");

        var googleEventId = idElement.GetString();

        if (string.IsNullOrWhiteSpace(googleEventId))
            throw new InvalidOperationException(
                "Mã sự kiện Google Calendar không hợp lệ.");

        return googleEventId;
    }

    private static object BuildGoogleEventPayload(Event eventItem)
    {
        var clubName = eventItem.Club?.Name ?? "Câu lạc bộ";
        var summary = eventItem.Title;

        var descriptionParts = new List<string>();

        if (!string.IsNullOrWhiteSpace(eventItem.Description))
            descriptionParts.Add(eventItem.Description.Trim());

        descriptionParts.Add("Đơn vị tổ chức: " + clubName);

        descriptionParts.Add(
            "Thông tin được đồng bộ từ Club Volunteer Management.");

        var startUtc = DateTime.SpecifyKind(
            eventItem.StartAtUtc,
            DateTimeKind.Utc);

        var endUtc = DateTime.SpecifyKind(
            eventItem.EndAtUtc,
            DateTimeKind.Utc);

        return new
        {
            summary,
            location = eventItem.Location,
            description = string.Join("\n\n", descriptionParts),
            start = new
            {
                dateTime = startUtc.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    System.Globalization.CultureInfo.InvariantCulture),
                timeZone = "UTC"
            },
            end = new
            {
                dateTime = endUtc.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    System.Globalization.CultureInfo.InvariantCulture),
                timeZone = "UTC"
            },
            extendedProperties = new Dictionary<string, object>
            {
                ["private"] = new Dictionary<string, string>
                {
                    ["clubVolunteerEventId"] = eventItem.Id.ToString(),
                    ["source"] = "ClubVolunteerManagement"
                }
            }
        };
    }

    private async Task<HttpResponseMessage> SendCalendarRequestAsync(
        GoogleCalendarConnection connection,
        HttpMethod method,
        string url,
        object? payload)
    {
        var client = _httpClientFactory.CreateClient();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var accessToken = await GetAccessTokenAsync(
                connection,
                forceRefresh: attempt == 1);

            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", accessToken);

            if (payload != null)
            {
                var json = JsonSerializer.Serialize(payload);
                request.Content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json");
            }

            var response = await client.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized &&
                attempt == 0)
            {
                response.Dispose();
                continue;
            }

            return response;
        }

        throw new InvalidOperationException(
            "Không thể xác thực với Google Calendar. Hãy kết nối lại tài khoản Google.");
    }

    private async Task<string> GetAccessTokenAsync(
        GoogleCalendarConnection connection,
        bool forceRefresh = false)
    {
        if (!forceRefresh &&
            !string.IsNullOrWhiteSpace(connection.AccessTokenProtected) &&
            connection.AccessTokenExpiresUtc > DateTime.UtcNow.AddMinutes(2))
        {
            try
            {
                return _tokenProtector.Unprotect(
                    connection.AccessTokenProtected);
            }
            catch (CryptographicException)
            {
                // Token không giải mã được, thử refresh bên dưới.
            }
        }

        if (string.IsNullOrWhiteSpace(connection.RefreshTokenProtected))
        {
            connection.IsConnected = false;
            await _db.SaveChangesAsync();

            throw new InvalidOperationException(
                "Không còn refresh token. Hãy kết nối lại Google Calendar.");
        }

        string refreshToken;

        try
        {
            refreshToken = _tokenProtector.Unprotect(
                connection.RefreshTokenProtected);
        }
        catch (CryptographicException)
        {
            connection.IsConnected = false;
            await _db.SaveChangesAsync();

            throw new InvalidOperationException(
                "Không thể giải mã thông tin kết nối Google. Hãy kết nối lại tài khoản.");
        }

        var clientId = _configuration["GoogleCalendar:ClientId"];
        var clientSecret = _configuration["GoogleCalendar:ClientSecret"];

        if (string.IsNullOrWhiteSpace(clientId) ||
            string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new InvalidOperationException(
                "Chưa cấu hình GoogleCalendar:ClientId và GoogleCalendar:ClientSecret.");
        }

        using var client = _httpClientFactory.CreateClient();

        using var response = await client.PostAsync(
            TokenEndpoint,
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["refresh_token"] = refreshToken,
                    ["grant_type"] = "refresh_token"
                }));

        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            if (body.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase))
            {
                connection.IsConnected = false;
                await _db.SaveChangesAsync();
            }

            throw new InvalidOperationException(
                "Google không thể làm mới quyền truy cập. Hãy kết nối lại tài khoản Google.");
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        var accessToken = root.GetProperty("access_token").GetString();

        if (string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException(
                "Google không trả về access token mới.");

        var expiresIn = root.TryGetProperty("expires_in", out var expiresElement)
            ? expiresElement.GetInt32()
            : 3600;

        connection.AccessTokenProtected =
            _tokenProtector.Protect(accessToken);

        connection.AccessTokenExpiresUtc =
            DateTime.UtcNow.AddSeconds(expiresIn);

        if (root.TryGetProperty("refresh_token", out var refreshElement))
        {
            var newRefreshToken = refreshElement.GetString();

            if (!string.IsNullOrWhiteSpace(newRefreshToken))
            {
                connection.RefreshTokenProtected =
                    _tokenProtector.Protect(newRefreshToken);
            }
        }

        connection.IsConnected = true;
        connection.UpdatedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return accessToken;
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Không có thông tin lỗi chi tiết.";

        value = value.Trim();

        return value.Length <= maxLength
            ? value
            : value[..maxLength];
    }
}
