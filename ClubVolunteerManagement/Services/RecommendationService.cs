using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Services;

// Gợi ý CLB và sự kiện cho sinh viên bằng cách chấm điểm theo luật (rule-based).
//
// Sự kiện (chỉ xét sự kiện đã công bố, còn hạn đăng ký, sinh viên chưa đăng ký):
//   + 10 / mỗi thẻ trùng giữa sở thích sinh viên và thẻ của CLB tổ chức (+ thẻ theo loại sự kiện)
//   +  8 nếu sinh viên là thành viên chính thức của CLB tổ chức
//   +  6 nếu sinh viên CHƯA tham gia hoạt động nào của CLB này; + 3 nếu mới tham gia 1–2 lần
//   +  3 nếu là loại hoạt động sinh viên tham gia ít nhất
//   + 15 + 2 × số giờ nếu sinh viên CHƯA ĐỦ giờ tình nguyện và đây là hoạt động có giờ tình nguyện
//   +  2 nếu sắp hết hạn đăng ký (≤ 3 ngày);  – 5 nếu đã đủ chỗ (sẽ vào danh sách chờ)
//
// CLB (chỉ xét CLB sinh viên chưa tham gia / chưa gửi yêu cầu):
//   + 10 / mỗi thẻ trùng sở thích
//   +  5 nếu sinh viên đã từng tham gia hoạt động của CLB nhưng chưa là thành viên
//   +  4 nếu sinh viên chưa đủ giờ và CLB có hoạt động tình nguyện sắp diễn ra
//   + tối đa 4 điểm theo số thành viên (độ phổ biến, dùng để xếp hạng khi chưa có sở thích)
public class RecommendationService
{
    public const decimal RequiredHours = 5m;

    private readonly ApplicationDbContext _db;

    public RecommendationService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<RecommendationPageViewModel> BuildAsync(
        string userId, int eventLimit = 12, int clubLimit = 9)
    {
        var now = DateTime.UtcNow;

        // ---------- Dữ liệu của sinh viên ----------
        var interestRaw = await _db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.InterestTags)
            .FirstOrDefaultAsync();

        var userTags = InterestCatalog.Parse(interestRaw);

