using System.Globalization;
using System.Text;
using ClubVolunteerManagement.Models;

namespace ClubVolunteerManagement.Services;

// CÁCH 1 – Thêm sự kiện vào Google Calendar bằng tay, KHÔNG cần Google Cloud.
//   • GoogleCalendarUrl: mở trang tạo sự kiện của Google Calendar với thông tin điền sẵn.
//   • BuildIcs: tạo file .ics (chuẩn iCalendar) có 2 lời nhắc: trước 1 ngày và trước 1 giờ.
//     File .ics mở được bằng Google Calendar, Outlook, lịch iPhone/Android.
public static class CalendarLinkHelper
{
    private const string TimeZoneId = "Asia/Ho_Chi_Minh";

    // Định dạng thời gian UTC dùng chung cho Google Calendar và iCalendar: 20261220T013000Z
    private static string UtcStamp(DateTime value) =>
        DateTime.SpecifyKind(value, DateTimeKind.Utc)
            .ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string BuildDescription(Event e, string? detailsUrl)
    {
        var sb = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(e.Club?.Name))
            sb.AppendLine($"Đơn vị tổ chức: {e.Club.Name}");

        if (e.Type == EventType.Volunteer && e.VolunteerHours > 0)
            sb.AppendLine($"Giờ tình nguyện: {e.VolunteerHours:0.##} giờ");

        if (!string.IsNullOrWhiteSpace(e.Description))
        {
            sb.AppendLine();
            sb.AppendLine(e.Description.Trim());
        }

        if (!string.IsNullOrWhiteSpace(detailsUrl))
        {
            sb.AppendLine();
            sb.AppendLine($"Chi tiết: {detailsUrl}");
        }

        return sb.ToString().Trim();
    }

    // Link mở Google Calendar với sự kiện điền sẵn (người dùng bấm "Lưu").
    // Lưu ý: link này không đặt được lời nhắc riêng, Google dùng thông báo mặc định của lịch người dùng.
    public static string GoogleCalendarUrl(Event e, string? detailsUrl = null)
    {
        return "https://calendar.google.com/calendar/render?action=TEMPLATE"
            + "&text=" + Uri.EscapeDataString(e.Title)
            + "&dates=" + UtcStamp(e.StartAtUtc) + "/" + UtcStamp(e.EndAtUtc)
            + "&details=" + Uri.EscapeDataString(BuildDescription(e, detailsUrl))
            + "&location=" + Uri.EscapeDataString(e.Location)
            + "&ctz=" + Uri.EscapeDataString(TimeZoneId);
    }

    // Nội dung file .ics có lời nhắc trước 1 ngày và trước 1 giờ.
    public static byte[] BuildIcs(Event e, string? detailsUrl = null)
    {
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//ClubVolunteerManagement//VI",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            "BEGIN:VEVENT",
            $"UID:event-{e.Id}@clubvolunteermanagement",
            $"DTSTAMP:{UtcStamp(DateTime.UtcNow)}",
            $"DTSTART:{UtcStamp(e.StartAtUtc)}",
            $"DTEND:{UtcStamp(e.EndAtUtc)}",
            $"SUMMARY:{Escape(e.Title)}",
            $"LOCATION:{Escape(e.Location)}",
            $"DESCRIPTION:{Escape(BuildDescription(e, detailsUrl))}"
        };

        if (!string.IsNullOrWhiteSpace(detailsUrl))
            lines.Add($"URL:{detailsUrl}");

        // Lời nhắc trước 1 ngày
        lines.AddRange(new[]
        {
            "BEGIN:VALARM",
            "TRIGGER:-P1D",
            "ACTION:DISPLAY",
            $"DESCRIPTION:{Escape("Ngày mai: " + e.Title)}",
            "END:VALARM"
        });

        // Lời nhắc trước 1 giờ
        lines.AddRange(new[]
        {
            "BEGIN:VALARM",
            "TRIGGER:-PT1H",
            "ACTION:DISPLAY",
            $"DESCRIPTION:{Escape("Còn 1 giờ: " + e.Title)}",
            "END:VALARM"
        });

        lines.Add("END:VEVENT");
        lines.Add("END:VCALENDAR");

        var sb = new StringBuilder();
        foreach (var line in lines)
            sb.Append(Fold(line)).Append("\r\n");

        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    // Thoát ký tự đặc biệt theo chuẩn iCalendar.
    private static string Escape(string? text) =>
        (text ?? string.Empty)
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n")
            .Replace("\r", "\\n");

    // Chuẩn iCalendar: mỗi dòng tối đa 75 byte, dòng tiếp theo bắt đầu bằng 1 dấu cách.
    private static string Fold(string line)
    {
        var sb = new StringBuilder();
        int bytes = 0;

        foreach (char ch in line)
        {
            int size = Encoding.UTF8.GetByteCount(new[] { ch });

            if (bytes + size > 73)
            {
                sb.Append("\r\n ");
                bytes = 1;
            }

            sb.Append(ch);
            bytes += size;
        }

        return sb.ToString();
    }
}
