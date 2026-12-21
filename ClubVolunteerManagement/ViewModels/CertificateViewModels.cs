using ClubVolunteerManagement.Models;

namespace ClubVolunteerManagement.ViewModels;

// Một hoạt động tình nguyện và trạng thái chứng nhận.
public class CertificateListItemViewModel
{
    public int AttendanceId { get; set; }

    public string EventTitle { get; set; } = string.Empty;

    public string ClubName { get; set; } = string.Empty;

    public DateTime EventStartAtUtc { get; set; }

    public DateTime EventEndAtUtc { get; set; }

    public decimal Hours { get; set; }

    public int? CertificateId { get; set; }

    public bool IsRevoked { get; set; }

    public bool CanIssue { get; set; }
}

// Dữ liệu hiển thị khi người dùng tra cứu chứng nhận.
public class CertificateVerifyViewModel
{
    public string VerificationCode { get; set; } = string.Empty;

    public bool Found { get; set; }

    public bool IsValid { get; set; }

    public string RecipientName { get; set; } = string.Empty;

    public string EventTitle { get; set; } = string.Empty;

    public string ClubName { get; set; } = string.Empty;

    public decimal Hours { get; set; }

    public DateTime IssuedAtUtc { get; set; }
}


// =====================================================
// GIẤY CHỨNG NHẬN THEO TỔNG GIỜ TÍCH LŨY
// =====================================================

// Một hoạt động tình nguyện đã được công nhận giờ.
public class VolunteerActivityLine
{
    public string EventTitle { get; set; } = string.Empty;

    public string ClubName { get; set; } = string.Empty;

    public DateTime EventStartAtUtc { get; set; }

    public decimal Hours { get; set; }
}

// CLB mà sinh viên có thể chọn để xác nhận
// (CLB đã tổ chức hoạt động tình nguyện sinh viên tham gia).
public class CertificateClubOption
{
    public int ClubId { get; set; }

    public string ClubName { get; set; } = string.Empty;

    // Số giờ tình nguyện sinh viên tích lũy được ở các hoạt động của CLB này.
    public decimal Hours { get; set; }
}

// Một yêu cầu cấp chứng nhận (hiển thị cho sinh viên).
public class CertificateRequestItemViewModel
{
    public int Id { get; set; }

    public string ClubName { get; set; } = string.Empty;

    public decimal TotalHours { get; set; }

    public int ActivityCount { get; set; }

    public CertificateRequestStatus Status { get; set; }

    public DateTime RequestedAtUtc { get; set; }

    public DateTime? ClubConfirmedAtUtc { get; set; }

    public DateTime? ApprovedAtUtc { get; set; }

    public string? RejectReason { get; set; }
}

// Trang "Giấy chứng nhận của tôi".
public class CertificateDashboardViewModel
{
    public decimal RequiredHours { get; set; }

    public decimal TotalHours { get; set; }

    public int ActivityCount { get; set; }

    public bool CanRequest { get; set; }

    // Lý do chưa gửi được yêu cầu (nếu có).
    public string? CannotRequestReason { get; set; }

    public List<CertificateClubOption> Clubs { get; set; } = new();

    public List<CertificateRequestItemViewModel> Requests { get; set; } = new();

    public List<VolunteerActivityLine> Activities { get; set; } = new();
}

// Một yêu cầu trong danh sách duyệt (CLB hoặc Admin).
public class CertificateReviewItemViewModel
{
    public int Id { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public string StudentCode { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string ClubName { get; set; } = string.Empty;

    // Tổng giờ lúc gửi yêu cầu.
    public decimal RequestedHours { get; set; }

    // Tổng giờ hiện tại (tính lại khi mở trang).
    public decimal CurrentHours { get; set; }

    // Số giờ sinh viên có ở các hoạt động do CLB xác nhận tổ chức.
    public decimal HoursInClub { get; set; }

    public int ActivityCount { get; set; }

    public CertificateRequestStatus Status { get; set; }

    public DateTime RequestedAtUtc { get; set; }

    public DateTime? ClubConfirmedAtUtc { get; set; }

    public DateTime? ApprovedAtUtc { get; set; }

    public string? RejectReason { get; set; }
}

// Trang duyệt yêu cầu: dùng chung cho Ban chủ nhiệm CLB và Admin.
public class CertificateReviewViewModel
{
    // true = trang Admin duyệt cấp; false = trang CLB xác nhận.
    public bool IsAdminStep { get; set; }

    public int? ClubId { get; set; }

    public string? ClubName { get; set; }

    public decimal RequiredHours { get; set; }

    // Yêu cầu đang chờ xử lý ở bước này.
    public List<CertificateReviewItemViewModel> Pending { get; set; } = new();

    // Lịch sử đã xử lý gần đây.
    public List<CertificateReviewItemViewModel> History { get; set; } = new();
}