        var memberships = await _db.ClubMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.ClubId, m.Status })
            .ToListAsync();

        var approvedClubIds = memberships
            .Where(m => m.Status == ClubMemberStatus.Approved)
            .Select(m => m.ClubId).ToHashSet();

        // CLB đã là thành viên hoặc đang chờ duyệt thì không gợi ý lại.
        var joinedOrPendingClubIds = memberships
            .Where(m => m.Status != ClubMemberStatus.Rejected)
            .Select(m => m.ClubId).ToHashSet();

        var registeredEventIds = (await _db.EventRegistrations
            .AsNoTracking()
            .Where(r => r.UserId == userId && r.Status != RegistrationStatus.Cancelled)
            .Select(r => r.EventId)
            .ToListAsync()).ToHashSet();

        // Lịch sử tham gia thực tế (đã điểm danh hợp lệ).
        var history = await _db.Attendances
            .AsNoTracking()
            .Where(a => a.UserId == userId && a.IsValid)
            .Select(a => new { a.Event.ClubId, a.Event.Type })
            .ToListAsync();

        var timesByClub = history.GroupBy(h => h.ClubId).ToDictionary(g => g.Key, g => g.Count());
        var timesByType = Enum.GetValues<EventType>()
            .ToDictionary(t => t, t => history.Count(h => h.Type == t));
        int minTypeCount = timesByType.Values.Min();

        decimal totalHours = await _db.VolunteerHours
            .AsNoTracking()
            .Where(h =>
                h.UserId == userId &&
                h.Hours > 0 &&
                h.Attendance.IsValid &&
                h.Event.Type == EventType.Volunteer &&
                h.Event.Status != EventStatus.Cancelled)
            .SumAsync(h => (decimal?)h.Hours) ?? 0m;

        bool needsHours = totalHours < RequiredHours;
        decimal missing = Math.Max(0, RequiredHours - totalHours);

        // ---------- Sự kiện ----------
        var candidates = await _db.Events
            .AsNoTracking()
            .Include(e => e.Club)
            .Where(e =>
                e.Status == EventStatus.Published &&
                e.RegistrationDeadlineUtc > now &&
                e.StartAtUtc > now)
            .ToListAsync();

        candidates = candidates.Where(e => !registeredEventIds.Contains(e.Id)).ToList();

        var candidateIds = candidates.Select(e => e.Id).ToList();
        var confirmedByEvent = await _db.EventRegistrations
            .AsNoTracking()
            .Where(r => candidateIds.Contains(r.EventId) && r.Status == RegistrationStatus.Confirmed)
            .GroupBy(r => r.EventId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var events = new List<RecommendedEventViewModel>();

        foreach (var e in candidates)
        {
            var item = new RecommendedEventViewModel
            {
                Id = e.Id,
                Title = e.Title,
                ClubId = e.ClubId,
                ClubName = e.Club.Name,
                Location = e.Location,
                Type = e.Type,
                StartAtUtc = e.StartAtUtc,
                RegistrationDeadlineUtc = e.RegistrationDeadlineUtc,
                VolunteerHours = e.VolunteerHours,
                Capacity = e.Capacity,
                ConfirmedCount = confirmedByEvent.TryGetValue(e.Id, out var c) ? c : 0
            };

            // 1. Khớp sở thích
            var tags = InterestCatalog.Parse(e.Club.Tags);
            var typeTag = InterestCatalog.TagOfEventType(e.Type);
            if (typeTag != null) tags.Add(typeTag);

            var matched = tags.Where(userTags.Contains).ToList();
            if (matched.Count > 0)
            {
                item.Score += 10 * matched.Count;
                item.Reasons.Add("Hợp với sở thích: " +
                    string.Join(", ", matched.Take(3).Select(InterestCatalog.LabelOf)));
            }

            // 2. Thuộc CLB đang tham gia
            if (approvedClubIds.Contains(e.ClubId))
            {
                item.Score += 8;
                item.Reasons.Add("Hoạt động của CLB bạn đang tham gia");
            }

            // 3. CLB chưa tham gia / tham gia ít
            int times = timesByClub.TryGetValue(e.ClubId, out var t) ? t : 0;
            if (times == 0)
            {
                item.Score += 6;
                item.Reasons.Add("Bạn chưa tham gia hoạt động nào của CLB này");
            }
            else if (times <= 2)
            {
                item.Score += 3;
                item.Reasons.Add($"Bạn mới tham gia {times} hoạt động của CLB này");
            }

            // 4. Loại hoạt động ít tham gia (chỉ khi đã có lịch sử)
            if (history.Count > 0 && timesByType[e.Type] == minTypeCount)
            {
                item.Score += 3;
                item.Reasons.Add("Loại hoạt động bạn ít tham gia");
            }

            // 5. Ưu tiên giờ tình nguyện khi chưa đủ
            bool hasHours = e.Type == EventType.Volunteer && e.VolunteerHours > 0;
            if (hasHours && needsHours)
            {
                item.Score += 15 + 2 * (double)e.VolunteerHours;
                item.Reasons.Add($"+{e.VolunteerHours:0.##} giờ tình nguyện, bạn còn thiếu {missing:0.##} giờ để nhận chứng nhận");
            }
            else if (hasHours)
            {
                item.Score += 2;
                item.Reasons.Add($"+{e.VolunteerHours:0.##} giờ tình nguyện");
            }

            // 6. Thời hạn và chỗ trống
            if (e.RegistrationDeadlineUtc - now <= TimeSpan.FromDays(3))
            {
                item.Score += 2;
                item.Reasons.Add("Sắp hết hạn đăng ký");
            }

            if (item.IsFull)
            {
                item.Score -= 5;
                item.Reasons.Add("Đã đủ chỗ, đăng ký sẽ vào danh sách chờ");
            }

            events.Add(item);
        }

        // ---------- CLB ----------
        var clubs = await _db.Clubs
            .AsNoTracking()
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Description,
                c.LogoUrl,
                c.Tags,
                MemberCount = c.Members.Count(m => m.Status == ClubMemberStatus.Approved),
                HasUpcomingVolunteer = c.Events.Any(e =>
                    e.Status == EventStatus.Published &&
                    e.Type == EventType.Volunteer &&
                    e.VolunteerHours > 0 &&
                    e.RegistrationDeadlineUtc > now)
            })
            .ToListAsync();

        var clubItems = new List<RecommendedClubViewModel>();

        foreach (var c in clubs.Where(c => !joinedOrPendingClubIds.Contains(c.Id)))
        {
            var tags = InterestCatalog.Parse(c.Tags);
            var item = new RecommendedClubViewModel
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                LogoUrl = c.LogoUrl,
                MemberCount = c.MemberCount,
                TagLabels = tags.Select(InterestCatalog.LabelOf).ToList()
            };

            var matched = tags.Where(userTags.Contains).ToList();
            if (matched.Count > 0)
            {
                item.Score += 10 * matched.Count;
                item.Reasons.Add("Hợp với sở thích: " +
                    string.Join(", ", matched.Take(3).Select(InterestCatalog.LabelOf)));
            }

            if (timesByClub.TryGetValue(c.Id, out var times) && times > 0)
            {
                item.Score += 5;
                item.Reasons.Add($"Bạn đã tham gia {times} hoạt động của CLB này");
            }

            if (needsHours && c.HasUpcomingVolunteer)
            {
                item.Score += 4;
                item.Reasons.Add("Có hoạt động tình nguyện sắp diễn ra");
            }

            item.Score += Math.Min(c.MemberCount, 20) * 0.2;

            clubItems.Add(item);
        }

        return new RecommendationPageViewModel
        {
            HasInterests = userTags.Count > 0,
            InterestLabels = userTags.Select(InterestCatalog.LabelOf).ToList(),
            TotalHours = totalHours,
            RequiredHours = RequiredHours,
            Events = events
                .OrderByDescending(e => e.Score)
                .ThenBy(e => e.StartAtUtc)
                .Take(eventLimit)
                .ToList(),
            Clubs = clubItems
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.Name)
                .Take(clubLimit)
                .ToList()
        };
    }
}
