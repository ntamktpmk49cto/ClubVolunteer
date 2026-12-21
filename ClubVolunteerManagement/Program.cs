using QuestPDF.Infrastructure;
using ClubVolunteerManagement.Data;
using ClubVolunteerManagement.Models;
using ClubVolunteerManagement.Data.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ClubVolunteerManagement.Services;

var builder = WebApplication.CreateBuilder(args);

//System.Diagnostics.Debug.WriteLine("ENV = " + builder.Environment.EnvironmentName);
//foreach (var p in ((IConfigurationRoot)builder.Configuration).Providers)
//{
//    if (p.TryGet("ConnectionStrings:DefaultConnection", out var v))
//        System.Diagnostics.Debug.WriteLine($"{p} => {v}");
//}

QuestPDF.Settings.License = LicenseType.Community;

// 1. Cấu hình ASP.NET Core MVC.
builder.Services.AddControllersWithViews();
builder.Services.AddScoped<EventRegistrationService>();

// Dịch vụ tạo giấy chứng nhận PDF.
builder.Services.AddScoped<CertificatePdfService>();

// Dịch vụ gợi ý CLB và sự kiện theo sở thích, lịch sử tham gia và giờ tình nguyện.
builder.Services.AddScoped<RecommendationService>();

// Đồng bộ sự kiện đã đăng ký lên Google Calendar của sinh viên.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<GoogleCalendarService>();

builder.Services.AddRazorPages();

// Đăng ký HttpClient và dịch vụ tự động hóa ngrok khi chạy môi trường Development
builder.Services.AddHttpClient();
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<NgrokHostedService>();
}

// 2. Đọc chuỗi kết nối SQL Server.
var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string not found.");

// 3. Đăng ký Entity Framework Core.
builder.Services.AddDbContext<ApplicationDbContext>(
    options => options.UseSqlServer(connectionString));

// 4. Cấu hình ASP.NET Core Identity.
builder.Services
    .AddDefaultIdentity<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>();

var app = builder.Build();

// 5. Xử lý lỗi.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// 6. Middleware.
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// 7. Đăng ký các đường dẫn MVC.
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// 8. Identity sử dụng Razor Pages.
app.MapRazorPages();

// 9. Gán quyền Admin trong môi trường Development.
if (app.Environment.IsDevelopment())
{
    var adminEmail =
        app.Configuration["SeedAdminEmail"];

    if (!string.IsNullOrWhiteSpace(adminEmail))
    {
        using var scope = app.Services.CreateScope();

        await IdentitySeeder.SeedAdminAsync(
            scope.ServiceProvider,
            adminEmail);
    }
}

// 10. Chạy ứng dụng.
app.Run();