using System.ComponentModel.DataAnnotations;

namespace ClubVolunteerManagement.Models
{
    public class EventTimeline
    {
        public int Id { get; set; }

        public int EventId { get; set; }
        public Event? Event { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập tiêu đề hoạt động")]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        // Dùng string để nhập linh hoạt: "12/07/2025 • 14:00 - 17:30" hoặc "16/07 - 20/07/2025"
        [Required(ErrorMessage = "Vui lòng nhập mốc thời gian")]
        [MaxLength(100)]
        public string TimeLabel { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Description { get; set; }

        // Lưu màu hiển thị: "blue" (xanh dương), "green" (xanh lá), "amber" (nâu vàng)
        [MaxLength(20)]
        public string ColorTheme { get; set; } = "blue";

        public int SortOrder { get; set; } = 0;
    }
}