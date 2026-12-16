using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Services;
using System;
using System.Collections.Generic;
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

        public class RetryFailedRequest
        {
            public List<int> SmsIds { get; set; } = new();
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
            string code = request?.Code ?? "*123#";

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
                .Where(s => s.Status != "RECEIVED")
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
                    s.SmsId,
                    s.Status,
                    s.PhoneNumber,
                    s.MessageType,
                    s.TimestampSent,
                    s.RetryCount,
                    MessageContent = content
                };
            }).ToList();

            return Ok(sentMessages);
        }

        [HttpGet("stats")]
        public async Task<IActionResult> GetStats()
        {
            var today = DateTime.Today;
            int smsSentToday = await _db.SMSLogs.CountAsync(s => s.TimestampSent >= today && s.Status == "DELIVERED");
            int smsFailedToday = await _db.SMSLogs.CountAsync(s => s.TimestampSent >= today && s.Status == "FAILED");
            int totalToday = smsSentToday + smsFailedToday;
            double successRate = totalToday == 0 ? 0 : Math.Round((double)smsSentToday / totalToday * 100, 1);

            var monthStart = new DateTime(today.Year, today.Month, 1);
            int smsUsedThisMonth = await _db.SMSLogs.CountAsync(s => s.TimestampSent >= monthStart && s.Status == "DELIVERED");

            return Ok(new
            {
                smsSentToday,
                smsFailedToday,
                successRate = successRate.ToString("0.0") + "%",
                smsUsedThisMonth
            });
        }

        [HttpPost("retry")]
        public async Task<IActionResult> RetryFailedMessages([FromBody] RetryFailedRequest? request)
        {
            var ids = request?.SmsIds?
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (ids == null || ids.Count == 0)
            {
                return BadRequest(new { success = false, message = "Please select at least one failed message to retry." });
            }

            var logsToRetry = await _db.SMSLogs
                .Where(s => ids.Contains(s.SmsId) && s.Status == "FAILED")
                .ToListAsync();

            if (logsToRetry.Count == 0)
            {
                return BadRequest(new { success = false, message = "None of the selected messages are currently in FAILED status." });
            }

            var now = DateTime.Now;
            foreach (var log in logsToRetry)
            {
                log.Status = "PENDING";
                log.TimestampSent = now;

                if (!string.IsNullOrWhiteSpace(log.MessageType)
                    && log.MessageType.StartsWith("Reply #", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(log.MessageType.Substring(7).Trim(), out int replyId))
                {
                    var reply = await _db.FeedbackReplies.FindAsync(replyId);
                    if (reply != null)
                    {
                        reply.Status = "PENDING";
                    }
                }
            }

            await _db.SaveChangesAsync();
            await AuditLogger.LogAsync(_db, HttpContext, $"Queued {logsToRetry.Count} selected failed SMS message(s) for retry");

            return Ok(new
            {
                success = true,
                queuedCount = logsToRetry.Count,
                smsIds = logsToRetry.Select(l => l.SmsId).ToList(),
                message = $"Queued {logsToRetry.Count} failed message(s) for resending."
            });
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
