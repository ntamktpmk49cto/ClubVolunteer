
using ClubVolunteerManagement.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ClubVolunteerManagement.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Post> Posts { get; set; }

        public DbSet<PostLike> PostLikes => Set<PostLike>();

        public DbSet<PostComment> PostComments => Set<PostComment>();

        public DbSet<Club> Clubs => Set<Club>();

        public DbSet<ClubMember> ClubMembers => Set<ClubMember>();

        public DbSet<Event> Events => Set<Event>();

        public DbSet<EventRegistration> EventRegistrations => Set<EventRegistration>();

        public DbSet<CheckInSession> CheckInSessions => Set<CheckInSession>();

        public DbSet<Attendance> Attendances => Set<Attendance>();

        public DbSet<VolunteerHour> VolunteerHours => Set<VolunteerHour>();

        public DbSet<EventTimeline> EventTimelines { get; set; }

        public DbSet<Certificate> Certificates => Set<Certificate>();

        public DbSet<CertificateRequest> CertificateRequests => Set<CertificateRequest>();

        public DbSet<GoogleCalendarConnection> GoogleCalendarConnections => Set<GoogleCalendarConnection>();

        public DbSet<GoogleCalendarEventLink> GoogleCalendarEventLinks => Set<GoogleCalendarEventLink>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // =====================================================
            // INDEX
            // =====================================================

            // MSSV duy nhất khi được nhập.
            builder.Entity<ApplicationUser>()
                .HasIndex(x => x.StudentCode)
                .IsUnique();

            // Mỗi người chỉ tham gia một lần trong một CLB.
            builder.Entity<ClubMember>()
                .HasIndex(x => new { x.ClubId, x.UserId })
                .IsUnique();

            // Mỗi người chỉ có một bản ghi đăng ký/sự kiện.
            builder.Entity<EventRegistration>()
                .HasIndex(x => new { x.EventId, x.UserId })
                .IsUnique();

            // Hỗ trợ lấy thứ tự danh sách chờ.
            builder.Entity<EventRegistration>()
                .HasIndex(x => new
                {
                    x.EventId,
                    x.Status,
                    x.RegisteredAtUtc
                });

            // Mỗi người điểm danh tối đa một lần/sự kiện.
            builder.Entity<Attendance>()
                .HasIndex(x => new { x.EventId, x.UserId })
                .IsUnique();

            // Mỗi lượt điểm danh chỉ được cộng giờ một lần.
            builder.Entity<VolunteerHour>()
                .HasIndex(x => x.AttendanceId)
                .IsUnique();

            // Mỗi lượt điểm danh chỉ có một chứng nhận.
            builder.Entity<Certificate>()
                .HasIndex(x => x.AttendanceId)
                .IsUnique();

            builder.Entity<Certificate>()
                .HasIndex(x => x.VerificationCode)
                .IsUnique();

            // Một tài khoản chỉ được thích một bài viết một lần.
            builder.Entity<PostLike>()
                .HasIndex(x => new { x.PostId, x.UserId })
                .IsUnique();

            // Giờ tình nguyện.
            builder.Entity<Event>()
                .Property(x => x.VolunteerHours)
                .HasPrecision(5, 2);

            builder.Entity<VolunteerHour>()
                .Property(x => x.Hours)
                .HasPrecision(5, 2);

            // =====================================================
            // POST LIKES
            // =====================================================

            builder.Entity<PostLike>()
                .HasOne(x => x.Post)
                .WithMany(x => x.Likes)
                .HasForeignKey(x => x.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<PostLike>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // POST COMMENTS
            // =====================================================

            builder.Entity<PostComment>()
                .HasOne(x => x.Post)
                .WithMany(x => x.Comments)
                .HasForeignKey(x => x.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<PostComment>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<PostComment>()
                .Property(x => x.Content)
                .HasMaxLength(1000)
                .IsRequired();

            builder.Entity<PostComment>()
                .HasIndex(x => new { x.PostId, x.CreatedAtUtc });

            // =====================================================
            // CLB VÀ THÀNH VIÊN
            // =====================================================

            builder.Entity<ClubMember>()
                .HasOne(x => x.Club)
                .WithMany(x => x.Members)
                .HasForeignKey(x => x.ClubId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ClubMember>()
                .HasOne(x => x.User)
                .WithMany(x => x.ClubMemberships)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // CLB TỔ CHỨC SỰ KIỆN
            // =====================================================

            builder.Entity<Event>()
                .HasOne(x => x.Club)
                .WithMany(x => x.Events)
                .HasForeignKey(x => x.ClubId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // ĐĂNG KÝ SỰ KIỆN
            // =====================================================

            builder.Entity<EventRegistration>()
                .HasOne(x => x.Event)
                .WithMany(x => x.Registrations)
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<EventRegistration>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // PHIÊN ĐIỂM DANH
            // =====================================================

            builder.Entity<CheckInSession>()
                .HasOne(x => x.Event)
                .WithMany(x => x.CheckInSessions)
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // DỮ LIỆU ĐIỂM DANH
            // =====================================================

            builder.Entity<Attendance>()
                .HasOne(x => x.Event)
                .WithMany()
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Attendance>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Attendance>()
                .HasOne(x => x.CheckInSession)
                .WithMany()
                .HasForeignKey(x => x.CheckInSessionId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // GIỜ TÌNH NGUYỆN
            // =====================================================

            builder.Entity<VolunteerHour>()
                .HasOne(x => x.Attendance)
                .WithOne()
                .HasForeignKey<VolunteerHour>(x => x.AttendanceId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<VolunteerHour>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<VolunteerHour>()
                .HasOne(x => x.Event)
                .WithMany()
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);

            // =====================================================
            // GIẤY CHỨNG NHẬN
            // =====================================================

            builder.Entity<Certificate>()
                .HasOne(x => x.Attendance)
                .WithOne()
                .HasForeignKey<Certificate>(x => x.AttendanceId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Certificate>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Certificate>()
                .HasOne(x => x.Event)
                .WithMany()
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict);


            // =====================================================
            // YÊU CẦU CẤP GIẤY CHỨNG NHẬN (THEO TỔNG GIỜ TÍCH LŨY)
            // =====================================================

            builder.Entity<CertificateRequest>()
                .HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<CertificateRequest>()
                .HasOne(x => x.Club)
                .WithMany()
                .HasForeignKey(x => x.ClubId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<CertificateRequest>()
                .Property(x => x.TotalHours)
                .HasPrecision(7, 2);

            builder.Entity<CertificateRequest>()
                .HasIndex(x => new { x.UserId, x.Status });

            builder.Entity<CertificateRequest>()
                .HasIndex(x => new { x.ClubId, x.Status });

            builder.Entity<CertificateRequest>()
                .HasIndex(x => x.VerificationCode)
                .IsUnique()
                .HasFilter("[VerificationCode] IS NOT NULL");
            
            // =====================================================
            // GOOGLE CALENDAR - KẾT NỐI CÁ NHÂN
            // =====================================================

            builder.Entity<GoogleCalendarConnection>()
                .HasIndex(x => x.UserId)
                .IsUnique();

            builder.Entity<GoogleCalendarConnection>()
                .HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // Mỗi người dùng chỉ có một liên kết cho mỗi sự kiện.
            builder.Entity<GoogleCalendarEventLink>()
                .HasIndex(x => new { x.UserId, x.EventId })
                .IsUnique();

            builder.Entity<GoogleCalendarEventLink>()
                .HasIndex(x => x.EventId);

            builder.Entity<GoogleCalendarEventLink>()
                .HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<GoogleCalendarEventLink>()
                .HasOne<Event>()
                .WithMany()
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Cascade);

        }
    }
}
