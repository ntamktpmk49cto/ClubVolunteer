
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ClubVolunteerManagement.Models
{
    public class Post
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;

        [ForeignKey(nameof(UserId))]
        public virtual ApplicationUser? User { get; set; }

        public int? EventId { get; set; }

        [ForeignKey(nameof(EventId))]
        public virtual Event? Event { get; set; }

        [Required(ErrorMessage = "Nội dung bài đăng không được để trống.")]
        [StringLength(2000)]
        public string Content { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        // Danh sách lượt thích bài viết.
        public virtual ICollection<PostLike> Likes { get; set; }
            = new List<PostLike>();

        // Danh sách bình luận bài viết.
        public virtual ICollection<PostComment> Comments { get; set; }
            = new List<PostComment>();
    }
}
