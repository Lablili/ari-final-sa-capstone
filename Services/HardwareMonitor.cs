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
