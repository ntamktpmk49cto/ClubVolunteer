namespace ClubVolunteerManagement.Models;

// Một thẻ (tag) sở thích / tính cách / mối quan tâm.
public record InterestTag(string Key, string Label, string Icon);

// Một nhóm thẻ hiển thị trên trang chọn sở thích.
public record InterestGroup(string Title, string Description, IReadOnlyList<InterestTag> Tags);

// Danh mục thẻ dùng chung cho sinh viên (sở thích) và CLB (lĩnh vực hoạt động).
// Lưu trong CSDL dưới dạng chuỗi các Key, phân tách bằng dấu phẩy.
public static class InterestCatalog
{
    public static readonly IReadOnlyList<InterestGroup> Groups = new List<InterestGroup>
    {
        new("Sở thích", "Những hoạt động bạn thích làm khi rảnh", new List<InterestTag>
        {
            new("the-thao", "Thể thao", "bi-trophy"),
            new("am-nhac", "Âm nhạc", "bi-music-note-beamed"),
            new("nghe-thuat", "Nghệ thuật, thiết kế", "bi-palette"),
            new("cong-nghe", "Công nghệ, lập trình", "bi-cpu"),
            new("ngoai-ngu", "Ngoại ngữ", "bi-translate"),
            new("doc-viet", "Đọc sách, viết lách", "bi-book"),
            new("truyen-thong", "Nhiếp ảnh, truyền thông", "bi-camera"),
            new("du-lich", "Du lịch, khám phá", "bi-compass"),
        }),
        new("Tính cách", "Bạn thấy mình giống những mô tả nào?", new List<InterestTag>
        {
            new("huong-ngoai", "Năng động, hướng ngoại", "bi-emoji-laughing"),
            new("huong-noi", "Điềm tĩnh, thích không gian nhỏ", "bi-cup-hot"),
            new("lam-viec-nhom", "Thích làm việc nhóm", "bi-people"),
            new("lanh-dao", "Thích tổ chức, dẫn dắt", "bi-flag"),
            new("sang-tao", "Sáng tạo, nhiều ý tưởng", "bi-lightbulb"),
        }),
        new("Quan tâm", "Những lĩnh vực bạn muốn đóng góp hoặc phát triển", new List<InterestTag>
        {
            new("tinh-nguyen", "Tình nguyện cộng đồng", "bi-heart"),
            new("moi-truong", "Môi trường", "bi-tree"),
            new("giao-duc", "Giáo dục, dạy học", "bi-mortarboard"),
            new("suc-khoe", "Sức khỏe, hiến máu", "bi-heart-pulse"),
            new("khoi-nghiep", "Khởi nghiệp, kinh doanh", "bi-graph-up-arrow"),
            new("ky-nang", "Kỹ năng mềm", "bi-chat-dots"),
            new("hoc-thuat", "Học thuật, nghiên cứu", "bi-journal-text"),
        }),
    };

    private static readonly Dictionary<string, InterestTag> _byKey =
        Groups.SelectMany(g => g.Tags).ToDictionary(t => t.Key);

    public static IEnumerable<InterestTag> All => _byKey.Values;

    public static string LabelOf(string key) =>
        _byKey.TryGetValue(key, out var t) ? t.Label : key;

    // "a,b,c" -> tập các Key hợp lệ
    public static HashSet<string> Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new HashSet<string>();

        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(_byKey.ContainsKey)
            .ToHashSet();
    }

    // Danh sách Key -> chuỗi lưu CSDL (chỉ giữ Key hợp lệ, theo thứ tự danh mục)
    public static string? Join(IEnumerable<string>? keys)
    {
        var set = (keys ?? Enumerable.Empty<string>()).ToHashSet();
        var valid = All.Select(t => t.Key).Where(set.Contains).ToList();
        return valid.Count == 0 ? null : string.Join(',', valid);
    }

    // Thẻ suy ra từ loại sự kiện (sự kiện kế thừa thêm thẻ này ngoài thẻ của CLB).
    public static string? TagOfEventType(EventType type) => type switch
    {
        EventType.Volunteer => "tinh-nguyen",
        EventType.Workshop => "ky-nang",
        _ => null
    };
}
