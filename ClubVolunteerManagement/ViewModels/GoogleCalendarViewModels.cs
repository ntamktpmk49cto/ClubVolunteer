namespace ClubVolunteerManagement.ViewModels;

// Trạng thái kết nối Google Calendar của sinh viên.
public class GoogleCalendarStatusViewModel
{
    public bool IsConfigured { get; set; }
    public bool IsConnected { get; set; }
    public string? GoogleEmail { get; set; }
    public DateTime? ConnectedAtUtc { get; set; }
    public int SyncedCount { get; set; }

    // Hiển thị để biết cần khai báo Redirect URI nào trong Google Cloud Console.
    public string RedirectUri { get; set; } = string.Empty;
}
