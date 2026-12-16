using System;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
                        string balanceMsg = DecodePossibleUcs2Hex(indata.Substring(8).Trim());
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
            return s == "8080" || s == "222" || s == "214" || s == "1515" || s == "8888" || s == "9990"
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

            // 1. Identify Sender & Check Blocked Numbers
            string rawPhone = phoneNumber.Replace(" ", "").Replace("-", "").Trim();
            string localPhone = rawPhone;
            if (localPhone.StartsWith("+63"))
            {
                localPhone = "0" + localPhone.Substring(3);
            }
            string intlPhone = localPhone.StartsWith("09") && localPhone.Length == 11
                ? "+63" + localPhone.Substring(1)
                : rawPhone;

            var nowUtc = DateTime.UtcNow;
            var isBlocked = await db.BlockedNumbers.AnyAsync(b =>
                (b.PhoneNumber == phoneNumber || b.PhoneNumber == rawPhone || b.PhoneNumber == localPhone || b.PhoneNumber == intlPhone) &&
                (b.BlockedUntil == null || b.BlockedUntil > nowUtc));

            if (isBlocked)
            {
                _logger.LogWarning($"[SMS GATEWAY] Silently dropped incoming SMS from blocked number {localPhone}");
                return;
            }

            var fisherfolk = await db.FisherfolkRegistries
                .FirstOrDefaultAsync(f => f.ContactNumber == phoneNumber || f.ContactNumber == localPhone || f.ContactNumber == intlPhone);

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
                // Brief cooldown so SIM900 power/network & Arduino serial settle cleanly during bulk broadcasts
                await Task.Delay(2000);
                _sendLock.Release();
            }
        }

        // ==========================================
        // 3. SIM BALANCE / PROMO QUERY (AT+CUSD OR CARRIER SMS)
        // ==========================================
        private async Task WriteSerialCommandAsync(string cmd)
        {
            foreach (char c in cmd)
            {
                _serialPort.Write(c.ToString());
                await Task.Delay(10);
            }
        }

        private static string DecodePossibleUcs2Hex(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            string trimmed = text.Trim();
            if (trimmed.Length < 8 || trimmed.Length % 4 != 0) return trimmed;

            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                bool isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
                if (!isHex) return trimmed;
            }

            try
            {
                var sb = new StringBuilder(trimmed.Length / 4);
                int printable = 0;
                for (int i = 0; i < trimmed.Length; i += 4)
                {
                    int codePoint = Convert.ToInt32(trimmed.Substring(i, 4), 16);
                    char decoded = (char)codePoint;
                    if (decoded == '\r' || decoded == '\n') decoded = ' ';
                    if (!char.IsControl(decoded)) printable++;
                    sb.Append(decoded);
                }

                string result = Regex.Replace(sb.ToString(), @"\s{2,}", " ").Trim();
                if (result.Length > 0 && printable >= result.Length * 0.8)
                {
                    return result;
                }
            }
            catch
            {
                // Keep original string if decoding fails
            }

            return trimmed;
        }

        private static string? FindBalanceMenuOption(string menuText, int step, bool allowAccountMenu)
        {
            if (string.IsNullOrWhiteSpace(menuText)) return null;

            var matches = Regex.Matches(
                menuText,
                @"(?:^|\s)(\d{1,2})\s*[:.)\-]\s*(.+?)(?=(?:\s+\d{1,2}\s*[:.)\-])|$)",
                RegexOptions.IgnoreCase);

            if (matches.Count == 0) return null;

            string? priority1 = null; // Direct balance / balance & services options
            string? priority2 = null; // Short "Bal" options
            string? priority3 = null; // Globe/TM "MyAccount" entry menu (step 1 only)

            foreach (Match m in matches)
            {
                string num = m.Groups[1].Value.Trim();
                string label = m.Groups[2].Value.Trim().ToLowerInvariant();

                if (label.StartsWith("back") || label.StartsWith("main") || label.StartsWith("exit"))
                    continue;

                if (label.Contains("check bal") || label.Contains("bal inq") || label.Contains("balance inq")
                    || label.Contains("load bal") || label.Contains("balance/serv") || label.Contains("balance & serv")
                    || label.Contains("bal/serv") || label.Contains("bal/svc") || label.Contains("bal:svc")
                    || label.Contains("balance") || label.Contains("check usage"))
                {
                    priority1 ??= num;
                }
                else if (Regex.IsMatch(label, @"\bbal\b") || label.StartsWith("bal:") || label.StartsWith("bal/"))
                {
                    priority2 ??= num;
                }
                else if (allowAccountMenu && step == 1 && (label.Contains("myaccount") || label.Contains("my account") || label.Contains("account")))
                {
                    priority3 ??= num;
                }
            }

            return priority1 ?? priority2 ?? priority3;
        }

        private async Task<string?> SendUssdStepAsync(string ussdInput, int timeoutMs)
        {
            _pendingBalanceTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            string atCmd = $"AT+CUSD=1,\"{ussdInput}\",15\n";
            _logger.LogInformation($"[SMS GATEWAY] Sending interactive USSD step: {atCmd.Trim()}");
            await WriteSerialCommandAsync(atCmd);

            var completed = await Task.WhenAny(_pendingBalanceTcs.Task, Task.Delay(timeoutMs));
            if (completed != _pendingBalanceTcs.Task)
            {
                return null;
            }

            string reply = await _pendingBalanceTcs.Task;
            if (string.IsNullOrWhiteSpace(reply) || reply.StartsWith("ERR:"))
            {
                return reply;
            }

            return DecodePossibleUcs2Hex(reply);
        }

        private async Task<(bool Success, string Message)> RunInteractiveUssdBalanceAsync(string ussdCode)
        {
            string code = string.IsNullOrWhiteSpace(ussdCode) ? "*123#" : ussdCode.Trim();
            bool isGlobeMenu = code.Contains("143");
            string? bestReply = null;
            string? lastMenu = null;

            try
            {
                // Prepare GSM charset and clear any leftover USSD session before dialing
                await WriteSerialCommandAsync("AT+CSCS=\"GSM\"\n");
                await Task.Delay(300);
                await WriteSerialCommandAsync("AT+CUSD=2\n");
                await Task.Delay(400);

                // Step 1: Dial initial USSD code (*123# Smart/TNT or *143# Globe/TM)
                string? currentReply = await SendUssdStepAsync(code, 14000);
                if (string.IsNullOrWhiteSpace(currentReply) || currentReply.StartsWith("ERR:"))
                {
                    // Fallback to Arduino's built-in CHECKBAL handler if raw passthrough timed out
                    _pendingBalanceTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    string fallbackCmd = $"CHECKBAL,{code}\n";
                    _logger.LogInformation($"[SMS GATEWAY] Falling back to Arduino CHECKBAL: {fallbackCmd.Trim()}");
                    await WriteSerialCommandAsync(fallbackCmd);

                    var fallbackDone = await Task.WhenAny(_pendingBalanceTcs.Task, Task.Delay(16000));
                    if (fallbackDone == _pendingBalanceTcs.Task)
                    {
                        string fbReply = await _pendingBalanceTcs.Task;
                        if (fbReply.StartsWith("ERR:"))
                        {
                            return (false, fbReply.Substring(4));
                        }
                        string decoded = DecodePossibleUcs2Hex(fbReply);
                        HardwareMonitor.SimBalanceText = decoded;
                        HardwareMonitor.LastBalanceCheckedAt = DateTime.Now;
                        return (true, decoded);
                    }

                    return (false, $"No USSD response for {code}. Check SIM signal/registration or try again in a few seconds.");
                }

                bestReply = currentReply;
                lastMenu = currentReply;

                // Steps 2–3: Auto-navigate into Balance/Services -> Check Balance if a menu was returned
                for (int step = 1; step <= 2; step++)
                {
                    string? nextOption = FindBalanceMenuOption(currentReply, step, allowAccountMenu: isGlobeMenu);
                    if (string.IsNullOrEmpty(nextOption))
                    {
                        break;
                    }

                    _logger.LogInformation($"[SMS GATEWAY] Auto-selecting USSD menu option '{nextOption}' (step {step + 1})...");
                    await Task.Delay(350);

                    string? nextReply = await SendUssdStepAsync(nextOption, 10000);
                    if (string.IsNullOrWhiteSpace(nextReply) || nextReply.StartsWith("ERR:") || string.Equals(nextReply, lastMenu, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    bestReply = nextReply;
                    lastMenu = nextReply;
                    currentReply = nextReply;
                }
            }
            finally
            {
                // Always close the interactive USSD session cleanly so outbound SMS is never blocked
                try
                {
                    await WriteSerialCommandAsync("AT+CUSD=2\n");
                    await Task.Delay(300);
                }
                catch { /* ignore cleanup error */ }
            }

            if (!string.IsNullOrWhiteSpace(bestReply))
            {
                // If carrier USSD indicates balance will arrive via SMS, wait briefly to capture it automatically
                string lower = bestReply.ToLowerInvariant();
                if (lower.Contains("via sms") || lower.Contains("via text") || lower.Contains("receive an sms")
                    || lower.Contains("sent via sms") || lower.Contains("being processed"))
                {
                    _freshBalanceCheck = true;
                    _pendingBalanceTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var smsWait = await Task.WhenAny(_pendingBalanceTcs.Task, Task.Delay(8000));
                    if (smsWait == _pendingBalanceTcs.Task)
                    {
                        await Task.Delay(2000);
                        return (true, HardwareMonitor.SimBalanceText);
                    }
                }

                HardwareMonitor.SimBalanceText = bestReply;
                HardwareMonitor.LastBalanceCheckedAt = DateTime.Now;
                return (true, bestReply);
            }

            return (false, $"No USSD response for {code}. Check SIM signal or try again.");
        }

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

                // Smart/TNT discontinued SMS balance inquiry (?1515 -> 214); automatically use *123# USSD instead
                if (string.Equals(method, "sms", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(codeOrTarget, "smart_sms", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogInformation("[SMS GATEWAY] Smart/TNT SMS (?1515) is discontinued by carrier — routing to *123# USSD.");
                    return await RunInteractiveUssdBalanceAsync("*123#");
                }

                if (string.Equals(method, "sms", StringComparison.OrdinalIgnoreCase))
                {
                    _pendingBalanceTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    // Send carrier SMS balance inquiry (Globe/TM: BAL -> 222)
                    string target = "222";
                    string body = "BAL";
                    string cmd = $"SEND,{target},{body}\n";
                    _logger.LogInformation($"[SMS GATEWAY] Sending carrier balance SMS inquiry: {cmd.Trim()}");
                    await WriteSerialCommandAsync(cmd);

                    // Wait up to 25 seconds for carrier SMS reply from 222/8080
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
                    // Interactive USSD AT+CUSD inquiry (*123# Smart/TNT -> Balance/Services, *143# Globe/TM -> Balance)
                    string ussd = string.IsNullOrWhiteSpace(codeOrTarget) ? "*123#" : codeOrTarget.Trim();
                    return await RunInteractiveUssdBalanceAsync(ussd);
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
