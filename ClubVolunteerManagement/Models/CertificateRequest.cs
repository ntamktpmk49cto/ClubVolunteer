using System.ComponentModel.DataAnnotations;

namespace ClubVolunteerManagement.Models;

// Trạng thái của yêu cầu cấp giấy chứng nhận tình nguyện.
public enum CertificateRequestStatus
{
    Pending = 1,        // Sinh viên đã gửi, chờ Ban chủ nhiệm CLB xác nhận
    ClubConfirmed = 2,  // CLB đã xác nhận đủ tiêu chí, chờ Admin duyệt
    Approved = 3,       // Admin đã duyệt, sinh viên tải được PDF
    Rejected = 4        // Bị CLB hoặc Admin từ chối
}

// Yêu cầu cấp giấy chứng nhận dựa trên TỔNG giờ tình nguyện tích lũy.
// Khi được Admin duyệt, chính bản ghi này là giấy chứng nhận (có mã xác thực).
public class CertificateRequest
{
    public int Id { get; set; }

    public string UserId { get; set; } = null!;
    public ApplicationUser User { get; set; } = null!;

    // CLB mà sinh viên chọn để xác nhận (sinh viên phải là thành viên chính thức).
    public int ClubId { get; set; }
    public Club Club { get; set; } = null!;

    // Tổng giờ và số hoạt động tại thời điểm gửi / được duyệt.
    public decimal TotalHours { get; set; }
    public int ActivityCount { get; set; }

    public CertificateRequestStatus Status { get; set; }
        = CertificateRequestStatus.Pending;

    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;

    // Bước 2: Ban chủ nhiệm CLB xác nhận.
    [MaxLength(450)]
    public string? ClubConfirmedById { get; set; }
    public DateTime? ClubConfirmedAtUtc { get; set; }

    // Bước 3: Admin duyệt cấp.
    [MaxLength(450)]
    public string? ApprovedById { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }

    // Từ chối (ở bước CLB hoặc Admin).
    [MaxLength(450)]
    public string? RejectedById { get; set; }
    public DateTime? RejectedAtUtc { get; set; }

    [MaxLength(500)]
    public string? RejectReason { get; set; }

    // Chỉ có sau khi Admin duyệt.
    [MaxLength(64)]
    public string? VerificationCode { get; set; }
}