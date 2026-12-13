using ClubVolunteerManagement.Models;

namespace ClubVolunteerManagement.Services;

public interface IGoogleCalendarSyncService
{
    Task<GoogleCalendarConnection?> GetConnectionAsync(string userId);

    Task SaveConnectionAsync(
        string userId,
        string accessToken,
        string? refreshToken,
        DateTime accessTokenExpiresUtc,
        string? googleEmail);

    Task DisconnectAsync(string userId);

    Task<(bool Success, string Message, bool AlreadyLinked)>
        AddEventForUserAsync(string userId, int eventId);

    Task<int> SyncEventAsync(int eventId);

    Task<int> SyncAllForUserAsync(string userId);

    Task<(bool Success, string Message)>
        RemoveEventForUserAsync(string userId, int eventId);
}
