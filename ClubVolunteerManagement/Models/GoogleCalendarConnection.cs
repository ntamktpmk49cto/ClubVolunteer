using System.ComponentModel.DataAnnotations;

namespace ClubVolunteerManagement.Models;

/// <summary>
/// Lưu thông tin OAuth của một người dùng với Google Calendar.
/// Token được mã hóa bằng ASP.NET Core Data Protection trước khi lưu DB.
/// </summary>
public class GoogleCalendarConnection
{
    public int Id { get; set; }

    [Required]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    [MaxLength(320)]
    public string? GoogleEmail { get; set; }

    [Required]
    public string RefreshTokenProtected { get; set; } = string.Empty;

    public string? AccessTokenProtected { get; set; }

    public DateTime? AccessTokenExpiresUtc { get; set; }

    public bool IsConnected { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
