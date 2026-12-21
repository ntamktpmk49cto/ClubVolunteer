using ClubVolunteerManagement.Models;

namespace ClubVolunteerManagement.ViewModels;

// Một sự kiện được gợi ý kèm điểm và lý do.
public class RecommendedEventViewModel
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int ClubId { get; set; }
    public string ClubName { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public EventType Type { get; set; }
    public DateTime StartAtUtc { get; set; }
    public DateTime RegistrationDeadlineUtc { get; set; }
    public decimal VolunteerHours { get; set; }
    public int Capacity { get; set; }
    public int ConfirmedCount { get; set; }
    public bool IsFull => ConfirmedCount >= Capacity;

    public double Score { get; set; }
    public List<string> Reasons { get; set; } = new();
}

// Một CLB được gợi ý kèm điểm và lý do.
public class RecommendedClubViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? LogoUrl { get; set; }
    public int MemberCount { get; set; }
    public List<string> TagLabels { get; set; } = new();

    public double Score { get; set; }
    public List<string> Reasons { get; set; } = new();
}

// Trang "Gợi ý cho bạn" và khối gợi ý trên bảng tin.
public class RecommendationPageViewModel
{
    public bool HasInterests { get; set; }
    public List<string> InterestLabels { get; set; } = new();

    public decimal TotalHours { get; set; }
    public decimal RequiredHours { get; set; }
    public bool NeedsHours => TotalHours < RequiredHours;

    public List<RecommendedEventViewModel> Events { get; set; } = new();
    public List<RecommendedClubViewModel> Clubs { get; set; } = new();
}

// Trang chọn sở thích.
public class InterestFormViewModel
{
    public HashSet<string> Selected { get; set; } = new();
    public bool IsOnboarding { get; set; }
    public string? ReturnUrl { get; set; }
}
