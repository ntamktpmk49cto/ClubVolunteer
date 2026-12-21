
namespace ClubVolunteerManagement.Models
{
    public class PostLike
    {
        public int Id { get; set; }

        public int PostId { get; set; }

        public Post Post { get; set; } = null!;

        public string UserId { get; set; } = null!;

        public ApplicationUser User { get; set; } = null!;

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
