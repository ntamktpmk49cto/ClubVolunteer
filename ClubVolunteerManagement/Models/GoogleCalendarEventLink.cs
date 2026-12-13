using System.ComponentModel.DataAnnotations;

namespace ClubVolunteerManagement.Models;

/// <summary>
/// Ánh xạ một sự kiện nội bộ với bản sao sự kiện trong lịch Google cá nhân.
/// Mỗi người dùng chỉ có một liên kết cho một sự kiện.
/// </summary>
public class GoogleCalendarEventLink
{
    public int Id { get; set; }

    [Required]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    public int EventId { get; set; }

    [MaxLength(512)]
    public string? GoogleEventId { get; set; }

    [Required]
    [MaxLength(250)]
    public string CalendarId { get; set; } = "primary";

    public DateTime? LastSyncedAtUtc { get; set; }

    [MaxLength(1500)]
    public string? LastSyncError { get; set; }
}
