# BantayDagat — Complete System Source Code

An SMS-Based Information Dissemination and Incident Reporting System for Fisherfolk in Bantayan.

## 1. Application Entry Point & Project Configuration

### Program.cs (176 lines)

```csharp
using Microsoft.EntityFrameworkCore;
using System.Linq;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;
using Microsoft.AspNetCore.Identity;
using ari_final_sa_capstone.Hubs;
using ari_final_sa_capstone.Services;
var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
{
    var policy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                     .RequireAuthenticatedUser()
                     .Build();
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter(policy));
});
builder.Services.AddSession(); // Session for UI-only fake auth
builder.Services.AddSignalR();
builder.Services.AddSingleton<SmsBackgroundWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SmsBackgroundWorker>());

// Register Hosted Services
builder.Services.AddHostedService<ari_final_sa_capstone.Services.AdminChatArchiverService>();

// Configure and Register Email Sender
builder.Services.Configure<ari_final_sa_capstone.Models.EmailSettings>(builder.Configuration.GetSection("EmailSettings"));
builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();

// Configure EF Core + Identity
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Server=(localdb)\\mssqllocaldb;Database=ari_capstone_db;Trusted_Connection=True;MultipleActiveResultSets=true";
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    // Password policy defaults (tweak as needed)
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 6;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireLowercase = false;
    
    // Account Lockout policy
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;
})
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.ExpireTimeSpan = TimeSpan.FromDays(30);
    options.SlidingExpiration = true;
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
    options.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest;
});

var app = builder.Build();

// Run migrations and seed identity data (roles + default SuperAdmin)
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var logger = services.GetRequiredService<ILogger<Program>>();

        // Diagnostic: log connection string and whether AspNetUsers exists so we can pinpoint Invalid object name errors.
        try
        {
            var conn = db.Database.GetDbConnection();
            logger.LogInformation("Using database: {Database}", conn.Database);
            await conn.OpenAsync();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT TABLE_SCHEMA, TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'AspNetUsers'";
                using var reader = await cmd.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    var schema = reader.GetString(0);
                    var table = reader.GetString(1);
                    logger.LogInformation("Found table: {Schema}.{Table}", schema, table);
                }
                else
                {
                    logger.LogWarning("AspNetUsers table not found. Listing available tables:");
                    // list all tables
                    reader.Close();
                    cmd.CommandText = "SELECT TABLE_SCHEMA, TABLE_NAME FROM INFORMATION_SCHEMA.TABLES ORDER BY TABLE_SCHEMA, TABLE_NAME";
                    using var r2 = await cmd.ExecuteReaderAsync();
                    while (await r2.ReadAsync())
                    {
                        logger.LogWarning(" - {Schema}.{Table}", r2.GetString(0), r2.GetString(1));
                    }
                }
            }
        }
        catch (Exception diagEx)
        {
            logger.LogWarning(diagEx, "Failed to inspect database schema for diagnostics.");
        }

        // Try to apply migrations if there are any. If applying migrations fails
        // (for example when running against an existing DB with incompatible schema),
        // fall back to EnsureCreated which will attempt to create the schema from the model.
        try
        {
            // Prefer applying migrations when the project contains them
            if (db.Database.GetMigrations().Any())
            {
                db.Database.Migrate();
                logger.LogInformation("Database migrations applied.");
            }
            else
            {
                db.Database.EnsureCreated();
                logger.LogInformation("Database ensured/created (no migrations present).");
            }
        }
        catch (Exception migrateEx)
        {
            logger.LogWarning(migrateEx, "Applying migrations failed; attempting EnsureCreated instead.");
            try
            {
                db.Database.EnsureCreated();
                logger.LogInformation("Database ensured/created via fallback.");
            }
            catch (Exception ensureEx)
            {
                logger.LogError(ensureEx, "EnsureCreated failed as a fallback. See inner exception for details.");
                throw; // stop startup so exception is visible
            }
        }

        await IdentitySeedData.SeedRolesAndAdminAsync(services);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "An error occurred while migrating or seeding the database.");
    }
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseSession(); // Session must be before auth

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapHub<SmsProgressHub>("/smsprogress");
app.MapHub<AdminChatHub>("/adminChatHub");

app.Run();
```

### ari final sa capstone.csproj (29 lines)

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>ari_final_sa_capstone</RootNamespace>
  </PropertyGroup>

  <ItemGroup>
    <Content Remove="compilerconfig.json" />
  </ItemGroup>

  <ItemGroup>
    <None Include="compilerconfig.json" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.AspNetCore.Identity.EntityFrameworkCore" Version="8.0.0" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="8.0.0">
      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
    <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="8.0.0" />
    <PackageReference Include="System.IO.Ports" Version="10.0.10" />
  </ItemGroup>

</Project>
```

## 2. Database Context & Identity Seeding (Data)

### Data/ApplicationDbContext.cs (33 lines)

```csharp
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }

        public DbSet<Announcement> Announcements { get; set; }
        public DbSet<FisherfolkRegistry> FisherfolkRegistries { get; set; }
        public DbSet<FeedbackMessage> FeedbackMessages { get; set; }
        public DbSet<BlotterReport> BlotterReports { get; set; }
        public DbSet<SMSLog> SMSLogs { get; set; }
        public DbSet<ReportSubmission> ReportSubmissions { get; set; }
        public DbSet<SurveyResponse> SurveyResponses { get; set; }
        public DbSet<BlockedNumber> BlockedNumbers { get; set; }
        public DbSet<FeedbackReply> FeedbackReplies { get; set; }

        public DbSet<AdminMessage> AdminMessages { get; set; }
        public DbSet<AdminMessageAttachment> AdminMessageAttachments { get; set; }
        public DbSet<AdminChatArchive> AdminChatArchives { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder); // required — this builds all the Identity tables (AspNetUsers, AspNetRoles, etc.)
        }
    }
}
```

### Data/IdentitySeedData.cs (103 lines)

```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Data
{
    public static class IdentitySeedData
    {
        public static async Task SeedRolesAndAdminAsync(IServiceProvider serviceProvider)
        {
            using var scope = serviceProvider.CreateScope();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            // Ensure all three roles exist.
            string[] roles = { "SuperAdmin", "BantayDagatAdmin", "FisheriesAdmin" };
            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                    await roleManager.CreateAsync(new IdentityRole(role));
            }

            // Create default SuperAdmin
            var superEmail = "super@admin.com";
            var super = await userManager.FindByEmailAsync(superEmail);
            if (super == null)
            {
                super = new ApplicationUser
                {
                    UserName = superEmail,
                    Email = superEmail,
                    EmailConfirmed = true,
                    FullName = "Super Admin",
                    IsActive = true,
                    DateCreated = DateTime.Now
                };
                var result = await userManager.CreateAsync(super, "Sup3rAdm1n!2026");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(super, "SuperAdmin");
                }
            }

            // Create default BantayDagatAdmin
            var bantayEmail = "bantay@admin.com";
            var bantay = await userManager.FindByEmailAsync(bantayEmail);
            if (bantay == null)
            {
                bantay = new ApplicationUser
                {
                    UserName = bantayEmail,
                    Email = bantayEmail,
                    EmailConfirmed = true,
                    FullName = "Bantay Dagat Admin",
                    IsActive = true,
                    DateCreated = DateTime.Now
                };
                var result = await userManager.CreateAsync(bantay, "Bantay@Adm2026!");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(bantay, "BantayDagatAdmin");
                }
            }

            // Create default FisheriesAdmin
            var fisherfolkEmail = "fisheries@admin.com";
            var fisherfolk = await userManager.FindByEmailAsync(fisherfolkEmail);
            if (fisherfolk == null)
            {
                fisherfolk = new ApplicationUser
                {
                    UserName = fisherfolkEmail,
                    Email = fisherfolkEmail,
                    EmailConfirmed = true,
                    FullName = "Fisheries Admin",
                    IsActive = true,
                    DateCreated = DateTime.Now
                };
                var result = await userManager.CreateAsync(fisherfolk, "Fisher@Adm2026!");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(fisherfolk, "FisheriesAdmin");
                }
            }

            // ENFORCE LOCKOUT FOR EXISTING USERS
            // Since the lockout policy was added after these users were created,
            // we need to manually enable lockout for them in the database.
            var allAdmins = new[] { super, bantay, fisherfolk };
            foreach (var admin in allAdmins)
            {
                if (admin != null && !admin.LockoutEnabled)
                {
                    admin.LockoutEnabled = true;
                    await userManager.UpdateAsync(admin);
                }
            }
        }
    }
}
```

## 3. Data Models (Models)

### Models/AccountViewModels.cs (32 lines)

```csharp
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class ForgotPasswordViewModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;
    }

    public class ResetPasswordViewModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        public string Token { get; set; } = string.Empty;

        [Required]
        [StringLength(100, ErrorMessage = "The {0} must be at least {2} and at max {1} characters long.", MinimumLength = 6)]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
```

### Models/AdminCommunicationModels.cs (81 lines)

```csharp
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    public class AdminMessage
    {
        [Key]
        public int MessageID { get; set; }

        [Required]
        [MaxLength(450)] // Identity User ID length
        public string SenderAdminID { get; set; } = string.Empty;

        [MaxLength(50)]
        public string SenderRole { get; set; } = string.Empty; // 'BantayDagat', 'FisheriesMAO', 'SuperAdmin'

        [MaxLength(450)]
        public string? ReceiverAdminID { get; set; } // NULL = broadcast to all admins

        [MaxLength(1000)]
        public string MessageContent { get; set; } = string.Empty;

        [MaxLength(20)]
        public string MessageType { get; set; } = "TEXT"; // 'TEXT', 'ALERT', 'COORDINATION'

        public bool IsRead { get; set; } = false;

        public DateTime? ReadTimestamp { get; set; }

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        // Navigation Property for Attachments
        public virtual ICollection<AdminMessageAttachment> Attachments { get; set; } = new List<AdminMessageAttachment>();

        // Navigation property to ApplicationUser (assuming ApplicationUser exists in Data layer or Models)
        [ForeignKey("SenderAdminID")]
        public virtual ApplicationUser? Sender { get; set; }
        
        [ForeignKey("ReceiverAdminID")]
        public virtual ApplicationUser? Receiver { get; set; }
    }

    public class AdminMessageAttachment
    {
        [Key]
        public int AttachmentID { get; set; }

        public int MessageID { get; set; }

        [MaxLength(50)]
        public string ResourceType { get; set; } = string.Empty; // 'INCIDENT', 'ANNOUNCEMENT', 'ORDINANCE'

        public int? ResourceID { get; set; } // Reference to incident/announcement ID

        [MaxLength(255)]
        public string ResourceTitle { get; set; } = string.Empty;

        [ForeignKey("MessageID")]
        public virtual AdminMessage? Message { get; set; }
    }

    public class AdminChatArchive
    {
        [Key]
        public int ArchiveID { get; set; }

        public int? MessageID { get; set; }

        [MaxLength(255)]
        public string ConversationTopic { get; set; } = string.Empty;

        public DateTime ArchivedDate { get; set; } = DateTime.UtcNow;

        [MaxLength(100)]
        public string ArchiveReason { get; set; } = string.Empty; // 'RESOLVED', 'MANUAL', 'AUTO_30DAYS'
    }
}
```

### Models/Announcement.cs (70 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    public class Announcement
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string Category { get; set; } = string.Empty;

        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string RecepientGroup { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Location { get; set; } = string.Empty;

        [Required]
        public DateTime Date { get; set; } = DateTime.UtcNow;

        [MaxLength(100)]
        public string ResoNo { get; set; } = string.Empty;

        [MaxLength(100)]
        public string EffectiveDate { get; set; } = string.Empty;

        [MaxLength(500)]
        public string Penalty { get; set; } = string.Empty;

        public string AddDetails { get; set; } = string.Empty;

        [MaxLength(500)]
        public string AttachmentPath { get; set; } = string.Empty;

        [MaxLength(150)]
        public string ContactPerson { get; set; } = string.Empty;

        public DateTime? EventDate { get; set; }

        // System Required Fields
        [Required]
        [MaxLength(150)]
        public string Officer { get; set; } = string.Empty;

        [Required]
        public string Message { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "Delivered";

        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public int DeliveredCount { get; set; }

        public bool IsArchived { get; set; }
    }
}
```

### Models/ApplicationUser.cs (13 lines)

```csharp
using Microsoft.AspNetCore.Identity;
using System;

namespace ari_final_sa_capstone.Models
{
    public class ApplicationUser : IdentityUser
    {
        public string FullName { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime DateCreated { get; set; } = DateTime.Now;
    }
}
```

### Models/BlockedNumber.cs (29 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    public class BlockedNumber
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        [MaxLength(50)]
        public string PhoneNumber { get; set; } = string.Empty;

        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        [Required]
        public DateTime BlockedAt { get; set; } = DateTime.UtcNow;

        public DateTime? BlockedUntil { get; set; }

        [MaxLength(100)]
        public string BlockedBy { get; set; } = string.Empty;
    }
}
```

### Models/BlotterReport.cs (46 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    public class BlotterReport
    {
        [Key]
        public int IncidentId { get; set; }

        [Required]
        public DateTime IncidentDate { get; set; } = DateTime.Now;

        [Required]
        [MaxLength(100)]
        public string IncidentType { get; set; } = string.Empty;

        [Required]
        [MaxLength(200)]
        public string Location { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string ReportSource { get; set; } = string.Empty;

        [Required]
        public string ActionsTaken { get; set; } = string.Empty;

        // In minutes. Could be calculated based on SMSLog received vs Blotter Report creation.
        public double ResponseTimeMinutes { get; set; }

        [MaxLength(100)]
        public string Outcome { get; set; } = "Pending";
        
        [MaxLength(50)]
        public string Status { get; set; } = "Open";

        // Foreign Key to the related SMS Report (optional, if created directly by Admin)
        public int? RelatedReportSubmissionId { get; set; }

        [MaxLength(100)]
        public string? CreatedByAdmin { get; set; }
    }
}
```

### Models/EmailSettings.cs (13 lines)

```csharp
namespace ari_final_sa_capstone.Models
{
    public class EmailSettings
    {
        public string SmtpServer { get; set; } = string.Empty;
        public int SmtpPort { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public string SenderEmail { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}
```

### Models/ErrorViewModel.cs (9 lines)

```csharp
namespace ari_final_sa_capstone.Models;

public class ErrorViewModel
{
    public string? RequestId { get; set; }

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}
```

### Models/FeedbackMessage.cs (57 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    public class FeedbackMessage
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        [MaxLength(150)]
        public string Sender { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Category { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string FlaggedPlace { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string ContactNumber { get; set; } = string.Empty;

        [Required]
        public DateTime DateReceived { get; set; } = DateTime.UtcNow;

        [Required]
        public TimeSpan TimeReceived { get; set; } = TimeSpan.Zero;

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "new";

        [Required]
        [MaxLength(50)]
        public string PriorityLevel { get; set; } = "Low";

        [Required]
        public string Message { get; set; } = string.Empty;

        // System Required Fields
        [Required]
        [MaxLength(200)]
        public string Subject { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? ActionedByAdmin { get; set; }

        public int? GroupId { get; set; }
    }
}
```

### Models/FeedbackReply.cs (33 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    [Table("FeedbackReplies")]
    public class FeedbackReply
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        public int FeedbackId { get; set; }

        [Required]
        [MaxLength(50)]
        public string RecipientContact { get; set; } = string.Empty;

        [Required]
        public string ReplyMessage { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? SentByAdmin { get; set; }

        public DateTime SentAt { get; set; } = DateTime.Now;

        [MaxLength(50)]
        public string Status { get; set; } = "DELIVERED";
    }
}
```

### Models/FisherfolkRegistry.cs (76 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ari_final_sa_capstone.Models
{
    public class FisherfolkRegistry
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string Fname { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Lname { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? Mname { get; set; }

        [Required]
        [MaxLength(100)]
        public string Barangay { get; set; } = string.Empty;

        [Required]
        [MaxLength(150)]
        public string VesselName { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string RegCode { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string ContactNumber { get; set; } = string.Empty;

        public bool IsActive { get; set; }

        // System Required Fields
        [Required]
        [MaxLength(250)]
        public string Address { get; set; } = string.Empty;

        [Required]
        public DateTime Birthdate { get; set; } = DateTime.MinValue;

        public int Age { get; set; }

        [Required]
        [MaxLength(50)]
        public string Gender { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string VesselType { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string BoatNumber { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? PermitNumber { get; set; }

        [Required]
        [MaxLength(200)]
        public string CaptureMethod { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string RegistrationStatus { get; set; } = "Active";
    }
}
```

### Models/LoginViewModel.cs (18 lines)

```csharp
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class LoginViewModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; }

        [Required]
        [DataType(DataType.Password)]
        public string Password { get; set; }

        public bool RememberMe { get; set; }
    }
}
```

### Models/ReportSubmission.cs (35 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class ReportSubmission
    {
        [Key]
        public int ReportId { get; set; }

        [Required]
        public DateTime TimestampSubmitted { get; set; } = DateTime.Now;

        [Required]
        [MaxLength(50)]
        public string ReportType { get; set; } = string.Empty; // E.g., SOS, Incident, Complaint

        public int? FisherfolkId { get; set; }
        
        [MaxLength(20)]
        public string PhoneNumber { get; set; } = string.Empty;

        public string MessageContent { get; set; } = string.Empty;

        // The Admin who handled it
        [MaxLength(450)] // IdentityUser ID length
        public string? HandledByAdminId { get; set; }

        public DateTime? ResponseTimestamp { get; set; }
        
        [MaxLength(50)]
        public string Status { get; set; } = "Pending"; // Pending, Responded, Ignored
    }
}
```

### Models/SMSLog.cs (35 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class SMSLog
    {
        [Key]
        public int SmsId { get; set; }

        [Required]
        public DateTime TimestampSent { get; set; } = DateTime.Now;

        public DateTime? TimestampReceived { get; set; }

        public int? AnnouncementId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "PENDING"; // PENDING, DELIVERED, FAILED

        public int RetryCount { get; set; } = 0;

        [Required]
        [MaxLength(50)]
        public string MessageType { get; set; } = string.Empty; // E.g., Announcement, SOS, Survey

        // Nullable because it might be sent to someone not in registry, or an unregistered number
        public int? FisherfolkId { get; set; } 
        
        [MaxLength(20)]
        public string PhoneNumber { get; set; } = string.Empty;
    }
}
```

### Models/SurveyResponse.cs (28 lines)

```csharp
using System;
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class SurveyResponse
    {
        [Key]
        public int SurveyId { get; set; }

        public int? FisherfolkId { get; set; }
        
        [MaxLength(20)]
        public string PhoneNumber { get; set; } = string.Empty;

        [Required]
        [MaxLength(500)]
        public string Question { get; set; } = string.Empty;

        [Required]
        [MaxLength(500)]
        public string ResponseValue { get; set; } = string.Empty;

        [Required]
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }
}
```

### Models/UserManagementViewModels.cs (63 lines)

```csharp
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace ari_final_sa_capstone.Models
{
    public class AdminUserDisplayViewModel
    {
        public string Id { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime DateCreated { get; set; }
    }

    public class CreateAdminViewModel
    {
        [Required(ErrorMessage = "Full Name is required.")]
        [Display(Name = "Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email Address is required.")]
        [EmailAddress(ErrorMessage = "Invalid Email Address.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Password is required.")]
        [MinLength(6, ErrorMessage = "Password must be at least 6 characters.")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "A role must be assigned.")]
        public string Role { get; set; } = string.Empty;
    }

    public class DbTableMetric
    {
        public string TableName { get; set; } = string.Empty;
        public int RowCount { get; set; }
    }

    public class SystemDiagnosticsViewModel
    {
        public bool DbConnectionOk { get; set; }
        public string ConnectionString { get; set; } = string.Empty;
        public string DatabaseName { get; set; } = string.Empty;
        public List<DbTableMetric> Tables { get; set; } = new List<DbTableMetric>();

        // GSM Hardware diagnostics
        public string GsmSignalStrength { get; set; } = "Good (-75 dBm)";
        public string GsmPort { get; set; } = "COM3 (USB Serial)";
        public string GsmStatus { get; set; } = "Online / Ready";
        public int PendingSmsCount { get; set; } = 0;
        public int TotalSmsSent { get; set; } = 412;
    }

    public class SuperAdminDashboardViewModel
    {
        public List<AdminUserDisplayViewModel> Admins { get; set; } = new List<AdminUserDisplayViewModel>();
        public CreateAdminViewModel NewAdmin { get; set; } = new CreateAdminViewModel();
        public SystemDiagnosticsViewModel Diagnostics { get; set; } = new SystemDiagnosticsViewModel();
    }
}
```

## 4. Background Services & Hardware Integration (Services)

### Services/AdminChatArchiverService.cs (79 lines)

```csharp
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Services
{
    public class AdminChatArchiverService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<AdminChatArchiverService> _logger;

        public AdminChatArchiverService(IServiceProvider serviceProvider, ILogger<AdminChatArchiverService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("AdminChatArchiverService is starting.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ArchiveOldMessages();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error occurred executing ArchiveOldMessages.");
                }

                // Run every 24 hours
                await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
            }

            _logger.LogInformation("AdminChatArchiverService is stopping.");
        }

        private async Task ArchiveOldMessages()
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var thresholdDate = DateTime.UtcNow.AddDays(-30);

            var oldMessages = db.AdminMessages
                .Where(m => m.Timestamp < thresholdDate)
                .ToList();

            if (oldMessages.Any())
            {
                foreach (var msg in oldMessages)
                {
                    var archiveEntry = new AdminChatArchive
                    {
                        MessageID = msg.MessageID,
                        ConversationTopic = string.IsNullOrEmpty(msg.MessageContent) ? "No Content" : (msg.MessageContent.Length > 50 ? msg.MessageContent.Substring(0, 50) + "..." : msg.MessageContent),
                        ArchivedDate = DateTime.UtcNow,
                        ArchiveReason = "AUTO_30DAYS"
                    };
                    db.AdminChatArchives.Add(archiveEntry);
                }

                db.AdminMessages.RemoveRange(oldMessages);
                
                await db.SaveChangesAsync();
                _logger.LogInformation($"Archived {oldMessages.Count} old admin messages.");
            }
        }
    }
}
```

### Services/HardwareMonitor.cs (18 lines)

```csharp
using System;

namespace ari_final_sa_capstone.Services
{
    public static class HardwareMonitor
    {
        public static bool IsConnected { get; set; } = false;
        public static string StatusMessage { get; set; } = "Initializing...";
        public static int SignalStrength { get; set; } = 0;
        public static string PortName { get; set; } = "COM9";

        // SIM Card Load / Promo Balance (populated via AT+CUSD USSD or Carrier SMS)
        public static string SimBalanceText { get; set; } = "Not checked yet";
        public static DateTime? LastBalanceCheckedAt { get; set; } = null;
        public static bool IsCheckingBalance { get; set; } = false;
    }
}
```

### Services/IEmailSender.cs (10 lines)

```csharp
using System.Threading.Tasks;

namespace ari_final_sa_capstone.Services
{
    public interface IEmailSender
    {
        Task SendEmailAsync(string email, string subject, string htmlMessage);
    }
}
```

### Services/MockEmailSender.cs (28 lines)

```csharp
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace ari_final_sa_capstone.Services
{
    public class MockEmailSender : IEmailSender
    {
        private readonly ILogger<MockEmailSender> _logger;

        public MockEmailSender(ILogger<MockEmailSender> logger)
        {
            _logger = logger;
        }

        public Task SendEmailAsync(string email, string subject, string htmlMessage)
        {
            _logger.LogWarning("MOCK EMAIL SENDER ACTIVATED");
            _logger.LogWarning("-------------------------------------------------");
            _logger.LogWarning("To: {Email}", email);
            _logger.LogWarning("Subject: {Subject}", subject);
            _logger.LogWarning("Body: {HtmlMessage}", htmlMessage);
            _logger.LogWarning("-------------------------------------------------");
            
            return Task.CompletedTask;
        }
    }
}
```

### Services/SmsBackgroundWorker.cs (835 lines)

```csharp
using System;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Hubs;
using ari_final_sa_capstone.Models;
using ari_final_sa_capstone.Controllers;

namespace ari_final_sa_capstone.Services
{
    public class SmsBackgroundWorker : BackgroundService
    {
        private readonly ILogger<SmsBackgroundWorker> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly IHubContext<SmsProgressHub> _hubContext;

        // Configuration
        private const string SerialPortName = "COM9"; // Change based on Arduino
        private const int BaudRate = 115200;
        private SerialPort _serialPort;
        private bool _isMockMode = true;

        // Ensures only one SMS is sent at a time — prevents overlapping sends
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);

        // Resolves when the Arduino replies SENT: or FAILED: for the current outbound SMS
        private TaskCompletionSource<bool> _pendingSmsTcs = null;
        private string _pendingSmsPhone = null;

        // Resolves when the Arduino replies BALANCE: or BALANCE_ERR: for USSD/Carrier balance check
        private TaskCompletionSource<string> _pendingBalanceTcs = null;
        private bool _freshBalanceCheck = false;
        private string _lastBalanceSender = "";

        public SmsBackgroundWorker(
            ILogger<SmsBackgroundWorker> logger,
            IServiceProvider serviceProvider,
            IHubContext<SmsProgressHub> hubContext)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _hubContext = hubContext;
        }

        public override Task StartAsync(CancellationToken cancellationToken)
        {
            InitializeSerialPort();
            return base.StartAsync(cancellationToken);
        }

        private void InitializeSerialPort()
        {
            try
            {
                string portToUse = SerialPortName;
                string[] availablePorts = SerialPort.GetPortNames();
                
                // If COM9 is not plugged in, let's try to auto-detect the Arduino!
                if (!availablePorts.Contains(SerialPortName) && availablePorts.Length > 0)
                {
                    // Usually the Arduino is the last COM port added to the system
                    portToUse = availablePorts.Last();
                    _logger.LogWarning($"Default {SerialPortName} not found! Auto-detecting and trying {portToUse} instead...");
                }

                _serialPort = new SerialPort(portToUse, BaudRate);
                _serialPort.DataReceived += SerialPort_DataReceived;
                _serialPort.Open();
                
                // CRITICAL FIX: Opening the serial port forces the Arduino to restart.
                // We MUST wait 5 seconds for the Arduino to finish running its setup() 
                // before we allow the background worker to start blasting SMS commands at it!
                System.Threading.Thread.Sleep(5000);
                
                _isMockMode = false;
                
                HardwareMonitor.IsConnected = true;
                HardwareMonitor.StatusMessage = $"Connected to GSM Network via {portToUse}";
                HardwareMonitor.SignalStrength = 85;
                HardwareMonitor.PortName = portToUse;

                _logger.LogInformation($"Successfully connected to Arduino on {portToUse}");
            }
            catch (Exception ex)
            {
                _isMockMode = true;
                
                HardwareMonitor.IsConnected = false;
                HardwareMonitor.StatusMessage = $"Disconnected (Mock Mode). Error: {ex.Message}";
                HardwareMonitor.SignalStrength = 0;
                HardwareMonitor.PortName = "N/A";

                _logger.LogWarning($"Could not open COM port. Running in MOCK MODE. Error: {ex.Message}");
            }
        }

        public override void Dispose()
        {
            if (_serialPort != null)
            {
                if (_serialPort.IsOpen) _serialPort.Close();
                _serialPort.Dispose();
            }
            base.Dispose();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("SMS Background Worker started.");

            // On startup: mark any records stuck in SENDING (from a previous crash/restart)
            // as FAILED so they don't get retried or sit stuck forever.
            using (var scope = _serviceProvider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var stuckLogs = await db.SMSLogs
                    .Where(s => s.Status == "SENDING")
                    .ToListAsync();
                if (stuckLogs.Any())
                {
                    foreach (var log in stuckLogs)
                    {
                        log.Status = "FAILED";
                        await SyncFeedbackReplyStatusAsync(db, log, "FAILED");
                    }
                    await db.SaveChangesAsync();
                    _logger.LogWarning($"[STARTUP] Marked {stuckLogs.Count} stuck SENDING record(s) as FAILED.");
                }
            }

            // Loop to handle outbound queue and attempt reconnects if needed
            while (!stoppingToken.IsCancellationRequested)
            {
                await ProcessSmsQueueAsync();
                
                // Attempt to reconnect if port got closed or if we started in mock mode but want to find a port
                if ((!_isMockMode && _serialPort != null && !_serialPort.IsOpen) || 
                    (_isMockMode && SerialPort.GetPortNames().Length > 0))
                {
                    _logger.LogWarning("Serial port disconnected or in Mock Mode. Attempting to connect...");
                    
                    HardwareMonitor.IsConnected = false;
                    HardwareMonitor.StatusMessage = "Disconnected. Attempting to reconnect...";
                    HardwareMonitor.SignalStrength = 0;
                    
                    InitializeSerialPort();
                }

                await Task.Delay(5000, stoppingToken);
            }

            _logger.LogInformation("SMS Background Worker stopping.");
        }

        // ==========================================
        // 1. LISTENING FOR INCOMING TEXTS
        // ==========================================
        private string _lastSenderPhone = "";
        private string _serialBuffer = "";
        private readonly object _serialLock = new object();
        
        private async void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {
                SerialPort sp = (SerialPort)sender;
                string newBytes = sp.ReadExisting();
                
                lock (_serialLock)
                {
                    _serialBuffer += newBytes;
                }

                // Process complete lines
                while (true)
                {
                    string lineToProcess = null;
                    
                    lock (_serialLock)
                    {
                        int newlineIdx = _serialBuffer.IndexOf('\n');
                        if (newlineIdx >= 0)
                        {
                            lineToProcess = _serialBuffer.Substring(0, newlineIdx).Trim();
                            _serialBuffer = _serialBuffer.Substring(newlineIdx + 1);
                        }
                    }

                    if (lineToProcess == null) break;

                    string indata = lineToProcess;

                    // The Arduino actually prints "Phone: +639..." followed by "Message: text..."
                    if (indata.StartsWith("Phone: "))
                    {
                        _lastSenderPhone = indata.Substring(7).Trim();
                    }
                    else if (indata.StartsWith("Message: "))
                    {
                        string messageText = indata.Substring(9).Trim();
                        if (!string.IsNullOrEmpty(_lastSenderPhone))
                        {
                            await ProcessIncomingMessageAsync(_lastSenderPhone, messageText);
                            _lastSenderPhone = ""; // Reset after processing
                        }
                    }
                    else if (indata.StartsWith("RECEIVE:")) // Keeping this just in case they update the Arduino code later
                    {
                        var parts = indata.Split(new[] { ':' }, 3);
                        if (parts.Length == 3)
                        {
                            string senderPhone = parts[1].Trim();
                            string messageText = parts[2].Trim();

                            await ProcessIncomingMessageAsync(senderPhone, messageText);
                        }
                    }
                    else if (indata.StartsWith("SENT:"))
                    {
                        string phone = indata.Substring(5).Trim();
                        await UpdateSmsStatusAsync(phone, "DELIVERED");
                        _logger.LogInformation($"[SMS GATEWAY] Confirmed DELIVERED to {phone}");
                        // Unblock SendSmsViaArduinoAsync
                        if (_pendingSmsTcs != null && _pendingSmsPhone == phone)
                            _pendingSmsTcs.TrySetResult(true);
                    }
                    else if (indata.StartsWith("FAILED:"))
                    {
                        string phone = indata.Substring(7).Trim();
                        _logger.LogWarning($"[SMS GATEWAY] Arduino reported FAILED for {phone}");
                        // Only resolve the TCS here — ProcessSmsQueueAsync handles the DB retry update.
                        // Calling UpdateSmsStatusAsync here too would double-increment RetryCount.
                        if (_pendingSmsTcs != null && _pendingSmsPhone == phone)
                            _pendingSmsTcs.TrySetResult(false);
                    }
                    else if (indata.StartsWith("BALANCE:"))
                    {
                        string balanceMsg = indata.Substring(8).Trim();
                        if (!string.IsNullOrWhiteSpace(balanceMsg))
                        {
                            HardwareMonitor.SimBalanceText = balanceMsg;
                            HardwareMonitor.LastBalanceCheckedAt = DateTime.Now;
                            _logger.LogInformation($"[SMS GATEWAY] USSD Balance Reply: {balanceMsg}");
                        }
                        _pendingBalanceTcs?.TrySetResult(balanceMsg);
                    }
                    else if (indata.StartsWith("BALANCE_ERR:"))
                    {
                        string errMsg = indata.Substring(12).Trim();
                        _logger.LogWarning($"[SMS GATEWAY] USSD Balance Error: {errMsg}");
                        _pendingBalanceTcs?.TrySetResult("ERR:" + errMsg);
                    }
                    else if (!string.IsNullOrWhiteSpace(indata))
                    {
                        // Log the Arduino's debug output directly to Visual Studio so we can see what's happening!
                        _logger.LogInformation($"[ARDUINO]: {indata}");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading from serial port");
            }
        }

        private static bool TryParseReplyId(string messageType, out int replyId)
        {
            replyId = 0;
            if (string.IsNullOrWhiteSpace(messageType) || !messageType.StartsWith("Reply #", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return int.TryParse(messageType.Substring(7).Trim(), out replyId);
        }

        private async Task SyncFeedbackReplyStatusAsync(ApplicationDbContext db, SMSLog log, string newStatus)
        {
            if (TryParseReplyId(log.MessageType, out int replyId))
            {
                var reply = await db.FeedbackReplies.FindAsync(replyId);
                if (reply != null)
                {
                    reply.Status = newStatus;
                }
            }
        }

        private async Task UpdateSmsStatusAsync(string phoneNumber, string newStatus)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                
                // Find the most recent SENDING record for this phone
                string cleanPhone = phoneNumber.Replace(" ", "").Replace("-", "").Trim();
                var log = await db.SMSLogs
                    .Where(s => (s.PhoneNumber == phoneNumber || s.PhoneNumber.Replace(" ", "").Replace("-", "") == cleanPhone) && s.Status == "SENDING")
                    .OrderByDescending(s => s.TimestampReceived)
                    .FirstOrDefaultAsync();

                if (log != null)
                {
                    if (newStatus == "FAILED")
                    {
                        log.RetryCount++;
                        log.Status = log.RetryCount >= 3 ? "FAILED" : "PENDING"; // Retry if less than 3
                    }
                    else
                    {
                        log.Status = newStatus;
                    }

                    await SyncFeedbackReplyStatusAsync(db, log, log.Status);
                    await db.SaveChangesAsync();

                    if (log.AnnouncementId.HasValue)
                    {
                        await BroadcastProgressAsync(db, log.AnnouncementId.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Database error updating SMS status for {phoneNumber}");
            }
        }

        private static bool IsCarrierSender(string sender)
        {
            if (string.IsNullOrWhiteSpace(sender)) return false;
            string s = sender.Trim().ToUpperInvariant();
            return s == "8080" || s == "222" || s == "214" || s == "8888"
                || s.Contains("GLOBE") || s.Contains("SMART") || s.Contains("TNT") || s == "TM";
        }

        private static bool IsCarrierPromoAd(string messageText)
        {
            string m = (messageText ?? "").ToLowerInvariant();
            bool looksLikeAd = m.Contains("load via smart app") || m.Contains("for today only")
                || m.Contains("download the") || m.Contains("gigavideo") || m.Contains("exclusive offer")
                || m.Contains("claim your") || m.Contains("get up to");
            bool hasActualBalance = m.Contains("balance") || m.Contains("bal:") || m.Contains("load bal")
                || m.Contains("remaining") || m.Contains("php") || m.Contains("p0.") || m.Contains("p1")
                || m.Contains("p2") || m.Contains("p3") || m.Contains("p4") || m.Contains("p5")
                || m.Contains("p6") || m.Contains("p7") || m.Contains("p8") || m.Contains("p9");
            return looksLikeAd && !hasActualBalance;
        }

        private static bool IsCarrierBalanceMessage(string sender, string messageText)
        {
            if (!IsCarrierSender(sender)) return false;

            string m = (messageText ?? "").ToLowerInvariant();
            return m.Contains("bal") || m.Contains("load") || m.Contains("promo")
                || m.Contains("valid") || m.Contains("expir") || m.Contains("unli")
                || m.Contains("php") || m.Contains("credit") || m.Contains("text")
                || m.Contains("smart") || m.Contains("globe") || m.Contains("remaining");
        }

        private async Task ProcessIncomingMessageAsync(string phoneNumber, string messageText)
        {
            // Intercept carrier SMS (balance replies AND carrier promo ads) so they never create fake Blotter Reports
            if (IsCarrierSender(phoneNumber))
            {
                if (IsCarrierPromoAd(messageText))
                {
                    _logger.LogInformation($"[SMS GATEWAY] Ignored carrier promo ad from {phoneNumber}: {messageText}");
                    return;
                }

                if (IsCarrierBalanceMessage(phoneNumber, messageText))
                {
                    string part = (messageText ?? "").Trim();
                    bool isMultipartContinuation = !_freshBalanceCheck
                        && HardwareMonitor.LastBalanceCheckedAt.HasValue
                        && (DateTime.Now - HardwareMonitor.LastBalanceCheckedAt.Value).TotalSeconds <= 12
                        && string.Equals(_lastBalanceSender, phoneNumber.Trim(), StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(HardwareMonitor.SimBalanceText)
                        && !HardwareMonitor.SimBalanceText.Contains(part);

                    string combined = isMultipartContinuation
                        ? (HardwareMonitor.SimBalanceText + " " + part).Trim()
                        : part;

                    if (combined.Length > 400) combined = combined.Substring(0, 400) + "...";

                    _freshBalanceCheck = false;
                    _lastBalanceSender = phoneNumber.Trim();
                    HardwareMonitor.SimBalanceText = combined;
                    HardwareMonitor.LastBalanceCheckedAt = DateTime.Now;
                    _logger.LogInformation($"[SMS GATEWAY] Captured Carrier Balance SMS from {phoneNumber}: {combined}");
                    _pendingBalanceTcs?.TrySetResult(combined);
                    return;
                }

                // Other carrier service alerts — log without creating a Blotter Report
                _logger.LogInformation($"[SMS GATEWAY] Ignored non-balance carrier SMS from {phoneNumber}: {messageText}");
                return;
            }

            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // 1. Identify Sender
            string localPhone = phoneNumber.Trim();
            if (localPhone.StartsWith("+63"))
            {
                localPhone = "0" + localPhone.Substring(3);
            }

            var fisherfolk = await db.FisherfolkRegistries
                .FirstOrDefaultAsync(f => f.ContactNumber == phoneNumber || f.ContactNumber == localPhone);

            string senderName = fisherfolk != null ? $"{fisherfolk.Fname} {fisherfolk.Lname}" : "Unregistered Sender";
            
            // Extract location from the text message itself
            string extractedLocation = AIHelper.ExtractFlaggedPlace(messageText);
            
            string barangay = extractedLocation;
            
            // If no place was mentioned in the text, fallback to the sender's registered barangay
            if ((string.IsNullOrWhiteSpace(barangay) || barangay == "Unknown") && fisherfolk != null && !string.IsNullOrWhiteSpace(fisherfolk.Barangay)) {
                barangay = fisherfolk.Barangay;
            }

            // Strictly enforce only the Barangay name (strip extra words like "River")
            if (barangay != null)
            {
                if (barangay.Contains("Sulangan", StringComparison.OrdinalIgnoreCase)) barangay = "Sulangan";
                else if (barangay.Contains("Patao", StringComparison.OrdinalIgnoreCase)) barangay = "Patao";
                else if (barangay.Contains("Guiwanon", StringComparison.OrdinalIgnoreCase)) barangay = "Guiwanon";
                else barangay = "Unknown";
            }

            if (string.IsNullOrWhiteSpace(barangay)) {
                barangay = "Unknown";
            }

            // 2. Parse Category and map to valid Javascript dictionary keys (sos, incident, complaint)
            string detectedCategory = DetermineCategory(messageText);
            string category = "incident"; // Default
            
            if (detectedCategory.Contains("Emergency") || detectedCategory.Contains("Rescue"))
            {
                category = "sos";
            }
            else if (detectedCategory.Contains("Crime") || messageText.Contains("reklamo", StringComparison.OrdinalIgnoreCase))
            {
                category = "complaint";
            }

            // 3. Create Blotter / Incident (Legacy)
            var newIncident = new BlotterReport
            {
                IncidentDate = DateTime.Now,
                IncidentType = detectedCategory,
                Location = barangay,
                ReportSource = $"SMS: {senderName} ({phoneNumber})",
                ActionsTaken = messageText,
                Outcome = "Pending",
                Status = "Open"
            };

            db.BlotterReports.Add(newIncident);

            // 3.5 Create Community Report (FeedbackMessage)
            string priority = "Medium"; 

            if (detectedCategory == "General Concern")
            {
                priority = "Low";
            }

            // Upgrade to High or Critical based on specific severe keywords / categories
            if (category == "sos") 
            {
                priority = "Critical";
            }
            else if (messageText.Contains("Illegal", StringComparison.OrdinalIgnoreCase) || 
                     messageText.Contains("dinamita", StringComparison.OrdinalIgnoreCase) ||
                     messageText.Contains("dynamite", StringComparison.OrdinalIgnoreCase)) 
            {
                priority = "High";
            }

            var feedback = new FeedbackMessage
            {
                Sender = senderName,
                Category = category,
                FlaggedPlace = barangay,
                ContactNumber = localPhone, // Always save in local format (09...) so the frontend recognizes it!
                DateReceived = DateTime.Now.Date,
                TimeReceived = DateTime.Now.TimeOfDay,
                Status = "new",
                PriorityLevel = priority,
                Subject = $"SMS: {detectedCategory}",
                Message = messageText
            };

            db.FeedbackMessages.Add(feedback);

            // 4. Also log to SMS Logs for history
            var smsLog = new SMSLog
            {
                PhoneNumber = phoneNumber,
                // MessageType has a MaxLength of 50 in the database, so we must truncate it!
                MessageType = messageText.Length > 50 ? messageText.Substring(0, 50) : messageText,
                Status = "RECEIVED",
                TimestampReceived = DateTime.Now
            };
            db.SMSLogs.Add(smsLog);

            await db.SaveChangesAsync();
            _logger.LogInformation($"Incoming SMS Processed: {category} from {senderName}");

            // 5. Trigger Dashboard Update via SignalR 
            if (_hubContext != null)
            {
                await _hubContext.Clients.All.SendAsync("NewIncidentReported", newIncident.IncidentId);
            }
        }

        private string DetermineCategory(string text)
        {
            text = text.ToUpper();

            if (text.Contains("SOS") || text.Contains("HELP") || text.Contains("TABANG") || text.Contains("RESCUE") || text.Contains("EMERGENCY") || text.Contains("LUNOD") || text.Contains("TIKYAOB") || text.Contains("GUBA") || text.Contains("MAKINA") || text.Contains("ENGIN") || text.Contains("TULIS") || text.Contains("SAKLOLO"))
            {
                return "Emergency / Rescue";
            }
            else if (text.Contains("MEDICAL") || text.Contains("OSPITAL") || text.Contains("HOSPITAL") || text.Contains("SAKIT") || text.Contains("SAMAD") || text.Contains("DUGO") || text.Contains("GIATAKE"))
            {
                return "Medical Emergency";
            }
            else if (text.Contains("REPORT") || text.Contains("REKLAMO") || text.Contains("ILLEGAL") || text.Contains("DINAMITA") || text.Contains("DYNAMITE") || text.Contains("KURYENTE") || text.Contains("HILO") || text.Contains("BALING") || text.Contains("SUDLOD") || text.Contains("BADLONGON"))
            {
                return "Illegal Fishing";
            }
            else if (text.Contains("ACCIDENT") || text.Contains("AKSIDENTE") || text.Contains("DISGRASYA") || text.Contains("BANGGA") || text.Contains("SUNOG") || text.Contains("HAZARD"))
            {
                return "Accident / Hazard";
            }
            else if (text.Contains("WEATHER") || text.Contains("PANAHON") || text.Contains("BAGYO") || text.Contains("BALOD") || text.Contains("HANGIN") || text.Contains("ULAN") || text.Contains("INFO") || text.Contains("BALITA"))
            {
                return "Weather / Inquiry";
            }

            return "General Concern";
        }

        // ==========================================
        // 2. SENDING OUTBOUND TEXTS
        // ==========================================
        private async Task ProcessSmsQueueAsync()
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var pendingLogs = await db.SMSLogs
                .Where(s => s.Status == "PENDING")
                .OrderBy(s => s.SmsId)
                .Take(5)
                .ToListAsync();

            if (!pendingLogs.Any())
                return;

            foreach (var log in pendingLogs)
            {
                try
                {
                    string textToSend = log.MessageType;
                    
                    // Manually fetch the Announcement message if there is an AnnouncementId
                    if (log.AnnouncementId.HasValue) 
                    {
                        var announcement = await db.Announcements.FindAsync(log.AnnouncementId.Value);
                        if (announcement != null && !string.IsNullOrEmpty(announcement.Message))
                        {
                            textToSend = announcement.Message;
                        }
                    }
                    else if (TryParseReplyId(log.MessageType, out int replyId))
                    {
                        var reply = await db.FeedbackReplies.FindAsync(replyId);
                        if (reply != null && !string.IsNullOrEmpty(reply.ReplyMessage))
                        {
                            textToSend = reply.ReplyMessage;
                        }
                    }

                    // Prefix with "BANTAY DAGAT: " to act as a Sender ID workaround
                    if (!textToSend.StartsWith("BANTAY DAGAT:", StringComparison.OrdinalIgnoreCase))
                    {
                        textToSend = $"BANTAY DAGAT: {textToSend}";
                    }

                    if (textToSend.Length > 160)
                    {
                        textToSend = textToSend.Substring(0, 160);
                    }

                    // Fix: Set status to SENDING *before* we block, so DataReceived can find it!
                    log.Status = "SENDING";
                    log.TimestampReceived = DateTime.Now;
                    await SyncFeedbackReplyStatusAsync(db, log, "SENDING");
                    await db.SaveChangesAsync();

                    if (log.AnnouncementId.HasValue)
                    {
                        await BroadcastProgressAsync(db, log.AnnouncementId.Value);
                    }

                    bool success = await SendSmsViaArduinoAsync(log.PhoneNumber, textToSend);
                    
                    if (!success)
                    {
                        log.RetryCount++;
                        // Prevent duplicate spamming to recipient phones: mark FAILED instead of immediate loop
                        log.Status = "FAILED";
                        await SyncFeedbackReplyStatusAsync(db, log, "FAILED");
                        await db.SaveChangesAsync();
                        
                        if (log.AnnouncementId.HasValue)
                        {
                            await BroadcastProgressAsync(db, log.AnnouncementId.Value);
                        }
                    }
                    else if (_isMockMode)
                    {
                        // In Mock Mode there is no Arduino SerialPort_DataReceived "SENT:" callback, so finalize here
                        log.Status = "DELIVERED";
                        await SyncFeedbackReplyStatusAsync(db, log, "DELIVERED");
                        await db.SaveChangesAsync();

                        if (log.AnnouncementId.HasValue)
                        {
                            await BroadcastProgressAsync(db, log.AnnouncementId.Value);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Error sending SMS to {log.PhoneNumber}");
                    log.RetryCount++;
                    log.Status = "FAILED";
                    await SyncFeedbackReplyStatusAsync(db, log, "FAILED");
                    await db.SaveChangesAsync();
                }
            }
        }

        private async Task<bool> SendSmsViaArduinoAsync(string phoneNumber, string message)
        {
            if (_isMockMode || _serialPort == null || !_serialPort.IsOpen)
            {
                // Mock Mode: Pretend it sent successfully for development testing
                _logger.LogInformation($"[MOCK SMS OUT] To: {phoneNumber}, Message: {message}");
                return true; 
            }

            // Prevent two SMS commands from being sent at the same time
            await _sendLock.WaitAsync();
            try
            {
                // Sanitize phone number (remove spaces and dashes)
                string safePhone = phoneNumber.Replace(" ", "").Replace("-", "");

                // Encode newlines for our Arduino Gateway
                string encodedMessage = message.Replace("\n", "\\n");

                // Send command to Arduino using the COMMA syntax!
                string exactCommand = $"SEND,{safePhone},{encodedMessage}\n";
                _logger.LogInformation($"[SMS GATEWAY] Sending exactly: {exactCommand.Trim()}");

                // Set up a TCS so SerialPort_DataReceived can signal us when done
                _pendingSmsTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingSmsPhone = safePhone;

                // CRITICAL FIX: The Arduino UNO only has a 64-byte hardware serial buffer.
                // If we blast a 160-character string at once, it will overflow and truncate the message!
                // We must trickle-feed the string slowly so the Arduino has time to process it.
                foreach (char c in exactCommand)
                {
                    _serialPort.Write(c.ToString());
                    await Task.Delay(10); // 10ms per char = ~1.5 seconds for a full SMS
                }

                // Wait for SENT:/FAILED: from the Arduino (65s timeout matches the Arduino's 60s window)
                var completed = await Task.WhenAny(_pendingSmsTcs.Task, Task.Delay(65000));

                if (completed == _pendingSmsTcs.Task)
                {
                    return await _pendingSmsTcs.Task; // true = SENT, false = FAILED
                }
                else
                {
                    _logger.LogWarning($"[SMS GATEWAY] Timeout waiting for Arduino confirmation for {safePhone}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError($"Failed to write to serial port: {ex.Message}");
                return false;
            }
            finally
            {
                _pendingSmsTcs = null;
                _pendingSmsPhone = null;
                _sendLock.Release();
            }
        }

        // ==========================================
        // 3. SIM BALANCE / PROMO QUERY (AT+CUSD OR CARRIER SMS)
        // ==========================================
        public async Task<(bool Success, string Message)> CheckSimBalanceAsync(string method, string codeOrTarget)
        {
            if (_isMockMode || _serialPort == null || !_serialPort.IsOpen)
            {
                string offlineMsg = "Gateway Offline (Mock Mode) — Connect Arduino/SIM900 or check via GlobeOne / Smart App.";
                HardwareMonitor.SimBalanceText = offlineMsg;
                HardwareMonitor.LastBalanceCheckedAt = DateTime.Now;
                return (false, offlineMsg);
            }

            HardwareMonitor.IsCheckingBalance = true;
            await _sendLock.WaitAsync();
            try
            {
                _freshBalanceCheck = true;
                _pendingBalanceTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

                if (string.Equals(method, "sms", StringComparison.OrdinalIgnoreCase))
                {
                    // Send standard carrier SMS balance inquiry (e.g., BAL -> 222 for Globe/TM, ?1515 -> 214 for Smart/TNT)
                    string target = codeOrTarget == "smart_sms" ? "214" : "222";
                    string body = codeOrTarget == "smart_sms" ? "?1515" : "BAL";
                    string cmd = $"SEND,{target},{body}\n";
                    _logger.LogInformation($"[SMS GATEWAY] Sending carrier balance SMS inquiry: {cmd.Trim()}");
                    foreach (char c in cmd)
                    {
                        _serialPort.Write(c.ToString());
                        await Task.Delay(10);
                    }
                    // Wait up to 25 seconds for carrier SMS reply from 222/8080/214
                    var completed = await Task.WhenAny(_pendingBalanceTcs.Task, Task.Delay(25000));
                    if (completed == _pendingBalanceTcs.Task)
                    {
                        // Allow 2.5s for any Part 2 of a multi-part carrier SMS to arrive and append
                        await Task.Delay(2500);
                        return (true, HardwareMonitor.SimBalanceText);
                    }
                    return (false, "Inquiry sent to carrier (" + target + "). Reply may arrive shortly — refresh in a moment or check GlobeOne / Smart App.");
                }
                else
                {
                    // USSD AT+CUSD inquiry (e.g., *143# for Globe/TM, *123# for Smart/TNT)
                    string ussd = string.IsNullOrWhiteSpace(codeOrTarget) ? "*143#" : codeOrTarget.Trim();
                    string cmd = $"CHECKBAL,{ussd}\n";
                    _logger.LogInformation($"[SMS GATEWAY] Sending USSD balance command: {cmd.Trim()}");
                    foreach (char c in cmd)
                    {
                        _serialPort.Write(c.ToString());
                        await Task.Delay(10);
                    }

                    var completed = await Task.WhenAny(_pendingBalanceTcs.Task, Task.Delay(18000));
                    if (completed == _pendingBalanceTcs.Task)
                    {
                        string reply = await _pendingBalanceTcs.Task;
                        if (reply.StartsWith("ERR:"))
                        {
                            return (false, reply.Substring(4));
                        }
                        return (true, reply);
                    }
                    return (false, "No USSD response (ensure updated Arduino sketch is uploaded, or try SMS Balance Inquiry / GlobeOne / Smart App).");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during SIM balance check");
                return (false, $"Balance check failed: {ex.Message}");
            }
            finally
            {
                _pendingBalanceTcs = null;
                HardwareMonitor.IsCheckingBalance = false;
                _sendLock.Release();
            }
        }

        private async Task BroadcastProgressAsync(ApplicationDbContext db, int announcementId)
        {
            var logs = await db.SMSLogs.Where(s => s.AnnouncementId == announcementId).ToListAsync();
            int total = logs.Count;
            if (total == 0) return;

            int delivered = logs.Count(s => s.Status == "DELIVERED");
            int failed = logs.Count(s => s.Status == "FAILED");
            int pending = logs.Count(s => s.Status == "PENDING");
            int sending = logs.Count(s => s.Status == "SENDING");
            
            // Percentage of completely finished texts
            int percent = (int)Math.Round((double)(delivered + failed) / total * 100);
            
            if (percent == 100)
            {
                var announcement = await db.Announcements.FindAsync(announcementId);
                if (announcement != null && announcement.Status != "DELIVERED")
                {
                    announcement.Status = "DELIVERED";
                    await db.SaveChangesAsync();
                }
            }

            await _hubContext.Clients.Group($"Announcement_{announcementId}").SendAsync("ReceiveProgress", new
            {
                AnnouncementId = announcementId, Total = total, Delivered = delivered,
                Failed = failed, Pending = pending, Sending = sending, Percent = percent
            });
        }
    }
}
```

### Services/SmtpEmailSender.cs (52 lines)

```csharp
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Services
{
    public class SmtpEmailSender : IEmailSender
    {
        private readonly EmailSettings _emailSettings;
        private readonly ILogger<SmtpEmailSender> _logger;

        public SmtpEmailSender(IOptions<EmailSettings> emailSettings, ILogger<SmtpEmailSender> logger)
        {
            _emailSettings = emailSettings.Value;
            _logger = logger;
        }

        public async Task SendEmailAsync(string email, string subject, string htmlMessage)
        {
            try
            {
                using var client = new SmtpClient(_emailSettings.SmtpServer, _emailSettings.SmtpPort)
                {
                    Credentials = new NetworkCredential(_emailSettings.Username, _emailSettings.Password),
                    EnableSsl = true
                };

                var mailMessage = new MailMessage
                {
                    From = new MailAddress(_emailSettings.SenderEmail, _emailSettings.SenderName),
                    Subject = subject,
                    Body = htmlMessage,
                    IsBodyHtml = true
                };
                
                mailMessage.To.Add(email);

                await client.SendMailAsync(mailMessage);
                _logger.LogInformation("Successfully sent email to {Email}", email);
            }
            catch (System.Exception ex)
            {
                _logger.LogError(ex, "Failed to send email to {Email}", email);
                throw; // Rethrow to let the caller handle or log it further
            }
        }
    }
}
```

## 5. Real-Time SignalR Hubs (Hubs)

### Hubs/AdminChatHub.cs (196 lines)

```csharp
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Hubs
{
    public class OnlineAdminUser
    {
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public HashSet<string> ConnectionIds { get; } = new();
    }

    [Authorize(Roles = "SuperAdmin,BantayDagatAdmin,FisheriesAdmin")]
    public class AdminChatHub : Hub
    {
        private readonly ApplicationDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;

        // Tracks online users: key = UserId, value = OnlineAdminUser object
        private static readonly ConcurrentDictionary<string, OnlineAdminUser> OnlineUsers = new();

        public AdminChatHub(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _userManager = userManager;
        }

        public static List<object> GetActiveAdminsList()
        {
            return OnlineUsers.Values.Select(u => (object)new
            {
                userId = u.UserId,
                userName = u.UserName,
                role = u.Role
            }).ToList();
        }

        public override async Task OnConnectedAsync()
        {
            var user = await _userManager.GetUserAsync(Context.User);
            if (user != null)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var role = roles.FirstOrDefault() ?? "Admin";
                var displayName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : (user.UserName ?? "Admin");

                var adminInfo = OnlineUsers.GetOrAdd(user.Id, _ => new OnlineAdminUser
                {
                    UserId = user.Id,
                    UserName = displayName,
                    Role = role
                });

                bool isFirstConnection = false;
                lock (adminInfo.ConnectionIds)
                {
                    isFirstConnection = adminInfo.ConnectionIds.Count == 0;
                    adminInfo.ConnectionIds.Add(Context.ConnectionId);
                    adminInfo.UserName = displayName;
                    adminInfo.Role = role;
                }

                // Send the full list of currently online users to the connecting client
                var currentList = OnlineUsers.Values.Select(u => new
                {
                    userId = u.UserId,
                    userName = u.UserName,
                    role = u.Role
                }).ToList();

                await Clients.Caller.SendAsync("OnlineUsersList", currentList);

                // Broadcast to other admins that this user has joined
                if (isFirstConnection)
                {
                    await Clients.Others.SendAsync("UserOnline", user.Id, displayName, role);
                }
            }
            
            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            var user = await _userManager.GetUserAsync(Context.User);
            if (user != null)
            {
                if (OnlineUsers.TryGetValue(user.Id, out var adminInfo))
                {
                    bool isCompletelyOffline = false;
                    lock (adminInfo.ConnectionIds)
                    {
                        adminInfo.ConnectionIds.Remove(Context.ConnectionId);
                        if (adminInfo.ConnectionIds.Count == 0)
                        {
                            OnlineUsers.TryRemove(user.Id, out _);
                            isCompletelyOffline = true;
                        }
                    }

                    if (isCompletelyOffline)
                    {
                        await Clients.All.SendAsync("UserOffline", user.Id);
                    }
                }
            }

            await base.OnDisconnectedAsync(exception);
        }

        public async Task RequestOnlineUsers()
        {
            var currentList = OnlineUsers.Values.Select(u => new
            {
                userId = u.UserId,
                userName = u.UserName,
                role = u.Role
            }).ToList();

            await Clients.Caller.SendAsync("OnlineUsersList", currentList);
        }

        public async Task SendMessage(string messageContent, string messageType, int? resourceId = null, string resourceType = null, string resourceTitle = null)
        {
            var user = await _userManager.GetUserAsync(Context.User);
            if (user == null) return;

            var roles = await _userManager.GetRolesAsync(user);
            var role = roles.FirstOrDefault() ?? "Admin";
            var displayName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : (user.UserName ?? "Admin");

            var message = new AdminMessage
            {
                SenderAdminID = user.Id,
                SenderRole = role,
                MessageContent = messageContent ?? string.Empty,
                MessageType = string.IsNullOrWhiteSpace(messageType) ? "TEXT" : messageType,
                Timestamp = DateTime.UtcNow
            };

            _db.AdminMessages.Add(message);
            await _db.SaveChangesAsync();

            var attachmentsList = new List<object>();

            if (resourceId.HasValue && !string.IsNullOrEmpty(resourceType))
            {
                var attachment = new AdminMessageAttachment
                {
                    MessageID = message.MessageID,
                    ResourceID = resourceId.Value,
                    ResourceType = resourceType,
                    ResourceTitle = resourceTitle ?? string.Empty
                };
                _db.AdminMessageAttachments.Add(attachment);
                await _db.SaveChangesAsync();

                attachmentsList.Add(new {
                    ResourceType = attachment.ResourceType,
                    ResourceID = attachment.ResourceID,
                    ResourceTitle = attachment.ResourceTitle
                });
            }

            // Broadcast to all connected admins
            await Clients.All.SendAsync("ReceiveMessage", new 
            {
                id = message.MessageID,
                senderId = user.Id,
                senderName = displayName,
                senderRole = role,
                content = message.MessageContent,
                type = message.MessageType,
                timestamp = message.Timestamp.ToString("O"),
                attachments = attachmentsList
            });
        }

        public async Task SendTypingIndicator()
        {
            var user = await _userManager.GetUserAsync(Context.User);
            if (user != null)
            {
                var roles = await _userManager.GetRolesAsync(user);
                var displayName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : (user.UserName ?? "Admin");
                await Clients.Others.SendAsync("UserTyping", user.Id, displayName, roles.FirstOrDefault() ?? "Admin");
            }
        }
    }
}
```

### Hubs/SmsProgressHub.cs (19 lines)

```csharp
using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace ari_final_sa_capstone.Hubs
{
    public class SmsProgressHub : Hub
    {
        public async Task JoinAnnouncementGroup(string announcementId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"Announcement_{announcementId}");
        }
        
        public async Task LeaveAnnouncementGroup(string announcementId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Announcement_{announcementId}");
        }
    }
}
```

## 6. MVC & API Controllers (Controllers)

### Controllers/AccountController.cs (170 lines)

```csharp
using Microsoft.AspNetCore.Mvc;
using ari_final_sa_capstone.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;
using System.Linq;

namespace ari_final_sa_capstone.Controllers
{
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public class AccountController : Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ari_final_sa_capstone.Services.IEmailSender _emailSender;

        public AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, ari_final_sa_capstone.Services.IEmailSender emailSender)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _emailSender = emailSender;
        }

        [HttpGet]
        public IActionResult Login(string returnUrl = null)
        {
            if (User?.Identity?.IsAuthenticated == true)
                return RedirectToAction("Index", "Home");

            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model, string returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid)
                return View(model);

            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user != null)
            {
                // Force isPersistent to false so it requires login every time the browser is restarted.
                var result = await _signInManager.PasswordSignInAsync(user.UserName, model.Password, isPersistent: false, lockoutOnFailure: true);
                if (result.Succeeded)
                {
                    var roles = await _userManager.GetRolesAsync(user);
                    var role = roles.FirstOrDefault() ?? string.Empty;
                    HttpContext.Session.SetString("UserRole", role);
                    HttpContext.Session.SetString("UserName", user.FullName ?? user.Email);

                    if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                        return Redirect(returnUrl);

                    // If the signed in user is any of the admin roles, go to the admin dashboard.
                    if (role == "SuperAdmin" || role == "BantayDagatAdmin" || role == "FisheriesAdmin")
                    {
                        return RedirectToAction("Index", "AdminDashboard");
                    }

                    // Default: redirect to public overview
                    return RedirectToAction("Index", "Home");
                }
                if (result.IsLockedOut)
                {
                    ViewData["IsLockedOut"] = true;
                    return View(model);
                }
            }

            ModelState.AddModelError(string.Empty, "Invalid login attempt.");
            return View(model);
        }

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user == null || !(await _userManager.IsEmailConfirmedAsync(user)))
                {
                    // Don't reveal that the user does not exist or is not confirmed
                    // However, we don't have email confirmation in this app, so we bypass the IsEmailConfirmedAsync check
                }
                
                if (user != null) 
                {
                    var code = await _userManager.GeneratePasswordResetTokenAsync(user);
                    var callbackUrl = Url.Action("ResetPassword", "Account", new { userId = user.Id, code = code }, protocol: HttpContext.Request.Scheme);

                    await _emailSender.SendEmailAsync(
                        model.Email,
                        "Reset Password",
                        $"Please reset your password by clicking here: <a href='{callbackUrl}'>link</a>");
                }
                return RedirectToAction(nameof(ForgotPasswordConfirmation));
            }

            return View(model);
        }

        [HttpGet]
        public IActionResult ForgotPasswordConfirmation()
        {
            return View();
        }

        [HttpGet]
        public IActionResult ResetPassword(string code = null)
        {
            return code == null ? BadRequest("A code must be supplied for password reset.") : View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user == null)
            {
                // Don't reveal that the user does not exist
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
            if (result.Succeeded)
            {
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View(model);
        }

        [HttpGet]
        public IActionResult ResetPasswordConfirmation()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            HttpContext.Session.Remove("UserRole");
            HttpContext.Session.Remove("UserName");
            return RedirectToAction("Login", "Account");
        }
    }
}
```

### Controllers/AdminChatController.cs (209 lines)

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;
using ari_final_sa_capstone.Hubs;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace ari_final_sa_capstone.Controllers
{
    [Authorize(Roles = "SuperAdmin,BantayDagatAdmin,FisheriesAdmin")]
    [Route("api/[controller]")]
    [ApiController]
    public class AdminChatController : ControllerBase
    {
        private readonly ApplicationDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;

        public AdminChatController(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
        {
            _db = db;
            _userManager = userManager;
        }

        [HttpGet("currentUser")]
        public async Task<IActionResult> GetCurrentUser()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var roles = await _userManager.GetRolesAsync(user);
            return Ok(new
            {
                userId = user.Id,
                userName = !string.IsNullOrWhiteSpace(user.FullName) ? user.FullName : (user.UserName ?? "Admin"),
                role = roles.FirstOrDefault() ?? "Admin"
            });
        }

        [HttpGet("onlineUsers")]
        public IActionResult GetOnlineUsers()
        {
            var online = AdminChatHub.GetActiveAdminsList();
            return Ok(online);
        }

        [HttpGet("history")]
        public async Task<IActionResult> GetChatHistory([FromQuery] string query = "", [FromQuery] int take = 60)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var messagesQuery = _db.AdminMessages
                .Include(m => m.Sender)
                .Include(m => m.Attachments)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(query))
            {
                var q = query.Trim();
                messagesQuery = messagesQuery.Where(m => 
                    m.MessageContent.Contains(q) ||
                    (m.Sender != null && (m.Sender.FullName.Contains(q) || (m.Sender.UserName != null && m.Sender.UserName.Contains(q)))) ||
                    m.Attachments.Any(a => a.ResourceTitle.Contains(q)));
            }

            var messages = await messagesQuery
                .OrderByDescending(m => m.Timestamp)
                .Take(take)
                .Select(m => new
                {
                    id = m.MessageID,
                    senderId = m.SenderAdminID,
                    senderName = m.Sender != null && !string.IsNullOrEmpty(m.Sender.FullName) ? m.Sender.FullName : (m.Sender != null && m.Sender.UserName != null ? m.Sender.UserName : "Admin"),
                    senderRole = m.SenderRole,
                    content = m.MessageContent,
                    type = m.MessageType,
                    timestamp = m.Timestamp,
                    isRead = m.IsRead,
                    attachments = m.Attachments.Select(a => new { a.ResourceType, a.ResourceID, a.ResourceTitle })
                })
                .ToListAsync();

            // Return in chronological order (oldest first)
            messages.Reverse();
            
            return Ok(messages);
        }

        [HttpGet("unreadCount")]
        public async Task<IActionResult> GetUnreadCount()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var count = await _db.AdminMessages
                .Where(m => !m.IsRead && m.SenderAdminID != user.Id)
                .CountAsync();

            return Ok(new { count });
        }

        [HttpPost("markRead")]
        public async Task<IActionResult> MarkAsRead()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unreadMessages = await _db.AdminMessages
                .Where(m => !m.IsRead && m.SenderAdminID != user.Id)
                .ToListAsync();

            if (unreadMessages.Any())
            {
                var now = DateTime.UtcNow;
                foreach (var msg in unreadMessages)
                {
                    msg.IsRead = true;
                    msg.ReadTimestamp = now;
                }
                await _db.SaveChangesAsync();
            }

            return Ok(new { success = true });
        }

        [HttpGet("resources")]
        public async Task<IActionResult> GetResources([FromQuery] string type = "ALL", [FromQuery] string search = "")
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var resources = new List<object>();
            var s = (search ?? "").Trim().ToLower();

            if (type == "ALL" || type == "INCIDENT")
            {
                var incidentsQuery = _db.BlotterReports.AsQueryable();
                if (!string.IsNullOrEmpty(s))
                {
                    incidentsQuery = incidentsQuery.Where(b => b.IncidentType.Contains(s) || b.Location.Contains(s) || (b.ReportSource != null && b.ReportSource.Contains(s)));
                }

                var incidents = await incidentsQuery
                    .OrderByDescending(b => b.IncidentDate)
                    .Take(25)
                    .Select(b => new {
                        id = b.IncidentId.ToString(),
                        type = "INCIDENT",
                        title = $"Incident: {b.IncidentType} at {b.Location}",
                        body = b.ReportSource,
                        date = b.IncidentDate
                    })
                    .ToListAsync();
                resources.AddRange(incidents);
            }

            if (type == "ALL" || type == "ANNOUNCEMENT")
            {
                var announcementsQuery = _db.Announcements.AsQueryable();
                if (!string.IsNullOrEmpty(s))
                {
                    announcementsQuery = announcementsQuery.Where(a => (a.Title != null && a.Title.Contains(s)) || a.Message.Contains(s) || a.Category.Contains(s));
                }

                var announcements = await announcementsQuery
                    .OrderByDescending(a => a.Date)
                    .Take(25)
                    .Select(a => new {
                        id = a.Id.ToString(),
                        type = "ANNOUNCEMENT",
                        title = string.IsNullOrEmpty(a.Title) ? $"Announcement: {a.Category}" : $"Announcement: {a.Title}",
                        body = a.Message,
                        date = a.Date
                    })
                    .ToListAsync();
                resources.AddRange(announcements);
            }

            if (type == "ALL" || type == "FISHERFOLK")
            {
                var fisherfolksQuery = _db.FisherfolkRegistries.AsQueryable();
                if (!string.IsNullOrEmpty(s))
                {
                    fisherfolksQuery = fisherfolksQuery.Where(f => f.Fname.Contains(s) || f.Lname.Contains(s) || (f.Address != null && f.Address.Contains(s)) || (f.ContactNumber != null && f.ContactNumber.Contains(s)));
                }

                var fisherfolks = await fisherfolksQuery
                    .OrderByDescending(f => f.Id)
                    .Take(25)
                    .Select(f => new {
                        id = f.Id.ToString(),
                        type = "FISHERFOLK",
                        title = $"Fisherfolk: {f.Fname} {f.Lname}",
                        body = $"Address: {f.Address} | Contact: {f.ContactNumber}",
                        date = DateTime.UtcNow
                    })
                    .ToListAsync();
                resources.AddRange(fisherfolks);
            }

            return Ok(resources);
        }
    }
}
```

### Controllers/AdminDashboardController.cs (29 lines)

```csharp
using Microsoft.AspNetCore.Mvc;

namespace ari_final_sa_capstone.Controllers
{
    public class AdminDashboardController : Controller
    {
        // Keep Index as the single admin entrypoint (Overview)
        public IActionResult Index()
        {
            var role = HttpContext.Session.GetString("UserRole");
            if (string.IsNullOrEmpty(role) || (role != "SuperAdmin" && role != "BantayDagatAdmin" && role != "FisheriesAdmin"))
            {
                return RedirectToAction("Login", "Account");
            }

            ViewBag.Role = role;
            ViewBag.UserName = HttpContext.Session.GetString("UserName");

            if (role == "SuperAdmin")
            {
                return RedirectToAction("Index", "UserManagement");
            }

            // Explicitly render the Home/Index overview to keep only one Index (admin overview)
            return RedirectToAction("Index", "Home");
        }
    }
}
```

### Controllers/AnalyticsController.cs (106 lines)

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;

namespace ari_final_sa_capstone.Controllers
{
    public class AnalyticsController : Controller
    {
        private readonly ApplicationDbContext _context;

        public AnalyticsController(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> Dashboard()
        {
            var blotters = await _context.BlotterReports.ToListAsync();
            var totalIncidents = blotters.Count;
            var avgResponseTime = totalIncidents > 0 ? blotters.Average(b => b.ResponseTimeMinutes) : 0;
            var closedCases = blotters.Count(b => b.Status == "Closed" || b.Status == "Done");
            
            var smsLogs = await _context.SMSLogs.ToListAsync();
            var totalSmsSent = smsLogs.Count;
            var deliveredSms = smsLogs.Count(s => s.Status == "Delivered");
            var deliveryRate = totalSmsSent > 0 ? (double)deliveredSms / totalSmsSent * 100 : 0;

            var fisherfolk = await _context.FisherfolkRegistries.Where(f => f.RegistrationStatus != "Inactive").ToListAsync();
            var totalFisherfolk = fisherfolk.Count;
            
            var submissions = await _context.ReportSubmissions.ToListAsync();
            var activeUsers = submissions.Select(s => s.FisherfolkId).Distinct().Count();
            var adoptionRate = totalFisherfolk > 0 ? (double)activeUsers / totalFisherfolk * 100 : 0;

            ViewBag.TotalIncidents = totalIncidents;
            ViewBag.AvgResponseTime = Math.Round(avgResponseTime, 2);
            ViewBag.EnforcementRate = totalIncidents > 0 ? Math.Round((double)closedCases / totalIncidents * 100, 2) : 0;
            
            ViewBag.DeliveryRate = Math.Round(deliveryRate, 2);
            ViewBag.AdoptionRate = Math.Round(adoptionRate, 2);
            ViewBag.TotalFisherfolk = totalFisherfolk;

            // 1. Line Chart: Incidents Over Time
            var last12Months = Enumerable.Range(0, 12).Select(i => DateTime.Now.AddMonths(-11 + i)).ToList();
            var incidentsOverTime = last12Months.Select(m => new {
                Month = m.ToString("MMM yyyy"),
                Count = blotters.Count(b => b.IncidentDate.Year == m.Year && b.IncidentDate.Month == m.Month)
            }).ToList();
            
            ViewBag.TimeLabels = System.Text.Json.JsonSerializer.Serialize(incidentsOverTime.Select(x => x.Month));
            ViewBag.TimeData = System.Text.Json.JsonSerializer.Serialize(incidentsOverTime.Select(x => x.Count));

            // 2. Horizontal Bar: Incidents by Barangay (Location)
            var barangays = new[] { "Patao", "Guiwanon", "Sulangan", "Other" };
            var byBarangay = blotters.GroupBy(b => 
                barangays.Contains(b.Location) ? b.Location : "Other"
            ).Select(g => new { Barangay = g.Key, Count = g.Count() }).ToList();
            
            var bgyLabels = barangays.ToList();
            var bgyData = bgyLabels.Select(b => byBarangay.FirstOrDefault(x => x.Barangay == b)?.Count ?? 0).ToList();
            
            ViewBag.BarangayLabels = System.Text.Json.JsonSerializer.Serialize(bgyLabels);
            ViewBag.BarangayData = System.Text.Json.JsonSerializer.Serialize(bgyData);

            // 3. Radar Chart: Incident Types
            var incidentTypes = blotters.GroupBy(b => b.IncidentType)
                                        .Select(g => new { Type = g.Key, Count = g.Count() })
                                        .ToList();
            ViewBag.IncidentTypesLabels = System.Text.Json.JsonSerializer.Serialize(incidentTypes.Select(x => x.Type));
            ViewBag.IncidentTypesData = System.Text.Json.JsonSerializer.Serialize(incidentTypes.Select(x => x.Count));

            // 4. Doughnut Chart: Incidents by Status
            var incidentStatus = blotters.GroupBy(b => b.Status)
                                         .Select(g => new { Status = g.Key, Count = g.Count() })
                                         .ToList();
            ViewBag.IncidentStatusLabels = System.Text.Json.JsonSerializer.Serialize(incidentStatus.Select(x => x.Status));
            ViewBag.IncidentStatusData = System.Text.Json.JsonSerializer.Serialize(incidentStatus.Select(x => x.Count));

            return View();
        }

        public IActionResult SurveyEntry()
        {
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> SubmitSurvey(string Question, string ResultData)
        {
            // For MVP manual entry
            var survey = new Models.SurveyResponse
            {
                Question = Question,
                ResponseValue = ResultData,
                Timestamp = DateTime.Now
            };
            _context.SurveyResponses.Add(survey);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Dashboard));
        }
    }
}
```

### Controllers/AnnouncementApiController.cs (210 lines)

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;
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

            _context.Announcements.Remove(announcement);
            await _context.SaveChangesAsync();

            return Ok(new { success = true });
        }
    }
}
```

### Controllers/BlotterReportController.cs (383 lines)

```csharp
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Controllers
{
    public class BlotterReportController : Controller
    {
        private readonly ApplicationDbContext _context;

        public BlotterReportController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: BlotterReport
        public async Task<IActionResult> Index()
        {
            return View(await _context.BlotterReports.ToListAsync());
        }

        // GET: BlotterReport/Create
        public IActionResult Create()
        {
            return View();
        }

        // POST: BlotterReport/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("IncidentId,IncidentDate,IncidentType,Location,ReportSource,ActionsTaken,ResponseTimeMinutes,Outcome,Status,RelatedReportSubmissionId")] BlotterReport blotterReport)
        {
            if (ModelState.IsValid)
            {
                blotterReport.CreatedByAdmin = User.Identity?.Name ?? "Admin";
                _context.Add(blotterReport);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }
            return View(blotterReport);
        }

        // GET: BlotterReport/Details/5
        public IActionResult Details(int? id)
        {
            if (id == null)
            {
                return RedirectToAction(nameof(Index));
            }
            return RedirectToAction(nameof(Index), new { open_id = id });
        }

        // GET: BlotterReport/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var blotterReport = await _context.BlotterReports.FindAsync(id);
            if (blotterReport == null)
            {
                return NotFound();
            }

            if (!string.IsNullOrEmpty(blotterReport.ActionsTaken) && blotterReport.ActionsTaken.StartsWith("<!-- BLOTTER_PAPER_HTML -->"))
            {
                var raw = blotterReport.ActionsTaken.Substring("<!-- BLOTTER_PAPER_HTML -->".Length);
                var plain = System.Text.RegularExpressions.Regex.Replace(raw, "<.*?>", " ");
                plain = System.Net.WebUtility.HtmlDecode(plain);
                plain = System.Text.RegularExpressions.Regex.Replace(plain, @"\s+", " ").Trim();
                blotterReport.ActionsTaken = plain;
            }

            return View(blotterReport);
        }

        // POST: BlotterReport/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("IncidentId,IncidentDate,IncidentType,Location,ReportSource,ActionsTaken,ResponseTimeMinutes,Outcome,Status,RelatedReportSubmissionId")] BlotterReport blotterReport, string? markAsDone = null)
        {
            if (id != blotterReport.IncidentId)
            {
                return NotFound();
            }

            if (!string.IsNullOrEmpty(markAsDone) && markAsDone.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                blotterReport.Status = "Done";
                if (string.IsNullOrWhiteSpace(blotterReport.Outcome) || blotterReport.Outcome == "Pending")
                {
                    blotterReport.Outcome = "Resolved";
                }
            }

            if (ModelState.IsValid)
            {
                try
                {
                    _context.Update(blotterReport);
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!BlotterReportExists(blotterReport.IncidentId))
                    {
                        return NotFound();
                    }
                    else
                    {
                        throw;
                    }
                }
                return RedirectToAction(nameof(Index));
            }
            return View(blotterReport);
        }

        // POST: BlotterReport/UpdateStatus
        [HttpPost]
        public async Task<IActionResult> UpdateStatus([FromForm] int id, [FromForm] string status)
        {
            var blotter = await _context.BlotterReports.FindAsync(id);
            if (blotter == null)
            {
                return Json(new { success = false, message = "Blotter record not found." });
            }

            blotter.Status = string.IsNullOrWhiteSpace(status) ? "Done" : status;
            if (blotter.Status == "Done" || blotter.Status == "Closed")
            {
                if (string.IsNullOrWhiteSpace(blotter.Outcome) || blotter.Outcome == "Pending")
                {
                    blotter.Outcome = "Resolved";
                }
            }
            await _context.SaveChangesAsync();

            return Json(new { 
                success = true, 
                id = blotter.IncidentId, 
                status = blotter.Status, 
                outcome = blotter.Outcome, 
                message = $"Blotter #{blotter.IncidentId:D2} marked as {blotter.Status}!" 
            });
        }

        // GET: /BlotterReport/GetPaperContent?id=5&feedbackId=2
        [HttpGet]
        public async Task<IActionResult> GetPaperContent(int? id, int? feedbackId)
        {
            BlotterReport? blotter = null;

            if (id.HasValue && id.Value > 0)
            {
                blotter = await _context.BlotterReports.FindAsync(id.Value);
            }

            if (blotter == null && feedbackId.HasValue && feedbackId.Value > 0)
            {
                blotter = await _context.BlotterReports
                    .FirstOrDefaultAsync(b => b.RelatedReportSubmissionId == feedbackId.Value);
            }

            string? savedHtml = null;

            // 1. Check database ActionsTaken
            if (blotter != null && !string.IsNullOrEmpty(blotter.ActionsTaken) && blotter.ActionsTaken.StartsWith("<!-- BLOTTER_PAPER_HTML -->"))
            {
                savedHtml = blotter.ActionsTaken.Substring("<!-- BLOTTER_PAPER_HTML -->".Length);
            }

            // 2. Check file storage as backup
            if (string.IsNullOrEmpty(savedHtml))
            {
                var storageDir = Path.Combine(Directory.GetCurrentDirectory(), "Data", "BlotterPapers");
                if (blotter != null)
                {
                    var filePath = Path.Combine(storageDir, $"blotter_{blotter.IncidentId}.html");
                    if (System.IO.File.Exists(filePath))
                    {
                        savedHtml = await System.IO.File.ReadAllTextAsync(filePath);
                    }
                }
                if (string.IsNullOrEmpty(savedHtml) && feedbackId.HasValue && feedbackId.Value > 0)
                {
                    var filePath = Path.Combine(storageDir, $"feedback_{feedbackId.Value}.html");
                    if (System.IO.File.Exists(filePath))
                    {
                        savedHtml = await System.IO.File.ReadAllTextAsync(filePath);
                    }
                }
            }

            if (!string.IsNullOrEmpty(savedHtml))
            {
                return Json(new { 
                    success = true, 
                    html = savedHtml, 
                    incidentId = blotter?.IncidentId, 
                    status = blotter?.Status ?? "Open" 
                });
            }

            return Json(new { 
                success = false, 
                incidentId = blotter?.IncidentId, 
                status = blotter?.Status ?? "Open" 
            });
        }

        public class SaveBlotterPaperRequest
        {
            public int? IncidentId { get; set; }
            public int? RelatedReportSubmissionId { get; set; }
            public string? IncidentType { get; set; }
            public string? Location { get; set; }
            public string? ActionsTaken { get; set; }
            public string? Outcome { get; set; }
            public string? ReportSource { get; set; }
            public string? Status { get; set; }
            public string? PaperHtml { get; set; }
        }

        // POST: BlotterReport/SavePaper
        [HttpPost]
        public async Task<IActionResult> SavePaper([FromBody] SaveBlotterPaperRequest request)
        {
            if (request == null)
            {
                return BadRequest(new { success = false, message = "Invalid data." });
            }

            BlotterReport? blotter = null;
            string targetStatus = string.IsNullOrWhiteSpace(request.Status) ? "Done" : request.Status;

            if (request.IncidentId.HasValue && request.IncidentId.Value > 0)
            {
                blotter = await _context.BlotterReports.FindAsync(request.IncidentId.Value);
            }

            if (blotter == null && request.RelatedReportSubmissionId.HasValue && request.RelatedReportSubmissionId.Value > 0)
            {
                blotter = await _context.BlotterReports
                    .FirstOrDefaultAsync(b => b.RelatedReportSubmissionId == request.RelatedReportSubmissionId.Value);
            }

            if (blotter != null)
            {
                if (!string.IsNullOrWhiteSpace(request.IncidentType)) blotter.IncidentType = request.IncidentType;
                if (!string.IsNullOrWhiteSpace(request.Location)) blotter.Location = request.Location;
                if (!string.IsNullOrWhiteSpace(request.Outcome)) blotter.Outcome = request.Outcome;
                if (!string.IsNullOrWhiteSpace(request.ReportSource)) blotter.ReportSource = request.ReportSource;
                blotter.Status = targetStatus;

                if (!string.IsNullOrWhiteSpace(request.PaperHtml))
                {
                    blotter.ActionsTaken = $"<!-- BLOTTER_PAPER_HTML -->{request.PaperHtml}";
                }
                else if (!string.IsNullOrWhiteSpace(request.ActionsTaken))
                {
                    blotter.ActionsTaken = request.ActionsTaken;
                }
            }
            else
            {
                string actionsContent = !string.IsNullOrWhiteSpace(request.PaperHtml)
                    ? $"<!-- BLOTTER_PAPER_HTML -->{request.PaperHtml}"
                    : (!string.IsNullOrWhiteSpace(request.ActionsTaken) ? request.ActionsTaken : "Apprehended unauthorized vessel violating municipal fishing regulations.");

                blotter = new BlotterReport
                {
                    IncidentDate = DateTime.Now,
                    IncidentType = !string.IsNullOrWhiteSpace(request.IncidentType) ? request.IncidentType : "Maritime Incident",
                    Location = !string.IsNullOrWhiteSpace(request.Location) ? request.Location : "Bantayan Municipal Waters",
                    ReportSource = !string.IsNullOrWhiteSpace(request.ReportSource) ? request.ReportSource : "Bantay Dagat Sea Patrol Team",
                    ActionsTaken = actionsContent,
                    Outcome = !string.IsNullOrWhiteSpace(request.Outcome) ? request.Outcome : "Resolved / Done",
                    Status = targetStatus,
                    RelatedReportSubmissionId = request.RelatedReportSubmissionId,
                    CreatedByAdmin = User.Identity?.Name ?? "Admin"
                };
                _context.BlotterReports.Add(blotter);
            }

            if (request.RelatedReportSubmissionId.HasValue)
            {
                var feedback = await _context.FeedbackMessages.FindAsync(request.RelatedReportSubmissionId.Value);
                if (feedback != null && (feedback.Status == "new" || feedback.Status == "review" || feedback.Status == "pending"))
                {
                    feedback.Status = "resolved";
                    feedback.ActionedByAdmin = User.Identity?.Name ?? "Admin";
                }
            }

            await _context.SaveChangesAsync();

            // Persist full paper HTML to disk storage for cross-view synchronization
            if (!string.IsNullOrWhiteSpace(request.PaperHtml))
            {
                try
                {
                    var storageDir = Path.Combine(Directory.GetCurrentDirectory(), "Data", "BlotterPapers");
                    if (!Directory.Exists(storageDir)) Directory.CreateDirectory(storageDir);

                    var incidentFilePath = Path.Combine(storageDir, $"blotter_{blotter.IncidentId}.html");
                    await System.IO.File.WriteAllTextAsync(incidentFilePath, request.PaperHtml);

                    if (blotter.RelatedReportSubmissionId.HasValue)
                    {
                        var feedbackFilePath = Path.Combine(storageDir, $"feedback_{blotter.RelatedReportSubmissionId.Value}.html");
                        await System.IO.File.WriteAllTextAsync(feedbackFilePath, request.PaperHtml);
                    }
                }
                catch (Exception)
                {
                    // Fail silently, DB has it stored
                }
            }

            return Json(new
            {
                success = true,
                incidentId = blotter.IncidentId,
                status = blotter.Status,
                message = $"Blotter #{blotter.IncidentId:D2} successfully saved and synchronized!"
            });
        }

        // GET: BlotterReport/ExportDoneBlottersCsv
        [HttpGet]
        public async Task<IActionResult> ExportDoneBlottersCsv()
        {
            // Only export reports that were marked as Done or Closed
            var records = await _context.BlotterReports
                .Where(b => b.Status == "Done" || b.Status == "Closed")
                .OrderByDescending(b => b.IncidentDate)
                .ToListAsync();

            var sb = new StringBuilder();
            sb.AppendLine("\uFEFFFile No.,Date,Subject,Nature of Case,Time of Occurrence,Place of Occurrence,Report Source / Apprehended By,Facts & Actions Taken,Outcome & Disposition,Status");

            foreach (var b in records)
            {
                var fileNo = b.IncidentId.ToString("D2");
                var dateStr = b.IncidentDate.ToString("MMMM d, yyyy");
                var timeStr = b.IncidentDate.ToString("hh:mm tt");
                var subject = "Excerpt from the Municipal Bantay Dagat Blotter Report";
                var natureOfCase = $"Resolution #33 Ordinance #02 Series of 2020 Section 37 Article 8 ({b.IncidentType})";
                var place = b.Location;
                var source = b.ReportSource;
                var actions = b.ActionsTaken;
                var outcome = string.IsNullOrWhiteSpace(b.Outcome) ? "Resolved / Done" : b.Outcome;
                var status = b.Status;

                sb.AppendLine($"{CsvCell(fileNo)},{CsvCell(dateStr)},{CsvCell(subject)},{CsvCell(natureOfCase)},{CsvCell(timeStr)},{CsvCell(place)},{CsvCell(source)},{CsvCell(actions)},{CsvCell(outcome)},{CsvCell(status)}");
            }

            var fileName = $"BantayDagat_Blotter_Reports_Done_{DateTime.Now:yyyy-MM-dd}.csv";
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", fileName);
        }

        private static string CsvCell(string? value)
        {
            var safe = (value ?? "").Replace("\"", "\"\"");
            return $"\"{safe}\"";
        }

        private bool BlotterReportExists(int id)
        {
            return _context.BlotterReports.Any(e => e.IncidentId == id);
        }
    }
}
```

### Controllers/FeedbackApiController.cs (631 lines)

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Controllers
{
    [Route("api/feedback")]
    [ApiController]
    public class FeedbackApiController : ControllerBase
    {
        private readonly ApplicationDbContext _db;

        public FeedbackApiController(ApplicationDbContext db)
        {
            _db = db;
        }

        [AllowAnonymous]
        [HttpPost("simulate")]
        public async Task<IActionResult> GenerateMockFeedback()
        {
            var random = new Random();
            var senders = new[] { "Juan Dela Cruz", "Elpidio Reyes", "Rosa Aquino", "Unknown Sender" };

            var scenarios = new[]
            {
                new { Cat = "incident", Msg = "REPORT: Dynamite fishing spotted approx 2km east of Lipayran Island. Two large blue commercial vessels encroaching our municipal waters. Please send patrol immediately." },
                new { Cat = "sos", Msg = "SOS! Engine breakdown near Sulangan reef. Boat name 'Maria Rosa'. 3 crew members onboard. Waves are getting big and we are drifting. Need immediate rescue." },
                new { Cat = "complaint", Msg = "Sir, reporting a damaged artificial reef near Brgy Patao shoreline. Looks like it was hit by a large anchor last night. Please inspect." }
            };

            var selectedScenario = scenarios[random.Next(scenarios.Length)];

            string contactNumber = $"+639{random.Next(100000000, 999999999)}";
            var registeredNumbers = await _db.FisherfolkRegistries.Select(r => r.ContactNumber).ToListAsync();
            if (registeredNumbers.Any() && random.Next(100) < 50)
            {
                contactNumber = registeredNumbers[random.Next(registeredNumbers.Count)];
            }

            var isBlocked = await _db.BlockedNumbers.AnyAsync(b => b.PhoneNumber == contactNumber && (b.BlockedUntil == null || b.BlockedUntil > DateTime.UtcNow));
            if (isBlocked) return Ok(new { success = true, ignored = true }); // Silent drop

            var mock = new FeedbackMessage
            {
                Category = selectedScenario.Cat,
                Sender = senders[random.Next(senders.Length)],
                ContactNumber = contactNumber,
                DateReceived = DateTime.UtcNow.Date,
                TimeReceived = DateTime.UtcNow.TimeOfDay,
                Status = "new",
                PriorityLevel = AIHelper.DeterminePriority(selectedScenario.Msg),
                Subject = "Simulated Hardware SMS Report",
                Message = selectedScenario.Msg,
                FlaggedPlace = AIHelper.ExtractFlaggedPlace(selectedScenario.Msg)
            };

            _db.FeedbackMessages.Add(mock);
            await _db.SaveChangesAsync();

            return Ok(new { success = true });
        }

        // GET /api/feedback  — return all records as JSON
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var records = await _db.FeedbackMessages
                .Where(f => f.GroupId == null)
                .OrderByDescending(f => f.DateReceived)
                .ThenByDescending(f => f.TimeReceived)
                .ToListAsync();

            var registeredNumbers = await _db.FisherfolkRegistries.Select(r => r.ContactNumber).ToListAsync();
            var registeredSet = new HashSet<string>(registeredNumbers);

            var result = records.Select(f => new
            {
                id = f.Id,
                cat = f.Category,
                sender = f.Sender,
                contact = f.ContactNumber,
                priority = f.PriorityLevel,
                flaggedPlace = f.FlaggedPlace,
                time = f.DateReceived.ToString("yyyy-MM-dd") + " " +
                             f.TimeReceived.ToString(@"hh\:mm"),
                status = f.Status,
                subject = f.Subject,
                msg = f.Message,
                actionedByAdmin = f.ActionedByAdmin,
                isRegistered = registeredSet.Contains(f.ContactNumber)
            });

            return Ok(result);
        }

        // POST /api/feedback  — create a new record (or bulk seed from JS array)
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] List<FeedbackCreateDto> items)
        {
            if (items == null || items.Count == 0)
                return BadRequest("No items provided.");

            foreach (var dto in items)
            {
                // Parse date and time from the combined "yyyy-MM-dd HH:mm" string
                DateTime dateReceived = DateTime.UtcNow;
                TimeSpan timeReceived = TimeSpan.Zero;

                if (DateTime.TryParse(dto.Time, out var parsed))
                {
                    dateReceived = parsed.Date;
                    timeReceived = parsed.TimeOfDay;
                }

                var isBlocked = await _db.BlockedNumbers.AnyAsync(b => b.PhoneNumber == dto.Contact && (b.BlockedUntil == null || b.BlockedUntil > DateTime.UtcNow));
                if (isBlocked) continue; // Silent drop

                var record = new FeedbackMessage
                {
                    Category = dto.Cat ?? "info",
                    Sender = dto.Sender ?? "",
                    ContactNumber = dto.Contact ?? "",
                    PriorityLevel = AIHelper.DeterminePriority(dto.Msg),
                    FlaggedPlace = AIHelper.ExtractFlaggedPlace(dto.Msg),
                    DateReceived = dateReceived,
                    TimeReceived = timeReceived,
                    Status = dto.Status ?? "new",
                    Subject = dto.Subject ?? "",
                    Message = dto.Msg ?? ""
                };

                _db.FeedbackMessages.Add(record);
            }

            await _db.SaveChangesAsync();
            return Ok(new { saved = items.Count });
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var record = await _db.FeedbackMessages.FindAsync(id);
            if (record == null) return NotFound("Report not found.");

            // Check if registered
            var isRegistered = await _db.FisherfolkRegistries.AnyAsync(r => r.ContactNumber == record.ContactNumber);

            return Ok(new
            {
                id = record.Id,
                dateSent = record.DateReceived.ToString("yyyy-MM-dd") + "T" + record.TimeReceived.ToString(@"hh\:mm\:ss"),
                contact = record.ContactNumber,
                content = record.Message,
                status = record.Status,
                priority = record.PriorityLevel,
                isRegistered = isRegistered,
                actionedByAdmin = record.ActionedByAdmin,
                flaggedPlace = record.FlaggedPlace
            });
        }

        // GET /api/feedback/{id}/related  — get related reports using multi-factor matching
        [HttpGet("{id}/related")]
        public async Task<IActionResult> GetRelated(int id)
        {
            var target = await _db.FeedbackMessages.FindAsync(id);
            if (target == null) return NotFound();

            // Check unmerged reports within a +/- 2 day window
            var windowStart = target.DateReceived.AddDays(-2);
            var windowEnd = target.DateReceived.AddDays(2);

            var candidates = await _db.FeedbackMessages
                .Where(f => f.Id != id
                         && f.GroupId == null
                         && f.DateReceived >= windowStart
                         && f.DateReceived <= windowEnd)
                .OrderByDescending(f => f.DateReceived)
                .ThenByDescending(f => f.TimeReceived)
                .ToListAsync();

            bool targetHasPlace = !string.IsNullOrWhiteSpace(target.FlaggedPlace)
                && !target.FlaggedPlace.Contains("Unknown", StringComparison.OrdinalIgnoreCase);

            string targetPhone = NormalizePhone(target.ContactNumber);
            string targetText = $"{target.Subject} {target.Message}".ToLowerInvariant();
            var targetThemes = DetectIncidentThemes(targetText);
            var targetWords = ExtractSignificantWords(targetText);
            DateTime targetTimestamp = target.DateReceived.Date + target.TimeReceived;

            var matched = new List<object>();

            foreach (var f in candidates)
            {
                var reasons = new List<string>();
                string candText = $"{f.Subject} {f.Message}".ToLowerInvariant();
                DateTime candTimestamp = f.DateReceived.Date + f.TimeReceived;
                double hoursApart = Math.Abs((targetTimestamp - candTimestamp).TotalHours);

                // 1. Same known Barangay / Location
                if (targetHasPlace && string.Equals(f.FlaggedPlace, target.FlaggedPlace, StringComparison.OrdinalIgnoreCase))
                {
                    reasons.Add($"Same Location ({f.FlaggedPlace})");
                }

                // 2. Same Incident / Accident Keyword Theme within 24 hours
                var candThemes = DetectIncidentThemes(candText);
                var sharedThemes = targetThemes.Intersect(candThemes).ToList();
                if (sharedThemes.Any() && hoursApart <= 24)
                {
                    reasons.Add($"Same Incident ({string.Join(", ", sharedThemes)})");
                }

                // 3. Same Sender / Contact Number (follow-up report)
                string candPhone = NormalizePhone(f.ContactNumber);
                if (!string.IsNullOrEmpty(targetPhone) && targetPhone == candPhone)
                {
                    reasons.Add("Same Sender");
                }

                // 4. Concurrent SOS / Critical Emergency within 12 hours
                bool bothEmergency = (string.Equals(target.Category, "sos", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(target.PriorityLevel, "Critical", StringComparison.OrdinalIgnoreCase))
                                  && (string.Equals(f.Category, "sos", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(f.PriorityLevel, "Critical", StringComparison.OrdinalIgnoreCase));
                if (bothEmergency && hoursApart <= 12)
                {
                    reasons.Add("Concurrent Emergency / SOS");
                }

                // 5. Shared Specific Keywords (2+ meaningful words, e.g. boat name, landmark, gear)
                var candWords = ExtractSignificantWords(candText);
                var sharedWords = targetWords.Intersect(candWords).ToList();
                if (sharedWords.Count >= 2)
                {
                    reasons.Add($"Matching Details ({string.Join(", ", sharedWords.Take(3))})");
                }

                if (reasons.Any())
                {
                    matched.Add(new
                    {
                        id = f.Id,
                        cat = f.Category,
                        sender = f.Sender,
                        contact = f.ContactNumber,
                        priority = f.PriorityLevel,
                        flaggedPlace = f.FlaggedPlace,
                        time = f.DateReceived.ToString("yyyy-MM-dd") + " " + f.TimeReceived.ToString(@"hh\:mm"),
                        status = f.Status,
                        subject = f.Subject,
                        msg = f.Message,
                        matchReason = string.Join(" • ", reasons)
                    });
                }
            }

            return Ok(matched);
        }

        private static string NormalizePhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return "";
            string digits = new string(phone.Where(char.IsDigit).ToArray());
            if (digits.StartsWith("63") && digits.Length == 12) digits = "0" + digits.Substring(2);
            return digits;
        }

        private static HashSet<string> DetectIncidentThemes(string text)
        {
            var themes = new HashSet<string>();
            if (string.IsNullOrWhiteSpace(text)) return themes;

            if (ContainsAny(text, "dynamite", "dinamita", "illegal", "kuryente", "hilo", "cyanide", "compressor", "trawl", "hulbot", "liba-liba", "sudlod", "baling", "badlongon"))
                themes.Add("Illegal Fishing");

            if (ContainsAny(text, "accident", "aksidente", "disgrasya", "bangga", "collision", "crash", "hit", "nabangga"))
                themes.Add("Maritime Accident");

            if (ContainsAny(text, "capsize", "capsized", "tikyaob", "natumba", "lunod", "sinking", "sink", "missing", "nawala", "anod", "mayday", "rescue", "saklolo", "tabang"))
                themes.Add("Rescue / Capsized");

            if (ContainsAny(text, "engine", "makina", "guba", "nabuslot", "nasira", "stranded", "lutaw", "drift", "dehado", "motor"))
                themes.Add("Vessel / Engine Trouble");

            if (ContainsAny(text, "sunog", "fire", "burn", "nasunog", "smoke", "aso"))
                themes.Add("Fire / Explosion");

            if (ContainsAny(text, "medical", "hospital", "ospital", "samad", "dugo", "injured", "injury", "sakit", "giatake", "unconscious"))
                themes.Add("Medical Emergency");

            if (ContainsAny(text, "bagyo", "storm", "typhoon", "balod", "waves", "hangin", "oil spill", "hazard", "debris"))
                themes.Add("Weather / Sea Hazard");

            return themes;
        }

        private static bool ContainsAny(string text, params string[] keywords)
        {
            foreach (var kw in keywords)
            {
                if (text.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static HashSet<string> ExtractSignificantWords(string text)
        {
            var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "about", "after", "again", "bantay", "dagat", "from", "have", "here", "incident",
                "message", "near", "palihug", "please", "report", "reported", "sending", "thank",
                "thanks", "their", "there", "these", "this", "today", "urgent", "where", "with",
                "among", "ang", "duol", "kami", "kini", "mga", "namo", "nako", "need", "help",
                "general", "concern", "hardware", "sms"
            };

            var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text)) return words;

            var tokens = text.Split(new[] { ' ', '\t', '\r', '\n', ',', '.', '!', '?', ':', ';', '-', '/', '(', ')', '"', '\'' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var tok in tokens)
            {
                if (tok.Length >= 5 && !stopWords.Contains(tok) && tok.Any(char.IsLetter))
                {
                    words.Add(tok);
                }
            }
            return words;
        }

        // PATCH /api/feedback/{id}/status  — update status only
        [HttpPatch("{id}/status")]
        public async Task<IActionResult> UpdateStatus(int id, [FromBody] StatusUpdateDto dto)
        {
            var record = await _db.FeedbackMessages.FindAsync(id);
            if (record == null) return NotFound();

            record.Status = dto.Status ?? record.Status;
            record.ActionedByAdmin = User.Identity?.Name ?? "Admin";
            await _db.SaveChangesAsync();
            return Ok(new { id, status = record.Status, actionedByAdmin = record.ActionedByAdmin });
        }

        [HttpPost("bulk-resolve")]
        public async Task<IActionResult> BulkResolve([FromBody] List<int> ids)
        {
            if (ids == null || !ids.Any()) return BadRequest("No IDs provided.");

            var records = await _db.FeedbackMessages.Where(f => ids.Contains(f.Id)).ToListAsync();
            foreach (var record in records)
            {
                record.Status = "archived";
                record.ActionedByAdmin = User.Identity?.Name ?? "Admin";
            }
            await _db.SaveChangesAsync();
            return Ok(new { success = true, count = records.Count });
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var record = await _db.FeedbackMessages.FindAsync(id);
            if (record == null) return NotFound("Report not found.");

            _db.FeedbackMessages.Remove(record);
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        [HttpPost("{id}/merge")]
        public async Task<IActionResult> MergeGroup(int id, [FromBody] List<int> childIds)
        {
            var primary = await _db.FeedbackMessages.FindAsync(id);
            if (primary == null) return NotFound("Primary report not found.");

            if (childIds == null || !childIds.Any()) return BadRequest("No child IDs provided.");

            var children = await _db.FeedbackMessages.Where(f => childIds.Contains(f.Id) && f.Id != id).ToListAsync();
            
            foreach(var child in children)
            {
                child.GroupId = id;
                child.Status = "archived"; // hide them and consider them resolved through merge
                child.ActionedByAdmin = User.Identity?.Name ?? "Admin";
                
                // Append message to primary
                primary.Message += $"\n\n--- Additional Report from {child.ContactNumber} ---\n{child.Message}";
            }

            primary.ActionedByAdmin = User.Identity?.Name ?? "Admin";
            
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        [HttpPost("block")]
        public async Task<IActionResult> BlockNumber([FromBody] BlockRequestDto dto)
        {
            if (string.IsNullOrEmpty(dto.PhoneNumber)) return BadRequest("Phone number is required.");
            var block = await _db.BlockedNumbers.FirstOrDefaultAsync(b => b.PhoneNumber == dto.PhoneNumber);
            if (block == null)
            {
                block = new BlockedNumber { PhoneNumber = dto.PhoneNumber, BlockedAt = DateTime.UtcNow };
                _db.BlockedNumbers.Add(block);
            }
            block.Reason = dto.Reason ?? string.Empty;
            block.BlockedUntil = dto.DurationDays.HasValue && dto.DurationDays > 0 ? DateTime.UtcNow.AddDays(dto.DurationDays.Value) : (DateTime?)null;
            block.BlockedBy = User.Identity?.Name ?? "Admin";
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        [HttpPost("unblock")]
        public async Task<IActionResult> UnblockNumber([FromBody] UnblockRequestDto dto)
        {
            if (string.IsNullOrEmpty(dto.PhoneNumber)) return BadRequest();
            var block = await _db.BlockedNumbers.FirstOrDefaultAsync(b => b.PhoneNumber == dto.PhoneNumber);
            if (block != null)
            {
                _db.BlockedNumbers.Remove(block);
                await _db.SaveChangesAsync();
            }
            return Ok(new { success = true });
        }

        [HttpGet("blocked")]
        public async Task<IActionResult> GetBlockedNumbers()
        {
            var blocked = await _db.BlockedNumbers
                .OrderByDescending(b => b.BlockedAt)
                .ToListAsync();
            return Ok(blocked);
        }

        [HttpGet("replies/all")]
        public async Task<IActionResult> GetAllReplies()
        {
            var replies = await _db.FeedbackReplies
                .OrderByDescending(r => r.SentAt)
                .Take(300)
                .Select(r => new
                {
                    id = r.Id,
                    feedbackId = r.FeedbackId,
                    recipient = r.RecipientContact,
                    message = r.ReplyMessage,
                    sentBy = r.SentByAdmin ?? "Admin",
                    sentAt = r.SentAt.ToString("yyyy-MM-dd HH:mm"),
                    status = r.Status
                })
                .ToListAsync();

            return Ok(replies);
        }

        [HttpGet("{id}/replies")]
        public async Task<IActionResult> GetReplies(int id)
        {
            var replies = await _db.FeedbackReplies
                .Where(r => r.FeedbackId == id)
                .OrderByDescending(r => r.SentAt)
                .Select(r => new
                {
                    id = r.Id,
                    feedbackId = r.FeedbackId,
                    recipient = r.RecipientContact,
                    message = r.ReplyMessage,
                    sentBy = r.SentByAdmin ?? "Admin",
                    sentAt = r.SentAt.ToString("yyyy-MM-dd HH:mm"),
                    status = r.Status
                })
                .ToListAsync();

            return Ok(replies);
        }

        [HttpPost("{id}/reply")]
        public async Task<IActionResult> SendReply(int id, [FromBody] FeedbackReplyDto dto)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Message))
            {
                return BadRequest("Reply message cannot be empty.");
            }

            var report = await _db.FeedbackMessages.FindAsync(id);
            if (report == null)
            {
                return NotFound("Report not found.");
            }

            if (string.IsNullOrWhiteSpace(report.ContactNumber))
            {
                return BadRequest("Report has no recipient contact number.");
            }

            var adminName = User.Identity?.Name ?? "Admin";

            // Sanitize newlines and cap at 160 chars so the SIM900 GSM module accepts it
            string formattedMessage = dto.Message.Replace("\r", " ").Replace("\n", " ").Trim();
            if (formattedMessage.Length > 160)
            {
                formattedMessage = formattedMessage.Substring(0, 160);
            }

            string cleanPhone = report.ContactNumber.Replace(" ", "").Replace("-", "").Trim();

            var reply = new FeedbackReply
            {
                FeedbackId = id,
                RecipientContact = report.ContactNumber,
                ReplyMessage = formattedMessage,
                SentByAdmin = adminName,
                SentAt = DateTime.Now,
                Status = "PENDING"
            };

            _db.FeedbackReplies.Add(reply);
            await _db.SaveChangesAsync(); // Save first to generate reply.Id

            // Queue in SMSLogs with Status = "PENDING" so SmsBackgroundWorker transmits it via Arduino/SIM900
            var smsLog = new SMSLog
            {
                PhoneNumber = cleanPhone,
                MessageType = $"Reply #{reply.Id}",
                Status = "PENDING",
                TimestampSent = DateTime.Now,
                RetryCount = 0
            };
            _db.SMSLogs.Add(smsLog);

            await _db.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                reply = new
                {
                    id = reply.Id,
                    feedbackId = reply.FeedbackId,
                    recipient = reply.RecipientContact,
                    message = reply.ReplyMessage,
                    sentBy = reply.SentByAdmin,
                    sentAt = reply.SentAt.ToString("yyyy-MM-dd HH:mm"),
                    status = reply.Status
                }
            });
        }
    }

    public class FeedbackReplyDto
    {
        public string Message { get; set; } = string.Empty;
    }

    public class FeedbackCreateDto
    {
        public string? Cat { get; set; }
        public string? Sender { get; set; }
        public string? Contact { get; set; }
        public string? Brgy { get; set; }
        public string? Vessel { get; set; }
        public string? Time { get; set; }
        public string? Status { get; set; }
        public string? Subject { get; set; }
        public string? Msg { get; set; }
    }

    public class StatusUpdateDto
    {
        public string? Status { get; set; }
    }

    public class BlockRequestDto
    {
        public string PhoneNumber { get; set; } = string.Empty;
        public int? DurationDays { get; set; }
        public string? Reason { get; set; }
    }

    public class UnblockRequestDto
    {
        public string PhoneNumber { get; set; } = string.Empty;
    }

    public static partial class AIHelper
    {
        public static string DeterminePriority(string? msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return "Low";
            var m = msg.ToLower();

            // CRITICAL: Immediate threat to life, sinking, fire, injuries
            var criticalWords = new[] { 
                "tabang", "reskyu", "help", "mayday", "sos", "emergency", 
                "nalunod", "lunod", "bangga", "sunog", "nasunog", 
                "nawala", "patay", "pusil", "gipusil", "nasamdan" 
            };
            
            if (criticalWords.Any(w => m.Contains(w))) 
                return "Critical";

            // HIGH: Illegal fishing, environmental damage, severe violations
            var highWords = new[] { 
                "dinamita", "iligal", "illegal", "dynamite", "compressor", 
                "cyanide", "hilo", "kuryente", "bawal", "guba", 
                "naguba", "nakasulod", "trespassing", "intrusion", "pukot" 
            };
            
            if (highWords.Any(w => m.Contains(w))) 
                return "High";

            return "Low";
        }

        public static string ExtractFlaggedPlace(string? msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return "Unknown";
            var m = msg.ToLower();
            if (m.Contains("patao") || m.Contains("pataw")) return "Patao";
            if (m.Contains("sulangan") || m.Contains("sulangon")) return "Sulangan";
            if (m.Contains("guiwanon") || m.Contains("guiwanun") || m.Contains("giwanon")) return "Guiwanon";
            return "Unknown";
        }
    }
}
```

### Controllers/FisherfolkApiController.cs (140 lines)

```csharp
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ari_final_sa_capstone.Controllers
{
    [Route("api/fisherfolk")]
    [ApiController]
    public class FisherfolkApiController : ControllerBase
    {
        private readonly ApplicationDbContext _db;
        public FisherfolkApiController(ApplicationDbContext db) => _db = db;

        // GET api/fisherfolk
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var records = await _db.FisherfolkRegistries
                .Select(f => new {
                    id                 = f.Id,
                    completeName       = f.Fname + " " + (f.Mname ?? "") + " " + f.Lname,
                    address            = f.Address,
                    barangay           = f.Barangay,
                    birthdate          = f.Birthdate.ToString("yyyy-MM-dd"),
                    age                = f.Age,
                    gender             = f.Gender,
                    vesselType         = f.VesselType,
                    vesselName         = f.VesselName,
                    boatNumber         = f.BoatNumber,
                    permitNumber       = f.PermitNumber ?? "",
                    captureMethod      = f.CaptureMethod,
                    contactNumber      = f.ContactNumber,
                    registrationStatus = f.RegistrationStatus
                })
                .ToListAsync();

            return Ok(records);
        }

        // POST api/fisherfolk
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] FisherfolkDto dto)
        {
            if (dto == null) return BadRequest();

            // Split completeName into parts
            var nameParts = (dto.CompleteName ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var fname = nameParts.Length > 0 ? nameParts[0] : "-";
            var lname = nameParts.Length > 1 ? nameParts[^1] : "-";
            var mname = nameParts.Length > 2 ? string.Join(" ", nameParts[1..^1]) : null;

            var record = new FisherfolkRegistry
            {
                Fname             = fname,
                Lname             = lname,
                Mname             = mname,
                Address           = dto.Address ?? "",
                Barangay          = dto.Barangay ?? "",
                Birthdate         = DateTime.TryParse(dto.Birthdate, out var bd) ? bd : DateTime.MinValue,
                Age               = dto.Age,
                Gender            = dto.Gender ?? "",
                VesselType        = dto.VesselType ?? "",
                VesselName        = dto.VesselName ?? "",
                BoatNumber        = dto.BoatNumber ?? "",
                PermitNumber      = dto.PermitNumber,
                CaptureMethod     = dto.CaptureMethod ?? "",
                ContactNumber     = dto.ContactNumber ?? "",
                RegistrationStatus = dto.RegistrationStatus ?? "Active",
                RegCode           = dto.BoatNumber ?? Guid.NewGuid().ToString()[..8].ToUpper(),
                IsActive          = true
            };

            _db.FisherfolkRegistries.Add(record);
            await _db.SaveChangesAsync();
            return Ok(new { id = record.Id });
        }

        // PUT api/fisherfolk/{id}
        [HttpPut("{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] FisherfolkDto dto)
        {
            if (dto == null) return BadRequest();

            var record = await _db.FisherfolkRegistries.FindAsync(id);
            if (record == null) return NotFound();

            var nameParts = (dto.CompleteName ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            record.Fname = nameParts.Length > 0 ? nameParts[0] : "-";
            record.Lname = nameParts.Length > 1 ? nameParts[^1] : "-";
            record.Mname = nameParts.Length > 2 ? string.Join(" ", nameParts[1..^1]) : null;

            record.Address = dto.Address ?? "";
            record.Barangay = dto.Barangay ?? "";
            record.Birthdate = DateTime.TryParse(dto.Birthdate, out var bd) ? bd : DateTime.MinValue;
            record.Age = dto.Age;
            record.Gender = dto.Gender ?? "";
            record.VesselType = dto.VesselType ?? "";
            record.VesselName = dto.VesselName ?? "";
            record.BoatNumber = dto.BoatNumber ?? "";
            record.PermitNumber = dto.PermitNumber;
            record.CaptureMethod = dto.CaptureMethod ?? "";
            record.ContactNumber = dto.ContactNumber ?? "";
            record.RegistrationStatus = dto.RegistrationStatus ?? "Active";

            await _db.SaveChangesAsync();
            return Ok();
        }

        // DELETE api/fisherfolk/{id}
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var record = await _db.FisherfolkRegistries.FindAsync(id);
            if (record == null) return NotFound();
            _db.FisherfolkRegistries.Remove(record);
            await _db.SaveChangesAsync();
            return Ok();
        }
    }

    public class FisherfolkDto
    {
        public string? CompleteName       { get; set; }
        public string? Address            { get; set; }
        public string? Barangay           { get; set; }
        public string? Birthdate          { get; set; }
        public int     Age                { get; set; }
        public string? Gender             { get; set; }
        public string? VesselType         { get; set; }
        public string? VesselName         { get; set; }
        public string? BoatNumber         { get; set; }
        public string? PermitNumber       { get; set; }
        public string? CaptureMethod      { get; set; }
        public string? ContactNumber      { get; set; }
        public string? RegistrationStatus { get; set; }
    }
}
```

### Controllers/FisherfolkRecordsController.cs (15 lines)

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ari_final_sa_capstone.Controllers
{
    [Authorize(Roles = "FisheriesAdmin,SuperAdmin")]
    public class FisherfolkRecordsController : Controller
    {
        public IActionResult List()
        {
            return View("List");
        }
    }
}
```

### Controllers/HomeController.cs (387 lines)

```csharp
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
        var avgResponseTime = 0; // Not tracked in FeedbackMessages
        var closedCases = feedbacks.Count(f => f.Status.Equals("resolved", StringComparison.OrdinalIgnoreCase) || f.Status.Equals("closed", StringComparison.OrdinalIgnoreCase));
        
        var smsLogs = await _db.SMSLogs.ToListAsync();
        var totalSmsSent = smsLogs.Count;
        var deliveredSms = smsLogs.Count(s => s.Status == "DELIVERED");
        var deliveryRate = totalSmsSent > 0 ? (double)deliveredSms / totalSmsSent * 100 : 0;

        var totalFisherfolk = await _db.FisherfolkRegistries.CountAsync(f => f.RegistrationStatus != "Inactive");
        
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
        
        ViewBag.ResponseTimeTrend = 0;
        
        var cmEnforcement = cmIncidents > 0 ? ((double)cmFeedbacks.Count(f => f.Status.Equals("resolved", StringComparison.OrdinalIgnoreCase)) / cmIncidents) * 100 : 0;
        var lmEnforcement = lmIncidents > 0 ? ((double)lmFeedbacks.Count(f => f.Status.Equals("resolved", StringComparison.OrdinalIgnoreCase)) / lmIncidents) * 100 : 0;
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
```

### Controllers/PatrolReportsController.cs (15 lines)

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ari_final_sa_capstone.Controllers
{
    [Authorize(Roles = "BantayDagatAdmin,SuperAdmin")]
    public class PatrolReportsController : Controller
    {
        public IActionResult List()
        {
            return View("List");
        }
    }
}
```

### Controllers/SmsLogsApiController.cs (217 lines)

```csharp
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
```

### Controllers/SuperAdminController.cs (118 lines)

```csharp
using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Controllers
{
    public class SuperAdminController : Controller
    {
        private readonly ApplicationDbContext _context;

        public SuperAdminController(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<IActionResult> SystemDashboard()
        {
            ViewBag.TotalFisherfolk = await _context.FisherfolkRegistries.CountAsync(f => f.RegistrationStatus != "Inactive");
            ViewBag.TotalBlotters = await _context.BlotterReports.CountAsync();
            ViewBag.TotalSmsLogs = await _context.SMSLogs.CountAsync();
            ViewBag.TotalCommunityReports = await _context.ReportSubmissions.CountAsync();
            
            return View();
        }

        public IActionResult Settings()
        {
            // For MVP, just returning the view with mock settings
            return View();
        }

        public async Task<IActionResult> Monitoring()
        {
            var logs = await _context.SMSLogs
                .OrderByDescending(l => l.TimestampSent)
                .Take(50) // Limit for performance
                .ToListAsync();
                
            ViewBag.HardwareConnected = ari_final_sa_capstone.Services.HardwareMonitor.IsConnected;
            ViewBag.HardwareStatusMessage = ari_final_sa_capstone.Services.HardwareMonitor.StatusMessage;
            ViewBag.HardwareSignalStrength = ari_final_sa_capstone.Services.HardwareMonitor.SignalStrength;

            return View(logs);
        }



        public IActionResult DataExport()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> ExportBlottersCsv()
        {
            // Only export reports that were marked as Done or Closed
            var records = await _context.BlotterReports
                .Where(b => b.Status == "Done" || b.Status == "Closed")
                .OrderByDescending(b => b.IncidentDate)
                .ToListAsync();

            var sb = new StringBuilder();
            sb.AppendLine("\uFEFFFile No.,Date,Subject,Nature of Case,Time of Occurrence,Place of Occurrence,Report Source / Apprehended By,Facts & Actions Taken,Outcome & Disposition,Status");

            foreach (var b in records)
            {
                var fileNo = b.IncidentId.ToString("D2");
                var dateStr = b.IncidentDate.ToString("MMMM d, yyyy");
                var timeStr = b.IncidentDate.ToString("hh:mm tt");
                var subject = "Excerpt from the Municipal Bantay Dagat Blotter Report";
                var natureOfCase = $"Resolution #33 Ordinance #02 Series of 2020 Section 37 Article 8 ({b.IncidentType})";
                var place = b.Location;
                var source = b.ReportSource;
                var actions = b.ActionsTaken;
                var outcome = string.IsNullOrWhiteSpace(b.Outcome) ? "Resolved / Done" : b.Outcome;
                var status = b.Status;

                sb.AppendLine($"{CsvCell(fileNo)},{CsvCell(dateStr)},{CsvCell(subject)},{CsvCell(natureOfCase)},{CsvCell(timeStr)},{CsvCell(place)},{CsvCell(source)},{CsvCell(actions)},{CsvCell(outcome)},{CsvCell(status)}");
            }

            var fileName = $"BantayDagat_Blotter_Reports_Done_{DateTime.Now:yyyy-MM-dd}.csv";
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", fileName);
        }

        [HttpGet]
        public async Task<IActionResult> ExportSmsLogsCsv()
        {
            var records = await _context.SMSLogs
                .OrderByDescending(l => l.TimestampSent)
                .ToListAsync();

            var sb = new StringBuilder();
            sb.AppendLine("\uFEFFSMS ID,Type,Phone Number,Status,Date Sent,Date Received");

            foreach (var l in records)
            {
                var dateSent = l.TimestampSent.ToString("yyyy-MM-dd HH:mm:ss");
                var dateRec = l.TimestampReceived?.ToString("yyyy-MM-dd HH:mm:ss") ?? "N/A";
                sb.AppendLine($"{l.SmsId},{CsvCell(l.MessageType)},{CsvCell(l.PhoneNumber)},{CsvCell(l.Status)},{CsvCell(dateSent)},{CsvCell(dateRec)}");
            }

            var fileName = $"BantayDagat_SMSLogs_{DateTime.Now:yyyy-MM-dd}.csv";
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", fileName);
        }

        private static string CsvCell(string? value)
        {
            var safe = (value ?? "").Replace("\"", "\"\"");
            return $"\"{safe}\"";
        }
    }
}
```

### Controllers/UserManagementController.cs (280 lines)

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ari_final_sa_capstone.Data;
using ari_final_sa_capstone.Models;

namespace ari_final_sa_capstone.Controllers
{
    [Authorize(Roles = "SuperAdmin")]
    public class UserManagementController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ApplicationDbContext _db;

        public UserManagementController(
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ApplicationDbContext db)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _db = db;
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

            return View(viewModel);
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
                TempData["AuditEvent"] = $"Created admin account '{model.NewAdmin.FullName}' ({model.NewAdmin.Role})";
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
                string status = admin.IsActive ? "activated" : "deactivated";
                TempData["Success"] = $"Admin account '{admin.FullName}' has been {status}.";
                TempData["AuditEvent"] = $"{(admin.IsActive ? "Activated" : "Deactivated")} admin account '{admin.FullName}'";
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
                TempData["AuditEvent"] = $"Reset password for admin account '{admin.FullName}'";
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

            var result = await _userManager.DeleteAsync(admin);
            if (result.Succeeded)
            {
                TempData["Success"] = $"Admin account '{admin.FullName}' has been deleted.";
                TempData["AuditEvent"] = $"Deleted admin account '{admin.FullName}'";
            }
            else
            {
                TempData["Error"] = "Failed to delete administrator account.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
```

## 7. Razor Views (Views)

### Views/_ViewImports.cshtml (4 lines)

```html
@using ari_final_sa_capstone
@using ari_final_sa_capstone.Models
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
```

### Views/_ViewStart.cshtml (4 lines)

```html
@{
    Layout = "_Layout";
}
```

### Views/Account/AccessDenied.cshtml (8 lines)

```html
@{
    ViewData["Title"] = "Access Denied";
}

<h2>Access Denied</h2>
<p>You do not have permission to view this page.</p>
<a asp-controller="AdminDashboard" asp-action="Index">Back to Dashboard</a>
```

### Views/Account/ForgotPassword.cshtml (329 lines)

```html
@model ari_final_sa_capstone.Models.ForgotPasswordViewModel
@{
    Layout = null;
}

<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>Reset Password &middot; Bantay Dagat Maritime Portal</title>
    <link rel="preconnect" href="https://fonts.googleapis.com">
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
    <link href="https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&display=swap" rel="stylesheet">
    <link href="~/lib/bootstrap/dist/css/bootstrap.min.css" rel="stylesheet" />
    <style>
        :root {
            --primary-navy: #153966;
            --primary-navy-dark: #0f2747;
            --primary-blue: #1c5496;
            --primary-blue-hover: #133e70;
            --text-main: #1e293b;
            --text-secondary: #475569;
            --text-muted: #64748b;
            --input-border: #cbd5e1;
            --input-focus-border: #1c5496;
            --input-bg: #ffffff;
            --card-border: #e2e8f0;
            --page-bg: #f1f5f9;
        }

        * { box-sizing: border-box; }

        body {
            margin: 0;
            padding: 0;
            font-family: 'Inter', -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
            background-color: var(--page-bg);
            color: var(--text-main);
            min-height: 100vh;
            -webkit-font-smoothing: antialiased;
        }

        .split-container {
            display: flex;
            min-height: 100vh;
            width: 100%;
        }

        .left-panel {
            flex: 1.1;
            background: linear-gradient(180deg, rgba(15, 39, 71, 0.82) 0%, rgba(10, 25, 47, 0.90) 100%), url('/bantayan-townhall.jpg') center/cover no-repeat;
            color: #ffffff;
            padding: 56px 64px;
            display: flex;
            flex-direction: column;
            justify-content: space-between;
            border-right: 1px solid rgba(255, 255, 255, 0.08);
        }

        .left-panel-content { position: relative; z-index: 2; }

        .brand-badges {
            display: flex;
            align-items: center;
            gap: 14px;
            margin-bottom: 28px;
        }

        .brand-seal-img {
            width: 56px;
            height: 56px;
            border-radius: 50%;
            object-fit: cover;
            background: #ffffff;
            padding: 2px;
            border: 2px solid #ffffff;
        }

        .brand-meta-tag {
            font-size: 0.75rem;
            letter-spacing: 0.06em;
            text-transform: uppercase;
            font-weight: 600;
            color: #dbeafe;
            background-color: rgba(255, 255, 255, 0.12);
            padding: 4px 10px;
            border-radius: 4px;
            display: inline-block;
        }

        .left-panel h1 {
            font-size: 2.35rem;
            font-weight: 700;
            line-height: 1.2;
            letter-spacing: -0.01em;
            margin: 16px 0 12px 0;
            color: #ffffff;
        }

        .left-panel .lead-text {
            font-size: 0.98rem;
            line-height: 1.6;
            color: #cbd5e1;
            max-width: 440px;
        }

        .left-footer {
            padding-top: 24px;
            border-top: 1px solid rgba(255, 255, 255, 0.15);
            font-size: 0.8rem;
            color: #94a3b8;
        }

        .right-panel {
            flex: 1;
            display: flex;
            flex-direction: column;
            align-items: center;
            justify-content: center;
            padding: 48px 36px;
            background-color: #ffffff;
        }

        .login-card {
            width: 100%;
            max-width: 390px;
        }

        .mobile-brand-banner {
            display: none;
            text-align: center;
            margin-bottom: 24px;
        }

        .mobile-brand-banner img {
            width: 52px;
            height: 52px;
            border-radius: 50%;
            margin: 0 4px;
            border: 1px solid var(--card-border);
        }

        .login-header {
            margin-bottom: 28px;
        }

        .login-header h2 {
            font-size: 1.7rem;
            font-weight: 700;
            color: var(--text-main);
            margin: 0 0 8px 0;
            letter-spacing: -0.01em;
        }

        .login-header .subtitle {
            font-size: 0.9rem;
            color: var(--text-secondary);
            margin: 0;
            line-height: 1.5;
        }

        .form-group {
            margin-bottom: 20px;
        }

        .form-label {
            display: block;
            font-size: 0.84rem;
            font-weight: 600;
            color: #334155;
            margin-bottom: 6px;
        }

        .input-wrapper {
            position: relative;
            display: flex;
            align-items: center;
        }

        .input-icon {
            position: absolute;
            left: 14px;
            color: #64748b;
            pointer-events: none;
        }

        .custom-input {
            width: 100%;
            height: 46px;
            padding: 10px 14px 10px 42px;
            font-size: 0.94rem;
            font-family: inherit;
            color: var(--text-main);
            background-color: var(--input-bg);
            border: 1.5px solid var(--input-border);
            border-radius: 8px;
            transition: border-color 0.15s ease;
        }

        .custom-input:focus {
            border-color: var(--input-focus-border);
            box-shadow: 0 0 0 3px rgba(28, 84, 150, 0.12);
            outline: none;
        }

        .btn-submit {
            width: 100%;
            height: 46px;
            background-color: var(--primary-blue);
            color: #ffffff;
            border: none;
            border-radius: 8px;
            font-size: 0.95rem;
            font-weight: 600;
            cursor: pointer;
            transition: background-color 0.15s ease;
            margin-top: 20px;
        }

        .btn-submit:hover {
            background-color: var(--primary-blue-hover);
        }

        .back-link {
            display: block;
            text-align: center;
            margin-top: 20px;
            font-size: 0.86rem;
            color: var(--text-muted);
        }

        .back-link a {
            color: var(--primary-blue);
            text-decoration: none;
            font-weight: 600;
        }

        .back-link a:hover {
            text-decoration: underline;
        }

        @@media (max-width: 768px) {
            .left-panel { display: none; }
            .mobile-brand-banner { display: block; }
            .right-panel {
                padding: 40px 20px;
                min-height: 100vh;
                background-color: var(--page-bg);
            }
            .login-card {
                background-color: #ffffff;
                padding: 32px 24px;
                border-radius: 12px;
                border: 1px solid var(--card-border);
                box-shadow: 0 4px 6px -1px rgba(0, 0, 0, 0.05);
            }
            .login-header { text-align: center; }
        }
    </style>
</head>
<body>
    <div class="split-container">
        <aside class="left-panel">
            <div class="left-panel-content">
                <div class="brand-badges">
                    <img src="~/logo-bantayan.jpg" alt="Municipality of Bantayan Seal" class="brand-seal-img" />
                    <img src="~/logo-bantaydagat.jpg" alt="Bantay Dagat Emblem" class="brand-seal-img" />
                    <span class="brand-meta-tag">Account Security</span>
                </div>

                <h1>Account<br />Recovery</h1>
                <p class="lead-text">
                    Enter your registered personnel email address and we'll dispatch a secure password reset link to regain access to the portal.
                </p>
            </div>

            <div class="left-footer">
                &copy; @DateTime.Now.Year Municipality of Bantayan, Cebu &middot; Fisheries Monitoring System
            </div>
        </aside>

        <main class="right-panel">
            <div class="login-card">
                <div class="mobile-brand-banner">
                    <img src="~/logo-bantayan.jpg" alt="Municipality of Bantayan Seal" />
                    <img src="~/logo-bantaydagat.jpg" alt="Bantay Dagat Emblem" />
                </div>

                <div class="login-header">
                    <h2>Reset Password</h2>
                    <p class="subtitle">Please provide your authorized account email below.</p>
                </div>

                @if (!ViewData.ModelState.IsValid)
                {
                    <div class="alert alert-danger py-2 small mb-3">
                        <div asp-validation-summary="All"></div>
                    </div>
                }

                <form asp-controller="Account" asp-action="ForgotPassword" method="post">
                    @Html.AntiForgeryToken()

                    <div class="form-group">
                        <label asp-for="Email" class="form-label">Email Address</label>
                        <div class="input-wrapper">
                            <span class="input-icon">
                                <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                                    <path d="M4 4h16c1.1 0 2 .9 2 2v12c0 1.1-.9 2-2 2H4c-1.1 0-2-.9-2-2V6c0-1.1.9-2 2-2z"></path>
                                    <polyline points="22,6 12,13 2,6"></polyline>
                                </svg>
                            </span>
                            <input asp-for="Email" class="custom-input" placeholder="e.g. officer@bantayan.gov.ph" autofocus required />
                        </div>
                        <span asp-validation-for="Email" class="text-danger small mt-1 d-block"></span>
                    </div>

                    <button type="submit" class="btn-submit">Send Reset Link</button>
                </form>

                <div class="back-link">
                    Remembered your password? <a href="@Url.Action("Login", "Account")">Back to Sign In</a>
                </div>
            </div>
        </main>
    </div>
</body>
</html>
```

### Views/Account/ForgotPasswordConfirmation.cshtml (48 lines)

```html
@{
    Layout = null;
}

<!DOCTYPE html>
<html>
<head>
    <meta charset="utf-8" />
    <title>Email Sent - Fisheries Monitoring System</title>
    <link href="~/lib/bootstrap/dist/css/bootstrap.min.css" rel="stylesheet" />
    <style>
        body { margin: 0; font-family: 'Segoe UI', sans-serif; }
        .split-container { display: flex; min-height: 100vh; }
        .left-panel { flex: 1; background: linear-gradient(135deg, #1e3a8a, #2563eb); color: white; padding: 60px 50px; display: flex; flex-direction: column; justify-content: space-between; }
        .left-panel .logo-icon { font-size: 40px; margin-bottom: 40px; }
        .left-panel h1 { font-size: 42px; font-weight: 800; line-height: 1.2; }
        .left-panel p { font-size: 15px; opacity: 0.9; margin-top: 20px; max-width: 380px; }
        .left-panel .footer-text { font-size: 13px; opacity: 0.7; }
        .right-panel { flex: 1; display: flex; align-items: center; justify-content: center; padding: 40px; }
        .login-box { width: 100%; max-width: 380px; text-align: center; }
        .login-box h2 { font-weight: 800; font-size: 28px; margin-bottom: 8px; }
        .login-box .subtitle { color: #6b7280; font-size: 14px; margin-bottom: 30px; }
        .btn-login { background: #111827; color: white; border-radius: 8px; padding: 12px; font-weight: 600; width: 100%; margin-top: 20px; display: inline-block; text-decoration: none; }
        .btn-login:hover { background: #1f2937; color: white; }
    </style>
</head>
<body>
    <div class="split-container">
        <div class="left-panel">
            <div>
                <div class="logo-icon">🐟</div>
                <h1>Check<br />Your Email</h1>
                <p>We've sent you instructions on how to reset your password.</p>
            </div>
            <div class="footer-text">© 2026 Fisheries Monitoring System. All rights reserved.</div>
        </div>

        <div class="right-panel">
            <div class="login-box">
                <h2>Email Sent!</h2>
                <p class="subtitle">If an account exists with that email, a password reset link has been sent.</p>
                <a href="@Url.Action("Login", "Account")" class="btn btn-login">Return to Login</a>
            </div>
        </div>
    </div>
</body>
</html>
```

### Views/Account/Login.cshtml (662 lines)

```html
@model ari_final_sa_capstone.Models.LoginViewModel
@{
    Layout = null;
    var returnUrl = ViewData["ReturnUrl"] as string;
}

<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>Login &middot; Bantay Dagat Maritime Portal</title>
    <link rel="preconnect" href="https://fonts.googleapis.com">
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
    <link href="https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&display=swap" rel="stylesheet">
    <link href="~/lib/bootstrap/dist/css/bootstrap.min.css" rel="stylesheet" />
    <style>
        :root {
            /* Authentic Municipal & Maritime Palette (No AI-neon/glow effects) */
            --primary-navy: #153966;
            --primary-navy-dark: #0f2747;
            --primary-blue: #1c5496;
            --primary-blue-hover: #133e70;
            --text-main: #1e293b;
            --text-secondary: #475569;
            --text-muted: #64748b;
            --input-border: #cbd5e1;
            --input-focus-border: #1c5496;
            --input-bg: #ffffff;
            --card-border: #e2e8f0;
            --page-bg: #f1f5f9;
        }

        * {
            box-sizing: border-box;
        }

        body {
            margin: 0;
            padding: 0;
            font-family: 'Inter', -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
            background-color: var(--page-bg);
            color: var(--text-main);
            min-height: 100vh;
            -webkit-font-smoothing: antialiased;
        }

        .split-container {
            display: flex;
            min-height: 100vh;
            width: 100%;
        }

        /* ─── LEFT BRANDING PANEL (Town Hall Background with Navy Overlay) ─── */
        .left-panel {
            flex: 1.5;
            background: linear-gradient(180deg, rgba(15, 39, 71, 0.78) 0%, rgba(10, 25, 47, 0.88) 100%), url('/bantayan-townhall.jpg?v=2') center/cover no-repeat;
            color: #ffffff;
            padding: 60px 64px;
            display: flex;
            flex-direction: column;
            justify-content: space-between;
            position: relative;
            border-right: 1px solid rgba(255, 255, 255, 0.08);
        }

        .left-panel-content {
            position: relative;
            z-index: 2;
            max-width: 580px;
        }

        .brand-badges {
            display: flex;
            align-items: center;
            gap: 14px;
            margin-bottom: 28px;
        }

        .brand-seal-img {
            width: 56px;
            height: 56px;
            border-radius: 50%;
            object-fit: cover;
            background: #ffffff;
            padding: 2px;
            border: 2px solid #ffffff;
        }

        .brand-meta-tag {
            font-size: 0.75rem;
            letter-spacing: 0.06em;
            text-transform: uppercase;
            font-weight: 600;
            color: #dbeafe;
            background-color: rgba(255, 255, 255, 0.12);
            padding: 4px 10px;
            border-radius: 4px;
            display: inline-block;
        }

        .left-panel h1 {
            font-size: 2.35rem;
            font-weight: 700;
            line-height: 1.2;
            letter-spacing: -0.01em;
            margin: 16px 0 12px 0;
            color: #ffffff;
        }

        .left-panel .lead-text {
            font-size: 0.98rem;
            line-height: 1.6;
            color: #cbd5e1;
            max-width: 500px;
            margin: 14px 0 0 0;
        }

        .feature-list {
            list-style: none;
            padding: 0;
            margin: 0 0 32px 0;
            max-width: 460px;
        }

        .feature-item {
            display: flex;
            align-items: flex-start;
            gap: 12px;
            margin-bottom: 16px;
            font-size: 0.9rem;
            color: #f1f5f9;
            line-height: 1.45;
        }

        .feature-icon-bullet {
            width: 6px;
            height: 6px;
            border-radius: 50%;
            background-color: #60a5fa;
            flex-shrink: 0;
            margin-top: 8px;
        }

        .left-footer {
            padding-top: 24px;
            border-top: 1px solid rgba(255, 255, 255, 0.15);
            font-size: 0.8rem;
            color: #94a3b8;
            display: flex;
            justify-content: space-between;
            align-items: center;
            flex-wrap: wrap;
            gap: 12px;
        }

        /* ─── RIGHT LOGIN PANEL (Clean, High-Readability Form) ─── */
        .right-panel {
            flex: 0 0 38%;
            min-width: 360px;
            display: flex;
            flex-direction: column;
            align-items: center;
            justify-content: center;
            padding: 48px 36px;
            background-color: #ffffff;
        }

        .login-card {
            width: 100%;
            max-width: 360px;
        }

        .mobile-brand-banner {
            display: none;
            text-align: center;
            margin-bottom: 24px;
        }

        .mobile-brand-banner img {
            width: 52px;
            height: 52px;
            border-radius: 50%;
            margin: 0 4px;
            border: 1px solid var(--card-border);
        }

        .login-header {
            margin-bottom: 28px;
        }

        .login-header h2 {
            font-size: 1.7rem;
            font-weight: 700;
            color: var(--text-main);
            margin: 0 0 8px 0;
            letter-spacing: -0.01em;
        }

        .login-header .subtitle {
            font-size: 0.9rem;
            color: var(--text-secondary);
            margin: 0;
            line-height: 1.5;
        }

        /* Form Controls */
        .form-group {
            margin-bottom: 20px;
        }

        .form-label {
            display: block;
            font-size: 0.84rem;
            font-weight: 600;
            color: #334155;
            margin-bottom: 6px;
        }

        .input-wrapper {
            position: relative;
            display: flex;
            align-items: center;
        }

        .input-icon {
            position: absolute;
            left: 14px;
            color: #64748b;
            pointer-events: none;
            display: flex;
            align-items: center;
            justify-content: center;
        }

        .custom-input {
            width: 100%;
            height: 46px;
            padding: 10px 14px 10px 42px;
            font-size: 0.94rem;
            font-family: inherit;
            color: var(--text-main);
            background-color: var(--input-bg);
            border: 1.5px solid var(--input-border);
            border-radius: 8px;
            transition: border-color 0.15s ease, box-shadow 0.15s ease;
        }

        .custom-input:focus {
            border-color: var(--input-focus-border);
            box-shadow: 0 0 0 3px rgba(28, 84, 150, 0.12);
            outline: none;
        }

        .custom-input::placeholder {
            color: #94a3b8;
            font-size: 0.88rem;
        }

        /* Password toggle button */
        .btn-toggle-password {
            position: absolute;
            right: 10px;
            background: none;
            border: none;
            padding: 6px;
            cursor: pointer;
            color: #64748b;
            display: flex;
            align-items: center;
            justify-content: center;
            border-radius: 4px;
        }

        .btn-toggle-password:hover {
            color: #1e293b;
        }

        .caps-lock-warning {
            display: none;
            font-size: 0.78rem;
            color: #b45309;
            margin-top: 5px;
            font-weight: 500;
            align-items: center;
            gap: 4px;
        }

        /* Alert - Invalid credentials (red) */
        .login-alert {
            background-color: #fef2f2;
            border: 1px solid #fee2e2;
            color: #991b1b;
            padding: 10px 14px;
            border-radius: 6px;
            font-size: 0.86rem;
            margin-bottom: 20px;
            display: flex;
            align-items: flex-start;
            gap: 10px;
        }

        .login-alert ul {
            margin: 0;
            padding-left: 18px;
        }

        /* Alert - Account locked out (amber) */
        .login-alert-lockout {
            background-color: #fffbeb;
            border: 1.5px solid #fcd34d;
            color: #92400e;
            padding: 14px 16px;
            border-radius: 8px;
            font-size: 0.87rem;
            margin-bottom: 20px;
            display: flex;
            align-items: flex-start;
            gap: 12px;
        }

        .login-alert-lockout .lockout-title {
            font-weight: 700;
            font-size: 0.9rem;
            margin-bottom: 3px;
            color: #78350f;
        }

        .login-alert-lockout .lockout-countdown {
            font-weight: 600;
            color: #b45309;
            font-variant-numeric: tabular-nums;
        }

        /* Solid, Official Submit Button */
        .btn-submit {
            width: 100%;
            height: 46px;
            background-color: var(--primary-blue);
            color: #ffffff;
            border: none;
            border-radius: 8px;
            font-size: 0.95rem;
            font-weight: 600;
            cursor: pointer;
            transition: background-color 0.15s ease;
            display: flex;
            align-items: center;
            justify-content: center;
            gap: 8px;
            margin-top: 24px;
        }

        .btn-submit:hover {
            background-color: var(--primary-blue-hover);
            color: #ffffff;
        }

        .btn-submit:active {
            background-color: var(--primary-navy);
        }

        /* Aux Row / Forgot Password */
        .form-aux-row {
            display: flex;
            align-items: center;
            justify-content: space-between;
            margin-top: 12px;
            font-size: 0.84rem;
        }

        .forgot-link {
            color: var(--primary-blue);
            text-decoration: none;
            font-weight: 500;
        }

        .forgot-link:hover {
            color: var(--primary-navy-dark);
            text-decoration: underline;
        }

        /* Disclaimer footer */
        .legal-notice {
            margin-top: 32px;
            padding-top: 18px;
            border-top: 1px solid #e2e8f0;
            text-align: center;
            font-size: 0.76rem;
            color: var(--text-muted);
            line-height: 1.5;
        }

        .security-badge {
            display: inline-flex;
            align-items: center;
            gap: 5px;
            color: #475569;
            font-weight: 600;
            margin-bottom: 4px;
        }

        /* Responsive Breakpoints */
        @@media (max-width: 960px) {
            .left-panel {
                flex: 1;
                padding: 40px 32px;
            }
            .left-panel h1 {
                font-size: 2rem;
            }
            .right-panel {
                flex: 1;
                min-width: 320px;
                padding: 40px 24px;
            }
        }

        @@media (max-width: 768px) {
            .left-panel {
                display: none;
            }
            .right-panel {
                padding: 40px 20px;
                min-height: 100vh;
                justify-content: center;
                background-color: var(--page-bg);
            }
            .login-card {
                background-color: #ffffff;
                padding: 32px 24px;
                border-radius: 12px;
                border: 1px solid var(--card-border);
                box-shadow: 0 4px 6px -1px rgba(0, 0, 0, 0.05);
            }
            .mobile-brand-banner {
                display: block;
            }
            .login-header {
                text-align: center;
            }
            .login-header h2 {
                font-size: 1.55rem;
            }
        }
    </style>
</head>
<body>
    <div class="split-container">
        <!-- ─── LEFT BRANDING PANEL ─────────────────────────────────── -->
        <aside class="left-panel">
            <div class="left-panel-content">
                <div class="brand-badges">
                    <img src="~/logo-bantayan.jpg" alt="Municipality of Bantayan Seal" class="brand-seal-img" />
                    <img src="~/logo-bantaydagat.jpg" alt="Bantay Dagat Emblem" class="brand-seal-img" />
                    <span class="brand-meta-tag">LGU Bantayan &middot; MAO</span>
                </div>

                <h1>Bantay Dagat<br />Operations Portal</h1>
                <p class="lead-text">
                    Centralized operations portal for SMS fishery advisories, emergency SOS reporting, and automated maritime blotter records.
                </p>
            </div>

            <div class="left-footer">
                <span>&copy; @DateTime.Now.Year Municipality of Bantayan, Cebu</span>
                <span>Authorized Staff Access</span>
            </div>
        </aside>

        <!-- ─── RIGHT LOGIN PANEL ──────────────────────────────────── -->
        <main class="right-panel">
            <div class="login-card">
                <!-- Mobile-only logo display -->
                <div class="mobile-brand-banner">
                    <img src="~/logo-bantayan.jpg" alt="Municipality of Bantayan Seal" />
                    <img src="~/logo-bantaydagat.jpg" alt="Bantay Dagat Emblem" />
                </div>

                <div class="login-header">
                    <h2>Welcome to Bantay Dagat</h2>
                    <p class="subtitle">Please enter your authorized credentials to access the administrative portal.</p>
                </div>

                @{
                    var isLockedOut = ViewData["IsLockedOut"] is bool b && b;
                }

                @if (isLockedOut)
                {
                    <!-- Lockout alert -->
                    <div class="login-alert-lockout" role="alert" id="lockoutAlert">
                        <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" style="flex-shrink:0; margin-top:1px; color:#b45309;">
                            <rect x="3" y="11" width="18" height="11" rx="2" ry="2"></rect>
                            <path d="M7 11V7a5 5 0 0 1 10 0v4"></path>
                        </svg>
                        <div>
                            <div class="lockout-title">Account Temporarily Locked</div>
                            <div>Too many failed login attempts. Please wait <span class="lockout-countdown" id="lockoutTimer">5:00</span> before trying again.</div>
                        </div>
                    </div>
                }
                else if (!ViewData.ModelState.IsValid)
                {
                    <!-- Invalid credentials alert -->
                    <div class="login-alert" role="alert">
                        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" style="flex-shrink:0; margin-top:2px;">
                            <circle cx="12" cy="12" r="10"></circle>
                            <line x1="12" y1="8" x2="12" y2="12"></line>
                            <line x1="12" y1="16" x2="12.01" y2="16"></line>
                        </svg>
                        <div>
                            <div asp-validation-summary="All"></div>
                        </div>
                    </div>
                }

                <form asp-controller="Account" asp-action="Login" asp-route-returnUrl="@returnUrl" method="post" autocomplete="on">
                    @Html.AntiForgeryToken()

                    <div class="form-group">
                        <label asp-for="Email" class="form-label">Email Address</label>
                        <div class="input-wrapper">
                            <span class="input-icon">
                                <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                                    <path d="M4 4h16c1.1 0 2 .9 2 2v12c0 1.1-.9 2-2 2H4c-1.1 0-2-.9-2-2V6c0-1.1.9-2 2-2z"></path>
                                    <polyline points="22,6 12,13 2,6"></polyline>
                                </svg>
                            </span>
                            <input asp-for="Email" class="custom-input" placeholder="e.g. officer@bantayan.gov.ph" autofocus required />
                        </div>
                        <span asp-validation-for="Email" class="text-danger small mt-1 d-block"></span>
                    </div>

                    <div class="form-group">
                        <label asp-for="Password" class="form-label">Password</label>
                        <div class="input-wrapper">
                            <span class="input-icon">
                                <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                                    <rect x="3" y="11" width="18" height="11" rx="2" ry="2"></rect>
                                    <path d="M7 11V7a5 5 0 0 1 10 0v4"></path>
                                </svg>
                            </span>
                            <input asp-for="Password" type="password" id="loginPassword" class="custom-input" placeholder="Enter your password" required style="padding-right: 44px;" />
                            <button type="button" class="btn-toggle-password" id="btnTogglePassword" aria-label="Toggle password visibility">
                                <svg id="eyeIcon" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"></path>
                                    <circle cx="12" cy="12" r="3"></circle>
                                </svg>
                            </button>
                        </div>
                        <div id="capsLockAlert" class="caps-lock-warning">
                            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                                <path d="m18 15-6-6-6 6"/>
                            </svg>
                            <span>Caps Lock is ON</span>
                        </div>
                        <span asp-validation-for="Password" class="text-danger small mt-1 d-block"></span>
                    </div>

                    <div class="form-aux-row" style="justify-content: flex-end;">
                        <a href="@Url.Action("ForgotPassword", "Account")" class="forgot-link">Forgot password?</a>
                    </div>

                    <button type="submit" class="btn-submit">
                        <span>Sign In</span>
                        <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                            <line x1="5" y1="12" x2="19" y2="12"></line>
                            <polyline points="12 5 19 12 12 19"></polyline>
                        </svg>
                    </button>
                </form>


            </div>
        </main>
    </div>

    @if (ViewData["IsLockedOut"] is bool locked && locked)
    {
        <script>
            // Countdown timer for lockout (5 minutes = 300 seconds)
            (function () {
                var totalSeconds = 300;
                var timerEl = document.getElementById('lockoutTimer');
                var submitBtn = document.querySelector('.btn-submit');

                if (submitBtn) {
                    submitBtn.disabled = true;
                    submitBtn.style.opacity = '0.5';
                    submitBtn.style.cursor = 'not-allowed';
                }

                function formatTime(s) {
                    var m = Math.floor(s / 60);
                    var sec = s % 60;
                    return m + ':' + (sec < 10 ? '0' : '') + sec;
                }

                var interval = setInterval(function () {
                    totalSeconds--;
                    if (timerEl) timerEl.textContent = formatTime(totalSeconds);
                    if (totalSeconds <= 0) {
                        clearInterval(interval);
                        if (timerEl) timerEl.textContent = '0:00';
                        if (submitBtn) {
                            submitBtn.disabled = false;
                            submitBtn.style.opacity = '';
                            submitBtn.style.cursor = '';
                        }
                        var alert = document.getElementById('lockoutAlert');
                        if (alert) {
                            alert.innerHTML = '<svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" style="flex-shrink:0; color:#059669;"><path d="M22 11.08V12a10 10 0 1 1-5.93-9.14"></path><polyline points="22 4 12 14.01 9 11.01"></polyline></svg><div><div style="font-weight:700; color:#065f46;">Lockout Expired</div><div style="color:#065f46;">You may now try to sign in again.</div></div>';
                            alert.style.background = '#ecfdf5';
                            alert.style.borderColor = '#6ee7b7';
                            alert.style.color = '#065f46';
                        }
                    }
                }, 1000);
            })();
        </script>
    }

    <script>
        document.addEventListener("DOMContentLoaded", function () {
            const passwordInput = document.getElementById("loginPassword");
            const toggleBtn = document.getElementById("btnTogglePassword");
            const eyeIcon = document.getElementById("eyeIcon");
            const capsLockAlert = document.getElementById("capsLockAlert");

            if (toggleBtn && passwordInput) {
                toggleBtn.addEventListener("click", function () {
                    const isPassword = passwordInput.getAttribute("type") === "password";
                    passwordInput.setAttribute("type", isPassword ? "text" : "password");
                    
                    if (isPassword) {
                        eyeIcon.innerHTML = `
                            <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19m-6.72-1.07a3 3 0 1 1-4.24-4.24"></path>
                            <line x1="1" y1="1" x2="23" y2="23"></line>
                        `;
                    } else {
                        eyeIcon.innerHTML = `
                            <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"></path>
                            <circle cx="12" cy="12" r="3"></circle>
                        `;
                    }
                });
            }

            if (passwordInput && capsLockAlert) {
                passwordInput.addEventListener("keyup", function (event) {
                    if (event.getModifierState && event.getModifierState("CapsLock")) {
                        capsLockAlert.style.display = "inline-flex";
                    } else {
                        capsLockAlert.style.display = "none";
                    }
                });
            }
        });
    </script>
</body>
</html>
```

### Views/Account/ResetPassword.cshtml (79 lines)

```html
@model ari_final_sa_capstone.Models.ResetPasswordViewModel
@{
    Layout = null;
}

<!DOCTYPE html>
<html>
<head>
    <meta charset="utf-8" />
    <title>Reset Password - Fisheries Monitoring System</title>
    <link href="~/lib/bootstrap/dist/css/bootstrap.min.css" rel="stylesheet" />
    <style>
        body { margin: 0; font-family: 'Segoe UI', sans-serif; }
        .split-container { display: flex; min-height: 100vh; }
        .left-panel { flex: 1; background: linear-gradient(135deg, #1e3a8a, #2563eb); color: white; padding: 60px 50px; display: flex; flex-direction: column; justify-content: space-between; }
        .left-panel .logo-icon { font-size: 40px; margin-bottom: 40px; }
        .left-panel h1 { font-size: 42px; font-weight: 800; line-height: 1.2; }
        .left-panel p { font-size: 15px; opacity: 0.9; margin-top: 20px; max-width: 380px; }
        .left-panel .footer-text { font-size: 13px; opacity: 0.7; }
        .right-panel { flex: 1; display: flex; align-items: center; justify-content: center; padding: 40px; }
        .login-box { width: 100%; max-width: 380px; }
        .login-box h2 { font-weight: 800; font-size: 28px; margin-bottom: 8px; }
        .login-box .subtitle { color: #6b7280; font-size: 14px; margin-bottom: 30px; }
        .form-control { border: none; border-bottom: 1px solid #d1d5db; border-radius: 0; padding-left: 0; }
        .form-control:focus { box-shadow: none; border-bottom: 1px solid #2563eb; }
        .btn-login { background: #111827; color: white; border-radius: 8px; padding: 12px; font-weight: 600; width: 100%; margin-top: 20px; }
        .btn-login:hover { background: #1f2937; }
    </style>
</head>
<body>
    <div class="split-container">
        <div class="left-panel">
            <div>
                <div class="logo-icon">🔒</div>
                <h1>Create New<br />Password</h1>
                <p>Please enter a strong password for your account.</p>
            </div>
            <div class="footer-text">© 2026 Fisheries Monitoring System. All rights reserved.</div>
        </div>

        <div class="right-panel">
            <div class="login-box">
                <h2>Reset Password</h2>
                <p class="subtitle">Enter your email and new password.</p>

                @if (!ViewData.ModelState.IsValid)
                {
                    <div class="alert alert-danger py-2">
                        <div asp-validation-summary="All"></div>
                    </div>
                }

                <form asp-controller="Account" asp-action="ResetPassword" method="post">
                    <!-- The token comes from the URL normally -->
                    <input type="hidden" asp-for="Token" value="@Context.Request.Query["code"]" />
                    
                    <div class="mb-4">
                        <input asp-for="Email" class="form-control" placeholder="Email address" />
                        <span asp-validation-for="Email" class="text-danger small"></span>
                    </div>

                    <div class="mb-4">
                        <input asp-for="Password" type="password" class="form-control" placeholder="New Password" />
                        <span asp-validation-for="Password" class="text-danger small"></span>
                    </div>

                    <div class="mb-4">
                        <input asp-for="ConfirmPassword" type="password" class="form-control" placeholder="Confirm Password" />
                        <span asp-validation-for="ConfirmPassword" class="text-danger small"></span>
                    </div>

                    <button type="submit" class="btn btn-login">Reset Password</button>
                </form>
            </div>
        </div>
    </div>
</body>
</html>
```

### Views/Account/ResetPasswordConfirmation.cshtml (48 lines)

```html
@{
    Layout = null;
}

<!DOCTYPE html>
<html>
<head>
    <meta charset="utf-8" />
    <title>Password Reset Successful - Fisheries Monitoring System</title>
    <link href="~/lib/bootstrap/dist/css/bootstrap.min.css" rel="stylesheet" />
    <style>
        body { margin: 0; font-family: 'Segoe UI', sans-serif; }
        .split-container { display: flex; min-height: 100vh; }
        .left-panel { flex: 1; background: linear-gradient(135deg, #1e3a8a, #2563eb); color: white; padding: 60px 50px; display: flex; flex-direction: column; justify-content: space-between; }
        .left-panel .logo-icon { font-size: 40px; margin-bottom: 40px; }
        .left-panel h1 { font-size: 42px; font-weight: 800; line-height: 1.2; }
        .left-panel p { font-size: 15px; opacity: 0.9; margin-top: 20px; max-width: 380px; }
        .left-panel .footer-text { font-size: 13px; opacity: 0.7; }
        .right-panel { flex: 1; display: flex; align-items: center; justify-content: center; padding: 40px; }
        .login-box { width: 100%; max-width: 380px; text-align: center; }
        .login-box h2 { font-weight: 800; font-size: 28px; margin-bottom: 8px; }
        .login-box .subtitle { color: #6b7280; font-size: 14px; margin-bottom: 30px; }
        .btn-login { background: #111827; color: white; border-radius: 8px; padding: 12px; font-weight: 600; width: 100%; margin-top: 20px; display: inline-block; text-decoration: none; }
        .btn-login:hover { background: #1f2937; color: white; }
    </style>
</head>
<body>
    <div class="split-container">
        <div class="left-panel">
            <div>
                <div class="logo-icon">🐟</div>
                <h1>Success!</h1>
                <p>Your password has been reset securely.</p>
            </div>
            <div class="footer-text">© 2026 Fisheries Monitoring System. All rights reserved.</div>
        </div>

        <div class="right-panel">
            <div class="login-box">
                <h2>Password Reset</h2>
                <p class="subtitle">Your password has been successfully reset.</p>
                <a href="@Url.Action("Login", "Account")" class="btn btn-login">Click here to log in</a>
            </div>
        </div>
    </div>
</body>
</html>
```

### Views/AdminDashboard/Dashboard.cshtml (9 lines)

```html
@{
    ViewData["Title"] = "Admin Dashboard";
}

<div class="admin-overview">
    <h2>Admin Overview</h2>
    <p>This is the admin dashboard overview (formerly AdminDashboard/Index).</p>
</div>
```

### Views/AdminDashboard/Index.cshtml (39 lines)

```html
@{
    ViewData["Title"] = "Admin Dashboard";
    var role = ViewBag.Role as string;
}

<h2>Welcome, @ViewBag.UserName</h2>

@if (role == "BantayDagatAdmin" || role == "SuperAdmin")
{
    <div class="card mb-3">
        <div class="card-body">
            <h5>Patrol Reports</h5>
            <p>3 pending reports (placeholder)</p>
            <a asp-controller="PatrolReports" asp-action="Index" class="btn btn-primary">View Patrol Reports</a>
        </div>
    </div>
}

@if (role == "FisheriesAdmin" || role == "SuperAdmin")
{
    <div class="card mb-3">
        <div class="card-body">
            <h5>Fisherfolk Records</h5>
            <p>12 registered fisherfolk (placeholder)</p>
            <a asp-controller="FisherfolkRecords" asp-action="Index" class="btn btn-primary">View Fisherfolk Records</a>
        </div>
    </div>
}

@if (role == "SuperAdmin")
{
    <div class="card mb-3">
        <div class="card-body">
            <h5>Administrative Controls</h5>
            <a asp-controller="UserManagement" asp-action="Index" class="btn btn-secondary">Manage Admins</a>
        </div>
    </div>
}
```

### Views/Analytics/Dashboard.cshtml (327 lines)

```html
@{
    ViewData["Title"] = "Analytics Dashboard";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "AnalyticsDashboard";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")
    <main class="main-content" style="padding: 20px; background-color: #f8fafc; font-family: 'Inter', sans-serif; overflow-y: auto;">

<style>
    .dashboard-container {
        display: flex;
        flex-direction: column;
        gap: 20px;
    }
    .metric-card {
        background: #fff;
        border: 1px solid #e2e8f0;
        border-radius: 12px;
        padding: 24px;
        box-shadow: 0 1px 3px rgba(0,0,0,0.05);
    }
    .metric-title {
        color: #64748b;
        font-weight: 600;
        font-size: 0.9rem;
        margin-bottom: 12px;
    }
    .metric-value {
        color: #0f172a;
        font-size: 2.2rem;
        font-weight: 700;
        margin: 0 0 12px 0;
    }
    .metric-subtext {
        font-size: 0.85rem;
        color: #94a3b8;
    }
    .metric-trend {
        padding: 4px 8px;
        border-radius: 4px;
        font-weight: 600;
        font-size: 0.75rem;
        margin-right: 6px;
    }
    .trend-up { background: #dcfce7; color: #166534; }
    .trend-down { background: #fee2e2; color: #991b1b; }

    .chart-card {
        background: #fff;
        border: 1px solid #e2e8f0;
        border-radius: 12px;
        padding: 24px;
        box-shadow: 0 1px 3px rgba(0,0,0,0.05);
        height: 100%;
        display: flex;
        flex-direction: column;
    }
    .chart-header {
        display: flex;
        justify-content: space-between;
        align-items: center;
        margin-bottom: 20px;
    }
    .chart-title {
        color: #0f172a;
        font-weight: 700;
        font-size: 1.1rem;
        margin: 0;
    }
    
    .row-middle {
        display: grid;
        grid-template-columns: 2fr 1fr;
        gap: 20px;
    }
    .row-bottom {
        display: grid;
        grid-template-columns: 1fr 1fr 1fr;
        gap: 20px;
    }

    /* Responsive adjustments */
    @@media (max-width: 1024px) {
        .row-middle { grid-template-columns: 1fr; }
        .row-bottom { grid-template-columns: 1fr; }
        .top-metrics-grid { grid-template-columns: 1fr 1fr !important; }
    }
    @@media (max-width: 640px) {
        .top-metrics-grid { grid-template-columns: 1fr !important; }
    }
</style>

<div class="dashboard-container">
    <!-- Top Row: Metrics -->
    <div class="top-metrics-grid" style="display: grid; grid-template-columns: repeat(4, 1fr); gap: 20px;">
        <div class="metric-card">
            <div class="metric-title">Total Incidents</div>
            <h3 class="metric-value">@ViewBag.TotalIncidents</h3>
            <div class="metric-subtext"><span class="metric-trend trend-up">&uarr; 4.2%</span> Compared to last month</div>
        </div>
        <div class="metric-card">
            <div class="metric-title">Avg Response Time</div>
            <h3 class="metric-value">@ViewBag.AvgResponseTime <span style="font-size:1.2rem; color:#64748b;">min</span></h3>
            <div class="metric-subtext"><span class="metric-trend trend-down">&darr; 1.5%</span> Compared to last month</div>
        </div>
        <div class="metric-card">
            <div class="metric-title">Enforcement Rate</div>
            <h3 class="metric-value">@ViewBag.EnforcementRate%</h3>
            <div class="metric-subtext"><span class="metric-trend trend-up">&uarr; 2.1%</span> Compared to last month</div>
        </div>
        <div class="metric-card">
            <div class="metric-title">SMS Delivery Ratio</div>
            <h3 class="metric-value">@ViewBag.DeliveryRate%</h3>
            <div class="metric-subtext"><span class="metric-trend trend-up">&uarr; 0.8%</span> Compared to last month</div>
        </div>
    </div>

    <!-- Middle Row: Line Chart & Horizontal Bar -->
    <div class="row-middle">
        <div class="chart-card">
            <div class="chart-header">
                <h3 class="chart-title">Incidents Over Time</h3>
                <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
            </div>
            <div style="flex: 1; position: relative; min-height: 250px;">
                <canvas id="timeLineChart"></canvas>
            </div>
        </div>
        <div class="chart-card">
            <div class="chart-header">
                <h3 class="chart-title">Incidents by Barangay</h3>
                <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
            </div>
            <div style="flex: 1; position: relative; min-height: 250px;">
                <canvas id="bgyBarChart"></canvas>
            </div>
        </div>
    </div>

    <!-- Bottom Row: Radar, Doughnut, Gauge -->
    <div class="row-bottom">
        <div class="chart-card">
            <div class="chart-header">
                <h3 class="chart-title">Incident Types</h3>
                <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
            </div>
            <div style="flex: 1; position: relative; min-height: 250px;">
                <canvas id="typeRadarChart"></canvas>
            </div>
        </div>
        <div class="chart-card">
            <div class="chart-header">
                <h3 class="chart-title">Incidents by Status</h3>
                <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
            </div>
            <div style="flex: 1; position: relative; min-height: 250px; display:flex; justify-content:center; align-items:center;">
                <canvas id="statusDoughnutChart"></canvas>
            </div>
        </div>
        <div class="chart-card">
            <div class="chart-header">
                <h3 class="chart-title">Registered Fisherfolk</h3>
                <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
            </div>
            <div style="flex: 1; position: relative; min-height: 250px; display:flex; flex-direction:column; justify-content:center; align-items:center;">
                <div style="width: 100%; height: 180px; position: relative;">
                    <canvas id="fisherfolkGaugeChart"></canvas>
                </div>
                <div style="text-align: center; margin-top: -40px;">
                    <h2 style="margin:0; font-size: 2.2rem; font-weight: 700; color: #0f172a;">@ViewBag.TotalFisherfolk</h2>
                    <span style="color: #64748b; font-size: 0.95rem;">Total Users</span>
                </div>
            </div>
        </div>
    </div>
</div>

<script src="https://cdn.jsdelivr.net/npm/chart.js"></script>
<script>
    document.addEventListener("DOMContentLoaded", function () {
        
        // 1. Line Chart
        const timeLabels = @Html.Raw(ViewBag.TimeLabels ?? "[]");
        const timeData = @Html.Raw(ViewBag.TimeData ?? "[]");
        new Chart(document.getElementById('timeLineChart').getContext('2d'), {
            type: 'line',
            data: {
                labels: timeLabels,
                datasets: [{
                    label: 'Incidents',
                    data: timeData,
                    borderColor: '#10b981',
                    backgroundColor: 'rgba(16, 185, 129, 0.1)',
                    borderWidth: 2,
                    fill: true,
                    tension: 0.4
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: { legend: { display: false } },
                scales: {
                    y: { beginAtZero: true, grid: { borderDash: [4, 4] }, border: { display: false } },
                    x: { grid: { display: false }, border: { display: false } }
                }
            }
        });

        // 2. Horizontal Bar Chart
        const bgyLabels = @Html.Raw(ViewBag.BarangayLabels ?? "[]");
        const bgyData = @Html.Raw(ViewBag.BarangayData ?? "[]");
        new Chart(document.getElementById('bgyBarChart').getContext('2d'), {
            type: 'bar',
            data: {
                labels: bgyLabels,
                datasets: [{
                    label: 'Incidents',
                    data: bgyData,
                    backgroundColor: '#0f766e', // Teal color resembling the image
                    barThickness: 12,
                    borderRadius: 6
                }]
            },
            options: {
                indexAxis: 'y',
                responsive: true,
                maintainAspectRatio: false,
                plugins: { legend: { display: false } },
                scales: {
                    x: { beginAtZero: true, grid: { borderDash: [4, 4] }, border: { display: false } },
                    y: { grid: { display: false }, border: { display: false } }
                }
            }
        });

        // 3. Radar Chart
        const typeLabels = @Html.Raw(ViewBag.IncidentTypesLabels ?? "[]");
        const typeData = @Html.Raw(ViewBag.IncidentTypesData ?? "[]");
        new Chart(document.getElementById('typeRadarChart').getContext('2d'), {
            type: 'radar',
            data: {
                labels: typeLabels.length ? typeLabels : ['Illegal Fishing', 'Distress', 'Encroachment', 'Other'],
                datasets: [{
                    label: 'Types',
                    data: typeData.length ? typeData : [0,0,0,0],
                    backgroundColor: 'rgba(15, 118, 110, 0.15)', // Teal transparent
                    borderColor: '#0f766e',
                    pointBackgroundColor: '#0f766e',
                    borderWidth: 2
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: { legend: { display: false } },
                scales: { 
                    r: { 
                        ticks: { display: false },
                        grid: { color: '#e2e8f0' },
                        angleLines: { color: '#e2e8f0' }
                    } 
                }
            }
        });

        // 4. Doughnut Chart
        const statusLabels = @Html.Raw(ViewBag.IncidentStatusLabels ?? "[]");
        const statusData = @Html.Raw(ViewBag.IncidentStatusData ?? "[]");
        new Chart(document.getElementById('statusDoughnutChart').getContext('2d'), {
            type: 'doughnut',
            data: {
                labels: statusLabels.length ? statusLabels : ['Open', 'Closed', 'Dismissed'],
                datasets: [{
                    data: statusData.length ? statusData : [1,1,1],
                    backgroundColor: ['#eab308', '#0f766e', '#94a3b8', '#3b82f6'], // matching UI colors
                    borderWidth: 0,
                    hoverOffset: 4
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                cutout: '70%',
                plugins: {
                    legend: {
                        position: 'bottom',
                        labels: { usePointStyle: true, padding: 20, font: { family: "'Inter', sans-serif" } }
                    }
                }
            }
        });

        // 5. Gauge Chart (Half Doughnut)
        const totalFisherfolk = @Html.Raw(ViewBag.TotalFisherfolk ?? 0);
        const target = 5000;
        const remainder = target - totalFisherfolk > 0 ? target - totalFisherfolk : 0;
        
        new Chart(document.getElementById('fisherfolkGaugeChart').getContext('2d'), {
            type: 'doughnut',
            data: {
                datasets: [{
                    data: [totalFisherfolk, remainder],
                    backgroundColor: ['#0f766e', '#f1f5f9'],
                    borderWidth: 0,
                    circumference: 180,
                    rotation: 270
                }]
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                cutout: '85%',
                plugins: {
                    legend: { display: false },
                    tooltip: { enabled: false }
                }
            }
        });
    });
</script>

    </main>
</div>
```

### Views/Analytics/SurveyEntry.cshtml (32 lines)

```html
@{
    ViewData["Title"] = "Manual Survey Entry";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "AnalyticsDashboard";
}

<div class="content-header mb-4">
    <h2>Manual Survey Entry (MVP)</h2>
    <p class="text-muted">Enter manual feedback or interview results for evaluation.</p>
</div>

<div class="card shadow-sm">
    <div class="card-body">
        <form asp-action="SubmitSurvey" method="post">
            <div class="mb-3">
                <label for="Question" class="form-label">Survey Question / Metric Evaluated</label>
                <input type="text" class="form-control" id="Question" name="Question" placeholder="e.g. Do you feel safer using the SMS system?" required />
            </div>
            
            <div class="mb-3">
                <label for="ResultData" class="form-label">Results Data summary</label>
                <textarea class="form-control" id="ResultData" name="ResultData" rows="4" placeholder="e.g. 85% answered Yes, 15% answered No." required></textarea>
            </div>
            
            <div class="mt-4">
                <button type="submit" class="btn btn-primary px-4">Save Survey Data</button>
                <a asp-action="Dashboard" class="btn btn-secondary ms-2">Cancel</a>
            </div>
        </form>
    </div>
</div>
```

### Views/BlotterReport/Create.cshtml (373 lines)

```html
@model ari_final_sa_capstone.Models.BlotterReport
@{
    ViewData["Title"] = "Create Blotter Report";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "BlotterReports";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content" style="padding: 24px; max-width: 1100px; margin: 0 auto; width: 100%;">

        <!-- Header -->
        <div class="blotter-edit-header">
            <div style="display: flex; align-items: center; gap: 14px;">
                <a asp-action="Index" 
                   title="Back to Blotter Reports" 
                   class="btn-back-circle">
                    <svg width="20" height="20" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                        <line x1="19" y1="12" x2="5" y2="12"></line>
                        <polyline points="12 19 5 12 12 5"></polyline>
                    </svg>
                </a>
                <div>
                    <h2 style="font-weight: 700; margin: 0; font-size: 1.5rem; color: #0f172a;">Create Blotter Report</h2>
                    <p style="margin: 4px 0 0; font-size: 0.88rem; color: #64748b;">
                        Log a new official Bantay Dagat maritime incident, response, or apprehension record.
                    </p>
                </div>
            </div>
        </div>

        <!-- Form Card Container -->
        <div class="blotter-form-card">
            <form asp-action="Create" method="post">

                <!-- SECTION 1: Incident Classification -->
                <div class="form-section">
                    <div class="section-title">
                        <span class="section-num">1</span>
                        <span>Incident Classification &amp; Source</span>
                    </div>

                    <div class="form-grid-2">
                        <div class="form-group">
                            <label asp-for="IncidentType" class="field-label">Type of Incident <span class="req">*</span></label>
                            <select asp-for="IncidentType" class="field-select" required>
                                <option value="">Select Incident Type...</option>
                                <option value="Illegal Fishing">Illegal Fishing (Dynamite, Cyanide, Fine Mesh)</option>
                                <option value="Encroachment">Encroaching Commercial Vessel</option>
                                <option value="Distress">Vessel in Distress / SOS / Search &amp; Rescue</option>
                                <option value="Marine Sanctuary Violation">Marine Protected Area (MPA) Violation</option>
                                <option value="General Concern">General Maritime Concern</option>
                                <option value="Other">Other Violation / Incident</option>
                            </select>
                            <span class="field-hint">Used for municipal radar charts and incident categorization.</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="ReportSource" class="field-label">Report Source / Apprehended By <span class="req">*</span></label>
                            <input asp-for="ReportSource" class="field-input" list="sourceSuggestions" placeholder="e.g. Bantay Dagat Patrol, SMS Report from 09..." required />
                            <datalist id="sourceSuggestions">
                                <option value="Bantay Dagat Sea Patrol Team" />
                                <option value="SMS Report" />
                                <option value="Direct Observation / Apprehension" />
                                <option value="Walk-in Citizen Report" />
                                <option value="Barangay Official Hotline" />
                            </datalist>
                            <span class="field-hint">Who observed or submitted this incident report.</span>
                        </div>
                    </div>
                </div>

                <!-- SECTION 2: Time & Place of Occurrence -->
                <div class="form-section">
                    <div class="section-title">
                        <span class="section-num">2</span>
                        <span>Time &amp; Location of Occurrence</span>
                    </div>

                    <div class="form-grid-2">
                        <div class="form-group">
                            <label for="IncidentDateFormatted" class="field-label">Date &amp; Time of Occurrence <span class="req">*</span></label>
                            <input type="datetime-local" 
                                   id="IncidentDateFormatted" 
                                   name="IncidentDate" 
                                   class="field-input" 
                                   value="@DateTime.Now.ToString("yyyy-MM-ddTHH:mm")" 
                                   required />
                            <span class="field-hint">Date and time when the incident took place.</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="Location" class="field-label">Location (Barangay / Coastal Coordinates) <span class="req">*</span></label>
                            <input asp-for="Location" class="field-input" list="barangaySuggestions" placeholder="e.g. Patao, Sulangan, Guiwanon" required />
                            <datalist id="barangaySuggestions">
                                <option value="Sulangan" />
                                <option value="Patao" />
                                <option value="Guiwanon" />
                                <option value="Suba" />
                                <option value="Pooc" />
                                <option value="Kabac" />
                                <option value="Binaobao" />
                                <option value="Kampingganon" />
                                <option value="Bantayan Municipal Waters" />
                            </datalist>
                            <span class="field-hint">Select or type the municipal coastal location.</span>
                        </div>
                    </div>
                </div>

                <!-- SECTION 3: Response, Actions Taken & Enforcement -->
                <div class="form-section">
                    <div class="section-title">
                        <span class="section-num">3</span>
                        <span>Actions Taken &amp; Narrative</span>
                    </div>

                    <div class="form-group">
                        <label asp-for="ActionsTaken" class="field-label">Facts &amp; Actions Taken (Response) <span class="req">*</span></label>
                        <textarea asp-for="ActionsTaken" 
                                  class="field-textarea" 
                                  rows="4" 
                                  placeholder="Describe facts of the occurrence, response conducted by sea patrol team, apprehension details, vessels inspected, or evidence collected..." 
                                  required></textarea>
                        <span class="field-hint">Details of enforcement actions taken by Bantay Dagat operatives.</span>
                    </div>
                </div>

                <!-- SECTION 4: Outcome, Metrics & Case Status -->
                <div class="form-section" style="border-bottom: none; margin-bottom: 0; padding-bottom: 0;">
                    <div class="section-title">
                        <span class="section-num">4</span>
                        <span>Case Disposition &amp; Performance Metrics</span>
                    </div>

                    <div class="form-grid-3">
                        <div class="form-group">
                            <label asp-for="ResponseTimeMinutes" class="field-label">Response Time (Minutes)</label>
                            <input asp-for="ResponseTimeMinutes" 
                                   type="number" 
                                   step="0.1" 
                                   min="0" 
                                   class="field-input" 
                                   value="0" />
                            <span class="field-hint">Time from report receipt to response (powers municipal KPI).</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="Outcome" class="field-label">Outcome / Legal Disposition</label>
                            <input asp-for="Outcome" 
                                   class="field-input" 
                                   list="outcomeSuggestions" 
                                   placeholder="e.g. Case resolved, Warning issued, Impounded" 
                                   value="Pending" />
                            <datalist id="outcomeSuggestions">
                                <option value="Case resolved and logged under maritime enforcement records" />
                                <option value="Apprehended unauthorized vessel violating municipal regulations" />
                                <option value="Verbal warning issued and recorded" />
                                <option value="Referred to PNP Maritime Group" />
                                <option value="Under continuous surveillance / Investigation" />
                                <option value="Resolved / Rescued without casualty" />
                            </datalist>
                            <span class="field-hint">Final resolution or disposition of the case.</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="Status" class="field-label">Case Status <span class="req">*</span></label>
                            <select asp-for="Status" class="field-select">
                                <option value="Open">Open (Pending / Active Investigation)</option>
                                <option value="Done">Done (Resolved / Apprehended)</option>
                                <option value="Closed">Closed (Archived)</option>
                                <option value="Dismissed">Dismissed (Unsubstantiated)</option>
                            </select>
                            <span class="field-hint">Determines if case is active or completed.</span>
                        </div>
                    </div>
                </div>

                <!-- Form Action Buttons -->
                <div class="form-actions-bar">
                    <button type="submit" class="btn-save-primary">
                        <svg width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                            <path stroke-linecap="round" stroke-linejoin="round" d="M5 13l4 4L19 7"></path>
                        </svg>
                        <span>Save Blotter Report</span>
                    </button>

                    <a asp-action="Index" class="btn-cancel">Cancel</a>
                </div>

            </form>
        </div>

    </main>
</div>

<!-- Modern Form Styles -->
<style>
    .blotter-edit-header {
        display: flex;
        justify-content: space-between;
        align-items: center;
        flex-wrap: wrap;
        gap: 16px;
        margin-bottom: 24px;
        padding-bottom: 16px;
        border-bottom: 1px solid #e2e8f0;
    }
    .btn-back-circle {
        display: inline-flex;
        align-items: center;
        justify-content: center;
        width: 40px;
        height: 40px;
        border-radius: 8px;
        background: #ffffff;
        border: 1.5px solid #cbd5e1;
        color: #475569;
        text-decoration: none;
        cursor: pointer;
        transition: all 0.15s ease;
        box-shadow: 0 1px 2px rgba(0,0,0,0.05);
    }
    .btn-back-circle:hover {
        background: #f1f5f9;
        border-color: #94a3b8;
        color: #0f172a;
    }

    /* Card */
    .blotter-form-card {
        background: #ffffff;
        border: 1px solid #e2e8f0;
        border-radius: 12px;
        box-shadow: 0 2px 8px rgba(0,0,0,0.04);
        padding: 24px 28px;
    }

    /* Section */
    .form-section {
        margin-bottom: 24px;
        padding-bottom: 22px;
        border-bottom: 1px solid #f1f5f9;
    }
    .section-title {
        display: flex;
        align-items: center;
        gap: 10px;
        font-size: 14px;
        font-weight: 700;
        color: #0f172a;
        margin-bottom: 16px;
        letter-spacing: -0.01em;
    }
    .section-num {
        display: inline-flex;
        align-items: center;
        justify-content: center;
        width: 22px;
        height: 22px;
        border-radius: 50%;
        background: #2563eb;
        color: #ffffff;
        font-size: 11px;
        font-weight: 700;
    }

    /* Grids */
    .form-grid-2 {
        display: grid;
        grid-template-columns: repeat(2, 1fr);
        gap: 18px;
    }
    .form-grid-3 {
        display: grid;
        grid-template-columns: repeat(3, 1fr);
        gap: 18px;
    }
    @@media (max-width: 768px) {
        .form-grid-2, .form-grid-3 {
            grid-template-columns: 1fr;
        }
    }

    /* Form Controls */
    .form-group {
        display: flex;
        flex-direction: column;
        gap: 4px;
    }
    .field-label {
        font-size: 12.5px;
        font-weight: 600;
        color: #334155;
    }
    .req {
        color: #dc2626;
        font-weight: 700;
    }
    .field-input, .field-select, .field-textarea {
        width: 100%;
        padding: 9px 12px;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        font-size: 13.5px;
        color: #1e293b;
        background: #ffffff;
        outline: none;
        transition: border-color 0.15s ease, box-shadow 0.15s ease;
        box-sizing: border-box;
        font-family: inherit;
    }
    .field-input:focus, .field-select:focus, .field-textarea:focus {
        border-color: #2563eb;
        box-shadow: 0 0 0 3px rgba(37, 99, 235, 0.12);
    }
    .field-textarea {
        resize: vertical;
        line-height: 1.5;
        min-height: 90px;
    }
    .field-hint {
        font-size: 11px;
        color: #64748b;
        margin-top: 2px;
    }

    /* Action Buttons */
    .form-actions-bar {
        display: flex;
        align-items: center;
        gap: 10px;
        margin-top: 28px;
        padding-top: 20px;
        border-top: 1px solid #e2e8f0;
    }
    .btn-save-primary {
        background: #2563eb;
        color: #ffffff;
        border: none;
        padding: 10px 20px;
        border-radius: 8px;
        font-size: 13.5px;
        font-weight: 600;
        cursor: pointer;
        display: inline-flex;
        align-items: center;
        gap: 6px;
        transition: background 0.15s ease;
        box-shadow: 0 1px 3px rgba(37, 99, 235, 0.2);
    }
    .btn-save-primary:hover {
        background: #1d4ed8;
    }
    .btn-cancel {
        padding: 9px 18px;
        border-radius: 8px;
        border: 1px solid #cbd5e1;
        background: #f8fafc;
        color: #475569;
        font-size: 13.5px;
        font-weight: 600;
        text-decoration: none;
        transition: all 0.15s ease;
    }
    .btn-cancel:hover {
        background: #f1f5f9;
        color: #1e293b;
        border-color: #94a3b8;
    }
</style>
```

### Views/BlotterReport/Edit.cshtml (458 lines)

```html
@model ari_final_sa_capstone.Models.BlotterReport
@{
    ViewData["Title"] = "Edit Blotter Report";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "BlotterReports";

    var incidentNo = Model.IncidentId.ToString("D2");
    var statusClass = Model.Status == "Done" || Model.Status == "Closed" ? "status-done" : "status-open";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content" style="padding: 24px; max-width: 1100px; margin: 0 auto; width: 100%;">

        <!-- Header -->
        <div class="blotter-edit-header">
            <div style="display: flex; align-items: center; gap: 14px;">
                <a asp-action="Index" 
                   title="Back to Blotter Reports" 
                   class="btn-back-circle">
                    <svg width="20" height="20" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                        <line x1="19" y1="12" x2="5" y2="12"></line>
                        <polyline points="12 19 5 12 12 5"></polyline>
                    </svg>
                </a>
                <div>
                    <div style="display: flex; align-items: center; gap: 8px;">
                        <h2 style="font-weight: 700; margin: 0; font-size: 1.5rem; color: #0f172a;">Edit Blotter Report #@incidentNo</h2>
                        <span class="blotter-status-pill @statusClass">@Model.Status</span>
                    </div>
                    <p style="margin: 4px 0 0; font-size: 0.88rem; color: #64748b;">
                        Update official incident data, maritime response metrics, and enforcement records.
                    </p>
                </div>
            </div>

            <!-- Quick Action: View Blotter Paper -->
            <div>
                <a href="/BlotterReport?open_id=@Model.IncidentId" 
                   target="_blank" 
                   class="btn-view-paper" 
                   title="Open printable official blotter certificate">
                    <svg width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24">
                        <path stroke-linecap="round" stroke-linejoin="round" d="M9 12h6m-6 4h6m2 5H7a2 2 0 01-2-2V5a2 2 0 012-2h5.586a1 1 0 01.707.293l5.414 5.414a1 1 0 01.293.707V19a2 2 0 01-2 2z"></path>
                    </svg>
                    <span>View Blotter Paper &nearr;</span>
                </a>
            </div>
        </div>

        <!-- Form Card Container -->
        <div class="blotter-form-card">
            <form asp-action="Edit" method="post">
                <input type="hidden" asp-for="IncidentId" />
                <input type="hidden" asp-for="RelatedReportSubmissionId" />

                <!-- SECTION 1: Incident Classification -->
                <div class="form-section">
                    <div class="section-title">
                        <span class="section-num">1</span>
                        <span>Incident Classification &amp; Source</span>
                    </div>

                    <div class="form-grid-2">
                        <div class="form-group">
                            <label asp-for="IncidentType" class="field-label">Type of Incident <span class="req">*</span></label>
                            <select asp-for="IncidentType" class="field-select" required>
                                <option value="">Select Incident Type...</option>
                                <option value="Illegal Fishing">Illegal Fishing (Dynamite, Cyanide, Fine Mesh)</option>
                                <option value="Encroachment">Encroaching Commercial Vessel</option>
                                <option value="Distress">Vessel in Distress / SOS / Search &amp; Rescue</option>
                                <option value="Marine Sanctuary Violation">Marine Protected Area (MPA) Violation</option>
                                <option value="General Concern">General Maritime Concern</option>
                                <option value="Other">Other Violation / Incident</option>
                            </select>
                            <span class="field-hint">Used for municipal radar charts and incident categorization.</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="ReportSource" class="field-label">Report Source / Apprehended By <span class="req">*</span></label>
                            <input asp-for="ReportSource" class="field-input" list="sourceSuggestions" placeholder="e.g. Bantay Dagat Patrol, SMS Report from 09..." required />
                            <datalist id="sourceSuggestions">
                                <option value="Bantay Dagat Sea Patrol Team" />
                                <option value="SMS Report" />
                                <option value="Direct Observation / Apprehension" />
                                <option value="Walk-in Citizen Report" />
                                <option value="Barangay Official Hotline" />
                            </datalist>
                            <span class="field-hint">Who observed or submitted this incident report.</span>
                        </div>
                    </div>
                </div>

                <!-- SECTION 2: Time & Place of Occurrence -->
                <div class="form-section">
                    <div class="section-title">
                        <span class="section-num">2</span>
                        <span>Time &amp; Location of Occurrence</span>
                    </div>

                    <div class="form-grid-2">
                        <div class="form-group">
                            <label for="IncidentDateFormatted" class="field-label">Date &amp; Time of Occurrence <span class="req">*</span></label>
                            <input type="datetime-local" 
                                   id="IncidentDateFormatted" 
                                   name="IncidentDate" 
                                   class="field-input" 
                                   value="@Model.IncidentDate.ToString("yyyy-MM-ddTHH:mm")" 
                                   required />
                            <span class="field-hint">Date and time when the incident took place.</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="Location" class="field-label">Location (Barangay / Coastal Coordinates) <span class="req">*</span></label>
                            <input asp-for="Location" class="field-input" list="barangaySuggestions" placeholder="e.g. Patao, Sulangan, Guiwanon" required />
                            <datalist id="barangaySuggestions">
                                <option value="Sulangan" />
                                <option value="Patao" />
                                <option value="Guiwanon" />
                                <option value="Suba" />
                                <option value="Pooc" />
                                <option value="Kabac" />
                                <option value="Binaobao" />
                                <option value="Kampingganon" />
                                <option value="Bantayan Municipal Waters" />
                            </datalist>
                            <span class="field-hint">Select or type the municipal coastal location.</span>
                        </div>
                    </div>
                </div>

                <!-- SECTION 3: Response, Actions Taken & Enforcement -->
                <div class="form-section">
                    <div class="section-title">
                        <span class="section-num">3</span>
                        <span>Actions Taken &amp; Narrative</span>
                    </div>

                    <div class="form-group">
                        <label asp-for="ActionsTaken" class="field-label">Facts &amp; Actions Taken (Response) <span class="req">*</span></label>
                        <textarea asp-for="ActionsTaken" 
                                  class="field-textarea" 
                                  rows="4" 
                                  placeholder="Describe facts of the occurrence, response conducted by sea patrol team, apprehension details, vessels inspected, or evidence collected..." 
                                  required></textarea>
                        <span class="field-hint">Details of enforcement actions taken by Bantay Dagat operatives.</span>
                    </div>
                </div>

                <!-- SECTION 4: Outcome, Metrics & Case Status -->
                <div class="form-section" style="border-bottom: none; margin-bottom: 0; padding-bottom: 0;">
                    <div class="section-title">
                        <span class="section-num">4</span>
                        <span>Case Disposition &amp; Performance Metrics</span>
                    </div>

                    <div class="form-grid-3">
                        <div class="form-group">
                            <label asp-for="ResponseTimeMinutes" class="field-label">Response Time (Minutes)</label>
                            <input asp-for="ResponseTimeMinutes" 
                                   type="number" 
                                   step="0.1" 
                                   min="0" 
                                   class="field-input" 
                                   value="@Model.ResponseTimeMinutes" />
                            <span class="field-hint">Time from report receipt to response (powers municipal KPI).</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="Outcome" class="field-label">Outcome / Legal Disposition</label>
                            <input asp-for="Outcome" 
                                   class="field-input" 
                                   list="outcomeSuggestions" 
                                   placeholder="e.g. Case resolved, Warning issued, Impounded" 
                                   value="@Model.Outcome" />
                            <datalist id="outcomeSuggestions">
                                <option value="Case resolved and logged under maritime enforcement records" />
                                <option value="Apprehended unauthorized vessel violating municipal regulations" />
                                <option value="Verbal warning issued and recorded" />
                                <option value="Referred to PNP Maritime Group" />
                                <option value="Under continuous surveillance / Investigation" />
                                <option value="Resolved / Rescued without casualty" />
                            </datalist>
                            <span class="field-hint">Final resolution or disposition of the case.</span>
                        </div>

                        <div class="form-group">
                            <label asp-for="Status" class="field-label">Case Status <span class="req">*</span></label>
                            <select asp-for="Status" class="field-select">
                                <option value="Open">Open (Pending / Active Investigation)</option>
                                <option value="Done">Done (Resolved / Apprehended)</option>
                                <option value="Closed">Closed (Archived)</option>
                                <option value="Dismissed">Dismissed (Unsubstantiated)</option>
                            </select>
                            <span class="field-hint">Determines if case is active or completed.</span>
                        </div>
                    </div>
                </div>

                <!-- Form Action Buttons -->
                <div class="form-actions-bar">
                    <button type="submit" class="btn-save-primary">
                        <svg width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                            <path stroke-linecap="round" stroke-linejoin="round" d="M5 13l4 4L19 7"></path>
                        </svg>
                        <span>Save Changes</span>
                    </button>

                    <button type="submit" name="markAsDone" value="true" class="btn-save-done" title="Save all changes and mark this incident status as Done">
                        <svg width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                            <polyline points="20 6 9 17 4 12"></polyline>
                        </svg>
                        <span>Save &amp; Mark as Done</span>
                    </button>

                    <a asp-action="Index" class="btn-cancel">Cancel</a>
                </div>

            </form>
        </div>

    </main>
</div>

<!-- Modern Form Styles -->
<style>
    .blotter-edit-header {
        display: flex;
        justify-content: space-between;
        align-items: center;
        flex-wrap: wrap;
        gap: 16px;
        margin-bottom: 24px;
        padding-bottom: 16px;
        border-bottom: 1px solid #e2e8f0;
    }
    .btn-back-circle {
        display: inline-flex;
        align-items: center;
        justify-content: center;
        width: 40px;
        height: 40px;
        border-radius: 8px;
        background: #ffffff;
        border: 1.5px solid #cbd5e1;
        color: #475569;
        text-decoration: none;
        cursor: pointer;
        transition: all 0.15s ease;
        box-shadow: 0 1px 2px rgba(0,0,0,0.05);
    }
    .btn-back-circle:hover {
        background: #f1f5f9;
        border-color: #94a3b8;
        color: #0f172a;
    }
    .blotter-status-pill {
        font-size: 11px;
        font-weight: 700;
        padding: 3px 8px;
        border-radius: 6px;
        text-transform: uppercase;
        letter-spacing: 0.04em;
    }
    .blotter-status-pill.status-done {
        background: #dcfce7;
        color: #166534;
        border: 1px solid #bbf7d0;
    }
    .blotter-status-pill.status-open {
        background: #fef3c7;
        color: #92400e;
        border: 1px solid #fde68a;
    }

    .btn-view-paper {
        display: inline-flex;
        align-items: center;
        gap: 6px;
        padding: 8px 14px;
        border-radius: 8px;
        background: #ffffff;
        border: 1px solid #cbd5e1;
        color: #1e3a8a;
        font-size: 13px;
        font-weight: 600;
        text-decoration: none;
        box-shadow: 0 1px 2px rgba(0,0,0,0.04);
        transition: all 0.15s ease;
    }
    .btn-view-paper:hover {
        background: #f8fafc;
        border-color: #94a3b8;
        color: #1d4ed8;
    }

    /* Card */
    .blotter-form-card {
        background: #ffffff;
        border: 1px solid #e2e8f0;
        border-radius: 12px;
        box-shadow: 0 2px 8px rgba(0,0,0,0.04);
        padding: 24px 28px;
    }

    /* Section */
    .form-section {
        margin-bottom: 24px;
        padding-bottom: 22px;
        border-bottom: 1px solid #f1f5f9;
    }
    .section-title {
        display: flex;
        align-items: center;
        gap: 10px;
        font-size: 14px;
        font-weight: 700;
        color: #0f172a;
        margin-bottom: 16px;
        letter-spacing: -0.01em;
    }
    .section-num {
        display: inline-flex;
        align-items: center;
        justify-content: center;
        width: 22px;
        height: 22px;
        border-radius: 50%;
        background: #2563eb;
        color: #ffffff;
        font-size: 11px;
        font-weight: 700;
    }

    /* Grids */
    .form-grid-2 {
        display: grid;
        grid-template-columns: repeat(2, 1fr);
        gap: 18px;
    }
    .form-grid-3 {
        display: grid;
        grid-template-columns: repeat(3, 1fr);
        gap: 18px;
    }
    @@media (max-width: 768px) {
        .form-grid-2, .form-grid-3 {
            grid-template-columns: 1fr;
        }
    }

    /* Form Controls */
    .form-group {
        display: flex;
        flex-direction: column;
        gap: 4px;
    }
    .field-label {
        font-size: 12.5px;
        font-weight: 600;
        color: #334155;
    }
    .req {
        color: #dc2626;
        font-weight: 700;
    }
    .field-input, .field-select, .field-textarea {
        width: 100%;
        padding: 9px 12px;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        font-size: 13.5px;
        color: #1e293b;
        background: #ffffff;
        outline: none;
        transition: border-color 0.15s ease, box-shadow 0.15s ease;
        box-sizing: border-box;
        font-family: inherit;
    }
    .field-input:focus, .field-select:focus, .field-textarea:focus {
        border-color: #2563eb;
        box-shadow: 0 0 0 3px rgba(37, 99, 235, 0.12);
    }
    .field-textarea {
        resize: vertical;
        line-height: 1.5;
        min-height: 90px;
    }
    .field-hint {
        font-size: 11px;
        color: #64748b;
        margin-top: 2px;
    }

    /* Action Buttons */
    .form-actions-bar {
        display: flex;
        align-items: center;
        gap: 10px;
        margin-top: 28px;
        padding-top: 20px;
        border-top: 1px solid #e2e8f0;
    }
    .btn-save-primary {
        background: #2563eb;
        color: #ffffff;
        border: none;
        padding: 10px 20px;
        border-radius: 8px;
        font-size: 13.5px;
        font-weight: 600;
        cursor: pointer;
        display: inline-flex;
        align-items: center;
        gap: 6px;
        transition: background 0.15s ease;
        box-shadow: 0 1px 3px rgba(37, 99, 235, 0.2);
    }
    .btn-save-primary:hover {
        background: #1d4ed8;
    }
    .btn-save-done {
        background: #16a34a;
        color: #ffffff;
        border: none;
        padding: 10px 20px;
        border-radius: 8px;
        font-size: 13.5px;
        font-weight: 600;
        cursor: pointer;
        display: inline-flex;
        align-items: center;
        gap: 6px;
        transition: background 0.15s ease;
        box-shadow: 0 1px 3px rgba(22, 163, 74, 0.2);
    }
    .btn-save-done:hover {
        background: #15803d;
    }
    .btn-cancel {
        padding: 9px 18px;
        border-radius: 8px;
        border: 1px solid #cbd5e1;
        background: #f8fafc;
        color: #475569;
        font-size: 13.5px;
        font-weight: 600;
        text-decoration: none;
        transition: all 0.15s ease;
    }
    .btn-cancel:hover {
        background: #f1f5f9;
        color: #1e293b;
        border-color: #94a3b8;
    }
</style>
```

### Views/BlotterReport/Index.cshtml (463 lines)

```html
@model IEnumerable<ari_final_sa_capstone.Models.BlotterReport>
@{
    ViewData["Title"] = "Blotter Reports";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "BlotterReports";
}

<style>
    .blotter [contenteditable="true"] {
        transition: background-color 0.15s ease, outline 0.15s ease;
    }
    .blotter [contenteditable="true"]:hover {
        background-color: rgba(37, 99, 235, 0.05);
        border-radius: 3px;
        cursor: text;
    }
    .blotter [contenteditable="true"]:focus {
        background-color: rgba(37, 99, 235, 0.08);
        border-radius: 3px;
        outline: 1.5px dashed #2563eb !important;
    }
    @@media print {
        .blotter [contenteditable="true"]:hover,
        .blotter [contenteditable="true"]:focus {
            background-color: transparent !important;
            outline: none !important;
        }
        .blotter .narrative {
            border: none !important;
            background: transparent !important;
        }
        .blotter-logo {
            width: 1.15in !important;
            height: 1.15in !important;
            min-width: 1.15in !important;
            min-height: 1.15in !important;
        }
        .blotter-logo img {
            width: 1.1in !important;
            height: 1.1in !important;
            max-width: 1.1in !important;
            max-height: 1.1in !important;
            object-fit: contain !important;
        }
    }
</style>

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")
    <main class="main-content" style="padding: 20px;">

        <div class="content-header blotter-page-header" style="margin-bottom: 24px; padding: 6px 0 16px 0;">
            <div class="blotter-header-row" style="display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 16px;">
                <div style="min-width: 0;">
                    <h2 style="font-weight: 700; margin: 0 0 4px 0; font-size: 1.65rem; color: #1e293b; letter-spacing: -0.02em;">Blotter Reports</h2>
                    <p style="margin: 0; font-size: 0.9rem; color: #64748b;">Official record of apprehensions, marine incidents, and Bantay Dagat blotter entries</p>
                </div>
                <div class="blotter-header-actions" style="display: flex; align-items: center; gap: 10px; flex-wrap: wrap;">
                    <a asp-controller="Home" asp-action="Feedback" 
                       title="Back to Community Reports" 
                       aria-label="Back to Community Reports"
                       class="blotter-back-btn"
                       style="display: inline-flex; align-items: center; justify-content: center; width: 42px; height: 42px; border-radius: 8px; background: #ffffff; border: 1.5px solid #cbd5e1; color: #475569; text-decoration: none; cursor: pointer; transition: all 0.2s ease; box-shadow: 0 1px 2px rgba(0,0,0,0.05);"
                       onmouseover="this.style.background='#f1f5f9'; this.style.borderColor='#94a3b8'; this.style.color='#1e293b';"
                       onmouseout="this.style.background='#ffffff'; this.style.borderColor='#cbd5e1'; this.style.color='#475569';">
                        <svg width="20" height="20" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                            <line x1="19" y1="12" x2="5" y2="12"></line>
                            <polyline points="12 19 5 12 12 5"></polyline>
                        </svg>
                    </a>
                    <a asp-action="ExportDoneBlottersCsv" 
                       title="Export Completed Blotter Reports to Excel/CSV" 
                       class="blotter-export-btn"
                       style="display: inline-flex; align-items: center; justify-content: center; gap: 8px; padding: 10px 18px; border-radius: 8px; background: #0f172a; color: #ffffff; font-weight: 600; font-size: 0.92rem; text-decoration: none; box-shadow: 0 2px 5px rgba(15, 23, 42, 0.2); transition: all 0.2s ease;"
                       onmouseover="this.style.background='#1e293b'; this.style.boxShadow='0 4px 8px rgba(15, 23, 42, 0.3)';"
                       onmouseout="this.style.background='#0f172a'; this.style.boxShadow='0 2px 5px rgba(15, 23, 42, 0.2)';">
                        <svg width="18" height="18" fill="none" stroke="currentColor" stroke-width="2.2" viewBox="0 0 24 24">
                            <path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"></path>
                            <polyline points="7 10 12 15 17 10"></polyline>
                            <line x1="12" y1="15" x2="12" y2="3"></line>
                        </svg>
                        Download Completed (Excel/CSV)
                    </a>
                    <a asp-action="Create" 
                       class="blotter-create-btn"
                       style="display: inline-flex; align-items: center; justify-content: center; gap: 8px; padding: 10px 22px; border-radius: 8px; background: #007a70; color: #ffffff; font-weight: 600; font-size: 0.92rem; text-decoration: none; box-shadow: 0 2px 5px rgba(0, 122, 112, 0.25); transition: all 0.2s ease;"
                       onmouseover="this.style.background='#00665e'; this.style.boxShadow='0 4px 8px rgba(0, 122, 112, 0.35)';"
                       onmouseout="this.style.background='#007a70'; this.style.boxShadow='0 2px 5px rgba(0, 122, 112, 0.25)';">
                        <svg width="18" height="18" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                            <line x1="12" y1="5" x2="12" y2="19"></line>
                            <line x1="5" y1="12" x2="19" y2="12"></line>
                        </svg>
                        Create New Report
                    </a>
                </div>
            </div>
        </div>

        <div class="database-container blotter-list-card" style="border-radius: 12px; overflow: hidden; background: #ffffff; border: 1px solid #e2e8f0; box-shadow: 0 1px 3px rgba(0,0,0,0.06);">
            <div class="table-scroll-container">
                <table class="fisherfolk-table blotter-table" style="width: 100%; border-collapse: collapse; font-size: 0.9rem;">
                    <thead style="background: #f8fafc; border-bottom: 2px solid #e2e8f0;">
                        <tr>
                            <th style="padding: 14px 16px; font-weight: 600; color: #475569;">File No.</th>
                            <th style="padding: 14px 16px; font-weight: 600; color: #475569;">Date &amp; Time</th>
                            <th style="padding: 14px 16px; font-weight: 600; color: #475569;">Type of Incident</th>
                            <th style="padding: 14px 16px; font-weight: 600; color: #475569;">Location</th>
                            <th style="padding: 14px 16px; font-weight: 600; color: #475569;">Status</th>
                            <th style="padding: 14px 16px; font-weight: 600; color: #475569; text-align: right;">Actions</th>
                        </tr>
                    </thead>
                    <tbody>
                        @if (!Model.Any())
                        {
                            <tr>
                                <td colspan="6" style="text-align: center; padding: 40px 20px; color: #64748b;">
                                    <div style="font-size: 2rem; margin-bottom: 8px;">📋</div>
                                    <div style="font-weight: 600; color: #1e293b;">No Blotter Reports Found</div>
                                    <div style="font-size: 0.85rem; margin-top: 4px;">Create a new report or generate one from Community Reports.</div>
                                </td>
                            </tr>
                        }
                        @foreach (var item in Model) {
                            var bNo = item.IncidentId.ToString("D2");
                            <tr style="border-bottom: 1px solid #f1f5f9;">
                                <td style="padding: 14px 16px; font-weight: 700; color: #1e293b;">#@bNo</td>
                                <td style="padding: 14px 16px; color: #334155; white-space: nowrap;">@item.IncidentDate.ToString("MMM dd, yyyy hh:mm tt")</td>
                                <td style="padding: 14px 16px;"><span style="display: inline-block; background: #e0f2fe; color: #0369a1; font-weight: 600; font-size: 0.78rem; padding: 4px 10px; border-radius: 6px; white-space: nowrap;">@item.IncidentType</span></td>
                                <td style="padding: 14px 16px; color: #334155;">@item.Location</td>
                                <td style="padding: 14px 16px;">
                                    @if (item.Status == "Done" || item.Status == "Closed")
                                    {
                                        <span style="background: #dcfce7; color: #166534; border: 1px solid #bbf7d0; font-weight: 600; font-size: 0.76rem; padding: 4px 10px; border-radius: 6px; white-space: nowrap; display: inline-flex; align-items: center; gap: 4px;">
                                            <svg width="12" height="12" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg>
                                            Done
                                        </span>
                                    }
                                    else
                                    {
                                        <span style="background: #fef3c7; color: #92400e; border: 1px solid #fde68a; font-weight: 600; font-size: 0.76rem; padding: 4px 10px; border-radius: 6px; white-space: nowrap; display: inline-block;">
                                            @item.Status
                                        </span>
                                    }
                                </td>
                                <td style="padding: 14px 16px; text-align: right; white-space: nowrap;">
                                    <button type="button" onclick="openBlotterPaperView(@item.IncidentId, '@item.IncidentDate.ToString("yyyy-MM-dd HH:mm")', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.IncidentType ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.Location ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.ActionsTaken ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.Outcome ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.ReportSource ?? ""))', '@item.Status', @(item.RelatedReportSubmissionId.HasValue ? item.RelatedReportSubmissionId.Value.ToString() : "null"))" style="padding: 6px 12px; background: #2563eb; color: white; border: none; border-radius: 6px; font-weight: 600; font-size: 12.5px; cursor: pointer; margin-right: 6px;">
                                        View Paper
                                    </button>
                                    @if (item.Status == "Done" || item.Status == "Closed")
                                    {
                                        <button type="button" onclick="toggleBlotterStatus(@item.IncidentId, 'Open')" style="padding: 5px 11px; border: 1px solid #cbd5e1; border-radius: 6px; font-weight: 500; font-size: 12.5px; color: #64748b; background: #ffffff; cursor: pointer; margin-right: 6px;" title="Reopen this blotter">
                                            Reopen
                                        </button>
                                    }
                                    else
                                    {
                                        <button type="button" onclick="toggleBlotterStatus(@item.IncidentId, 'Done')" style="padding: 5px 11px; background: #16a34a; border: none; border-radius: 6px; font-weight: 600; font-size: 12.5px; color: #ffffff; cursor: pointer; margin-right: 6px; display: inline-flex; align-items: center; gap: 4px; box-shadow: 0 1px 3px rgba(22, 163, 74, 0.2);" title="Mark this blotter as Done">
                                            <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg>
                                            Mark Done
                                        </button>
                                    }
                                    <a asp-action="Edit" asp-route-id="@item.IncidentId" style="padding: 5px 11px; border: 1px solid #cbd5e1; border-radius: 6px; font-weight: 500; font-size: 12.5px; color: #475569; text-decoration: none; background: #ffffff;">Edit</a>
                                </td>
                            </tr>
                        }
                    </tbody>
                </table>
            </div>
        </div>

        <!-- Blotter Paper Modal -->
        <div class="overlay" id="blotterOverlay" style="display: none;">
            <div class="blotter-modal-card">
                <div class="modal-head">
                    <h3>Blotter Form</h3>
                    <button class="btn-close" onclick="closeBlotterPaperModal()">&#10005;</button>
                </div>
                <div class="blotter" id="blotterPaperBody"></div>
                <div class="modal-foot" style="display: flex; justify-content: flex-end; align-items: center; gap: 8px;">
                    <span id="blotterSaveStatusMsg" style="font-size: 13px; font-weight: 600; color: #16a34a; margin-right: auto; display: none;"></span>
                    <button class="btn-secondary" onclick="closeBlotterPaperModal()">Cancel</button>
                    <button class="btn-primary" onclick="window.print()">Print Blotter</button>
                    <button type="button" id="btnSaveBlotterDone" onclick="saveBlotterPaperModal(true)" style="background: #16a34a; color: #ffffff; border: none; padding: 8px 18px; border-radius: 6px; font-weight: 600; font-size: 13px; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; box-shadow: 0 2px 4px rgba(22, 163, 74, 0.25);" title="Save all edits and mark as Done">
                        <svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg>
                        Save &amp; Mark as Done
                    </button>
                </div>
            </div>
        </div>

    </main>
</div>

@section Scripts {
    <script>
    let activeBlotterId = null;
    let activeBlotterType = "";
    let activeBlotterLocation = "";
    let activeBlotterSource = "";
    let activeBlotterRelatedFeedbackId = null;

    async function openBlotterPaperView(id, dateStr, type, location, actions, outcome, source, status, relatedFeedbackId) {
        activeBlotterId = id;
        activeBlotterType = type;
        activeBlotterLocation = location;
        activeBlotterSource = source;
        activeBlotterRelatedFeedbackId = relatedFeedbackId;

        const msgEl = document.getElementById('blotterSaveStatusMsg');
        if (msgEl) {
            msgEl.style.display = 'none';
            msgEl.textContent = '';
        }

        const btnSave = document.getElementById('btnSaveBlotterDone');
        if (btnSave) {
            btnSave.disabled = false;
            btnSave.innerHTML = `<svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg> Save & Mark as Done`;
            btnSave.style.background = '#16a34a';
        }

        // 1. Try to load synchronized paper from server first so edits from other views are preserved!
        let loadedFromServer = false;
        try {
            const res = await fetch(`/BlotterReport/GetPaperContent?id=${id}`);
            const data = await res.json();
            if (data && data.success && data.html) {
                document.getElementById('blotterPaperBody').innerHTML = data.html;
                loadedFromServer = true;
            }
        } catch (e) {
            console.warn("Could not fetch server blotter paper:", e);
        }

        // 2. If no saved paper exists yet, generate default with EVERY WORD contenteditable
        if (!loadedFromServer) {
            const bNoShort = String(id).padStart(2, '0');
            const d = new Date(dateStr);
            const formattedDate = isNaN(d.getTime()) ? dateStr : d.toLocaleDateString('en-US', { year: 'numeric', month: 'long', day: 'numeric' });
            const formattedTime = isNaN(d.getTime()) ? '03:00 PM' : d.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' });

            const html = `
            <div class="blotter-gov" style="display: flex; align-items: center; justify-content: space-between; border-bottom: 2px solid #000; padding-bottom: 12px; margin-bottom: 20px;">
              <div class="blotter-logo" style="width: 95px; height: 95px; display: flex; align-items: center; justify-content: center;">
                <img src="/logo-bantayan.jpg" alt="Bayan ng Bantayan Logo" style="width: 90px; height: 90px; object-fit: contain;">
              </div>

              <div style="text-align: center; flex: 1; font-family: 'Times New Roman', Times, serif; line-height: 1.35; padding: 0 10px;">
                <div contenteditable="true" style="font-size: 14px; font-weight: 500; outline: none;">Republic of the Philippines</div>
                <div contenteditable="true" style="font-size: 14px; font-weight: 500; outline: none;">Province of Cebu</div>
                <div contenteditable="true" style="font-size: 15px; font-weight: 700; text-transform: uppercase; outline: none;">Municipality of Bantayan</div>
                <div contenteditable="true" style="font-size: 14px; font-weight: 600; color: #1e293b; outline: none;">Municipal Agriculturist Office</div>
                <div contenteditable="true" style="font-size: 15px; font-weight: 700; color: #0f172a; text-transform: uppercase; outline: none;">Bantay Dagat Headquarters</div>
                <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none;">Brgy. Suba, Bantayan, Cebu</div>
              </div>

              <div class="blotter-logo" style="width: 95px; height: 95px; display: flex; align-items: center; justify-content: center;">
                <img src="/logo-bantaydagat.jpg" alt="Bantay Dagat Logo" style="width: 90px; height: 90px; object-fit: contain;">
              </div>
            </div>

            <div style="text-align: right; font-weight: bold; margin-bottom: 20px; font-size: 14px; font-family: 'Times New Roman', Times, serif; outline: none;" contenteditable="true">
              ${formattedDate}
            </div>

            <div class="blotter-meta-grid" style="display: grid; grid-template-columns: 140px 20px 1fr; row-gap: 8px; margin-bottom: 15px; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.4;">
              <div contenteditable="true" style="font-weight: 500; outline: none;">File no.</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="font-weight: bold; outline: none;">${bNoShort}</div>
              <div contenteditable="true" style="font-weight: 500; outline: none;">Subject</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="outline: none;">Excerpt from the Municipal Bantay Dagat Blotter Report</div>
              <div contenteditable="true" style="font-weight: 500; outline: none;">Nature of Case</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="outline: none;">Resolution #33 Ordinance #02 Series of 2020 Section 37 Article 8 (${type || 'Maritime Incident'})</div>
            </div>

            <div style="border-top: 2px solid #000; margin-bottom: 20px;"></div>

            <div class="occurrence-grid" style="display: grid; grid-template-columns: 180px 1fr; gap: 16px; margin-bottom: 20px; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.5; text-align: justify;">
              <div contenteditable="true" style="font-weight: bold; outline: none;">Time/Date/Place<br>Of Occurrence</div>
              <div contenteditable="true" style="outline: none;">--At about ${formattedTime} of ${formattedDate} at the vicinity municipal waters off ${location || "Bantayan"}, Cebu.</div>
              
              <div contenteditable="true" style="font-weight: bold; outline: none;">Report Source / Apprehended By</div>
              <div contenteditable="true" style="outline: none;">--${source || "Bantay Dagat Sea Patrol Team"}</div>
            </div>

            <div contenteditable="true" style="font-weight: bold; font-size: 14px; margin-bottom: 8px; font-family: 'Times New Roman', Times, serif; outline: none;">Facts & Actions Taken -</div>
            <div class="narrative" id="blotterNarrativeText" contenteditable="true" style="outline: none; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.6; min-height: 160px; margin-bottom: 40px; text-align: justify; padding: 10px; border: 1px dashed #cbd5e1; border-radius: 4px; background: #f8fafc;">
              ${actions || "Apprehended unauthorized vessel violating municipal fishing regulations."}
              <br><br>
              --[Outcome &amp; Disposition]--<br>
              ${outcome || "Case resolved and logged under official maritime enforcement records."}
            </div>

            <div class="sig-grid" style="display: grid; grid-template-columns: 1fr 1fr; gap: 40px; font-size: 14px; font-family: 'Times New Roman', Times, serif; margin-top: 50px;">
              <div>
                <div contenteditable="true" style="margin-bottom: 35px; outline: none;">Blotter by:</div>
                <div contenteditable="true" style="font-weight: bold; text-decoration: underline; outline: none; display: inline-block; min-width: 150px;">Julius L. Ejes</div>
                <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none; margin-top: 4px;">Deputy Officer</div>
              </div>
              <div>
                <div contenteditable="true" style="margin-bottom: 35px; outline: none;">Noted by:</div>
                <div contenteditable="true" style="font-weight: bold; text-decoration: underline; outline: none; display: inline-block; min-width: 150px;">Niven G. Pesta&ntilde;o</div>
                <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none; margin-top: 4px;">Bantay Dagat Officer</div>
              </div>
            </div>`;

            document.getElementById('blotterPaperBody').innerHTML = html;
        }

        const overlay = document.getElementById('blotterOverlay');
        if (overlay) {
            overlay.style.display = 'flex';
            overlay.classList.add('open');
        }
    }

    async function saveBlotterPaperModal(markDone = true) {
        if (!activeBlotterId) return;

        const btnDone = document.getElementById('btnSaveBlotterDone');
        const msgEl = document.getElementById('blotterSaveStatusMsg');
        
        if (btnDone) {
            btnDone.disabled = true;
            btnDone.textContent = 'Saving...';
        }

        const blotterEl = document.getElementById('blotterPaperBody');
        const fullPaperHtml = blotterEl ? blotterEl.innerHTML : "";
        const narrativeEl = document.getElementById('blotterNarrativeText');
        const actionsText = narrativeEl ? narrativeEl.innerText.trim() : "";

        try {
            const response = await fetch('/BlotterReport/SavePaper', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json'
                },
                body: JSON.stringify({
                    incidentId: activeBlotterId,
                    relatedReportSubmissionId: activeBlotterRelatedFeedbackId,
                    paperHtml: fullPaperHtml,
                    actionsTaken: actionsText,
                    outcome: 'Resolved / Done',
                    status: 'Done',
                    incidentType: activeBlotterType,
                    location: activeBlotterLocation,
                    reportSource: activeBlotterSource
                })
            });

            const data = await response.json();
            if (data.success) {
                if (msgEl) {
                    msgEl.innerHTML = '<span style="color:#16a34a;">&#10003; Blotter saved &amp; marked as Done!</span>';
                    msgEl.style.display = 'inline';
                }
                if (btnDone) {
                    btnDone.innerHTML = `<svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24" style="vertical-align:-2px; margin-right:3px;"><polyline points="20 6 9 17 4 12"></polyline></svg>Done &amp; Saved`;
                    btnDone.style.background = '#059669';
                }
                setTimeout(() => {
                    window.location.reload();
                }, 800);
            } else {
                alert(data.message || 'Error saving blotter.');
                if (btnDone) {
                    btnDone.disabled = false;
                    btnDone.textContent = 'Save & Mark as Done';
                }
            }
        } catch (err) {
            console.error('Error saving blotter:', err);
            alert('Failed to save blotter changes.');
            if (btnDone) {
                btnDone.disabled = false;
                btnDone.textContent = 'Save & Mark as Done';
            }
        }
    }

    async function toggleBlotterStatus(id, newStatus) {
        const formData = new FormData();
        formData.append('id', id);
        formData.append('status', newStatus);

        try {
            const res = await fetch('/BlotterReport/UpdateStatus', {
                method: 'POST',
                body: formData
            });
            const data = await res.json();
            if (data.success) {
                window.location.reload();
            } else {
                alert(data.message || 'Failed to update blotter status.');
            }
        } catch (err) {
            console.error('Error updating blotter status:', err);
            alert('Failed to update blotter status.');
        }
    }

    function closeBlotterPaperModal() {
        const overlay = document.getElementById('blotterOverlay');
        if (overlay) {
            overlay.classList.remove('open');
            overlay.style.display = 'none';
        }
    }

    window.openBlotterPaperById = async function(id) {
        if (!id) return;
        // 1. Try to find the button in the visible table rows
        const targetBtn = document.querySelector(`button[onclick*="openBlotterPaperView(${id},"]`);
        if (targetBtn) {
            targetBtn.click();
            return;
        }

        // 2. Fallback: Load paper content directly via server API
        activeBlotterId = id;
        const blotterEl = document.getElementById('blotterPaperBody');
        const overlay = document.getElementById('blotterOverlay');
        const msgEl = document.getElementById('blotterSaveStatusMsg');
        if (msgEl) msgEl.style.display = 'none';

        if (blotterEl) {
            blotterEl.innerHTML = '<div style="text-align:center; padding: 40px; color: #64748b; font-size: 14px;">Loading Blotter Form...</div>';
        }
        if (overlay) {
            overlay.style.display = 'flex';
            overlay.classList.add('open');
        }

        try {
            const res = await fetch(`/BlotterReport/GetPaperContent?id=${id}`);
            const data = await res.json();
            if (data && data.success && data.html) {
                if (blotterEl) blotterEl.innerHTML = data.html;
            } else {
                if (blotterEl) blotterEl.innerHTML = '<div style="text-align:center; padding: 40px; color: #ef4444; font-size: 14px;">Blotter report record not found.</div>';
            }
        } catch (e) {
            console.error("Error loading blotter paper:", e);
            if (blotterEl) blotterEl.innerHTML = '<div style="text-align:center; padding: 40px; color: #ef4444; font-size: 14px;">Failed to load Blotter Form.</div>';
        }
    };

    document.addEventListener('DOMContentLoaded', function() {
        const overlay = document.getElementById('blotterOverlay');
        if (overlay) {
            overlay.addEventListener('click', function(e) {
                if (e.target === overlay) closeBlotterPaperModal();
            });
        }

        // Check if opened with ?open_id= or ?id= or ?view_id=
        const urlParams = new URLSearchParams(window.location.search);
        const openId = urlParams.get('open_id') || urlParams.get('id') || urlParams.get('view_id');
        if (openId) {
            window.openBlotterPaperById(openId);
        }
    });
    </script>
}
```

### Views/FisherfolkRecords/List.cshtml (7 lines)

```html
@{
    ViewData["Title"] = "Fisherfolk Records";
}

<h2>Fisherfolk Records (placeholder)</h2>
<p>This area is for Fisheries admin tasks. Only Fisheries admins and Super Admin can access.</p>
```

### Views/Home/Announcement.cshtml (247 lines)

```html
@{
    ViewData["Title"] = "Announcements";
}



<div class="dashboard-shell" id="dashboardShell" style="height: 100vh; overflow: hidden; display: flex;">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content">
        <header class="topbar">
            <div class="topbar-title-area">
                <h2>Announcements</h2>
            </div>
            <div class="topbar-meta">
                <span class="stat-badge" id="announcementCount">0 SENT TODAY</span>
                <span class="date-indicator">
                    <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
                    </svg>
                    <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
                </span>

            </div>
        </header>

        <!-- TABS HEADER -->
        <div class="tabs-header" style="display: flex; gap: 32px; border-bottom: 1px solid #e5e7eb; margin-bottom: 24px; padding-left: 8px;">
            <button class="nav-tab active" id="tabCompose" style="padding: 12px 0; border: none; background: none; color: #1d4ed8; font-weight: 600; font-size: 1rem; border-bottom: 2px solid #3b82f6; cursor: pointer; display: flex; align-items: center; gap: 8px;">
                <svg fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">
                    <path stroke-linecap="round" stroke-linejoin="round" d="M12 19l9 2-9-18-9 18 9-2zm0 0v-8"></path>
                </svg>
                Compose
            </button>
            <button class="nav-tab" id="tabHistory" style="padding: 12px 0; border: none; background: none; color: #6b7280; font-weight: 500; font-size: 1rem; border-bottom: 2px solid transparent; cursor: pointer; display: flex; align-items: center; gap: 8px;">
                <svg fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">
                    <path stroke-linecap="round" stroke-linejoin="round" d="M12 8v4l3 3m6-3a9 9 0 11-18 0 9 9 0 0118 0z"></path>
                </svg>
                History 
                <span class="tab-count" id="historyTabCount" style="margin-left: 4px;">0</span>
            </button>
        </div>

        <!-- COMPOSE SECTION -->
        <div id="composeSection">
            <section class="compose-form-panel">
            <div class="compose-header">
                <span>Compose Announcement</span>
            </div>
            <form class="announcement-form-grid" id="announcementForm">
                <div class="form-grid-2col">
                    <div class="form-span-full">
                        <label class="form-label-with-icon" style="margin-bottom: 8px;">Category</label>
                        <div class="ann-category-row" style="display: flex; flex-wrap: wrap; gap: 16px; padding: 12px; background: #f9fafb; border: 1px solid #e5e7eb; border-radius: 8px; align-items: center;">
                            <label style="display: flex; align-items: center; gap: 8px; cursor: pointer; font-weight: 500;">
                                <input type="radio" name="template" value="ordinance" checked style="width: 18px; height: 18px; accent-color: #2563eb;">
                                Ordinance/Resolution
                            </label>
                            <label style="display: flex; align-items: center; gap: 8px; cursor: pointer; font-weight: 500;">
                                <input type="radio" name="template" value="meeting" style="width: 18px; height: 18px; accent-color: #2563eb;">
                                Meeting/Events
                            </label>
                            <button type="button" id="clearCategoryBtn" style="background: none; border: none; color: #6b7280; font-size: 0.85rem; cursor: pointer; text-decoration: underline; margin-left: auto;">Clear selection</button>
                        </div>
                    </div>

                    <div class="form-span-full" style="margin-top: 16px;">
                        <label class="form-label-with-icon" for="recipientGroup">Recipient Group</label>
                        <select class="form-input-styled" id="recipientGroup" name="recipientGroup">
                            <option value="all">All registered fisherfolk</option>
                            <option value="north">Barangay Sulangan</option>
                            <option value="south">Barangay Patao</option>
                            <option value="licensed">Barangay Guiwanon</option>
                        </select>
                    </div>

                    <!-- Ordinance/Resolution Fields -->
                    <div id="ordinanceFields" class="form-grid-2col form-span-full">
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="announcementReference">Reference Ordinance / Resolution No.</label>
                            <input class="form-input-styled" id="announcementReference" name="referenceNo" type="text" placeholder="e.g. Reso No. 123">
                        </div>
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="announcementTitle">Title</label>
                            <input class="form-input-styled" id="announcementTitle" name="title" type="text" placeholder="e.g. New Fishing Guidelines">
                        </div>
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="announcementEffectiveDate">Effective Date</label>
                            <input class="form-input-styled" id="announcementEffectiveDate" name="effectiveDate" type="date">
                        </div>
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="announcementLocation">Area / Location Affected</label>
                            <input class="form-input-styled" id="announcementLocation" name="location" type="text" placeholder="e.g. Barangay Kabac">
                        </div>
                        <div class="form-field-wrapper form-span-full">
                            <label class="form-label-with-icon" for="announcementPenalty">Penalty / Consequence</label>
                            <input class="form-input-styled" id="announcementPenalty" name="penalty" type="text" placeholder="e.g. 500 PHP Fine">
                        </div>
                        
                    </div>

                    <!-- Meeting/Events Fields -->
                    <div id="meetingFields" class="form-grid-2col form-span-full" style="display: none;">
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="meetingTitle">Meeting/Event Title</label>
                            <input class="form-input-styled" id="meetingTitle" name="meetingTitle" type="text" placeholder="e.g. Annual Fisherfolk Assembly">
                        </div>
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="meetingDate">Date & Time</label>
                            <input class="form-input-styled" id="meetingDate" name="meetingDate" type="datetime-local">
                        </div>
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="meetingLocation">Location</label>
                            <input class="form-input-styled" id="meetingLocation" name="meetingLocation" type="text" placeholder="e.g. Town Hall">
                        </div>
                        <div class="form-field-wrapper">
                            <label class="form-label-with-icon" for="meetingContact">Contact Person</label>
                            <input class="form-input-styled" id="meetingContact" name="contactPerson" type="text" placeholder="e.g. Juan Dela Cruz">
                        </div>
                        
                    </div>

                    <div class="form-field-wrapper form-span-full" style="margin-top: 24px;">
                        <label class="form-label-with-icon" for="announcementDetails">Additional Details </label>
                        <textarea class="form-textarea-styled" id="announcementDetails" name="details" ></textarea>
                    </div>
                </div>

                <div class="form-span-full" style="margin-top: 16px;">
                    <label class="form-label-with-icon" style="color:#4b5563;">SMS Preview & Character Count</label>
                    <div style="background: #f1f5f9; padding: 12px; border-radius: 8px; border: 1px dashed #cbd5e1; margin-bottom: 16px;">
                        <p id="announcementPreview" style="margin:0; font-family: monospace; color:#1e293b; font-size: 0.95rem; white-space: pre-wrap;">Compose an announcement to preview the outgoing SMS.</p>
                        <div style="margin-top: 8px; font-size: 0.85rem; font-weight: 600; text-align: right;" id="charCountContainer">
                            <span id="charCount">0</span> / 160 characters
                        </div>
                    </div>
                </div>

                <div class="compose-actions">
                    <div class="action-left-group"></div>
                    <button class="btn-outline" id="clearFormBtn" type="button">Clear</button>
                    <button class="btn-submit-orange" type="submit">Send announcement</button>
                </div>
            </form>
            </section>
        </div>

        <!-- HISTORY SECTION -->
        <div id="historySection" style="display: none;">
            <div class="log-header-section">
            <div class="log-title-area">
                <h3>Announcement log</h3>
                <p class="log-subtitle">Filter, search, or review active broadcasts delivered over the GSM Network.</p>
            </div>
            <div class="log-actions">
                <div class="search-wrapper" style="display: inline-flex; align-items: center; background: white; border: 1px solid #d1d5db; border-radius: 6px; padding: 0 8px; height: 36px;">
                    <svg fill="none" stroke="#6b7280" stroke-width="2" viewBox="0 0 24 24" width="16" height="16" style="flex-shrink:0;"><path stroke-linecap="round" stroke-linejoin="round" d="M21 21l-6-6m2-5a7 7 0 11-14 0 7 7 0 0114 0z"></path></svg>
                    <input type="text" id="announcementSearch" placeholder="Search by title..." style="border: none; outline: none; padding-left: 8px; font-size: 0.9rem; width: 200px; flex: 1; min-width: 0;">
                </div>
                <button class="btn-outline" id="exportLogBtn" type="button">Export CSV</button>
            </div>
        </div>

        <div class="log-tabs-panel" id="logFilterTabs">
            <div class="tabs-main">
                <button class="tab-button active" data-filter="all" type="button">All <span class="tab-count" id="count-all">0</span></button>
                <button class="tab-button" data-filter="ordinance" type="button">Ordinance/Resolution <span class="tab-count" id="count-ordinance">0</span></button>
                <button class="tab-button" data-filter="meeting" type="button">Meeting/Events <span class="tab-count" id="count-meeting">0</span></button>
            </div>
            <div class="tabs-archive">
                <button class="tab-button" data-filter="archived" type="button">Archived <span class="tab-count" id="count-archived">0</span></button>
            </div>
        </div>

        <div class="table-responsive" style="margin-top: 16px;">
            <table class="announcement-table" id="announcementTable" style="width: 100%; border-collapse: collapse; background: white; border-radius: 8px; overflow: hidden; box-shadow: 0 1px 3px rgba(0,0,0,0.1);">
                <thead style="background: #f9fafb; border-bottom: 1px solid #e5e7eb;">
                    <tr>
                        <th style="padding: 12px 16px; text-align: left; font-weight: 600; color: #4b5563; font-size: 0.85rem;">Date Sent</th>
                        <th style="padding: 12px 16px; text-align: left; font-weight: 600; color: #4b5563; font-size: 0.85rem;">Type</th>
                        <th style="padding: 12px 16px; text-align: left; font-weight: 600; color: #4b5563; font-size: 0.85rem;">Recipients</th>
                        <th style="padding: 12px 16px; text-align: left; font-weight: 600; color: #4b5563; font-size: 0.85rem;">Title</th>
                        <th style="padding: 12px 16px; text-align: left; font-weight: 600; color: #4b5563; font-size: 0.85rem;">Status</th>
                        <th style="padding: 12px 16px; text-align: left; font-weight: 600; color: #4b5563; font-size: 0.85rem;">Action</th>
                    </tr>
                </thead>
                <tbody id="announcementTableBody">
                    <!-- Table rows populated by JS -->
                </tbody>
            </table>
        </div>
        <div style="display:none;" id="announcementLog"></div>

        <!-- Detailed View Modal -->
        <div id="annModal" style="display: none; position: fixed; inset: 0; background: rgba(0,0,0,0.5); align-items: center; justify-content: center; z-index: 1000;">
            <div style="background: white; border-radius: 8px; width: 600px; max-width: 90%; box-shadow: 0 4px 6px rgba(0,0,0,0.1); display: flex; flex-direction: column;">
                <div style="padding: 16px 20px; border-bottom: 1px solid #e5e7eb; display: flex; justify-content: space-between; align-items: center;">
                    <div style="display: flex; flex-direction: column; gap: 4px;">
                        <h3 id="modalIdLabel" style="margin: 0; font-size: 1.1rem; color: #111827;">ANNOUNCEMENT #1</h3>
                        <div style="display: flex; gap: 12px; font-size: 0.85rem; color: #6b7280;">
                            <span>Status: <strong id="modalStatus" style="color: #059669;">DELIVERED</strong></span>
                            <span id="modalTime">6 days ago</span>
                        </div>
                    </div>
                    <button id="annModalClose" style="background: none; border: none; cursor: pointer; color: #6b7280;">
                        <svg width="24" height="24" fill="none" stroke="currentColor" stroke-width="2"><path d="M6 18L18 6M6 6l12 12"></path></svg>
                    </button>
                </div>
                <div style="padding: 24px 20px; display: flex; flex-direction: column; gap: 12px; font-size: 0.95rem; color: #374151; max-height: 65vh; overflow-y: auto;">
                    <div id="modalCategoryRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Category:</strong> <span id="modalCategory" style="font-weight: 500;"></span></div>
                    <div id="modalTitleRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Title:</strong> <span id="modalTitle"></span></div>
                    <div style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Recipient Group:</strong> <span id="modalRecipients" style="text-transform: capitalize;"></span></div>
                    <div id="modalLocationRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Area / Location:</strong> <span id="modalLocation"></span></div>
                    <div id="modalEffectiveRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Effective Date:</strong> <span id="modalEffective"></span></div>
                    <div id="modalEventDateRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Date & Time:</strong> <span id="modalEventDate"></span></div>
                    <div id="modalContactRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Contact Person:</strong> <span id="modalContact"></span></div>
                    <div id="modalPenaltyRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Penalty / Consequence:</strong> <span id="modalPenalty"></span></div>
                    <div id="modalReferenceRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Reference No:</strong> <span id="modalReference"></span></div>
                    <div id="modalAttachmentRow" style="display: flex; gap: 8px;"><strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Attachment:</strong> <span id="modalAttachment"></span></div>
                    
                    <div style="margin-top: 8px; display: flex; flex-direction: column; gap: 8px;">
                        <strong style="color: #4b5563;">Message Details:</strong>
                        <div id="modalDetails" style="background: #f3f4f6; padding: 16px; border-radius: 8px; border: 1px solid #e5e7eb; white-space: pre-wrap; line-height: 1.5; color: #1f2937;"></div>
                    </div>
                    
                    <div style="display: flex; gap: 8px; margin-top: 8px; padding-top: 16px; border-top: 1px dashed #d1d5db;">
                        <strong style="flex-shrink: 0; width: 180px; color: #4b5563;">Recipients Processed:</strong> 
                        <span id="modalProcessed" style="font-weight: 600; color: #111827;"></span>
                    </div>
                </div>
                <div style="padding: 16px 20px; border-top: 1px solid #e5e7eb; display: flex; justify-content: flex-end; gap: 12px; background: #f9fafb; border-bottom-left-radius: 8px; border-bottom-right-radius: 8px;">
                    <button class="btn-outline" id="modalArchiveBtn" style="padding: 6px 12px; font-size: 0.9rem;">Archive</button>
                    <button class="btn-outline" id="modalDeleteBtn" style="padding: 6px 12px; font-size: 0.9rem; color: #dc2626; border-color: #fca5a5;">Delete</button>
                    <button class="btn-submit-orange" id="modalResendBtn" style="padding: 6px 12px; font-size: 0.9rem;">Resend</button>
                </div>
            </div>
        </div>
        </div> <!-- end history section -->
    </main>
</div>

@section Scripts {
    <script src="https://cdnjs.cloudflare.com/ajax/libs/microsoft-signalr/6.0.1/signalr.min.js"></script>
    <script src="~/js/announcement.js" asp-append-version="true"></script>
}
```

### Views/Home/Feedback.cshtml (607 lines)

```html
@inject ari_final_sa_capstone.Data.ApplicationDbContext DbContext
@{
    ViewData["Title"] = "Community Reports";
    var sessionRole = Context.Session.GetString("UserRole");
    var userRole = !string.IsNullOrEmpty(sessionRole) ? sessionRole : (User != null && User.Identity.IsAuthenticated ? string.Join(", ", (User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value))) : "");

    var totalReports = DbContext.FeedbackMessages.Count(f => f.GroupId == null);
    var newReports = DbContext.FeedbackMessages.Count(f => f.GroupId == null && f.Status == "new");
    var reviewReports = DbContext.FeedbackMessages.Count(f => f.GroupId == null && f.Status == "review");
    var resolvedReports = DbContext.FeedbackMessages.Count(f => f.GroupId == null && (f.Status == "resolved" || f.Status == "archived"));
}

<style>
    .dropdown-content.show {
        display: block !important;
    }
    .blotter [contenteditable="true"] {
        transition: background-color 0.15s ease, outline 0.15s ease;
    }
    .blotter [contenteditable="true"]:hover {
        background-color: rgba(37, 99, 235, 0.05);
        border-radius: 3px;
        cursor: text;
    }
    .blotter [contenteditable="true"]:focus {
        background-color: rgba(37, 99, 235, 0.08);
        border-radius: 3px;
        outline: 1.5px dashed #2563eb !important;
    }
    @@media print {
        .blotter [contenteditable="true"]:hover,
        .blotter [contenteditable="true"]:focus {
            background-color: transparent !important;
            outline: none !important;
        }
        .blotter .narrative {
            border: none !important;
            background: transparent !important;
        }
    }
</style>

<div class="dashboard-shell" id="dashboardShell">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content">
        <header class="topbar">
            <div class="topbar-title-area">
                <h2>Community Reports</h2>
            </div>
            <div class="topbar-meta" style="display:flex; align-items:center; gap: 15px;">

                <span class="stat-badge" id="newBadge">@newReports New</span>
                <span class="date-indicator">
                    <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
                    </svg>
                    <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
                </span>

            </div>
        </header>

        <div class="stat-row">
            <div class="stat" style="cursor: pointer;" onclick="filterByCard('all')" title="Click to view all reports"><div><div class="stat-n" id="s-total" style="color: #1e293b;">@totalReports</div><div class="stat-l">Total Reports</div></div></div>
            <div class="stat" style="cursor: pointer;" onclick="filterByCard('new')" title="Click to view new reports"><div><div class="stat-n" id="s-new" style="color: #1e293b;">@newReports</div><div class="stat-l">New</div></div></div>
            <div class="stat" style="cursor: pointer;" onclick="filterByCard('review')" title="Click to view in-review reports"><div><div class="stat-n" id="s-review" style="color: #1e293b;">@reviewReports</div><div class="stat-l">In Review</div></div></div>
            <div class="stat" style="cursor: pointer;" onclick="filterByCard('archived')" title="Click to view resolved reports"><div><div class="stat-n" id="s-resolved" style="color: #1e293b;">@resolvedReports</div><div class="stat-l">Resolved</div></div></div>
        </div>

        <div class="filters-search-panel" style="display: flex; flex-direction: column; gap: 14px; align-items: stretch;">
            <!-- Search bar row -->
            <div style="display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 12px; width: 100%;">
                <div class="search-wrapper" style="margin: 0; flex: 1; max-width: 380px;">
                    <svg class="search-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <circle cx="11" cy="11" r="8"></circle><line x1="21" y1="21" x2="16.65" y2="16.65"></line>
                    </svg>
                    <input class="search-input" id="searchInput" type="text" placeholder="Search sender, subject, message">
                </div>
            </div>

            <!-- Dropdown filter row -->
            <div class="feedback-filter-bar" style="display: flex; align-items: center; gap: 10px; border-top: 1px solid #f1f5f9; padding-top: 12px; width: 100%; flex-wrap: wrap;">
                <!-- Type of Incident -->
                <div style="display: flex; align-items: center; gap: 6px;">
                    <label for="typeFilter" style="font-size: 11px; font-weight: 700; color: #64748b; text-transform: uppercase; letter-spacing: 0.05em; white-space: nowrap;">Type:</label>
                    <select id="typeFilter" class="filter-dropdown" style="padding: 6px 10px; border-radius: 8px; border: 1px solid #cbd5e1; background: #fff; color: #1e293b; font-size: 13px; font-weight: 500; outline: none; cursor: pointer;">
                        <option value="all">All Types</option>
                        <option value="sos">SOS / Rescue</option>
                        <option value="incident">Incident Report</option>
                        <option value="complaint">Complaint</option>
                        <option value="info">Information</option>
                    </select>
                </div>
                <!-- Priority Level -->
                <div style="display: flex; align-items: center; gap: 6px;">
                    <label for="priorityFilter" style="font-size: 11px; font-weight: 700; color: #64748b; text-transform: uppercase; letter-spacing: 0.05em; white-space: nowrap;">Priority:</label>
                    <select id="priorityFilter" class="filter-dropdown" style="padding: 6px 10px; border-radius: 8px; border: 1px solid #cbd5e1; background: #fff; color: #1e293b; font-size: 13px; font-weight: 500; outline: none; cursor: pointer;">
                        <option value="all">All Priorities</option>
                        <option value="Critical">Critical</option>
                        <option value="High">High</option>
                        <option value="Medium">Medium</option>
                        <option value="Low">Low</option>
                    </select>
                </div>
                <!-- Status -->
                <div style="display: flex; align-items: center; gap: 6px;">
                    <label for="statusFilter" style="font-size: 11px; font-weight: 700; color: #64748b; text-transform: uppercase; letter-spacing: 0.05em; white-space: nowrap;">Status:</label>
                    <select id="statusFilter" class="filter-dropdown" style="padding: 6px 10px; border-radius: 8px; border: 1px solid #cbd5e1; background: #fff; color: #1e293b; font-size: 13px; font-weight: 500; outline: none; cursor: pointer;">
                        <option value="all">All Statuses</option>
                        <option value="new">New</option>
                        <option value="review">In Review</option>
                        <option value="archived">Resolved / Archived</option>
                    </select>
                </div>
                <!-- Clear Filters â€” always visible -->
                <button id="btnClear" type="button" onclick="clearFilters()" style="display: inline-flex; align-items: center; gap: 5px; padding: 6px 12px; border-radius: 8px; border: 1px solid #e2e8f0; background: #f8fafc; color: #64748b; font-size: 12px; font-weight: 600; cursor: pointer; transition: all 0.2s;">
                    <svg width="11" height="11" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg>
                    Clear
                </button>
                <!-- Actions Dropdown (Native HTML Select) -->
                <div style="margin-left: auto;">
                    <select id="nativeActionSelect" 
                            onchange="handleNativeActionSelect(this)" 
                            style="padding: 6px 12px; border-radius: 8px; border: 1px solid #cbd5e1; background: #fff; color: #1e293b; font-size: 13px; font-weight: 600; cursor: pointer; outline: none;">
                        <option value="">Actions</option>
                        <option value="blotter_report">Blotter Report</option>
                        <option value="sms_history">SMS History</option>
                        <option value="simulate">Simulate Report</option>
                        <option value="manage_blocked">Manage Blocked Num</option>
                        <option value="export">Export CSV</option>
                    </select>
                </div>
                <script>
                    function handleNativeActionSelect(selectElement) {
                        var action = selectElement.value;
                        if (action === 'blotter_report') {
                            openAllBlotterReportsModal();
                        } else if (action === 'sms_history') {
                            if (typeof openGlobalSmsHistoryModal === 'function') {
                                openGlobalSmsHistoryModal();
                            }
                        } else if (action === 'simulate') {
                            simulateIncomingReport();
                        } else if (action === 'manage_blocked') {
                            document.getElementById('blockedNumbersModal').classList.remove('hidden');
                            if(typeof loadBlockedNumbers === 'function') loadBlockedNumbers();
                        } else if (action === 'export') {
                            window.location.href = '@Url.Action("ExportFeedbackCsv", "Home")';
                        }
                        // Reset the select dropdown back to default "Actions"
                        selectElement.value = '';
                    }
                </script>
            </div>
        </div>

        <div class="database-container">
            <div class="table-header-meta" style="padding: 14px 20px; border-bottom: 1px solid var(--border-light); font-size: 13px; font-weight: 600; color: var(--text-muted); display: flex; justify-content: space-between;">
                <span id="recCount">0 record</span>
            </div>
            <div class="table-scroll-container">
            <table class="fisherfolk-table">
                <thead>
                    <tr>
                        <th style="width:100px">Priority</th>
                        <th style="width:120px">Category</th>
                        <th>Contact</th>
                        <th style="width:280px">Subject</th>
                        <th style="width:90px">Content</th>
                        <th style="width:120px">Date Sent</th>
                        <th style="width:100px; text-align: right; padding-right: 20px;"></th>
                    </tr>
                </thead>
                <tbody id="tbody"></tbody>
            </table>
            </div>
            <div class="empty-state" id="emptyState" style="display:none">
                <svg width="32" height="32" fill="none" stroke="currentColor" stroke-width="1.5" viewBox="0 0 24 24"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"></path></svg>
                <p>No messages found for your selection.</p>
            </div>
            <div class="pagination">
                <span id="pgInfo">&mdash;</span>
                <div class="pg-btns">
                    <button class="pg-btn" id="btnPrev" onclick="goPage(-1)">&#8592; previous</button>
                    <span id="pgNum" style="font-size:.75rem;font-weight:600;color:#0f172a;padding:0 6px"></span>
                    <button class="pg-btn" id="btnNext" onclick="goPage(1)">next &#8594;</button>
                </div>
            </div>
        </div>

        <div class="modal hidden" id="detailModal">
            <div class="modal-overlay" id="detailModalOverlay"></div>
            <div class="modal-content">
                <div class="modal-header">
                    <h2>Detalye sa Mensahe</h2>
                    <button class="modal-close" id="detailModalCloseButton" type="button" aria-label="Close">&times;</button>
                </div>
                <div id="relatedReportsAlert"></div>
                <div class="modal-body" id="detailBody"></div>
            </div>
        </div>

        <!-- SMS Reply & History Modal -->
        <div class="modal hidden" id="smsReplyHistoryModal" style="z-index: 100050;">
            <div class="modal-overlay" onclick="closeSmsModal()"></div>
            <div class="modal-content" style="max-width: 620px; width: 95%;">
                <div class="modal-header" style="border-bottom: 1px solid #e2e8f0; padding-bottom: 14px;">
                    <div>
                        <h2 style="font-size: 1.15rem; font-weight: 700; margin: 0; color: #0f172a; display: flex; align-items: center; gap: 8px;">
                            <svg width="20" height="20" fill="none" stroke="#2563eb" stroke-width="2" viewBox="0 0 24 24"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>
                            SMS Communications
                        </h2>
                        <p id="smsModalSubtitle" style="font-size: 12px; color: #64748b; margin: 4px 0 0 0;"></p>
                    </div>
                    <button class="modal-close" onclick="closeSmsModal()" type="button" aria-label="Close">&times;</button>
                </div>
                <div class="modal-body" style="padding: 20px 24px; max-height: 75vh; overflow-y: auto;">
                    <!-- Composer Section -->
                    <div style="background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 12px; padding: 16px; margin-bottom: 20px;">
                        <div style="display: flex; justify-content: space-between; align-items: center; margin-bottom: 8px;">
                            <label style="font-size: 12px; font-weight: 700; color: #334155; text-transform: uppercase; letter-spacing: 0.04em;">Send New SMS Reply</label>
                            <span id="smsCharCount" style="font-size: 11px; font-weight: 600; color: #64748b;">0 / 160</span>
                        </div>
                        
                        <!-- Quick Templates -->
                        <div style="display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 10px;">
                            <button type="button" onclick="insertSmsTemplate('acknowledged')" style="font-size: 11px; padding: 4px 10px; background: #fff; border: 1px solid #cbd5e1; border-radius: 6px; color: #475569; cursor: pointer; transition: all 0.15s;">+ Acknowledged</button>
                            <button type="button" onclick="insertSmsTemplate('investigating')" style="font-size: 11px; padding: 4px 10px; background: #fff; border: 1px solid #cbd5e1; border-radius: 6px; color: #475569; cursor: pointer; transition: all 0.15s;">+ Under Investigation</button>
                            <button type="button" onclick="insertSmsTemplate('resolved')" style="font-size: 11px; padding: 4px 10px; background: #fff; border: 1px solid #cbd5e1; border-radius: 6px; color: #475569; cursor: pointer; transition: all 0.15s;">+ Case Resolved</button>
                        </div>

                        <textarea id="smsReplyText" rows="3" maxlength="160" placeholder="Type your SMS reply here (will be sent via GSM Gateway to contact's phone)..." style="width: 100%; border: 1px solid #cbd5e1; border-radius: 8px; padding: 10px; font-size: 13px; font-family: inherit; resize: vertical; box-sizing: border-box; outline: none;"></textarea>

                        <div style="display: flex; justify-content: flex-end; align-items: center; gap: 10px; margin-top: 10px;">
                            <button type="button" id="btnSendSmsReply" onclick="submitSmsReply()" style="background: #2563eb; color: #ffffff; border: none; padding: 8px 16px; border-radius: 8px; font-weight: 600; font-size: 13px; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; box-shadow: 0 1px 2px rgba(37,99,235,0.2);">
                                <svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/></svg>
                                Send SMS
                            </button>
                        </div>
                    </div>

                    <!-- History Section -->
                    <div id="smsHistorySection">
                        <div style="display: flex; justify-content: space-between; align-items: center; margin-bottom: 12px;">
                            <h3 style="font-size: 13px; font-weight: 700; color: #0f172a; margin: 0; text-transform: uppercase; letter-spacing: 0.04em;">
                                Sent Message History
                            </h3>
                            <span id="smsHistoryCountBadge" style="font-size: 11px; font-weight: 600; padding: 2px 8px; border-radius: 12px; background: #e2e8f0; color: #475569;">0 Sent</span>
                        </div>
                        <div id="smsHistoryList" style="display: flex; flex-direction: column; gap: 10px;">
                            <div style="text-align: center; color: #94a3b8; font-size: 13px; padding: 20px;">Loading history...</div>
                        </div>
                    </div>
                </div>
            </div>
        </div>

        <!-- Global SMS History Modal (From Actions Dropdown) -->
        <div class="modal hidden" id="globalSmsHistoryModal" style="z-index: 100050;">
            <div class="modal-overlay" onclick="closeGlobalSmsHistoryModal()"></div>
            <div class="modal-content" style="max-width: 800px; width: 95%;">
                <div class="modal-header" style="border-bottom: 1px solid #e2e8f0; padding-bottom: 14px;">
                    <div>
                        <h2 style="font-size: 1.15rem; font-weight: 700; margin: 0; color: #0f172a; display: flex; align-items: center; gap: 8px;">
                            <svg width="20" height="20" fill="none" stroke="#2563eb" stroke-width="2" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/></svg>
                            Sent SMS Reply History
                        </h2>
                        <p style="font-size: 12px; color: #64748b; margin: 4px 0 0 0;">Complete record of all SMS responses sent to community reports via the Bantay Dagat GSM Gateway</p>
                    </div>
                    <button class="modal-close" onclick="closeGlobalSmsHistoryModal()" type="button" aria-label="Close">&times;</button>
                </div>
                <div class="modal-body" style="padding: 20px 24px; max-height: 75vh; overflow-y: auto;">
                    <div style="display: flex; justify-content: space-between; align-items: center; gap: 12px; margin-bottom: 16px;">
                        <input type="text" id="globalSmsSearchInput" oninput="filterGlobalSmsHistory()" placeholder="Search by recipient phone, reply text, or admin name..." style="flex: 1; padding: 8px 14px; border: 1px solid #cbd5e1; border-radius: 8px; font-size: 13px; outline: none;" />
                        <span id="globalSmsHistoryCountBadge" style="font-size: 12px; font-weight: 600; padding: 4px 12px; border-radius: 12px; background: #e2e8f0; color: #334155; white-space: nowrap;">0 Messages</span>
                    </div>
                    <div id="globalSmsHistoryList" style="display: flex; flex-direction: column; gap: 10px;">
                        <div style="text-align: center; color: #94a3b8; font-size: 13px; padding: 30px;">Loading history...</div>
                    </div>
                </div>
            </div>
        </div>

        <div class="overlay" id="blotterOverlay" style="display: none;">
            <div class="blotter-modal-card">
                <div class="modal-head">
                    <h3>Blotter Form</h3>
                    <button class="btn-close" onclick="closeBlotter()">&#10005;</button>
                </div>
                <div class="blotter" id="blotterBody"></div>
                <div class="modal-foot" style="display: flex; justify-content: flex-end; align-items: center; gap: 8px;">
                    <span id="feedbackBlotterSaveMsg" style="font-size: 13px; font-weight: 600; color: #16a34a; margin-right: auto; display: none;"></span>
                    <button class="btn-secondary" onclick="closeBlotter()">Cancel</button>
                    <button class="btn-secondary" id="btnResetBlotter" onclick="resetBlotter()" style="display:none;">Reset to Default</button>
                    <button class="btn-primary" onclick="window.print()">Print Blotter</button>
                    <button type="button" id="btnSaveBlotterDoneFeedback" onclick="saveBlotterAndMarkDone()" style="background: #16a34a; color: #ffffff; border: none; padding: 8px 18px; border-radius: 6px; font-weight: 600; font-size: 13px; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; box-shadow: 0 2px 4px rgba(22, 163, 74, 0.25);" title="Save blotter and mark as Done">
                        <svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg>
                        Save &amp; Mark as Done
                    </button>
                </div>
            </div>
        </div>

        <!-- All Blotter Reports Modal -->
        <div class="modal hidden" id="allBlotterReportsModal">
            <div class="modal-overlay" onclick="closeAllBlotterReportsModal()"></div>
            <div class="modal-content" style="max-width: 960px; width: 95%; padding: 24px; border-radius: 14px;">
                <div class="modal-header blotter-modal-topbar" style="margin-bottom: 16px; display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 10px; border-bottom: 1px solid #e2e8f0; padding-bottom: 14px;">
                    <div>
                        <h2 style="margin: 0; font-size: 1.25rem; font-weight: 700; color: #1e293b;">Blotter Reports</h2>
                    </div>
                    <div class="blotter-modal-topbar-actions" style="display: flex; align-items: center; gap: 8px; flex-wrap: wrap;">
                        <a href="@Url.Action("Create", "BlotterReport")" style="font-weight: 600; text-decoration: none; padding: 7px 14px; border-radius: 6px; background: #007a70; color: #ffffff; font-size: 13px; display: inline-flex; align-items: center; gap: 4px;">+ New Blotter</a>
                        <a href="@Url.Action("Index", "BlotterReport")" style="font-weight: 600; text-decoration: none; padding: 6px 12px; border-radius: 6px; background: #ffffff; border: 1px solid #cbd5e1; color: #475569; font-size: 13px;">Full Page &nearr;</a>
                        <button class="modal-close" onclick="closeAllBlotterReportsModal()" type="button" aria-label="Close" style="background: none; border: none; font-size: 1.5rem; cursor: pointer; color: #64748b; line-height: 1;">&times;</button>
                    </div>
                </div>
                <div class="modal-body" style="max-height: 65vh; overflow-y: auto;">
                    @{
                        var blotterList = DbContext.BlotterReports.OrderByDescending(b => b.IncidentDate).ToList();
                    }
                    @if (!blotterList.Any())
                    {
                        <div style="text-align: center; padding: 40px 16px; color: #64748b;">
                            <div style="font-size: 2.2rem; margin-bottom: 8px;">&#128203;</div>
                            <div style="font-weight: 600; font-size: 1rem; color: #1e293b;">No Blotter Reports Found</div>
                            <div style="font-size: 0.85rem; margin-top: 4px;">Click "+ New Blotter" to log an incident or generate one from reviewed reports.</div>
                        </div>
                    }
                    else
                    {
                        <div class="table-scroll-container">
                        <table class="table blotter-table" style="width: 100%; min-width: 640px; border-collapse: collapse; font-size: 0.875rem;">
                            <thead>
                                <tr style="border-bottom: 2px solid #e2e8f0; background: #f8fafc; text-align: left;">
                                    <th style="padding: 10px 12px; color: #475569; font-weight: 600;">File No.</th>
                                    <th style="padding: 10px 12px; color: #475569; font-weight: 600;">Date &amp; Time</th>
                                    <th style="padding: 10px 12px; color: #475569; font-weight: 600;">Type of Incident</th>
                                    <th style="padding: 10px 12px; color: #475569; font-weight: 600;">Location</th>
                                    <th style="padding: 10px 12px; color: #475569; font-weight: 600;">Status</th>
                                    <th style="padding: 10px 12px; color: #475569; font-weight: 600; text-align: right;">Action</th>
                                </tr>
                            </thead>
                            <tbody>
                                @foreach (var item in blotterList)
                                {
                                    var bNo = item.IncidentId.ToString("D2");
                                    <tr style="border-bottom: 1px solid #f1f5f9;">
                                        <td style="padding: 12px; font-weight: 700; color: #1e293b;">#@bNo</td>
                                        <td style="padding: 12px; color: #334155; white-space: nowrap;">@item.IncidentDate.ToString("MMM dd, yyyy hh:mm tt")</td>
                                        <td style="padding: 12px;"><span style="background: #e0f2fe; color: #0369a1; padding: 3px 8px; border-radius: 4px; font-weight: 600; font-size: 0.78rem; white-space: nowrap;">@item.IncidentType</span></td>
                                        <td style="padding: 12px; color: #334155;">@item.Location</td>
                                        <td style="padding: 12px;">
                                            <span style="padding: 3px 8px; border-radius: 4px; font-weight: 600; font-size: 0.75rem; white-space: nowrap; background: @(item.Status == "Done" || item.Status == "Closed" ? "#dcfce7" : "#fef3c7"); color: @(item.Status == "Done" || item.Status == "Closed" ? "#166534" : "#92400e");">
                                                @(item.Status == "Done" || item.Status == "Closed" ? "Done" : item.Status)
                                            </span>
                                        </td>
                                        <td style="padding: 12px; text-align: right; white-space: nowrap;">
                                            <button type="button" onclick="closeAllBlotterReportsModal(); openBlotterFromRecord(@item.IncidentId, '@item.IncidentDate.ToString("yyyy-MM-dd HH:mm")', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.IncidentType ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.Location ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.ActionsTaken ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.Outcome ?? ""))', '@Html.Raw(System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(item.ReportSource ?? ""))', @(item.RelatedReportSubmissionId.HasValue ? item.RelatedReportSubmissionId.Value.ToString() : "null"))" style="padding: 5px 12px; background: #2563eb; color: white; border: none; border-radius: 6px; font-weight: 600; font-size: 12px; cursor: pointer; margin-right: 4px;">
                                                View Paper
                                            </button>
                                            @if (item.Status == "Done" || item.Status == "Closed")
                                            {
                                                <button type="button" onclick="toggleBlotterStatusFromFeedback(@item.IncidentId, 'Open')" style="padding: 4px 8px; border: 1px solid #cbd5e1; border-radius: 6px; font-weight: 500; font-size: 12px; color: #64748b; background: #ffffff; cursor: pointer; margin-right: 4px;" title="Reopen this blotter">Reopen</button>
                                            }
                                            else
                                            {
                                                <button type="button" onclick="toggleBlotterStatusFromFeedback(@item.IncidentId, 'Done')" title="Mark this blotter as Done" style="padding: 4px 10px; background: #16a34a; border: none; border-radius: 6px; font-weight: 600; font-size: 12px; color: #ffffff; cursor: pointer; margin-right: 4px; display: inline-flex; align-items: center; gap: 3px;"><svg width="11" height="11" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg>Mark Done</button>
                                            }
                                            <a href="@Url.Action("Edit", "BlotterReport", new { id = item.IncidentId })" style="padding: 4px 8px; border: 1px solid #cbd5e1; border-radius: 6px; font-weight: 500; font-size: 12px; color: #475569; text-decoration: none;">
                                                Edit
                                            </a>
                                        </td>
                                    </tr>
                                }
                            </tbody>
                        </table>
                        </div>
                    }
                </div>
            </div>
        </div>
        <!-- Blocked Numbers Modal -->
        <div class="modal hidden" id="blockedNumbersModal">
            <div class="modal-overlay" onclick="closeBlockedNumbersModal()"></div>
            <div class="modal-content" style="max-width: 600px; padding: 20px;">
                <div class="modal-header" style="margin-bottom: 20px; display: flex; justify-content: space-between; align-items: center;">
                    <h2 style="margin: 0; font-size: 1.25rem;">Blocked Numbers</h2>
                    <button class="modal-close" onclick="closeBlockedNumbersModal()" type="button" aria-label="Close" style="background: none; border: none; font-size: 1.5rem; cursor: pointer;">&times;</button>
                </div>
                <div class="modal-body" style="max-height: 400px; overflow-y: auto;">
                    <div class="table-scroll-container">
                    <table class="table" style="width: 100%; min-width: 480px; text-align: left; border-collapse: collapse; font-size: 0.85rem;">
                        <thead>
                            <tr style="border-bottom: 1px solid #e2e8f0;">
                                <th style="padding: 10px; color: #64748b; font-weight: 600;">Phone Number</th>
                                <th style="padding: 10px; color: #64748b; font-weight: 600;">Reason</th>
                                <th style="padding: 10px; color: #64748b; font-weight: 600;">Blocked Until</th>
                                <th style="padding: 10px; color: #64748b; font-weight: 600;">Action</th>
                            </tr>
                        </thead>
                        <tbody id="blockedNumbersTableBody">
                            <!-- Loaded via JS -->
                        </tbody>
                    </table>
                    </div>
                    <div id="blockedNumbersEmpty" style="text-align: center; padding: 20px; color: #64748b; display: none;">
                        No blocked numbers.
                    </div>
                </div>
            </div>
        </div>
        <!-- Group Review Modal -->
        <div class="modal hidden" id="groupReviewModal">
            <div class="modal-overlay" onclick="closeGroupModal()"></div>
            <div class="modal-content" style="max-width: 1100px; width: 95%; padding: 20px; background: #f8fafc;">
                <div class="modal-header" style="margin-bottom: 20px; display: flex; justify-content: space-between; align-items: center; border-bottom: 1px solid #e2e8f0; padding-bottom: 12px;">
                    <h2 style="margin: 0; font-size: 1.25rem;">Group Review: Related Incidents</h2>
                    <button class="modal-close" onclick="closeGroupModal()" type="button" aria-label="Close" style="background: none; border: none; font-size: 1.5rem; cursor: pointer;">&times;</button>
                </div>
                <div class="modal-body" style="max-height: 60vh; overflow-y: auto; overflow-x: hidden;">
                    <div id="groupContainer" style="display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 14px;">
                        <!-- Cards injected via JS -->
                    </div>
                </div>
                <div style="margin-top: 20px; text-align: right; border-top: 1px solid #e2e8f0; padding-top: 16px;">
                    <button class="btn btn-secondary" onclick="closeGroupModal()" style="margin-right: 8px;">Cancel</button>
                    <button class="btn btn-primary" onclick="mergeGroup()">Merge All into Primary Report</button>
                </div>
            </div>
        </div>
    </main>
</div>

@section Scripts {
    <script>
        window.UserRole = '@userRole';

        function openAllBlotterReportsModal() {
            var modal = document.getElementById('allBlotterReportsModal');
            if (modal) modal.classList.remove('hidden');
        }

        function closeAllBlotterReportsModal() {
            var modal = document.getElementById('allBlotterReportsModal');
            if (modal) modal.classList.add('hidden');
        }

        async function openBlotterFromRecord(id, dateStr, type, location, actions, outcome, source, relatedFeedbackId) {
            window.currentFeedbackBlotterId = id;
            window.currentFeedbackBlotterData = { id, type, location, source, relatedFeedbackId };

            const blotterBody = document.getElementById("blotterBody");
            const btnReset = document.getElementById("btnResetBlotter");
            if (btnReset) btnReset.style.display = "none";

            const msgEl = document.getElementById("feedbackBlotterSaveMsg");
            if (msgEl) {
                msgEl.style.display = "none";
                msgEl.textContent = "";
            }

            const btnDone = document.getElementById("btnSaveBlotterDoneFeedback");
            if (btnDone) {
                btnDone.disabled = false;
                btnDone.innerHTML = `<svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg> Save & Mark as Done`;
                btnDone.style.background = "#16a34a";
            }

            // 1. Try to load synchronized paper from server first so edits from Blotter Reports are preserved!
            let loadedFromServer = false;
            try {
                const res = await fetch(`/BlotterReport/GetPaperContent?id=${id}`);
                const data = await res.json();
                if (data && data.success && data.html) {
                    blotterBody.innerHTML = data.html;
                    loadedFromServer = true;
                }
            } catch (e) {
                console.warn("Could not fetch server blotter paper:", e);
            }

            // 2. Fallback to full contenteditable template if not yet saved on server
            if (!loadedFromServer) {
                const bNoShort = String(id).padStart(2, '0');
                const d = new Date(dateStr);
                const formattedDate = isNaN(d.getTime()) ? dateStr : d.toLocaleDateString('en-US', { year: 'numeric', month: 'long', day: 'numeric' });
                const formattedTime = isNaN(d.getTime()) ? '03:00 PM' : d.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit' });

                const html = `
                <div class="blotter-gov" style="display: flex; align-items: center; justify-content: space-between; border-bottom: 2px solid #000; padding-bottom: 12px; margin-bottom: 20px;">
                  <div class="blotter-logo" style="width: 95px; height: 95px; display: flex; align-items: center; justify-content: center;">
                    <img src="/logo-bantayan.jpg" alt="Bayan ng Bantayan Logo" style="width: 90px; height: 90px; object-fit: contain;">
                  </div>

                  <div style="text-align: center; flex: 1; font-family: 'Times New Roman', Times, serif; line-height: 1.3;">
                    <div contenteditable="true" style="font-size: 14px; font-weight: 500; outline: none;">Republic of the Philippines</div>
                    <div contenteditable="true" style="font-size: 14px; font-weight: 500; outline: none;">Province of Cebu</div>
                    <div contenteditable="true" style="font-size: 15px; font-weight: 700; text-transform: uppercase; outline: none;">Municipality of Bantayan</div>
                    <div contenteditable="true" style="font-size: 14px; font-weight: 600; color: #1e293b; outline: none;">Municipal Agriculturist Office</div>
                    <div contenteditable="true" style="font-size: 15px; font-weight: 700; color: #0f172a; text-transform: uppercase; outline: none;">Bantay Dagat Headquarters</div>
                    <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none;">Brgy. Suba, Bantayan, Cebu</div>
                  </div>

                  <div class="blotter-logo" style="width: 95px; height: 95px; display: flex; align-items: center; justify-content: center;">
                    <img src="/logo-bantaydagat.jpg" alt="Bantay Dagat Logo" style="width: 90px; height: 90px; object-fit: contain;">
                  </div>
                </div>

                <div style="text-align: right; font-weight: bold; margin-bottom: 20px; font-size: 14px; font-family: 'Times New Roman', Times, serif; outline: none;" contenteditable="true">
                  ${formattedDate}
                </div>

                <div class="blotter-meta-grid" style="display: grid; grid-template-columns: 140px 20px 1fr; row-gap: 8px; margin-bottom: 15px; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.4;">
                  <div contenteditable="true" style="font-weight: 500; outline: none;">File no.</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="font-weight: bold; outline: none;">${bNoShort}</div>
                  <div contenteditable="true" style="font-weight: 500; outline: none;">Subject</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="outline: none;">Excerpt from the Municipal Bantay Dagat Blotter Report</div>
                  <div contenteditable="true" style="font-weight: 500; outline: none;">Nature of Case</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="outline: none;">Resolution #33 Ordinance #02 Series of 2020 Section 37 Article 8 (${type || 'Maritime Incident'})</div>
                </div>

                <div style="border-top: 2px solid #000; margin-bottom: 20px;"></div>

                <div class="occurrence-grid" style="display: grid; grid-template-columns: 180px 1fr; gap: 16px; margin-bottom: 20px; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.5; text-align: justify;">
                  <div contenteditable="true" style="font-weight: bold; outline: none;">Time/Date/Place<br>Of Occurrence</div>
                  <div contenteditable="true" style="outline: none;">--At about ${formattedTime} of ${formattedDate} at the vicinity municipal waters off ${location || "Bantayan"}, Cebu.</div>
                  
                  <div contenteditable="true" style="font-weight: bold; outline: none;">Report Source / Apprehended By</div>
                  <div contenteditable="true" style="outline: none;">--${source || "Bantay Dagat Sea Patrol Team"}</div>
                </div>

                <div contenteditable="true" style="font-weight: bold; font-size: 14px; margin-bottom: 8px; font-family: 'Times New Roman', Times, serif; outline: none;">Facts & Actions Taken -</div>
                <div class="narrative" id="blotterNarrativeText" contenteditable="true" style="outline: none; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.6; min-height: 160px; margin-bottom: 40px; text-align: justify; padding: 10px; border: 1px dashed #cbd5e1; border-radius: 4px; background: #f8fafc;">
                  ${actions || "Apprehended unauthorized vessel violating municipal fishing regulations."}
                  <br><br>
                  --[Outcome &amp; Disposition]--<br>
                  ${outcome || "Case resolved and logged under official maritime enforcement records."}
                </div>

                <div class="sig-grid" style="display: grid; grid-template-columns: 1fr 1fr; gap: 40px; font-size: 14px; font-family: 'Times New Roman', Times, serif; margin-top: 50px;">
                  <div>
                    <div contenteditable="true" style="margin-bottom: 35px; outline: none;">Blotter by:</div>
                    <div contenteditable="true" style="font-weight: bold; text-decoration: underline; outline: none; display: inline-block; min-width: 150px;">Julius L. Ejes</div>
                    <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none; margin-top: 4px;">Deputy Officer</div>
                  </div>
                  <div>
                    <div contenteditable="true" style="margin-bottom: 35px; outline: none;">Noted by:</div>
                    <div contenteditable="true" style="font-weight: bold; text-decoration: underline; outline: none; display: inline-block; min-width: 150px;">Niven G. Pesta&ntilde;o</div>
                    <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none; margin-top: 4px;">Bantay Dagat Officer</div>
                  </div>
                </div>`;

                blotterBody.innerHTML = html;
            }

            const overlay = document.getElementById("blotterOverlay");
            if (overlay) {
                overlay.style.display = "flex";
                overlay.classList.add("open");
            }
        }

        async function toggleBlotterStatusFromFeedback(id, newStatus) {
            const formData = new FormData();
            formData.append('id', id);
            formData.append('status', newStatus);

            try {
                const res = await fetch('/BlotterReport/UpdateStatus', {
                    method: 'POST',
                    body: formData
                });
                const data = await res.json();
                if (data.success) {
                    window.location.reload();
                } else {
                    alert(data.message || 'Failed to update blotter status.');
                }
            } catch (err) {
                console.error('Error updating blotter status:', err);
                alert('Failed to update blotter status.');
            }
        }
        
        function simulateIncomingReport() {
            fetch('/api/feedback/simulate', { method: 'POST' })
                .then(res => res.json())
                .then(data => {
                    if (data.success) {
                        if (typeof loadFeedbackFromDb === 'function') {
                            loadFeedbackFromDb(); 
                        } else {
                            window.location.reload();
                        }
                    } else {
                        alert("Failed to simulate report.");
                    }
                })
                .catch(err => {
                    console.error("Error simulating report:", err);
                    alert("Error simulating report.");
                });
        }
    </script>
    <script src="~/js/Feedback.js" asp-append-version="true"></script>
}
```

### Views/Home/FisherfolkInfo.cshtml (246 lines)

```html
@{
    ViewData["Title"] = "Fisherfolk Info";
    var sessionRole = Context.Session.GetString("UserRole");
    var userRole = !string.IsNullOrEmpty(sessionRole) ? sessionRole : (User != null && User.Identity.IsAuthenticated ? string.Join(", ", (User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value))) : "");
}


<div class="dashboard-shell" id="dashboardShell">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content">
        <header class="topbar">
            <div class="topbar-title-area">
                <h2>Fisherfolk Registry</h2>
            </div>
            <div class="topbar-meta">
                <span class="date-indicator">
                    <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
                    </svg>
                    <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
                </span>

            </div>
        </header>

        <!-- ══ FISHERFOLK STATS DASHBOARD ══ -->
        <section class="stats-grid" style="display: grid; grid-template-columns: repeat(4, 1fr); gap: 15px; margin-bottom: 20px;">

            <article class="stat-card" style="padding: 15px; min-height: 0;">
                <p class="stat-title" style="font-size: 0.8rem; margin-bottom: 4px;">Total Registered</p>
                <h3 style="font-size: 1.5rem; margin-bottom: 4px;">@ViewBag.Total</h3>
                <p class="stat-subtext" style="font-size: 0.75rem;">All barangays combined</p>
            </article>

            <article class="stat-card" style="padding: 15px; min-height: 0;">
                <p class="stat-title" style="font-size: 0.8rem; margin-bottom: 4px;">Brgy. Patao</p>
                <h3 style="font-size: 1.5rem; margin-bottom: 4px;">@ViewBag.CountPatao</h3>
                <p class="stat-subtext" style="font-size: 0.75rem;">Registered fisherfolk</p>
            </article>

            <article class="stat-card" style="padding: 15px; min-height: 0;">
                <p class="stat-title" style="font-size: 0.8rem; margin-bottom: 4px;">Brgy. Guiwanon</p>
                <h3 style="font-size: 1.5rem; margin-bottom: 4px;">@ViewBag.CountGuiwanon</h3>
                <p class="stat-subtext" style="font-size: 0.75rem;">Registered fisherfolk</p>
            </article>

            <article class="stat-card" style="padding: 15px; min-height: 0;">
                <p class="stat-title" style="font-size: 0.8rem; margin-bottom: 4px;">Brgy. Sulangan</p>
                <h3 style="font-size: 1.5rem; margin-bottom: 4px;">@ViewBag.CountSulangan</h3>
                <p class="stat-subtext" style="font-size: 0.75rem;">Registered fisherfolk</p>
            </article>

        </section>

        @if (userRole == "FisheriesAdmin" || userRole == "SuperAdmin")
        {
            <div class="directory-header-section" style="display: flex; gap: 10px;">
                <button class="btn-primary" id="btnRegisterLocalFisherman" type="button">
                    <svg fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">
                        <path stroke-linecap="round" stroke-linejoin="round" d="M12 4v16m8-8H4"></path>
                    </svg>
                    Register Local Fisherman
                </button>
            </div>
        }

        <div class="filters-search-panel" style="display: flex; justify-content: flex-start; align-items: center; flex-wrap: wrap; gap: 12px; width: 100%;">
            <div class="barangay-filters" style="display: flex; gap: 8px;">
                <button class="filter-button active" data-filter="all" type="button">All Barangays</button>
                <button class="filter-button" data-filter="Patao" type="button">Barangay Patao</button>
                <button class="filter-button" data-filter="Guiwanon" type="button">Barangay Guiwanon</button>
                <button class="filter-button" data-filter="Sulangan" type="button">Barangay Sulangan</button>
            </div>
            <div class="search-wrapper" style="margin: 0;">
                <svg class="search-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                    <circle cx="11" cy="11" r="8"></circle>
                    <path stroke-linecap="round" stroke-linejoin="round" d="M21 21l-4.35-4.35"></path>
                </svg>
                <input class="search-input" id="directorySearchInput" type="text" placeholder="Search registrations or contacts...">
            </div>
            <a class="btn-outline" id="btnExportCSV" href="@Url.Action("ExportFisherfolkCsv", "Home")" style="margin-left: auto; display: inline-flex; align-items: center; gap: 6px; padding: 6px 14px; font-size: 13px; font-weight: 600; cursor: pointer; text-decoration: none; border-radius: 8px; border: 1px solid #cbd5e1; background: #fff; color: #1e293b;">
                <svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M7 10l5 5 5-5M12 15V3"/></svg>
                Export CSV
            </a>
        </div>

        <div class="database-container">
            <div class="table-scroll-container">
                <table class="fisherfolk-table">
                <thead>
                    <tr>
                        <th>Owner Name</th>
                        <th>Barangay</th>
                        <th>Assigned Vessel</th>
                        <th>Reg Code</th>
                        <th>GSM Mobile</th>
                        <th>License Status</th>
                        <th style="text-align: center;">Actions</th>
                    </tr>
                </thead>
                <tbody id="fisherfolkTableBody"></tbody>
                </table>
            </div>
            
            <div class="table-footer" style="padding: 10px 16px; margin-top: 0; display: flex; flex-direction: column; gap: 4px; border-top: 1px solid #f1f5f9; background: #fff;">
                <span id="activeRecordCount" style="font-size: 13px; color: #475569; font-weight: 500;">Showing 0 of 0 records</span>
                @if (userRole == "FisheriesAdmin" || userRole == "SuperAdmin")
                {
                    <div>
                        <a href="#" id="btnToggleArchiveFooter" style="font-size: 13px; color: #3b82f6; text-decoration: none; font-weight: 500;">
                            <span id="archiveFooterText">View archived</span> (<span id="archiveCountBadge">0</span>) <span id="archiveFooterArrow">&rarr;</span>
                        </a>
                    </div>
                }
            </div>
        </div>

        <section class="panel archive-panel" id="archivePanelSection" style="display: none; margin-top: 20px;">
            <h3>Archived Records</h3>
            <p style="color: var(--text-muted); font-size: 0.95rem; margin-bottom: 20px;">View and permanently delete archived fisherfolk records.</p>
            <div class="database-container">
                <div class="table-scroll-container">
                <table class="fisherfolk-table">
                    <thead>
                        <tr>
                            <th>Owner Name</th>
                            <th>Barangay</th>
                            <th>Assigned Vessel</th>
                            <th>Reg Code</th>
                            <th>GSM Mobile</th>
                            <th>License Status</th>
                            <th style="text-align: center;">Action</th>
                        </tr>
                    </thead>
                    <tbody id="archiveTableBody"></tbody>
                    </table>
            </div>
                <div class="empty-state" id="emptyArchiveState">
                    <p>No archived records</p>
                </div>
            </div>
        </section>

        <div class="modal hidden" id="registerFormModal">
            <div class="modal-overlay" id="formModalOverlay"></div>
            <div class="modal-content">
                <div class="modal-header">
                    <h2>Register Local Fisherman</h2>
                    <button class="modal-close" id="formModalCloseButton" type="button" aria-label="Close">&times;</button>
                </div>
                <div class="modal-body">
                    <form class="fisherfolk-form" id="fisherfolkForm">
                        <span class="panel-pill" id="fisherfolkStatus" style="grid-column: span 2; margin-top: 0; margin-bottom: 10px;">Ready to edit</span>
                        <label class="field-group field-span-2"><span class="field-label">Complete Name</span><input class="field-input" type="text" name="completeName" placeholder="Enter full name" required></label>
                        <label class="field-group field-span-2"><span class="field-label">Address</span><input class="field-input" type="text" name="address" placeholder="House no., street, purok" required></label>
                        <label class="field-group"><span class="field-label">Barangay</span><select class="field-input" name="barangay" required><option value="" selected>Select barangay</option><option value="Patao">Patao</option><option value="Guiwanon">Guiwanon</option><option value="Sulangan">Sulangan</option></select></label>
                        <label class="field-group"><span class="field-label">Birthdate</span><input class="field-input" type="date" name="birthdate" id="birthdateField" required></label>
                        <label class="field-group"><span class="field-label">Age</span><input class="field-input" type="number" name="age" id="ageField" placeholder="Auto-calculated" readonly></label>
                        <label class="field-group"><span class="field-label">Gender</span><select class="field-input" name="gender" required><option value="" selected>Select gender</option><option value="Male">Male</option><option value="Female">Female</option><option value="Other">Other</option></select></label>
                        <label class="field-group"><span class="field-label">Type of Fishing Vessel</span><select class="field-input" name="vesselType" required><option value="" selected>Select vessel type</option><option value="Small Scale">Small Scale</option><option value="Medium Scale">Medium Scale</option><option value="Large Scale">Large Scale</option><option value="Not Applicable">Not Applicable</option></select></label>
                        <label class="field-group"><span class="field-label">Assigned Vessel (Boat Name)</span><input class="field-input" type="text" name="vesselName" placeholder="e.g. M/B Pag-asa" required></label>
                        <label class="field-group"><span class="field-label">Boat Number</span><input class="field-input" type="text" name="boatNumber" placeholder="Enter boat number" required></label>
                        <label class="field-group"><span class="field-label">Fishing License / Permit No.</span><input class="field-input" type="text" name="permitNumber" placeholder="Permit or license number"></label>
                        <label class="field-group field-span-2">
                            <span class="field-label">Ways of Capturing Fishes</span>
                            <input class="field-input" type="text" name="captureMethod" id="captureMethodInput" list="captureMethodOptions" maxlength="200" placeholder="Select or type fishing method..." autocomplete="off" required>
                            <datalist id="captureMethodOptions">
                                <option value="Pamasol / Panagat (Hook &amp; Line)"></option>
                                <option value="Pukot / Pamanti (Gillnet)"></option>
                                <option value="Bubo (Fish Trap)"></option>
                                <option value="Salambaw (Stationary Lift Net)"></option>
                                <option value="Spearfishing (Pana)"></option>
                                <option value="Palangre (Bottom-set Longline)"></option>
                                <option value="Kitang (Longline)"></option>
                                <option value="Bunsod (Fish Corral)"></option>
                                <option value="Laya (Cast Net)"></option>
                                <option value="Baling / Pamasag (Crab / Beach Net)"></option>
                                <option value="Sapyaw / Basnig (Bag / Lift Net)"></option>
                                <option value="Panalapsap (Drift Gillnet)"></option>
                                <option value="Subid / Trolling"></option>
                                <option value="Pang-nokos (Squid Jigging)"></option>
                                <option value="Pahubas / Panginhas (Gleaning)"></option>
                                <option value="Motorized Net Fishing"></option>
                                <option value="Seaweed / Aquaculture Farming"></option>
                                <option value="Not Applicable"></option>
                            </datalist>
                        </label>
                        <label class="field-group"><span class="field-label">Contact Number</span><input class="field-input" type="tel" name="contactNumber" placeholder="09xx xxx xxxx"></label>
                        <label class="field-group"><span class="field-label">Registration Status</span><select class="field-input" name="registrationStatus" required><option value="" selected>Select status</option><option value="Active">Active</option><option value="Inactive">Inactive</option></select></label>
                        <div class="form-actions field-span-2">
                            <button class="form-btn form-btn-submit" type="submit">Save Fisherfolk Info</button>
                            <button class="form-btn form-btn-reset" type="reset" id="formResetButton">Reset</button>
                        </div>
                    </form>
                </div>
            </div>
        </div>

        <div class="modal hidden" id="fisherfolkDetailModal">
            <div class="modal-overlay" id="modalOverlay"></div>
            <div class="modal-content">
                <div class="modal-header">
                    <h2>Fisherfolk Details</h2>
                    <button class="modal-close" id="modalCloseButton" type="button" aria-label="Close">&times;</button>
                </div>
                <div class="modal-body">
                    <div class="detail-section">
                        <div class="detail-row">
                            <div class="detail-item"><span class="detail-label">Complete Name</span><span class="detail-value" id="detailName">-</span></div>
                            <div class="detail-item"><span class="detail-label">Age</span><span class="detail-value" id="detailAge">-</span></div>
                            <div class="detail-item"><span class="detail-label">Gender</span><span class="detail-value" id="detailGender">-</span></div>
                        </div>
                        <div class="detail-row">
                            <div class="detail-item full"><span class="detail-label">Address</span><span class="detail-value" id="detailAddress">-</span></div>
                        </div>
                        <div class="detail-row">
                            <div class="detail-item"><span class="detail-label">Barangay</span><span class="detail-value" id="detailBarangay">-</span></div>
                            <div class="detail-item"><span class="detail-label">Contact Number</span><span class="detail-value" id="detailContact">-</span></div>
                            <div class="detail-item"><span class="detail-label">Birthdate</span><span class="detail-value" id="detailBirthdate">-</span></div>
                        </div>
                        <div class="detail-row">
                            <div class="detail-item"><span class="detail-label">Assigned Vessel (Boat Name)</span><span class="detail-value" id="detailVesselName">-</span></div>
                            <div class="detail-item"><span class="detail-label">Vessel Type</span><span class="detail-value" id="detailVesselType">-</span></div>
                            <div class="detail-item"><span class="detail-label">Boat Number</span><span class="detail-value" id="detailBoatNumber">-</span></div>
                        </div>
                        <div class="detail-row">
                            <div class="detail-item"><span class="detail-label">Fishing License / Permit No.</span><span class="detail-value" id="detailPermit">-</span></div>
                            <div class="detail-item"><span class="detail-label">Capture Method</span><span class="detail-value" id="detailMethod">-</span></div>
                            <div class="detail-item"><span class="detail-label">Registration Status</span><span class="detail-value status-badge" id="detailStatus">-</span></div>
                        </div>
                    </div>
                </div>
            </div>
        </div>
    </main>
</div>

@section Scripts {
    <script>
        window.UserRole = '@userRole';
    </script>
    <script src="~/js/fisherfolk-info.js" asp-append-version="true"></script>
}
```

### Views/Home/Index.cshtml (472 lines)

```html
@{
    ViewData["Title"] = "Overview";
    var sessionRole = Context?.Session?.GetString("UserRole");
    var displayRole = !string.IsNullOrEmpty(sessionRole) ? sessionRole : (User != null && User.Identity.IsAuthenticated ? string.Join(", ", (User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value))) : "");
    var isSuperAdmin = displayRole == "SuperAdmin";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content">
        <header class="topbar">
            <div class="topbar-title-area">
                <h2>Dashboard</h2>
            </div>
            <div class="topbar-meta">
                <span class="date-indicator">
                    <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
                    </svg>
                    <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
                </span>

            </div>
        </header>

        <section class="stats-grid">
            <article class="stat-card">
                <p class="stat-title">Registered Fisherfolk</p>
                <h3 id="stat-fisherfolk">@ViewBag.TotalFisherfolk</h3>
                <p class="stat-subtext positive" id="stat-fisherfolk-sub">Active Registry</p>
            </article>
            <article class="stat-card">
                <p class="stat-title">Community Reports</p>
                <h3 id="stat-reports">0</h3>
                <p class="stat-subtext negative" id="stat-reports-sub">0 New Reports</p>
            </article>
            <article class="stat-card">
                <p class="stat-title">Daily Announcements</p>
                <h3 id="stat-announcements">@ViewBag.DeliveryRate%</h3>
                <p class="stat-subtext" id="stat-announcements-sub">Overall Delivery Rate</p>
            </article>
        </section>

        @if (isSuperAdmin)
        {
            <div style="margin-top: 30px; margin-bottom: 20px; border-bottom: 2px solid #e5e7eb; padding-bottom: 10px;">
                <h3 style="color: #1f2937; margin: 0; font-size: 1.25rem;">Analytics & Diagrams</h3>
            </div>
            
            <section class="content-grid" style="grid-template-columns: 1fr 1fr 1fr; gap: 20px;">
                <article class="panel">
                    <div class="panel-header" style="border-bottom: 1px solid #f3f4f6; padding-bottom: 12px; margin-bottom: 10px;">
                        <h3 style="font-size: 1rem; color: #4b5563;">Fisherfolk Info</h3>
                    </div>
                    <div style="padding: 10px; height: 260px; display: flex; justify-content: center; align-items: center;">
                        <canvas id="fisherfolkChart"></canvas>
                    </div>
                </article>
                
                <article class="panel">
                    <div class="panel-header" style="border-bottom: 1px solid #f3f4f6; padding-bottom: 12px; margin-bottom: 10px;">
                        <h3 style="font-size: 1rem; color: #4b5563;">Announcements</h3>
                    </div>
                    <div style="padding: 10px; height: 260px; display: flex; justify-content: center; align-items: center;">
                        <canvas id="announcementChart"></canvas>
                    </div>
                </article>

                <article class="panel">
                    <div class="panel-header" style="border-bottom: 1px solid #f3f4f6; padding-bottom: 12px; margin-bottom: 10px;">
                        <h3 style="font-size: 1rem; color: #4b5563;">Community Reports</h3>
                    </div>
                    <div style="padding: 10px; height: 260px; display: flex; justify-content: center; align-items: center;">
                        <canvas id="reportsChart"></canvas>
                    </div>
                </article>
            </section>
        }
        else
        {
        <section class="content-grid">
            <article class="panel">
                <div class="panel-header">
                    <h3>Recent community reports</h3>
                    <a class="panel-link" asp-controller="Home" asp-action="Feedback">Open Community Reports</a>
                </div>

                <div class="report-list">
                    <div class="list-item new-report">
                        <span class="list-dot red"></span>
                        <div>
                            <div class="report-heading">
                                <p class="item-title">Naa mi nadunggan nga kusog nga buto sa dagat duol sa Barangay Patao, basin naay naggamit og dinamita.</p>
                                <span class="report-badge">Bag-o</span>
                            </div>
                            <p class="item-meta">Gipadala ni 0917 842 3156 &middot; 2h ago</p>
                        </div>
                    </div>
                    <div class="list-item new-report">
                        <span class="list-dot amber"></span>
                        <div>
                            <div class="report-heading">
                                <p class="item-title">Nakita namo nga pino kaayo og mata ang pukot nga gigamit duol sa Barangay Kabac.</p>
                                <span class="report-badge">Bag-o</span>
                            </div>
                            <p class="item-meta">Gipadala ni 0928 554 1073 &middot; 5h ago</p>
                        </div>
                    </div>
                    <div class="list-item new-report">
                        <span class="list-dot red"></span>
                        <div>
                            <div class="report-heading">
                                <p class="item-title">Naay dakong sakayan nga nisulod sa municipal waters duol sa Barangay Sulangan bisan murag dili rehistrado diri.</p>
                                <span class="report-badge">Bag-o</span>
                            </div>
                            <p class="item-meta">Gipadala ni 0951 663 2480 &middot; 8h ago</p>
                        </div>
                    </div>
                    <div class="list-item">
                        <span class="list-dot blue"></span>
                        <div>
                            <div class="report-heading">
                                <p class="item-title">Naa pay nangisda sulod sa protected area sa Barangay Patao gabii.</p>
                            </div>
                            <p class="item-meta">Gipadala ni 0936 214 7895 &middot; 1d ago</p>
                        </div>
                    </div>
                </div>
                </article>

            <article class="panel">
                <div class="panel-header plain">
                    <h3>Latest announcements</h3>
                    <a class="panel-link" asp-controller="Home" asp-action="Announcement">Open Announcement Center</a>
                </div>

                <div class="announcement-list">
                    <div class="list-item">
                        <span class="list-dot blue"></span>
                        <div>
                            <p class="item-title">No-fishing zone notice &mdash; Barangay Patao</p>
                            <p class="item-meta">GSM broadcast sent to all fisherfolk &middot; May 4</p>
                        </div>
                    </div>
                    <div class="list-item">
                        <span class="list-dot blue"></span>
                        <div>
                            <p class="item-title">Patrol advisory &mdash; northern coastal zone</p>
                            <p class="item-meta">GSM broadcast sent &middot; May 4</p>
                        </div>
                    </div>
                    <div class="list-item">
                        <span class="list-dot blue"></span>
                        <div>
                            <p class="item-title">Closed season reminder &mdash; municipal waters</p>
                            <p class="item-meta">Sent to licensed fishers &middot; May 3</p>
                        </div>
                    </div>
                    <div class="list-item">
                        <span class="list-dot green"></span>
                        <div>
                            <p class="item-title">Rescue hotline reminder &mdash; Bantayan municipality</p>
                            <p class="item-meta">Posted for registered fisherfolk &middot; May 2</p>
                        </div>
                    </div>
                </div>
                
            </article>
        </section>
        }

        <!-- ANALYTICS DASHBOARD CONTENT COMBINED -->
        <style>
            .dashboard-container { display: flex; flex-direction: column; gap: 20px; margin-top: 20px; }
            .metric-card { background: #fff; border: 1px solid #e2e8f0; border-radius: 12px; padding: 24px; box-shadow: 0 1px 3px rgba(0,0,0,0.05); }
            .metric-title { color: #64748b; font-weight: 600; font-size: 0.9rem; margin-bottom: 12px; }
            .metric-value { color: #0f172a; font-size: 2.2rem; font-weight: 700; margin: 0 0 12px 0; }
            .metric-subtext { font-size: 0.85rem; color: #94a3b8; }
            .metric-trend { padding: 4px 8px; border-radius: 4px; font-weight: 600; font-size: 0.75rem; margin-right: 6px; }
            .trend-up { background: #dcfce7; color: #166534; }
            .trend-down { background: #fee2e2; color: #991b1b; }
            .chart-card { background: #fff; border: 1px solid #e2e8f0; border-radius: 12px; padding: 24px; box-shadow: 0 1px 3px rgba(0,0,0,0.05); height: 100%; display: flex; flex-direction: column; }
            .chart-header { display: flex; justify-content: space-between; align-items: center; margin-bottom: 20px; }
            .chart-title { color: #0f172a; font-weight: 700; font-size: 1.1rem; margin: 0; }
            .row-middle { display: grid; grid-template-columns: 2fr 1fr; gap: 20px; }
            .row-bottom { display: grid; grid-template-columns: 1fr 1fr 1fr; gap: 20px; }
            @@media (max-width: 1024px) { .row-middle, .row-bottom { grid-template-columns: 1fr; } .top-metrics-grid { grid-template-columns: 1fr 1fr !important; } }
            @@media (max-width: 768px) {
                .top-metrics-grid {
                    display: flex !important;
                    flex-direction: row !important;
                    flex-wrap: nowrap !important;
                    overflow-x: auto !important;
                    overflow-y: hidden !important;
                    -webkit-overflow-scrolling: touch !important;
                    scroll-snap-type: x proximity !important;
                    gap: 12px !important;
                    padding: 2px 2px 10px 2px !important;
                }
                .top-metrics-grid > .metric-card {
                    flex: 0 0 72% !important;
                    min-width: 185px !important;
                    max-width: 245px !important;
                    padding: 14px 16px !important;
                    scroll-snap-align: start !important;
                }
                .top-metrics-grid .metric-value { font-size: 1.55rem !important; margin-bottom: 6px !important; }
                .top-metrics-grid .metric-title { font-size: 0.8rem !important; margin-bottom: 6px !important; }
                .top-metrics-grid .metric-subtext { font-size: 0.75rem !important; }
                .chart-card { padding: 14px !important; }
                .chart-header { margin-bottom: 12px !important; }
            }
        </style>

        <div class="dashboard-container">
            <div class="top-metrics-grid" style="display: grid; grid-template-columns: repeat(4, 1fr); gap: 20px;">
                <div class="metric-card">
                    <div class="metric-title">Total Incidents</div>
                    <h3 class="metric-value">@ViewBag.TotalIncidents</h3>
                    <div class="metric-subtext">
                        @if (ViewBag.IncidentsTrend >= 0) { <span class="metric-trend trend-up">&uarr; @ViewBag.IncidentsTrend%</span> } 
                        else { <span class="metric-trend trend-down">&darr; @Math.Abs(ViewBag.IncidentsTrend)%</span> }
                        Compared to last month
                    </div>
                </div>
                <div class="metric-card">
                    <div class="metric-title">Avg Response Time</div>
                    <h3 class="metric-value">@ViewBag.AvgResponseTime <span style="font-size:1.2rem; color:#64748b;">min</span></h3>
                    <div class="metric-subtext">
                        @if (ViewBag.ResponseTimeTrend >= 0) { <span class="metric-trend trend-down">&uarr; @ViewBag.ResponseTimeTrend%</span> } 
                        else { <span class="metric-trend trend-up">&darr; @Math.Abs(ViewBag.ResponseTimeTrend)%</span> }
                        Compared to last month
                    </div>
                </div>
                <div class="metric-card">
                    <div class="metric-title">Enforcement Rate</div>
                    <h3 class="metric-value">@ViewBag.EnforcementRate%</h3>
                    <div class="metric-subtext">
                        @if (ViewBag.EnforcementTrend >= 0) { <span class="metric-trend trend-up">&uarr; @ViewBag.EnforcementTrend%</span> } 
                        else { <span class="metric-trend trend-down">&darr; @Math.Abs(ViewBag.EnforcementTrend)%</span> }
                        Compared to last month
                    </div>
                </div>
                <div class="metric-card">
                    <div class="metric-title">SMS Delivery Ratio</div>
                    <h3 class="metric-value">@ViewBag.DeliveryRate%</h3>
                    <div class="metric-subtext">
                        @if (ViewBag.DeliveryTrend >= 0) { <span class="metric-trend trend-up">&uarr; @ViewBag.DeliveryTrend%</span> } 
                        else { <span class="metric-trend trend-down">&darr; @Math.Abs(ViewBag.DeliveryTrend)%</span> }
                        Compared to last month
                    </div>
                </div>
            </div>

            <div class="row-middle">
                <div class="chart-card">
                    <div class="chart-header">
                        <h3 class="chart-title">Incidents Over Time</h3>
                        <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
                    </div>
                    <div style="flex: 1; position: relative; min-height: 250px;">
                        <canvas id="timeLineChart"></canvas>
                    </div>
                </div>
                <div class="chart-card">
                    <div class="chart-header">
                        <h3 class="chart-title">Incidents by Barangay</h3>
                        <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
                    </div>
                    <div style="flex: 1; position: relative; min-height: 250px;">
                        <canvas id="bgyBarChart"></canvas>
                    </div>
                </div>
            </div>

            <div class="row-bottom">
                <div class="chart-card">
                    <div class="chart-header">
                        <h3 class="chart-title">Registered Fisherfolk</h3>
                        <span style="color:#94a3b8; font-size:1.2rem;">&middot;&middot;&middot;</span>
                    </div>
                    <div style="flex: 1; position: relative; min-height: 250px; display:flex; flex-direction:column; justify-content:center; align-items:center;">
                        <div style="width: 100%; height: 180px; position: relative;">
                            <canvas id="fisherfolkGaugeChart"></canvas>
                        </div>
                        <div style="text-align: center; margin-top: -40px;">
                            <h2 style="margin:0; font-size: 2.2rem; font-weight: 700; color: #0f172a;">@ViewBag.TotalFisherfolk</h2>
                            <span style="color: #64748b; font-size: 0.95rem;">Total Users</span>
                        </div>
                    </div>
                </div>
            </div>
        </div>

    </main>
</div>

@section Scripts {
    <script src="~/js/overview-sync.js" asp-append-version="true"></script>
    <script src="https://cdn.jsdelivr.net/npm/chart.js"></script>
    <script>
        document.addEventListener('DOMContentLoaded', function() {
            // Analytics Dashboard Charts
            // 1. Line Chart
            const timeLabels = @Html.Raw(ViewBag.TimeLabels ?? "[]");
            const timeData = @Html.Raw(ViewBag.TimeData ?? "[]");
            if (document.getElementById('timeLineChart')) {
                new Chart(document.getElementById('timeLineChart').getContext('2d'), {
                    type: 'line',
                    data: {
                        labels: timeLabels,
                        datasets: [{
                            label: 'Incidents',
                            data: timeData,
                            borderColor: '#10b981',
                            backgroundColor: 'rgba(16, 185, 129, 0.1)',
                            borderWidth: 2,
                            fill: true,
                            tension: 0.4
                        }]
                    },
                    options: {
                        responsive: true,
                        maintainAspectRatio: false,
                        plugins: { legend: { display: false } },
                        scales: {
                            y: { beginAtZero: true, grid: { borderDash: [4, 4] }, border: { display: false } },
                            x: { grid: { display: false }, border: { display: false } }
                        }
                    }
                });
            }

            // 2. Horizontal Bar Chart
            const bgyLabels = @Html.Raw(ViewBag.BarangayLabels ?? "[]");
            const bgyData = @Html.Raw(ViewBag.BarangayData ?? "[]");
            if (document.getElementById('bgyBarChart')) {
                new Chart(document.getElementById('bgyBarChart').getContext('2d'), {
                    type: 'bar',
                    data: {
                        labels: bgyLabels,
                        datasets: [{
                            label: 'Incidents',
                            data: bgyData,
                            backgroundColor: '#0f766e',
                            barThickness: 12,
                            borderRadius: 6
                        }]
                    },
                    options: {
                        indexAxis: 'y',
                        responsive: true,
                        maintainAspectRatio: false,
                        plugins: { legend: { display: false } },
                        scales: {
                            x: { beginAtZero: true, grid: { borderDash: [4, 4] }, border: { display: false } },
                            y: { grid: { display: false }, border: { display: false } }
                        }
                    }
                });
            }


            // 5. Gauge Chart
            const totalFisherfolk = @Html.Raw(ViewBag.TotalFisherfolk ?? 0);
            const target = 5000;
            const remainder = target - totalFisherfolk > 0 ? target - totalFisherfolk : 0;
            if (document.getElementById('fisherfolkGaugeChart')) {
                new Chart(document.getElementById('fisherfolkGaugeChart').getContext('2d'), {
                    type: 'doughnut',
                    data: {
                        datasets: [{
                            data: [totalFisherfolk, remainder],
                            backgroundColor: ['#0f766e', '#f1f5f9'],
                            borderWidth: 0,
                            circumference: 180,
                            rotation: 270
                        }]
                    },
                    options: {
                        responsive: true,
                        maintainAspectRatio: false,
                        cutout: '85%',
                        plugins: {
                            legend: { display: false },
                            tooltip: { enabled: false }
                        }
                    }
                });
            }
        });
    </script>
    
    @if (isSuperAdmin)
    {
        <script>
            document.addEventListener('DOMContentLoaded', function() {
                // Fisherfolk Chart (Pie)
                var rawF = localStorage.getItem('bantay-dagat-fisherfolk-database');
                var countF = 3;
                if (rawF) {
                    try { 
                        var dataF = JSON.parse(rawF);
                        countF = dataF.length;
                    } catch(e) {}
                }
                
                var ctxF = document.getElementById('fisherfolkChart').getContext('2d');
                new Chart(ctxF, {
                    type: 'pie',
                    data: {
                        labels: ['Active Fisherfolk', 'Pending Verification', 'Archived'],
                        datasets: [{
                            data: [countF, 2, 1], // Uses actual active count + some mockup data for pending/archived
                            backgroundColor: ['#3b82f6', '#f59e0b', '#6b7280']
                        }]
                    },
                    options: { responsive: true, maintainAspectRatio: false }
                });

                // Announcements Chart
                var rawA = localStorage.getItem('bantay-dagat-announcements');
                var countA = 2;
                if (rawA) {
                    try { countA = JSON.parse(rawA).length; } catch(e) {}
                }
                var ctxA = document.getElementById('announcementChart').getContext('2d');
                new Chart(ctxA, {
                    type: 'doughnut',
                    data: {
                        labels: ['Sent', 'Pending'],
                        datasets: [{
                            data: [countA, 1], // Demo data for pending
                            backgroundColor: ['#10b981', '#fbbf24']
                        }]
                    },
                    options: { 
                        responsive: true, 
                        maintainAspectRatio: false,
                        cutout: '60%'
                    }
                });

                // Community Reports Chart
                fetch('/api/feedback').then(res => res.json()).then(itemsR => {
                    var countR = itemsR.length || 0;
                    var ctxR = document.getElementById('reportsChart').getContext('2d');
                    new Chart(ctxR, {
                        type: 'bar',
                        data: {
                            labels: ['Received'],
                            datasets: [{
                                label: 'Total Reports',
                                data: [countR],
                                backgroundColor: ['#ef4444']
                            }]
                        },
                        options: { 
                            responsive: true, 
                            maintainAspectRatio: false,
                            plugins: { legend: { display: false } },
                            scales: { y: { beginAtZero: true, ticks: { stepSize: 1 } } }
                        }
                    });
                }).catch(e => console.error("Error loading community reports chart data:", e));
            });
        </script>
    }
}
```

### Views/Home/Privacy.cshtml (7 lines)

```html
@{
    ViewData["Title"] = "Privacy Policy";
}
<h1>@ViewData["Title"]</h1>

<p>Use this page to detail your site's privacy policy.</p>
```

### Views/Home/SMSOperations.cshtml (970 lines)

```html
@{
    ViewData["Title"] = "SMS Operations";
    var userRole = Context.Session.GetString("UserRole") ?? "";
}

<div class="dashboard-shell" id="dashboardShell" style="height: 100vh; overflow: hidden; display: flex;">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content">
        <header class="topbar">
            <div class="topbar-title-area">
                <h2>SMS Operations</h2>
            </div>
            <div class="topbar-meta">
                <span class="date-indicator">
                    <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
                    </svg>
                    <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
                </span>
            </div>
        </header>

        <div class="sms-ops-cards-grid" style="display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 20px; margin-bottom: 24px;">
            
            <!-- SMS Activity -->
            <div class="panel" style="padding: 20px;">
                <div class="panel-header" style="margin-bottom:15px; border:none; padding:0;">
                    <h3 style="margin:0; display:flex; align-items:center; gap:8px;">
                        <svg width="20" height="20" fill="none" stroke="#64748b" stroke-width="2" viewBox="0 0 24 24"><path d="M22 2L11 13M22 2l-7 20-4-9-9-4 20-7z"/></svg>
                        Today's SMS Activity
                    </h3>
                </div>
                <ul style="list-style:none; padding:0; margin:0; color:#475569; line-height: 1.8;">
                    <li style="display:flex; justify-content:space-between;"><span>SMS Sent Today:</span> <strong style="color:#0f172a;" id="sms-sent-today">@ViewBag.SmsSentToday</strong></li>
                    <li style="display:flex; justify-content:space-between;"><span>SMS Received Today:</span> <strong style="color:#0f172a;">@ViewBag.SmsReceivedToday</strong></li>
                    <li style="display:flex; justify-content:space-between;"><span>Delivery Success Rate:</span> <strong style="color:#0f172a;" id="sms-success-rate">@ViewBag.SuccessRate</strong></li>
                    <li style="display:flex; justify-content:space-between;"><span>Failed Messages:</span> <strong style="color:#0f172a;" id="sms-failed-today">@ViewBag.SmsFailedToday</strong></li>
                    <li style="display:flex; justify-content:space-between;"><span>Avg Delivery Time:</span> <strong style="color:#0f172a;">~2-7 seconds</strong></li>
                </ul>
            </div>

            <!-- SMS Credits & SIM Balance -->
            <div class="panel" style="padding: 20px;">
                <div class="panel-header" style="margin-bottom:12px; border:none; padding:0; display:flex; justify-content:space-between; align-items:center; gap:8px;">
                    <h3 style="margin:0; display:flex; align-items:center; gap:8px;">
                        <svg width="20" height="20" fill="none" stroke="#64748b" stroke-width="2" viewBox="0 0 24 24"><rect x="2" y="5" width="20" height="14" rx="2" ry="2"/><line x1="2" y1="10" x2="22" y2="10"/></svg>
                        SMS Credits &amp; SIM Balance
                    </h3>
                </div>
                <ul style="list-style:none; padding:0; margin:0; color:#475569; line-height: 1.7; font-size:0.9rem;">
                    <li style="display:flex; justify-content:space-between; gap:8px;">
                        <span>Sent This Month:</span>
                        <strong style="color:#0f172a;" id="sms-used-month">@ViewBag.SmsUsedThisMonth SMS</strong>
                    </li>
                    <li style="display:flex; justify-content:space-between; gap:8px;">
                        <span>Last Checked:</span>
                        <strong id="sim-balance-time" style="color:#64748b; font-weight:500;">@ViewBag.LastBalanceCheckedAt</strong>
                    </li>
                </ul>
                <div id="sim-balance-box" style="margin-top: 10px; padding: 10px 12px; background:#f8fafc; border:1px solid #e2e8f0; border-radius:8px; color:#0f172a; font-size:0.84rem; line-height:1.45; word-break:break-word;">
                    <span style="display:block; font-size:0.72rem; font-weight:700; text-transform:uppercase; letter-spacing:0.04em; color:#64748b; margin-bottom:3px;">SIM Balance / Promo Reply</span>
                    <span id="sim-balance-text">@ViewBag.SimBalanceText</span>
                </div>
                <div style="margin-top: 10px; display:flex; gap:6px; align-items:center; flex-wrap:wrap;">
                    <select id="simBalanceMethod" style="flex:1 1 135px; min-width:0; padding:6px 8px; border:1px solid #cbd5e1; border-radius:6px; font-size:0.8rem; background:#fff; color:#1e293b;">
                        <option value="ussd|*143#">Globe / TM USSD (*143#)</option>
                        <option value="ussd|*123#">Smart / TNT USSD (*123#)</option>
                        <option value="sms|globe_sms">Globe / TM SMS (BAL → 222)</option>
                        <option value="sms|smart_sms">Smart / TNT SMS (?1515 → 214)</option>
                    </select>
                    <button type="button" id="btnCheckSimBalance" class="btn-primary" style="padding:6px 12px; font-size:0.8rem; min-height:34px; width:auto !important; flex:0 0 auto;">
                        Check Balance
                    </button>
                </div>
                <p style="margin:8px 0 0 0; font-size:0.74rem; color:#64748b;">
                    Queries SIM900 via <code>AT+CUSD</code> / Carrier SMS, or view promo expiry in GlobeOne / Smart App.
                </p>
            </div>

            <!-- GSM Gateway Status -->
            <div class="panel" style="padding: 20px; display: flex; flex-direction: column; justify-content: center; border: 1px solid #e2e8f0; border-radius: 12px; box-shadow: 0 4px 6px -1px rgba(0, 0, 0, 0.1);">
                <p style="color: #64748b; font-size: 1.1rem; margin-bottom: 8px;">GSM Gateway Status</p>
                @if (ViewBag.HardwareStatus == "Online")
                {
                    <h3 id="stat-gsm-status" style="color: #22c55e; font-size: 3.2rem; font-weight: 700; margin: 5px 0;">Online</h3>
                }
                else
                {
                    <h3 id="stat-gsm-status" style="color: #ef4444; font-size: 3.2rem; font-weight: 700; margin: 5px 0;">Offline</h3>
                }
                <p id="stat-gsm-sub" style="color: #64748b; font-size: 1rem; margin: 0;">@ViewBag.HardwareMessage</p>
            </div>
        </div>

        <!-- Recent SMS Log Section -->
        <div class="panel" style="padding: 20px;">
            <div class="panel-header" style="border-bottom:1px solid #e2e8f0; padding-bottom:15px; margin-bottom:15px;">
                <h3 style="margin:0; display:flex; align-items:center; gap:8px;">
                    <svg width="20" height="20" fill="none" stroke="#64748b" stroke-width="2" viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/><polyline points="10 9 9 9 8 9"/></svg>
                    Recent SMS Log
                </h3>
                <div class="sms-log-toolbar" style="display:flex; gap:10px; align-items:flex-end; flex-wrap:wrap;">
                    <div class="sms-date-range">
                        <div class="sms-date-field">
                            <label for="smsDateFrom" class="sms-date-label">From Date</label>
                            <input type="date" id="smsDateFrom" class="sms-date-input">
                        </div>
                        <span class="sms-date-sep">to</span>
                        <div class="sms-date-field">
                            <label for="smsDateTo" class="sms-date-label">To Date</label>
                            <input type="date" id="smsDateTo" class="sms-date-input">
                        </div>
                    </div>
                    <div class="sms-toolbar-actions">
                        <button id="btnClearSmsDates" type="button" class="btn-outline" style="display:none; width:auto !important; min-height:32px !important; padding:6px 10px !important; font-size:0.78rem !important;">Clear</button>
                        <button id="btnExportReport" class="btn-outline">Export Report</button>
                        <button id="btnRetryFailed" class="btn-primary">Retry Failed</button>
                    </div>
                </div>
            </div>

            <!-- Inline status banner for retry feedback -->
            <div id="retryStatusBanner" style="display:none; margin-bottom:14px; padding:10px 14px; border-radius:8px; font-size:0.88rem; align-items:center; justify-content:space-between; gap:12px;">
                <span id="retryStatusBannerText"></span>
                <button type="button" id="btnDismissRetryBanner" style="background:none; border:none; cursor:pointer; font-size:1rem; line-height:1; color:inherit; padding:0 4px;" aria-label="Dismiss">&times;</button>
            </div>

            <!-- Tabs -->
            <div class="sms-ops-tabs" style="display:flex; gap:15px; margin-bottom:15px; border-bottom:1px solid #f1f5f9; padding-bottom:10px;">
                <button id="btnSentMessages" style="background:none; border:none; padding:5px 10px; color:#0f172a; border-bottom:2px solid #0f172a; cursor:pointer;">View Sent Messages</button>
                <button id="btnReceivedMessages" style="background:none; border:none; padding:5px 10px; color:#64748b; border-bottom:2px solid transparent; cursor:pointer;">View Received Messages</button>
            </div>

            <!-- Table -->
            <div class="table-scroll-container">
            <table class="fisherfolk-table" style="width:100%;">
                <thead>
                    <tr>
                        <th>Status</th>
                        <th>Phone Number</th>
                        <th>Type</th>
                        <th style="width: 40%">Message Content</th>
                        <th>Time</th>
                    </tr>
                </thead>
                <tbody id="sms-log-tbody">
                </tbody>
            </table>
            </div>
        </div>
    </main>
</div>

<!-- Retry Failed Messages Selection Modal -->
<div id="retryFailedModal" class="retry-modal-overlay" role="dialog" aria-modal="true" aria-labelledby="retryModalTitle" style="display:none;">
    <div class="retry-modal-card">
        <div class="retry-modal-header">
            <div>
                <h3 id="retryModalTitle" style="margin:0; font-size:1.1rem; color:#0f172a;">Retry Failed Messages</h3>
                <p id="retryModalSubtitle" style="margin:4px 0 0 0; font-size:0.84rem; color:#64748b;">Select the failed messages you want to resend.</p>
            </div>
            <button type="button" id="btnCloseRetryModal" class="retry-modal-close" aria-label="Close modal">&times;</button>
        </div>

        <div class="retry-modal-controls">
            <input type="text" id="retrySearchInput" class="retry-search-input" placeholder="Search by phone number, type, or message..." autocomplete="off" />
            <div class="retry-select-bar">
                <label class="retry-select-all-label">
                    <input type="checkbox" id="retrySelectAll" />
                    <span>Select All Visible</span>
                </label>
                <span id="retrySelectionSummary" class="retry-selection-pill">0 selected</span>
            </div>
        </div>

        <div id="retryFailedList" class="retry-failed-list"></div>

        <div class="retry-modal-footer">
            <span id="retryModalError" class="retry-modal-error" style="display:none;"></span>
            <div class="retry-modal-actions">
                <button type="button" id="btnCancelRetryModal" class="btn-outline" style="width:auto !important; min-height:36px; padding:6px 14px;">Cancel</button>
                <button type="button" id="btnConfirmRetrySelected" class="btn-primary" style="width:auto !important; min-height:36px; padding:6px 16px;" disabled>Resend Selected (0)</button>
            </div>
        </div>
    </div>
</div>

<style>
    .retry-modal-overlay {
        position: fixed;
        inset: 0;
        background: rgba(15, 23, 42, 0.55);
        backdrop-filter: blur(2px);
        display: flex;
        align-items: center;
        justify-content: center;
        padding: 16px;
        z-index: 1050;
    }

    .retry-modal-card {
        background: #ffffff;
        border-radius: 12px;
        width: 100%;
        max-width: 680px;
        max-height: 85vh;
        display: flex;
        flex-direction: column;
        box-shadow: 0 20px 45px rgba(15, 23, 42, 0.25);
        border: 1px solid #e2e8f0;
        overflow: hidden;
    }

    .retry-modal-header {
        padding: 16px 20px;
        border-bottom: 1px solid #e2e8f0;
        display: flex;
        justify-content: space-between;
        align-items: flex-start;
        gap: 12px;
    }

    .retry-modal-close {
        background: none;
        border: none;
        font-size: 1.5rem;
        line-height: 1;
        color: #64748b;
        cursor: pointer;
        padding: 2px 6px;
        border-radius: 6px;
    }

    .retry-modal-close:hover {
        background: #f1f5f9;
        color: #0f172a;
    }

    .retry-modal-controls {
        padding: 12px 20px;
        background: #f8fafc;
        border-bottom: 1px solid #e2e8f0;
        display: flex;
        flex-direction: column;
        gap: 10px;
    }

    .retry-search-input {
        width: 100%;
        padding: 8px 12px;
        border: 1px solid #cbd5e1;
        border-radius: 8px;
        font-size: 0.88rem;
        color: #0f172a;
        background: #ffffff;
        box-sizing: border-box;
    }

    .retry-search-input:focus {
        outline: none;
        border-color: #0f766e;
        box-shadow: 0 0 0 3px rgba(15, 118, 110, 0.12);
    }

    .retry-select-bar {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 10px;
        flex-wrap: wrap;
    }

    .retry-select-all-label {
        display: inline-flex;
        align-items: center;
        gap: 8px;
        font-size: 0.85rem;
        font-weight: 600;
        color: #334155;
        cursor: pointer;
        user-select: none;
    }

    .retry-select-all-label input,
    .retry-item-checkbox {
        width: 16px;
        height: 16px;
        accent-color: #0f766e;
        cursor: pointer;
        flex-shrink: 0;
    }

    .retry-selection-pill {
        font-size: 0.78rem;
        font-weight: 600;
        color: #0f766e;
        background: #f0fdfa;
        border: 1px solid #99f6e4;
        padding: 3px 10px;
        border-radius: 999px;
    }

    .retry-failed-list {
        overflow-y: auto;
        padding: 12px 20px;
        display: flex;
        flex-direction: column;
        gap: 8px;
        min-height: 140px;
        max-height: 48vh;
    }

    .retry-msg-item {
        display: flex;
        align-items: flex-start;
        gap: 12px;
        padding: 10px 12px;
        border: 1px solid #e2e8f0;
        border-radius: 8px;
        background: #ffffff;
        cursor: pointer;
        transition: border-color 0.15s ease, background-color 0.15s ease;
    }

    .retry-msg-item:hover {
        border-color: #94a3b8;
        background: #f8fafc;
    }

    .retry-msg-item.is-selected {
        border-color: #0f766e;
        background: #f0fdfa;
    }

    .retry-msg-body {
        flex: 1;
        min-width: 0;
    }

    .retry-msg-meta {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        flex-wrap: wrap;
        margin-bottom: 4px;
    }

    .retry-msg-left {
        display: flex;
        align-items: center;
        gap: 8px;
        flex-wrap: wrap;
    }

    .retry-msg-phone {
        font-weight: 700;
        color: #0f172a;
        font-size: 0.9rem;
    }

    .retry-msg-type {
        font-size: 0.74rem;
        font-weight: 600;
        color: #475569;
        background: #f1f5f9;
        border: 1px solid #e2e8f0;
        padding: 2px 7px;
        border-radius: 999px;
    }

    .retry-msg-retries {
        font-size: 0.72rem;
        font-weight: 600;
        color: #b91c1c;
        background: #fef2f2;
        border: 1px solid #fecaca;
        padding: 2px 7px;
        border-radius: 999px;
    }

    .retry-msg-time {
        font-size: 0.76rem;
        color: #64748b;
        white-space: nowrap;
    }

    .retry-msg-content {
        font-size: 0.84rem;
        color: #475569;
        line-height: 1.4;
        display: -webkit-box;
        -webkit-line-clamp: 2;
        -webkit-box-orient: vertical;
        overflow: hidden;
        word-break: break-word;
    }

    .retry-modal-footer {
        padding: 14px 20px;
        border-top: 1px solid #e2e8f0;
        background: #f8fafc;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 12px;
        flex-wrap: wrap;
    }

    .retry-modal-error {
        font-size: 0.82rem;
        color: #dc2626;
        font-weight: 500;
    }

    .retry-modal-actions {
        display: flex;
        align-items: center;
        gap: 10px;
        margin-left: auto;
    }

    #btnConfirmRetrySelected:disabled {
        opacity: 0.55;
        cursor: not-allowed;
    }
</style>

@section Scripts {
    <script>
        let currentTab = 'sent';
        let currentSmsData = [];
        let retryCandidates = [];
        let selectedRetryIds = new Set();
        let retryPollTimer = null;
        let retryPollAttempts = 0;

        function escapeHtml(str) {
            return String(str ?? '')
                .replace(/&/g, '&amp;')
                .replace(/</g, '&lt;')
                .replace(/>/g, '&gt;')
                .replace(/"/g, '&quot;')
                .replace(/'/g, '&#39;');
        }

        function formatTimestamp(ts) {
            const dateObj = new Date(ts);
            if (isNaN(dateObj.getTime())) return '';
            return dateObj.toLocaleDateString() + ' ' + dateObj.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
        }

        function showRetryBanner(message, variant = 'success') {
            const banner = document.getElementById('retryStatusBanner');
            const textEl = document.getElementById('retryStatusBannerText');
            if (!banner || !textEl) return;

            textEl.textContent = message;
            if (variant === 'error') {
                banner.style.background = '#fef2f2';
                banner.style.color = '#b91c1c';
                banner.style.border = '1px solid #fecaca';
            } else if (variant === 'info') {
                banner.style.background = '#eff6ff';
                banner.style.color = '#1d4ed8';
                banner.style.border = '1px solid #bfdbfe';
            } else {
                banner.style.background = '#f0fdf4';
                banner.style.color = '#15803d';
                banner.style.border = '1px solid #bbf7d0';
            }
            banner.style.display = 'flex';
        }

        async function refreshSmsStats() {
            try {
                const res = await fetch('/api/SmsLogsApi/stats');
                if (!res.ok) return;
                const stats = await res.json();
                const sentEl = document.getElementById('sms-sent-today');
                const failedEl = document.getElementById('sms-failed-today');
                const rateEl = document.getElementById('sms-success-rate');
                const monthEl = document.getElementById('sms-used-month');
                if (sentEl && stats.smsSentToday !== undefined) sentEl.textContent = stats.smsSentToday;
                if (failedEl && stats.smsFailedToday !== undefined) failedEl.textContent = stats.smsFailedToday;
                if (rateEl && stats.successRate !== undefined) rateEl.textContent = stats.successRate;
                if (monthEl && stats.smsUsedThisMonth !== undefined) monthEl.textContent = stats.smsUsedThisMonth + ' SMS';
            } catch (e) {
                console.error('Error refreshing SMS stats:', e);
            }
        }

        function startRetryProgressPolling() {
            if (retryPollTimer) clearInterval(retryPollTimer);
            retryPollAttempts = 0;

            retryPollTimer = setInterval(async () => {
                retryPollAttempts++;
                if (currentTab === 'sent') {
                    await loadSentMessages();
                }
                await refreshSmsStats();

                const hasInFlight = currentSmsData.some(m => {
                    const st = (m.status || '').toUpperCase();
                    return st === 'PENDING' || st === 'SENDING';
                });

                if (!hasInFlight || retryPollAttempts >= 25) {
                    clearInterval(retryPollTimer);
                    retryPollTimer = null;
                }
            }, 4000);
        }

        function applyDateFilter(data) {
            const fromVal = document.getElementById('smsDateFrom')?.value || '';
            const toVal = document.getElementById('smsDateTo')?.value || '';
            const clearBtn = document.getElementById('btnClearSmsDates');
            if (clearBtn) clearBtn.style.display = (fromVal || toVal) ? 'inline-flex' : 'none';
            if (!fromVal && !toVal) return data;

            const fromDate = fromVal ? new Date(fromVal + 'T00:00:00') : null;
            const toDate = toVal ? new Date(toVal + 'T23:59:59') : null;

            return data.filter(msg => {
                const d = new Date(msg.timestampSent);
                if (isNaN(d.getTime())) return true;
                if (fromDate && d < fromDate) return false;
                if (toDate && d > toDate) return false;
                return true;
            });
        }

        async function loadSentMessages() {
            try {
                const response = await fetch('/api/SmsLogsApi/sent');
                currentSmsData = await response.json();
                renderTable(applyDateFilter(currentSmsData), 'sent');
            } catch (e) {
                console.error('Error fetching sent messages:', e);
            }
        }

        async function loadReceivedMessages() {
            try {
                const response = await fetch('/api/SmsLogsApi/received');
                currentSmsData = await response.json();
                renderTable(applyDateFilter(currentSmsData), 'received');
            } catch (e) {
                console.error('Error fetching received messages:', e);
            }
        }

        function renderTable(data, tabType) {
            const tbody = document.getElementById('sms-log-tbody');
            tbody.innerHTML = '';

            if (data.length === 0) {
                tbody.innerHTML = `<tr><td colspan="5" style="text-align:center; padding: 20px; color: #64748b;">No ${tabType} messages found.</td></tr>`;
                return;
            }

            data.forEach(msg => {
                let badgeStyle = '';
                let statusText = msg.status || (tabType === 'sent' ? 'PENDING' : 'RECEIVED');
                let rowClass = statusText.toUpperCase() === 'FAILED' ? 'class="failed-msg"' : '';
                let phoneClass = statusText.toUpperCase() === 'FAILED' ? 'class="failed-num"' : '';

                if (statusText.toUpperCase() === 'DELIVERED') {
                    badgeStyle = 'background:#f0fdf4; color:#16a34a; border:1px solid #86efac;';
                } else if (statusText.toUpperCase() === 'FAILED') {
                    badgeStyle = 'background:#fef2f2; color:#ef4444; border:1px solid #fca5a5;';
                } else if (statusText.toUpperCase() === 'PENDING') {
                    badgeStyle = 'background:#fefce8; color:#eab308; border:1px solid #fde047;';
                } else if (statusText.toUpperCase() === 'SENDING') {
                    badgeStyle = 'background:#eff6ff; color:#3b82f6; border:1px solid #bfdbfe;';
                } else if (statusText.toUpperCase() === 'READ') {
                     badgeStyle = 'background:#f1f5f9; color:#475569; border:1px solid #cbd5e1;';
                } else if (statusText.toUpperCase() === 'UNREAD') {
                     badgeStyle = 'background:#eff6ff; color:#3b82f6; border:1px solid #bfdbfe;';
                } else {
                     badgeStyle = 'background:#f1f5f9; color:#475569; border:1px solid #cbd5e1;';
                }

                const formattedDate = formatTimestamp(msg.timestampSent);

                const tr = document.createElement('tr');
                if (rowClass) tr.className = 'failed-msg';
                
                tr.innerHTML = `
                    <td><span class="cat-badge" style="${badgeStyle}">${escapeHtml(statusText)}</span></td>
                    <td ${phoneClass}><strong>${escapeHtml(msg.phoneNumber || 'N/A')}</strong></td>
                    <td><span style="color:#64748b;">${escapeHtml(msg.messageType || 'Announcement')}</span></td>
                    <td style="color:#475569; max-width: 350px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis;" title="${escapeHtml(msg.messageContent || '')}">${escapeHtml(msg.messageContent || '')}</td>
                    <td style="color:#64748b;">${escapeHtml(formattedDate)}</td>
                `;
                tbody.appendChild(tr);
            });
        }

        function getFilteredRetryCandidates() {
            const q = (document.getElementById('retrySearchInput')?.value || '').trim().toLowerCase();
            if (!q) return retryCandidates;
            return retryCandidates.filter(msg => {
                const phone = (msg.phoneNumber || '').toLowerCase();
                const type = (msg.messageType || '').toLowerCase();
                const content = (msg.messageContent || '').toLowerCase();
                return phone.includes(q) || type.includes(q) || content.includes(q);
            });
        }

        function updateRetrySelectionUI() {
            const visible = getFilteredRetryCandidates();
            const selectAllEl = document.getElementById('retrySelectAll');
            const summaryEl = document.getElementById('retrySelectionSummary');
            const confirmBtn = document.getElementById('btnConfirmRetrySelected');

            const selectedTotal = selectedRetryIds.size;
            const visibleSelectedCount = visible.filter(m => selectedRetryIds.has(m.smsId)).length;

            if (selectAllEl) {
                selectAllEl.checked = visible.length > 0 && visibleSelectedCount === visible.length;
                selectAllEl.indeterminate = visibleSelectedCount > 0 && visibleSelectedCount < visible.length;
                selectAllEl.disabled = visible.length === 0;
            }

            if (summaryEl) {
                summaryEl.textContent = `${selectedTotal} of ${retryCandidates.length} selected`;
            }

            if (confirmBtn) {
                confirmBtn.disabled = selectedTotal === 0;
                confirmBtn.textContent = `Resend Selected (${selectedTotal})`;
            }
        }

        function renderRetryModalList() {
            const listEl = document.getElementById('retryFailedList');
            if (!listEl) return;

            const visible = getFilteredRetryCandidates();
            listEl.innerHTML = '';

            if (visible.length === 0) {
                listEl.innerHTML = `<div style="text-align:center; padding:28px 12px; color:#64748b; font-size:0.88rem;">No failed messages match your search.</div>`;
                updateRetrySelectionUI();
                return;
            }

            visible.forEach(msg => {
                const isSelected = selectedRetryIds.has(msg.smsId);
                const item = document.createElement('label');
                item.className = 'retry-msg-item' + (isSelected ? ' is-selected' : '');

                const retryBadge = msg.retryCount > 0
                    ? `<span class="retry-msg-retries">Attempts: ${msg.retryCount}</span>`
                    : '';

                item.innerHTML = `
                    <input type="checkbox" class="retry-item-checkbox" value="${msg.smsId}" ${isSelected ? 'checked' : ''} />
                    <div class="retry-msg-body">
                        <div class="retry-msg-meta">
                            <div class="retry-msg-left">
                                <span class="retry-msg-phone">${escapeHtml(msg.phoneNumber || 'N/A')}</span>
                                <span class="retry-msg-type">${escapeHtml(msg.messageType || 'Announcement')}</span>
                                ${retryBadge}
                            </div>
                            <span class="retry-msg-time">${escapeHtml(formatTimestamp(msg.timestampSent))}</span>
                        </div>
                        <div class="retry-msg-content" title="${escapeHtml(msg.messageContent || '')}">${escapeHtml(msg.messageContent || 'No content available')}</div>
                    </div>
                `;

                const checkbox = item.querySelector('.retry-item-checkbox');
                checkbox.addEventListener('change', function() {
                    if (this.checked) {
                        selectedRetryIds.add(msg.smsId);
                        item.classList.add('is-selected');
                    } else {
                        selectedRetryIds.delete(msg.smsId);
                        item.classList.remove('is-selected');
                    }
                    updateRetrySelectionUI();
                });

                listEl.appendChild(item);
            });

            updateRetrySelectionUI();
        }
        
        document.addEventListener('DOMContentLoaded', function() {
            // Initially load sent messages
            loadSentMessages();

            const btnSent = document.getElementById('btnSentMessages');
            const btnReceived = document.getElementById('btnReceivedMessages');
            const btnRetry = document.getElementById('btnRetryFailed');
            const btnExport = document.getElementById('btnExportReport');
            const dateFromEl = document.getElementById('smsDateFrom');
            const dateToEl = document.getElementById('smsDateTo');
            const btnClearDates = document.getElementById('btnClearSmsDates');
            const btnDismissBanner = document.getElementById('btnDismissRetryBanner');

            // Retry Modal elements
            const retryModal = document.getElementById('retryFailedModal');
            const retryModalSubtitle = document.getElementById('retryModalSubtitle');
            const retrySearchInput = document.getElementById('retrySearchInput');
            const retrySelectAll = document.getElementById('retrySelectAll');
            const retryModalError = document.getElementById('retryModalError');
            const btnCloseRetryModal = document.getElementById('btnCloseRetryModal');
            const btnCancelRetryModal = document.getElementById('btnCancelRetryModal');
            const btnConfirmRetrySelected = document.getElementById('btnConfirmRetrySelected');
            let isSubmittingRetry = false;

            function setActiveTab(tab) {
                currentTab = tab;
                if (tab === 'sent') {
                    btnSent.style.color = '#0f172a';
                    btnSent.style.borderBottom = '2px solid #0f172a';
                    btnReceived.style.color = '#64748b';
                    btnReceived.style.borderBottom = '2px solid transparent';
                } else {
                    btnReceived.style.color = '#0f172a';
                    btnReceived.style.borderBottom = '2px solid #0f172a';
                    btnSent.style.color = '#64748b';
                    btnSent.style.borderBottom = '2px solid transparent';
                }
            }

            function closeRetryModal() {
                if (isSubmittingRetry) return;
                if (retryModal) retryModal.style.display = 'none';
                if (retryModalError) {
                    retryModalError.style.display = 'none';
                    retryModalError.textContent = '';
                }
            }

            if (btnDismissBanner) {
                btnDismissBanner.addEventListener('click', () => {
                    const banner = document.getElementById('retryStatusBanner');
                    if (banner) banner.style.display = 'none';
                });
            }

            if (dateFromEl) dateFromEl.addEventListener('change', () => renderTable(applyDateFilter(currentSmsData), currentTab));
            if (dateToEl) dateToEl.addEventListener('change', () => renderTable(applyDateFilter(currentSmsData), currentTab));
            if (btnClearDates) {
                btnClearDates.addEventListener('click', () => {
                    if (dateFromEl) dateFromEl.value = '';
                    if (dateToEl) dateToEl.value = '';
                    renderTable(applyDateFilter(currentSmsData), currentTab);
                });
            }

            btnSent.addEventListener('click', function() {
                if (currentTab === 'sent') return;
                setActiveTab('sent');
                document.getElementById('sms-log-tbody').innerHTML = '<tr><td colspan="5" style="text-align:center;">Loading...</td></tr>';
                loadSentMessages();
            });

            btnReceived.addEventListener('click', function() {
                if (currentTab === 'received') return;
                setActiveTab('received');
                document.getElementById('sms-log-tbody').innerHTML = '<tr><td colspan="5" style="text-align:center;">Loading...</td></tr>';
                loadReceivedMessages();
            });

            btnRetry.addEventListener('click', async function() {
                const origText = btnRetry.textContent;
                btnRetry.disabled = true;
                btnRetry.textContent = 'Loading...';

                try {
                    const response = await fetch('/api/SmsLogsApi/sent');
                    const sentLogs = await response.json();
                    if (currentTab === 'sent') {
                        currentSmsData = sentLogs;
                        renderTable(applyDateFilter(currentSmsData), 'sent');
                    }

                    const dateFiltered = applyDateFilter(sentLogs);
                    retryCandidates = dateFiltered.filter(m => (m.status || '').toUpperCase() === 'FAILED' && m.smsId);

                    if (retryCandidates.length === 0) {
                        const hasDateFilter = Boolean(dateFromEl?.value || dateToEl?.value);
                        showRetryBanner(
                            hasDateFilter
                                ? 'No failed messages found within the selected date range.'
                                : 'No failed messages to retry.',
                            'info'
                        );
                        return;
                    }

                    selectedRetryIds = new Set();
                    if (retrySearchInput) retrySearchInput.value = '';
                    if (retryModalError) {
                        retryModalError.style.display = 'none';
                        retryModalError.textContent = '';
                    }
                    if (retryModalSubtitle) {
                        const hasDateFilter = Boolean(dateFromEl?.value || dateToEl?.value);
                        retryModalSubtitle.textContent = hasDateFilter
                            ? `${retryCandidates.length} failed message(s) in the selected date range. Choose which ones to resend.`
                            : `${retryCandidates.length} failed message(s) available. Choose which ones to resend.`;
                    }

                    renderRetryModalList();
                    if (retryModal) retryModal.style.display = 'flex';
                    if (retrySearchInput) retrySearchInput.focus();
                } catch (err) {
                    console.error('Error loading failed messages:', err);
                    showRetryBanner('Failed to load failed messages. Please try again.', 'error');
                } finally {
                    btnRetry.disabled = false;
                    btnRetry.textContent = origText;
                }
            });

            if (retrySearchInput) {
                retrySearchInput.addEventListener('input', () => renderRetryModalList());
            }

            if (retrySelectAll) {
                retrySelectAll.addEventListener('change', function() {
                    const visible = getFilteredRetryCandidates();
                    if (this.checked) {
                        visible.forEach(m => selectedRetryIds.add(m.smsId));
                    } else {
                        visible.forEach(m => selectedRetryIds.delete(m.smsId));
                    }
                    renderRetryModalList();
                });
            }

            if (btnCloseRetryModal) btnCloseRetryModal.addEventListener('click', closeRetryModal);
            if (btnCancelRetryModal) btnCancelRetryModal.addEventListener('click', closeRetryModal);
            if (retryModal) {
                retryModal.addEventListener('click', function(e) {
                    if (e.target === retryModal) closeRetryModal();
                });
            }
            document.addEventListener('keydown', function(e) {
                if (e.key === 'Escape' && retryModal && retryModal.style.display === 'flex') {
                    closeRetryModal();
                }
            });

            if (btnConfirmRetrySelected) {
                btnConfirmRetrySelected.addEventListener('click', async function() {
                    const idsToRetry = Array.from(selectedRetryIds);
                    if (idsToRetry.length === 0 || isSubmittingRetry) return;

                    isSubmittingRetry = true;
                    btnConfirmRetrySelected.disabled = true;
                    btnConfirmRetrySelected.textContent = 'Queuing...';
                    if (btnCancelRetryModal) btnCancelRetryModal.disabled = true;
                    if (retryModalError) {
                        retryModalError.style.display = 'none';
                        retryModalError.textContent = '';
                    }

                    try {
                        const res = await fetch('/api/SmsLogsApi/retry', {
                            method: 'POST',
                            headers: { 'Content-Type': 'application/json' },
                            body: JSON.stringify({ smsIds: idsToRetry })
                        });
                        const data = await res.json();

                        if (!res.ok || !data.success) {
                            throw new Error(data.message || 'Unable to queue selected messages for retry.');
                        }

                        isSubmittingRetry = false;
                        closeRetryModal();
                        showRetryBanner(data.message || `Queued ${idsToRetry.length} failed message(s) for resending.`, 'success');

                        setActiveTab('sent');
                        await loadSentMessages();
                        await refreshSmsStats();
                        startRetryProgressPolling();
                    } catch (err) {
                        console.error('Retry failed error:', err);
                        if (retryModalError) {
                            retryModalError.textContent = err.message || 'Failed to resend selected messages.';
                            retryModalError.style.display = 'inline';
                        }
                    } finally {
                        isSubmittingRetry = false;
                        if (btnCancelRetryModal) btnCancelRetryModal.disabled = false;
                        updateRetrySelectionUI();
                    }
                });
            }

            btnExport.addEventListener('click', function() {
                const rows = document.querySelectorAll('#sms-log-tbody tr');
                if(rows.length === 0) {
                    alert('No data to export.');
                    return;
                }
                
                let csvContent = "data:text/csv;charset=utf-8,Status,Phone Number,Type,Message Content,Time\n";
                rows.forEach(function(row) {
                    let rowData = [];
                    row.querySelectorAll('td').forEach(function(el) {
                        let text = el.innerText.replace(/,/g, '').replace(/"/g, '');
                        rowData.push(text);
                    });
                    csvContent += rowData.join(",") + "\r\n";
                });
                
                const encodedUri = encodeURI(csvContent);
                const link = document.createElement("a");
                link.setAttribute("href", encodedUri);
                link.setAttribute("download", "sms_report.csv");
                document.body.appendChild(link);
                
                link.click();
                document.body.removeChild(link);
            });

            // SIM Balance / Promo Check (AT+CUSD or Carrier SMS Inquiry)
            const btnCheckBal = document.getElementById('btnCheckSimBalance');
            const balSelect = document.getElementById('simBalanceMethod');
            const balTextEl = document.getElementById('sim-balance-text');
            const balTimeEl = document.getElementById('sim-balance-time');
            if (btnCheckBal && balSelect) {
                btnCheckBal.addEventListener('click', async function() {
                    const parts = (balSelect.value || 'ussd|*143#').split('|');
                    const method = parts[0];
                    const code = parts[1];
                    const origLabel = btnCheckBal.textContent;
                    btnCheckBal.disabled = true;
                    btnCheckBal.textContent = 'Checking...';
                    if (balTextEl) balTextEl.textContent = 'Querying SIM900 network (up to 15-20s)...';

                    try {
                        const res = await fetch('/api/SmsLogsApi/check-balance', {
                            method: 'POST',
                            headers: { 'Content-Type': 'application/json' },
                            body: JSON.stringify({ method: method, code: code })
                        });
                        const data = await res.json();
                        if (balTextEl) {
                            balTextEl.textContent = data.message || data.balanceText || 'No response received.';
                        }
                        if (balTimeEl && data.lastCheckedAt) {
                            balTimeEl.textContent = data.lastCheckedAt;
                        }
                    } catch (err) {
                        console.error('Balance check error:', err);
                        if (balTextEl) balTextEl.textContent = 'Failed to reach server for balance check.';
                    } finally {
                        btnCheckBal.disabled = false;
                        btnCheckBal.textContent = origLabel;
                    }
                });
            }
        });
    </script>
}
```

### Views/PatrolReports/Index.cshtml (7 lines)

```html
@{
    ViewData["Title"] = "Patrol Reports";
}

<h2>Patrol Reports (placeholder)</h2>
<p>This area is for Bantay Dagat patrols. Only Bantay Dagat admins and Super Admin can access.</p>
```

### Views/PatrolReports/List.cshtml (7 lines)

```html
@{
    ViewData["Title"] = "Patrol Reports";
}

<h2>Patrol Reports (placeholder)</h2>
<p>This area is for Bantay Dagat patrols. Only Bantay Dagat admins and Super Admin can access.</p>
```

### Views/Shared/_AdminChatWidget.cshtml (810 lines)

```html
@using Microsoft.AspNetCore.Http
@using Microsoft.AspNetCore.Identity
@using ari_final_sa_capstone.Models
@inject UserManager<ApplicationUser> UserManager
@{
    var sessionRole = Context.Session.GetString("UserRole") ?? "";
    bool isAdmin = sessionRole.Contains("SuperAdmin") || sessionRole.Contains("BantayDagatAdmin") || sessionRole.Contains("FisheriesAdmin") ||
                   (User.Identity != null && User.Identity.IsAuthenticated && (User.IsInRole("SuperAdmin") || User.IsInRole("BantayDagatAdmin") || User.IsInRole("FisheriesAdmin")));

    var currentUserId = UserManager.GetUserId(User) ?? "";
    var currentAppUser = (User.Identity != null && User.Identity.IsAuthenticated) ? await UserManager.GetUserAsync(User) : null;
    var currentUserName = !string.IsNullOrWhiteSpace(currentAppUser?.FullName) ? currentAppUser.FullName : (User.Identity?.Name ?? "Admin");
    var currentUserRole = !string.IsNullOrEmpty(sessionRole) ? sessionRole : (currentAppUser != null ? string.Join(", ", await UserManager.GetRolesAsync(currentAppUser)) : "Admin");
}

@if (isAdmin)
{
    <!-- Admin Communication Chat Widget -->
    <div id="admin-chat-widget" 
         class="admin-chat-widget collapsed"
         data-current-user-id="@currentUserId"
         data-current-user-name="@currentUserName"
         data-current-user-role="@currentUserRole">
        
        <!-- Header -->
        <div class="chat-header" id="chat-header">
            <div class="header-title">
                <svg width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24">
                    <path stroke-linecap="round" stroke-linejoin="round" d="M8 10h.01M12 10h.01M16 10h.01M9 16H5a2 2 0 01-2-2V6a2 2 0 012-2h14a2 2 0 012 2v8a2 2 0 01-2 2h-5l-5 5v-5z"></path>
                </svg>
                <span>Admin Messaging</span>
                <span id="chat-unread-badge" class="unread-badge" style="display:none;">0</span>
            </div>

            <div class="header-controls">
                <span id="chat-online-indicator" class="header-online-indicator" title="Active Administrators">
                    <span class="online-dot"></span>
                    <span id="chat-online-count-text">1 Online</span>
                </span>
                <button type="button" id="chat-toggle-btn" class="header-toggle-btn" aria-label="Toggle chat">
                    <svg id="chat-toggle-icon" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24">
                        <path stroke-linecap="round" stroke-linejoin="round" d="M19 9l-7 7-7-7"></path>
                    </svg>
                </button>
            </div>
        </div>

        <!-- Chat Body -->
        <div class="chat-body" style="display: none;">
            
            <!-- Search Bar -->
            <div class="chat-search-bar">
                <svg width="14" height="14" fill="none" stroke="#64748b" stroke-width="2" viewBox="0 0 24 24">
                    <circle cx="11" cy="11" r="8"></circle><line x1="21" y1="21" x2="16.65" y2="16.65"></line>
                </svg>
                <input type="text" id="chat-search-input" placeholder="Search messages or reports..." autocomplete="off" />
                <button type="button" id="chat-search-clear" class="search-clear-btn" style="display:none;" title="Clear search">&times;</button>
            </div>

            <!-- Online Users Section (Clean, Consistent, No clipping) -->
            <div class="chat-online-section" id="chat-online-section">
                <div class="online-section-header" id="online-section-toggle">
                    <div style="display:flex; align-items:center; gap: 6px;">
                        <span class="online-dot"></span>
                        <span style="font-size: 11px; font-weight: 700; color: #475569; letter-spacing: 0.04em;">WHO'S ONLINE</span>
                        <span id="online-users-count-tag" class="count-tag">1</span>
                    </div>
                    <svg id="online-list-chevron" width="14" height="14" fill="none" stroke="#64748b" stroke-width="2" viewBox="0 0 24 24" style="transition: transform 0.2s;">
                        <path stroke-linecap="round" stroke-linejoin="round" d="M19 9l-7 7-7-7"></path>
                    </svg>
                </div>
                <div class="online-users-wrapper" id="online-users-wrapper">
                    <div class="online-users-list" id="online-users-list">
                        <!-- Populated dynamically via JS -->
                    </div>
                </div>
            </div>

            <!-- Messages Thread -->
            <div class="chat-messages-container" id="chat-messages-container">
                <div id="chat-messages" class="chat-messages">
                    <!-- Messages populated here -->
                </div>
                <div id="chat-typing-indicator" class="typing-indicator" style="display:none;">
                    <em>Someone is typing...</em>
                </div>
            </div>

            <!-- Attachment Selection Preview (if item selected) -->
            <div id="chat-attachment-preview" class="attachment-preview-box" style="display:none;">
                <div style="display: flex; align-items: center; gap: 8px; overflow: hidden; flex: 1;">
                    <span style="font-size: 14px;">📎</span>
                    <div style="overflow: hidden;">
                        <span id="chat-attachment-type-badge" class="badge-tag">RESOURCE</span>
                        <span id="chat-attachment-name" style="font-size: 12px; font-weight: 600; color: #1e293b; margin-left: 4px;">Attachment</span>
                    </div>
                </div>
                <button type="button" id="chat-attachment-clear" class="att-clear-btn" title="Remove attachment">&times;</button>
            </div>

            <!-- Footer / Input -->
            <div class="chat-footer">
                <div class="chat-options-row">
                    <label class="alert-toggle-label">
                        <input type="checkbox" id="chat-alert-toggle" />
                        <span>Send as Alert (High Priority)</span>
                    </label>
                </div>

                <div class="chat-input-row">
                    <input type="text" 
                           id="chat-message-input" 
                           placeholder="Type a message..." 
                           autocomplete="off" />

                    <button type="button" 
                            class="btn-attach" 
                            id="chat-attach-btn" 
                            title="Attach Incident, Announcement, or Fisherfolk record">
                        <svg width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24">
                            <path stroke-linecap="round" stroke-linejoin="round" d="M15.172 7l-6.586 6.586a2 2 0 102.828 2.828l6.414-6.586a4 4 0 00-5.656-5.656l-6.415 6.585a6 6 0 108.486 8.486L20.5 13"></path>
                        </svg>
                    </button>

                    <button type="button" id="chat-send-btn" class="btn-send">Send</button>
                </div>
            </div>
        </div>
        
        <!-- Attachment Picker Modal Overlay -->
        <div id="chat-attachment-modal" class="chat-modal-overlay" style="display:none;">
            <div class="chat-modal-card">
                <div class="chat-modal-head">
                    <strong>Select Resource to Attach</strong>
                    <button type="button" id="chat-attachment-close" class="chat-modal-close">&times;</button>
                </div>
                
                <div class="chat-modal-filters">
                    <select id="chat-attachment-type" class="chat-select">
                        <option value="ALL">All Categories</option>
                        <option value="INCIDENT">Incident Reports (Blotters)</option>
                        <option value="ANNOUNCEMENT">Announcements</option>
                        <option value="FISHERFOLK">Fisherfolk Registry</option>
                    </select>
                    <input type="text" id="chat-attachment-search" placeholder="Search title, place, or contact..." class="chat-modal-search" />
                </div>

                <div id="chat-attachment-list" class="chat-modal-list">
                    <div style="padding: 16px; text-align: center; color: #64748b; font-size: 12px;">Loading resources...</div>
                </div>
            </div>
        </div>
    </div>

    <!-- Styles for Chat Widget - Consistent with Overall System Design -->
    <style>
        .admin-chat-widget {
            position: fixed;
            bottom: 20px;
            right: 20px;
            width: 360px;
            max-width: calc(100% - 24px);
            background: #ffffff;
            border-radius: 12px 12px 0 0;
            box-shadow: 0 8px 28px rgba(15, 23, 42, 0.18);
            z-index: 1050;
            display: flex;
            flex-direction: column;
            border: 1px solid #cbd5e1;
            font-family: 'Inter', -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
            overflow: hidden;
            box-sizing: border-box;
        }
        .admin-chat-widget *,
        .admin-chat-widget *::before,
        .admin-chat-widget *::after {
            box-sizing: border-box;
        }
        .admin-chat-widget.collapsed {
            width: auto;
            min-width: 185px;
            border-radius: 999px;
            box-shadow: 0 4px 16px rgba(30, 58, 138, 0.28);
            border-color: transparent;
        }
        .admin-chat-widget.collapsed .chat-body {
            display: none !important;
        }
        .admin-chat-widget.collapsed .chat-header {
            border-radius: 999px;
            padding: 10px 16px;
        }
        .admin-chat-widget.collapsed .header-online-indicator {
            display: none;
        }

        /* Header */
        .chat-header {
            background: #1e3a8a;
            color: #ffffff;
            padding: 11px 14px;
            display: flex;
            justify-content: space-between;
            align-items: center;
            gap: 8px;
            cursor: pointer;
            user-select: none;
            border-radius: 12px 12px 0 0;
            min-width: 0;
        }
        .header-title {
            display: flex;
            align-items: center;
            gap: 7px;
            font-weight: 600;
            font-size: 14px;
            min-width: 0;
            overflow: hidden;
        }
        .header-title > span:first-of-type {
            white-space: nowrap;
            overflow: hidden;
            text-overflow: ellipsis;
        }
        .header-title svg {
            flex-shrink: 0;
        }
        .unread-badge {
            background: #ef4444;
            color: white;
            font-size: 11px;
            padding: 2px 6px;
            border-radius: 10px;
            font-weight: 700;
            margin-left: 2px;
            flex-shrink: 0;
        }
        .header-controls {
            display: flex;
            align-items: center;
            gap: 6px;
            flex-shrink: 0;
        }
        .header-online-indicator {
            font-size: 11px;
            font-weight: 500;
            color: rgba(255, 255, 255, 0.95);
            display: flex;
            align-items: center;
            gap: 5px;
            background: rgba(255, 255, 255, 0.14);
            padding: 3px 8px;
            border-radius: 12px;
            white-space: nowrap;
            flex-shrink: 0;
        }
        .online-dot {
            width: 7px;
            height: 7px;
            border-radius: 50%;
            background: #22c55e;
            display: inline-block;
            flex-shrink: 0;
        }
        .header-toggle-btn {
            background: none;
            border: none;
            color: white;
            cursor: pointer;
            padding: 2px;
            display: flex;
            align-items: center;
        }

        /* Chat Body */
        .chat-body {
            height: 440px;
            display: flex;
            flex-direction: column;
            background: #ffffff;
        }

        /* Search Bar */
        .chat-search-bar {
            display: flex;
            align-items: center;
            padding: 8px 12px;
            border-bottom: 1px solid #f1f5f9;
            background: #f8fafc;
            gap: 8px;
        }
        .chat-search-bar input {
            border: none;
            background: transparent;
            font-size: 12px;
            width: 100%;
            outline: none;
            color: #1e293b;
            font-family: inherit;
        }
        .search-clear-btn {
            border: none;
            background: #e2e8f0;
            color: #64748b;
            border-radius: 50%;
            width: 16px;
            height: 16px;
            font-size: 11px;
            display: flex;
            align-items: center;
            justify-content: center;
            cursor: pointer;
            padding: 0;
            line-height: 1;
        }

        /* Online Users Section */
        .chat-online-section {
            background: #f8fafc;
            border-bottom: 1px solid #e2e8f0;
        }
        .online-section-header {
            padding: 7px 14px;
            display: flex;
            justify-content: space-between;
            align-items: center;
            cursor: pointer;
            user-select: none;
        }
        .online-section-header:hover {
            background: #f1f5f9;
        }
        .count-tag {
            font-size: 10px;
            font-weight: 700;
            background: #e2e8f0;
            color: #475569;
            padding: 1px 6px;
            border-radius: 8px;
        }
        .online-users-wrapper {
            max-height: 100px;
            overflow-y: auto;
            padding: 0 12px 8px 12px;
        }
        .online-users-list {
            display: flex;
            flex-direction: column;
            gap: 4px;
        }
        .online-user-item {
            display: flex;
            align-items: center;
            justify-content: space-between;
            padding: 4px 8px;
            background: #ffffff;
            border: 1px solid #e2e8f0;
            border-radius: 6px;
            font-size: 12px;
        }
        .online-user-name {
            font-weight: 500;
            color: #1e293b;
            white-space: nowrap;
            overflow: hidden;
            text-overflow: ellipsis;
            display: flex;
            align-items: center;
            gap: 6px;
        }
        .role-tag {
            font-size: 10px;
            font-weight: 500;
            color: #64748b;
        }
        .you-tag {
            font-size: 9px;
            font-weight: 700;
            color: #166534;
            background: #dcfce7;
            padding: 1px 4px;
            border-radius: 3px;
        }

        /* Messages Thread */
        .chat-messages-container {
            flex: 1;
            padding: 14px;
            overflow-y: auto;
            display: flex;
            flex-direction: column;
            background: #fcfcfd;
        }
        .chat-messages {
            display: flex;
            flex-direction: column;
            gap: 10px;
        }
        .message-row {
            display: flex;
            flex-direction: column;
            max-width: 85%;
        }
        .message-row.sent {
            align-self: flex-end;
            align-items: flex-end;
        }
        .message-row.received {
            align-self: flex-start;
            align-items: flex-start;
        }

        .message-sender {
            font-size: 11px;
            font-weight: 600;
            color: #1e3a8a;
            margin-bottom: 2px;
        }
        .message-bubble {
            padding: 8px 12px;
            border-radius: 8px;
            font-size: 13px;
            line-height: 1.4;
            word-break: break-word;
        }
        .sent .message-bubble {
            background: #2563eb;
            color: #ffffff;
            border-bottom-right-radius: 2px;
        }
        .sent .message-bubble a {
            color: #ffffff !important;
            text-decoration: underline;
        }
        .received .message-bubble {
            background: #f1f5f9;
            color: #1e293b;
            border: 1px solid #e2e8f0;
            border-bottom-left-radius: 2px;
        }

        /* High Priority Alert */
        .message-bubble.alert-bubble {
            border: 1.5px solid #dc2626 !important;
            background: #fef2f2 !important;
            color: #991b1b !important;
        }
        .alert-heading {
            font-size: 10px;
            font-weight: 700;
            text-transform: uppercase;
            letter-spacing: 0.04em;
            color: #dc2626;
            margin-bottom: 3px;
        }

        .message-time {
            font-size: 10px;
            color: #94a3b8;
            margin-top: 2px;
        }

        /* Document / Incident Card inside Bubble - Slim, clean blue border frame */
        .message-bubble.attachment-only-bubble {
            padding: 3px !important;
            border-radius: 11px !important;
            background: #2563eb !important;
        }
        .chat-resource-card {
            background: #ffffff !important;
            border-radius: 8px;
            padding: 10px 12px;
            cursor: pointer;
            transition: transform 0.15s ease, box-shadow 0.15s ease;
            box-shadow: 0 1px 2px rgba(0, 0, 0, 0.06);
            display: flex;
            flex-direction: column;
            align-items: flex-start;
            text-align: left;
            user-select: none;
        }
        .chat-resource-card:hover {
            transform: translateY(-1px);
            box-shadow: 0 4px 12px rgba(0, 0, 0, 0.12);
        }
        .chat-badge-pill {
            display: inline-block;
            background: #e0f2fe;
            color: #0284c7;
            font-weight: 700;
            font-size: 11px;
            letter-spacing: 0.03em;
            padding: 3px 8px;
            border-radius: 6px;
            text-transform: uppercase;
        }
        .chat-card-headline {
            font-size: 14px;
            font-weight: 700;
            color: #0f172a !important;
            margin-top: 8px;
            line-height: 1.35;
            word-break: break-word;
        }

        /* Attachment Preview in Composer */
        .attachment-preview-box {
            margin: 0 10px 6px 10px;
            padding: 6px 10px;
            background: #f8fafc;
            border: 1px dashed #94a3b8;
            border-radius: 6px;
            display: flex;
            align-items: center;
            justify-content: space-between;
        }
        .att-clear-btn {
            background: none;
            border: none;
            color: #dc2626;
            font-weight: 700;
            font-size: 16px;
            cursor: pointer;
            padding: 0 4px;
            line-height: 1;
        }

        /* Footer & Inputs */
        .chat-footer {
            padding: 8px 12px 10px 12px;
            border-top: 1px solid #e2e8f0;
            background: #ffffff;
            display: flex;
            flex-direction: column;
            gap: 6px;
        }
        .chat-options-row {
            display: flex;
            align-items: center;
        }
        .alert-toggle-label {
            font-size: 11px;
            display: flex;
            align-items: center;
            gap: 5px;
            cursor: pointer;
            color: #64748b;
            font-weight: 500;
        }
        .alert-toggle-label input:checked + span {
            color: #dc2626;
            font-weight: 600;
        }

        .chat-input-row {
            display: flex;
            align-items: center;
            gap: 6px;
            width: 100%;
            min-width: 0;
        }
        #chat-message-input {
            flex: 1 1 0%;
            min-width: 0;
            width: 0;
            padding: 7px 10px;
            border: 1px solid #cbd5e1;
            border-radius: 8px;
            outline: none;
            font-size: 13px;
            font-family: inherit;
        }
        #chat-message-input:focus {
            border-color: #2563eb;
        }
        .btn-attach {
            background: #f8fafc;
            border: 1px solid #cbd5e1;
            color: #64748b;
            padding: 7px 9px;
            border-radius: 8px;
            cursor: pointer;
            display: flex;
            align-items: center;
            justify-content: center;
            flex-shrink: 0;
        }
        .btn-attach:hover {
            background: #f1f5f9;
            color: #1e293b;
        }
        .btn-send {
            background: #2563eb;
            color: #ffffff;
            border: none;
            padding: 7px 14px;
            border-radius: 8px;
            cursor: pointer;
            font-size: 13px;
            font-weight: 600;
            font-family: inherit;
            flex-shrink: 0;
            white-space: nowrap;
        }
        .btn-send:hover {
            background: #1d4ed8;
        }

        /* Attachment Modal Overlay */
        .chat-modal-overlay {
            position: absolute;
            inset: 0;
            background: rgba(15, 23, 42, 0.4);
            z-index: 1060;
            display: flex;
            flex-direction: column;
            justify-content: flex-end;
        }
        .chat-modal-card {
            background: #ffffff;
            border-radius: 8px 8px 0 0;
            box-shadow: 0 -4px 16px rgba(0,0,0,0.12);
            max-height: 80%;
            display: flex;
            flex-direction: column;
            overflow: hidden;
        }
        .chat-modal-head {
            display: flex;
            justify-content: space-between;
            align-items: center;
            padding: 10px 14px;
            border-bottom: 1px solid #e2e8f0;
            background: #f8fafc;
            font-size: 13px;
            color: #1e293b;
        }
        .chat-modal-close {
            background: none;
            border: none;
            font-size: 18px;
            cursor: pointer;
            color: #64748b;
            line-height: 1;
        }
        .chat-modal-filters {
            padding: 8px 12px;
            border-bottom: 1px solid #f1f5f9;
            display: flex;
            flex-direction: column;
            gap: 6px;
        }
        .chat-select {
            width: 100%;
            padding: 6px 8px;
            border: 1px solid #cbd5e1;
            border-radius: 6px;
            font-size: 12px;
            outline: none;
            font-family: inherit;
        }
        .chat-modal-search {
            width: 100%;
            padding: 6px 8px;
            border: 1px solid #cbd5e1;
            border-radius: 6px;
            font-size: 12px;
            outline: none;
            box-sizing: border-box;
            font-family: inherit;
        }
        .chat-modal-list {
            overflow-y: auto;
            max-height: 220px;
            padding: 6px 8px;
        }
        .chat-res-item {
            padding: 8px 10px;
            border-radius: 6px;
            border: 1px solid #e2e8f0;
            margin-bottom: 5px;
            cursor: pointer;
            background: #ffffff;
        }
        .chat-res-item:hover {
            background: #f8fafc;
            border-color: #cbd5e1;
        }

        .typing-indicator {
            font-size: 11px;
            color: #64748b;
            padding: 2px 4px;
        }

        /* Compact, Zero-Overflow Mobile (CP) Layout for Admin Messaging */
        @@media (max-width: 640px) {
            .admin-chat-widget {
                left: 10px !important;
                right: 10px !important;
                bottom: 10px !important;
                width: auto !important;
                max-width: none !important;
                border-radius: 14px !important;
                max-height: 62dvh !important;
                box-shadow: 0 10px 30px rgba(15, 23, 42, 0.24) !important;
            }
            .admin-chat-widget.collapsed {
                left: auto !important;
                right: 12px !important;
                bottom: 12px !important;
                width: auto !important;
                min-width: 0 !important;
                max-width: calc(100% - 24px) !important;
                border-radius: 999px !important;
            }
            .admin-chat-widget.collapsed .chat-header {
                padding: 9px 14px !important;
            }
            .chat-header {
                padding: 9px 12px !important;
                border-radius: 14px 14px 0 0 !important;
            }
            .header-title {
                font-size: 13px !important;
                gap: 6px !important;
            }
            .header-online-indicator {
                font-size: 10.5px !important;
                padding: 2px 7px !important;
            }
            .chat-body {
                height: min(52dvh, 360px) !important;
                min-height: 240px !important;
                overflow: hidden !important;
            }
            .chat-search-bar {
                padding: 6px 10px !important;
            }
            .chat-search-bar input {
                font-size: 14px !important;
            }
            .online-section-header {
                padding: 5px 10px !important;
            }
            .online-users-wrapper {
                max-height: 44px !important;
                padding: 0 10px 6px 10px !important;
                overflow-x: auto !important;
                overflow-y: hidden !important;
                -webkit-overflow-scrolling: touch !important;
            }
            .online-users-list {
                flex-direction: row !important;
                flex-wrap: nowrap !important;
                gap: 6px !important;
            }
            .online-user-item {
                flex: 0 0 auto !important;
                padding: 3px 8px !important;
                gap: 6px !important;
                font-size: 11px !important;
                max-width: 210px !important;
            }
            .online-user-item .role-tag {
                display: none !important;
            }
            .chat-messages-container {
                flex: 1 1 0% !important;
                min-height: 0 !important;
                padding: 10px !important;
            }
            .message-row {
                max-width: 84% !important;
            }
            .message-bubble {
                padding: 7px 10px !important;
                font-size: 12.5px !important;
                overflow-wrap: anywhere !important;
            }
            .chat-footer {
                padding: 6px 10px 8px 10px !important;
                gap: 5px !important;
            }
            .alert-toggle-label {
                font-size: 11px !important;
            }
            .chat-input-row {
                gap: 5px !important;
            }
            #chat-message-input {
                font-size: 16px !important; /* Prevents iOS/Messenger auto-zoom clipping */
                padding: 6px 9px !important;
                line-height: 1.3 !important;
            }
            .btn-attach {
                padding: 7px 8px !important;
            }
            .btn-send {
                padding: 7px 12px !important;
                font-size: 12.5px !important;
            }
        }
    </style>

    <!-- SignalR Client -->
    <script src="https://cdnjs.cloudflare.com/ajax/libs/microsoft-signalr/7.0.5/signalr.min.js"></script>
    <script src="~/js/admin-chat.js" asp-append-version="true"></script>
}
```

### Views/Shared/_DashboardSidebar.cshtml (206 lines)

```html
@{
    var controller = ViewContext.RouteData.Values["controller"]?.ToString() ?? string.Empty;
    var action = ViewContext.RouteData.Values["action"]?.ToString() ?? string.Empty;
    var activePage = (ViewData["ActivePage"] as string) ?? string.Empty;
    
    if (string.IsNullOrEmpty(activePage))
    {
        if (controller.Equals("UserManagement", StringComparison.OrdinalIgnoreCase))
        {
            activePage = "UserManagement";
        }
        else if (controller.Equals("BlotterReport", StringComparison.OrdinalIgnoreCase))
        {
            activePage = "Feedback";
        }
        else
        {
            activePage = action;
        }
    }
    
    Func<string, string> navClass = page => activePage.Equals(page, StringComparison.OrdinalIgnoreCase) ? "nav-item active" : "nav-item";

    var sessionUser = Context?.Session?.GetString("UserName");
    var sessionRole = Context?.Session?.GetString("UserRole");
    var displayName = !string.IsNullOrEmpty(sessionUser) ? sessionUser : (User?.Identity?.Name ?? "");
    var displayRole = !string.IsNullOrEmpty(sessionRole) ? sessionRole : (User != null && User.Identity.IsAuthenticated ? string.Join(", ", (User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value))) : "");
}

<!-- Mobile Nav Header Bar (Visible ONLY on Mobile & Tablet <= 1024px) -->
<div class="mobile-nav-header" id="mobileNavHeader">
    <button type="button" class="btn-mobile-menu-toggle" id="btnMobileMenuToggle" onclick="toggleMobileSidebar()" aria-label="Toggle navigation menu">
        <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round">
            <line x1="3" y1="12" x2="21" y2="12"></line>
            <line x1="3" y1="6" x2="21" y2="6"></line>
            <line x1="3" y1="18" x2="21" y2="18"></line>
        </svg>
    </button>
    <div class="mobile-brand-title">
        <span class="mobile-brand-name">Bantay Dagat</span>
    </div>
    <div class="mobile-header-user">
        <span class="mobile-user-avatar" title="@displayName">👤</span>
    </div>
</div>

<!-- Backdrop Overlay for Mobile/Tablet Off-canvas Sidebar -->
<div class="mobile-sidebar-backdrop" id="mobileSidebarBackdrop" onclick="closeMobileSidebar()"></div>

<aside class="sidebar" id="appSidebar">
    <div class="brand">
        <div style="display: flex; align-items: center; justify-content: space-between; width: 100%;">
            <h1>Bantay Dagat</h1>
            <button type="button" class="sidebar-mobile-close" onclick="closeMobileSidebar()" aria-label="Close menu">&times;</button>
        </div>
    </div>

    <div class="nav-group">
        <p class="nav-label">MAIN</p>
        <nav class="nav-menu">
            @if (displayRole == "FisheriesAdmin" || displayRole == "BantayDagatAdmin")
            {
                <a class="@navClass("Index")" asp-controller="Home" asp-action="Index">
                    <span class="nav-icon overview-icon" aria-hidden="true"></span>
                    <span>Overview</span>
                </a>
            }
            @if (displayRole == "SuperAdmin")
            {
                <a class="@navClass("SystemDashboard")" asp-controller="SuperAdmin" asp-action="SystemDashboard">
                    <span class="nav-icon overview-icon" aria-hidden="true"></span>
                    <span>System Dashboard</span>
                </a>
            }
            
            @if (displayRole == "BantayDagatAdmin")
            {
                <a class="@navClass("Feedback")" asp-controller="Home" asp-action="Feedback">
                    <span class="nav-icon report-icon" aria-hidden="true"></span>
                    <span>Community Reports</span>
                </a>
            }
            @if (displayRole == "FisheriesAdmin" || displayRole == "BantayDagatAdmin")
            {
                <a class="@navClass("FisherfolkInfo")" asp-controller="Home" asp-action="FisherfolkInfo">
                    <span class="nav-icon fisherfolk-icon" aria-hidden="true"></span>
                    <span>Fisherfolk Info</span>
                </a>
            }
            
        </nav>
    </div>

    @if (displayRole == "SuperAdmin" || displayRole == "FisheriesAdmin" || displayRole == "BantayDagatAdmin")
    {
        <div class="nav-group">
            <p class="nav-label">COORDINATION</p>
            <nav class="nav-menu">
                <a href="javascript:void(0)" class="nav-item" onclick="if(window.toggleAdminChat) { window.toggleAdminChat(); } else { alert('Admin Chat is not available for your session.'); }">
                    <span class="nav-icon" aria-hidden="true">💬</span>
                    <span>Admin Comms</span>
                </a>
            </nav>
        </div>
    }

    @if (displayRole == "FisheriesAdmin" || displayRole == "BantayDagatAdmin")
    {
        <div class="nav-group">
            <p class="nav-label">COMMUNICATION</p>
            <nav class="nav-menu">
                <a class="@navClass("Announcement")" asp-controller="Home" asp-action="Announcement">
                    <span class="nav-icon announcement-icon" aria-hidden="true"></span>
                    <span>Announcements</span>
                </a>
                <a class="@navClass("SMSOperations")" asp-controller="Home" asp-action="SMSOperations">
                    <span class="nav-icon report-icon" aria-hidden="true"></span>
                    <span>SMS Operations</span>
                </a>
            </nav>
        </div>
    }

    @if (displayRole == "SuperAdmin")
    {
        <div class="nav-group">
            <p class="nav-label">ADMINISTRATION (SUPER ADMIN)</p>
            <nav class="nav-menu">
                <a class="@navClass("UserManagement")" asp-controller="UserManagement" asp-action="Index">
                    <span class="nav-icon admin-icon" aria-hidden="true"></span>
                    <span>User Management</span>
                </a>
                <a class="@navClass("Monitoring")" asp-controller="SuperAdmin" asp-action="Monitoring">
                    <span class="nav-icon report-icon" aria-hidden="true"></span>
                    <span>Health & Settings</span>
                </a>
                <a class="@navClass("DataExport")" asp-controller="SuperAdmin" asp-action="DataExport">
                    <span class="nav-icon announcement-icon" aria-hidden="true"></span>
                    <span>Data Export Center</span>
                </a>
            </nav>
        </div>
    }


    <div class="nav-group">
        <p class="nav-label">ACCOUNT</p>
        <nav class="nav-menu">
            <form asp-controller="Account" asp-action="Logout" method="post" class="logout-form" style="margin: 0;">
                @Html.AntiForgeryToken()
                <button type="submit" class="nav-item btn-logout-link" style="background: none; border: none; width: 100%; text-align: left; cursor: pointer; display: flex; align-items: center; gap: 12px; padding: 10px 14px; color: #94a3b8; font-size: 0.9rem; font-weight: 500; border-radius: 8px; transition: all 0.2s;">
                    <span class="nav-icon logout-icon" aria-hidden="true"></span>
                    <span>Logout</span>
                </button>
            </form>
        </nav>
    </div>

    @if (!string.IsNullOrEmpty(displayName))
    {
        <div class="sidebar-profile-simple" style="display: flex; align-items: center; gap: 12px; padding: 16px 14px; border-top: 1px solid #1e293b; margin-top: auto;">
            <div style="font-size: 1.3rem; display: flex; align-items: center; justify-content: center; width: 32px; height: 32px; background-color: rgba(255,255,255,0.08); border-radius: 50%; color: #ffffff;">👤</div>
            <span style="font-size: 0.9rem; font-weight: 600; color: #ffffff; text-overflow: ellipsis; white-space: nowrap; overflow: hidden;" title="@displayName">@displayName</span>
        </div>
    }
</aside>

<script>
    function toggleMobileSidebar() {
        var sidebar = document.getElementById('appSidebar');
        var backdrop = document.getElementById('mobileSidebarBackdrop');
        if (sidebar) {
            sidebar.classList.toggle('mobile-open');
        }
        if (backdrop) {
            backdrop.classList.toggle('active');
        }
    }

    function closeMobileSidebar() {
        var sidebar = document.getElementById('appSidebar');
        var backdrop = document.getElementById('mobileSidebarBackdrop');
        if (sidebar) {
            sidebar.classList.remove('mobile-open');
        }
        if (backdrop) {
            backdrop.classList.remove('active');
        }
    }

    // Auto-close drawer when clicking any link if on mobile/tablet
    document.addEventListener('DOMContentLoaded', function () {
        var sidebar = document.getElementById('appSidebar');
        if (sidebar) {
            var navLinks = sidebar.querySelectorAll('.nav-item');
            navLinks.forEach(function (link) {
                link.addEventListener('click', function () {
                    if (window.innerWidth <= 1024) {
                        setTimeout(closeMobileSidebar, 150);
                    }
                });
            });
        }
    });
</script>
```

### Views/Shared/_Layout.cshtml (86 lines)

```html
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>@ViewData["Title"] - Bantay Dagat</title>
    <link rel="stylesheet" href="~/css/style.css" asp-append-version="true" />
</head>
<body>
    <main role="main" class="container">
        @RenderBody()
    </main>

    <script src="~/js/blotter-print.js" asp-append-version="true"></script>
    <script>
        (function () {
            function attachScrollbars() {
                if (window.innerWidth > 768) {
                    document.querySelectorAll('.mobile-hscroll-bar').forEach(function (el) { el.remove(); });
                    return;
                }
                var selectors = '.table-scroll-container, .table-responsive, .database-container:not(:has(.table-scroll-container)), .stats-grid, .stat-row, .top-metrics-grid, .sms-ops-cards-grid';
                document.querySelectorAll(selectors).forEach(function (container) {
                    if (container.dataset.hscrollBound === '1') {
                        if (typeof container._updateHScroll === 'function') container._updateHScroll();
                        return;
                    }
                    var bar = document.createElement('div');
                    bar.className = 'mobile-hscroll-bar';
                    var thumb = document.createElement('div');
                    thumb.className = 'mobile-hscroll-thumb';
                    bar.appendChild(thumb);
                    container.insertAdjacentElement('afterend', bar);

                    function update() {
                        var maxScroll = container.scrollWidth - container.clientWidth;
                        if (maxScroll <= 4) {
                            bar.style.display = 'none';
                            return;
                        }
                        bar.style.display = 'block';
                        var ratio = container.clientWidth / container.scrollWidth;
                        var thumbW = Math.max(36, Math.round(bar.clientWidth * ratio));
                        var maxLeft = Math.max(0, bar.clientWidth - thumbW);
                        var left = Math.round((container.scrollLeft / maxScroll) * maxLeft);
                        thumb.style.width = thumbW + 'px';
                        thumb.style.transform = 'translateX(' + left + 'px)';
                    }

                    // Allow dragging/tapping directly on the scrollbar track
                    var dragging = false;
                    function scrub(clientX) {
                        var rect = bar.getBoundingClientRect();
                        var pct = Math.min(1, Math.max(0, (clientX - rect.left) / rect.width));
                        container.scrollLeft = pct * (container.scrollWidth - container.clientWidth);
                    }
                    bar.addEventListener('pointerdown', function (e) {
                        dragging = true;
                        bar.setPointerCapture(e.pointerId);
                        scrub(e.clientX);
                    });
                    bar.addEventListener('pointermove', function (e) { if (dragging) scrub(e.clientX); });
                    bar.addEventListener('pointerup', function () { dragging = false; });
                    bar.addEventListener('pointercancel', function () { dragging = false; });

                    container.addEventListener('scroll', update, { passive: true });
                    container.dataset.hscrollBound = '1';
                    container._updateHScroll = update;
                    update();
                });
            }
            document.addEventListener('DOMContentLoaded', function () {
                attachScrollbars();
                setTimeout(attachScrollbars, 400);
                setTimeout(attachScrollbars, 1200);
            });
            window.addEventListener('resize', attachScrollbars);
        })();
    </script>
    
    @await Html.PartialAsync("_AdminChatWidget")

    @await RenderSectionAsync("Scripts", required: false)
</body>
</html>
```

### Views/Shared/_ValidationScriptsPartial.cshtml (3 lines)

```html
<script src="~/lib/jquery-validation/dist/jquery.validate.min.js"></script>
<script src="~/lib/jquery-validation-unobtrusive/jquery.validate.unobtrusive.min.js"></script>
```

### Views/Shared/Error.cshtml (26 lines)

```html
@model ErrorViewModel
@{
    ViewData["Title"] = "Error";
}

<h1 class="text-danger">Error.</h1>
<h2 class="text-danger">An error occurred while processing your request.</h2>

@if (Model.ShowRequestId)
{
    <p>
        <strong>Request ID:</strong> <code>@Model.RequestId</code>
    </p>
}

<h3>Development Mode</h3>
<p>
    Swapping to <strong>Development</strong> environment will display more detailed information about the error that occurred.
</p>
<p>
    <strong>The Development environment shouldn't be enabled for deployed applications.</strong>
    It can result in displaying sensitive information from exceptions to end users.
    For local debugging, enable the <strong>Development</strong> environment by setting the <strong>ASPNETCORE_ENVIRONMENT</strong> environment variable to <strong>Development</strong>
    and restarting the app.
</p>
```

### Views/SuperAdmin/DataExport.cshtml (63 lines)

```html
@{
    ViewData["Title"] = "Data Export & Reports";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "DataExport";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")
    <main class="main-content" style="padding: 20px;">

<header class="topbar">
    <div class="topbar-title-area">
        <h2>Data Export Center</h2>
        <p class="text-muted" style="margin-top: 4px; font-size: 0.9rem;">Generate comprehensive CSV reports across all system modules</p>
    </div>
    <div class="topbar-meta">
        <span class="date-indicator">
            <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
            </svg>
            <span>@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
        </span>
    </div>
</header>

<div class="content-grid export-cards-grid" style="grid-template-columns: 1fr 1fr; gap: 24px; margin-top: 24px;">
    <!-- Fisherfolk Registry -->
    <section class="panel text-center" style="padding: 40px 20px;">
        <span style="font-size: 3rem; display: block; margin-bottom: 16px;">👥</span>
        <h3 style="color: var(--text);">Fisherfolk Registry</h3>
        <p style="color: var(--text-muted); font-size: 0.95rem; margin-top: 8px; margin-bottom: 24px;">Export complete details of all registered fisherfolk, including vessel info and permits.</p>
        <a asp-controller="Home" asp-action="ExportFisherfolkCsv" class="btn-primary" style="display: inline-block; text-decoration: none;">Download CSV File</a>
    </section>

    <!-- Blotter Reports -->
    <section class="panel text-center" style="padding: 40px 20px;">
        <span style="font-size: 3rem; display: block; margin-bottom: 16px;">📋</span>
        <h3 style="color: var(--text);">Blotter Reports</h3>
        <p style="color: var(--text-muted); font-size: 0.95rem; margin-top: 8px; margin-bottom: 24px;">Export all recorded incidents, illegal fishing encounters, and response times.</p>
        <a asp-controller="SuperAdmin" asp-action="ExportBlottersCsv" class="btn-primary" style="background-color: #ef4444; display: inline-block; text-decoration: none;">Download CSV File</a>
    </section>

    <!-- SMS Logs -->
    <section class="panel text-center" style="padding: 40px 20px;">
        <span style="font-size: 3rem; display: block; margin-bottom: 16px;">✉️</span>
        <h3 style="color: var(--text);">SMS Delivery Logs</h3>
        <p style="color: var(--text-muted); font-size: 0.95rem; margin-top: 8px; margin-bottom: 24px;">Export the raw SMS log table containing timestamps, numbers, and delivery statuses.</p>
        <a asp-controller="SuperAdmin" asp-action="ExportSmsLogsCsv" class="btn-outline" style="display: inline-block; text-decoration: none;">Download CSV File</a>
    </section>

    <!-- Community Reports -->
    <section class="panel text-center" style="padding: 40px 20px;">
        <span style="font-size: 3rem; display: block; margin-bottom: 16px;">📢</span>
        <h3 style="color: var(--text);">Community Reports / SOS</h3>
        <p style="color: var(--text-muted); font-size: 0.95rem; margin-top: 8px; margin-bottom: 24px;">Export all raw SOS texts and feedback reports received from the fisherfolk.</p>
        <a asp-controller="Home" asp-action="ExportFeedbackCsv" class="btn-primary" style="background-color: #10b981; display: inline-block; text-decoration: none;">Download CSV File</a>
    </section>
</div>

    </main>
</div>
```

### Views/SuperAdmin/Monitoring.cshtml (111 lines)

```html
@model IEnumerable<ari_final_sa_capstone.Models.SMSLog>
@{
    ViewData["Title"] = "System Monitoring";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "SystemMonitoring";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")
    <main class="main-content" style="padding: 20px;">

<header class="topbar">
    <div class="topbar-title-area">
        <h2>System Monitoring & Health</h2>
        <p class="text-muted" style="margin-top: 4px; font-size: 0.9rem;">Live view of network status and raw SMS logs</p>
    </div>
    <div class="topbar-meta" style="display:flex; align-items:center; gap: 15px;">

        <span class="date-indicator">
            <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
            </svg>
            <span>@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
        </span>
    </div>
</header>

<section class="stats-grid" style="margin-top: 24px;">
    <article class="stat-card">
        <p class="stat-title">Network Status</p>
        @if (ViewBag.HardwareConnected == true)
        {
            <h3 class="status-online">Online</h3>
            <p class="stat-subtext positive">@ViewBag.HardwareStatusMessage</p>
        }
        else
        {
            <h3 class="status-offline" style="color: #dc2626;">Offline</h3>
            <p class="stat-subtext text-danger" style="font-size: 0.8rem;">@ViewBag.HardwareStatusMessage</p>
        }
    </article>
    
    <article class="stat-card">
        <p class="stat-title">Database Health</p>
        <h3 class="status-online">Good</h3>
        <p class="stat-subtext text-muted">Latency: < 20ms</p>
    </article>
    
    <article class="stat-card">
        <p class="stat-title">Modem Status</p>
        @if (ViewBag.HardwareConnected == true)
        {
            <h3 style="color: var(--text);">Active</h3>
            <p class="stat-subtext text-muted">Signal Strength: @ViewBag.HardwareSignalStrength%</p>
        }
        else
        {
            <h3 style="color: #94a3b8;">Disconnected</h3>
            <p class="stat-subtext text-muted">Signal Strength: 0%</p>
        }
    </article>
</section>

<section class="panel" style="margin-top: 24px;">
    <div class="panel-header">
        <h3>SMS Delivery Logs (Latest 50)</h3>
    </div>
    <div class="database-container sms-monitoring-table-wrap" style="max-height: 500px; overflow-y: auto;">
        <div class="table-scroll-container">
        <table class="fisherfolk-table" style="width: 100%; min-width: 680px;">
            <thead>
                <tr>
                    <th>Log ID</th>
                    <th>Type</th>
                    <th>Target Phone</th>
                    <th>Status</th>
                    <th>Time Sent</th>
                    <th>Time Received</th>
                </tr>
            </thead>
            <tbody>
                @foreach (var log in Model)
                {
                    var st = (log.Status ?? "").ToUpperInvariant();
                    <tr>
                        <td>#@log.SmsId</td>
                        <td><span class="role-pill super-admin">@log.MessageType</span></td>
                        <td style="white-space: nowrap;">@log.PhoneNumber</td>
                        <td class="font-weight-semibold @(st == "DELIVERED" ? "text-success" : (st == "FAILED" ? "text-danger" : "text-warning"))">
                            @log.Status
                        </td>
                        <td style="font-size: 0.85rem; color: var(--muted); white-space: nowrap;">@log.TimestampSent.ToString("yyyy-MM-dd HH:mm:ss")</td>
                        <td style="font-size: 0.85rem; color: var(--muted); white-space: nowrap;">@(log.TimestampReceived?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-")</td>
                    </tr>
                }
                @if(!Model.Any())
                {
                    <tr>
                        <td colspan="6" class="text-center py-4 text-muted">No SMS logs available.</td>
                    </tr>
                }
            </tbody>
        </table>
        </div>
    </div>
</section>

    </main>
</div>
```

### Views/SuperAdmin/Settings.cshtml (70 lines)

```html
@{
    ViewData["Title"] = "System Settings";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "SystemSettings";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")
    <main class="main-content" style="padding: 20px;">

<div class="content-header mb-4">
    <h2>System Settings</h2>
    <p class="text-muted">Configure hardware, gateway, and database maintenance</p>
</div>

<div class="row">
    <div class="col-md-6">
        <div class="card shadow-sm mb-4">
            <div class="card-header bg-white">
                <h5 class="mb-0">SMS Gateway Configuration (GSM Modem)</h5>
            </div>
            <div class="card-body">
                <form>
                    <div class="mb-3">
                        <label class="form-label">COM Port</label>
                        <select class="form-select">
                            <option>COM1</option>
                            <option>COM2</option>
                            <option selected>COM3</option>
                            <option>COM4</option>
                        </select>
                    </div>
                    <div class="mb-3">
                        <label class="form-label">Baud Rate</label>
                        <select class="form-select">
                            <option>9600</option>
                            <option selected>115200</option>
                        </select>
                    </div>
                    <div class="mb-3">
                        <label class="form-label">API Key (If using 3rd Party Gateway)</label>
                        <input type="password" class="form-control" value="xxxxxxxxxxxxxxxxxxxx" />
                    </div>
                    <button type="button" class="btn btn-primary px-4">Save Configuration</button>
                    <button type="button" class="btn btn-outline-secondary ms-2">Test Connection</button>
                </form>
            </div>
        </div>
    </div>
    
    <div class="col-md-6">
        <div class="card shadow-sm mb-4">
            <div class="card-header bg-white text-danger">
                <h5 class="mb-0">Database Maintenance</h5>
            </div>
            <div class="card-body">
                <p class="text-muted">Use these tools carefully. Creating a backup before running maintenance is highly recommended.</p>
                <div class="d-grid gap-3">
                    <button type="button" class="btn btn-outline-success">Generate Database Backup</button>
                    <button type="button" class="btn btn-outline-warning">Clear Old SMS Logs (> 1 Year)</button>
                    <button type="button" class="btn btn-outline-danger">Factory Reset All Settings</button>
                </div>
            </div>
        </div>
    </div>
</div>

    </main>
</div>
```

### Views/SuperAdmin/SystemDashboard.cshtml (66 lines)

```html
@{
    ViewData["Title"] = "System Dashboard";
    Layout = "~/Views/Shared/_Layout.cshtml";
    ViewData["ActivePage"] = "SystemDashboard";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")
    <main class="main-content" style="padding: 20px;">

<header class="topbar">
    <div class="topbar-title-area">
        <h2>Super Admin System Dashboard</h2>
        <p class="text-muted" style="margin-top: 4px; font-size: 0.9rem;">High-level overview of all system modules</p>
    </div>
    <div class="topbar-meta">
        <span class="date-indicator">
            <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
            </svg>
            <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
        </span>
    </div>
</header>

<section class="stats-grid" style="margin-top: 24px;">
    <article class="stat-card">
        <p class="stat-title">Registered Fisherfolk</p>
        <h3 style="color: var(--accent);">@ViewBag.TotalFisherfolk</h3>
        <p class="stat-subtext positive">Total active profiles</p>
    </article>
    
    <article class="stat-card">
        <p class="stat-title">Total Blotter Reports</p>
        <h3 style="color: #ef4444;">@ViewBag.TotalBlotters</h3>
        <p class="stat-subtext text-muted">Documented cases</p>
    </article>
    
    <article class="stat-card">
        <p class="stat-title">Total SMS Handled</p>
        <h3 style="color: #10b981;">@ViewBag.TotalSmsLogs</h3>
        <p class="stat-subtext text-muted">Sent & received logs</p>
    </article>
    
    <article class="stat-card">
        <p class="stat-title">Community Reports</p>
        <h3 style="color: #f59e0b;">@ViewBag.TotalCommunityReports</h3>
        <p class="stat-subtext text-muted">Submitted via feedback</p>
    </article>
</section>

<section class="panel" style="margin-top: 24px;">
    <div class="panel-header">
        <h3>System Activity Stream</h3>
    </div>
    <div class="database-container" style="text-align: center; padding: 60px 20px;">
        <span style="font-size: 3rem; color: #ddd; display: block; margin-bottom: 12px;">📈</span>
        <h4 style="color: var(--text);">All systems operational</h4>
        <p style="color: var(--text-muted); font-size: 0.95rem;">System is running smoothly and data is syncing in real-time.</p>
    </div>
</section>

    </main>
</div>
```

### Views/UserManagement/Index.cshtml (514 lines)

```html
@model ari_final_sa_capstone.Models.SuperAdminDashboardViewModel
@{
    ViewData["Title"] = "Super Admin Console";
    ViewData["ActivePage"] = "UserManagement";
}

<div class="dashboard-shell">
    @await Html.PartialAsync("_DashboardSidebar")

    <main class="main-content">
        <header class="topbar">
            <div class="topbar-title-area">
                <h2>Super Admin Console</h2>
            </div>
            <div class="topbar-meta">
                <span class="date-indicator">
                    <svg class="date-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <rect x="3" y="4" width="18" height="18" rx="2" ry="2"></rect>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M16 2v4M8 2v4M3 10h18"></path>
                    </svg>
                    <span id="currentDateDisplay">@DateTime.Now.ToString("dddd, MMMM dd, yyyy")</span>
                </span>
            </div>
        </header>

        <!-- Status Alerts -->
        @if (TempData["Success"] != null)
        {
            <div class="toast-alert success">
                <span class="toast-icon">✓</span>
                <span class="toast-msg">@TempData["Success"]</span>
            </div>
        }
        @if (TempData["Error"] != null)
        {
            <div class="toast-alert danger">
                <span class="toast-icon">✕</span>
                <span class="toast-msg">@TempData["Error"]</span>
            </div>
        }

        <!-- Top Overview Stats -->
        <section class="stats-grid">
            <article class="stat-card">
                <p class="stat-title">System Admins</p>
                <h3>@Model.Admins.Count</h3>
                <p class="stat-subtext positive">Active: @Model.Admins.Count(a => a.IsActive)</p>
            </article>
            <article class="stat-card">
                <p class="stat-title">Database Status</p>
                @if (Model.Diagnostics.DbConnectionOk)
                {
                    <h3 class="status-online">Online</h3>
                    <p class="stat-subtext positive">Connected: @Model.Diagnostics.DatabaseName</p>
                }
                else
                {
                    <h3 class="status-offline">Offline</h3>
                    <p class="stat-subtext negative">Connection failed</p>
                }
            </article>
            <article class="stat-card">
                <p class="stat-title">Audit Events (Today)</p>
                <h3 id="stat-audit-events-today">0</h3>
                <p class="stat-subtext text-muted" id="stat-audit-sub">Logged activities</p>
            </article>
        </section>

        <!-- Main Tab Controls -->
        <div class="log-tabs-panel admin-tabs">
            <div class="tabs-main">
                <button class="tab-button active" onclick="switchAdminTab('adminsTab', this)" type="button">Manage Admins (@Model.Admins.Count)</button>
                <button class="tab-button" onclick="switchAdminTab('auditTab', this)" type="button">System Audit Log</button>
                <button class="tab-button" onclick="switchAdminTab('diagnosticsTab', this)" type="button">⚙️ DB Diagnostics</button>
            </div>
        </div>

        <!-- ==================== TAB 1: MANAGE ADMINS ==================== -->
        <div class="admin-tab-content active" id="adminsTab">
            <div class="directory-header-section">
                <button class="btn-primary" onclick="openNewAdminModal()" type="button">
                    <svg fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">
                        <path stroke-linecap="round" stroke-linejoin="round" d="M12 4v16m8-8H4"></path>
                    </svg>
                    Register New Admin
                </button>
            </div>

            <div class="filters-search-panel">
                <div class="barangay-filters">
                    <button class="filter-button active" onclick="filterAdmins('all', this)" type="button">All Roles</button>
                    <button class="filter-button" onclick="filterAdmins('SuperAdmin', this)" type="button">Super Admins</button>
                    <button class="filter-button" onclick="filterAdmins('BantayDagatAdmin', this)" type="button">Bantay Dagat</button>
                    <button class="filter-button" onclick="filterAdmins('FisheriesAdmin', this)" type="button">Fisheries</button>
                </div>
                <div class="search-wrapper">
                    <svg class="search-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="16" height="16">
                        <circle cx="11" cy="11" r="8"></circle>
                        <path stroke-linecap="round" stroke-linejoin="round" d="M21 21l-4.35-4.35"></path>
                    </svg>
                    <input class="search-input" id="adminSearchInput" onkeyup="searchAdminList()" type="text" placeholder="Search administrators...">
                </div>
            </div>

            <div class="database-container">
                <table class="fisherfolk-table admin-table">
                    <thead>
                        <tr>
                            <th>Full Name</th>
                            <th>Email Address</th>
                            <th>Role / Privilege</th>
                            <th>Date Created</th>
                            <th style="text-align: center;">Status</th>
                            <th style="text-align: center;">Actions</th>
                        </tr>
                    </thead>
                    <tbody id="adminTableBody">
                        @foreach (var admin in Model.Admins)
                        {
                            <tr class="admin-row" data-role="@admin.Role">
                                <td class="admin-name font-weight-semibold">@admin.FullName</td>
                                <td>@admin.Email</td>
                                <td>
                                    @if (admin.Role == "SuperAdmin")
                                    {
                                        <span class="role-pill super-admin">Super Admin</span>
                                    }
                                    else if (admin.Role == "BantayDagatAdmin")
                                    {
                                        <span class="role-pill bd-admin">Bantay Dagat Admin</span>
                                    }
                                    else if (admin.Role == "FisheriesAdmin")
                                    {
                                        <span class="role-pill ff-admin">Fisheries Admin</span>
                                    }
                                </td>
                                <td>@admin.DateCreated.ToString("yyyy-MM-dd HH:mm")</td>
                                <td style="text-align: center;">
                                    <form asp-action="ToggleActive" method="post" style="display:inline;">
                                        @Html.AntiForgeryToken()
                                        <input type="hidden" name="id" value="@admin.Id" />
                                        <button type="submit" class="status-toggle-btn @(admin.IsActive ? "active" : "inactive")" title="Click to Toggle Status" @(admin.Role == "SuperAdmin" ? "disabled" : "")>
                                            @(admin.IsActive ? "Active" : "Disabled")
                                        </button>
                                    </form>
                                </td>
                                <td style="text-align: center;">
                                    <div class="action-buttons-group">
                                        <button class="action-btn key-btn" onclick="openResetPasswordModal('@admin.Id', '@admin.FullName')" title="Reset Password">🔑</button>
                                        @if (admin.Role != "SuperAdmin")
                                        {
                                            <form asp-action="DeleteAdmin" method="post" style="display:inline;" onsubmit="return confirm('Are you sure you want to delete this admin account?');">
                                                @Html.AntiForgeryToken()
                                                <input type="hidden" name="id" value="@admin.Id" />
                                                <button type="submit" class="action-btn delete-btn" title="Delete Account">🗑️</button>
                                            </form>
                                        }
                                    </div>
                                </td>
                            </tr>
                        }
                    </tbody>
                </table>
            </div>
        </div>



        <!-- ==================== TAB 4: SYSTEM AUDIT LOG ==================== -->
        <div class="admin-tab-content" id="auditTab">
            <section class="panel">
                <div class="panel-header">
                    <h3>Government System Audit Log</h3>
                </div>
                <p class="panel-subtitle" style="font-size: 0.95rem; color: var(--text-muted); margin-bottom: 20px;">
                    Tracks logins, registration creations, deactivations, password resets, and changes to records for strict accountability.
                </p>
                <div class="database-container" style="max-height: 500px; overflow-y: auto;">
                    <table class="fisherfolk-table">
                        <thead>
                            <tr>
                                <th>Timestamp</th>
                                <th>Actor / Administrator</th>
                                <th>Operation Description</th>
                                <th>Source Host</th>
                            </tr>
                        </thead>
                        <tbody id="auditLogsTableBody">
                            <!-- Populated dynamically in JS -->
                        </tbody>
                    </table>
                </div>
            </section>
        </div>

        <!-- ==================== TAB 5: DATABASE DIAGNOSTICS ==================== -->
        <div class="admin-tab-content" id="diagnosticsTab">
            <section class="panel system-diagnostic-panel">
                <div class="panel-header">
                    <h3>SQL Server Database Details</h3>
                </div>
                <div class="diagnostics-summary-grid">
                    <div class="summary-metric">
                        <span class="metric-label">Server Connection</span>
                        <span class="metric-val @(Model.Diagnostics.DbConnectionOk ? "text-success" : "text-danger")">
                            @(Model.Diagnostics.DbConnectionOk ? "CONNECTED" : "DISCONNECTED")
                        </span>
                    </div>
                    <div class="summary-metric">
                        <span class="metric-label">Database Name</span>
                        <span class="metric-val">@Model.Diagnostics.DatabaseName</span>
                    </div>
                    <div class="summary-metric full-width">
                        <span class="metric-label">Connection String (System)</span>
                        <code class="connection-string-code">@Model.Diagnostics.ConnectionString</code>
                    </div>
                </div>
            </section>

            <section class="panel database-tables-panel" style="margin-top: 20px;">
                <div class="panel-header">
                    <h3>Active Database Catalog Tables</h3>
                </div>
                <div class="database-container">
                    <table class="fisherfolk-table table-narrow">
                        <thead>
                            <tr>
                                <th>Table Schema &amp; Name</th>
                                <th style="text-align: right; padding-right: 40px;">Estimated Row Count</th>
                            </tr>
                        </thead>
                        <tbody>
                            @foreach (var table in Model.Diagnostics.Tables)
                            {
                                <tr>
                                    <td>
                                        <span class="table-icon">📂</span>
                                        <code class="table-name-code">dbo.@table.TableName</code>
                                    </td>
                                    <td class="font-weight-semibold" style="text-align: right; padding-right: 40px;">
                                        @table.RowCount.ToString("N0")
                                    </td>
                                </tr>
                            }
                        </tbody>
                    </table>
                </div>
            </section>
        </div>
    </main>
</div>

<!-- MODAL 1: REGISTER NEW ADMIN -->
<div class="modal hidden" id="registerAdminModal">
    <div class="modal-overlay" onclick="closeNewAdminModal()"></div>
    <div class="modal-content">
        <div class="modal-header">
            <h2>Register New Administrator</h2>
            <button class="modal-close" onclick="closeNewAdminModal()" type="button">&times;</button>
        </div>
        <div class="modal-body">
            <form asp-action="CreateAdmin" method="post" class="fisherfolk-form">
                @Html.AntiForgeryToken()
                <label class="field-group field-span-2">
                    <span class="field-label">Complete Name</span>
                    <input asp-for="NewAdmin.FullName" class="field-input" type="text" placeholder="e.g. John Doe" required>
                </label>
                <label class="field-group field-span-2">
                    <span class="field-label">Email Address</span>
                    <input asp-for="NewAdmin.Email" class="field-input" type="email" placeholder="email@example.com" required>
                </label>
                <label class="field-group field-span-2">
                    <span class="field-label">Initial Password</span>
                    <input asp-for="NewAdmin.Password" class="field-input" type="password" placeholder="Min. 6 characters" required>
                </label>
                <label class="field-group field-span-2">
                    <span class="field-label">Assigned Role Privilege</span>
                    <select asp-for="NewAdmin.Role" class="field-input" required>
                        <option value="">Select privilege level</option>
                        <option value="SuperAdmin">Super Admin (All Access)</option>
                        <option value="BantayDagatAdmin">Bantay Dagat Admin (Patrols/Incidents)</option>
                        <option value="FisheriesAdmin">Fisheries Admin (Registries)</option>
                    </select>
                </label>
                <div class="form-actions field-span-2" style="margin-top: 15px;">
                    <button class="form-btn form-btn-submit" type="submit">Register Administrator</button>
                    <button class="form-btn form-btn-reset" onclick="closeNewAdminModal()" type="button">Cancel</button>
                </div>
            </form>
        </div>
    </div>
</div>

<!-- MODAL 2: RESET PASSWORD -->
<div class="modal hidden" id="resetPasswordModal">
    <div class="modal-overlay" onclick="closeResetPasswordModal()"></div>
    <div class="modal-content">
        <div class="modal-header">
            <h2>Reset Password</h2>
            <button class="modal-close" onclick="closeResetPasswordModal()" type="button">&times;</button>
        </div>
        <div class="modal-body">
            <form asp-action="ResetPassword" method="post" class="fisherfolk-form">
                @Html.AntiForgeryToken()
                <input type="hidden" name="id" id="resetPasswordAdminId" />
                <div class="admin-reset-info field-span-2" style="margin-bottom: 15px; color: var(--text);">
                    Resetting password for: <strong id="resetPasswordAdminName">-</strong>
                </div>
                <label class="field-group field-span-2">
                    <span class="field-label">New Secure Password</span>
                    <input class="field-input" type="password" name="newPassword" placeholder="Min. 6 characters" required minlength="6">
                </label>
                <div class="form-actions field-span-2" style="margin-top: 15px;">
                    <button class="form-btn form-btn-submit" type="submit">Update Password</button>
                    <button class="form-btn form-btn-reset" onclick="closeResetPasswordModal()" type="button">Cancel</button>
                </div>
            </form>
        </div>
    </div>
</div>

@section Scripts {
    <script>
        // Check for Backend Audit event from MVC Actions and log it immediately to Client Database
        @if (TempData["AuditEvent"] != null)
        {
                    <text>
                            (function() {
                                var logs = JSON.parse(localStorage.getItem('bantay-dagat-audit-logs') || '[]');
                                logs.unshift({
                                    timestamp: new Date().toISOString(),
                                    user: 'super@admin.com',
                                    action: '@Html.Raw(TempData["AuditEvent"])',
                                    host: window.location.hostname || 'localhost'
                                });
                                localStorage.setItem('bantay-dagat-audit-logs', JSON.stringify(logs));
                            })();
                    </text>
        }

        // Set current date
        const d = new Date();
        const days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
        const months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
        document.getElementById("currentDateDisplay").textContent = `${days[d.getDay()]}, ${months[d.getMonth()]} ${d.getDate()}, ${d.getFullYear()}`;

        // Tab Switching
        function switchAdminTab(tabId, btn) {
            // Hide all tabs
            document.querySelectorAll('.admin-tab-content').forEach(el => el.classList.remove('active'));
            // Deactivate all tab buttons
            document.querySelectorAll('.admin-tabs .tab-button').forEach(el => el.classList.remove('active'));
            
            // Show selected tab
            document.getElementById(tabId).classList.add('active');
            // Activate clicked button
            btn.classList.add('active');
            
            // Refresh data for the specific tab
            if (tabId === 'adminsTab') {
                loadOverviewData();
            } else if (tabId === 'auditTab') {
                loadAuditLogs();
            }
        }

        // Search administrators
        function searchAdminList() {
            const input = document.getElementById("adminSearchInput");
            const filter = input.value.toUpperCase();
            const rows = document.querySelectorAll("#adminTableBody .admin-row");
            
            rows.forEach(row => {
                const nameCol = row.querySelector(".admin-name");
                const emailCol = row.cells[1];
                if (nameCol && emailCol) {
                    const text = (nameCol.textContent + " " + emailCol.textContent).toUpperCase();
                    row.style.display = text.indexOf(filter) > -1 ? "" : "none";
                }
            });
        }

        // Filter administrators by role
        function filterAdmins(role, btn) {
            // Deactivate other filter buttons
            document.querySelectorAll('.filters-search-panel .filter-button').forEach(b => b.classList.remove('active'));
            btn.classList.add('active');

            const rows = document.querySelectorAll("#adminTableBody .admin-row");
            rows.forEach(row => {
                if (role === 'all') {
                    row.style.display = "";
                } else {
                    row.style.display = row.getAttribute('data-role') === role ? "" : "none";
                }
            });
        }

        // Modal triggers
        function openNewAdminModal() {
            document.getElementById("registerAdminModal").classList.remove("hidden");
        }
        function closeNewAdminModal() {
            document.getElementById("registerAdminModal").classList.add("hidden");
        }

        function openResetPasswordModal(id, name) {
            document.getElementById("resetPasswordAdminId").value = id;
            document.getElementById("resetPasswordAdminName").textContent = name;
            document.getElementById("resetPasswordModal").classList.remove("hidden");
        }
        function closeResetPasswordModal() {
            document.getElementById("resetPasswordModal").classList.add("hidden");
        }

        // Hide alert toasts after 4 seconds
        setTimeout(() => {
            document.querySelectorAll('.toast-alert').forEach(el => {
                el.style.opacity = '0';
                el.style.transform = 'translateY(-10px)';
                setTimeout(() => el.remove(), 400);
            });
        }, 4000);

        // ==========================================
        // DYNAMIC LOCAL STORAGE LOAD & OVERVIEW SYNC
        // ==========================================
        function loadOverviewData() {
            // Update Audit events stats
            var logs = JSON.parse(localStorage.getItem('bantay-dagat-audit-logs') || '[]');
            var today = new Date().toLocaleDateString();
            var todayLogs = logs.filter(l => new Date(l.timestamp).toLocaleDateString() === today).length;
            
            var auditEventsEl = document.getElementById('stat-audit-events-today');
            if (auditEventsEl) {
                auditEventsEl.textContent = todayLogs;
            }
            var auditSubEl = document.getElementById('stat-audit-sub');
            if (auditSubEl) {
                auditSubEl.textContent = `${logs.length} total events in trail`;
            }
        }



        // ==========================================
        // AUDIT LOG MANAGEMENT
        // ==========================================
        function loadAuditLogs() {
            var logs = JSON.parse(localStorage.getItem('bantay-dagat-audit-logs') || '[]');
            
            // Seed default events if audit trail is empty
            if (!logs.length) {
                logs = [
                    { timestamp: new Date(Date.now() - 3600000 * 24).toISOString(), user: 'system_initializer', action: 'Government database tables migrations applied', host: 'localhost' },
                    { timestamp: new Date(Date.now() - 3600000 * 23.5).toISOString(), user: 'system_initializer', action: 'Roles seeded: SuperAdmin, BantayDagatAdmin, FisherfolkAdmin', host: 'localhost' },
                    { timestamp: new Date(Date.now() - 3600000 * 23).toISOString(), user: 'super@admin.com', action: 'SuperAdmin Account initialized', host: '127.0.0.1' }
                ];
                localStorage.setItem('bantay-dagat-audit-logs', JSON.stringify(logs));
            }

            var body = document.getElementById('auditLogsTableBody');
            if (body) {
                body.innerHTML = logs.map(l => {
                    var d = new Date(l.timestamp);
                    var timeStr = d.toLocaleDateString() + ' ' + d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
                    return `
                        <tr>
                            <td style="font-size: 0.85rem; color: var(--muted);">${timeStr}</td>
                            <td class="font-weight-semibold"><code>${l.user}</code></td>
                            <td>${l.action}</td>
                            <td><small class="text-muted">${l.host || '127.0.0.1'}</small></td>
                        </tr>
                    `;
                }).join('');
            }
        }

        function logAuditEvent(actionText) {
            var logs = JSON.parse(localStorage.getItem('bantay-dagat-audit-logs') || '[]');
            logs.unshift({
                timestamp: new Date().toISOString(),
                user: 'super@admin.com',
                action: actionText,
                host: window.location.hostname || 'localhost'
            });
            localStorage.setItem('bantay-dagat-audit-logs', JSON.stringify(logs));
            loadOverviewData(); // Update real-time
            loadAuditLogs();    // Update real-time
        }

        function clearAuditTrail() {
            if (confirm("Permanently clear system audit trail logs?")) {
                localStorage.removeItem('bantay-dagat-audit-logs');
                loadOverviewData(); // Update real-time
                loadAuditLogs();    // Update real-time
            }
        }

        // Initialize lists on load
        document.addEventListener('DOMContentLoaded', function() {
            loadOverviewData();
            
            // Listen for changes from other tabs/windows for real-time sync
            window.addEventListener('storage', function(e) {
                if (e.key === 'bantay-dagat-audit-logs') {
                    loadOverviewData();
                    loadAuditLogs();
                }
            });
        });
    </script>
}
```

## 8. Frontend JavaScript (wwwroot/js)

### wwwroot/js/admin-chat.js (722 lines)

```javascript
document.addEventListener("DOMContentLoaded", function () {
    const chatWidget = document.getElementById("admin-chat-widget");
    if (!chatWidget) return;

    // Elements
    const chatHeader = document.getElementById("chat-header");
    const chatBody = chatWidget.querySelector(".chat-body");
    const chatToggleIcon = document.getElementById("chat-toggle-icon");
    const chatToggleBtn = document.getElementById("chat-toggle-btn");
    const chatUnreadBadge = document.getElementById("chat-unread-badge");
    const chatMessages = document.getElementById("chat-messages");
    const messageInput = document.getElementById("chat-message-input");
    const sendBtn = document.getElementById("chat-send-btn");
    const typingIndicator = document.getElementById("chat-typing-indicator");
    const searchInput = document.getElementById("chat-search-input");
    const searchClearBtn = document.getElementById("chat-search-clear");
    const alertToggle = document.getElementById("chat-alert-toggle");
    
    // Online Panel Elements
    const onlineSectionToggle = document.getElementById("online-section-toggle");
    const onlineIndicator = document.getElementById("chat-online-indicator");
    const onlineUsersWrapper = document.getElementById("online-users-wrapper");
    const onlineUsersList = document.getElementById("online-users-list");
    const onlineCountText = document.getElementById("chat-online-count-text");
    const onlineUsersCountTag = document.getElementById("online-users-count-tag");
    const onlineListChevron = document.getElementById("online-list-chevron");

    // Attachment Modal Elements
    const attachBtn = document.getElementById("chat-attach-btn");
    const attachModal = document.getElementById("chat-attachment-modal");
    const attachCloseBtn = document.getElementById("chat-attachment-close");
    const attachList = document.getElementById("chat-attachment-list");
    const attachTypeSelect = document.getElementById("chat-attachment-type");
    const attachSearchInput = document.getElementById("chat-attachment-search");
    const attachPreview = document.getElementById("chat-attachment-preview");
    const attachNameSpan = document.getElementById("chat-attachment-name");
    const attachTypeBadge = document.getElementById("chat-attachment-type-badge");
    const attachIconSpan = document.getElementById("chat-attachment-icon");
    const attachClearBtn = document.getElementById("chat-attachment-clear");

    // State Variables
    let isChatOpen = false;
    let isOnlinePanelOpen = true;
    let unreadCount = 0;
    let currentUserId = chatWidget.dataset.currentUserId || "";
    let currentUserName = chatWidget.dataset.currentUserName || "Admin";
    let currentUserRole = chatWidget.dataset.currentUserRole || "Admin";
    let selectedAttachment = null;
    let onlineUsersMap = new Map(); // Key: userId -> { userId, userName, role }
    let rawMessagesHistory = [];

    // 1. Fetch current user info if not populated from Razor
    if (!currentUserId) {
        fetch('/api/AdminChat/currentUser')
            .then(res => res.ok ? res.json() : null)
            .then(user => {
                if (user) {
                    currentUserId = user.userId || "";
                    currentUserName = user.userName || currentUserName;
                    currentUserRole = user.role || currentUserRole;
                }
            })
            .catch(() => {});
    }

    // 2. Setup SignalR Connection
    const connection = new signalR.HubConnectionBuilder()
        .withUrl("/adminChatHub")
        .withAutomaticReconnect([0, 2000, 5000, 10000])
        .build();

    // 3. Connect to SignalR
    connection.start().then(() => {
        loadHistory();
        getUnreadCount();
        fetchOnlineUsersFallback();
        try {
            connection.invoke("RequestOnlineUsers").catch(() => {});
        } catch(e) {}
    }).catch(err => {
        console.warn("SignalR Connection Warning:", err);
        // Fallback: still load messages and online users via REST
        loadHistory();
        getUnreadCount();
        fetchOnlineUsersFallback();
    });

    // Handle full online users list from server
    connection.on("OnlineUsersList", function (usersList) {
        if (Array.isArray(usersList)) {
            onlineUsersMap.clear();
            usersList.forEach(u => {
                if (u && u.userId) {
                    onlineUsersMap.set(u.userId, {
                        userId: u.userId,
                        userName: u.userName || "Admin",
                        role: u.role || "Admin"
                    });
                }
            });
            ensureCurrentUserInOnlineMap();
            renderOnlineUsers();
        }
    });

    // Handle single user coming online
    connection.on("UserOnline", function (userId, userName, role) {
        if (userId) {
            onlineUsersMap.set(userId, {
                userId: userId,
                userName: userName || "Admin",
                role: role || "Admin"
            });
            renderOnlineUsers();
        }
    });

    // Handle user disconnecting
    connection.on("UserOffline", function (userId) {
        if (userId && onlineUsersMap.has(userId)) {
            // If it's not the current user in another tab
            if (userId !== currentUserId) {
                onlineUsersMap.delete(userId);
            }
            renderOnlineUsers();
        }
    });

    function ensureCurrentUserInOnlineMap() {
        if (currentUserId && !onlineUsersMap.has(currentUserId)) {
            onlineUsersMap.set(currentUserId, {
                userId: currentUserId,
                userName: currentUserName,
                role: currentUserRole
            });
        }
    }

    function fetchOnlineUsersFallback() {
        fetch('/api/AdminChat/onlineUsers')
            .then(res => res.ok ? res.json() : [])
            .then(data => {
                if (Array.isArray(data) && data.length > 0) {
                    data.forEach(u => {
                        if (u && u.userId) {
                            onlineUsersMap.set(u.userId, {
                                userId: u.userId,
                                userName: u.userName || "Admin",
                                role: u.role || "Admin"
                            });
                        }
                    });
                }
                ensureCurrentUserInOnlineMap();
                renderOnlineUsers();
            })
            .catch(() => {
                ensureCurrentUserInOnlineMap();
                renderOnlineUsers();
            });
    }

    // Render Who's Online list
    function renderOnlineUsers() {
        ensureCurrentUserInOnlineMap();
        const users = Array.from(onlineUsersMap.values());
        const count = users.length;

        if (onlineCountText) onlineCountText.textContent = `${count} Online`;
        if (onlineUsersCountTag) onlineUsersCountTag.textContent = count;

        if (!onlineUsersList) return;
        onlineUsersList.innerHTML = '';

        if (count === 0) {
            onlineUsersList.innerHTML = `
                <div style="font-size: 11px; color: #94a3b8; text-align: center; padding: 10px;">
                    No other administrators currently online
                </div>
            `;
            return;
        }

        // Sort so current user is at the top
        users.sort((a, b) => {
            if (a.userId === currentUserId) return -1;
            if (b.userId === currentUserId) return 1;
            return (a.userName || "").localeCompare(b.userName || "");
        });

        users.forEach(u => {
            const isMe = (u.userId === currentUserId);
            const displayRole = formatRoleName(u.role);

            const item = document.createElement("div");
            item.className = "online-user-item";
            item.innerHTML = `
                <div class="online-user-name">
                    <span class="online-dot"></span>
                    <span>${escapeHtml(u.userName)}</span>
                    ${isMe ? '<span class="you-tag">You</span>' : ''}
                </div>
                <span class="role-tag">${escapeHtml(displayRole)}</span>
            `;
            onlineUsersList.appendChild(item);
        });
    }

    function formatRoleName(role) {
        if (!role) return "Admin";
        if (role === "SuperAdmin") return "Super Admin";
        if (role === "BantayDagatAdmin") return "Bantay Dagat Admin";
        if (role === "FisheriesAdmin") return "Fisheries (MAO) Admin";
        return role;
    }

    // Toggle Online Users Panel
    function toggleOnlinePanel(forceState) {
        if (typeof forceState === "boolean") {
            isOnlinePanelOpen = forceState;
        } else {
            isOnlinePanelOpen = !isOnlinePanelOpen;
        }

        if (onlineUsersWrapper) {
            onlineUsersWrapper.style.display = isOnlinePanelOpen ? "block" : "none";
        }
        if (onlineListChevron) {
            onlineListChevron.style.transform = isOnlinePanelOpen ? "rotate(0deg)" : "rotate(180deg)";
        }
    }

    if (onlineSectionToggle) {
        onlineSectionToggle.addEventListener("click", () => toggleOnlinePanel());
    }
    if (onlineIndicator) {
        onlineIndicator.addEventListener("click", (e) => {
            e.stopPropagation();
            if (!isChatOpen) {
                openChat();
            }
            toggleOnlinePanel(true);
        });
    }

    // 4. Handle Incoming Messages
    connection.on("ReceiveMessage", function (msg) {
        rawMessagesHistory.push(msg);
        appendMessage(msg);

        const isSelf = (msg.senderId === currentUserId) || 
                       (currentUserName && msg.senderName === currentUserName);

        if (!isChatOpen && !isSelf) {
            unreadCount++;
            updateUnreadBadge();
            playNotificationChime();
            showBrowserNotification(msg.senderName, msg.content || "Sent an attachment");
        } else if (isChatOpen) {
            markMessagesAsRead();
        }
    });

    // 5. Open / Toggle Chat Widget
    function openChat() {
        isChatOpen = true;
        chatWidget.classList.remove("collapsed");
        chatBody.style.display = "flex";
        if (chatToggleIcon) {
            chatToggleIcon.innerHTML = `<path stroke-linecap="round" stroke-linejoin="round" d="M19 9l-7 7-7-7"></path>`;
        }
        unreadCount = 0;
        updateUnreadBadge();
        markMessagesAsRead();
        scrollToBottom();
        if (messageInput) messageInput.focus();
    }

    function closeChat() {
        isChatOpen = false;
        chatWidget.classList.add("collapsed");
        chatBody.style.display = "none";
        if (chatToggleIcon) {
            chatToggleIcon.innerHTML = `<path stroke-linecap="round" stroke-linejoin="round" d="M5 15l7-7 7 7"></path>`;
        }
    }

    chatHeader.addEventListener("click", function (e) {
        // Prevent toggle if clicking on pill button directly
        if (e.target.closest("#chat-online-pill-btn")) return;
        if (isChatOpen) {
            closeChat();
        } else {
            openChat();
        }
    });

    window.toggleAdminChat = function() {
        if (isChatOpen) closeChat();
        else openChat();
    };

    // 6. Send Message Logic
    if (sendBtn) sendBtn.addEventListener("click", sendMessage);

    if (messageInput) {
        messageInput.addEventListener("keydown", function (e) {
            if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault();
                sendMessage();
            }
        });
    }

    function sendMessage() {
        const text = messageInput.value.trim();
        if (!text && !selectedAttachment) return;

        const type = (alertToggle && alertToggle.checked) ? "ALERT" : "TEXT";

        let rId = null, rType = null, rTitle = null;
        if (selectedAttachment) {
            rId = parseInt(selectedAttachment.id, 10);
            rType = selectedAttachment.type;
            rTitle = selectedAttachment.title;
        }

        connection.invoke("SendMessage", text, type, rId, rType, rTitle)
            .catch(err => {
                console.error("Error sending message via SignalR:", err);
            });

        messageInput.value = "";
        if (alertToggle) alertToggle.checked = false;
        clearAttachment();
        messageInput.focus();
    }

    // 7. Render Message in Thread
    function appendMessage(msg) {
        const isSelf = (msg.senderId === currentUserId) || 
                       (currentUserName && msg.senderName === currentUserName);
        const isAlert = (msg.type === "ALERT");

        const row = document.createElement("div");
        row.className = `message-row ${isSelf ? 'sent' : 'received'}`;

        let attachmentsHtml = '';
        if (msg.attachments && msg.attachments.length > 0) {
            attachmentsHtml = msg.attachments.map(a => {
                const type = (a.resourceType || a.ResourceType || "").toUpperCase();
                const id = a.resourceId || a.resourceID || a.ResourceID;
                const title = a.resourceTitle || a.ResourceTitle || "Attached Resource";

                let badgeText = "RESOURCE";
                if (type === "INCIDENT") {
                    badgeText = "INCIDENT #" + (id || '');
                }
                else if (type === "ANNOUNCEMENT") {
                    badgeText = "ANNOUNCEMENT #" + (id || '');
                }
                else if (type === "FISHERFOLK") {
                    badgeText = "FISHERFOLK #" + (id || '');
                }

                return `
                    <div class="chat-resource-card" onclick="window.openAttachedResource('${type}', '${id}'); return false;" title="Click to open report">
                        <span class="chat-badge-pill">${badgeText}</span>
                        <div class="chat-card-headline">${escapeHtml(title)}</div>
                    </div>
                `;
            }).join('');
        }

        let contentHtml = '';
        if (msg.content) {
            contentHtml = escapeHtml(msg.content);
            // Linkify URLs
            const urlRegex = /(\b(https?|ftp|file):\/\/[-A-Z0-9+&@#\/%?=~_|!:,.;]*[-A-Z0-9+&@#\/%=~_|])/ig;
            contentHtml = contentHtml.replace(urlRegex, function (url) {
                return `<a href="${url}" target="_blank" rel="noopener">${url}</a>`;
            });
        }

        const timeStr = msg.timestamp ? formatMessageTime(msg.timestamp) : "";

        let senderHeader = '';
        if (!isSelf) {
            const roleShort = formatRoleName(msg.senderRole);
            senderHeader = `
                <div class="message-sender">
                    ${escapeHtml(msg.senderName)} <span style="font-weight:400; color:#64748b; font-size:10px;">(${escapeHtml(roleShort)})</span>
                </div>
            `;
        }

        let alertTag = '';
        if (isAlert) {
            alertTag = `
                <div class="alert-heading">High Priority Alert</div>
            `;
        }

        const isAttachmentOnly = attachmentsHtml && !contentHtml && !isAlert;

        row.innerHTML = `
            ${senderHeader}
            <div class="message-bubble ${isAlert ? 'alert-bubble' : ''} ${isAttachmentOnly ? 'attachment-only-bubble' : ''}">
                ${alertTag}
                ${contentHtml ? `<div style="margin-bottom: ${attachmentsHtml ? '8px' : '0'};">${contentHtml}</div>` : ''}
                ${attachmentsHtml}
            </div>
            <div class="message-time">${timeStr}</div>
        `;

        chatMessages.appendChild(row);
        scrollToBottom();
    }

    function formatMessageTime(dateInput) {
        const d = new Date(dateInput);
        if (isNaN(d.getTime())) return "";
        return d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    }

    // 8. Open Attached Resource link
    window.openAttachedResource = function (type, id) {
        const t = (type || "").toUpperCase();
        if (t === 'ANNOUNCEMENT') {
            window.open('/Home/Announcement?view_id=' + id, '_blank');
        } else if (t === 'INCIDENT') {
            // Direct to the official Blotter Report form (not the edit form)
            if (typeof window.openBlotterPaperById === 'function') {
                window.openBlotterPaperById(id);
            } else {
                window.open('/BlotterReport?open_id=' + id, '_blank');
            }
        } else if (t === 'FISHERFOLK') {
            window.open('/Home/FisherfolkInfo?view_id=' + id, '_blank');
        } else {
            alert('Opening ' + t + ': #' + id);
        }
    };

    // 9. Load History & Search
    function loadHistory(query = "") {
        fetch('/api/AdminChat/history?query=' + encodeURIComponent(query))
            .then(res => res.ok ? res.json() : [])
            .then(data => {
                rawMessagesHistory = data;
                renderHistoryMessages(data);
            })
            .catch(err => console.error("Error loading history:", err));
    }

    function renderHistoryMessages(messages) {
        if (!chatMessages) return;
        chatMessages.innerHTML = '';
        if (messages.length === 0) {
            chatMessages.innerHTML = `
                <div style="text-align: center; color: #94a3b8; font-size: 12px; margin: auto; padding: 20px;">
                    No messages found. Start the conversation!
                </div>
            `;
            return;
        }
        messages.forEach(msg => appendMessage(msg));
        scrollToBottom();
    }

    let searchTimer;
    if (searchInput) {
        searchInput.addEventListener("input", function () {
            const val = this.value.trim();
            if (searchClearBtn) searchClearBtn.style.display = val ? "flex" : "none";

            clearTimeout(searchTimer);
            searchTimer = setTimeout(() => {
                loadHistory(val);
            }, 300);
        });
    }

    if (searchClearBtn) {
        searchClearBtn.addEventListener("click", function () {
            searchInput.value = "";
            searchClearBtn.style.display = "none";
            loadHistory("");
            searchInput.focus();
        });
    }

    // 10. Attachment Picker Logic
    let allFetchedResources = [];

    function fetchResources(type = "ALL", search = "") {
        if (!attachList) return;
        attachList.innerHTML = `<div style="padding: 16px; text-align: center; color: #64748b; font-size: 12px;">Loading system records...</div>`;

        fetch(`/api/AdminChat/resources?type=${encodeURIComponent(type)}&search=${encodeURIComponent(search)}`)
            .then(res => res.ok ? res.json() : [])
            .then(data => {
                allFetchedResources = data;
                renderResourceItems(data);
            })
            .catch(() => {
                attachList.innerHTML = `<div style="padding: 16px; text-align: center; color: #ef4444; font-size: 12px;">Unable to load resources.</div>`;
            });
    }

    function renderResourceItems(items) {
        if (!attachList) return;
        attachList.innerHTML = '';

        if (!items || items.length === 0) {
            attachList.innerHTML = `<div style="padding: 16px; text-align: center; color: #64748b; font-size: 12px;">No matching records found.</div>`;
            return;
        }

        items.forEach(r => {
            const itemDiv = document.createElement("div");
            itemDiv.className = "chat-res-item";

            let typeIcon = "📎";
            let typeColor = "#0284c7";
            if (r.type === "INCIDENT") { typeIcon = "📋"; typeColor = "#dc2626"; }
            else if (r.type === "ANNOUNCEMENT") { typeIcon = "📢"; typeColor = "#2563eb"; }
            else if (r.type === "FISHERFOLK") { typeIcon = "🎣"; typeColor = "#059669"; }

            itemDiv.innerHTML = `
                <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom: 2px;">
                    <span style="font-size:10px; font-weight:700; color:${typeColor}; text-transform:uppercase;">
                        ${typeIcon} ${r.type} #${r.id || ''}
                    </span>
                    <span style="font-size:10px; color:#94a3b8;">${r.date ? new Date(r.date).toLocaleDateString() : ''}</span>
                </div>
                <div style="font-weight:600; font-size:12px; color:#1e293b;">${escapeHtml(r.title || 'Untitled')}</div>
                ${r.body ? `<div style="font-size:11px; color:#64748b; margin-top:2px; display:-webkit-box; -webkit-line-clamp:1; -webkit-box-orient:vertical; overflow:hidden;">${escapeHtml(r.body)}</div>` : ''}
            `;

            itemDiv.onclick = () => {
                selectedAttachment = r;
                if (attachNameSpan) attachNameSpan.textContent = r.title || "Attached Item";
                if (attachTypeBadge) attachTypeBadge.textContent = r.type || "RESOURCE";
                if (attachIconSpan) attachIconSpan.textContent = typeIcon;
                if (attachPreview) attachPreview.style.display = "flex";
                if (attachModal) attachModal.style.display = "none";
                if (messageInput) messageInput.focus();
            };

            attachList.appendChild(itemDiv);
        });
    }

    if (attachBtn) {
        attachBtn.addEventListener("click", function () {
            if (attachModal) attachModal.style.display = "flex";
            if (attachTypeSelect) attachTypeSelect.value = "ALL";
            if (attachSearchInput) attachSearchInput.value = "";
            fetchResources("ALL", "");
        });
    }

    if (attachCloseBtn) {
        attachCloseBtn.addEventListener("click", () => {
            if (attachModal) attachModal.style.display = "none";
        });
    }

    if (attachClearBtn) {
        attachClearBtn.addEventListener("click", clearAttachment);
    }

    if (attachTypeSelect) {
        attachTypeSelect.addEventListener("change", function () {
            fetchResources(this.value, attachSearchInput ? attachSearchInput.value : "");
        });
    }

    if (attachSearchInput) {
        let attachSearchTimer;
        attachSearchInput.addEventListener("input", function () {
            clearTimeout(attachSearchTimer);
            attachSearchTimer = setTimeout(() => {
                fetchResources(attachTypeSelect ? attachTypeSelect.value : "ALL", this.value.trim());
            }, 300);
        });
    }

    function clearAttachment() {
        selectedAttachment = null;
        if (attachPreview) attachPreview.style.display = "none";
    }

    // 11. Read Status & Badges
    function markMessagesAsRead() {
        fetch('/api/AdminChat/markRead', { method: 'POST' }).catch(() => {});
    }

    function getUnreadCount() {
        fetch('/api/AdminChat/unreadCount')
            .then(res => res.ok ? res.json() : { count: 0 })
            .then(data => {
                unreadCount = data.count || 0;
                updateUnreadBadge();
            })
            .catch(() => {});
    }

    function updateUnreadBadge() {
        if (!chatUnreadBadge) return;
        if (unreadCount > 0) {
            chatUnreadBadge.textContent = unreadCount > 99 ? "99+" : unreadCount;
            chatUnreadBadge.style.display = "inline-block";
        } else {
            chatUnreadBadge.style.display = "none";
        }
    }

    // 12. Audio Synthesis Chime (Reliable, zero external file dependency!)
    function playNotificationChime() {
        try {
            const AudioCtx = window.AudioContext || window.webkitAudioContext;
            if (!AudioCtx) return;
            const ctx = new AudioCtx();
            const now = ctx.currentTime;

            // Tone 1: Gentle pleasant ding (587.33 Hz - D5)
            const osc1 = ctx.createOscillator();
            const gain1 = ctx.createGain();
            osc1.type = "sine";
            osc1.frequency.setValueAtTime(587.33, now);
            gain1.gain.setValueAtTime(0.15, now);
            gain1.gain.exponentialRampToValueAtTime(0.001, now + 0.3);
            osc1.connect(gain1);
            gain1.connect(ctx.destination);
            osc1.start(now);
            osc1.stop(now + 0.3);

            // Tone 2: Ascending chime (880 Hz - A5)
            const osc2 = ctx.createOscillator();
            const gain2 = ctx.createGain();
            osc2.type = "sine";
            osc2.frequency.setValueAtTime(880, now + 0.12);
            gain2.gain.setValueAtTime(0.18, now + 0.12);
            gain2.gain.exponentialRampToValueAtTime(0.001, now + 0.45);
            osc2.connect(gain2);
            gain2.connect(ctx.destination);
            osc2.start(now + 0.12);
            osc2.stop(now + 0.45);
        } catch (e) {
            // Audio context blocked or unsupported
        }
    }

    function showBrowserNotification(title, body) {
        if (!("Notification" in window)) return;
        if (Notification.permission === "granted") {
            try {
                new Notification(`Admin Chat: ${title}`, {
                    body: body,
                    icon: '/logo-bantaydagat.jpg'
                });
            } catch(e) {}
        }
    }

    if ("Notification" in window && Notification.permission !== "denied" && Notification.permission !== "granted") {
        Notification.requestPermission();
    }

    function scrollToBottom() {
        const container = document.getElementById("chat-messages-container");
        if (container) {
            container.scrollTop = container.scrollHeight;
        }
    }

    function escapeHtml(unsafe) {
        if (!unsafe) return "";
        return String(unsafe)
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;")
            .replace(/'/g, "&#039;");
    }

    // 13. Typing Indicator
    let typingTimer;
    let isTyping = false;
    if (messageInput) {
        messageInput.addEventListener("input", function () {
            if (!isTyping) {
                isTyping = true;
                connection.invoke("SendTypingIndicator").catch(() => {});
            }
            clearTimeout(typingTimer);
            typingTimer = setTimeout(() => {
                isTyping = false;
            }, 2500);
        });
    }

    let hideTypingTimer;
    connection.on("UserTyping", function (userId, userName, role) {
        if (isChatOpen && userId !== currentUserId && typingIndicator) {
            const typingText = document.getElementById("typing-text");
            if (typingText) {
                typingText.textContent = `${userName || role || 'Admin'} is typing...`;
            }
            typingIndicator.style.display = "flex";
            scrollToBottom();

            clearTimeout(hideTypingTimer);
            hideTypingTimer = setTimeout(() => {
                typingIndicator.style.display = "none";
            }, 3000);
        }
    });
});
```

### wwwroot/js/announcement.js (903 lines)

```javascript
(function () {
    var ANNOUNCEMENT_STORAGE_KEY = "bantay-dagat-announcements";
    var PASSWORD = "bantay";
    var STORAGE_KEY = "bantay-dagat-authenticated";

    // SignalR Connection
    var connection = null;
    if (typeof signalR !== "undefined") {
        try {
            connection = new signalR.HubConnectionBuilder()
                .withUrl("/smsprogress")
                .build();

            connection.on("ReceiveProgress", function (data) {
                var progressDiv = document.getElementById("liveProgress-" + data.announcementId);
                if (progressDiv) {
                    progressDiv.innerHTML = `
                        <div style="background:#eff6ff; border:1px solid #bfdbfe; padding:16px; border-radius:8px; margin-top:20px;">
                            <h4 style="margin:0 0 8px 0; color:#1e40af;">Live Send Progress</h4>
                            <p style="margin:0 0 4px 0; font-weight:bold;">Progress: ${data.delivered + data.failed}/${data.total} (${data.percent}%)</p>
                            <p style="margin:0; font-size:0.9rem; color:#4b5563;">Delivered: <span style="color:#059669">${data.delivered}</span> | Sending: <span style="color:#2563eb">${data.sending}</span> | Pending: <span style="color:#d97706">${data.pending}</span> | Failed: <span style="color:#dc2626">${data.failed}</span></p>
                        </div>
                    `;
                }

                // Fix: Update local browser memory so the table says DELIVERED!
                if (data.percent === 100) {
                    var items = readAnnouncements();
                    var index = items.findIndex(i => i.id === "ann-" + data.announcementId);
                    if (index !== -1 && items[index].status !== "Delivered") {
                        items[index].status = "Delivered";
                        saveAnnouncements(items);
                        renderAnnouncements();
                    }
                }
            });

            connection.start().catch(function (err) {
                console.error(err.toString());
            });
        } catch (err) {
            console.warn("Could not start SignalR hub connection:", err);
        }
    }

    // Containers
    var loginScreen = document.getElementById("loginScreen");
    var dashboardShell = document.getElementById("dashboardShell");

    // Forms & Authentication
    var loginForm = document.getElementById("loginForm");
    var passwordInput = document.getElementById("password");
    var loginError = document.getElementById("loginError");
    var logoutButton = document.getElementById("logoutButton");

    // DOM Elements
    var announcementForm = document.getElementById("announcementForm");
    
    // Form fields
    var recipientGroup = document.getElementById("recipientGroup");
    var announcementReference = document.getElementById("announcementReference");
    var announcementTitle = document.getElementById("announcementTitle");
    var announcementEffectiveDate = document.getElementById("announcementEffectiveDate");
    var announcementLocation = document.getElementById("announcementLocation");
    var announcementPenalty = document.getElementById("announcementPenalty");
    var announcementDetails = document.getElementById("announcementDetails");
    
    var meetingTitle = document.getElementById("meetingTitle");
    var meetingDate = document.getElementById("meetingDate");
    var meetingLocation = document.getElementById("meetingLocation");
    var meetingContact = document.getElementById("meetingContact");
    
    // Set min dates to prevent selecting past dates
    var todayDate = new Date();
    var yyyy = todayDate.getFullYear();
    var mm = String(todayDate.getMonth() + 1).padStart(2, '0');
    var dd = String(todayDate.getDate()).padStart(2, '0');
    var todayStr = yyyy + '-' + mm + '-' + dd;
    
    if (announcementEffectiveDate) {
        announcementEffectiveDate.setAttribute('min', todayStr);
    }
    
    if (meetingDate) {
        var todayTime = new Date();
        todayTime.setMinutes(todayTime.getMinutes() - todayTime.getTimezoneOffset());
        meetingDate.setAttribute('min', todayTime.toISOString().slice(0, 16));
    }

    var ordinanceFields = document.getElementById("ordinanceFields");
    var meetingFields = document.getElementById("meetingFields");

    var announcementPreview = document.getElementById("announcementPreview");
    var announcementLog = document.getElementById("announcementLog");
    var announcementCount = document.getElementById("announcementCount");
    var currentDateDisplay = document.getElementById("currentDateDisplay");
    
    var tabCompose = document.getElementById("tabCompose");
    var tabHistory = document.getElementById("tabHistory");
    var historyTabCount = document.getElementById("historyTabCount");
    var composeSection = document.getElementById("composeSection");
    var historySection = document.getElementById("historySection");

    var clearFormBtn = document.getElementById("clearFormBtn");
    var logFilterTabs = document.getElementById("logFilterTabs");
    var searchInput = document.getElementById("announcementSearch");
    if (searchInput) {
        searchInput.addEventListener("input", function() {
            renderAnnouncements();
        });
    }
    // Template Messages
    var templates = {
        "ordinance": "[ORDINANCE]",
        "meeting": "[EVENT]"
    };
    var templateLabels = {
        "ordinance": "Ordinance/Resolution",
        "meeting": "Meeting/Events"
    };
    var recipientLabels = {
        "all": "All registered fisherfolk",
        "north": "Barangay Sulangan",
        "south": "Barangay Patao",
        "licensed": "Barangay Guiwanon"
    };
    // Default seed announcements
    var seedAnnouncements = [
        {
            id: "ann-001",
            template: "ordinance",
            recipientGroup: "all",
            title: "New Fishing Guidelines",
            location: "Bantayan municipal waters",
            effectiveDate: "May 4, 2026",
            penalty: "Fines & warning",
            referenceNo: "Ordinance No. 2024-07",
            details: "Observe only legal fishing methods and avoid restricted areas.",
            message: "Bantay Dagat Notice: Ordinance/Resolution - New Fishing Guidelines. Ref: Ordinance No. 2024-07. Area: Bantayan municipal waters. Effective: May 4, 2026. Penalty: Fines & warning. Details: Observe only legal fishing methods and avoid restricted areas.",
            status: "Delivered",
            createdAt: new Date(Date.now() - 24 * 3600 * 1000).toISOString(), // 1 day ago
            deliveredCount: 0,
            archived: false
        }
    ];
    // Current filter state
    var currentFilter = "all";
    // Set header date display
    function setHeaderDate() {
        var options = { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' };
        var today = new Date();
        var el = currentDateDisplay || document.getElementById("currentDateDisplay");
        if (el) {
            el.textContent = today.toLocaleDateString('en-US', options);
        }
    }
    setHeaderDate();
    // Sync with real database on load
    fetch('/api/announcementapi/history')
        .then(r => r.json())
        .then(data => {
            if (data && Array.isArray(data)) {
                // Merge real db with local state, or just replace
                localStorage.setItem(ANNOUNCEMENT_STORAGE_KEY, JSON.stringify(data));
                renderAnnouncements();
            }
        })
        .catch(err => console.error("Could not sync history", err));

    function autoArchiveAnnouncements(items) {
        var modified = false;
        var oneMonthAgo = new Date();
        oneMonthAgo.setMonth(oneMonthAgo.getMonth() - 1);

        items.forEach(function(item) {
            if (!item.archived && item.createdAt) {
                var createdDate = new Date(item.createdAt);
                if (createdDate < oneMonthAgo) {
                    item.archived = true;
                    modified = true;
                }
            }
        });

        if (modified) {
            saveAnnouncements(items);
        }
        return items;
    }

    // Read local database
    function readAnnouncements() {
        var stored = localStorage.getItem(ANNOUNCEMENT_STORAGE_KEY);
        if (!stored) {
            localStorage.setItem(ANNOUNCEMENT_STORAGE_KEY, JSON.stringify(seedAnnouncements));
            return autoArchiveAnnouncements(seedAnnouncements.slice());
        }
        try {
            var items = JSON.parse(stored) || [];
            return autoArchiveAnnouncements(items);
        } catch (error) {
            localStorage.setItem(ANNOUNCEMENT_STORAGE_KEY, JSON.stringify(seedAnnouncements));
            return autoArchiveAnnouncements(seedAnnouncements.slice());
        }
    }
    // Save to local database
    function saveAnnouncements(items) {
        localStorage.setItem(ANNOUNCEMENT_STORAGE_KEY, JSON.stringify(items));
    }
    // Escape HTML utilities
    function escapeHtml(value) {
        return String(value || "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;")
            .replace(/'/g, "&#39;");
    }
    // Calculate relative time
    function getRelativeTime(dateString) {
        var seconds = Math.max(0, Math.floor((Date.now() - new Date(dateString).getTime()) / 1000));
        if (seconds >= 86400) {
            var days = Math.floor(seconds / 86400);
            return days + (days === 1 ? " day ago" : " days ago");
        }
        if (!dateString) return "N/A";
        var date = new Date(dateString);
        var now = new Date();
        var diffInSeconds = Math.floor((now - date) / 1000);
        
        if (diffInSeconds < 60) return diffInSeconds + "s ago";
        if (diffInSeconds < 3600) return Math.floor(diffInSeconds / 60) + "m ago";
        if (diffInSeconds < 86400) return Math.floor(diffInSeconds / 3600) + "h ago";
        if (diffInSeconds < 2592000) return Math.floor(diffInSeconds / 86400) + "d ago";
        return "Just now";
    }
    // Build the dynamic preview SMS
    function getSelectedCategory() {
        var radio = document.querySelector('input[name="template"]:checked');
        return radio ? radio.value : '';
    }

    function buildMessage() {
        var category = getSelectedCategory();
        var baseTemplate = templates[category] || "";
        var finalMessage = baseTemplate;
        
        var detailsText = announcementDetails.value.trim();

        if (category === 'ordinance') {
            var title = announcementTitle.value.trim();
            var referenceNo = announcementReference.value.trim();
            var locationText = announcementLocation.value.trim();
            var effectiveDate = announcementEffectiveDate.value.trim();
            var penaltyText = announcementPenalty.value.trim();

            if (title) finalMessage += " " + title + ".";
            if (referenceNo) finalMessage += " Ref:" + referenceNo + ".";
            if (locationText) finalMessage += " Loc:" + locationText + ".";
            if (effectiveDate) finalMessage += " Date:" + effectiveDate + ".";
            if (penaltyText) finalMessage += " Pen:" + penaltyText + ".";
        } else {
            var title = meetingTitle.value.trim();
            var eventDate = meetingDate.value.trim();
            var locationText = meetingLocation.value.trim();
            var contactText = meetingContact.value.trim();

            if (title) finalMessage += " " + title + ".";
            if (eventDate) finalMessage += " Date:" + eventDate + ".";
            if (locationText) finalMessage += " Loc:" + locationText + ".";
            if (contactText) finalMessage += " Call:" + contactText + ".";
        }

        if (detailsText) {
            finalMessage += " Msg: " + detailsText;
        }
        var finalString = finalMessage.trim() || "Compose an announcement to preview the outgoing SMS.";
        return finalString;
    }

    var charCountElement = document.getElementById("charCount");
    var charCountContainer = document.getElementById("charCountContainer");

    function updatePreview() {
        if (announcementPreview) {
            var msg = buildMessage();
            announcementPreview.textContent = msg;
            
            if (msg !== "Compose an announcement to preview the outgoing SMS.") {
                // The C# backend adds "BANTAY DAGAT: " (14 chars)
                var totalLength = msg.length + 14; 
                if (charCountElement) {
                    charCountElement.textContent = totalLength;
                    if (totalLength > 160) {
                        charCountElement.style.color = "#dc2626"; // Red
                        charCountContainer.innerHTML = "<span id='charCount' style='color:#dc2626;'>" + totalLength + "</span> / 160 characters <br><small style='color:#dc2626; font-weight:normal;'>Warning: Over 160 chars will be sent as 2 SMS messages.</small>";
                    } else {
                        charCountElement.style.color = "#16a34a"; // Green
                        charCountContainer.innerHTML = "<span id='charCount' style='color:#16a34a;'>" + totalLength + "</span> / 160 characters";
                    }
                }
            } else {
                if (charCountContainer) {
                    charCountContainer.innerHTML = "<span id='charCount'>0</span> / 160 characters";
                }
            }
        }
    }
    // Reset categories inputs
    function applyTemplate() {
        var category = getSelectedCategory();
        if (category === "meeting") {
            if(ordinanceFields) ordinanceFields.style.display = "none";
            if(meetingFields) meetingFields.style.display = "grid";
        } else if (category === "ordinance") {
            if(ordinanceFields) ordinanceFields.style.display = "grid";
            if(meetingFields) meetingFields.style.display = "none";
        } else {
            if(ordinanceFields) ordinanceFields.style.display = "none";
            if(meetingFields) meetingFields.style.display = "none";
        }
        // If template changes, clear manual message or reload preview
        updatePreview();
    }
    
    var clearCategoryBtn = document.getElementById('clearCategoryBtn');
    if (clearCategoryBtn) {
        clearCategoryBtn.addEventListener('click', function() {
            var templateRadios = document.querySelectorAll('input[name="template"]');
            templateRadios.forEach(function(r) { r.checked = false; });
            applyTemplate();
        });
    }
    // Render counts for tabs
    function updateTabCounts(items) {
        var counts = {
            all: 0,
            ordinance: 0,
            meeting: 0,
            archived: 0
        };
        items.forEach(function (item) {
            if (item.archived) {
                counts.archived += 1;
            } else {
                counts.all += 1;
                if (item.template === "ordinance") counts.ordinance += 1;
                else if (item.template === "meeting") counts.meeting += 1;
            }
        });
        // Set text content for badges
        Object.keys(counts).forEach(function (key) {
            var badge = document.getElementById("count-" + key);
            if (badge) {
                badge.textContent = counts[key];
            }
        });
        
        if (historyTabCount) {
            historyTabCount.textContent = counts.all + counts.archived;
        }
    }
    // Render database log items
    function renderAnnouncements() {
        var items = readAnnouncements();
        // Sort: newest first
        items.sort(function (a, b) {
            return new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime();
        });
        updateTabCounts(items);
        var searchQuery = searchInput ? searchInput.value.toLowerCase() : "";

        // Filter list based on current selection
        var filteredItems = items.filter(function (item) {
            if (currentFilter === "archived") {
                if (item.archived !== true) return false;
            } else {
                if (item.archived === true) return false;
                if (currentFilter !== "all") {
                    if (item.template !== currentFilter) {
                        return false;
                    }
                }
            }

            if (searchQuery) {
                var rawTitle = String(item.message || item.details || templateLabels[item.template] || "Custom").toLowerCase();
                if (rawTitle.indexOf(searchQuery) === -1) return false;
            }
            return true;
        });
        // Sent Today counter
        var today = new Date();
        var sentToday = items.filter(function (item) {
            var itemDate = new Date(item.createdAt);
            return (
                !item.archived &&
                itemDate.getFullYear() === today.getFullYear() &&
                itemDate.getMonth() === today.getMonth() &&
                itemDate.getDate() === today.getDate()
            );
        }).length;
        announcementCount.textContent = sentToday + (sentToday === 1 ? " SENT TODAY" : " SENT TODAY");
        var tbody = document.getElementById('announcementTableBody');
        if (!tbody) return;

        if (filteredItems.length === 0) {
            tbody.innerHTML = '<tr><td colspan="6" style="padding: 16px; text-align: center; color: #6b7280;">No announcements found for this filter.</td></tr>';
            return;
        }

        var rowsHtml = filteredItems.map(function (item, index) {
            var templateName = templateLabels[item.template] || "Custom Announcement";
            var rawTitle = String(item.title || item.message || item.details || templateName);
            var titleText = rawTitle.trim();
            if (titleText.length > 40) titleText = titleText.slice(0, 37) + '...';
            
            var recipientText = recipientLabels[item.recipientGroup] || item.recipientGroup;
            var dateObj = new Date(item.createdAt);
            var dateSent = (dateObj.getMonth()+1) + '/' + dateObj.getDate() + '/' + dateObj.getFullYear().toString().slice(-2);
            
            var isProcessing = item.status === "Processing";
            var statusColor = isProcessing ? "#d97706" : "#059669";
            var statusBg = isProcessing ? "#fef3c7" : "#d1fae5";
            var statusText = isProcessing ? "PENDING" : "DELIVERED";

            return [
                '<tr style="border-bottom: 1px solid #e5e7eb; transition: background 0.15s ease;" onmouseover="this.style.background=\'#f9fafb\'" onmouseout="this.style.background=\'none\'" data-id="' + item.id + '">',
                '  <td style="padding: 12px 16px; font-size: 0.9rem; color: #374151;">' + dateSent + '</td>',
                '  <td style="padding: 12px 16px; font-size: 0.9rem; color: #374151;">' + escapeHtml(templateName) + '</td>',
                '  <td style="padding: 12px 16px; font-size: 0.9rem; color: #374151;">' + escapeHtml(recipientText) + '</td>',
                '  <td style="padding: 12px 16px; font-size: 0.9rem; color: #374151;">' + escapeHtml(titleText) + '</td>',
                '  <td style="padding: 12px 16px; font-size: 0.85rem; font-weight: 600;"><span style="background: ' + statusBg + '; color: ' + statusColor + '; padding: 2px 8px; border-radius: 9999px;">' + statusText + '</span></td>',
                '  <td style="padding: 12px 16px;">',
                '    <button class="btn-text-action js-view-btn" style="color: #2563eb; font-weight: 500; font-size: 0.9rem; border: none; background: none; cursor: pointer;">[View]</button>',
                '  </td>',
                '</tr>'
            ].join("");
        });
        tbody.innerHTML = rowsHtml.join("\n");

        var viewButtons = document.querySelectorAll('.js-view-btn');
        viewButtons.forEach(function (btn) {
            btn.removeEventListener('click', btn._viewHandler);
            var handler = function () {
                var row = btn.closest('tr');
                var id = row.getAttribute('data-id');
                openAnnouncementModal(id);
            };
            btn._viewHandler = handler;
            btn.addEventListener('click', handler);
        });
    }

    // Modal elements
    var modalTitle = document.getElementById('modalTitle');
    var modalCategory = document.getElementById('modalCategory');
    var modalRecipients = document.getElementById('modalRecipients');
    var modalLocation = document.getElementById('modalLocation');
    var modalEffective = document.getElementById('modalEffective');
    var modalEventDate = document.getElementById('modalEventDate');
    var modalContact = document.getElementById('modalContact');
    var modalPenalty = document.getElementById('modalPenalty');
    var modalReference = document.getElementById('modalReference');
    var modalDetails = document.getElementById('modalDetails');
    var modalAttachment = document.getElementById('modalAttachment');
    var modalProcessed = document.getElementById('modalProcessed');
    var modalResendBtn = document.getElementById('modalResendBtn');
    
    var modalTitleRow = document.getElementById('modalTitleRow');
    var modalLocationRow = document.getElementById('modalLocationRow');
    var modalEffectiveRow = document.getElementById('modalEffectiveRow');
    var modalEventDateRow = document.getElementById('modalEventDateRow');
    var modalContactRow = document.getElementById('modalContactRow');
    var modalPenaltyRow = document.getElementById('modalPenaltyRow');
    var modalReferenceRow = document.getElementById('modalReferenceRow');
    var modalAttachmentRow = document.getElementById('modalAttachmentRow');
    
    var modalStatus = document.getElementById('modalStatus');
    var modalTime = document.getElementById('modalTime');
    var modalArchiveBtn = document.getElementById('modalArchiveBtn');
    var modalDeleteBtn = document.getElementById('modalDeleteBtn');

    function openAnnouncementModal(id) {
        var items = readAnnouncements();
        var item = items.find(function (it) { return it.id === id; });
        if (!item || !annModal) return;
        
        var templateName = templateLabels[item.template] || "Custom Announcement";
        
        if (modalIdLabel) modalIdLabel.textContent = "ANNOUNCEMENT " + (id.split('-')[1] || id);
        if (modalStatus) {
            modalStatus.textContent = item.status === "Processing" ? "PENDING" : "DELIVERED";
            modalStatus.style.color = item.status === "Processing" ? "#d97706" : "#059669";
        }
        if (modalTime) modalTime.textContent = getRelativeTime(item.createdAt);
        
        if (modalCategory) modalCategory.textContent = templateName;
        if (modalTitle) modalTitle.textContent = item.title || "N/A";
        if (modalRecipients) modalRecipients.textContent = recipientLabels[item.recipientGroup] || item.recipientGroup;
        if (modalLocation) modalLocation.textContent = item.location || "N/A";
        if (modalEffective) modalEffective.textContent = item.effectiveDate || "N/A";
        if (modalEventDate) modalEventDate.textContent = item.eventDate || "N/A";
        if (modalContact) modalContact.textContent = item.contactPerson || "N/A";
        if (modalPenalty) modalPenalty.textContent = item.penalty || "N/A";
        if (modalReference) modalReference.textContent = item.referenceNo || "N/A";
        if (modalDetails) modalDetails.textContent = item.message || "N/A";
        if (modalAttachment) {
            if (item.attachmentPath) {
                modalAttachment.innerHTML = '<a href="' + item.attachmentPath + '" target="_blank" style="color: #2563eb; text-decoration: underline;">View Attachment</a>';
            } else {
                modalAttachment.textContent = "No attachment";
            }
        }
        if (modalProcessed) modalProcessed.textContent = (item.deliveredCount || 0).toLocaleString();

        if (item.template === 'meeting') {
            if (modalEffectiveRow) modalEffectiveRow.style.display = 'none';
            if (modalPenaltyRow) modalPenaltyRow.style.display = 'none';
            if (modalReferenceRow) modalReferenceRow.style.display = 'none';
            if (modalEventDateRow) modalEventDateRow.style.display = 'flex';
            if (modalContactRow) modalContactRow.style.display = 'flex';
        } else {
            if (modalEffectiveRow) modalEffectiveRow.style.display = 'flex';
            if (modalPenaltyRow) modalPenaltyRow.style.display = 'flex';
            if (modalReferenceRow) modalReferenceRow.style.display = 'flex';
            if (modalEventDateRow) modalEventDateRow.style.display = 'none';
            if (modalContactRow) modalContactRow.style.display = 'none';
        }

        if (modalArchiveBtn) {
            modalArchiveBtn.textContent = item.archived ? 'Restore' : 'Archive';
            modalArchiveBtn.onclick = function () {
                var dbId = id.replace('ann-', '');
                fetch('/api/announcementapi/archive/' + dbId, { method: 'POST' })
                    .then(r => r.json())
                    .then(data => {
                        var all = readAnnouncements().map(function (itm) { if (itm.id === id) itm.archived = data.isArchived; return itm; });
                        saveAnnouncements(all);
                        closeModal();
                        renderAnnouncements();
                    })
                    .catch(e => console.error(e));
            };
        }
        
        if (modalDeleteBtn) {
            modalDeleteBtn.style.display = 'none'; // Permanently hide the delete button
            modalDeleteBtn.onclick = function () {
                if (!confirm('Permanently delete this announcement?')) return;
                var dbId = id.replace('ann-', '');
                fetch('/api/announcementapi/' + dbId, { method: 'DELETE' })
                    .then(r => {
                        var remaining = readAnnouncements().filter(function (itm) { return itm.id !== id; });
                        saveAnnouncements(remaining);
                        closeModal();
                        renderAnnouncements();
                    })
                    .catch(e => console.error(e));
            };
        }

        if (modalResendBtn) {
            modalResendBtn.onclick = function () {
                closeModal();
                // Switch to compose tab
                if (tabCompose) tabCompose.click();
                
                // Populate fields
                var radio = document.querySelector('input[name="template"][value="' + item.template + '"]');
                if(radio) radio.checked = true;
                if (recipientGroup) recipientGroup.value = item.recipientGroup;
                
                if (item.template === 'ordinance') {
                    if (announcementTitle) announcementTitle.value = item.title || "";
                    if (announcementLocation) announcementLocation.value = item.location || "";
                    if (announcementEffectiveDate) announcementEffectiveDate.value = item.effectiveDate || "";
                    if (announcementPenalty) announcementPenalty.value = item.penalty || "";
                    if (announcementReference) announcementReference.value = item.referenceNo || "";
                } else {
                    if (meetingTitle) meetingTitle.value = item.title || "";
                    if (meetingLocation) meetingLocation.value = item.location || "";
                    if (meetingDate) meetingDate.value = item.eventDate || "";
                    if (meetingContact) meetingContact.value = item.contactPerson || "";
                }
                if (announcementDetails) announcementDetails.value = item.details || "";
                
                applyTemplate();
            };
        }

        annModal.style.display = 'flex';
    }

    function closeModal() {
        if (annModal) annModal.style.display = 'none';
    }

    if (annModalClose) {
        annModalClose.addEventListener('click', closeModal);
    }
    if (annModal) {
        annModal.addEventListener('click', function (e) {
            if (e.target === annModal) closeModal();
        });
    }
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape' && annModal && annModal.style.display === 'flex') closeModal();
    });
    // Reset compose inputs
    clearFormBtn.addEventListener("click", function () {
        announcementForm.reset();
        updatePreview();
    });

    // Tab switching logic
    if (tabCompose && tabHistory && composeSection && historySection) {
        tabCompose.addEventListener("click", function () {
            tabCompose.classList.add("active");
            tabHistory.classList.remove("active");
            
            tabCompose.style.color = "#1d4ed8";
            tabCompose.style.borderBottomColor = "#3b82f6";
            tabHistory.style.color = "#6b7280";
            tabHistory.style.borderBottomColor = "transparent";
            
            composeSection.style.display = "block";
            historySection.style.display = "none";
        });
        
        tabHistory.addEventListener("click", function () {
            tabHistory.classList.add("active");
            tabCompose.classList.remove("active");
            
            tabHistory.style.color = "#1d4ed8";
            tabHistory.style.borderBottomColor = "#3b82f6";
            tabCompose.style.color = "#6b7280";
            tabCompose.style.borderBottomColor = "transparent";
            
            historySection.style.display = "block";
            composeSection.style.display = "none";
        });
    }

    // Filter logs tabs trigger
    logFilterTabs.addEventListener("click", function (event) {
        var btn = event.target.closest("button");
        if (!btn) return;
        logFilterTabs.querySelectorAll("button").forEach(function (el) {
            el.classList.remove("active");
        });
        btn.classList.add("active");
        currentFilter = btn.getAttribute("data-filter");
        renderAnnouncements();
    });
    // Form inputs triggers
    var templateRadios = document.querySelectorAll('input[name="template"]');
    templateRadios.forEach(r => r.addEventListener("change", applyTemplate));
    
    [announcementLocation, announcementEffectiveDate, announcementPenalty, announcementReference, announcementTitle, meetingTitle, meetingDate, meetingLocation, meetingContact, announcementDetails].forEach(function(el) {
        if(el) el.addEventListener("input", updatePreview);
    });
    
    // Form submit
    announcementForm.addEventListener("submit", function (event) {
        event.preventDefault();
        
        var category = getSelectedCategory();
        if (!category) {
            alert("Please select a Category (Ordinance/Resolution or Meeting/Events).");
            return;
        }

        var title = category === 'ordinance' ? announcementTitle.value.trim() : meetingTitle.value.trim();
        var locationText = category === 'ordinance' ? announcementLocation.value.trim() : meetingLocation.value.trim();
        var detailsText = announcementDetails.value.trim();

        if (!title || !locationText || !detailsText) {
            alert("Please fill in the Title, Location, and Additional Details before sending.");
            return;
        }

        if (!confirm("Are you sure you want to send this announcement? This action cannot be undone and will send SMS messages to the selected fisherfolk.")) {
            return;
        }

        var finalMessage = buildMessage();
        var items = readAnnouncements();
        var selectedGroup = recipientGroup.value;

        // We will get the real count from the API response
        var recipientCount = 0;
        var newItem = {
            id: "ann-" + Date.now(),
            template: category,
            recipientGroup: selectedGroup,
            title: title,
            location: locationText,
            effectiveDate: category === 'ordinance' ? announcementEffectiveDate.value.trim() : "",
            penalty: category === 'ordinance' ? announcementPenalty.value.trim() : "",
            referenceNo: category === 'ordinance' ? announcementReference.value.trim() : "",
            eventDate: category === 'meeting' ? meetingDate.value.trim() : "",
            contactPerson: category === 'meeting' ? meetingContact.value.trim() : "",
            details: announcementDetails.value.trim(),
            message: finalMessage,
            status: "Processing",
            createdAt: new Date().toISOString(),
            deliveredCount: recipientCount,
            archived: false
        };

        // Create FormData to send inputs
        var formData = new FormData();
        formData.append("Category", newItem.template);
        formData.append("Message", newItem.message);
        formData.append("Details", newItem.details);
        formData.append("Title", newItem.title);
        formData.append("RecipientGroup", newItem.recipientGroup);
        formData.append("Location", newItem.location);
        formData.append("EffectiveDate", newItem.effectiveDate);
        formData.append("Penalty", newItem.penalty);
        formData.append("ReferenceNo", newItem.referenceNo);
        if (newItem.eventDate) {
            formData.append("EventDate", newItem.eventDate);
        }
        formData.append("ContactPerson", newItem.contactPerson);

        items.push(newItem);
        saveAnnouncements(items);
        renderAnnouncements();

        // Clear input form fields
        announcementForm.reset();
        applyTemplate();
        updatePreview();
        
        // Call the real API
        fetch('/api/announcementapi/send', {
            method: 'POST',
            body: formData
        })
        .then(response => response.json())
        .then(data => {
            if (data.queueId) {
                // Update the local placeholder with real ID and count
                var currentItems = readAnnouncements();
                var index = currentItems.findIndex(i => i.id === newItem.id);
                if (index !== -1) {
                    currentItems[index].id = "ann-" + data.queueId;
                    currentItems[index].deliveredCount = data.recipients;
                    saveAnnouncements(currentItems);
                    renderAnnouncements();
                }

                // Listen to SignalR updates
                connection.invoke("JoinAnnouncementGroup", data.queueId.toString()).catch(function (err) {
                    console.error(err.toString());
                });

                // Insert a progress UI into the form area
                var existingProgress = document.getElementById("liveProgress-" + data.queueId);
                if (!existingProgress) {
                    var progressContainer = document.createElement("div");
                    progressContainer.id = "liveProgress-" + data.queueId;
                    progressContainer.innerHTML = `
                        <div style="background:#eff6ff; border:1px solid #bfdbfe; padding:16px; border-radius:8px; margin-top:20px;">
                            <h4 style="margin:0 0 8px 0; color:#1e40af;">Live Send Progress</h4>
                            <p style="margin:0 0 4px 0; font-weight:bold;">Initializing Queue...</p>
                        </div>
                    `;
                    announcementForm.appendChild(progressContainer);
                }
            } else {
                throw new Error(data.title || "Server rejected the request.");
            }
        })
        .catch(err => {
            console.error("Error sending announcement:", err);
            
            // REMOVE the fake item from local storage since the server rejected it!
            var currentItems = readAnnouncements();
            currentItems = currentItems.filter(i => i.id !== newItem.id);
            saveAnnouncements(currentItems);
            renderAnnouncements();
            
            alert("Error sending announcement. The server rejected the request. Please make sure you are not missing any fields.");
        });
    });
    // Print functionality
    document.getElementById("printLogBtn").addEventListener("click", function () {
        window.print();
    });
    // Export CSV functionality
    document.getElementById("exportLogBtn").addEventListener("click", function () {
        var items = readAnnouncements();
        if (items.length === 0) {
            alert("No records to export.");
            return;
        }
        var csvRows = [];
        csvRows.push("ID,Template,RecipientGroup,Location,EffectiveDate,Officer,Penalty,ReferenceNo,Message,Status,DeliveredCount,CreatedAt,Archived");
        items.forEach(function (itm) {
            var row = [
                itm.id,
                itm.template,
                itm.recipientGroup,
                '"' + String(itm.location || "").replace(/"/g, '""') + '"',
                '"' + String(itm.effectiveDate || "").replace(/"/g, '""') + '"',
                '"' + String(itm.officer || "").replace(/"/g, '""') + '"',
                '"' + String(itm.penalty || "").replace(/"/g, '""') + '"',
                '"' + String(itm.referenceNo || "").replace(/"/g, '""') + '"',
                '"' + String(itm.message || "").replace(/"/g, '""') + '"',
                itm.status,
                itm.deliveredCount,
                itm.createdAt,
                itm.archived
            ];
            csvRows.push(row.join(","));
        });
        var csvContent = "data:text/csv;charset=utf-8," + csvRows.join("\n");
        var encodedUri = encodeURI(csvContent);
        var link = document.createElement("a");
        link.setAttribute("href", encodedUri);
        link.setAttribute("download", "bantay_dagat_announcements_export.csv");
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
    });
    // Authentication View routing (defensive)
    function showDashboard() {
        if (loginScreen) loginScreen.classList.add("hidden");
        if (dashboardShell) dashboardShell.classList.remove("hidden");
        if (loginError) loginError.textContent = "";
        setHeaderDate();
        renderAnnouncements();
        updatePreview();
    }
    function showLogin() {
        if (dashboardShell) dashboardShell.classList.add("hidden");
        if (loginScreen) loginScreen.classList.remove("hidden");
        if (passwordInput) passwordInput.value = "";
        if (loginError) loginError.textContent = "";
        if (passwordInput) passwordInput.focus();
    }

    var authEnabled = true;
    if (!loginForm || !loginScreen || !passwordInput || !loginError) {
        authEnabled = false;
        if (dashboardShell) dashboardShell.classList.remove("hidden");
        setHeaderDate();
        renderAnnouncements();
        updatePreview();
    }

    if (authEnabled) {
        // Event Listeners setup
        if (localStorage.getItem(STORAGE_KEY) === "true") {
            showDashboard();
        } else {
            showLogin();
        }

        if (loginForm) {
            loginForm.addEventListener("submit", function (event) {
                event.preventDefault();
                if (passwordInput.value === PASSWORD) {
                    localStorage.setItem(STORAGE_KEY, "true");
                    showDashboard();
                    return;
                }
                loginError.textContent = "Incorrect password. Please try again.";
                passwordInput.select();
            });
        }

        if (logoutButton) {
            logoutButton.addEventListener("click", function () {
                localStorage.removeItem(STORAGE_KEY);
                showLogin();
            });
        }
    }
    // Auto-update relative timestamps every 30 seconds
    setInterval(function () {
        if (localStorage.getItem(STORAGE_KEY) === "true") {
            renderAnnouncements();
        }
    }, 30000);

    // Check for view_id in URL to automatically open modal
    var urlParams = new URLSearchParams(window.location.search);
    var viewId = urlParams.get('view_id');
    if (viewId && localStorage.getItem(STORAGE_KEY) === "true") {
        setTimeout(function() {
            var fullId = viewId;
            if (!fullId.startsWith("ann-")) {
                fullId = "ann-" + viewId;
            }
            openAnnouncementModal(fullId);
        }, 500);
    }
})();
```

### wwwroot/js/blotter-print.js (85 lines)

```javascript
(function(){
  // Global printable blotter generator. Reads values from detail view DOM so it works even if page scripts are local.
  window.generateBlotter = function(){
    var get = id => (document.getElementById(id) && document.getElementById(id).textContent.trim()) || '';
    var reportId = get('detailId');
    var date = get('detailDate');
    var category = get('detailStatusPill');
    var type = get('detailBannerType');
    var reporter = get('detailSender');
    var phone = get('detailPhone');
    var boat = get('detailBoat');
    var location = get('detailLocation');
    var message = get('detailMessage');

    var safe = function(s){ return String(s||'').replace(/</g,'&lt;').replace(/>/g,'&gt;'); };

    var html = '';
    html += '<!doctype html>';
    html += '<html>';
    html += '<head>';
    html += '<meta charset="utf-8">';
    html += '<meta name="viewport" content="width=device-width,initial-scale=1">';
    html += '<title>Blotter - ' + safe(reportId) + '</title>';
    html += '<style>';
    html += 'html,body{height:100%;margin:0;padding:0;background:#fff;color:#000;font-family:Arial, Helvetica, sans-serif}';
    html += '.page{width:820px;max-width:100%;margin:12px auto;padding:18px;box-sizing:border-box}';
    html += '.header{text-align:center;margin-bottom:14px}';
    html += '.title{font-size:22px;font-weight:700}';
    html += '.subtitle{font-size:14px;margin-top:6px}';
    html += '.grid{display:flex;gap:12px;margin-top:10px;flex-wrap:wrap}';
    html += '.col{flex:1;min-width:200px}';
    html += '.field{margin-bottom:8px}';
    html += '.label{font-weight:700;font-size:15px}';
    html += '.value{font-size:16px}';
    html += '.narrative{margin-top:12px;border:1px solid #111;padding:12px;min-height:140px;font-size:17px;line-height:1.5;background:#fff}';
    html += '.signature{display:flex;justify-content:space-between;margin-top:26px;gap:10px}';
    html += '.sig-line{flex:1;text-align:center;border-top:1px solid #000;padding-top:8px;font-size:16px}';
    html += '@media print{body{color-adjust:exact}.page{margin:0;padding:0.6in 0.65in;width:auto}.narrative{min-height:120px}@page{size:letter portrait;margin:0}}';
    html += '</style>';
    html += '</head>';
    html += '<body>';
    html += '<div class="page">';
    html += '<div class="header">';
    html += '<div class="title">BANTAY DAGAT — BLOTTER FORM</div>';
    html += '<div class="subtitle">Official Incident / Rescue Report</div>';
    html += '</div>';
    html += '<div class="grid">';
    html += '<div class="col">';
    html += '<div class="field"><div class="label">Report ID</div><div class="value">' + safe(reportId) + '</div></div>';
    html += '<div class="field"><div class="label">Date &amp; Time</div><div class="value">' + safe(date) + '</div></div>';
    html += '<div class="field"><div class="label">Category</div><div class="value">' + safe(category) + '</div></div>';
    html += '<div class="field"><div class="label">Type</div><div class="value">' + safe(type) + '</div></div>';
    html += '</div>';
    html += '<div class="col">';
    html += '<div class="field"><div class="label">Reporter Name</div><div class="value">' + safe(reporter || 'N/A') + '</div></div>';
    html += '<div class="field"><div class="label">Contact</div><div class="value">' + safe(phone || 'N/A') + '</div></div>';
    html += '<div class="field"><div class="label">Boat</div><div class="value">' + safe(boat || 'N/A') + '</div></div>';
    html += '<div class="field"><div class="label">Location</div><div class="value">' + safe(location || 'N/A') + '</div></div>';
    html += '</div>';
    html += '</div>';
    html += '<div class="field" style="margin-top:12px"><div class="label">Message / Narrative</div></div>';
    html += '<div class="narrative">' + safe(message) + '</div>';
    html += '<div class="signature">';
    html += '<div class="sig-line">Signature of Reporter</div>';
    html += '<div class="sig-line">Authorized Officer</div>';
    html += '</div>';
    html += '</div>';
    html += '<script>window.onload=function(){setTimeout(function(){window.print();},300);};</script>';
    html += '</body></html>';

    printWindow.document.open();
    printWindow.document.write(html);
    printWindow.document.close();
    return true;
  };
  // Also wire any existing Generate Blotter buttons to this function when DOM is ready.
  document.addEventListener('DOMContentLoaded', function(){
    document.querySelectorAll('.btn-blotter').forEach(function(btn){
      // remove inline onclick to avoid duplicate behavior
      try{ btn.onclick = null; }catch(e){}
      btn.addEventListener('click', function(e){ e.preventDefault(); window.generateBlotter(); });
    });
  });
})();
```

### wwwroot/js/Feedback.js (1578 lines)

```javascript
// â•â•â•â• DATA â•â•â•â•
let DATA = [
  {
    id: 1,
    cat: "sos",
    contact: "+63 912 345 6789",
    priority: "Critical",
    flaggedPlace: "Patao",
    time: "2026-05-25 06:14",
    status: "new",
    subject: "Kalit nga pagka-dehado sa makina - Mayday",
    msg: "Mayday! Nabuslot ang makina. Duol mi mga 3 nautical miles sa amihan-sidlakan sa Patao. 4 ka crew, walay kadaut. Palihug padala dayon og tabang. Ang barko naglutaw paingon sa amihanan-kasadpan.",
  },
  {
    id: 2,
    cat: "sos",
    contact: "+63 918 876 5432",
    priority: "Critical",
    flaggedPlace: "Guiwanon",
    time: "2026-05-24 21:45",
    status: "review",
    subject: "Hangyo og Reskyu - Nag-umol ang Bangka",
    msg: "Natumba ang among bangka duol sa baybayon sa Guiwanon. 2 ka mangingisda nagkapilit sa hull. Kinahanglan og dali nga reskyu. Duol sa pulang buoy ang lokasyon.",
  },
  {
    id: 3,
    cat: "incident",
    contact: "+63 917 111 2222",
    priority: "High",
    flaggedPlace: "Sulangan",
    time: "2026-05-25 08:30",
    status: "new",
    subject: "Iligal nga pagpangisda - Paggamit sa dinamita",
    msg: "Nakit-an namo ang usa ka dako nga motorized banca nga naggamit og dinamita sa daplin sa coral reef duol sa Sulangan sa alas 8:00 sa buntag. Wala kiniy marka ug nidagan paingon sa kasadpan.",
  },
  {
    id: 4,
    cat: "incident",
    contact: "+63 923 444 5555",
    priority: "High",
    flaggedPlace: "Patao",
    time: "2026-05-24 14:10",
    status: "resolved",
    subject: "Paglapas sa Protektadong Marine Area",
    msg: "Nakita ang usa ka speedboat nga walay permiso misulod sa marine sanctuary duol sa Patao. Wala makita ang plaka.",
  },
  {
    id: 5,
    cat: "complaint",
    contact: "+63 935 777 8888",
    priority: "Low",
    flaggedPlace: "Guiwanon",
    time: "2026-05-23 16:00",
    status: "review",
    subject: "Walay Bantay Dagat sa among Barangay",
    msg: "Wala mi makakita og Bantay Dagat patrol sa among lugar sulod sa duha ka semana. Daghang iligal nga pagpangisda duol sa Guiwanon. Nangayo og prayoridad alang sa regular patrol.",
  },
  {
    id: 6,
    cat: "complaint",
    contact: "+63 906 321 6547",
    priority: "Low",
    flaggedPlace: "Sulangan",
    time: "2026-05-22 09:15",
    status: "resolved",
    subject: "Panaglalis sa Komersyal nga mga Sakayan",
    msg: "Nag-operate ang dagkong komersyal nga sakayan hapit sa among municipal fishing ground sa Sulangan, nagbalhin sa gamay nga mangingisda. Nangayo kami og dokumentasyon.",
  },
  {
    id: 7,
    cat: "info",
    contact: "+63 945 654 3210",
    priority: "Low",
    flaggedPlace: "Unknown",
    time: "2026-05-21 11:00",
    status: "resolved",
    subject: "Follow-up sa Rehistro sa Bangka BD-0077",
    msg: "Gusto nako mag-follow up sa status sa akong rehistro sa bangka BD-0077. Gisumite nako ang mga requirements sauna nga semana ug wala pa ko madawat nga kumpirmasyon.",
  },
  {
    id: 8,
    cat: "info",
    contact: "+63 956 888 9999",
    priority: "Low",
    flaggedPlace: "Unknown",
    time: "2026-05-20 13:30",
    status: "review",
    subject: "Hangyo sa Patrol Schedule sa Hunyo 2026",
    msg: "Maayong adlaw. Nangayo kami sa schedule sa Bantay Dagat patrol para sa Hunyo 2026 alang sa records sa barangay council. Gusto usab namo magkokoordinar para sa coastal clean-up.",
  },
];

// â•â•â•â• SELECTORS â•â•â•â•
const dashboardShell = document.getElementById("dashboardShell");

// â•â•â•â• METADATA â•â•â•â•
const CAT = {
  sos: {
    label: "SOS / Rescue",
    cls: "cat-sos",
    rowCls: "row-sos",
    bannerCls: "sos",
    icon: '<svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/></svg>',
  },
  incident: {
    label: "Incident Report",
    cls: "cat-inc",
    rowCls: "row-inc",
    bannerCls: "inc",
    icon: '<svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/></svg>',
  },
  complaint: {
    label: "Complaint",
    cls: "cat-cmp",
    rowCls: "row-cmp",
    bannerCls: "cmp",
    icon: '<svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>',
  },
  info: {
    label: "Information",
    cls: "cat-inf",
    rowCls: "row-inf",
    bannerCls: "inf",
    icon: '<svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="12" y1="16" x2="12" y2="12"/><line x1="12" y1="8" x2="12.01" y2="8"/></svg>',
  },
};
const STAT = {
  new: { cls: "dot-new", label: "New" },
  review: { cls: "dot-review", label: "Review" },
  resolved: { cls: "dot-resolved", label: "Resolved" },
  archived: { cls: "dot-archived", label: "Archived" },
};

// â•â•â•â• STATE â•â•â•â•
let activeFilter = "all";
let activePriorityFilter = "all";
let activeStatusFilter = "all";
let page = 1;
const PER = 6;
let activeMsg = null;

// â•â•â•â• UTILITIES â•â•â•â•
function getPriorityClass(prio) {
  const p = (prio || "").toLowerCase().trim();
  if (p === "critical") return "prio-critical";
  if (p === "high") return "prio-high";
  if (p === "medium") return "prio-medium";
  if (p === "low") return "prio-low";
  return "prio-default";
}

function showToast(message) {
  let toast = document.getElementById("feedbackToast");
  if (!toast) {
    toast = document.createElement("div");
    toast.id = "feedbackToast";
    toast.style.cssText = `
      position: fixed;
      top: 24px;
      left: 50%;
      transform: translateX(-50%) translateY(-20px);
      background: #10b981;
      color: white;
      padding: 12px 24px;
      border-radius: 12px;
      font-weight: 600;
      box-shadow: 0 10px 15px -3px rgba(0, 0, 0, 0.1), 0 4px 6px -4px rgba(0, 0, 0, 0.1);
      z-index: 9999;
      opacity: 0;
      transition: opacity 0.3s, transform 0.3s;
      pointer-events: none;
      font-family: 'Inter', sans-serif;
    `;
    document.body.appendChild(toast);
  }
  toast.textContent = message;
  toast.offsetHeight; // trigger reflow
  toast.style.opacity = "1";
  toast.style.transform = "translateX(-50%) translateY(0)";
  setTimeout(() => {
    toast.style.opacity = "0";
    toast.style.transform = "translateX(-50%) translateY(-20px)";
  }, 2000);
}

function fmtDate(s, short) {
  const d = new Date(s);
  return short
    ? d.toLocaleDateString("en-PH", { month: "short", day: "numeric" }) +
        " " +
        d.toLocaleTimeString("en-PH", { hour: "2-digit", minute: "2-digit" })
    : d.toLocaleDateString("en-PH", {
        year: "numeric",
        month: "long",
        day: "numeric",
      }) +
        " at " +
        d.toLocaleTimeString("en-PH", { hour: "2-digit", minute: "2-digit" });
}

function filtered() {
  const q = document.getElementById("searchInput").value.toLowerCase();
  const res = DATA.filter((m) => {
    const mc = activeFilter === "all" || m.cat === activeFilter;
    const ms =
      activeStatusFilter === "all"
        ? m.status !== "archived"
        : m.status === activeStatusFilter;
    const mp =
      activePriorityFilter === "all" || m.priority === activePriorityFilter;
    const mq =
      !q ||
      (m.subject && m.subject.toLowerCase().includes(q)) ||
      (m.flaggedPlace && m.flaggedPlace.toLowerCase().includes(q)) ||
      (m.msg && m.msg.toLowerCase().includes(q)) ||
      (m.contact && m.contact.toLowerCase().includes(q));
    return mc && ms && mp && mq;
  });
  // Sort chronologically (newest first)
  res.sort((a, b) => new Date(b.time) - new Date(a.time));
  return res;
}

// â•â•â•â• RENDER FUNCTIONS â•â•â•â•
function renderCounts() {
  document.getElementById("s-total").textContent = DATA.length;
  const nw = DATA.filter((m) => m.status === "new").length;
  const rev = DATA.filter((m) => m.status === "review").length;
  const res = DATA.filter(
    (m) => m.status === "resolved" || m.status === "archived",
  ).length;

  document.getElementById("s-new").textContent = nw;
  document.getElementById("s-review").textContent = rev;
  document.getElementById("s-resolved").textContent = res;
  document.getElementById("newBadge").textContent = nw + " New";

  ["all", "sos", "incident", "complaint", "info"].forEach((f) => {
    const el = document.getElementById("cc-" + f);
    if (el)
      el.textContent =
        f === "all" ? DATA.length : DATA.filter((m) => m.cat === f).length;
  });

  // Render status counts contextually based on selected Category filter
  ["all", "new", "review", "resolved", "archived"].forEach((sf) => {
    const el = document.getElementById("sc-" + sf);
    if (el) {
      const matchingCat = DATA.filter(
        (m) => activeFilter === "all" || m.cat === activeFilter,
      );
      el.textContent =
        sf === "all"
          ? matchingCat.length
          : matchingCat.filter((m) => m.status === sf).length;
    }
  });
}

function renderTable() {
  const rows = filtered();
  const total = rows.length;
  const start = (page - 1) * PER;
  const slice = rows.slice(start, start + PER);
  const tbody = document.getElementById("tbody");
  const empty = document.getElementById("emptyState");
  const totalPages = Math.ceil(total / PER) || 1;

  document.getElementById("recCount").textContent = total + " records";
  document.getElementById("pgInfo").textContent = total
    ? `Showing ${start + 1}\u2013${Math.min(start + PER, total)} of ${total}`
    : "0 records";
  document.getElementById("pgNum").textContent = `Page ${page} / ${totalPages}`;
  document.getElementById("btnPrev").disabled = page === 1;
  document.getElementById("btnNext").disabled = page >= totalPages;
  document.getElementById("btnClear").style.display =
    activeFilter !== "all" ||
    activePriorityFilter !== "all" ||
    activeStatusFilter !== "all" ||
    document.getElementById("searchInput").value
      ? ""
      : "none";

  if (!slice.length) {
    tbody.innerHTML = "";
    empty.style.display = "block";
    return;
  }
  empty.style.display = "none";

  tbody.innerHTML = slice
    .map((m, i) => {
      const c = CAT[m.cat],
        s = STAT[m.status];
      const regTag = m.isRegistered
        ? `<span style="display: inline-flex; align-items: center; gap: 4px; padding: 3px 8px; background: #fff; color: #000; border: 1px solid #000; border-radius: 12px; font-size: 11px; font-weight: 600; margin-top: 4px; white-space: nowrap;">
           <svg width="12" height="12" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" d="M5 13l4 4L19 7"/></svg> Registered
         </span>`
        : `<span style="display: inline-flex; align-items: center; gap: 4px; padding: 3px 8px; background: #fff; color: #000; border: 1px solid #000; border-radius: 12px; font-size: 11px; font-weight: 600; margin-top: 4px; white-space: nowrap;">
           <svg width="12" height="12" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/></svg> Unregistered
         </span>`;

      const viewedSet = new Set(JSON.parse(localStorage.getItem('viewedMsgIds') || '[]'));
      const isActuallyNew = m.status === 'new' && !viewedSet.has(m.id);
      
      const fw = isActuallyNew ? 'font-weight: 800; color: #000000;' : 'font-weight: 500; color: #64748b;';
      const rowStyle = isActuallyNew ? 'background: #f8fafc;' : 'background: #ffffff;';

      return `<tr class="${c.rowCls}" style="animation-delay:${i * 40}ms; ${rowStyle}" onclick="openDetail(${m.id})">
      <td><span class="prio-badge ${getPriorityClass(m.priority)}">${m.priority}</span></td>
      <td><span class="cat-badge">${c.icon}&nbsp;${c.label}</span></td>
      <td><div class="sender-name" style="${fw}">${m.contact}<br>${regTag}</div><div class="sender-sub" style="margin-top: 6px; ${fw}">${m.flaggedPlace}</div></td>
      <td><div style="${fw} font-size: 15px;">${m.subject}</div><div class="msg-preview" style="${fw}">${m.msg}</div></td>
      <td><span class="status-dot" style="${fw}"><span class="dot ${s.cls}"></span>${s.label}</span></td>
      <td class="time-cell" style="${fw}">${fmtDate(m.time, true)}</td>
      <td style="text-align: right; padding-right: 20px; white-space: nowrap;">
        <button class="btn-view" onclick="event.stopPropagation();openDetail(${m.id})">View <svg width="11" height="11" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="9 18 15 12 9 6"/></svg></button>
      </td>
    </tr>`;
    })
    .join("");
}

// ðŸ”„ Auto-Refresh every 5 seconds
setInterval(loadFeedbackFromDb, 5000);

// â•â•â•â• PAGINATION â•â•â•â•
function goPage(d) {
  const t = Math.ceil(filtered().length / PER) || 1;
  page = Math.max(1, Math.min(page + d, t));
  renderTable();
}

// â•â•â•â• FILTER & SEARCH â•â•â•â•
function clearFilters() {
  activeFilter = "all";
  activePriorityFilter = "all";
  activeStatusFilter = "all";
  document.getElementById("searchInput").value = "";
  const typeDrop = document.getElementById("typeFilter");
  const prioDrop = document.getElementById("priorityFilter");
  const statusDrop = document.getElementById("statusFilter");
  if (typeDrop) typeDrop.value = "all";
  if (prioDrop) prioDrop.value = "all";
  if (statusDrop) statusDrop.value = "all";
  page = 1;
  renderTable();
  renderCounts();
}

function setupFilterHandlers() {
  // Type of Incident dropdown
  const typeDrop = document.getElementById("typeFilter");
  if (typeDrop) {
    typeDrop.addEventListener("change", function () {
      activeFilter = this.value;
      page = 1;
      renderTable();
      renderCounts();
    });
  }

  // Priority dropdown
  const prioDrop = document.getElementById("priorityFilter");
  if (prioDrop) {
    prioDrop.addEventListener("change", function () {
      activePriorityFilter = this.value;
      page = 1;
      renderTable();
    });
  }

  // Status dropdown
  const statusDrop = document.getElementById("statusFilter");
  if (statusDrop) {
    statusDrop.addEventListener("change", function () {
      activeStatusFilter = this.value;
      page = 1;
      renderTable();
      renderCounts();
    });
  }

  document.getElementById("searchInput").addEventListener("input", () => {
    page = 1;
    renderTable();
  });
}

window.filterByCard = function (statusVal) {
  activeStatusFilter = statusVal;
  const statusDrop = document.getElementById("statusFilter");
  if (statusDrop) statusDrop.value = statusVal;
  page = 1;
  renderTable();
  renderCounts();
};

// â•â•â•â• EXPORT CSV â•â•â•â•
function csvCell(val) {
  return '"' + String(val == null ? "" : val).replace(/"/g, '""') + '"';
}
function exportFeedbackCSV() {
  const rows = filtered();
  if (rows.length === 0) {
    alert("No records to export.");
    return;
  }

  const headers = [
    "Report #",
    "Category / Type of Incident",
    "Status",
    "Date & Time Sent",
    "Contact Number",
    "Barangay",
    "Vessel / Boat",
    "Subject",
    "Full Message / Narrative",
  ];

  const csvRows = [headers.map((h) => csvCell(h)).join(",")];

  rows.forEach((m) => {
    const cat = CAT[m.cat] ? CAT[m.cat].label : m.cat;
    const stat = STAT[m.status] ? STAT[m.status].label : m.status;
    let dateStr = m.time || "";
    try {
      dateStr = new Date(m.time).toLocaleString("en-PH", {
        year: "numeric",
        month: "long",
        day: "numeric",
        hour: "2-digit",
        minute: "2-digit",
      });
    } catch (e) {}
    const row = [
      m.id,
      csvCell(cat),
      csvCell(stat),
      csvCell(dateStr),
      csvCell(m.contact),
      csvCell(m.priority),
      csvCell(m.flaggedPlace),
      csvCell(m.subject),
      csvCell(m.msg),
    ];
    csvRows.push(row.join(","));
  });

  const now = new Date();
  const csvContent = "data:text/csv;charset=utf-8,\uFEFF" + csvRows.join("\n");
  const link = document.createElement("a");
  link.setAttribute("href", encodeURI(csvContent));
  link.setAttribute(
    "download",
    "BantayDagat_Feedback_" + now.toISOString().slice(0, 10) + ".csv",
  );
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
}

// â•â•â•â• DETAIL VIEW â•â•â•â•
function openDetail(id) {
  activeMsg = DATA.find((m) => m.id === id);
  if (!activeMsg) return;

  // Save to localStorage so we remember they looked at it, and re-render to fade the row!
  if (activeMsg.status === 'new') {
    let viewed = JSON.parse(localStorage.getItem('viewedMsgIds') || '[]');
    if (!viewed.includes(id)) {
      viewed.push(id);
      localStorage.setItem('viewedMsgIds', JSON.stringify(viewed));
      renderTable(); // Instantly turns it grey without changing db status
    }
  }

  const c = CAT[activeMsg.cat],
    s = STAT[activeMsg.status];

  document.getElementById("detailModal").classList.remove("hidden");

  let leftActions = "";
  let rightActions = "";

  // Official Blotter Form button is the hero action on the left
  leftActions += `
    <button onclick="closeDetail();openBlotter(${activeMsg.id})" class="btn-tb-primary" style="padding: 7px 14px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #2563eb; border: 1px solid #2563eb; color: #ffffff; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; box-shadow: 0 1px 2px rgba(37,99,235,0.2); white-space: nowrap;" title="Open Official Bantay Dagat Blotter Form">
      <svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/><polyline points="10 9 9 9 8 9"/></svg>
      View / Print Blotter Paper
    </button>`;

  if (window.UserRole !== "FisheriesAdmin") {
    // Reply SMS
    leftActions += `
      <button onclick="replyToReport(${activeMsg.id})" class="btn-tb-secondary" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #ffffff; border: 1px solid #cbd5e1; color: #334155; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Reply to sender via SMS">
        <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>
        Reply SMS
      </button>`;

    if (activeMsg.status === "pending" || activeMsg.status === "new") {
      if (!activeMsg.isVerified && !activeMsg.isRegistered) {
        leftActions += `
          <button onclick="verifyReport(${activeMsg.id})" class="btn-tb-warning" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #fffbeb; border: 1px solid #fcd34d; color: #b45309; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Verify report details by call">
            <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z"/></svg>
            Verify by Call
          </button>`;
      } else {
        leftActions += `
          <button onclick="setStatus(${activeMsg.id},'review')" class="btn-tb-secondary" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #ffffff; border: 1px solid #cbd5e1; color: #334155; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Mark report as reviewed">
            <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"/></svg>
            Mark as Reviewed
          </button>`;
      }
    }

    if (activeMsg.status === "review") {
      leftActions += `
        <button onclick="setStatus(${activeMsg.id},'archived')" class="btn-tb-success" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #ecfdf5; border: 1px solid #a7f3d0; color: #047857; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Resolve and move to archive">
          <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><path d="M22 11.08V12a10 10 0 1 1-5.93-9.14"/><polyline points="22 4 12 14.01 9 11.01"/></svg>
          Resolve &amp; Archive
        </button>`;
    }

    // Right Actions (Moderation & Safety)
    if (activeMsg.status === "resolved" || activeMsg.status === "archived") {
      rightActions += `
        <button onclick="setStatus(${activeMsg.id}, 'new')" class="btn-tb-restore" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #ffffff; border: 1px solid #10b981; color: #059669; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Restore report to inbox">
          <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><polyline points="1 4 1 10 7 10"/><path d="M3.51 15a9 9 0 1 0 2.13-9.36L1 10"/></svg>
          Restore
        </button>`;
    } else {
      rightActions += `
        <button onclick="setStatus(${activeMsg.id},'archived')" class="btn-tb-archive" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #f8fafc; border: 1px solid #e2e8f0; color: #475569; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Move report to archive">
          <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><polyline points="21 8 21 21 3 21 3 8"/><rect x="1" y="3" width="22" height="5"/><line x1="10" y1="12" x2="14" y2="12"/></svg>
          Archive
        </button>`;
    }

    // Block Sender button
    rightActions += `
      <button onclick="promptBlockSender('${activeMsg.contact}')" class="btn-tb-danger" style="padding: 7px 12px; border-radius: 8px; font-weight: 600; font-size: 13px; background: #fff1f2; border: 1px solid #fecdd3; color: #e11d48; cursor: pointer; display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;" title="Block abusive contact">
        <svg width="13" height="13" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="4.93" y1="4.93" x2="19.07" y2="19.07"/></svg>
        Block Sender
      </button>`;
  }

  const regTag = activeMsg.isRegistered
    ? `<span style="display: inline-flex; align-items: center; gap: 4px; padding: 3px 8px; background: #fff; color: #000; border: 1px solid #000; border-radius: 12px; font-size: 11px; font-weight: 600; margin-left: 8px;">
           <svg width="12" height="12" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" d="M5 13l4 4L19 7"/></svg> Registered
         </span>`
    : `<span style="display: inline-flex; align-items: center; gap: 4px; padding: 3px 8px; background: #fff; color: #000; border: 1px solid #000; border-radius: 12px; font-size: 11px; font-weight: 600; margin-left: 8px;">
           <svg width="12" height="12" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/></svg> Unregistered
         </span>`;

  document.getElementById("detailBody").innerHTML = `
    <div class="info-grid">
      <div class="info-card"><div class="info-l">Contact</div><div class="info-v">${activeMsg.contact}${regTag}</div></div>
      <div class="info-card"><div class="info-l">Priority Level</div><div class="info-v"><span class="prio-badge ${getPriorityClass(activeMsg.priority)}">${activeMsg.priority}</span></div></div>
      <div class="info-card"><div class="info-l">Flagged Place</div><div class="info-v">${activeMsg.flaggedPlace}</div></div>
      <div class="info-card"><div class="info-l">Date &amp; Time</div><div class="info-v">${fmtDate(activeMsg.time, false)}</div></div>
      <div class="info-card"><div class="info-l">Status</div><div class="info-v"><span class="status-dot"><span class="dot ${s.cls}"></span>${s.label}</span></div></div>
    </div>

    ${activeMsg.actionedByAdmin ? `<div class="info-card" style="margin-bottom: 15px; background: #f0f9ff; border: 1px solid #bae6fd; padding: 10px;"><div class="info-l" style="color: #0369a1;">Last Actioned By Admin</div><div class="info-v" style="font-weight: bold;">${activeMsg.actionedByAdmin}</div></div>` : ""}

    <div class="section-label">Full Message</div>
    <div class="msg-block">${activeMsg.msg}</div>

    <div class="action-bar-twozone" style="display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 10px; margin-top: 20px; padding-top: 16px; border-top: 1px solid #e2e8f0;">
      <div class="action-bar-left" style="display: flex; align-items: center; flex-wrap: wrap; gap: 8px;">
        ${leftActions}
      </div>
      ${rightActions ? `
        <div class="action-bar-right" style="display: flex; align-items: center; flex-wrap: wrap; gap: 8px; margin-left: auto;">
          <span class="action-bar-divider" style="display: inline-block; width: 1px; height: 26px; background-color: #e2e8f0; margin: 0 4px;"></span>
          ${rightActions}
        </div>
      ` : ""}
    </div>`;

  // Fetch related reports
  const alertContainer = document.getElementById("relatedReportsAlert");
  if (alertContainer) {
    alertContainer.innerHTML = "";
    fetch(`/api/feedback/${id}/related`)
      .then(r => r.ok ? r.json() : [])
      .then(related => {
        if (related && related.length > 0) {
          const reasonSummary = related
            .map(r => r.matchReason)
            .filter(Boolean)
            .filter((v, i, a) => a.indexOf(v) === i)
            .slice(0, 2)
            .join(" | ");
          const reasonHtml = reasonSummary
            ? `<div style="margin-top: 4px; font-size: 12px; color: #b45309;">Matched by: <strong>${reasonSummary}</strong></div>`
            : "";
          alertContainer.innerHTML = `
            <div style="margin: 15px 32px 0 32px; padding: 12px 16px; background-color: #fffbeb; border: 1px solid #fcd34d; border-radius: 8px; color: #92400e; font-size: 13px;">
              <strong>&#9888; Potential Related Incident:</strong> Found <strong>${related.length}</strong> related report(s) near this time.
              ${reasonHtml}
              <div style="margin-top: 8px;">
                <button onclick="openGroupReview(${activeMsg.id})" style="padding: 6px 14px; background: #f59e0b; border: none; border-radius: 6px; cursor: pointer; color: white; font-weight: 600; font-size: 12px; box-shadow: 0 1px 2px rgba(0,0,0,0.1);">Review as a Group</button>
              </div>
            </div>
          `;
        }
      })
      .catch(e => console.error("Error fetching related reports:", e));
  }
}

// Global functions so they can be triggered from inline onclick bindings
window.setStatus = setStatus;
window.closeDetail = closeDetail;
window.openBlotter = openBlotter;
window.closeBlotter = closeBlotter;
window.goPage = goPage;
window.clearFilters = clearFilters;

window.deleteReport = async function(id) {
  if (!confirm("Are you sure you want to PERMANENTLY DELETE this report? This cannot be undone.")) return;
  
  try {
    const res = await fetch("/api/feedback/" + id, { method: "DELETE" });
    if (res.ok) {
      showToast("Report permanently deleted.");
      closeDetail();
      loadFeedbackFromDb();
    } else {
      alert("Failed to delete the report.");
    }
  } catch (e) {
    alert("Error deleting report: " + e);
  }
};

window.verifyReport = function (id) {
  const m = DATA.find((x) => x.id === id);
  if (m) {
    m.isVerified = true;
    showToast("Report verified via phone call.");
    openDetail(id); // Re-render modal to show "Mark as Reviewed"
  }
};

window.activeSmsReportId = null;

window.replyToReport = function (id) {
  const m = DATA.find((x) => x.id === id);
  if (!m) return;
  window.activeSmsReportId = id;

  const modal = document.getElementById("smsReplyHistoryModal");
  if (!modal) return;

  const subtitle = document.getElementById("smsModalSubtitle");
  if (subtitle) {
    subtitle.innerHTML = `Recipient: <strong>${m.contact}</strong> (${m.sender || "Report Sender"}) &bull; Incident: <strong>#${m.id} - ${m.flaggedPlace}</strong>`;
  }

  const txt = document.getElementById("smsReplyText");
  if (txt) {
    txt.value = "Bantay Dagat: We received your report and are verifying the details. Stay safe.";
    updateSmsCharCount();
  }

  modal.classList.remove("hidden");
  loadSmsReplies(id);
  setTimeout(() => txt && txt.focus(), 150);
};

window.openSmsHistory = function (id) {
  window.replyToReport(id);
  const hist = document.getElementById("smsHistorySection");
  if (hist) {
    setTimeout(() => hist.scrollIntoView({ behavior: "smooth" }), 200);
  }
};

window.closeSmsModal = function () {
  const modal = document.getElementById("smsReplyHistoryModal");
  if (modal) modal.classList.add("hidden");
  window.activeSmsReportId = null;
};

window.insertSmsTemplate = function (key) {
  const txt = document.getElementById("smsReplyText");
  if (!txt) return;

  if (key === "acknowledged") {
    txt.value = "Bantay Dagat: Your report has been acknowledged. A maritime patrol team has been alerted.";
  } else if (key === "investigating") {
    txt.value = "Bantay Dagat: We are currently investigating your report in the area. Please stand by.";
  } else if (key === "resolved") {
    txt.value = "Bantay Dagat: Thank you for your vigilance. Action has been taken and the incident is resolved.";
  }
  updateSmsCharCount();
  txt.focus();
};

function updateSmsCharCount() {
  const txt = document.getElementById("smsReplyText");
  const countEl = document.getElementById("smsCharCount");
  if (txt && countEl) {
    const len = txt.value.length;
    countEl.innerText = `${len} / 160`;
    countEl.style.color = len >= 150 ? "#ef4444" : "#64748b";
  }
}

// Bind live counter once DOM is loaded or input events occur
document.addEventListener("input", (e) => {
  if (e.target && e.target.id === "smsReplyText") {
    updateSmsCharCount();
  }
});

function getReplyStatusBadgeHtml(status) {
  const s = (status || "DELIVERED").toUpperCase();
  if (s === "PENDING" || s === "SENDING") {
    return `<span style="font-size: 10px; font-weight: 600; background: #fffbeb; color: #b45309; border: 1px solid #fde68a; border-radius: 10px; padding: 1px 7px;">${s}</span>`;
  }
  if (s === "FAILED") {
    return `<span style="font-size: 10px; font-weight: 600; background: #fef2f2; color: #b91c1c; border: 1px solid #fecaca; border-radius: 10px; padding: 1px 7px;">FAILED</span>`;
  }
  return `<span style="font-size: 10px; font-weight: 600; background: #ecfdf5; color: #047857; border: 1px solid #a7f3d0; border-radius: 10px; padding: 1px 7px;">${s}</span>`;
}

window.loadSmsReplies = async function (id) {
  const listEl = document.getElementById("smsHistoryList");
  const badgeEl = document.getElementById("smsHistoryCountBadge");
  if (!listEl) return;

  listEl.innerHTML = '<div style="text-align: center; color: #94a3b8; font-size: 13px; padding: 15px;">Loading message history...</div>';

  try {
    const res = await fetch(`/api/feedback/${id}/replies`);
    if (!res.ok) throw new Error("Failed to load replies");
    const replies = await res.json();

    if (badgeEl) {
      badgeEl.innerText = `${replies.length} Sent`;
    }

    if (!replies || replies.length === 0) {
      listEl.innerHTML = `
        <div style="text-align: center; color: #94a3b8; font-size: 13px; padding: 24px; background: #fff; border: 1px dashed #cbd5e1; border-radius: 8px;">
          No SMS replies sent yet for this report.
        </div>`;
      return;
    }

    listEl.innerHTML = replies
      .map(
        (r) => `
        <div style="background: #ffffff; border: 1px solid #e2e8f0; border-radius: 10px; padding: 12px 14px; box-shadow: 0 1px 2px rgba(0,0,0,0.03);">
          <div style="display: flex; justify-content: space-between; align-items: center; margin-bottom: 6px;">
            <div style="display: flex; align-items: center; gap: 6px;">
              <span style="font-weight: 700; font-size: 12px; color: #1e293b;">${r.sentBy || "Admin"}</span>
              ${getReplyStatusBadgeHtml(r.status)}
            </div>
            <span style="font-size: 11px; color: #64748b;">${r.sentAt || ""}</span>
          </div>
          <div style="font-size: 13px; color: #334155; line-height: 1.5; background: #f8fafc; border-left: 3px solid #2563eb; padding: 8px 12px; border-radius: 4px;">
            ${r.message}
          </div>
        </div>
      `,
      )
      .join("");
  } catch (e) {
    console.error("Error loading replies:", e);
    listEl.innerHTML = '<div style="text-align: center; color: #ef4444; font-size: 13px; padding: 15px;">Failed to load history.</div>';
  }
};

window.submitSmsReply = async function () {
  if (!window.activeSmsReportId) return;

  const txt = document.getElementById("smsReplyText");
  const msg = txt ? txt.value.trim() : "";
  if (!msg) {
    alert("Please enter a reply message.");
    return;
  }

  const btn = document.getElementById("btnSendSmsReply");
  if (btn) {
    btn.disabled = true;
    btn.innerText = "Sending...";
  }

  try {
    const res = await fetch(`/api/feedback/${window.activeSmsReportId}/reply`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ message: msg }),
    });

    if (!res.ok) throw new Error("Failed to send reply");

    showToast("SMS reply queued for GSM gateway delivery.");
    if (txt) {
      txt.value = "";
      updateSmsCharCount();
    }
    const reportId = window.activeSmsReportId;
    loadSmsReplies(reportId);
    // Refresh after background worker processes the queue (~6s)
    setTimeout(() => {
      if (window.activeSmsReportId === reportId) {
        loadSmsReplies(reportId);
      }
    }, 6500);
  } catch (err) {
    console.error("Error sending SMS reply:", err);
    alert("Error sending SMS reply. Please check connection.");
  } finally {
    if (btn) {
      btn.disabled = false;
      btn.innerHTML = `
        <svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24"><line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/></svg>
        Send SMS`;
    }
  }
};

window.allGlobalSmsReplies = [];

window.openGlobalSmsHistoryModal = function () {
  const modal = document.getElementById("globalSmsHistoryModal");
  if (modal) {
    modal.classList.remove("hidden");
    loadGlobalSmsHistory();
    const search = document.getElementById("globalSmsSearchInput");
    if (search) search.value = "";
  }
};

window.closeGlobalSmsHistoryModal = function () {
  const modal = document.getElementById("globalSmsHistoryModal");
  if (modal) modal.classList.add("hidden");
};

window.loadGlobalSmsHistory = async function () {
  const listEl = document.getElementById("globalSmsHistoryList");
  const badgeEl = document.getElementById("globalSmsHistoryCountBadge");
  if (!listEl) return;

  listEl.innerHTML = '<div style="text-align: center; color: #94a3b8; font-size: 13px; padding: 25px;">Loading SMS reply history...</div>';

  try {
    const res = await fetch("/api/feedback/replies/all");
    if (!res.ok) throw new Error("Failed to load replies");
    window.allGlobalSmsReplies = await res.json();

    if (badgeEl) {
      badgeEl.innerText = `${window.allGlobalSmsReplies.length} Messages`;
    }

    renderGlobalSmsList(window.allGlobalSmsReplies);
  } catch (err) {
    console.error("Error loading global SMS history:", err);
    listEl.innerHTML = '<div style="text-align: center; color: #ef4444; font-size: 13px; padding: 25px;">Failed to load history. Please try again.</div>';
  }
};

window.filterGlobalSmsHistory = function () {
  const input = document.getElementById("globalSmsSearchInput");
  const query = input ? input.value.trim().toLowerCase() : "";

  if (!query) {
    renderGlobalSmsList(window.allGlobalSmsReplies);
    return;
  }

  const filtered = window.allGlobalSmsReplies.filter((r) => {
    return (
      (r.recipient && r.recipient.toLowerCase().includes(query)) ||
      (r.message && r.message.toLowerCase().includes(query)) ||
      (r.sentBy && r.sentBy.toLowerCase().includes(query)) ||
      (r.sentAt && r.sentAt.toLowerCase().includes(query)) ||
      (r.feedbackId && ("#" + r.feedbackId).includes(query))
    );
  });

  renderGlobalSmsList(filtered);
};

window.renderGlobalSmsList = function (list) {
  const listEl = document.getElementById("globalSmsHistoryList");
  const badgeEl = document.getElementById("globalSmsHistoryCountBadge");
  if (!listEl) return;

  if (badgeEl && list) {
    badgeEl.innerText = `${list.length} Messages`;
  }

  if (!list || list.length === 0) {
    listEl.innerHTML = `
      <div style="text-align: center; color: #94a3b8; font-size: 13px; padding: 30px; background: #fff; border: 1px dashed #cbd5e1; border-radius: 8px;">
        No sent SMS replies found.
      </div>`;
    return;
  }

  listEl.innerHTML = list
    .map(
      (r) => `
      <div style="background: #ffffff; border: 1px solid #e2e8f0; border-radius: 10px; padding: 14px 16px; box-shadow: 0 1px 2px rgba(0,0,0,0.03);">
        <div style="display: flex; justify-content: space-between; align-items: center; margin-bottom: 8px; flex-wrap: wrap; gap: 8px;">
          <div style="display: flex; align-items: center; gap: 8px;">
            <span style="font-weight: 700; font-size: 13px; color: #0f172a; display: inline-flex; align-items: center; gap: 4px;">
              <svg width="13" height="13" fill="none" stroke="#2563eb" stroke-width="2" viewBox="0 0 24 24"><path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z"/></svg>
              ${r.recipient}
            </span>
            <span style="font-size: 11px; font-weight: 600; background: #eff6ff; color: #1d4ed8; border: 1px solid #bfdbfe; border-radius: 10px; padding: 1px 8px;">Report #${r.feedbackId}</span>
            ${getReplyStatusBadgeHtml(r.status)}
          </div>
          <div style="font-size: 12px; color: #64748b;">
            <span>By <strong>${r.sentBy || "Admin"}</strong> &bull; ${r.sentAt || ""}</span>
          </div>
        </div>
        <div style="font-size: 13px; color: #1e293b; line-height: 1.5; background: #f8fafc; border-left: 3px solid #2563eb; padding: 10px 14px; border-radius: 4px;">
          ${r.message}
        </div>
      </div>
    `,
    )
    .join("");
};

window.currentGroupIds = [];

window.openGroupReview = async function (id) {
    try {
      const baseRes = await fetch(`/api/feedback/${id}`);
      if (!baseRes.ok) throw new Error("Failed to load base report");
      const baseReport = await baseRes.json();

      const relRes = await fetch(`/api/feedback/${id}/related`);
      const relatedReports = relRes.ok ? await relRes.json() : [];

      const mappedRelated = relatedReports.map(r => ({
          ...r,
          dateSent: r.time ? r.time.replace(" ", "T") : r.dateSent,
          content: r.msg || r.content
      }));

      const group = [baseReport, ...mappedRelated];
      window.currentGroupIds = group.map(g => g.id);
      window.primaryGroupId = id;
      renderGroupModal(group);
    } catch (e) {
      console.error("Error opening group review:", e);
      alert("Failed to load group review.");
    }
  };

  function renderGroupModal(group) {
    const container = document.getElementById("groupContainer");
    if (!container) return;

    container.innerHTML = group
      .map(
        (report) => `
        <div style="background: white; border: 1px solid #e2e8f0; border-radius: 8px; padding: 16px; box-shadow: 0 1px 3px rgba(0,0,0,0.05); display: flex; flex-direction: column;">
            <div style="display: flex; justify-content: space-between; margin-bottom: 12px; border-bottom: 1px solid #f1f5f9; padding-bottom: 8px;">
                <span style="font-weight: 700; font-size: 14px; color: #0f172a;">${report.contact}</span>
                <span style="font-size: 12px; color: #64748b;">${new Date(report.dateSent).toLocaleString()}</span>
            </div>
            <div style="font-size: 13px; color: #334155; flex-grow: 1; margin-bottom: 16px; background: #f8fafc; padding: 12px; border-radius: 6px; border: 1px solid #e2e8f0; line-height: 1.5;">
                ${report.content}
            </div>
            <div style="display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 16px;">
                <span style="font-size: 11px; font-weight: 600; padding: 4px 8px; background: #e0f2fe; color: #0284c7; border-radius: 4px;">Status: ${report.status || "new"}</span>
                <span style="font-size: 11px; font-weight: 600; padding: 4px 8px; background: #fef3c7; color: #d97706; border-radius: 4px;">Priority: ${report.priority || "Normal"}</span>
            </div>
            <div style="text-align: center;">
                <button onclick="closeGroupModal(); openDetail(${report.id})" style="width: 100%; padding: 8px; background: white; border: 1px solid #cbd5e1; border-radius: 6px; font-size: 12px; font-weight: 600; color: #475569; cursor: pointer; transition: all 0.2s hover:bg-gray-50;">Focus this Report</button>
            </div>
        </div>
    `
      )
      .join("");

    document.getElementById("groupReviewModal").classList.remove("hidden");
  }

  window.closeGroupModal = function () {
    const modal = document.getElementById("groupReviewModal");
    if (modal) modal.classList.add("hidden");
  };

function closeDetail() {
  document.getElementById("detailModal").classList.add("hidden");
}

async function setStatus(id, val) {
  const m = DATA.find((x) => x.id === id);
  if (m) {
    if (val === "resolved") val = "archived";

    m.status = val;
    // Persist to the database via the API
    try {
      const res = await fetch("/api/feedback/" + id + "/status", {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ status: val }),
      });
      if (res.ok) {
        const data = await res.json();
        if (data.actionedByAdmin) m.actionedByAdmin = data.actionedByAdmin;
      }
    } catch (e) {
      /* fail silently, UI already updated */
    }
    openDetail(id);
    renderCounts();
    renderTable();
    let statusMsg = "Status updated to Resolved!";
    if (val === "review") statusMsg = "Status updated to Reviewed!";
    if (val === "new") statusMsg = "Report successfully restored to active list!";
    if (val === "archived")
      statusMsg = "Report successfully resolved and moved to Archive!";
    showToast(statusMsg);
  }
}

async function openBlotter(id) {
  let m = (typeof DATA !== "undefined" && Array.isArray(DATA)) ? DATA.find((x) => String(x.id) === String(id)) : null;
  
  if (!m) {
    try {
      const res = await fetch(`/api/feedback/${id}`);
      if (res.ok) {
        const item = await res.json();
        m = {
          id: item.id,
          contact: item.contact,
          msg: item.content,
          time: item.dateSent,
          status: item.status,
          priority: item.priority,
          flaggedPlace: item.flaggedPlace,
          cat: "incident"
        };
      }
    } catch (e) {
      console.error("Error fetching report for blotter:", e);
    }
  }

  if (!m) {
    alert("Could not load report details for Blotter Form #" + id);
    return;
  }

  m.hasBlotter = true; // Mark blotter as generated for the workflow sequence
  activeMsg = m;
  const draftKey = "blotter_draft_" + m.id;

  const blotterBody = document.getElementById("blotterBody");
  const btnReset = document.getElementById("btnResetBlotter");
  const overlay = document.getElementById("blotterOverlay");
  const msgEl = document.getElementById("feedbackBlotterSaveMsg");

  if (!blotterBody || !overlay) {
    console.error("Blotter modal DOM elements not found!");
    return;
  }

  if (msgEl) {
    msgEl.style.display = "none";
    msgEl.textContent = "";
  }

  const btnDone = document.getElementById("btnSaveBlotterDoneFeedback");
  if (btnDone) {
    btnDone.disabled = false;
    btnDone.innerHTML = `<svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg> Save & Mark as Done`;
    btnDone.style.background = "#16a34a";
  }

  // 1. Try to fetch existing blotter paper from server by feedbackId
  let loadedFromServer = false;
  try {
    const res = await fetch(`/BlotterReport/GetPaperContent?feedbackId=${m.id}`);
    const data = await res.json();
    if (data && data.success && data.html) {
      blotterBody.innerHTML = data.html;
      if (data.incidentId) {
        window.currentFeedbackBlotterId = data.incidentId;
        window.currentFeedbackBlotterData = { id: data.incidentId, source: "SMS Report (" + (m.contact || "Unknown") + ")" };
      }
      loadedFromServer = true;
    }
  } catch (e) {
    console.warn("Could not fetch server blotter paper for feedback message:", e);
  }

  const savedDraft = localStorage.getItem(draftKey);

  if (!loadedFromServer && savedDraft) {
    blotterBody.innerHTML = savedDraft;
    if (btnReset) btnReset.style.display = "inline-block";
  } else if (!loadedFromServer) {
    if (btnReset) btnReset.style.display = "none";
    
    const bNoShort = String(m.id).padStart(2, "0");
    const dateObj = new Date(m.time);
    const timeStr = isNaN(dateObj.getTime())
      ? "03:00 PM"
      : dateObj.toLocaleTimeString("en-US", {
          hour: "2-digit",
          minute: "2-digit",
        });
    const dateStr = isNaN(dateObj.getTime())
      ? "April 08, 2026"
      : dateObj.toLocaleDateString("en-US", {
          year: "numeric",
          month: "long",
          day: "numeric",
        });

    blotterBody.innerHTML = `
    <div class="blotter-gov" style="display: flex; align-items: center; justify-content: space-between; border-bottom: 2px solid #000; padding-bottom: 12px; margin-bottom: 20px;">
      <!-- Left Logo: Bayan ng Bantayan -->
      <div class="blotter-logo" style="width: 95px; height: 95px; display: flex; align-items: center; justify-content: center;">
        <img src="/logo-bantayan.jpg" alt="Bayan ng Bantayan Logo" style="width: 90px; height: 90px; object-fit: contain;">
      </div>

      <div style="text-align: center; flex: 1; font-family: 'Times New Roman', Times, serif; line-height: 1.3;">
        <div contenteditable="true" style="font-size: 14px; font-weight: 500; outline: none;">Republic of the Philippines</div>
        <div contenteditable="true" style="font-size: 14px; font-weight: 500; outline: none;">Province of Cebu</div>
        <div contenteditable="true" style="font-size: 15px; font-weight: 700; text-transform: uppercase; outline: none;">Municipality of Bantayan</div>
        <div contenteditable="true" style="font-size: 14px; font-weight: 600; color: #1e293b; outline: none;">Municipal Agriculturist Office</div>
        <div contenteditable="true" style="font-size: 15px; font-weight: 700; color: #0f172a; text-transform: uppercase; outline: none;">Bantay Dagat Headquarters</div>
        <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none;">Brgy. Suba, Bantayan, Cebu</div>
      </div>

      <!-- Right Logo: Bantay Dagat -->
      <div class="blotter-logo" style="width: 95px; height: 95px; display: flex; align-items: center; justify-content: center;">
        <img src="/logo-bantaydagat.jpg" alt="Bantay Dagat Logo" style="width: 90px; height: 90px; object-fit: contain;">
      </div>
    </div>

    <!-- Date printed on the right -->
    <div style="text-align: right; font-weight: bold; margin-bottom: 20px; font-size: 14px; font-family: 'Times New Roman', Times, serif; outline: none;" contenteditable="true">
      ${dateStr}
    </div>

    <!-- File details table block -->
    <div class="blotter-meta-grid" style="display: grid; grid-template-columns: 140px 20px 1fr; row-gap: 8px; margin-bottom: 15px; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.4;">
      <div contenteditable="true" style="font-weight: 500; outline: none;">File no.</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="font-weight: bold; outline: none;">${bNoShort}</div>
      <div contenteditable="true" style="font-weight: 500; outline: none;">Subject</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="outline: none;">Excerpt from the Municipal Bantay Dagat Blotter Report</div>
      <div contenteditable="true" style="font-weight: 500; outline: none;">Nature of Case</div><div contenteditable="true" style="outline: none;">:</div><div contenteditable="true" style="outline: none;">Resolution #33 Ordinance #02 Series of 2020 Section 37 Article 8</div>
    </div>

    <!-- Black solid line divider -->
    <div style="border-top: 2px solid #000; margin-bottom: 20px;"></div>

    <!-- Grid info (Occurrence and Suspect) -->
    <div class="occurrence-grid" style="display: grid; grid-template-columns: 180px 1fr; gap: 16px; margin-bottom: 20px; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.5; text-align: justify;">
      <div contenteditable="true" style="font-weight: bold; outline: none;">Time/Date/Place<br>Of Occurrence</div>
      <div contenteditable="true" style="outline: none;">--At about ${timeStr} of ${dateStr} at the vicinity municipal waters off ${m.flaggedPlace || "Bantayan"}, Cebu.</div>
      
      <div contenteditable="true" style="font-weight: bold; outline: none;">Report Source / Apprehended By</div>
      <div contenteditable="true" style="outline: none;">--Bantay Dagat Patrol (SMS Report from ${m.contact || "Unknown"})</div>
    </div>

    <!-- Facts section -->
    <div contenteditable="true" style="font-weight: bold; font-size: 14px; margin-bottom: 8px; font-family: 'Times New Roman', Times, serif; outline: none;">Facts & Actions Taken -</div>
    <div class="narrative" id="blotterNarrativeText" contenteditable="true" style="outline: none; font-size: 14px; font-family: 'Times New Roman', Times, serif; line-height: 1.6; min-height: 180px; margin-bottom: 40px; text-align: justify; padding: 10px; border: 1px dashed #cbd5e1; border-radius: 4px; background: #f8fafc;">
      ${m.msg || ""}
      <br><br>
      --[Case Facts & Apprehension Summary]--<br>
      (Explain the incident details here: State how the violator was apprehended, unauthorized gears/documents used, and any registered/unregistered violations from the municipality.)
      <br><br>
      --[Confiscated Assets & Properties]--<br>
      A. (1) One [motorized banca / vessel type] named "[Vessel Name]" owned by [Owner Name], powered by [Engine Details, e.g. YAMA 16HP], using [Fishing Gear/Trap type] with [Catch details, e.g. 10kls assorted fish] estimated value of Php [Value].
      <br><br>
      --[Outcome & Disposition]--<br>
      Case logged under official municipal maritime enforcement records.
    </div>

    <!-- Signatures -->
    <div class="sig-grid" style="display: grid; grid-template-columns: 1fr 1fr; gap: 40px; font-size: 14px; font-family: 'Times New Roman', Times, serif; margin-top: 50px;">
      <div>
        <div contenteditable="true" style="margin-bottom: 35px; outline: none;">Blotter by:</div>
        <div contenteditable="true" style="font-weight: bold; text-decoration: underline; outline: none; display: inline-block; min-width: 150px;">Julius L. Ejes</div>
        <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none; margin-top: 4px;">Deputy Officer</div>
      </div>
      <div>
        <div contenteditable="true" style="margin-bottom: 35px; outline: none;">Noted by:</div>
        <div contenteditable="true" style="font-weight: bold; text-decoration: underline; outline: none; display: inline-block; min-width: 150px;">Niven G. Pesta&ntilde;o</div>
        <div contenteditable="true" style="font-size: 12px; color: #475569; outline: none; margin-top: 4px;">Bantay Dagat Officer</div>
      </div>
    </div>`;
  }

  // Attach event listener to save draft on edit
  blotterBody.oninput = function () {
    if (activeMsg) {
      localStorage.setItem(draftKey, this.innerHTML);
    }
    if (btnReset) btnReset.style.display = "inline-block";
  };

  overlay.style.display = "flex";
  overlay.classList.add("open");
}

function closeBlotter() {
  window.currentFeedbackBlotterId = null;
  window.currentFeedbackBlotterData = null;
  const overlay = document.getElementById("blotterOverlay");
  if (overlay) {
    overlay.classList.remove("open");
    overlay.style.display = "none";
  }
}

window.saveBlotterAndMarkDone = async function () {
  const btnDone = document.getElementById("btnSaveBlotterDoneFeedback");
  const msgEl = document.getElementById("feedbackBlotterSaveMsg");

  if (btnDone) {
    btnDone.disabled = true;
    btnDone.textContent = "Saving...";
  }

  const blotterBody = document.getElementById("blotterBody");
  const fullPaperHtml = blotterBody ? blotterBody.innerHTML : "";
  const narrativeEl = blotterBody ? (blotterBody.querySelector(".narrative") || blotterBody.querySelector("#blotterNarrativeText")) : null;
  const actionsText = narrativeEl ? narrativeEl.innerText.trim() : "";

  let payload = {
    status: "Done",
    outcome: "Resolved / Done",
    actionsTaken: actionsText,
    paperHtml: fullPaperHtml
  };

  if (window.currentFeedbackBlotterId) {
    payload.incidentId = window.currentFeedbackBlotterId;
    if (window.currentFeedbackBlotterData) {
      payload.incidentType = window.currentFeedbackBlotterData.type;
      payload.location = window.currentFeedbackBlotterData.location;
      payload.reportSource = window.currentFeedbackBlotterData.source;
      if (window.currentFeedbackBlotterData.relatedFeedbackId) {
        payload.relatedReportSubmissionId = window.currentFeedbackBlotterData.relatedFeedbackId;
      }
    }
  } else if (activeMsg) {
    payload.relatedReportSubmissionId = activeMsg.id;
    payload.incidentType = "Marine Incident";
    payload.location = activeMsg.flaggedPlace || "Bantayan Municipal Waters";
    payload.reportSource = "SMS Report (" + (activeMsg.contact || "Unknown") + ")";
  }

  try {
    const res = await fetch("/BlotterReport/SavePaper", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });
    const data = await res.json();
    if (data.success) {
      if (data.incidentId) {
        window.currentFeedbackBlotterId = data.incidentId;
      }
      if (activeMsg) {
        const draftKey = "blotter_draft_" + activeMsg.id;
        localStorage.removeItem(draftKey);
        activeMsg.status = "resolved";
        if (typeof renderTable === "function") renderTable();
        if (typeof renderCounts === "function") renderCounts();
      }

      if (msgEl) {
        msgEl.textContent = "&#10003; Blotter saved and marked as Done!";
        msgEl.style.display = "inline";
      }
      if (typeof showToast === "function") {
        showToast("&#10003; Blotter saved and marked as Done!");
      }

      if (btnDone) {
        btnDone.innerHTML = `<svg width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24" style="vertical-align:-2px; margin-right:3px;"><polyline points="20 6 9 17 4 12"></polyline></svg>Done &amp; Saved`;
        btnDone.style.background = '#059669';
      }

      setTimeout(() => {
        closeBlotter();
        window.location.reload();
      }, 700);
    } else {
      alert(data.message || "Error saving blotter.");
      if (btnDone) {
        btnDone.disabled = false;
        btnDone.innerHTML = `<svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg> Save & Mark as Done`;
      }
    }
  } catch (e) {
    console.error("Error saving blotter:", e);
    alert("Failed to save blotter.");
    if (btnDone) {
      btnDone.disabled = false;
      btnDone.innerHTML = `<svg width="15" height="15" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"></polyline></svg> Save & Mark as Done`;
    }
  }
};

window.resetBlotter = function () {
  if (activeMsg) {
    const draftKey = "blotter_draft_" + activeMsg.id;
    if (
      confirm(
        "Are you sure you want to discard your edits and reset to the default blotter template?",
      )
    ) {
      localStorage.removeItem(draftKey);
      openBlotter(activeMsg.id);
    }
  }
};

// â•â•â•â• INIT â•â•â•â•
function displayCurrentDate() {
  const today = new Date();
  const options = {
    weekday: "long",
    year: "numeric",
    month: "long",
    day: "numeric",
  };
  const el = document.getElementById("currentDateDisplay");
  if (el) {
    el.textContent = today.toLocaleDateString("en-US", options);
  }
}

document.addEventListener("DOMContentLoaded", function () {
  setupFilterHandlers();

  document.getElementById("blotterOverlay").addEventListener("click", (e) => {
    if (e.target === document.getElementById("blotterOverlay")) closeBlotter();
  });

  document
    .getElementById("detailModalOverlay")
    .addEventListener("click", closeDetail);
  document
    .getElementById("detailModalCloseButton")
    .addEventListener("click", closeDetail);

  // Close dropdown when clicking outside
  window.addEventListener("click", function (e) {
    if (!e.target.closest(".dropdown-wrapper")) {
      document
        .querySelectorAll(".dropdown-content.show")
        .forEach((el) => el.classList.remove("show"));
    }
  });

  displayCurrentDate();
  // Load all feedback from the database
  loadFeedbackFromDb();
});

// â•â•â•â• DB SYNC â•â•â•â•
async function loadFeedbackFromDb() {
  try {
    const res = await fetch("/api/feedback");
    if (!res.ok) throw new Error("API error");
    const dbData = await res.json();
    
    // Clean up flaggedPlace to ensure it's strictly a valid barangay name
    // and fix old subjects if the person registered AFTER sending the SMS
    dbData.forEach(item => {
        if (item.flaggedPlace) {
            let p = item.flaggedPlace.toLowerCase();
            if (p.includes("sulangan")) item.flaggedPlace = "Sulangan";
            else if (p.includes("patao")) item.flaggedPlace = "Patao";
            else if (p.includes("guiwanon")) item.flaggedPlace = "Guiwanon";
        }
        
        if (item.isRegistered && item.subject && item.subject.includes("Unregistered Sender")) {
            item.subject = "SMS Report from Registered Sender";
        }
    });

    DATA = dbData;
    renderCounts();
    renderTable();

    // Auto-archive logic
    let modified = false;
    const now = new Date();
    const twoMonthsAgo = new Date(
      now.getFullYear(),
      now.getMonth() - 2,
      now.getDate(),
    );

    for (let i = 0; i < DATA.length; i++) {
      let item = DATA[i];
      if (item.status === "archived") continue;

      let itemDate = new Date(item.time);
      if (isNaN(itemDate.getTime())) continue;

      let shouldArchive = false;
      if (item.status === "resolved") {
        shouldArchive = true;
      } else if (item.status !== "resolved" && itemDate < twoMonthsAgo) {
        shouldArchive = true;
      }

      if (shouldArchive) {
        item.status = "archived";
        modified = true;
        try {
          await fetch("/api/feedback/" + item.id + "/status", {
            method: "PATCH",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ status: "archived" }),
          });
        } catch (e) {}
      }
    }

    if (modified) {
      renderCounts();
      renderTable();
    }
  } catch (e) {
    // If API is unreachable, fall back to the built-in sample data
    console.warn("Feedback API unavailable, using local DATA:", e);
    renderCounts();
    renderTable();
  }
}

window.openBlockedNumbersModal = function () {
  document.getElementById("blockedNumbersModal").classList.remove("hidden");
  loadBlockedNumbers();
};
window.closeBlockedNumbersModal = function () {
  document.getElementById("blockedNumbersModal").classList.add("hidden");
};

async function loadBlockedNumbers() {
  const tbody = document.getElementById("blockedNumbersTableBody");
  const empty = document.getElementById("blockedNumbersEmpty");
  tbody.innerHTML =
    '<tr><td colspan="4" style="text-align: center; padding: 20px;">Loading...</td></tr>';

  try {
    const res = await fetch("/api/feedback/blocked");
    const data = await res.json();

    if (data.length === 0) {
      tbody.innerHTML = "";
      empty.style.display = "block";
    } else {
      empty.style.display = "none";
      tbody.innerHTML = data
        .map((b) => {
          const blockedUntilStr = b.blockedUntil
            ? new Date(b.blockedUntil).toLocaleDateString()
            : "Permanent";
          return `<tr>
                    <td style="padding: 10px; border-bottom: 1px solid #f1f5f9; font-weight: 500;">${b.phoneNumber}</td>
                    <td style="padding: 10px; border-bottom: 1px solid #f1f5f9; color: #475569;">${b.reason || "-"}</td>
                    <td style="padding: 10px; border-bottom: 1px solid #f1f5f9;">${blockedUntilStr}</td>
                    <td style="padding: 10px; border-bottom: 1px solid #f1f5f9;">
                        <button onclick="unblockNumber('${b.phoneNumber}')" style="background: #e2e8f0; border: none; padding: 4px 10px; border-radius: 4px; font-size: 12px; cursor: pointer; color: #0f172a; font-weight: 600;">Unblock</button>
                    </td>
                </tr>`;
        })
        .join("");
    }
  } catch (e) {
    tbody.innerHTML =
      '<tr><td colspan="4" style="text-align: center; padding: 20px; color: red;">Failed to load.</td></tr>';
  }
}

window.promptBlockSender = async function (phoneNumber) {
  const duration = prompt(
    "Block duration in days (Leave empty or 0 for permanent block):",
    "7",
  );
  if (duration === null) return; // Cancelled

  const reason = prompt("Reason for blocking:");
  if (reason === null) return; // Cancelled

  let durationDays = parseInt(duration);
  if (isNaN(durationDays) || durationDays <= 0) {
    durationDays = null;
  }

  try {
    const res = await fetch("/api/feedback/block", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        phoneNumber: phoneNumber,
        durationDays: durationDays,
        reason: reason,
      }),
    });

    if (res.ok) {
      showToast("Sender blocked successfully.");
      closeDetail();
    } else {
      alert("Failed to block sender.");
    }
  } catch (e) {
    alert("Error blocking sender.");
  }
};

window.unblockNumber = async function (phoneNumber) {
  if (!confirm("Are you sure you want to unblock " + phoneNumber + "?")) return;
  try {
    const res = await fetch("/api/feedback/unblock", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ phoneNumber: phoneNumber }),
    });
    if (res.ok) {
      showToast("Number unblocked.");
      loadBlockedNumbers();
    } else {
      alert("Failed to unblock.");
    }
  } catch (e) {
    alert("Error unblocking number.");
  }
};
window.mergeGroup = async function() {
    if (!window.currentGroupIds || window.currentGroupIds.length <= 1) {
        alert("Not enough reports to merge.");
        return;
    }
    
    if (!confirm("Are you sure you want to merge " + (window.currentGroupIds.length - 1) + " report(s) into this primary report?")) return;

    try {
        const res = await fetch('/api/feedback/' + window.primaryGroupId + '/merge', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(window.currentGroupIds)
        });

        if (res.ok) {
            showToast("Group merged successfully!");
            closeGroupModal();
            closeDetail();
            loadFeedbackFromDb();
        } else {
            alert("Failed to merge group.");
        }
    } catch (e) {
        console.error(e);
        alert("An error occurred while merging the group.");
    }
};
```

### wwwroot/js/fisherfolk-info.js (594 lines)

```javascript
(function () {
    var PASSWORD = "bantay";
    var STORAGE_KEY = "bantay-dagat-authenticated";
    var FISHERFOLK_STORAGE_KEY = "bantay-dagat-fisherfolk-record";
    var FISHERFOLK_DATABASE_KEY = "bantay-dagat-fisherfolk-database";
    var FISHERFOLK_ARCHIVE_KEY = "bantay-dagat-fisherfolk-archive";

    var loginScreen = document.getElementById("loginScreen");
    var dashboardShell = document.getElementById("dashboardShell");
    var loginForm = document.getElementById("loginForm");
    var passwordInput = document.getElementById("password");
    var loginError = document.getElementById("loginError");
    var logoutButton = document.getElementById("logoutButton");

    var registerFormModal = document.getElementById("registerFormModal");
    var btnRegisterLocalFisherman = document.getElementById("btnRegisterLocalFisherman");
    var formModalCloseButton = document.getElementById("formModalCloseButton");
    var formModalOverlay = document.getElementById("formModalOverlay");
    var formResetButton = document.getElementById("formResetButton");

    var fisherfolkForm = document.getElementById("fisherfolkForm");
    var fisherfolkStatus = document.getElementById("fisherfolkStatus");
    var birthdateField = document.getElementById("birthdateField");
    var ageField = document.getElementById("ageField");

    var fisherfolkTableBody = document.getElementById("fisherfolkTableBody");
    var archiveTableBody = document.getElementById("archiveTableBody");
    var emptyArchiveState = document.getElementById("emptyArchiveState");

    var fisherfolkDetailModal = document.getElementById("fisherfolkDetailModal");
    var modalCloseButton = document.getElementById("modalCloseButton");
    var modalOverlay = document.getElementById("modalOverlay");

    var filterButtons = document.querySelectorAll(".filter-button");
    var directorySearchInput = document.getElementById("directorySearchInput");
    var currentBarangayFilter = "all";

    var defaultFisherfolkDatabase = [
        {
            completeName: "Juan Dela Cruz Jr.",
            address: "Purok 2, Sitio Proper",
            barangay: "Patao",
            birthdate: "1987-06-14",
            age: 38,
            gender: "Male",
            vesselType: "Small Scale",
            vesselName: "M/B Pag-asa",
            boatNumber: "BTY-PAT-014",
            permitNumber: "BD-BAN-2026-0014",
            captureMethod: "Pamasol / Panagat",
            contactNumber: "+63 917 555 1024",
            registrationStatus: "Active"
        },
        {
            completeName: "Elpidio Reyes",
            address: "Purok 1, Silang",
            barangay: "Patao",
            birthdate: "1980-11-08",
            age: 45,
            gender: "Male",
            vesselType: "Medium Scale",
            vesselName: "M/B Sea Hawk",
            boatNumber: "BTY-PAT-035",
            permitNumber: "BD-BAN-2026-0215",
            captureMethod: "Motorized Net Fishing",
            contactNumber: "+63 918 333 4455",
            registrationStatus: "For Renewal"
        },
        {
            completeName: "Rosa Aquino",
            address: "Purok 3, Ligaya",
            barangay: "Guiwanon",
            birthdate: "1995-07-19",
            age: 30,
            gender: "Female",
            vesselType: "Small Scale",
            vesselName: "M/B Aurora",
            boatNumber: "BTY-GUI-042",
            permitNumber: "BD-BAN-2026-1187",
            captureMethod: "Bubo",
            contactNumber: "+63 918 234 5678",
            registrationStatus: "Pending Verification"
        }
    ];

    function displayCurrentDate() {
        var today = new Date();
        var options = { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' };
        var currentDateDisplay = document.getElementById("currentDateDisplay");
        if (currentDateDisplay) {
            currentDateDisplay.textContent = today.toLocaleDateString('en-US', options);
        }
    }

    function calculateAge(value) {
        if (!value) return "";
        var today = new Date();
        var birthDate = new Date(value);
        var age = today.getFullYear() - birthDate.getFullYear();
        var monthDiff = today.getMonth() - birthDate.getMonth();
        if (monthDiff < 0 || (monthDiff === 0 && today.getDate() < birthDate.getDate())) {
            age -= 1;
        }
        return age >= 0 ? age : "";
    }

    function syncAge() {
        ageField.value = calculateAge(birthdateField.value);
    }

    function saveFisherfolkInfo() {
        var formData = new FormData(fisherfolkForm);
        var data = {};
        formData.forEach(function (value, key) {
            data[key] = value;
        });
        localStorage.setItem(FISHERFOLK_STORAGE_KEY, JSON.stringify(data));
        fisherfolkStatus.textContent = "Saved draft";
    }

    function loadFisherfolkInfo() {
        var stored = localStorage.getItem(FISHERFOLK_STORAGE_KEY);
        if (!stored) {
            syncAge();
            return;
        }
        try {
            var data = JSON.parse(stored);
            Object.keys(data).forEach(function (key) {
                var field = fisherfolkForm.elements[key];
                if (field) {
                    field.value = data[key];
                }
            });
            fisherfolkStatus.textContent = "Edit";
        } catch (error) {
            fisherfolkStatus.textContent = "Ready to edit";
        }
        syncAge();
    }

    // ════ DB-BACKED STORAGE ════
    var dbRecords = []; // in-memory cache from API
    var currentEditingId = null;

    async function loadFromDb() {
        try {
            var res = await fetch('/api/fisherfolk');
            dbRecords = await res.json();
        } catch (e) {
            dbRecords = [];
        }
        populateFisherfolkTable();
        populateArchiveTable();
    }

    function getFisherfolkDatabase() {
        return dbRecords;
    }

    async function saveFisherfolkToDatabase() {
        var formData = new FormData(fisherfolkForm);
        var dto = {};
        formData.forEach(function (value, key) { dto[key] = value; });
        // camelCase keys for DTO
        var payload = {
            completeName:       dto.completeName,
            address:            dto.address,
            barangay:           dto.barangay,
            birthdate:          dto.birthdate,
            age:                parseInt(dto.age) || 0,
            gender:             dto.gender,
            vesselType:         dto.vesselType,
            vesselName:         dto.vesselName,
            boatNumber:         dto.boatNumber,
            permitNumber:       dto.permitNumber,
            captureMethod:      (dto.captureMethod || "").trim(),
            contactNumber:      dto.contactNumber,
            registrationStatus: dto.registrationStatus
        };
        try {
            if (currentEditingId) {
                await fetch('/api/fisherfolk/' + currentEditingId, {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify(payload)
                });
            } else {
                await fetch('/api/fisherfolk', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify(payload)
                });
            }
            await loadFromDb(); // refresh table from DB
        } catch (e) {
            alert('Failed to save record. Please check your connection.');
        }
    }

    function populateFisherfolkTable() {
        var database = getFisherfolkDatabase();
        var searchQuery = directorySearchInput.value.toLowerCase().trim();
        fisherfolkTableBody.innerHTML = "";

        database.forEach(function (record, index) {
            if (record.registrationStatus === "Inactive") {
                return;
            }
            
            if (currentBarangayFilter !== "all" && record.barangay !== currentBarangayFilter) {
                return;
            }

            if (searchQuery) {
                var nameMatch = (record.completeName || "").toLowerCase().indexOf(searchQuery) > -1;
                var contactMatch = ((record.contactNumber || "").toLowerCase().indexOf(searchQuery) > -1);
                var regMatch = ((record.permitNumber || "").toLowerCase().indexOf(searchQuery) > -1);
                var boatMatch = ((record.boatNumber || "").toLowerCase().indexOf(searchQuery) > -1);
                var vesselMatch = ((record.vesselName || "").toLowerCase().indexOf(searchQuery) > -1);

                if (!nameMatch && !contactMatch && !regMatch && !boatMatch && !vesselMatch) {
                    return;
                }
            }

            var statusClass = "";
            var statusText = "";
            if (record.registrationStatus === "Active" || record.registrationStatus === "Licensed") {
                statusClass = "status-active";
                statusText = "Active";
            } else {
                statusClass = "status-inactive";
                statusText = "Inactive";
            }

            var row = document.createElement("tr");
            var actionButtons = window.UserRole !== "BantayDagatAdmin" ?
                    '<button class="edit-btn" type="button" data-index="' + index + '" title="Edit Record" style="margin-right: 5px;">' +
                        '<svg class="edit-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M11 5H6a2 2 0 00-2 2v11a2 2 0 002 2h11a2 2 0 002-2v-5m-1.414-9.414a2 2 0 112.828 2.828L11.828 15H9v-2.828l8.586-8.586z"></path>' +
                        '</svg>' +
                    '</button>' +
                    '<button class="delete-btn" type="button" data-index="' + index + '" title="Archive Record">' +
                        '<svg class="trash-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" />' +
                        '</svg>' +
                    '</button>' : '-';

            row.innerHTML =
                '<td class="owner-name">' + record.completeName + '</td>' +
                '<td class="barangay-cell">Barangay ' + record.barangay + '</td>' +
                '<td>' +
                    '<div class="vessel-cell">' +
                        '<svg class="vessel-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M3 18l1.5-4h15l1.5 4H3zM12 4v10M9 6l3-2 3 2" />' +
                        '</svg>' +
                        '<span>' + (record.vesselName || record.vesselType || "-") + '</span>' +
                    '</div>' +
                '</td>' +
                '<td class="reg-code-cell">' + (record.permitNumber || record.boatNumber || "-") + '</td>' +
                '<td>' +
                    '<div class="mobile-cell">' +
                        '<svg class="phone-icon" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="14" height="14">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M3 5a2 2 0 012-2h3.28a1 1 0 01.94.725l.548 2.2a1 1 0 01-.321.988l-1.305.98a10.582 10.582 0 004.872 4.872l.98-1.305a1 1 0 01.988-.321l2.2.548a1 1 0 01.725.94V19a2 2 0 01-2 2h-1C9.716 21 3 14.284 3 6V5z" />' +
                        '</svg>' +
                        '<span>' + (record.contactNumber || "-") + '</span>' +
                    '</div>' +
                '</td>' +
                '<td><span class="status-badge ' + statusClass + '">' + statusText + '</span></td>' +
                '<td style="text-align: center;">' + actionButtons + '</td>';

            row.addEventListener("click", function (event) {
                var editBtn = event.target.closest(".edit-btn");
                var deleteBtn = event.target.closest(".delete-btn");
                
                if (editBtn) {
                    var indexToEdit = parseInt(editBtn.getAttribute("data-index"));
                    editFisherfolk(indexToEdit);
                    event.stopPropagation();
                } else if (deleteBtn) {
                    var indexToArchive = parseInt(deleteBtn.getAttribute("data-index"));
                    archiveFisherfolk(indexToArchive);
                    event.stopPropagation();
                } else {
                    showFisherfolkDetail(index);
                }
            });

            fisherfolkTableBody.appendChild(row);
        });

        var activeRecordCount = document.getElementById("activeRecordCount");
        if (activeRecordCount) {
            var filteredCount = fisherfolkTableBody.children.length;
            activeRecordCount.textContent = "Showing " + filteredCount + " of " + database.length + " records";
        }
    }

    function editFisherfolk(index) {
        var database = getFisherfolkDatabase();
        var record = database[index];
        if (!record) return;

        currentEditingId = record.id;
        
        fisherfolkForm.elements["completeName"].value = record.completeName || "";
        fisherfolkForm.elements["address"].value = record.address || "";
        fisherfolkForm.elements["barangay"].value = record.barangay || "";
        fisherfolkForm.elements["birthdate"].value = record.birthdate || "";
        fisherfolkForm.elements["age"].value = record.age || "";
        fisherfolkForm.elements["gender"].value = record.gender || "";
        fisherfolkForm.elements["vesselType"].value = record.vesselType || "";
        fisherfolkForm.elements["vesselName"].value = record.vesselName || "";
        fisherfolkForm.elements["boatNumber"].value = record.boatNumber || "";
        fisherfolkForm.elements["permitNumber"].value = record.permitNumber || "";
        fisherfolkForm.elements["captureMethod"].value = record.captureMethod || "";
        fisherfolkForm.elements["contactNumber"].value = record.contactNumber || "";
        fisherfolkForm.elements["registrationStatus"].value = record.registrationStatus || "";

        var titleEl = document.querySelector("#registerFormModal h2");
        if (titleEl) titleEl.textContent = "Edit Fisherfolk Info";

        fisherfolkStatus.textContent = "Editing Mode";
        syncAge();
        registerFormModal.classList.remove("hidden");
    }

    function showFisherfolkDetail(index) {
        var database = getFisherfolkDatabase();
        var record = database[index];
        if (!record) return;

        document.getElementById("detailName").textContent = record.completeName || "-";
        document.getElementById("detailAge").textContent = record.age || "-";
        document.getElementById("detailGender").textContent = record.gender || "-";
        document.getElementById("detailAddress").textContent = record.address || "-";
        document.getElementById("detailBarangay").textContent = record.barangay || "-";
        document.getElementById("detailContact").textContent = record.contactNumber || "-";
        document.getElementById("detailBirthdate").textContent = record.birthdate || "-";
        document.getElementById("detailVesselName").textContent = record.vesselName || "-";
        document.getElementById("detailVesselType").textContent = record.vesselType || "-";
        document.getElementById("detailBoatNumber").textContent = record.boatNumber || "-";
        document.getElementById("detailPermit").textContent = record.permitNumber || "-";
        document.getElementById("detailMethod").textContent = record.captureMethod || "-";

        var statusElement = document.getElementById("detailStatus");
        statusElement.className = "detail-value status-badge";

        if (record.registrationStatus === "Active") {
            statusElement.textContent = "Licensed";
            statusElement.classList.add("status-active");
        } else if (record.registrationStatus === "For Renewal") {
            statusElement.textContent = "Pending Renewal";
            statusElement.classList.add("status-renewal");
        } else if (record.registrationStatus === "Pending Verification") {
            statusElement.textContent = "Pending Verification";
            statusElement.classList.add("status-pending");
        } else {
            statusElement.textContent = "Inactive";
            statusElement.classList.add("status-inactive");
        }

        fisherfolkDetailModal.classList.remove("hidden");
    }

    function closeFisherfolkDetail() {
        fisherfolkDetailModal.classList.add("hidden");
    }

    function getArchive() {
        var stored = localStorage.getItem(FISHERFOLK_ARCHIVE_KEY);
        if (stored) {
            try {
                return JSON.parse(stored);
            } catch (error) {
                return [];
            }
        }
        return [];
    }

    function saveArchive(archive) {
        localStorage.setItem(FISHERFOLK_ARCHIVE_KEY, JSON.stringify(archive));
    }

    async function archiveFisherfolk(index) {
        var database = getFisherfolkDatabase();
        if (index < 0 || index >= database.length) return;
        var record = database[index];

        if (!confirm("Are you sure you want to archive this fisherfolk record?")) return;

        // Change status to Inactive in DB instead of deleting
        if (record.id) {
            record.registrationStatus = "Inactive";
            try {
                await fetch('/api/fisherfolk/' + record.id, { 
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify(record)
                });
            } catch (e) { /* ignore */ }
        }

        await loadFromDb();
    }

    async function deletePermanently(recordId) {
        if (confirm("Are you sure you want to permanently delete this record? This action cannot be undone.")) {
            if (recordId) {
                try {
                    await fetch('/api/fisherfolk/' + recordId, { method: 'DELETE' });
                } catch (e) { }
            }
            await loadFromDb();
        }
    }

    function populateArchiveTable() {
        var database = getFisherfolkDatabase();
        var archive = database.filter(function(r) { return r.registrationStatus === "Inactive"; });
        
        archiveTableBody.innerHTML = "";
        if (archive.length === 0) {
            emptyArchiveState.style.display = "block";
            return;
        }

        emptyArchiveState.style.display = "none";
        archive.forEach(function (record, index) {
            var statusClass = "status-inactive";
            var statusText = "Inactive";

            var row = document.createElement("tr");
            row.innerHTML =
                '<td class="owner-name">' + record.completeName + '</td>' +
                '<td class="barangay-cell">Barangay ' + record.barangay + '</td>' +
                '<td>' +
                    '<div class="vessel-cell">' +
                        '<svg class="vessel-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M3 18l1.5-4h15l1.5 4H3zM12 4v10M9 6l3-2 3 2" />' +
                        '</svg>' +
                        '<span>' + (record.vesselName || record.vesselType || "-") + '</span>' +
                    '</div>' +
                '</td>' +
                '<td class="reg-code-cell">' + (record.permitNumber || record.boatNumber || "-") + '</td>' +
                '<td>' +
                    '<div class="mobile-cell">' +
                        '<svg class="phone-icon" fill="none" stroke="currentColor" stroke-width="2.5" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="14" height="14">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M3 5a2 2 0 012-2h3.28a1 1 0 01.94.725l.548 2.2a1 1 0 01-.321.988l-1.305.98a10.582 10.582 0 004.872 4.872l.98-1.305a1 1 0 01.988-.321l2.2.548a1 1 0 01.725.94V19a2 2 0 01-2 2h-1C9.716 21 3 14.284 3 6V5z" />' +
                        '</svg>' +
                        '<span>' + (record.contactNumber || "-") + '</span>' +
                    '</div>' +
                '</td>' +
                '<td><span class="status-badge ' + statusClass + '">' + statusText + '</span></td>' +
                '<td style="text-align: center;">' +
                    '<button class="delete-btn" type="button" data-archive-id="' + record.id + '" title="Permanently Delete">' +
                        '<svg class="trash-icon" fill="none" stroke="currentColor" stroke-width="2" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg" width="18" height="18">' +
                            '<path stroke-linecap="round" stroke-linejoin="round" d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" />' +
                        '</svg>' +
                    '</button>' +
                '</td>';

            row.addEventListener("click", function (event) {
                var deleteBtn = event.target.closest(".delete-btn");
                if (deleteBtn) {
                    var idToDelete = deleteBtn.getAttribute("data-archive-id");
                    deletePermanently(idToDelete);
                    event.stopPropagation();
                }
            });

            archiveTableBody.appendChild(row);
        });

        var archiveCountBadge = document.getElementById("archiveCountBadge");
        if (archiveCountBadge) {
            archiveCountBadge.textContent = archive.length;
        }
    }

    function showDashboard() {
        if (loginScreen) loginScreen.classList.add("hidden");
        if (dashboardShell) dashboardShell.classList.remove("hidden");
        if (loginError) loginError.textContent = "";
        loadFromDb();
    }

    function showLogin() {
        dashboardShell.classList.add("hidden");
        loginScreen.classList.remove("hidden");
        passwordInput.value = "";
        loginError.textContent = "";
        passwordInput.focus();
    }

    // Auth is removed — show dashboard and load from DB directly
    if (dashboardShell) dashboardShell.classList.remove("hidden");
    loadFromDb();

    birthdateField.addEventListener("change", function () {
        syncAge();
        fisherfolkStatus.textContent = "Unsaved changes";
    });

    fisherfolkForm.addEventListener("input", function () {
        fisherfolkStatus.textContent = "Unsaved changes";
    });

    fisherfolkForm.addEventListener("submit", async function (event) {
        event.preventDefault();
        syncAge();

        var regStatus = fisherfolkForm.elements["registrationStatus"].value;
        if (regStatus === "Inactive") {
            if (!confirm("Setting the status to Inactive will automatically move this record to the Archive. Are you sure you want to continue?")) {
                return;
            }
        }

        saveFisherfolkInfo();
        await saveFisherfolkToDatabase();
        registerFormModal.classList.add("hidden");
    });

    if (btnRegisterLocalFisherman) {
        btnRegisterLocalFisherman.addEventListener("click", function () {
            currentEditingId = null;
            var titleEl = document.querySelector("#registerFormModal h2");
            if (titleEl) titleEl.textContent = "Register Local Fisherman";

            fisherfolkForm.reset();
            fisherfolkStatus.textContent = "Ready to edit";
            syncAge();
            registerFormModal.classList.remove("hidden");
        });
    }

    var btnToggleArchiveFooter = document.getElementById("btnToggleArchiveFooter");
    var archivePanelSection = document.getElementById("archivePanelSection");
    var archiveFooterText = document.getElementById("archiveFooterText");
    var archiveFooterArrow = document.getElementById("archiveFooterArrow");

    if (btnToggleArchiveFooter && archivePanelSection) {
        btnToggleArchiveFooter.addEventListener("click", function (e) {
            e.preventDefault();
            if (archivePanelSection.style.display === "none") {
                archivePanelSection.style.display = "block";
                if (archiveFooterText) archiveFooterText.textContent = "Hide archived";
                if (archiveFooterArrow) archiveFooterArrow.innerHTML = "&uarr;";
            } else {
                archivePanelSection.style.display = "none";
                if (archiveFooterText) archiveFooterText.textContent = "View archived";
                if (archiveFooterArrow) archiveFooterArrow.innerHTML = "&rarr;";
            }
        });
    }


    function closeRegisterForm() {
        registerFormModal.classList.add("hidden");
    }

    formModalCloseButton.addEventListener("click", closeRegisterForm);
    formModalOverlay.addEventListener("click", closeRegisterForm);

    formResetButton.addEventListener("click", function () {
        fisherfolkForm.reset();
        syncAge();
    });

    modalCloseButton.addEventListener("click", closeFisherfolkDetail);
    modalOverlay.addEventListener("click", closeFisherfolkDetail);

    filterButtons.forEach(function (button) {
        button.addEventListener("click", function () {
            filterButtons.forEach(function (btn) {
                btn.classList.remove("active");
            });
            button.classList.add("active");
            currentBarangayFilter = button.getAttribute("data-filter");
            populateFisherfolkTable();
        });
    });

    directorySearchInput.addEventListener("input", function () {
        populateFisherfolkTable();
    });

    displayCurrentDate();
    loadFisherfolkInfo();
}());
```

### wwwroot/js/overview-sync.js (123 lines)

```javascript
function displayCurrentDate() {
  const today = new Date();
  const options = { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' };
  const el = document.getElementById("currentDateDisplay");
  if (el) {
    el.textContent = today.toLocaleDateString('en-US', options);
  }
}
(function(){
  function escapeHtml(s){return String(s||"").replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;').replace(/'/g,'&#39;');}

  function fmtDate(s) {
    if (!s) return '';
    var d = new Date(s);
    if (isNaN(d.getTime())) return s;
    return d.toLocaleDateString('en-PH', { month: 'short', day: 'numeric' }) + ' ' + 
           d.toLocaleTimeString('en-PH', { hour: '2-digit', minute: '2-digit' });
  }

  async function renderStats() {


    // 2. Incident Reports (Community Reports)
    var reportsEl = document.getElementById("stat-reports");
    var reportsSubEl = document.getElementById("stat-reports-sub");
    if (reportsEl) {
      try {
        var res = await fetch('/api/feedback');
        var itemsR = res.ok ? await res.json() : [];
        reportsEl.textContent = itemsR.length.toLocaleString();
        if (reportsSubEl) {
          var newCount = itemsR.filter(function(x) { return x.status && x.status.toLowerCase() === 'new'; }).length;
          var resCount = itemsR.filter(function(x) { return x.status && (x.status.toLowerCase() === 'resolved' || x.status.toLowerCase() === 'archived'); }).length;
          reportsSubEl.textContent = newCount + " New, " + resCount + " Resolved";
          if (newCount > 0) {
            reportsSubEl.className = "stat-subtext negative";
          } else {
            reportsSubEl.className = "stat-subtext positive";
          }
        }
      } catch (e) {
        console.error("Error loading community reports for stats", e);
      }
    }


  }

  async function renderAnnouncements(){
    var el = document.querySelector('.announcement-list');
    if(!el) return;
    try {
      var res = await fetch('/api/announcementapi/history');
      var items = res.ok ? await res.json() : [];
      if(!items.length){
        el.innerHTML = '<div class="list-item"><div><p class="item-title">No announcements</p></div></div>';
        return;
      }
      items.sort(function(a,b){ return new Date(b.createdAt) - new Date(a.createdAt); });
      el.innerHTML = items.slice(0,4).map(function(it){
        var dateText = it.createdAt ? fmtDate(it.createdAt) : '';
        return '<div class="list-item">'+
          '<span class="list-dot blue"></span>'+
          '<div>'+
          '<p class="item-title">'+ escapeHtml(it.message) +'</p>'+
          '<p class="item-meta">'+ escapeHtml((it.deliveredCount || 0) + ' delivered') + ' &middot; ' + escapeHtml(dateText) + '</p>'+
          '</div>'+
          '</div>';
      }).join('\n');
    } catch(e) {
      console.error("Error loading announcements", e);
    }
  }

  async function renderFeedback(){
    var el = document.querySelector('.report-list');
    if(!el) return;
    try {
      var res = await fetch('/api/feedback');
      var items = res.ok ? await res.json() : [];
      if(!items.length){
        el.innerHTML = '<div class="list-item"><div><p class="item-title">No reports</p></div></div>';
        return;
      }
      items.sort(function(a,b){ return new Date(b.time||0) - new Date(a.time||0); });
      el.innerHTML = items.slice(0,4).map(function(it){
        var dateText = it.time ? fmtDate(it.time) : '';
        var dotClass = 'blue';
        if(it.priority==='High') dotClass='red';
        else if(it.priority==='Normal') dotClass='amber';
        
        var cleanPlace = it.flaggedPlace || '';
        if (cleanPlace) {
            var p = cleanPlace.toLowerCase();
            if (p.includes("sulangan")) cleanPlace = "Sulangan";
            else if (p.includes("patao")) cleanPlace = "Patao";
            else if (p.includes("guiwanon")) cleanPlace = "Guiwanon";
        }

        return '<div class="list-item">'+
          '<span class="list-dot '+dotClass+'"></span>'+
          '<div>'+
          '<p class="item-title">'+ escapeHtml(it.msg||it.subject||'Report') +'</p>'+
          '<p class="item-meta">'+ escapeHtml((it.contact? it.contact : '') + (cleanPlace? ' A '+cleanPlace : '')) + ' &middot; ' + escapeHtml(dateText) + '</p>'+
          '</div>'+
          '</div>';
      }).join('\n');
    } catch (e) {
      console.error("Error loading feedback list", e);
    }
  }

  document.addEventListener('DOMContentLoaded', function(){
    displayCurrentDate();
    renderStats();
    renderAnnouncements();
    renderFeedback();
    setInterval(renderStats, 30000);
    setInterval(renderAnnouncements, 30000);
    setInterval(renderFeedback, 30000);
  });
})();
```

### wwwroot/js/site.js (5 lines)

```javascript
// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.
```

## 9. Stylesheets (SCSS)

### style.scss (8 lines)

```scss
@import "scss/variables";
@import "scss/header";
@import "scss/overview";
@import "scss/fisherfolk-info";
@import "scss/feedback";
@import "scss/announcement";
@import "scss/usermanagement";
```

### scss/_announcement.scss (663 lines)

```scss
.announcement-container-grid {
    display: grid;
    grid-template-columns: 280px 1fr;
    gap: 32px;
    align-items: start;
    margin-bottom: 48px;
}
/* Dynamic Stats Badge in topbar */
.stat-badge {
    background-color: $accent-orange-light;
    color: $accent-orange;
    font-size: 0.85rem;
    font-weight: 700;
    padding: 8px 16px;
    border-radius: 20px;
    display: flex;
    align-items: center;
    gap: 6px;

    &::before {
        content: "";
        display: inline-block;
        width: 6px;
        height: 6px;
        background-color: $accent-orange;
        border-radius: 50%;
    }
}
@media (max-width: 1024px) {
    .announcement-container-grid {
        grid-template-columns: 1fr;
    }
}

.system-scope-sidebar {
    background-color: #ffffff;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    padding: 24px;
    box-shadow: $shadow-sm;
}

.scope-title-header {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: 0.9rem;
    font-weight: 700;
    color: #0f172a;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    padding-bottom: 12px;
    border-bottom: 1px solid $border-color;
    margin-bottom: 20px;

    svg {
        color: $primary;
    }
}

.scope-item-group {
    display: flex;
    flex-direction: column;
    gap: 16px;
}

.scope-card {
    background-color: $bg-main;
    border: 1px solid $border-color;
    border-radius: $radius-sm;
    padding: 14px;
    transition: $transition;

    &:hover {
        border-color: #cbd5e1;
        transform: translateY(-1px);
    }
}

.scope-card-title {
    font-size: 0.95rem;
    font-weight: 600;
    color: #1e293b;
    margin-bottom: 6px;
}

.scope-card-copy {
    font-size: 0.85rem;
    color: $text-muted;
    line-height: 1.5;
}

.compose-form-panel {
    background-color: #ffffff;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    padding: 28px;
    box-shadow: $shadow-sm;
}

.compose-header {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: 1.1rem;
    font-weight: 700;
    color: #0f172a;
    margin-bottom: 24px;
}

.compose-sparkle-icon {
    color: $primary;
}

.announcement-form-grid {
    display: flex;
    flex-direction: column;
    gap: 20px;
}

.form-grid-2col {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 20px;
}

@media (max-width: 768px) {
    .form-grid-2col {
        grid-template-columns: 1fr;
    }
}

.form-field-wrapper {
    display: flex;
    flex-direction: column;
    gap: 6px;
}

.form-span-full {
    grid-column: span 2;
}

@media (max-width: 768px) {
    .form-span-full {
        grid-column: span 1;
    }
}

.form-label-with-icon {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    font-size: 0.9rem;
    font-weight: 600;
    color: #1e293b;
}

.form-label-with-icon svg {
    color: $text-muted;
    width: 14px;
    height: 14px;
}

.form-input-styled {
    width: 100%;
    padding: 10px 14px;
    border-radius: $radius-sm;
    border:1px solid #383d44;
    font-size: 0.95rem;
    background-color: #ffffff;
    color: $text-main;
    font-family: inherit;
    transition: $transition;
}

select.form-input-styled {
    appearance: none;
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='%2364748b'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M19 9l-7 7-7-7'/%3E%3C/svg%3E");
    background-repeat: no-repeat;
    background-position: right 14px center;
    background-size: 16px;
    padding-right: 40px;
}

.form-input-styled::placeholder,
.form-textarea-styled::placeholder {
    color: $text-muted;
    opacity: 0.7;
}

.form-input-styled:focus,
.form-textarea-styled:focus {
    outline: none;
    border-color: $primary;
    box-shadow: 0 0 0 3px rgba(0, 122, 120, 0.1);
}

.form-textarea-styled {
    width: 100%;
    min-height: 100px;
    padding: 12px 14px;
    border-radius: $radius-sm;
    border: 1px solid $border-color;
    font-size: 0.95rem;
    background-color: #ffffff;
    color: $text-main;
    font-family: inherit;
    resize: vertical;
    transition: $transition;
}

.override-collapsible {
    max-height: 0;
    overflow: hidden;
    transition: max-height 0.25s cubic-bezier(0.4, 0, 0.2, 1), opacity 0.2s ease-out;
    opacity: 0;

    &.open {
        max-height: 160px;
        opacity: 1;
    }
}

.preview-card {
    background-color: #f0fdf4;
    border: 1px dashed #bbf7d0;
    border-radius: 10px;
    padding: 18px 20px;
    box-shadow: inset 0 1px 2px rgba(0, 0, 0, 0.01);
}

.preview-title {
    font-size: 0.8rem;
    font-weight: 700;
    color: #15803d;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    margin-bottom: 6px;
}

.preview-body {
    font-size: 0.9rem;
    line-height: 1.6;
    color: #1e293b;
}

.compose-actions {
    display: flex;
    align-items: center;
    gap: 12px;
    border-top: 1px solid $border-color;
    padding-top: 20px;
}

.action-left-group {
    margin-right: auto;
}

.btn-circle {
    width: 38px;
    height: 38px;
    border-radius: 50%;
    border: 1px solid $border-color;
    background-color: #ffffff;
    color: $text-muted;
    display: flex;
    align-items: center;
    justify-content: center;
    cursor: pointer;
    transition: $transition;

    &:hover {
        border-color: #cbd5e1;
        color: $text-main;
        background-color: $bg-main;
    }

    svg {
        transition: transform 0.25s ease;
    }

    &.rotated svg {
        transform: rotate(180deg);
    }
}

.btn-outline {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 10px 18px;
    border-radius: $radius-sm;
    border: 1px solid $border-color;
    background-color: #ffffff;
    color: #334155;
    font-size: 0.95rem;
    font-weight: 600;
    cursor: pointer;
    transition: $transition;
    box-shadow: $shadow-sm;

    &:hover {
        border-color: #cbd5e1;
        background-color: $bg-main;
        color: $text-main;
    }
}

.btn-submit-orange {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 10px 22px;
    border-radius: $radius-sm;
    border: none;
    background: linear-gradient(135deg, $accent-orange, #ff8242);
    color: #ffffff;
    font-size: 0.95rem;
    font-weight: 600;
    cursor: pointer;
    transition: $transition;
    box-shadow: 0 2px 4px rgba(234, 88, 12, 0.15);

    &:hover {
        background: linear-gradient(135deg, #ff9a5c, #ff8a4c);
        box-shadow: 0 4px 8px rgba(234, 88, 12, 0.25);
    }
}

.log-header-section {
    display: flex;
    justify-content: space-between;
    align-items: flex-end;
    margin-bottom: 24px;
    border-top: 1px solid $border-color;
    padding-top: 40px;
}

@media (max-width: 768px) {
    .log-header-section {
        flex-direction: column;
        align-items: stretch;
        gap: 16px;
    }
}

.log-title-area h3 {
    font-size: 1.25rem;
    font-weight: 700;
    color: #0f172a;
    margin-bottom: 4px;
    display: flex;
    align-items: center;
    gap: 8px;

    svg {
        color: $primary;
    }
}

.log-subtitle {
    font-size: 0.85rem;
    color: $text-muted;
}

.log-actions {
    display: flex;
    gap: 10px;
}

@media (max-width: 768px) {
    .log-actions {
        flex-wrap: wrap;
    }
}

.log-tabs-panel {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-bottom: 24px;
    border-bottom: 1px solid $border-color;
    padding-bottom: 16px;
}

.tab-button {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 8px 16px;
    border-radius: $radius-sm;
    border: 1px solid $border-color;
    background-color: #ffffff;
    color: #334155;
    font-size: 0.85rem;
    font-weight: 600;
    cursor: pointer;
    transition: $transition;
    box-shadow: $shadow-sm;

    &:hover {
        border-color: #cbd5e1;
        background-color: $bg-main;
        color: $text-main;
    }

    &.active {
        background-color: $primary;
        border-color: $primary;
        color: #ffffff;
        box-shadow: 0 2px 4px rgba(0, 122, 120, 0.15);
    }
}

.tab-count {
    font-size: 0.75rem;
    font-weight: 700;
    padding: 2px 6px;
    border-radius: 999px;
    background-color: rgba(15, 23, 42, 0.06);
    color: $text-muted;
}

.tab-button.active .tab-count {
    background-color: rgba(255, 255, 255, 0.2);
    color: #ffffff;
}

.log-list {
    display: flex;
    flex-direction: column;
    gap: 20px;
}

.log-card {
    background-color: #ffffff;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    padding: 20px 24px;
    box-shadow: $shadow-sm;
    display: flex;
    flex-direction: column;
    gap: 16px;
    transition: $transition;

    &:hover {
        box-shadow: $shadow-md;
        border-color: #cbd5e1;
    }
}

.log-card-header {
    display: flex;
    justify-content: space-between;
    align-items: flex-start;
}

.log-card-title-group {
    display: flex;
    align-items: center;
    gap: 10px;
}

.log-card-title {
    font-size: 1rem;
    font-weight: 700;
    color: #0f172a;
}

.log-card-badge {
    font-size: 0.75rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    color: $text-muted;
    background-color: $bg-main;
    padding: 2px 8px;
    border-radius: 4px;
    border: 1px solid $border-color;
}

.log-card-status {
    font-size: 0.8rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    padding: 4px 10px;
    border-radius: 6px;
}

.log-card-status.delivered {
    background-color: #dcfce7;
    color: #15803d;
}

.log-card-status.processing {
    background-color: #fef3c7;
    color: #92400e;
    animation: pulseGlow 1.5s infinite;
}

.log-card-status.archived {
    background-color: #f1f5f9;
    color: #475569;
}

@keyframes pulseGlow {
    0% { opacity: 1; }
    50% { opacity: 0.65; }
    100% { opacity: 1; }
}

.log-card-body {
    display: flex;
    flex-direction: column;
    gap: 12px;
}

.log-detail-row {
    display: flex;
    font-size: 0.85rem;
    gap: 8px;
}

.log-detail-label {
    font-weight: 600;
    color: $text-muted;
    min-width: 84px;
}

.log-detail-value {
    color: $text-main;
    font-weight: 500;
}

.log-message-box-wrapper {
    background-color: $bg-main;
    border: 1px solid $border-color;
    border-radius: $radius-sm;
    padding: 12px 16px;
    display: flex;
    flex-direction: column;
    gap: 8px;
}

.log-message-box-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
}

.log-message-box-header .log-detail-label {
    font-size: 0.75rem;
    text-transform: uppercase;
    letter-spacing: 0.5px;
}

.log-message-box {
    font-size: 0.85rem;
    color: #1e293b;
    line-height: 1.5;
    word-break: break-word;
}

.btn-copy-small {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    background-color: #ffffff;
    border: 1px solid $border-color;
    border-radius: 4px;
    padding: 4px 8px;
    font-size: 0.75rem;
    font-weight: 600;
    color: $text-muted;
    cursor: pointer;
    transition: $transition;

    &:hover {
        border-color: #cbd5e1;
        color: $text-main;
    }
}

.log-card-footer {
    display: flex;
    justify-content: space-between;
    align-items: center;
    border-top: 1px dashed $border-color;
    padding-top: 14px;
    margin-top: 4px;
}

.log-meta-text {
    font-size: 0.8rem;
    color: $text-muted;
}

.log-card-actions {
    display: flex;
    gap: 8px;
}

.btn-text-action {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    background: none;
    border: none;
    padding: 4px 8px;
    border-radius: 4px;
    font-size: 0.85rem;
    font-weight: 600;
    color: $text-muted;
    cursor: pointer;
    transition: $transition;

    &:hover {
        background-color: $bg-main;
        color: $text-main;
    }
}

.btn-text-action.delete-action {
    color: $text-muted;

    &:hover {
        background-color: rgba(239, 68, 68, 0.08);
        color: #dc2626;
    }
}

.empty-log-state {
    text-align: center;
    padding: 40px;
    background-color: #ffffff;
    border-radius: $radius-md;
    border: 1px dashed $border-color;
    color: $text-muted;
    font-size: 0.9rem;
}

@media print {
    .sidebar,
    .topbar,
    .announcement-container-grid,
    .log-header-section .log-actions,
    .log-tabs-panel,
    .btn-text-action,
    .btn-copy-small {
        display: none !important;
    }
    .main-content {
        width: 100% !important;
        padding: 0 !important;
        margin: 0 !important;
    }
    .log-card {
        box-shadow: none !important;
        border: 1px solid #000000 !important;
        page-break-inside: avoid;
    }
}
```

### scss/_feedback.scss (860 lines)

```scss
/* Feedback specific styles extending the unified fisherfolk-info design */

@import url('https://fonts.googleapis.com/css2?family=Inter:wght@300;400;500;600;700&family=Outfit:wght@400;500;600;700&display=swap');

/* Reuse the same design variables from fisherfolk-info.scss */
$primary: #007a78;
$primary-hover: #006664;
$accent-red: #dc2626;
$accent-red-light: #fee2e2;
$accent-green: #15803d;
$bg-main: #f8fafc;
$bg-card: #ffffff;
$border-color: #e2e8f0;
$text-main: #1e293b;
$text-muted: #64748b;
$radius-sm: 8px;
$radius-md: 12px;
$radius-lg: 16px;
$shadow-sm: 0 1px 2px 0 rgba(0, 0, 0, 0.05);
$shadow-md: 0 4px 6px -1px rgba(0, 0, 0, 0.05), 0 2px 4px -1px rgba(0, 0, 0, 0.02);
$transition: all 0.2s cubic-bezier(0.4, 0, 0.2, 1);

/* Stat row */
.stat-row {
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 12px;
    margin-bottom: 24px;
}

@media (max-width: 768px) {
    .stat-row {
        grid-template-columns: repeat(2, 1fr);
    }
}

.stat {
    background: $bg-card;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    padding: 14px 16px;
    display: flex;
    align-items: center;
    justify-content: space-between;
    box-shadow: $shadow-sm;
    transition: box-shadow $transition;
    flex-direction: column;
    align-items: flex-start;

    &:hover {
        box-shadow: $shadow-md;
    }
}

.stat-n {
    font-size: 1.5rem;
    font-weight: 700;
    line-height: 1;
}

.stat-l {
    font-size: 0.7rem;
    color: $text-muted;
    margin-top: 3px;
    font-weight: 500;
    text-transform: uppercase;
    letter-spacing: 0.05em;
}

.stat-icon {
    width: 34px;
    height: 34px;
    border-radius: $radius-sm;
    display: flex;
    align-items: center;
    justify-content: center;
    flex-shrink: 0;
}

.si-teal {
    background: #f0fdfa;
    color: $primary;
}

/* Filter bar */
.filter-bar {
    background: $bg-card;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    padding: 10px 14px;
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 20px;
    box-shadow: $shadow-sm;
    flex-wrap: wrap;
}

.filter-label {
    font-size: 0.68rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.08em;
    color: $text-muted;
    white-space: nowrap;
}

/* Table panel */
.table-panel {
    background: $bg-card;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    box-shadow: $shadow-sm;
    overflow: hidden;
}

.table-head {
    padding: 11px 16px;
    border-bottom: 1px solid $border-color;
    display: flex;
    align-items: center;
    justify-content: space-between;
}

.table-head-left {
    display: flex;
    align-items: center;
    gap: 10px;
}

.table-head h3 {
    font-size: 0.82rem;
    font-weight: 700;
    color: $text-main;
}

.record-count {
    font-size: 0.72rem;
    color: $text-muted;
}

table {
    width: 100%;
    border-collapse: collapse;
}

thead tr {
    background: $bg-main;
    border-bottom: 1px solid $border-color;
}

th {
    padding: 9px 14px;
    text-align: left;
    font-size: 0.68rem;
    font-weight: 600;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: $text-muted;
    white-space: nowrap;
    user-select: none;
    cursor: pointer;
}

th:hover {
    color: $text-main;
}

tbody tr {
    border-bottom: 1px solid $border-color;
    transition: background $transition;
    cursor: pointer;
}

tbody tr:last-child {
    border-bottom: none;
}

tbody tr:hover {
    background: #f8fffe;
}

td {
    padding: 10px 14px;
    font-size: 0.82rem;
    color: $text-main;
    vertical-align: middle;
}

/* Category badges */
.cat-badge {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    padding: 2px 8px;
    border-radius: 999px;
    font-size: 0.66rem;
    font-weight: 700;
    letter-spacing: 0.04em;
    text-transform: uppercase;
    white-space: nowrap;
    border: 1px solid;
}

.cat-sos {
    background: #fef2f2;
    color: #991b1b;
    border-color: #fca5a5;
}

.cat-inc {
    background: #fffbeb;
    color: #92400e;
    border-color: #fcd34d;
}

.cat-cmp {
    background: #eff6ff;
    color: #1e40af;
    border-color: #93c5fd;
}

.cat-inf {
    background: #f3f4f6;
    color: #374151;
    border-color: #d1d5db;
}

/* Status dots */
.status-dot {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    font-size: 0.75rem;
    font-weight: 500;
    color: $text-muted;
}

.dot {
    width: 7px;
    height: 7px;
    border-radius: 50%;
    flex-shrink: 0;
}

.dot-new {
    background: #ef4444;
}

.dot-review {
    background: #f59e0b;
}

.dot-resolved {
    background: $primary;
}

/* Sender info */
.sender-name {
    font-weight: 600;
    color: $text-main;
    font-size: 0.82rem;
}

.sender-sub {
    font-size: 0.72rem;
    color: $text-muted;
    margin-top: 1px;
}

.msg-preview {
    color: $text-muted;
    font-size: 0.78rem;
    max-width: 280px;
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
}

/* Empty state */
.empty-state {
    padding: 48px 24px;
    text-align: center;
    color: $text-muted;
}

/* Pagination */
.pagination {
    padding: 10px 16px;
    border-top: 1px solid $border-color;
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 0.75rem;
    color: $text-muted;
}

.pg-btns {
    display: flex;
    gap: 4px;
    align-items: center;
}

.pg-btn {
    border: 1px solid #cbd5e1;
    background: $bg-card;
    color: $text-muted;
    font-size: 0.75rem;
    padding: 4px 10px;
    border-radius: $radius-sm;
    cursor: pointer;
    transition: all $transition;
    font-family: inherit;
}

.pg-btn:hover:not(:disabled) {
    border-color: $primary;
    color: $primary;
}

.pg-btn:disabled {
    opacity: 0.4;
    cursor: default;
}

.pg-btn.cur {
    background: $primary;
    color: #fff;
    border-color: $primary;
}

/* Detail view */
.detail-topbar {
    background: $bg-card;
    border-bottom: 1px solid $border-color;
    padding: 0 24px;
    height: 52px;
    display: flex;
    align-items: center;
    gap: 12px;
}

.btn-back {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    border: 1px solid #cbd5e1;
    background: $bg-card;
    color: $text-muted;
    font-size: 0.78rem;
    font-weight: 600;
    padding: 5px 12px;
    border-radius: $radius-sm;
    cursor: pointer;
    transition: all $transition;
    font-family: inherit;
}

.btn-back:hover {
    border-color: $primary;
    color: $primary;
    background: #f0fdfa;
}

/* Blotter Modal */
.overlay {
    position: fixed;
    inset: 0;
    background: rgba(15, 23, 42, 0.45);
    backdrop-filter: blur(4px);
    z-index: 100;
    display: flex;
    align-items: center;
    justify-content: center;
    padding: 24px;
    opacity: 0;
    pointer-events: none;
    transition: opacity $transition;
}

.overlay.open {
    opacity: 1;
    pointer-events: all;
}

.blotter-modal-card {
    background: $bg-card;
    border-radius: $radius-md;
    box-shadow: $shadow-md;
    max-width: 660px;
    width: 100%;
    max-height: 90vh;
    overflow-y: auto;
    transform: translateY(12px);
    transition: transform $transition;
}

.overlay.open .blotter-modal-card {
    transform: translateY(0);
}

#detailModal .modal-content {
    max-width: 660px;
}

.btn-view {
    border: 1px solid #cbd5e1;
    background: $bg-card;
    color: $primary;
    font-size: 0.75rem;
    font-weight: 600;
    padding: 5px 12px;
    margin-right: 15px;
    border-radius: $radius-sm;
    cursor: pointer;
    transition: all $transition;
    white-space: nowrap;
    display: inline-flex;
    align-items: center;
    gap: 4px;
}

.btn-view:hover {
    background: $primary;
    color: #fff;
    border-color: $primary;
}

/* Info grid */
.info-grid {
    display: grid;
    grid-template-columns: 1fr 1fr 1fr;
    gap: 10px;
    margin-bottom: 18px;
}

.info-card {
    background: $bg-main;
    border: 1px solid $border-color;
    border-radius: $radius-sm;
    padding: 11px 14px;
}

.info-l {
    font-size: 0.66rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: $text-muted;
    margin-bottom: 4px;
}

.info-v {
    font-size: 0.85rem;
    font-weight: 600;
    color: $text-main;
}

/* Narrative section */
.section-label {
    font-size: 0.66rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.07em;
    color: $text-muted;
    margin-bottom: 8px;
}

.msg-block {
    border: 1px solid #cbd5e1;
    border-radius: $radius-sm;
    padding: 14px 16px;
    font-size: 0.88rem;
    line-height: 1.7;
    color: $text-main;
    background: $bg-main;
    margin-bottom: 18px;
}

.action-bar {
    display: flex;
    gap: 8px;
    flex-wrap: wrap;
}

/* Blotter styles */
.blotter {
    padding: 24px 32px;
    background: #ffffff;
    border-radius: $radius-md;
    color: $text-main;
    font-family: 'Inter', sans-serif;
    display: flex;
    flex-direction: column;
    min-height: 700px;
    box-sizing: border-box;
}

.blotter-gov {
    text-align: center;
    margin-bottom: 24px;
    border-bottom: 2px double $border-color;
    padding-bottom: 16px;
    
    .lgu {
        font-size: 0.72rem;
        text-transform: uppercase;
        font-weight: 600;
        color: $text-muted;
        letter-spacing: 0.08em;
    }
    
    .dept {
        font-size: 0.8rem;
        font-weight: 700;
        color: $text-main;
        text-transform: uppercase;
        letter-spacing: 0.05em;
        margin-top: 4px;
    }
    
    h2 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.35rem;
        font-weight: 800;
        color: $primary;
        margin-top: 10px;
        margin-bottom: 0;
        text-transform: uppercase;
        letter-spacing: 0.08em;
    }
}

.blotter-row {
    display: grid;
    grid-template-columns: 1fr 1fr 1fr;
    gap: 16px;
    margin-bottom: 14px;
}

.blotter-row-2 { grid-template-columns: 1fr 1fr; }

.b-field label {
    display: block;
    font-size: 0.62rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.07em;
    color: $text-muted;
    margin-bottom: 3px;
}

.b-field .val {
    font-size: 0.83rem;
    font-weight: 600;
    border-bottom: 1.5px solid $border-color;
    padding-bottom: 4px;
    min-height: 20px;
}

.blotter-sec {
    font-size: 0.65rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.08em;
    color: $primary;
    border-bottom: 1px solid $border-color;
    padding-bottom: 4px;
    margin: 20px 0 12px;
}

.narrative {
    border: 1px solid $border-color;
    border-radius: $radius-sm;
    padding: 12px 14px;
    font-size: 0.85rem;
    line-height: 1.7;
    color: $text-main;
    min-height: 72px;
    margin-bottom: 4px;
    background: $bg-main;
}

.sig-grid {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 48px;
    margin-top: auto;
    padding-top: 24px;
}

.sig-block { text-align: center; }

.sig-line {
    border-top: 1.5px solid $text-main;
    padding-top: 6px;
    font-size: 0.72rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.05em;
    color: $text-muted;
}

.sig-sub { font-size: 0.65rem; color: $text-muted; margin-top: 2px; }

/* Modal Header and Footer */
.modal-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 16px 24px;
    border-bottom: 1px solid $border-color;
    
    h3 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.1rem;
        font-weight: 700;
        color: $text-main;
        margin: 0;
    }
}

.modal-foot {
    display: flex;
    align-items: center;
    justify-content: flex-end;
    gap: 12px;
    padding: 16px 24px;
    border-top: 1px solid $border-color;
    background: $bg-main;
}

.btn-close {
    background: none;
    border: none;
    font-size: 1.25rem;
    color: $text-muted;
    cursor: pointer;
    transition: color $transition;
    padding: 4px;
    display: flex;
    align-items: center;
    justify-content: center;
    border-radius: 50%;
    width: 28px;
    height: 28px;
    
    &:hover {
        color: $text-main;
        background-color: rgba(15, 23, 42, 0.05);
    }
}

/* Responsive */
@media (max-width: 768px) {
    .stat-row {
        grid-template-columns: repeat(2, 1fr);
    }
}

/* Print Styles for Blotter Form (8.5" x 13" Long Bond Paper / Folio size) */
@media print {
    /* Hide layout elements */
    header,
    footer,
    .sidebar,
    .topbar,
    .stat-row,
    .filters-search-panel,
    .database-container,
    .modal:not(.blotterOverlay-modal) {
        display: none !important;
    }

    /* Reset core layout containers to print flat */
    body, 
    main.container, 
    #dashboardShell, 
    .main-content {
        display: block !important;
        margin: 0 !important;
        padding: 0 !important;
        width: 100% !important;
        max-width: 100% !important;
        background: #ffffff !important;
        box-shadow: none !important;
        border: none !important;
    }

    /* Hide other content under main-content except the blotter overlay */
    .main-content > *:not(#blotterOverlay) {
        display: none !important;
    }

    /* Adjust the overlay for print layout */
    #blotterOverlay {
        display: block !important;
        position: absolute !important;
        inset: 0 !important;
        background: #ffffff !important;
        padding: 0 !important;
        margin: 0 !important;
        opacity: 1 !important;
        pointer-events: auto !important;
        width: 100% !important;
        height: auto !important;
    }

    #blotterOverlay .blotter-modal-card {
        display: block !important;
        position: relative !important;
        width: 100% !important;
        max-width: 100% !important;
        max-height: none !important;
        margin: 0 !important;
        padding: 0 !important;
        border: none !important;
        box-shadow: none !important;
        background: #ffffff !important;
        overflow: visible !important;
        transform: none !important;
    }

    /* Hide non-printable modal header/footer buttons */
    #blotterOverlay .modal-head,
    #blotterOverlay .modal-foot {
        display: none !important;
    }

    .blotter {
        padding: 0 !important;
        margin: 0 !important;
        background: #ffffff !important;
        color: #000000 !important;
        display: flex !important;
        flex-direction: column !important;
        min-height: 11.2in !important;
        box-sizing: border-box !important;
    }

    /* Configure 8.5in x 13in size portrait */
    @page {
        size: 8.5in 13in;
        margin: 0.5in 0.4in;
    }

    /* Official Blotter Heading */
    .blotter-gov {
        text-align: center;
        margin-bottom: 16px;
        border-bottom: 2px double #000000 !important;
        padding-bottom: 12px;
        
        .lgu {
            font-size: 11px !important;
            text-transform: uppercase;
            font-weight: 600;
            color: #444444 !important;
            letter-spacing: 0.05em;
        }
        
        .dept {
            font-size: 12px !important;
            font-weight: 700;
            color: #000000 !important;
            margin-top: 3px;
            text-transform: uppercase;
        }
        
        h2 {
            font-size: 18px !important;
            font-weight: 800;
            color: #000000 !important;
            margin: 8px 0 0 0 !important;
            text-transform: uppercase;
            letter-spacing: 0.05em;
        }
    }

    /* Blotter sections */
    .blotter-sec {
        font-size: 11px !important;
        font-weight: 700;
        text-transform: uppercase;
        letter-spacing: 0.05em;
        color: #000000 !important;
        border-bottom: 1px solid #000000 !important;
        padding-bottom: 3px;
        margin: 14px 0 8px !important;
    }

    /* Fields grid */
    .blotter-row {
        display: grid !important;
        grid-template-columns: 1fr 1fr 1fr !important;
        gap: 16px !important;
        margin-bottom: 8px !important;
    }

    .blotter-row-2 {
        grid-template-columns: 1fr 1fr !important;
    }

    .b-field label {
        font-size: 9px !important;
        color: #444444 !important;
        margin-bottom: 2px !important;
    }

    .b-field .val {
        font-size: 13px !important;
        color: #000000 !important;
        border-bottom: 1px solid #000000 !important;
        padding-bottom: 2px !important;
        min-height: 18px !important;
    }

    /* Narrative blocks (make compact so they fit on one page) */
    .narrative {
        border: 1px solid #000000 !important;
        border-radius: 4px !important;
        padding: 8px 10px !important;
        font-size: 12px !important;
        line-height: 1.4 !important;
        color: #000000 !important;
        min-height: 70px !important;
        max-height: 110px !important;
        overflow: hidden !important;
        margin-bottom: 6px !important;
        background: #ffffff !important;
        word-wrap: break-word;
    }

    /* Signatures layout */
    .sig-grid {
        display: grid !important;
        grid-template-columns: 1fr 1fr !important;
        gap: 60px !important;
        margin-top: auto !important;
        padding-top: 20px !important;
        page-break-inside: avoid;
    }

    .sig-block {
        text-align: center !important;
    }

    .sig-line {
        border-top: 1px solid #000000 !important;
        padding-top: 4px !important;
        font-size: 11px !important;
        color: #000000 !important;
        font-weight: 700 !important;
    }

    .sig-sub {
        font-size: 9px !important;
        color: #444444 !important;
    }
}
```

### scss/_fisherfolk-info.scss (1083 lines)

```scss
@import url('https://fonts.googleapis.com/css2?family=Inter:wght@300;400;500;600;700&family=Outfit:wght@400;500;600;700&display=swap');

$primary: #007a78;
$primary-hover: #006664;
$primary-light: #e6f4f4;
$bg-main: #f8fafc;
$bg-card: #ffffff;
$border-color: #e2e8f0;
$text-main: #1e293b;
$text-muted: #64748b;
$sidebar-bg: #0f172a;
$sidebar-text: #94a3b8;
$sidebar-active: #ffffff;
$sidebar-active-bg: #1e293b;
$accent-orange: #ea580c;
$accent-orange-light: #ffedd5;
$accent-red: #dc2626;
$accent-red-light: #fee2e2;
$accent-green: #15803d;
$accent-green-light: #dcfce7;
$accent-yellow: #b45309;
$accent-yellow-light: #fef3c7;
$radius-lg: 16px;
$radius-md: 12px;
$radius-sm: 8px;
$shadow-sm: 0 1px 2px 0 rgba(0, 0, 0, 0.05);
$shadow-md: 0 4px 6px -1px rgba(0, 0, 0, 0.05), 0 2px 4px -1px rgba(0, 0, 0, 0.02);
$shadow-lg: 0 10px 15px -3px rgba(0, 0, 0, 0.05), 0 4px 6px -4px rgba(0, 0, 0, 0.03);
$transition: all 0.2s cubic-bezier(0.4, 0, 0.2, 1);

* {
    box-sizing: border-box;
    margin: 0;
    padding: 0;
}

body {
    font-family: 'Inter', sans-serif;
    background-color: $bg-main;
    color: $text-main;
    min-height: 100vh;
    line-height: 1.5;
}

/* Dashboard Shell Layout */
.dashboard-shell {
    display: flex;
    min-height: 100vh;
    position: relative;

    &.hidden {
        display: none;
    }
}

/* Login Screen Styling */
.login-screen {
    position: fixed;
    top: 0;
    left: 0;
    width: 100%;
    height: 100%;
    background-color: $bg-main;
    display: flex;
    align-items: center;
    justify-content: center;
    z-index: 2000;
    padding: 20px;

    &.hidden {
        display: none;
    }
}

.login-card {
    background-color: $bg-card;
    border: 1px solid $border-color;
    border-radius: $radius-lg;
    box-shadow: $shadow-lg;
    width: 100%;
    max-width: 440px;
    padding: 40px;
    text-align: center;

    .brand {
        margin-bottom: 28px;
        h1 {
            color: $primary;
            font-size: 1.8rem;
        }
    }

    h2 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.4rem;
        font-weight: 700;
        color: #0f172a;
        margin-bottom: 8px;
    }

    .field-group {
        text-align: left;
        margin-bottom: 20px;
    }
}

.login-subtitle {
    font-size: 0.9rem;
    color: $text-muted;
    margin-bottom: 24px;
}

.login-error {
    color: $accent-red;
    font-size: 0.85rem;
    margin-top: -12px;
    margin-bottom: 16px;
    text-align: left;
    font-weight: 500;
}

.login-btn {
    width: 100%;
    justify-content: center;
    height: 46px;
}

/* Sidebar Styling */
.sidebar {
    width: 280px;
    background-color: $sidebar-bg;
    color: $sidebar-text;
    display: flex;
    flex-direction: column;
    padding: 24px;
    flex-shrink: 0;
    border-right: 1px solid #1e293b;
}

.brand {
    margin-bottom: 40px;

    h1 {
        font-family: 'Outfit', sans-serif;
        color: #ffffff;
        font-size: 1.5rem;
        font-weight: 700;
        letter-spacing: -0.5px;
    }

    p {
        font-size: 0.8rem;
        color: #64748b;
        margin-top: 4px;
    }
}

.nav-group {
    margin-bottom: 28px;
}

.nav-label {
    font-size: 0.75rem;
    font-weight: 700;
    letter-spacing: 1px;
    color: #475569;
    margin-bottom: 12px;
    text-transform: uppercase;
}

.nav-menu {
    display: flex;
    flex-direction: column;
    gap: 6px;
}

.nav-item {
    display: flex;
    align-items: center;
    gap: 12px;
    padding: 10px 14px;
    color: $sidebar-text;
    text-decoration: none;
    font-size: 0.9rem;
    font-weight: 500;
    border-radius: $radius-sm;
    transition: $transition;

    &:hover {
        color: #ffffff;
        background-color: rgba(255, 255, 255, 0.05);

        .nav-icon {
            opacity: 1;
            filter: invert(1);
        }
    }

    &.active {
        color: $sidebar-active;
        background-color: $sidebar-active-bg;
        font-weight: 600;

        .nav-icon {
            opacity: 1;
            filter: invert(1);
        }
    }
}

.nav-icon {
    width: 18px;
    height: 18px;
    display: inline-block;
    background-size: contain;
    background-repeat: no-repeat;
    background-position: center;
    opacity: 0.7;
    filter: invert(0.7);
}

/* SVGs for Sidebar Icons */
.overview-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M4 6a2 2 0 012-2h2a2 2 0 012 2v4a2 2 0 01-2 2H6a2 2 0 01-2-2V6zM14 6a2 2 0 012-2h2a2 2 0 012 2v4a2 2 0 01-2 2h-2a2 2 0 01-2-2V6zM4 16a2 2 0 012-2h2a2 2 0 012 2v4a2 2 0 01-2 2H6a2 2 0 01-2-2v-4zM14 16a2 2 0 012-2h2a2 2 0 012 2v4a2 2 0 01-2 2h-2a2 2 0 01-2-2v-4z'/%3E%3C/svg%3E");
}
.report-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M8 12h.01M12 12h.01M16 12h.01M21 12c0 4.418-4.03 8-9 8a9.863 9.863 0 01-4.255-.949L3 20l1.395-3.72C3.512 15.042 3 13.574 3 12c0-4.418 4.03-8 9-8s9 3.582 9 8z'/%3E%3C/svg%3E");
}
.fisherfolk-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M17 20h5v-2a3 3 0 00-5.356-1.857M17 20H7m10 0v-2c0-.656-.126-1.283-.356-1.857M7 20H2v-2a3 3 0 015.356-1.857M7 20v-2c0-.656.126-1.283.356-1.857m0 0a5.002 5.002 0 019.288 0M15 7a3 3 0 11-6 0 3 3 0 016 0zm6 3a2 2 0 11-4 0 2 2 0 014 0zM7 10a2 2 0 11-4 0 2 2 0 014 0z'/%3E%3C/svg%3E");
}
.announcement-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M11 5.882V19.24a1.76 1.76 0 01-3.417.592l-2.147-6.15M18 13a3 3 0 100-6M5.436 13.683A4.001 4.001 0 017 6h1.832c4.1 0 7.625-1.234 9.168-3v14c-1.543-1.766-5.067-3-9.168-3H7a3.988 3.988 0 01-1.564-.317z'/%3E%3C/svg%3E");
}
.weather-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M12 18h.01M8 21h8a2 2 0 002-2V5a2 2 0 00-2-2H8a2 2 0 00-2 2v14a2 2 0 002 2z'/%3E%3C/svg%3E");
}
.admin-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M10.325 4.317c.426-1.756 2.924-1.756 3.35 0a1.724 1.724 0 002.573 1.066c1.543-.94 3.31.826 2.37 2.37a1.724 1.724 0 001.065 2.572c1.756.426 1.756 2.924 0 3.35a1.724 1.724 0 00-1.066 2.573c.94 1.543-.826 3.31-2.37 2.37a1.724 1.724 0 00-2.572 1.065c-.426 1.756-2.924 1.756-3.35 0a1.724 1.724 0 00-2.573-1.066c-1.543.94-3.31-.826-2.37-2.37a1.724 1.724 0 00-1.065-2.572c-1.756-.426-1.756-2.924 0-3.35a1.724 1.724 0 001.066-2.573c-.94-1.543.826-3.31 2.37-2.37.996.608 2.296.07 2.572-1.065z'/%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M15 12a3 3 0 11-6 0 3 3 0 016 0z'/%3E%3C/svg%3E");
}
.logout-icon {
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='white'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M17 16l4-4m0 0l-4-4m4 4H7m6 4v1a3 3 0 01-3 3H6a3 3 0 01-3-3V7a3 3 0 013-3h4a3 3 0 013 3v1'/%3E%3C/svg%3E");
}

/* Main Content Area */
.main-content {
    flex: 1;
    padding: 32px 40px;
    overflow-y: auto;
    background-color: $bg-main;
}

/* Header Topbar Styling to match the first picture */
.topbar {
    display: flex;
    justify-content: space-between;
    align-items: center;
    margin-bottom: 32px;
    padding-bottom: 20px;
    border-bottom: 1px solid $border-color;
}

.topbar-title-area {
    h2 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.75rem;
        font-weight: 700;
        color: #0f172a;
    }

    p {
        font-size: 0.9rem;
        color: $text-muted;
        margin-top: 2px;
    }
}

.topbar-meta {
    display: flex;
    align-items: center;
    gap: 16px;
}



/* Date Indicator */
.date-indicator {
    background-color: $bg-card;
    border: 1px solid $border-color;
    font-size: 0.9rem;
    font-weight: 500;
    color: #334155;
    padding: 8px 16px;
    border-radius: $radius-sm;
    display: flex;
    align-items: center;
    gap: 8px;
}

.date-icon {
    width: 16px;
    height: 16px;
    opacity: 0.6;
}

/* Log Out Button in topbar */
.logout-button {
    background-color: $accent-red-light;
    color: $accent-red;
    border: none;
    font-size: 0.9rem;
    font-weight: 600;
    padding: 8px 18px;
    border-radius: $radius-sm;
    cursor: pointer;
    transition: $transition;

    &:hover {
        background-color: #fecaca;
    }
}

/* Directory Header Panel */
.directory-header-section {
    display: flex;
    justify-content: space-between;
    align-items: flex-start;
    margin-bottom: 24px;
}

.directory-title-area {
    h3 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.5rem;
        font-weight: 600;
        color: #0f172a;
    }

    p {
        font-size: 0.95rem;
        color: $text-muted;
        margin-top: 6px;
        max-width: 760px;
        line-height: 1.5;
    }
}

/* Teal Register Button */
.btn-primary {
    background-color: $primary;
    color: #ffffff;
    border: none;
    font-size: 0.95rem;
    font-weight: 600;
    padding: 12px 24px;
    border-radius: $radius-sm;
    cursor: pointer;
    display: flex;
    align-items: center;
    gap: 8px;
    box-shadow: 0 4px 6px -1px rgba(0, 122, 120, 0.15);
    transition: $transition;
    flex-shrink: 0;
    white-space: nowrap;

    &:hover {
        background-color: $primary-hover;
        transform: translateY(-1px);
        box-shadow: 0 10px 15px -3px rgba(0, 122, 120, 0.25);
    }

    &:active {
        transform: translateY(0);
    }
}

/* White filter and search panel container */
.filters-search-panel {
    background-color: $bg-card;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    padding: 16px 20px;
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 20px;
    margin-bottom: 24px;
    box-shadow: $shadow-sm;
}

/* Barangay Filter Buttons */
.barangay-filters {
    display: flex;
    gap: 10px;
    flex-wrap: wrap;
}

.filter-button {
    background-color: #ffffff;
    border: 1px solid $border-color;
    border-radius: $radius-sm;
    color: $text-muted;
    font-size: 0.9rem;
    font-weight: 500;
    padding: 8px 16px;
    cursor: pointer;
    transition: $transition;

    &:hover {
        border-color: #cbd5e1;
        color: $text-main;
        background-color: #f8fafc;
    }

    &.active {
        background-color: $primary-light;
        color: $primary;
        border-color: #b2dfdf;
        font-weight: 600;
    }
}

/* Search bar on the right */
.search-wrapper {
    position: relative;
    width: 320px;

    .search-input {
        padding-right: 70px;
    }

    .btn-outline {
        position: absolute;
        right: 6px;
        top: 50%;
        transform: translateY(-50%);
        padding: 5px 12px;
        font-size: 0.8rem;
        border-radius: 14px;
        border: 1px solid $border-color;
        background-color: #ffffff;
        box-shadow: none;

        &:hover {
            border-color: darken($border-color, 10%);
            background-color: #f8fafc;
        }
    }
}

.search-input {
    width: 100%;
    background-color: #f8fafc;
    border: 1px solid $border-color;
    border-radius: 20px;
    padding: 10px 16px 10px 42px;
    font-size: 0.9rem;
    color: $text-main;
    font-family: inherit;
    transition: $transition;

    &:focus {
        outline: none;
        border-color: $primary;
        background-color: #ffffff;
        box-shadow: 0 0 0 3px rgba(0, 122, 120, 0.1);
    }
}

.search-icon {
    position: absolute;
    left: 16px;
    top: 50%;
    transform: translateY(-50%);
    width: 16px;
    height: 16px;
    color: $text-muted;
    pointer-events: none;
    opacity: 0.6;
}

/* Database Table Layout */
.database-container {
    background-color: $bg-card;
    border: 1px solid $border-color;
    border-radius: $radius-md;
    overflow: hidden;
    box-shadow: $shadow-sm;
    margin-bottom: 32px;
}

.fisherfolk-table {
    width: 100%;
    border-collapse: collapse;
    text-align: left;

    th {
        background-color: #ffffff;
        border-bottom: 1px solid $border-color;
        padding: 18px 24px;
        font-size: 0.75rem;
        font-weight: 700;
        text-transform: uppercase;
        letter-spacing: 0.5px;
        color: #475569;
    }

    tr {
        border-bottom: 1px solid $border-color;
        transition: $transition;

        &:last-child {
            border-bottom: none;
        }
    }

    tbody tr {
        cursor: pointer;

        &:hover {
            background-color: #f8fafc;
        }
    }

    td {
        padding: 16px 24px;
        font-size: 0.95rem;
        color: $text-main;
        vertical-align: middle;
    }
}

/* Owner Name style */
.owner-name {
    font-weight: 700;
    color: #0f172a;
}

/* Vessel Column */
.vessel-cell {
    display: flex;
    align-items: center;
    gap: 8px;
}

.vessel-icon {
    width: 18px;
    height: 18px;
    color: $text-muted;
    opacity: 0.7;
}

/* Reg Code Column */
.reg-code-cell {
    font-family: monospace;
    font-size: 0.9rem;
    color: #475569;
}

/* Mobile Column */
.mobile-cell {
    display: flex;
    align-items: center;
    gap: 8px;
    color: #475569;

    .phone-icon {
        width: 14px;
        height: 14px;
        color: $text-muted;
        opacity: 0.6;
    }
}

/* License Status Badges */
.status-badge {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 6px 12px;
    border-radius: 20px;
    font-size: 0.8rem;
    font-weight: 600;

    &::before {
        content: "";
        display: inline-block;
        width: 6px;
        height: 6px;
        border-radius: 50%;
    }

    &.status-active {
        background-color: $accent-green-light;
        color: $accent-green;

        &::before {
            background-color: $accent-green;
        }
    }

    &.status-renewal {
        background-color: $accent-yellow-light;
        color: $accent-yellow;

        &::before {
            background-color: $accent-yellow;
        }
    }

    &.status-pending {
        background-color: $accent-orange-light;
        color: $accent-orange;

        &::before {
            background-color: $accent-orange;
        }
    }

    &.status-inactive {
        background-color: #f1f5f9;
        color: #475569;

        &::before {
            background-color: #475569;
        }
    }
}

/* Delete Button styling */
.delete-btn {
    background: transparent;
    border: none;
    color: $text-muted;
    padding: 6px;
    border-radius: $radius-sm;
    cursor: pointer;
    display: flex;
    align-items: center;
    justify-content: center;
    transition: $transition;

    &:hover {
        color: $accent-red;
        background-color: $accent-red-light;
    }
}

.trash-icon {
    width: 18px;
    height: 18px;
}

/* Archive Panel Styling */
.archive-panel {
    border-top: 1px solid $border-color;
    padding-top: 32px;
    margin-top: 32px;

    h3 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.25rem;
        font-weight: 600;
        color: #0f172a;
        margin-bottom: 6px;
    }
}

.empty-state {
    text-align: center;
    padding: 48px;
    color: $text-muted;
    font-size: 0.95rem;
}

/* General Modals Styling */
.modal {
    position: fixed;
    top: 0;
    left: 0;
    width: 100%;
    height: 100%;
    display: flex;
    align-items: center;
    justify-content: center;
    z-index: 1000;
    opacity: 1;
    visibility: visible;
    transition: $transition;

    &.hidden {
        opacity: 0;
        visibility: hidden;
        pointer-events: none;
    }
}

.modal-overlay {
    position: absolute;
    top: 0;
    left: 0;
    width: 100%;
    height: 100%;
    background-color: rgb(89 89 89 / 50%);
    backdrop-filter: blur(4px);
    z-index: 1001;
}

.modal-content {
    background-color: $bg-card;
    border-radius: $radius-lg;
    width: 95%;
    max-width: 960px; /* Wider modal content for better grid fit */
    max-height: 90vh;
    overflow-y: auto;
    box-shadow: 0 25px 50px -12px rgba(0, 0, 0, 0.25);
    z-index: 1002;
    display: flex;
    flex-direction: column;
    animation: modalSlideUp 0.3s cubic-bezier(0.16, 1, 0.3, 1);
}

@keyframes modalSlideUp {
    from {
        transform: translateY(20px);
        opacity: 0;
    }
    to {
        transform: translateY(0);
        opacity: 1;
    }
}

.modal-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
    padding: 24px 32px;
    border-bottom: 1px solid $border-color;

    h2 {
        font-family: 'Outfit', sans-serif;
        font-size: 1.5rem;
        font-weight: 700;
        color: #0f172a;
    }
}

.modal-close {
    background: transparent;
    border: none;
    font-size: 2rem;
    line-height: 1;
    color: $text-muted;
    cursor: pointer;
    display: flex;
    align-items: center;
    justify-content: center;
    width: 32px;
    height: 32px;
    border-radius: 50%;
    transition: $transition;

    &:hover {
        background-color: #f1f5f9;
        color: $text-main;
    }
}

.modal-body {
    padding: 32px;
}

/* Registration Modal Card - centered, compact form matching requested design */
#registerFormModal .modal-content {
    
    width: 96%;
    border-radius: 12px;
}

#registerFormModal .modal-header {
    padding: 18px 22px;
}

#registerFormModal .modal-body {
    padding: 20px 22px;
}

#registerFormModal .fisherfolk-form {
    grid-template-columns: 1fr;
    gap: 12px;
}

#registerFormModal .field-span-2 {
    grid-column: span 1; /* ensure no double spanning in card layout */
}

#registerFormModal .form-actions {
    justify-content: space-between;
    gap: 12px;
    margin-top: 8px;
}

#registerFormModal .form-btn-submit {
    flex: 1 1 auto;
}

#registerFormModal .form-btn-reset {
    flex: 1 1 auto;
}

#registerFormModal .panel-pill {
    margin-bottom: 6px;
}

/* Forms style inside Modal */
.fisherfolk-form {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 20px;
}

.field-group {
    display: flex;
    flex-direction: column;
    gap: 8px;
}

.field-span-3 {
    grid-column: span 3;
}

.field-span-2 {
    grid-column: span 2;
}

.field-span-1 {
    grid-column: span 1;
}

.field-label {
    font-size: 0.85rem;
    font-weight: 600;
    color: #475569;
}

.field-input {
    width: 100%;
    height: 44px;
    padding: 10px 14px;
    border: 1px solid $border-color;
    border-radius: $radius-sm;
    background-color: #ffffff;
    color: $text-main;
    font-family: inherit;
    font-size: 0.9rem;
    transition: $transition;

    &:focus {
        outline: none;
        border-color: $primary;
        box-shadow: 0 0 0 3px rgba(0, 122, 120, 0.1);
    }

    &[readonly] {
        background-color: #f8fafc;
        color: $text-muted;
        cursor: not-allowed;
    }
}

select.field-input {
    appearance: none;
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' fill='none' viewBox='0 0 24 24' stroke='%2364748b'%3E%3Cpath stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='M19 9l-7 7-7-7'/%3E%3C/svg%3E");
    background-repeat: no-repeat;
    background-position: right 14px center;
    background-size: 16px;
    padding-right: 40px;
}

.form-actions {
    display: flex;
    justify-content: flex-end;
    gap: 12px;
    margin-top: 12px;
}

.form-btn {
    height: 44px;
    padding: 0 24px;
    border-radius: $radius-sm;
    font-size: 0.9rem;
    font-weight: 600;
    cursor: pointer;
    transition: $transition;
    display: inline-flex;
    align-items: center;
    justify-content: center;
}

.form-btn-submit {
    background-color: $primary;
    border: 1px solid $primary;
    color: #ffffff;

    &:hover {
        background-color: $primary-hover;
        border-color: $primary-hover;
    }
}

.form-btn-reset {
    background-color: #f1f5f9;
    border: 1px solid #cbd5e1;
    color: #475569;

    &:hover {
        background-color: #e2e8f0;
    }
}

/* Fisherfolk Details Modal Layout */
.detail-section {
    display: flex;
    flex-direction: column;
    gap: 24px;
}

.detail-row {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 20px;
}

.detail-item {
    display: flex;
    flex-direction: column;
    gap: 6px;

    &.full {
        grid-column: 1 / -1;
    }
}

.detail-label {
    font-size: 0.75rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    color: $text-muted;
}

.detail-value {
    font-size: 0.95rem;
    color: $text-main;
    font-weight: 500;
    word-break: break-word;

    &.status-badge {
        width: fit-content;
    }
}

/* Status Indicator pill under section header */
.panel-pill {
    font-size: 0.85rem;
    font-weight: 600;
    padding: 6px 12px;
    border-radius: 20px;
    background-color: $primary-light;
    color: $primary;
    display: inline-block;
    margin-top: 10px;
    width: fit-content;
}

/* Responsive adjustments */
@media (max-width: 1024px) {
    .sidebar {
        width: 80px;
        padding: 20px 10px;
        align-items: center;
    }

    .brand h1, .brand p, .nav-label, .nav-item span:not(.nav-icon) {
        display: none;
    }

    .brand {
        margin-bottom: 24px;
    }

    .nav-item {
        justify-content: center;
        padding: 10px;
    }
}

@media (max-width: 768px) {
    .dashboard-shell {
        flex-direction: column;
    }

    .sidebar {
        width: 100%;
        height: auto;
        flex-direction: row;
        justify-content: space-between;
        align-items: center;
        padding: 16px;
        border-right: none;
        border-bottom: 1px solid #1e293b;
    }

    .brand {
        margin-bottom: 0;
    }

    .brand h1, .brand p {
        display: block;
    }

    .nav-group {
        margin-bottom: 0;
        display: flex;
        align-items: center;
    }

    .nav-label {
        display: none;
    }

    .nav-menu {
        flex-direction: row;
        gap: 12px;
    }

    .nav-item span:not(.nav-icon) {
        display: none;
    }

    .main-content {
        padding: 20px;
    }

    .topbar {
        flex-direction: column;
        align-items: flex-start;
        gap: 16px;
    }

    .topbar-meta {
        width: 100%;
        justify-content: space-between;
    }

    .directory-header-section {
        flex-direction: column;
        gap: 16px;
        align-items: stretch;
    }

    .filters-search-panel {
        flex-direction: column;
        align-items: stretch;
    }

    .search-wrapper {
        width: 100%;
    }

    .fisherfolk-form {
        grid-template-columns: 1fr;
    }

    .field-span-2 {
        grid-column: span 1;
    }

    .detail-row {
        grid-template-columns: 1fr;
    }
}
```

### scss/_footer.scss (3 lines)

```scss
// Footer placeholder
// The current dashboard layout does not include a visual footer yet.
```

### scss/_header.scss (52 lines)

```scss
.brand {
    padding: 28px 22px 18px;
    border-bottom: 1px solid rgba(255, 255, 255, 0.18);

    h1 {
        margin: 0;
        font-size: 2.05rem;
        line-height: 1;
        color: #ffffff;
    }

    p {
        margin: 8px 0 0;
        font-size: 0.95rem;
        color: rgba(255, 255, 255, 0.76);
    }
}

.topbar {
        display: flex;
    justify-content: space-between;
    align-items: center;
    padding-bottom: 24px;
    border-bottom: 1px solid var(--border-light);
    margin-bottom: 32px;
    h2 {
        margin: 0;
        font-size: 1.85rem;
        font-weight: 700;
        color: #ffffff;
    }
}

.topbar-meta {
    display: flex;
    align-items: center;
    gap: 12px;
}

.topbar-date {
    font-size: 0.96rem;
    color: rgba(255, 255, 255, 0.76);
}

.logout-button {
    min-height: 42px;
    padding: 0 18px;
    border-color: transparent;
    border-radius: 14px;
    background: linear-gradient(135deg, #ff995e, #ff8242);
}
```

### scss/_overview.scss (430 lines)

```scss
.dashboard-shell {
    display: grid;
    grid-template-columns: 260px 1fr;
    min-height: 100vh;
}

.sidebar {
    margin: 16px 0 16px 16px;
    background: rgba(29, 97, 190, 0.24);
    border: 1px solid rgba(255, 255, 255, 0.18);
    border-radius: 28px;
    backdrop-filter: blur(10px);
    background-color: #2c67b7;
}

.main-content {
    padding: 16px 16px 16px 18px;
    background: transparent;
}

.nav-group {
    padding-top: 18px;
}

.nav-label {
    margin: 0;
    padding: 0 22px 10px;
    font-size: 0.78rem;
    font-weight: 700;
    letter-spacing: 0.08em;
    color: rgba(255, 255, 255, 0.7);
}

.nav-menu {
    display: flex;
    flex-direction: column;
}

.nav-item {
    display: flex;
    align-items: center;
    gap: 12px;
    margin: 0 12px 8px;
    padding: 14px 16px;
    font-size: 1rem;
    border: 1px solid transparent;
    border-radius: 16px;
    color: rgba(255, 255, 255, 0.92);
    transition: background-color 0.2s ease, border-color 0.2s ease, color 0.2s ease, transform 0.2s ease;

    &:hover,
    &.active {
        background: #ffffff;
        transform: translateX(2px);
    }

    &.active {
        border-color: rgba(255, 138, 76, 0.3);
        color: #29466f;
        font-weight: 600;

        .nav-icon {
            color: #ff8a4c;
        }
    }
}

.nav-icon {
    position: relative;
    flex: 0 0 18px;
    width: 18px;
    height: 18px;
    color: rgba(255, 255, 255, 0.88);
}

.overview-icon,
.report-icon,
.fisherfolk-icon,
.announcement-icon,
.weather-icon {
    &::before,
    &::after {
        content: "";
        position: absolute;
    }
}

.overview-icon::before {
    inset: 1px;
    background:
        linear-gradient(currentColor 0 0) left top / 6px 6px no-repeat,
        linear-gradient(currentColor 0 0) right top / 6px 6px no-repeat,
        linear-gradient(currentColor 0 0) left bottom / 6px 6px no-repeat,
        linear-gradient(currentColor 0 0) right bottom / 6px 6px no-repeat;
    opacity: 0.95;
}

.report-icon {
    &::before {
        inset: 1px 2px;
        border: 1.6px solid currentColor;
        border-radius: 3px;
    }

    &::after {
        top: 5px;
        left: 5px;
        width: 7px;
        height: 1.6px;
        background: currentColor;
        box-shadow: 0 4px 0 currentColor;
    }
}

.fisherfolk-icon {
    &::before {
        top: 2px;
        left: 5px;
        width: 8px;
        height: 8px;
        border: 1.6px solid currentColor;
        border-radius: 50%;
    }

    &::after {
        left: 3px;
        bottom: 1px;
        width: 12px;
        height: 7px;
        border: 1.6px solid currentColor;
        border-top-left-radius: 10px;
        border-top-right-radius: 10px;
        border-bottom: 0;
    }
}

.announcement-icon {
    &::before {
        top: 4px;
        left: 2px;
        width: 14px;
        height: 10px;
        border: 1.6px solid currentColor;
        border-radius: 2px;
    }

    &::after {
        top: 5px;
        left: 3px;
        width: 12px;
        height: 8px;
        border-left: 1.6px solid currentColor;
        border-bottom: 1.6px solid currentColor;
        transform: skewY(-35deg) rotate(-45deg);
        transform-origin: center;
    }
}

.weather-icon {
    &::before {
        top: 4px;
        left: 4px;
        width: 10px;
        height: 10px;
        border: 1.6px solid currentColor;
        border-radius: 50%;
    }

    &::after {
        inset: 0;
        background:
            linear-gradient(currentColor 0 0) center top / 1.6px 3px no-repeat,
            linear-gradient(currentColor 0 0) center bottom / 1.6px 3px no-repeat,
            linear-gradient(currentColor 0 0) left center / 3px 1.6px no-repeat,
            linear-gradient(currentColor 0 0) right center / 3px 1.6px no-repeat,
            linear-gradient(currentColor 0 0) 3px 3px / 1.6px 3px no-repeat,
            linear-gradient(currentColor 0 0) 13px 3px / 1.6px 3px no-repeat,
            linear-gradient(currentColor 0 0) 3px 12px / 1.6px 3px no-repeat,
            linear-gradient(currentColor 0 0) 13px 12px / 1.6px 3px no-repeat;
        opacity: 0.9;
    }
}

.stats-grid {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    gap: 16px;
    margin-bottom: 24px;
}

.stat-card {
    padding: 20px 20px 18px;
    border: 2px solid gray;
    border-radius: 18px;
    background: #ffffff;
    transition: transform 0.2s ease, box-shadow 0.2s ease, background-color 0.2s ease;

    &:hover {
        transform: translateY(-4px);
        box-shadow: 0 16px 30px rgba(33, 91, 167, 0.18);
    }

    h3 {
        margin: 0;
        font-size: 3rem;
        line-height: 1;
        font-weight: 500;
    }
}

.stat-title {
    margin: 0 0 10px;
    font-size: 0.98rem;
    color: #69809d;
}

.stat-subtext {
    margin: 8px 0 0;
    font-size: 0.92rem;
    color: #5f7087;

    &.positive {
        color: $success;
    }

    &.negative {
        color: $danger;
    }
}

.content-grid {
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
    gap: 16px;
}

.panel {
    position: relative;
    padding: 20px;
    border: 1px solid #dce6f3;
    border-radius: 22px;
    background: #ffffff;
    box-shadow: $shadow;
}

.panel-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    margin-bottom: 10px;

    h3 {
        margin: 0;
        font-size: 1.05rem;
    }

    &.plain {
        justify-content: flex-start;
    }
}

.panel-pill {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    min-height: 30px;
    padding: 0 14px;
    border-radius: 12px;
    font-size: 0.95rem;
    font-weight: 600;
    background: #eef5ff;
    color: #3678d9;
}

.panel-link {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    min-height: 30px;
    padding: 0 14px;
    border-radius: 12px;
    font-size: 0.92rem;
    font-weight: 600;
    color: #2b67be;
    background: #eef5ff;
}

.report-list,
.announcement-list {
    display: flex;
    flex-direction: column;
}

.list-item {
    display: grid;
    grid-template-columns: auto 1fr;
    gap: 10px;
    padding: 16px 0;
    border-top: 1px solid $border-soft;

    &:first-child {
        border-top: 0;
        padding-top: 8px;
    }
}

.new-report {
    padding-inline: 12px;
    border-radius: 16px;
    margin-bottom: 10px;
    background: #fff7ef;
    border-top-color: transparent;
}

.report-heading {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 10px;
}

.report-badge {
    flex: 0 0 auto;
    min-height: 24px;
    padding: 3px 10px;
    border-radius: 12px;
    background: linear-gradient(135deg, #ff995e, #ff8242);
    color: #fffdfa;
    font-size: 0.78rem;
    font-weight: 700;
    letter-spacing: 0.02em;
}

.list-dot {
    width: 10px;
    height: 10px;
    margin-top: 6px;
    border-radius: 50%;

    &.red {
        background: #e4534d;
    }

    &.amber {
        background: $warning;
    }

    &.blue {
        background: $info;
    }

    &.green {
        background: $green;
    }
}

.item-title {
    margin: 0 0 4px;
    font-size: 0.99rem;
    line-height: 1.35;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
    text-overflow: ellipsis;
}

.item-meta {
    margin: 0;
    font-size: 0.92rem;
    color: #66778e;
}

.report-footer-link {
    display: inline-flex;
    margin-top: 14px;
    color: #2b67be;
    font-size: 0.94rem;
    font-weight: 600;
}


@media (max-width: 960px) {
    .dashboard-shell {
        grid-template-columns: 1fr;
    }

    .sidebar {
        margin: 16px;
    }

    .stats-grid,
    .content-grid {
        grid-template-columns: repeat(2, minmax(0, 1fr));
    }
}

@media (max-width: 640px) {
    .main-content {
        padding: 0 16px 16px;
    }

    .topbar {
        align-items: flex-start;
        flex-direction: column;
    }

    .topbar-meta {
        flex-wrap: wrap;
    }

    .stats-grid,
    .content-grid {
        grid-template-columns: 1fr;
    }

    .report-heading {
        flex-direction: column;
    }

    .brand h1 {
        font-size: 1.7rem;
    }

    .nav-item {
        padding-inline: 16px;
    }
}
```

### scss/_usermanagement.scss (437 lines)

```scss
@import "variables";

.admin-tab-content {
    display: none;
    animation: fadeInTab 0.3s ease-in-out;

    &.active {
        display: block;
    }
}

@keyframes fadeInTab {
    from {
        opacity: 0;
        transform: translateY(4px);
    }

    to {
        opacity: 1;
        transform: translateY(0);
    }
}

/* Tab Layout Adjustments */
.admin-tabs {
    margin-bottom: 24px;

    .tab-button {
        padding: 10px 20px;
        font-weight: 600;
        border-radius: 12px;
        transition: all 0.2s ease;
        border: 1px solid transparent;

        &.active {
            background-color: var(--accent);
            color: #ffffff !important;
            box-shadow: 0 4px 12px rgba(60, 142, 244, 0.25);
        }

        &:hover:not(.active) {
            background-color: rgba(60, 142, 244, 0.08);
            border-color: rgba(60, 142, 244, 0.15);
        }
    }
}

/* Role Pills */
.role-pill {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 6px 12px;
    border-radius: 12px;
    font-size: 0.85rem;
    font-weight: 700;

    &.super-admin {
        background-color: #fef3c7;
        color: #d97706;
        border: 1px solid #fcd34d;
    }

    &.bd-admin {
        background-color: #dbeafe;
        color: #1d4ed8;
        border: 1px solid #bfdbfe;
    }

    &.ff-admin {
        background-color: #dcfce7;
        color: #15803d;
        border: 1px solid #bbf7d0;
    }
}

/* Status Toggle Button */
.status-toggle-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    min-height: 28px;
    padding: 2px 12px;
    border-radius: 10px;
    font-size: 0.82rem;
    font-weight: 700;
    cursor: pointer;
    transition: all 0.2s ease;
    border: 1px solid transparent;

    &.active {
        background-color: #e6fcf5;
        color: #0ca678;
        border-color: #c3fae8;

        &:hover {
            background-color: #0ca678;
            color: #ffffff;
            box-shadow: 0 4px 10px rgba(12, 166, 120, 0.2);
        }
    }

    &.inactive {
        background-color: #fff5f5;
        color: #f03e3e;
        border-color: #ffe3e3;

        &:hover {
            background-color: #f03e3e;
            color: #ffffff;
            box-shadow: 0 4px 10px rgba(240, 62, 62, 0.2);
        }
    }
}

/* Actions Group */
.action-buttons-group {
    display: inline-flex;
    gap: 8px;
    align-items: center;
}

.action-btn {
    width: 32px;
    height: 32px;
    border-radius: 50%;
    border: 1px solid var(--border);
    background-color: #ffffff;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    font-size: 0.9rem;
    cursor: pointer;
    transition: all 0.2s ease;
    padding: 0;

    &:hover {
        transform: scale(1.08);
    }

    &.key-btn {
        color: #3b82f6;

        &:hover {
            background-color: #eff6ff;
            border-color: #bfdbfe;
        }
    }

    &.delete-btn {
        color: #ef4444;

        &:hover {
            background-color: #fef2f2;
            border-color: #fca5a5;
        }
    }
}

/* Alerts and Toast notifications */
.toast-alert {
    position: relative;
    display: flex;
    align-items: center;
    gap: 12px;
    padding: 14px 18px;
    border-radius: 16px;
    margin-bottom: 20px;
    font-weight: 600;
    transition: all 0.4s ease;

    .toast-icon {
        font-size: 1.15rem;
        display: inline-flex;
        align-items: center;
        justify-content: center;
        width: 24px;
        height: 24px;
        border-radius: 50%;
        color: #ffffff;
    }

    &.success {
        background-color: #f0fdf4;
        border: 1px solid #bbf7d0;
        color: #166534;

        .toast-icon {
            background-color: #22c55e;
        }
    }

    &.danger {
        background-color: #fef2f2;
        border: 1px solid #fca5a5;
        color: #991b1b;

        .toast-icon {
            background-color: #ef4444;
        }
    }
}

/* System Diagnostics Styles */
.system-diagnostic-panel {
    border-color: #dbeafe;

    .diagnostics-summary-grid {
        display: grid;
        grid-template-columns: repeat(2, 1fr);
        gap: 16px;
        padding-top: 10px;
    }

    .summary-metric {
        display: flex;
        flex-direction: column;
        gap: 6px;
        padding: 14px 18px;
        background-color: #f8fafc;
        border: 1px solid var(--border-soft);
        border-radius: 14px;

        &.full-width {
            grid-column: span 2;
        }
    }

    .metric-label {
        font-size: 0.82rem;
        font-weight: 700;
        color: var(--muted);
        text-transform: uppercase;
        letter-spacing: 0.05em;
    }

    .metric-val {
        font-size: 1.15rem;
        font-weight: 600;
        color: var(--text);
        word-break: break-all;
    }
}

.connection-string-code {
    background-color: #0f172a;
    color: #38bdf8;
    padding: 8px 12px;
    border-radius: 8px;
    font-family: Consolas, Monaco, monospace;
    font-size: 0.88rem;
    display: block;
    margin-top: 4px;
    overflow-x: auto;
}

.table-name-code {
    background-color: #f1f5f9;
    color: #0f172a;
    padding: 3px 6px;
    border-radius: 4px;
    font-family: Consolas, monospace;
    font-size: 0.9rem;
    border: 1px solid #e2e8f0;
}

.table-icon {
    margin-right: 6px;
}

/* Settings Form Formating */
.settings-form-body {
    padding: 0;

    .field-group {
        margin-bottom: 18px;
    }
}

/* ==================== EXPANDED SECTIONS ==================== */

/* Overview feeds */
.overview-feed-section {
    padding-top: 10px;

    h4 {
        margin: 0 0 10px;
        font-size: 0.95rem;
        font-weight: 700;
        letter-spacing: 0.04em;
        text-transform: uppercase;
        color: var(--muted);
        border-bottom: 1px solid var(--border-soft);
        padding-bottom: 6px;
    }
}

.overview-list {
    display: flex;
    flex-direction: column;
    gap: 12px;
    margin-bottom: 20px;

    &:last-child {
        margin-bottom: 0;
    }
}

.overview-list-item {
    display: flex;
    align-items: center;
    gap: 14px;
    padding: 12px;
    background-color: #f8fafc;
    border: 1px solid var(--border-soft);
    border-radius: 16px;
    transition: all 0.2s ease;

    &:hover {
        transform: translateX(4px);
        background-color: #ffffff;
        border-color: var(--border);
        box-shadow: 0 8px 20px rgba(0, 0, 0, 0.04);
    }
}

.item-icon {
    flex: 0 0 38px;
    width: 38px;
    height: 38px;
    border-radius: 50%;
    background-color: #eef5ff;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    font-size: 1.15rem;

    &.yellow {
        background-color: #fffbeb;
    }

    &.red {
        background-color: #fef2f2;
    }

    &.green {
        background-color: #f0fdf4;
    }
}

.item-details {
    display: flex;
    flex-direction: column;
    gap: 3px;
    overflow: hidden;
}

.item-bold {
    font-size: 0.95rem;
    font-weight: 600;
    color: var(--text);
    text-overflow: ellipsis;
    white-space: nowrap;
    overflow: hidden;
}

.item-sub {
    font-size: 0.85rem;
    color: var(--muted);
    text-overflow: ellipsis;
    white-space: nowrap;
    overflow: hidden;
}

/* Badges */
.badge {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    padding: 2px 8px;
    border-radius: 8px;
    font-size: 0.76rem;
    font-weight: 700;
    text-transform: uppercase;

    &.yellow {
        background-color: #fef3c7;
        color: #b45309;
    }

    &.red {
        background-color: #fee2e2;
        color: #b91c1c;
    }
}

/* Tables and Truncation helper */
.table-narrow {
    th, td {
        padding: 10px 12px;
    }
}

.text-truncate {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
}

.text-center {
    text-align: center;
}

.text-muted {
    color: var(--muted);
}

.font-weight-semibold {
    font-weight: 600;
}

/* Status colors in stats grid */
.status-online {
    color: var(--green) !important;
}

.status-offline {
    color: var(--danger) !important;
}

/* Custom Settings formatting inside panel */
.test-sms-subpanel {
    .field-group {
        margin-bottom: 12px;
    }
}
```

### scss/_variables.scss (41 lines)

```scss
$bg: #3c8ef4;
$info: #5ba5ff;
$sidebar-bg: rgba(255, 255, 255, 0.16);
$panel: #ffffff;
$panel-soft: #eef5ff;
$border: #d9e4f2;
$border-soft: #e7eef8;
$text: #22324a;
$muted: #6e7f97;
$accent: #3c8ef4;
$success: #16a34a;
$danger: #e0564a;
$warning: #ff8a4c;
$green: #22c55e;
$shadow: 0 16px 34px rgba(25, 76, 148, 0.18);
$login-shadow: 0 24px 54px rgba(18, 78, 166, 0.22);
$button-dark: #ff8a4c;
$button-dark-soft: #ff8a4c;
$surface-white: #ffffff;
$text-soft: #5f7087;
$focus-ring: rgba(60, 142, 244, 0.18);
$focus-border: #3c8ef4;

:root {
    --bg: #{$bg};
    --sidebar-bg: #{$sidebar-bg};
    --panel: #{$panel};
    --panel-soft: #{$panel-soft};
    --border: #{$border};
    --border-soft: #{$border-soft};
    --text: #{$text};
    --muted: #{$muted};
    --accent: #{$accent};
    --success: #{$success};
    --danger: #{$danger};
    --warning: #{$warning};
    --info: #{$info};
    --green: #{$green};
    --shadow: #{$shadow};
}
```

## 10. Arduino Uno + SIM900 GSM Gateway Firmware

### arduino_gsm_gateway.ino (410 lines)

```cpp
#include <SoftwareSerial.h>

// SIM900 Shield stacked on Arduino Uno (J11/J12 jumpered to D8(RX) & D7(TX)):
//   Arduino Uno Pin 7 (RX) <-> SIM900 Shield D7 (TX)
//   Arduino Uno Pin 8 (TX) <-> SIM900 Shield D8 (RX)
SoftwareSerial sim900(7, 8);

// 9600 and 19200 first so boot connects in < 1 second
const long SIM_BAUDS[] = {9600, 19200, 4800, 2400, 38400, 57600, 115200, 1200};
const int NUM_SIM_BAUDS = sizeof(SIM_BAUDS) / sizeof(SIM_BAUDS[0]);

String formatGsmResponse(String raw) {
  raw.replace("\r", " ");
  raw.replace("\n", " | ");
  raw.trim();
  while (raw.indexOf("  ") != -1) {
    raw.replace("  ", " ");
  }
  return raw;
}

String waitForSimResponse(const char* expected, unsigned long timeoutMs, bool &matched) {
  matched = false;
  String resp = "";
  unsigned long start = millis();

  while (millis() - start < timeoutMs) {
    while (sim900.available()) {
      resp += (char)sim900.read();
    }

    if (expected != nullptr && resp.indexOf(expected) != -1) {
      matched = true;
      break;
    }

    if (resp.indexOf("ERROR") != -1 || resp.indexOf("POWER DOWN") != -1 || resp.indexOf("RDY") != -1) {
      unsigned long errGrace = millis();
      while (millis() - errGrace < 200) {
        while (sim900.available()) {
          resp += (char)sim900.read();
        }
      }
      break;
    }
  }
  return resp;
}

long autoSyncSim900Baud() {
  for (int i = 0; i < NUM_SIM_BAUDS; i++) {
    long baud = SIM_BAUDS[i];
    sim900.end();
    sim900.begin(baud);
    sim900.setTimeout(300);
    delay(80);
    while (sim900.available()) sim900.read();

    for (int attempt = 0; attempt < 2; attempt++) {
      sim900.print("AT\r");
      bool ok = false;
      waitForSimResponse("OK", 500, ok);
      if (ok) {
        if (baud != 9600) {
          sim900.print("AT+IPR=9600\r");
          delay(350);
          sim900.end();
          sim900.begin(9600);
          sim900.setTimeout(300);
          delay(200);
          sim900.print("AT&W\r");
          delay(300);
        }
        while (sim900.available()) sim900.read();
        return baud;
      }
    }
  }
  // Fallback to 9600 if no reply
  sim900.end();
  sim900.begin(9600);
  sim900.setTimeout(300);
  return 0;
}

void printQuickDiag(const char* label, const char* cmd) {
  while (sim900.available()) sim900.read();
  sim900.print(cmd);
  sim900.print("\r");
  bool ok = false;
  String resp = waitForSimResponse("OK", 1000, ok);
  String cleaned = formatGsmResponse(resp);
  Serial.print(label);
  Serial.println(cleaned.length() > 0 ? cleaned : "(no reply)");
}

void setup() {
  // USB Serial to laptop / C# SmsBackgroundWorker (115200 baud)
  Serial.begin(115200);
  Serial.setTimeout(150);
  delay(800);

  Serial.println("Initializing SIM900...");
  Serial.println("Syncing Baud Rate with SIM900...");

  long detectedBaud = autoSyncSim900Baud();
  if (detectedBaud > 0) {
    Serial.print("[GSM-OK] SIM900 responded at ");
    Serial.print(detectedBaud);
    Serial.println(" baud (locked to 9600).");

    bool ok = false;
    sim900.print("ATE0\r");
    waitForSimResponse("OK", 800, ok);

    sim900.print("AT+CMEE=2\r");
    waitForSimResponse("OK", 800, ok);

    // Use standard GSM character set for readable SMS & USSD balance replies
    sim900.print("AT+CSCS=\"GSM\"\r");
    waitForSimResponse("OK", 800, ok);

    // Set SMS to text mode
    sim900.print("AT+CMGF=1\r");
    waitForSimResponse("OK", 1000, ok);

    // Route incoming SMS directly to serial (+CMT) for C# inbound & carrier balance SMS
    sim900.print("AT+CNMI=2,2,0,0,0\r");
    waitForSimResponse("OK", 1000, ok);

    // Print SIM & network status on boot
    printQuickDiag("[GSM-SIM] ", "AT+CPIN?");
    printQuickDiag("[GSM-SIG] ", "AT+CSQ");
    printQuickDiag("[GSM-NET] ", "AT+CREG?");
  } else {
    Serial.println("[GSM-WARN] No response from SIM900 on Pin 7/8! Check stacking, power (PWRKEY), and J11/J12 jumpers.");
  }

  while (sim900.available()) sim900.read();
  Serial.println("System Ready. Waiting for SMS...");
}

void loop() {
  // -------------------------------------------------------------
  // 1. INBOUND: Incoming SMS (+CMT) or unsolicited USSD (+CUSD)
  // -------------------------------------------------------------
  if (sim900.available()) {
    String incomingData = sim900.readString();
    Serial.println("Raw Data Received:");
    Serial.println(incomingData);

    // Incoming SMS (Fisherman reports OR Carrier balance reply from 222 / 8080 / 214)
    if (incomingData.indexOf("+CMT:") > -1) {
      String phoneNumber = extractPhoneNumber(incomingData);
      String messageContent = extractMessage(incomingData);

      if (phoneNumber.length() > 0 && messageContent.length() > 0) {
        // C# SmsBackgroundWorker parses these exact two lines
        Serial.println("Phone: " + phoneNumber);
        Serial.println("Message: " + messageContent);
      }
    }
    // Unsolicited USSD balance reply arriving late
    else if (incomingData.indexOf("+CUSD:") > -1) {
      String balText = extractUssdText(incomingData);
      if (balText.length() > 0) {
        Serial.println("BALANCE:" + balText);
      }
    }
  }

  // -------------------------------------------------------------
  // 2. OUTBOUND: Commands from C# app or Serial Monitor via USB
  // -------------------------------------------------------------
  if (Serial.available()) {
    String command = Serial.readStringUntil('\n');
    command.trim();
    if (command.length() == 0) return;

    // Format: SEND,09813059329,Hello there  (or SEND,222,BAL for carrier SMS balance)
    if (command.startsWith("SEND,")) {
      int firstComma = command.indexOf(',');
      int secondComma = command.indexOf(',', firstComma + 1);

      if (firstComma > -1 && secondComma > -1) {
        String outPhone = command.substring(firstComma + 1, secondComma);
        String outMsg = command.substring(secondComma + 1);

        Serial.println("System requested Outbound SMS.");
        sendSMSOutbound(outPhone, outMsg);
      }
    }
    // Format: CHECKBAL,*143#  or  CHECKBAL,*123#
    else if (command.startsWith("CHECKBAL,")) {
      String ussd = command.substring(9);
      ussd.trim();
      checkSimBalance(ussd);
    }
    // Raw AT command passthrough for manual debugging (AT, AT+CSQ, AT+CREG?, etc.)
    else {
      sim900.print(command);
      sim900.print("\r");
    }
  }
}

void sendSMSOutbound(String phone, String msg) {
  phone.trim();
  msg.replace("\r", "");
  msg.replace("\n", "");
  msg.replace("\\n", " ");

  // Convert 11-digit PH mobile (09XXXXXXXXX) to +639XXXXXXXXX for AT+CMGS,
  // while keeping short codes (222, 214, 8080) as-is and returning original `phone` in SENT:/FAILED:
  String dialNumber = phone;
  if (dialNumber.length() == 11 && dialNumber.startsWith("09")) {
    dialNumber = "+63" + dialNumber.substring(1);
  }

  while (sim900.available()) sim900.read();

  bool ok = false;

  sim900.print("ATE0\r");
  waitForSimResponse("OK", 1000, ok);
  while (sim900.available()) sim900.read();

  sim900.print("AT+CMEE=2\r");
  waitForSimResponse("OK", 1000, ok);
  while (sim900.available()) sim900.read();

  sim900.print("AT+CMGF=1\r");
  String cmgfResp = waitForSimResponse("OK", 2000, ok);
  if (!ok) {
    String cleaned = formatGsmResponse(cmgfResp);
    Serial.print("[GSM-ERR] AT+CMGF=1 failed. SIM900 replied: ");
    Serial.println(cleaned.length() > 0 ? cleaned : "(no response - check power/wiring/baud)");
    Serial.println("FAILED:" + phone);
    return;
  }
  while (sim900.available()) sim900.read();

  sim900.print("AT+CMGS=\"");
  sim900.print(dialNumber);
  sim900.print("\"\r");

  bool gotPrompt = false;
  String promptResp = waitForSimResponse(">", 5000, gotPrompt);
  if (!gotPrompt) {
    sim900.write((uint8_t)27); // ESC to cancel SMS mode if prompt arrived late
    String cleaned = formatGsmResponse(promptResp);
    Serial.print("[GSM-ERR] No '>' prompt for AT+CMGS. SIM900 replied: ");
    Serial.println(cleaned.length() > 0 ? cleaned : "(no response)");
    Serial.println("FAILED:" + phone);
    return;
  }

  delay(100);
  while (sim900.available()) sim900.read();

  Serial.print("[GSM-DEBUG] > ");
  Serial.println(msg);

  sim900.print(msg);
  delay(200);
  while (sim900.available()) sim900.read();

  // Submit SMS with Ctrl+Z (ASCII 26)
  sim900.write((uint8_t)26);
  Serial.println("-> Handed off to Cell Tower. Waiting for SIM900...");

  // Wait up to 50s (fits inside C# SmsBackgroundWorker's 65s timeout)
  unsigned long startTime = millis();
  bool success = false;
  bool finished = false;
  String response = "";

  while (millis() - startTime < 50000UL && !finished) {
    while (sim900.available()) {
      response += (char)sim900.read();
    }

    if (response.indexOf("+CMGS:") != -1 && response.indexOf("OK") != -1) {
      success = true;
      finished = true;
    } else if (response.indexOf("ERROR") != -1 || response.indexOf("POWER DOWN") != -1 || response.indexOf("RDY") != -1) {
      unsigned long errGrace = millis();
      while (millis() - errGrace < 200) {
        while (sim900.available()) {
          response += (char)sim900.read();
        }
      }
      success = false;
      finished = true;
    }
  }

  String cleanedResp = formatGsmResponse(response);
  Serial.print("[GSM-RESPONSE] ");
  Serial.println(cleanedResp.length() > 0 ? cleanedResp : "(no response - timed out after 50s)");

  if (success) {
    Serial.println("SENT:" + phone);
  } else {
    Serial.println("FAILED:" + phone);
  }
}

void checkSimBalance(String ussdCode) {
  if (ussdCode.length() == 0) ussdCode = "*143#";

  while (sim900.available()) sim900.read();

  // Ensure plain GSM text and close any stuck previous USSD session
  bool ok = false;
  sim900.print("AT+CSCS=\"GSM\"\r");
  waitForSimResponse("OK", 800, ok);
  sim900.print("AT+CUSD=2\r");
  delay(300);
  while (sim900.available()) sim900.read();

  // Send USSD balance inquiry (e.g. *143# Globe/TM, *123# Smart/TNT)
  sim900.print("AT+CUSD=1,\"");
  sim900.print(ussdCode);
  sim900.print("\",15\r");

  bool matched = false;
  String resp = waitForSimResponse("+CUSD:", 15000UL, matched);

  if (matched) {
    // Keep reading until stream goes idle for 400ms (max 1.5s) so full menu arrives
    unsigned long lastRx = millis();
    unsigned long maxEnd = millis() + 1500;
    while (millis() < maxEnd && (millis() - lastRx < 400)) {
      while (sim900.available()) {
        resp += (char)sim900.read();
        lastRx = millis();
      }
    }

    // Close the interactive USSD session cleanly on the network
    sim900.print("AT+CUSD=2\r");
    delay(200);
    while (sim900.available()) sim900.read();

    String balText = extractUssdText(resp);
    if (balText.length() > 0) {
      Serial.println("BALANCE:" + balText);
      return;
    }
  }

  // Close session on timeout/error too
  sim900.print("AT+CUSD=2\r");
  delay(200);
  while (sim900.available()) sim900.read();

  String cleaned = formatGsmResponse(resp);
  Serial.print("BALANCE_ERR:");
  Serial.println(cleaned.length() > 0 ? cleaned : "No USSD response (try SMS Balance Inquiry)");
}

String extractUssdText(String rawData) {
  int cusdIdx = rawData.indexOf("+CUSD:");
  if (cusdIdx == -1) return "";
  int q1 = rawData.indexOf('"', cusdIdx);
  int q2 = rawData.lastIndexOf('"');
  if (q1 != -1 && q2 > q1) {
    String text = rawData.substring(q1 + 1, q2);
    text.replace("\r", " ");
    text.replace("\n", " ");
    text.trim();
    while (text.indexOf("  ") != -1) {
      text.replace("  ", " ");
    }
    return text;
  }
  return "";
}

String extractPhoneNumber(String rawData) {
  // Typical format: +CMT: "+639123456789","","23/05/25,12:00:00+32"
  int cmtIndex = rawData.indexOf("+CMT:");
  if (cmtIndex == -1) return "";
  int firstQuote = rawData.indexOf('"', cmtIndex);
  int secondQuote = rawData.indexOf('"', firstQuote + 1);
  if (firstQuote > -1 && secondQuote > -1) {
    return rawData.substring(firstQuote + 1, secondQuote);
  }
  return "";
}

String extractMessage(String rawData) {
  int cmtIndex = rawData.indexOf("+CMT:");
  if (cmtIndex > -1) {
    int newLineAfterCmt = rawData.indexOf('\n', cmtIndex);
    if (newLineAfterCmt > -1) {
      String msg = rawData.substring(newLineAfterCmt + 1);
      // Flatten multiline SMS (e.g. carrier balance replies) into 1 line for C# line reader
      msg.replace("\r", " ");
      msg.replace("\n", " ");
      msg.trim();
      while (msg.indexOf("  ") != -1) {
        msg.replace("  ", " ");
      }
      return msg;
    }
  }
  return "";
}
```

