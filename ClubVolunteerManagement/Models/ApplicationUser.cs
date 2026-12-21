using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace ClubVolunteerManagement.Models;

public class ApplicationUser : IdentityUser
{
    [StringLength(100)]
    [Display(Name = "Họ và tên")]
    public string? FullName { get; set; }

    [StringLength(20)]
    [Display(Name = "Mã số sinh viên")]
    public string? StudentCode { get; set; }

    [StringLength(150)]
    [Display(Name = "Trường / Khoa trực thuộc")]
    public string? SchoolOrFaculty { get; set; }

    [StringLength(100)]
    [Display(Name = "Ngành học")]
    public string? Major { get; set; }

    [StringLength(20)]
    [Display(Name = "Khóa")]
    public string? Cohort { get; set; }

    [StringLength(30)]
    [Display(Name = "Lớp")]
    public string? ClassName { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Sở thích / tính cách / mối quan tâm (các Key trong InterestCatalog, cách nhau dấu phẩy).
    // null = sinh viên chưa chọn -> hệ thống nhắc chọn để gợi ý CLB, sự kiện.
    [StringLength(500)]
    public string? InterestTags { get; set; }

    // Kết nối Google Calendar (null = chưa kết nối).
    // Refresh token do Google cấp, dùng để thêm / sửa / xóa sự kiện trên lịch của sinh viên.
    [StringLength(512)]
    public string? GoogleRefreshToken { get; set; }

    [StringLength(256)]
    public string? GoogleCalendarEmail { get; set; }

    public DateTime? GoogleCalendarConnectedAtUtc { get; set; }

    public ICollection<ClubMember> ClubMemberships { get; set; } = new List<ClubMember>();
}