using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Services;
using System.Linq;
using System.Threading.Tasks;

namespace ari_final_sa_capstone.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class SmsLogsApiController : ControllerBase
    {
        private readonly ApplicationDbContext _db;
        private readonly SmsBackgroundWorker _smsWorker;

        public SmsLogsApiController(ApplicationDbContext db, SmsBackgroundWorker smsWorker)
        {
            _db = db;
            _smsWorker = smsWorker;
        }

        public class BalanceCheckRequest
        {
            public string? Method { get; set; } // "ussd" or "sms"
            public string? Code { get; set; }   // "*143#", "*123#", "globe_sms", "smart_sms"
        }

        [HttpGet("balance")]
        public IActionResult GetSimBalance()
        {
            return Ok(new
            {
                balanceText = HardwareMonitor.SimBalanceText,
                lastCheckedAt = HardwareMonitor.LastBalanceCheckedAt?.ToString("MMM dd, yyyy hh:mm tt"),
                isConnected = HardwareMonitor.IsConnected,
                portName = HardwareMonitor.PortName,
                isChecking = HardwareMonitor.IsCheckingBalance
            });
        }

        [HttpPost("check-balance")]
        public async Task<IActionResult> CheckSimBalance([FromBody] BalanceCheckRequest? request)
        {
            string method = request?.Method ?? "ussd";
            string code = request?.Code ?? "*143#";

            var (success, message) = await _smsWorker.CheckSimBalanceAsync(method, code);

            return Ok(new
            {
                success,
                message,
                balanceText = HardwareMonitor.SimBalanceText,
                lastCheckedAt = HardwareMonitor.LastBalanceCheckedAt?.ToString("MMM dd, yyyy hh:mm tt"),
                isConnected = HardwareMonitor.IsConnected
            });
        }

        [HttpGet("sent")]
        public async Task<IActionResult> GetSentMessages()
        {
            var rawLogs = await _db.SMSLogs
                .OrderByDescending(s => s.TimestampSent)
                .Take(200) // Limit to latest 200 for performance
                .ToListAsync();

            var announcementIds = rawLogs
                .Where(s => s.AnnouncementId.HasValue)
                .Select(s => s.AnnouncementId!.Value)
                .Distinct()
                .ToList();

            var announcements = await _db.Announcements
                .Where(a => announcementIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Message);

            var replyIds = rawLogs
                .Where(s => s.MessageType != null && s.MessageType.StartsWith("Reply #"))
                .Select(s => int.TryParse(s.MessageType.Substring(7).Trim(), out var id) ? id : (int?)null)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .ToList();

            var replies = await _db.FeedbackReplies
                .Where(r => replyIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.ReplyMessage);

            var sentMessages = rawLogs.Select(s =>
            {
                string content = "No content available";
                if (s.MessageType == "Announcement" && s.AnnouncementId.HasValue && announcements.TryGetValue(s.AnnouncementId.Value, out var annMsg))
                {
                    content = annMsg;
                }
                else if (s.MessageType != null && s.MessageType.StartsWith("Reply #") && int.TryParse(s.MessageType.Substring(7).Trim(), out var rId) && replies.TryGetValue(rId, out var repMsg))
                {
                    content = repMsg;
                }

                return new
                {
                    s.Status,
                    s.PhoneNumber,
                    s.MessageType,
                    s.TimestampSent,
                    MessageContent = content
                };
            }).ToList();

            return Ok(sentMessages);
        }

        [HttpGet("received")]
        public async Task<IActionResult> GetReceivedMessages()
        {
            // FeedbackMessages holds the incoming messages from fisherfolk
            var receivedMessages = await _db.FeedbackMessages
                .OrderByDescending(f => f.DateReceived)
                .Take(200)
                .Select(f => new
                {
                    Status = f.Status,
                    PhoneNumber = f.ContactNumber,
                    MessageType = f.Category ?? "Feedback",
                    TimestampSent = f.DateReceived,
                    MessageContent = f.Message
                })
                .ToListAsync();

            return Ok(receivedMessages);
        }
    }
}
