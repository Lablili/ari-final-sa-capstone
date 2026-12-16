using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Controllers;

public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;

    private readonly ApplicationDbContext _db;

    public HomeController(ILogger<HomeController> logger, ApplicationDbContext db)
    {
        _logger = logger;
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "Overview";

        var feedbacks = await _db.FeedbackMessages.ToListAsync();
        var totalIncidents = feedbacks.Count;

        static bool IsHandledCase(string? status) =>
            !string.IsNullOrWhiteSpace(status) && (
                status.Equals("resolved", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("closed", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("done", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("archived", StringComparison.OrdinalIgnoreCase));

        var closedCases = feedbacks.Count(f => IsHandledCase(f.Status));

        // Calculate real Average Response Time (minutes from report receipt to first admin SMS reply or logged blotter response)
        var replies = await _db.FeedbackReplies.ToListAsync();
        var firstReplyByFeedback = replies
            .GroupBy(r => r.FeedbackId)
            .ToDictionary(g => g.Key, g => g.Min(r => r.SentAt));

        var responseTimeEntries = new List<(DateTime ReceivedAt, double Minutes)>();
        foreach (var f in feedbacks)
        {
            if (firstReplyByFeedback.TryGetValue(f.Id, out var firstReplyAt))
            {
                var receivedAt = f.DateReceived.Date + f.TimeReceived;
                var diffMin = (firstReplyAt - receivedAt).TotalMinutes;
                if (diffMin >= 0 && diffMin <= 10080) // ignore negative or >7-day outliers
                {
                    responseTimeEntries.Add((receivedAt, diffMin));
                }
            }
        }

        var blotterTimes = await _db.BlotterReports
            .Where(b => b.ResponseTimeMinutes > 0)
            .Select(b => new { b.IncidentDate, b.ResponseTimeMinutes })
            .ToListAsync();
        foreach (var bt in blotterTimes)
        {
            responseTimeEntries.Add((bt.IncidentDate, bt.ResponseTimeMinutes));
        }

        double avgResponseTime = responseTimeEntries.Any()
            ? Math.Round(responseTimeEntries.Average(x => x.Minutes), 1)
            : 0;
        
        var smsLogs = await _db.SMSLogs.ToListAsync();
        var totalSmsSent = smsLogs.Count;
        var deliveredSms = smsLogs.Count(s => s.Status == "DELIVERED");
        var deliveryRate = totalSmsSent > 0 ? (double)deliveredSms / totalSmsSent * 100 : 0;

        var allFisherfolk = await _db.FisherfolkRegistries.ToListAsync();
        var activeFisherfolkList = allFisherfolk.Where(f => f.RegistrationStatus != "Inactive").ToList();
        var totalFisherfolk = activeFisherfolkList.Count;
        var pendingFisherfolk = activeFisherfolkList.Count(f => string.Equals(f.RegistrationStatus, "Pending Verification", StringComparison.OrdinalIgnoreCase));
        var registeredVessels = activeFisherfolkList.Count(f => !string.IsNullOrWhiteSpace(f.VesselName) || !string.IsNullOrWhiteSpace(f.BoatNumber));
        var activePermits = activeFisherfolkList.Count(f => !string.IsNullOrWhiteSpace(f.PermitNumber));

        var allAnnouncements = await _db.Announcements.ToListAsync();
        var totalAnnouncements = allAnnouncements.Count;
        
        // --- TREND CALCULATION LOGIC ---
        var now = DateTime.Now;
        var currentMonthStart = new DateTime(now.Year, now.Month, 1);
        var lastMonthStart = currentMonthStart.AddMonths(-1);
        
        // Feedbacks
        var cmFeedbacks = feedbacks.Where(f => f.DateReceived >= currentMonthStart).ToList();
        var lmFeedbacks = feedbacks.Where(f => f.DateReceived >= lastMonthStart && f.DateReceived < currentMonthStart).ToList();
        
        double GetPctChange(double current, double previous) => previous == 0 ? (current > 0 ? 100 : 0) : ((current - previous) / previous) * 100;
        
        var cmIncidents = cmFeedbacks.Count;
        var lmIncidents = lmFeedbacks.Count;
        ViewBag.IncidentsTrend = Math.Round(GetPctChange(cmIncidents, lmIncidents), 1);
        
        var cmResponseList = responseTimeEntries.Where(x => x.ReceivedAt >= currentMonthStart).Select(x => x.Minutes).ToList();
        var lmResponseList = responseTimeEntries.Where(x => x.ReceivedAt >= lastMonthStart && x.ReceivedAt < currentMonthStart).Select(x => x.Minutes).ToList();
        var cmAvgResp = cmResponseList.Any() ? cmResponseList.Average() : 0;
        var lmAvgResp = lmResponseList.Any() ? lmResponseList.Average() : 0;
        ViewBag.ResponseTimeTrend = Math.Round(GetPctChange(cmAvgResp, lmAvgResp), 1);
        
        var cmEnforcement = cmIncidents > 0 ? ((double)cmFeedbacks.Count(f => IsHandledCase(f.Status)) / cmIncidents) * 100 : 0;
        var lmEnforcement = lmIncidents > 0 ? ((double)lmFeedbacks.Count(f => IsHandledCase(f.Status)) / lmIncidents) * 100 : 0;
        ViewBag.EnforcementTrend = Math.Round(GetPctChange(cmEnforcement, lmEnforcement), 1);
        
        // SMS
        var cmSms = smsLogs.Where(s => s.TimestampSent >= currentMonthStart).ToList();
        var lmSms = smsLogs.Where(s => s.TimestampSent >= lastMonthStart && s.TimestampSent < currentMonthStart).ToList();
        
        var cmDeliveryRate = cmSms.Count > 0 ? ((double)cmSms.Count(s => s.Status == "DELIVERED") / cmSms.Count) * 100 : 0;
        var lmDeliveryRate = lmSms.Count > 0 ? ((double)lmSms.Count(s => s.Status == "DELIVERED") / lmSms.Count) * 100 : 0;
        ViewBag.DeliveryTrend = Math.Round(GetPctChange(cmDeliveryRate, lmDeliveryRate), 1);
        // -------------------------------

        ViewBag.TotalIncidents = totalIncidents;
        ViewBag.AvgResponseTime = avgResponseTime;
        ViewBag.EnforcementRate = totalIncidents > 0 ? Math.Round((double)closedCases / totalIncidents * 100, 2) : 0;
        
        ViewBag.DeliveryRate = Math.Round(deliveryRate, 2);
        ViewBag.AdoptionRate = 0; // Placeholder
        ViewBag.TotalFisherfolk = totalFisherfolk;

        var last12Months = Enumerable.Range(0, 12).Select(i => DateTime.Now.AddMonths(-11 + i)).ToList();
        var incidentsOverTime = last12Months.Select(m => new {
            Month = m.ToString("MMM yyyy"),
            Count = feedbacks.Count(f => f.DateReceived.Year == m.Year && f.DateReceived.Month == m.Month)
        }).ToList();
        
        ViewBag.TimeLabels = System.Text.Json.JsonSerializer.Serialize(incidentsOverTime.Select(x => x.Month));
        ViewBag.TimeData = System.Text.Json.JsonSerializer.Serialize(incidentsOverTime.Select(x => x.Count));

        var barangays = new[] { "Patao", "Guiwanon", "Sulangan" };
        var byBarangay = feedbacks.GroupBy(f => 
            barangays.Any(b => f.FlaggedPlace.Contains(b, StringComparison.OrdinalIgnoreCase)) ? 
            barangays.First(b => f.FlaggedPlace.Contains(b, StringComparison.OrdinalIgnoreCase)) : "Other"
        ).Select(g => new { Barangay = g.Key, Count = g.Count() }).ToList();
        
        var bgyLabels = new[] { "Patao", "Guiwanon", "Sulangan", "Other" }.ToList();
        var bgyData = bgyLabels.Select(b => byBarangay.FirstOrDefault(x => x.Barangay == b)?.Count ?? 0).ToList();
        
        ViewBag.BarangayLabels = System.Text.Json.JsonSerializer.Serialize(bgyLabels);
        ViewBag.BarangayData = System.Text.Json.JsonSerializer.Serialize(bgyData);

        var incidentTypes = feedbacks.GroupBy(f => string.IsNullOrWhiteSpace(f.Category) ? "Uncategorized" : f.Category)
                                     .Select(g => new { Type = g.Key, Count = g.Count() })
                                     .ToList();
        ViewBag.IncidentTypesLabels = System.Text.Json.JsonSerializer.Serialize(incidentTypes.Select(x => x.Type));
        ViewBag.IncidentTypesData = System.Text.Json.JsonSerializer.Serialize(incidentTypes.Select(x => x.Count));

        var incidentStatus = feedbacks.GroupBy(f => string.IsNullOrWhiteSpace(f.Status) ? "new" : f.Status)
                                     .Select(g => new { Status = g.Key, Count = g.Count() })
                                     .ToList();
        ViewBag.IncidentStatusLabels = System.Text.Json.JsonSerializer.Serialize(incidentStatus.Select(x => x.Status));
        ViewBag.IncidentStatusData = System.Text.Json.JsonSerializer.Serialize(incidentStatus.Select(x => x.Count));

        // --- FISHERIES-MAO DASHBOARD ANALYTICS ---
        ViewBag.PendingFisherfolk = pendingFisherfolk;
        ViewBag.RegisteredVessels = registeredVessels;
        ViewBag.ActivePermits = activePermits;
        ViewBag.TotalAnnouncements = totalAnnouncements;
        ViewBag.AnnouncementsThisMonth = allAnnouncements.Count(a => a.CreatedAt >= currentMonthStart);

        ViewBag.RecentFisherfolk = activeFisherfolkList
            .OrderByDescending(f => f.Id)
            .Take(4)
            .ToList();

        // Chart 1: Fisherfolk by Barangay
        var ffBgyLabels = new[] { "Patao", "Guiwanon", "Sulangan" };
        var ffBgyData = ffBgyLabels
            .Select(b => activeFisherfolkList.Count(f => string.Equals(f.Barangay, b, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        ViewBag.FisherfolkBgyLabels = System.Text.Json.JsonSerializer.Serialize(ffBgyLabels);
        ViewBag.FisherfolkBgyData = System.Text.Json.JsonSerializer.Serialize(ffBgyData);

        // Chart 2: Outbound SMS Delivery Breakdown
        var outboundLogs = smsLogs.Where(s => !string.Equals(s.Status, "RECEIVED", StringComparison.OrdinalIgnoreCase)).ToList();
        var smsDeliveredCount = outboundLogs.Count(s => string.Equals(s.Status, "DELIVERED", StringComparison.OrdinalIgnoreCase));
        var smsFailedCount = outboundLogs.Count(s => string.Equals(s.Status, "FAILED", StringComparison.OrdinalIgnoreCase));
        var smsPendingCount = outboundLogs.Count(s => string.Equals(s.Status, "PENDING", StringComparison.OrdinalIgnoreCase) || string.Equals(s.Status, "SENDING", StringComparison.OrdinalIgnoreCase));
        ViewBag.SmsStatusLabels = System.Text.Json.JsonSerializer.Serialize(new[] { "Delivered", "Failed", "Pending / Sending" });
        ViewBag.SmsStatusData = System.Text.Json.JsonSerializer.Serialize(new[] { smsDeliveredCount, smsFailedCount, smsPendingCount });

        // Chart 3: Vessel Types / Gear Breakdown
        var vesselGroups = activeFisherfolkList
            .GroupBy(f => string.IsNullOrWhiteSpace(f.VesselType) ? "Unspecified" : f.VesselType.Trim())
            .OrderByDescending(g => g.Count())
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .ToList();
        ViewBag.VesselTypeLabels = System.Text.Json.JsonSerializer.Serialize(vesselGroups.Select(x => x.Type));
        ViewBag.VesselTypeData = System.Text.Json.JsonSerializer.Serialize(vesselGroups.Select(x => x.Count));

        return View();
    }

    public IActionResult Feedback()
    {
        var sessionRole = HttpContext.Session.GetString("UserRole") ?? User.Claims.FirstOrDefault(c => c.Type == System.Security.Claims.ClaimTypes.Role)?.Value;
        if (sessionRole == "FisheriesAdmin")
        {
            return RedirectToAction("Index");
        }

        ViewData["Title"] = "Community Reports";
        return View();
    }

    public async Task<IActionResult> Announcement()
    {
        ViewData["Title"] = "Announcements";

        // Live counts from the database
        var activeFisherfolk = _db.FisherfolkRegistries.Where(f => f.RegistrationStatus != "Inactive");
        var all       = await activeFisherfolk.CountAsync();
        var sulangan  = await activeFisherfolk.CountAsync(f => f.Barangay == "Sulangan");
        var patao     = await activeFisherfolk.CountAsync(f => f.Barangay == "Patao");
        var guiwanon  = await activeFisherfolk.CountAsync(f => f.Barangay == "Guiwanon");

        ViewBag.CountAll      = all.ToString("N0");
        ViewBag.CountSulangan = sulangan.ToString("N0");
        ViewBag.CountPatao    = patao.ToString("N0");
        ViewBag.CountGuiwanon = guiwanon.ToString("N0");

        return View();
    }

    [HttpGet]
    public async Task<IActionResult> ExportFeedbackCsv()
    {
        var records = await _db.FeedbackMessages
            .OrderBy(f => f.DateReceived)
            .ThenBy(f => f.TimeReceived)
            .ToListAsync();

        var sb = new StringBuilder();

        // UTF-8 BOM so Excel opens it correctly
        sb.AppendLine(
            "\uFEFF" +
            "Report #," +
            "Category / Type of Incident," +
            "Status," +
            "Contact Number," +
            "Priority Level," +
            "Flagged Place," +
            "Subject," +
            "Date Received," +
            "Time Received," +
            "Full Message / Narrative"
        );

        foreach (var f in records)
        {
            var dateStr = f.DateReceived.ToString("yyyy-MM-dd");
            var timeStr = f.TimeReceived.ToString(@"hh\:mm\:ss");

            sb.AppendLine(
                $"{f.Id}," +
                $"{CsvCell(f.Category)}," +
                $"{CsvCell(f.Status)}," +
                $"{CsvCell(f.ContactNumber)}," +
                $"{CsvCell(f.PriorityLevel)}," +
                $"{CsvCell(f.FlaggedPlace)}," +
                $"{CsvCell(f.Subject)}," +
                $"{CsvCell(dateStr)}," +
                $"{CsvCell(timeStr)}," +
                $"{CsvCell(f.Message)}"
            );
        }

        var fileName = $"BantayDagat_Feedback_{DateTime.Now:yyyy-MM-dd}.csv";
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    // Wraps a value in double-quotes, escaping any embedded double-quotes.
    private static string CsvCell(string? value)
    {
        var safe = (value ?? "").Replace("\"", "\"\"");
        return $"\"{safe}\"";
    }

    [HttpGet]
    public async Task<IActionResult> ExportFisherfolkCsv()
    {
        var records = await _db.FisherfolkRegistries
            .OrderBy(f => f.Lname)
            .ThenBy(f => f.Fname)
            .ToListAsync();

        var sb = new StringBuilder();

        // UTF-8 BOM so Excel opens it correctly
        sb.AppendLine(
            "\uFEFF" +
            "Fisherfolk ID," +
            "Complete Name," +
            "Address," +
            "Barangay," +
            "Birthdate," +
            "Age," +
            "Gender," +
            "Vessel Type," +
            "Vessel Name," +
            "Boat Number," +
            "Permit Number," +
            "Capture Method," +
            "Contact Number," +
            "Registration Status"
        );

        foreach (var f in records)
        {
            var fullName = $"{f.Fname} {(string.IsNullOrEmpty(f.Mname) ? "" : f.Mname + " ")}{f.Lname}";
            var dateStr = f.Birthdate.ToString("yyyy-MM-dd");

            sb.AppendLine(
                $"{f.Id}," +
                $"{CsvCell(fullName)}," +
                $"{CsvCell(f.Address)}," +
                $"{CsvCell(f.Barangay)}," +
                $"{CsvCell(dateStr)}," +
                $"{f.Age}," +
                $"{CsvCell(f.Gender)}," +
                $"{CsvCell(f.VesselType)}," +
                $"{CsvCell(f.VesselName)}," +
                $"{CsvCell(f.BoatNumber)}," +
                $"{CsvCell(f.PermitNumber)}," +
                $"{CsvCell(f.CaptureMethod)}," +
                $"{CsvCell(f.ContactNumber)}," +
                $"{CsvCell(f.RegistrationStatus)}"
            );
        }

        var fileName = $"BantayDagat_Fisherfolk_{DateTime.Now:yyyy-MM-dd}.csv";
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    public async Task<IActionResult> FisherfolkInfo()
    {


        ViewData["Title"] = "Fisherfolk Info";

        var all = _db.FisherfolkRegistries;

        if (await all.CountAsync() == 0)
        {
            _db.FisherfolkRegistries.AddRange(new List<FisherfolkRegistry>
            {
                new FisherfolkRegistry {
                    Fname = "Juan", Lname = "Dela Cruz Jr.", Address = "Purok 2, Sitio Proper",
                    Barangay = "Patao", Birthdate = new DateTime(1987, 6, 14), Age = 38,
                    Gender = "Male", VesselType = "Small Scale", VesselName = "M/B Pag-asa",
                    BoatNumber = "BTY-PAT-014", PermitNumber = "BD-BAN-2026-0014",
                    CaptureMethod = "Pamasol / Panagat", ContactNumber = "+63 917 555 1024",
                    RegistrationStatus = "Active", RegCode = "BTY-PAT-014", IsActive = true
                },
                new FisherfolkRegistry {
                    Fname = "Elpidio", Lname = "Reyes", Address = "Purok 1, Silang",
                    Barangay = "Patao", Birthdate = new DateTime(1980, 11, 8), Age = 45,
                    Gender = "Male", VesselType = "Medium Scale", VesselName = "M/B Sea Hawk",
                    BoatNumber = "BTY-PAT-035", PermitNumber = "BD-BAN-2026-0215",
                    CaptureMethod = "Motorized Net Fishing", ContactNumber = "+63 918 333 4455",
                    RegistrationStatus = "For Renewal", RegCode = "BTY-PAT-035", IsActive = true
                },
                new FisherfolkRegistry {
                    Fname = "Rosa", Lname = "Aquino", Address = "Purok 3, Ligaya",
                    Barangay = "Guiwanon", Birthdate = new DateTime(1995, 7, 19), Age = 30,
                    Gender = "Female", VesselType = "Small Scale", VesselName = "M/B Aurora",
                    BoatNumber = "BTY-GUI-042", PermitNumber = "BD-BAN-2026-1187",
                    CaptureMethod = "Bubo", ContactNumber = "+63 918 234 5678",
                    RegistrationStatus = "Pending Verification", RegCode = "BTY-GUI-042", IsActive = true
                }
            });
            await _db.SaveChangesAsync();
        }

        var activeFisherfolk = all.Where(f => f.RegistrationStatus != "Inactive");
        ViewBag.Total         = await activeFisherfolk.CountAsync();
        ViewBag.CountPatao    = await activeFisherfolk.CountAsync(f => f.Barangay == "Patao");
        ViewBag.CountGuiwanon = await activeFisherfolk.CountAsync(f => f.Barangay == "Guiwanon");
        ViewBag.CountSulangan = await activeFisherfolk.CountAsync(f => f.Barangay == "Sulangan");

        return View();
    }

    public async Task<IActionResult> SMSOperations()
    {
        ViewData["Title"] = "SMS Operations";
        
        var today = DateTime.Today;
        
        int smsSentToday = await _db.SMSLogs.CountAsync(s => s.TimestampSent >= today && s.Status == "DELIVERED");
        int smsFailedToday = await _db.SMSLogs.CountAsync(s => s.TimestampSent >= today && s.Status == "FAILED");
        int totalToday = smsSentToday + smsFailedToday;
        
        int smsReceivedToday = await _db.FeedbackMessages.CountAsync(f => f.DateReceived == today);

        var monthStart = new DateTime(today.Year, today.Month, 1);
        int smsUsedThisMonth = await _db.SMSLogs.CountAsync(s => s.TimestampSent >= monthStart && s.Status == "DELIVERED");
        
        double successRate = totalToday == 0 ? 0 : Math.Round((double)smsSentToday / totalToday * 100, 1);
        
        ViewBag.SmsSentToday = smsSentToday;
        ViewBag.SmsFailedToday = smsFailedToday;
        ViewBag.SmsReceivedToday = smsReceivedToday;
        ViewBag.SmsUsedThisMonth = smsUsedThisMonth;
        ViewBag.SuccessRate = successRate.ToString("0.0") + "%";
        
        // GSM Gateway Hardware & SIM Balance details
        ViewBag.HardwareStatus = ari_final_sa_capstone.Services.HardwareMonitor.IsConnected ? "Online" : "Offline";
        ViewBag.HardwareMessage = ari_final_sa_capstone.Services.HardwareMonitor.StatusMessage;
        ViewBag.SimBalanceText = ari_final_sa_capstone.Services.HardwareMonitor.SimBalanceText;
        ViewBag.LastBalanceCheckedAt = ari_final_sa_capstone.Services.HardwareMonitor.LastBalanceCheckedAt?.ToString("MMM dd, yyyy hh:mm tt") ?? "Never";
        
        var rawRecentLogs = await (from s in _db.SMSLogs
                                   where s.Status != "RECEIVED"
                                   join a in _db.Announcements on s.AnnouncementId equals a.Id into aGroup
                                   from a in aGroup.DefaultIfEmpty()
                                   orderby s.TimestampSent descending
                                   select new {
                                       Status = s.Status,
                                       PhoneNumber = s.PhoneNumber,
                                       Type = s.MessageType,
                                       AnnouncementMessage = a != null ? a.Message : null,
                                       Time = s.TimestampSent
                                   }).Take(20).ToListAsync();

        var recentReplyIds = rawRecentLogs
            .Where(x => x.Type != null && x.Type.StartsWith("Reply #"))
            .Select(x => int.TryParse(x.Type.Substring(7).Trim(), out var id) ? id : (int?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var recentReplies = await _db.FeedbackReplies
            .Where(r => recentReplyIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.ReplyMessage);

        var recentLogs = rawRecentLogs.Select(x => new {
            Status = x.Status,
            PhoneNumber = x.PhoneNumber,
            Type = x.Type,
            MessageContent = x.AnnouncementMessage
                ?? (x.Type != null && x.Type.StartsWith("Reply #") && int.TryParse(x.Type.Substring(7).Trim(), out var rId) && recentReplies.TryGetValue(rId, out var repMsg)
                    ? repMsg
                    : (x.Type == "Feedback" ? "User Feedback" : "-")),
            Time = x.Time
        }).ToList();
                                
        ViewBag.RecentLogs = recentLogs;

        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}

