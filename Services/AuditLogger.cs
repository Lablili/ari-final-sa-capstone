using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Services
{
    public static class AuditLogger
    {
        public static async Task LogAsync(
            ApplicationDbContext db,
            HttpContext? httpContext,
            string operationDescription,
            string? actorOverride = null)
        {
            try
            {
                string actor = actorOverride ?? string.Empty;

                if (string.IsNullOrWhiteSpace(actor) && httpContext != null)
                {
                    actor = httpContext.User?.Identity?.Name
                        ?? httpContext.Session?.GetString("UserName")
                        ?? "system";
                }

                if (string.IsNullOrWhiteSpace(actor))
                {
                    actor = "system";
                }

                string sourceHost = "localhost";
                if (httpContext != null)
                {
                    var ip = httpContext.Connection?.RemoteIpAddress?.ToString();
                    if (!string.IsNullOrWhiteSpace(ip))
                    {
                        sourceHost = ip == "::1" ? "127.0.0.1" : ip;
                    }
                    else if (!string.IsNullOrWhiteSpace(httpContext.Request?.Host.Host))
                    {
                        sourceHost = httpContext.Request.Host.Host;
                    }
                }

                if (operationDescription.Length > 500)
                {
                    operationDescription = operationDescription.Substring(0, 497) + "...";
                }

                db.SystemAuditLogs.Add(new SystemAuditLog
                {
                    Timestamp = DateTime.Now,
                    Actor = actor.Length > 150 ? actor.Substring(0, 150) : actor,
                    OperationDescription = operationDescription,
                    SourceHost = sourceHost.Length > 100 ? sourceHost.Substring(0, 100) : sourceHost
                });

                await db.SaveChangesAsync();
            }
            catch
            {
                // Audit logging should never block primary application workflows
            }
        }
    }
}
