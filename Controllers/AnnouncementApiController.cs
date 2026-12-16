using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;
using ari_final_sa_capstone.Services;
using System.Collections.Generic;

namespace ari_final_sa_capstone.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AnnouncementApiController : ControllerBase
    {
        private readonly ApplicationDbContext _context;

        public AnnouncementApiController(ApplicationDbContext context)
        {
            _context = context;
        }

        public class CreateAnnouncementDto
        {
            public string? Category { get; set; }
            public string? Title { get; set; }
            public string? Message { get; set; }
            public string? Details { get; set; }
            public string? RecipientGroup { get; set; }
            public string? Location { get; set; }
            public string? EffectiveDate { get; set; }
            public string? Penalty { get; set; }
            public string? ReferenceNo { get; set; }
            public string? Officer { get; set; }
            public string? ContactPerson { get; set; }
            public string? EventDate { get; set; }
        }

        [HttpPost("send")]
        public async Task<IActionResult> SendAnnouncement([FromForm] CreateAnnouncementDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Message))
            {
                return BadRequest("Message is required.");
            }

            string attachmentPath = string.Empty;

            // The Javascript frontend already formats the message perfectly and limits it to 160 characters.
            // We just need to take it directly, and replace any line breaks just in case.
            string formattedMessage = dto.Message.Replace("\r", " ").Replace("\n", " ");
            
            // Just double checking we don't exceed the 160 char SMS limit or the SIM900 will throw ERROR
            if (formattedMessage.Length > 160)
            {
                formattedMessage = formattedMessage.Substring(0, 160);
            }

            DateTime? parsedEventDate = null;
            if (!string.IsNullOrWhiteSpace(dto.EventDate) && DateTime.TryParse(dto.EventDate, out var dt))
            {
                parsedEventDate = dt;
            }

            // 1. Create the Announcement record
            var announcement = new Announcement
            {
                Category = dto.Category ?? "Custom",
                Title = dto.Title ?? string.Empty,
                RecepientGroup = dto.RecipientGroup ?? string.Empty,
                Location = dto.Location ?? string.Empty,
                Message = formattedMessage,
                AddDetails = dto.Details ?? string.Empty,
                EffectiveDate = dto.EffectiveDate ?? string.Empty,
                Penalty = dto.Penalty ?? string.Empty,
                ResoNo = dto.ReferenceNo ?? string.Empty,
                Officer = dto.Officer ?? string.Empty,
                ContactPerson = dto.ContactPerson ?? string.Empty,
                EventDate = parsedEventDate,
                AttachmentPath = attachmentPath,
                CreatedAt = DateTime.Now,
                Status = "PENDING"
            };

            _context.Announcements.Add(announcement);
            await _context.SaveChangesAsync();

            // 2. Retrieve list of registered fisherfolk phone numbers based on group
            List<string> phoneNumbers;
            if (dto.RecipientGroup == "all")
            {
                phoneNumbers = await _context.FisherfolkRegistries
                    .Select(f => f.ContactNumber)
                    .ToListAsync();
            }
            else
            {
                string targetBarangay = dto.RecipientGroup switch
                {
                    "north" => "Sulangan",
                    "south" => "Patao",
                    "licensed" => "Guiwanon",
                    _ => dto.RecipientGroup
                };
                
                phoneNumbers = await _context.FisherfolkRegistries
                    .Where(f => f.Barangay == targetBarangay)
                    .Select(f => f.ContactNumber)
                    .ToListAsync();
            }
            
            // Clean up the phone numbers (remove nulls, empty strings)
            phoneNumbers = phoneNumbers.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();

            if (!phoneNumbers.Any())
            {
                return BadRequest("No valid phone numbers found for the selected group.");
            }

            // 3. Create SMS queue in database
            var smsLogs = new List<SMSLog>();
            foreach (var phone in phoneNumbers)
            {
                smsLogs.Add(new SMSLog
                {
                    MessageType = "Announcement",
                    PhoneNumber = phone,
                    Status = "PENDING",
                    TimestampSent = DateTime.Now,
                    AnnouncementId = announcement.Id,
                    RetryCount = 0
                });
            }

            _context.SMSLogs.AddRange(smsLogs);
            await _context.SaveChangesAsync();
            await AuditLogger.LogAsync(_context, HttpContext, $"Sent {announcement.Category} announcement '{announcement.Title}' to {phoneNumbers.Count} recipient(s)");

            return Ok(new
            {
                QueueId = announcement.Id,
                Message = dto.Message,
                Recipients = phoneNumbers.Count,
                Status = "PENDING"
            });
        }
        [HttpGet("history")]
        public async Task<IActionResult> GetHistory()
        {
            var announcements = await _context.Announcements
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new
                {
                    id = "ann-" + a.Id,
                    template = (a.Category == "Ordinance/Resolution" || a.Category.ToLower() == "ordinance") ? "ordinance" : ((a.Category == "Meeting/Events" || a.Category.ToLower() == "meeting") ? "meeting" : "custom"),
                    recipientGroup = a.RecepientGroup,
                    title = a.Title,
                    location = a.Location,
                    effectiveDate = a.EffectiveDate,
                    penalty = a.Penalty,
                    referenceNo = a.ResoNo,
                    eventDate = a.EventDate.HasValue ? a.EventDate.Value.ToString("yyyy-MM-ddTHH:mm") : "",
                    contactPerson = a.ContactPerson,
                    details = string.IsNullOrWhiteSpace(a.AddDetails) ? string.Empty : a.AddDetails,
                    message = a.Message,
                    status = a.Status == "PENDING" ? "Processing" : (a.Status == "DELIVERED" ? "Delivered" : a.Status),
                    createdAt = a.CreatedAt.ToString("o"),
                    deliveredCount = _context.SMSLogs.Count(s => s.AnnouncementId == a.Id && s.Status == "DELIVERED"),
                    archived = a.IsArchived
                })
                .ToListAsync();

            return Ok(announcements);
        }

        [HttpPost("archive/{id}")]
        public async Task<IActionResult> ToggleArchive(int id)
        {
            var announcement = await _context.Announcements.FindAsync(id);
            if (announcement == null)
            {
                return NotFound();
            }

            announcement.IsArchived = !announcement.IsArchived;
            await _context.SaveChangesAsync();
            await AuditLogger.LogAsync(_context, HttpContext, $"{(announcement.IsArchived ? "Archived" : "Unarchived")} announcement #{id} '{announcement.Title}'");

            return Ok(new { success = true, isArchived = announcement.IsArchived });
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteAnnouncement(int id)
        {
            var announcement = await _context.Announcements.FindAsync(id);
            if (announcement == null)
            {
                return NotFound();
            }

            // Optional: delete related SMS logs if you have cascade delete off
            var relatedLogs = _context.SMSLogs.Where(s => s.AnnouncementId == id);
            _context.SMSLogs.RemoveRange(relatedLogs);

            var annTitle = announcement.Title;
            _context.Announcements.Remove(announcement);
            await _context.SaveChangesAsync();
            await AuditLogger.LogAsync(_context, HttpContext, $"Deleted announcement #{id} '{annTitle}' and linked SMS logs");

            return Ok(new { success = true });
        }
    }
}
