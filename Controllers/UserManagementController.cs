using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Hubs;
using ari_final_sa_capstone.Models;
using ari_final_sa_capstone.Services;

namespace ari_final_sa_capstone.Controllers
{
    [Authorize(Roles = "SuperAdmin")]
    public class UserManagementController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ApplicationDbContext _db;
        private readonly IHubContext<AdminChatHub> _chatHub;

        public UserManagementController(
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ApplicationDbContext db,
            IHubContext<AdminChatHub> chatHub)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _db = db;
            _chatHub = chatHub;
        }

        private async Task ForceDisconnectUserAsync(string userId, string reason)
        {
            try
            {
                var connIds = AdminChatHub.GetConnectionIdsForUser(userId);
                if (connIds.Any())
                {
                    await _chatHub.Clients.Clients(connIds).SendAsync("ForceLogout", reason);
                }
                await _chatHub.Clients.User(userId).SendAsync("ForceLogout", reason);
            }
            catch
            {
                // Ignore hub notification failures; server-side OnValidatePrincipal still blocks requests
            }
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            // Sync Session just in case (to keep consistency across pages)
            var sessionUser = HttpContext.Session.GetString("UserName");
            var sessionRole = HttpContext.Session.GetString("UserRole");
            if (string.IsNullOrEmpty(sessionRole))
            {
                var currentUser = await _userManager.GetUserAsync(User);
                if (currentUser != null)
                {
                    var roles = await _userManager.GetRolesAsync(currentUser);
                    HttpContext.Session.SetString("UserRole", roles.FirstOrDefault() ?? "");
                    HttpContext.Session.SetString("UserName", currentUser.FullName ?? currentUser.Email ?? "");
                }
            }

            var viewModel = new SuperAdminDashboardViewModel();

            // 1. Fetch Admin list and roles
            var users = await _userManager.Users.ToListAsync();
            foreach (var user in users)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var role = roles.FirstOrDefault() ?? "No Role";

                // Only show admins (SuperAdmin, BantayDagatAdmin, FisheriesAdmin)
                if (role == "SuperAdmin" || role == "BantayDagatAdmin" || role == "FisheriesAdmin")
                {
                    viewModel.Admins.Add(new AdminUserDisplayViewModel
                    {
                        Id = user.Id,
                        FullName = user.FullName,
                        Email = user.Email ?? string.Empty,
                        Role = role,
                        IsActive = user.IsActive,
                        DateCreated = user.DateCreated
                    });
                }
            }

            // 2. Fetch system diagnostics & table row counts
            viewModel.Diagnostics.DbConnectionOk = await _db.Database.CanConnectAsync();
            viewModel.Diagnostics.ConnectionString = _db.Database.GetDbConnection().ConnectionString;
            viewModel.Diagnostics.DatabaseName = _db.Database.GetDbConnection().Database;

            // Attempt to retrieve all database tables and row counts dynamically via SQL Server system tables
            var tables = new List<DbTableMetric>();
            try
            {
                var conn = _db.Database.GetDbConnection();
                if (conn.State != System.Data.ConnectionState.Open)
                {
                    await conn.OpenAsync();
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT t.NAME AS TableName, i.rows AS [RowCount]
                        FROM sys.tables AS t
                        INNER JOIN sys.sysindexes AS i ON t.object_id = i.id
                        WHERE i.indid < 2 AND t.is_ms_shipped = 0
                        ORDER BY t.NAME";

                    using (var reader = await cmd.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            tables.Add(new DbTableMetric
                            {
                                TableName = reader.GetString(0),
                                RowCount = Convert.ToInt32(reader.GetValue(1))
                            });
                        }
                    }
                }
            }
            catch
            {
                // Fallback to static counting of tracked sets if raw catalog fails
                tables.Add(new DbTableMetric { TableName = "AspNetUsers", RowCount = await _db.Users.CountAsync() });
                tables.Add(new DbTableMetric { TableName = "AspNetRoles", RowCount = await _db.Roles.CountAsync() });
            }

            viewModel.Diagnostics.Tables = tables;

            // 3. Load real audit logs from SQL Server
            try
            {
                var todayStart = DateTime.Today;
                viewModel.AuditLogs = await _db.SystemAuditLogs
                    .OrderByDescending(a => a.Timestamp)
                    .Take(100)
                    .ToListAsync();
                viewModel.AuditEventsToday = await _db.SystemAuditLogs.CountAsync(a => a.Timestamp >= todayStart);
                viewModel.TotalAuditEvents = await _db.SystemAuditLogs.CountAsync();
            }
            catch
            {
                viewModel.AuditLogs = new List<SystemAuditLog>();
            }

            return View(viewModel);
        }

        [HttpGet]
        public async Task<IActionResult> GetAuditLogs()
        {
            var todayStart = DateTime.Today;
            var logs = await _db.SystemAuditLogs
                .OrderByDescending(a => a.Timestamp)
                .Take(100)
                .Select(a => new
                {
                    id = a.Id,
                    timestamp = a.Timestamp,
                    actor = a.Actor,
                    description = a.OperationDescription,
                    sourceHost = a.SourceHost
                })
                .ToListAsync();

            var todayCount = await _db.SystemAuditLogs.CountAsync(a => a.Timestamp >= todayStart);
            var totalCount = await _db.SystemAuditLogs.CountAsync();

            return Json(new { logs, todayCount, totalCount });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateAdmin(SuperAdminDashboardViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Failed to create administrator. Please fill in all fields correctly.";
                return RedirectToAction(nameof(Index));
            }

            var existingUser = await _userManager.FindByEmailAsync(model.NewAdmin.Email);
            if (existingUser != null)
            {
                TempData["Error"] = $"Email {model.NewAdmin.Email} is already registered.";
                return RedirectToAction(nameof(Index));
            }

            var newUser = new ApplicationUser
            {
                UserName = model.NewAdmin.Email,
                Email = model.NewAdmin.Email,
                FullName = model.NewAdmin.FullName,
                EmailConfirmed = true,
                IsActive = true,
                DateCreated = DateTime.Now
            };

            var result = await _userManager.CreateAsync(newUser, model.NewAdmin.Password);
            if (result.Succeeded)
            {
                // Verify and assign the requested role
                if (await _roleManager.RoleExistsAsync(model.NewAdmin.Role))
                {
                    await _userManager.AddToRoleAsync(newUser, model.NewAdmin.Role);
                }
                TempData["Success"] = $"Admin '{model.NewAdmin.FullName}' created successfully.";
                await AuditLogger.LogAsync(_db, HttpContext, $"Created admin account '{model.NewAdmin.FullName}' ({model.NewAdmin.Email}) with role {model.NewAdmin.Role}");
            }
            else
            {
                TempData["Error"] = "Error creating admin: " + string.Join(", ", result.Errors.Select(e => e.Description));
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(string id)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser != null && currentUser.Id == id)
            {
                TempData["Error"] = "You cannot deactivate your own account.";
                return RedirectToAction(nameof(Index));
            }

            var admin = await _userManager.FindByIdAsync(id);
            if (admin == null)
            {
                TempData["Error"] = "Admin account not found.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(admin, "SuperAdmin"))
            {
                TempData["Error"] = "Modifying SuperAdmin account status is not permitted.";
                return RedirectToAction(nameof(Index));
            }

            admin.IsActive = !admin.IsActive;
            var result = await _userManager.UpdateAsync(admin);

            if (result.Succeeded)
            {
                if (!admin.IsActive)
                {
                    // Invalidate all active cookies/sessions across all devices immediately
                    await _userManager.UpdateSecurityStampAsync(admin);
                    await ForceDisconnectUserAsync(admin.Id, "Your administrator account has been disabled by the Super Admin.");
                }
                string status = admin.IsActive ? "activated" : "deactivated";
                TempData["Success"] = $"Admin account '{admin.FullName}' has been {status}.";
                await AuditLogger.LogAsync(_db, HttpContext, $"{(admin.IsActive ? "Activated" : "Deactivated")} admin account '{admin.FullName}' ({admin.Email})");
            }
            else
            {
                TempData["Error"] = "Failed to update account status.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(string id, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            {
                TempData["Error"] = "Password must be at least 6 characters long.";
                return RedirectToAction(nameof(Index));
            }

            var admin = await _userManager.FindByIdAsync(id);
            if (admin == null)
            {
                TempData["Error"] = "Admin account not found.";
                return RedirectToAction(nameof(Index));
            }

            var token = await _userManager.GeneratePasswordResetTokenAsync(admin);
            var result = await _userManager.ResetPasswordAsync(admin, token, newPassword);

            if (result.Succeeded)
            {
                TempData["Success"] = $"Password for '{admin.FullName}' was reset successfully.";
                await AuditLogger.LogAsync(_db, HttpContext, $"Reset password for admin account '{admin.FullName}' ({admin.Email})");
            }
            else
            {
                TempData["Error"] = "Error resetting password: " + string.Join(", ", result.Errors.Select(e => e.Description));
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteAdmin(string id)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser != null && currentUser.Id == id)
            {
                TempData["Error"] = "You cannot delete your own account.";
                return RedirectToAction(nameof(Index));
            }

            var admin = await _userManager.FindByIdAsync(id);
            if (admin == null)
            {
                TempData["Error"] = "Admin account not found.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(admin, "SuperAdmin"))
            {
                TempData["Error"] = "Deletion of SuperAdmin accounts is not permitted.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                // Detach/remove Admin Comms messages referencing this user so SQL FK constraints never block deletion
                var sentMessages = await _db.AdminMessages
                    .Include(m => m.Attachments)
                    .Where(m => m.SenderAdminID == admin.Id)
                    .ToListAsync();
                if (sentMessages.Any())
                {
                    var sentAttachments = sentMessages.SelectMany(m => m.Attachments).ToList();
                    if (sentAttachments.Any())
                        _db.AdminMessageAttachments.RemoveRange(sentAttachments);
                    _db.AdminMessages.RemoveRange(sentMessages);
                }

                var receivedMessages = await _db.AdminMessages
                    .Where(m => m.ReceiverAdminID == admin.Id)
                    .ToListAsync();
                foreach (var msg in receivedMessages)
                {
                    msg.ReceiverAdminID = null;
                }

                if (sentMessages.Any() || receivedMessages.Any())
                {
                    await _db.SaveChangesAsync();
                }

                var result = await _userManager.DeleteAsync(admin);
                if (result.Succeeded)
                {
                    await ForceDisconnectUserAsync(admin.Id, "Your administrator account has been deleted by the Super Admin.");
                    TempData["Success"] = $"Admin account '{admin.FullName}' has been deleted.";
                    await AuditLogger.LogAsync(_db, HttpContext, $"Deleted admin account '{admin.FullName}' ({admin.Email})");
                }
                else
                {
                    TempData["Error"] = "Failed to delete administrator account: " + string.Join(", ", result.Errors.Select(e => e.Description));
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"Could not delete administrator account: {ex.Message}";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
