#include <SoftwareSerial.h>

// =========================================================================
// BantayDagat GSM Gateway Sketch (Arduino Uno + SIM900 Shield)
// Low-SRAM, Zero-Heap-Fragmentation build for reliable bulk SMS broadcasts
//
// Wiring (SIM900 Shield stacked on Arduino Uno, J11/J12 jumpered D7/D8):
//   Arduino Uno Pin 7 (RX) <-> SIM900 Shield D7 (TX)
//   Arduino Uno Pin 8 (TX) <-> SIM900 Shield D8 (RX)
// =========================================================================
SoftwareSerial sim900(7, 8);

const long SIM_BAUDS[] = {9600, 19200, 4800, 38400, 57600, 115200};
const int NUM_SIM_BAUDS = sizeof(SIM_BAUDS) / sizeof(SIM_BAUDS[0]);

// Fixed static buffers (eliminates Arduino Uno 2KB SRAM String heap crashes!)
static char cmdBuf[220];
static char simBuf[260];
static char phoneBuf[24];
static char dialBuf[24];

void drainSim(unsigned long quietMs = 50) {
  unsigned long lastRx = millis();
  while (millis() - lastRx < quietMs) {
    while (sim900.available()) {
      sim900.read();
      lastRx = millis();
    }
  }
}

void cleanInPlace(char* s) {
  size_t len = strlen(s);
  for (size_t i = 0; i < len; i++) {
    if (s[i] == '\r' || s[i] == '\n') s[i] = ' ';
  }
  // Collapse consecutive spaces & trim leading/trailing
  size_t w = 0;
  bool prevSpace = true;
  for (size_t r = 0; r < len; r++) {
    if (s[r] == ' ') {
      if (!prevSpace) {
        s[w++] = ' ';
        prevSpace = true;
      }
    } else {
      s[w++] = s[r];
      prevSpace = false;
    }
  }
  if (w > 0 && s[w - 1] == ' ') w--;
  s[w] = '\0';
}

bool waitForSim(const char* expected, unsigned long timeoutMs) {
  size_t pos = 0;
  simBuf[0] = '\0';
  unsigned long start = millis();

  while (millis() - start < timeoutMs) {
    while (sim900.available()) {
      char c = (char)sim900.read();
      if (pos < sizeof(simBuf) - 1) {
        simBuf[pos++] = c;
        simBuf[pos] = '\0';
      }
    }

    if (expected != nullptr && strstr(simBuf, expected) != nullptr) {
      return true;
    }

    if (strstr(simBuf, "ERROR") != nullptr ||
        strstr(simBuf, "POWER DOWN") != nullptr ||
        strstr(simBuf, "RDY") != nullptr) {
      unsigned long grace = millis();
      while (millis() - grace < 200) {
        while (sim900.available()) {
          char c = (char)sim900.read();
          if (pos < sizeof(simBuf) - 1) {
            simBuf[pos++] = c;
            simBuf[pos] = '\0';
          }
        }
      }
      return false;
    }
  }
  return false;
}

bool sendAtExpect(const __FlashStringHelper* cmd, const char* expect, unsigned long timeoutMs, int retries = 2) {
  for (int i = 0; i < retries; i++) {
    drainSim(40);
    sim900.print(cmd);
    sim900.print('\r');
    if (waitForSim(expect, timeoutMs)) {
      return true;
    }
    delay(250);
  }
  return false;
}

long autoSyncSim900Baud() {
  for (int i = 0; i < NUM_SIM_BAUDS; i++) {
    long baud = SIM_BAUDS[i];
    sim900.end();
    sim900.begin(baud);
    sim900.setTimeout(300);
    delay(80);
    drainSim(40);

    for (int attempt = 0; attempt < 2; attempt++) {
      sim900.print(F("AT\r"));
      if (waitForSim("OK", 500)) {
        if (baud != 9600) {
          sim900.print(F("AT+IPR=9600\r"));
          delay(350);
          sim900.end();
          sim900.begin(9600);
          sim900.setTimeout(300);
          delay(200);
          sim900.print(F("AT&W\r"));
          delay(300);
        }
        drainSim(50);
        return baud;
      }
    }
  }
  sim900.end();
  sim900.begin(9600);
  sim900.setTimeout(300);
  return 0;
}

void printQuickDiag(const __FlashStringHelper* label, const __FlashStringHelper* cmd) {
  drainSim(30);
  sim900.print(cmd);
  sim900.print('\r');
  waitForSim("OK", 1000);
  cleanInPlace(simBuf);
  Serial.print(label);
  Serial.println(simBuf[0] != '\0' ? simBuf : "(no reply)");
}

void initSimSettings() {
  sendAtExpect(F("ATE0"), "OK", 800, 2);
  sendAtExpect(F("AT+CMEE=2"), "OK", 800, 2);
  sendAtExpect(F("AT+CSCS=\"GSM\""), "OK", 800, 2);
  sendAtExpect(F("AT+CMGF=1"), "OK", 1000, 3);
  sendAtExpect(F("AT+CNMI=2,2,0,0,0"), "OK", 1000, 2);
}

void setup() {
  Serial.begin(115200);
  Serial.setTimeout(1500);
  delay(800);

  Serial.println(F("Initializing SIM900..."));
  Serial.println(F("Syncing Baud Rate with SIM900..."));

  long detectedBaud = autoSyncSim900Baud();
  if (detectedBaud > 0) {
    Serial.print(F("[GSM-OK] SIM900 responded at "));
    Serial.print(detectedBaud);
    Serial.println(F(" baud (locked to 9600)."));
    initSimSettings();
    printQuickDiag(F("[GSM-SIM] "), F("AT+CPIN?"));
    printQuickDiag(F("[GSM-SIG] "), F("AT+CSQ"));
    printQuickDiag(F("[GSM-NET] "), F("AT+CREG?"));
  } else {
    Serial.println(F("[GSM-WARN] No response from SIM900 on Pin 7/8! Check power/PWRKEY/jumpers."));
  }

  drainSim(50);
  Serial.println(F("System Ready. Waiting for SMS..."));
}

void handleIncomingSimData() {
  size_t pos = 0;
  simBuf[0] = '\0';
  unsigned long lastRx = millis();
  unsigned long maxEnd = millis() + 800;

  while (millis() < maxEnd && (millis() - lastRx < 180)) {
    while (sim900.available()) {
      char c = (char)sim900.read();
      if (pos < sizeof(simBuf) - 1) {
        simBuf[pos++] = c;
        simBuf[pos] = '\0';
      }
      lastRx = millis();
    }
  }

  if (pos == 0) return;

  // 1. Incoming SMS (+CMT:)
  char* cmt = strstr(simBuf, "+CMT:");
  if (cmt != nullptr) {
    char* q1 = strchr(cmt, '"');
    char* q2 = q1 ? strchr(q1 + 1, '"') : nullptr;
    char* nl = strchr(cmt, '\n');

    if (q1 && q2 && nl && (q2 > q1 + 1)) {
      size_t pLen = (size_t)(q2 - (q1 + 1));
      if (pLen >= sizeof(phoneBuf)) pLen = sizeof(phoneBuf) - 1;
      memcpy(phoneBuf, q1 + 1, pLen);
      phoneBuf[pLen] = '\0';

      char* msgStart = nl + 1;
      cleanInPlace(msgStart);

      if (phoneBuf[0] != '\0' && msgStart[0] != '\0') {
        Serial.print(F("Phone: "));
        Serial.println(phoneBuf);
        Serial.print(F("Message: "));
        Serial.println(msgStart);
      }
    }
    return;
  }

  // 2. Unsolicited USSD balance reply (+CUSD:)
  char* cusd = strstr(simBuf, "+CUSD:");
  if (cusd != nullptr) {
    char* q1 = strchr(cusd, '"');
    char* q2 = q1 ? strrchr(q1 + 1, '"') : nullptr;
    if (q1 && q2 && q2 > q1 + 1) {
      *q2 = '\0';
      char* balText = q1 + 1;
      cleanInPlace(balText);
      if (balText[0] != '\0') {
        Serial.print(F("BALANCE:"));
        Serial.println(balText);
      }
    }
  }
}

void sendSMSOutbound(const char* phone, char* msg) {
  // Replace escaped "\n" with spaces and clean newlines
  size_t mLen = strlen(msg);
  for (size_t i = 0; i < mLen; i++) {
    if (msg[i] == '\r' || msg[i] == '\n') msg[i] = ' ';
    if (msg[i] == '\\' && i + 1 < mLen && msg[i + 1] == 'n') {
      msg[i] = ' ';
      msg[i + 1] = ' ';
    }
  }

  // Format 11-digit PH mobile (09XXXXXXXXX) -> +639XXXXXXXXX for AT+CMGS
  if (strlen(phone) == 11 && phone[0] == '0' && phone[1] == '9') {
    snprintf(dialBuf, sizeof(dialBuf), "+63%s", phone + 1);
  } else {
    strncpy(dialBuf, phone, sizeof(dialBuf) - 1);
    dialBuf[sizeof(dialBuf) - 1] = '\0';
  }

  // Cancel any leftover SMS prompt cleanly and ensure SIM900 is awake
  sim900.write((uint8_t)27); // ESC
  delay(200);
  drainSim(80);

  if (!sendAtExpect(F("AT"), "OK", 1500, 3)) {
    // Attempt baud re-sync in case SIM900 brownout-reset during bulk send
    Serial.println(F("[GSM-WARN] SIM900 silent; retrying baud sync..."));
    if (autoSyncSim900Baud() > 0) {
      initSimSettings();
    }
  }

  if (!sendAtExpect(F("AT+CMGF=1"), "OK", 2000, 3)) {
    cleanInPlace(simBuf);
    Serial.print(F("[GSM-ERR] AT+CMGF=1 failed. SIM900 replied: "));
    Serial.println(simBuf[0] != '\0' ? simBuf : "(no response - check 5V/2A power)");
    Serial.print(F("FAILED:"));
    Serial.println(phone);
    return;
  }

  drainSim(40);
  sim900.print(F("AT+CMGS=\""));
  sim900.print(dialBuf);
  sim900.print(F("\"\r"));

  if (!waitForSim(">", 6000)) {
    sim900.write((uint8_t)27); // ESC
    delay(350);
    drainSim(100);
    cleanInPlace(simBuf);
    Serial.print(F("[GSM-ERR] No '>' prompt for AT+CMGS. SIM900 replied: "));
    Serial.println(simBuf[0] != '\0' ? simBuf : "(no response)");
    Serial.print(F("FAILED:"));
    Serial.println(phone);
    return;
  }

  delay(120);
  drainSim(30);

  Serial.print(F("[GSM-DEBUG] > "));
  Serial.println(msg);

  sim900.print(msg);
  delay(250);
  drainSim(30);

  // Submit SMS with Ctrl+Z (ASCII 26)
  sim900.write((uint8_t)26);
  Serial.println(F("-> Handed off to Cell Tower. Waiting for SIM900..."));

  // Wait up to 50s for "+CMGS:" and "OK"
  size_t pos = 0;
  simBuf[0] = '\0';
  unsigned long startTime = millis();
  bool success = false;
  bool finished = false;

  while (millis() - startTime < 50000UL && !finished) {
    while (sim900.available()) {
      char c = (char)sim900.read();
      if (pos < sizeof(simBuf) - 1) {
        simBuf[pos++] = c;
        simBuf[pos] = '\0';
      }
    }

    if (strstr(simBuf, "+CMGS:") != nullptr && strstr(simBuf, "OK") != nullptr) {
      success = true;
      finished = true;
    } else if (strstr(simBuf, "ERROR") != nullptr ||
               strstr(simBuf, "POWER DOWN") != nullptr ||
               strstr(simBuf, "RDY") != nullptr) {
      unsigned long grace = millis();
      while (millis() - grace < 200) {
        while (sim900.available()) {
          char c = (char)sim900.read();
          if (pos < sizeof(simBuf) - 1) {
            simBuf[pos++] = c;
            simBuf[pos] = '\0';
          }
        }
      }
      success = false;
      finished = true;
    }
  }

  cleanInPlace(simBuf);
  Serial.print(F("[GSM-RESPONSE] "));
  Serial.println(simBuf[0] != '\0' ? simBuf : "(no response - timed out after 50s)");

  // Brief settle before signaling C# so next bulk SMS starts cleanly
  delay(400);
  drainSim(50);

  if (success) {
    Serial.print(F("SENT:"));
    Serial.println(phone);
  } else {
    Serial.print(F("FAILED:"));
    Serial.println(phone);
  }
}

void checkSimBalance(const char* ussdCode) {
  const char* code = (ussdCode && ussdCode[0] != '\0') ? ussdCode : "*143#";
  drainSim(50);

  sendAtExpect(F("AT+CSCS=\"GSM\""), "OK", 800, 2);
  sim900.print(F("AT+CUSD=2\r"));
  delay(300);
  drainSim(50);

  sim900.print(F("AT+CUSD=1,\""));
  sim900.print(code);
  sim900.print(F("\",15\r"));

  if (waitForSim("+CUSD:", 15000UL)) {
    size_t pos = strlen(simBuf);
    unsigned long lastRx = millis();
    unsigned long maxEnd = millis() + 1500;
    while (millis() < maxEnd && (millis() - lastRx < 400)) {
      while (sim900.available()) {
        char c = (char)sim900.read();
        if (pos < sizeof(simBuf) - 1) {
          simBuf[pos++] = c;
          simBuf[pos] = '\0';
        }
        lastRx = millis();
      }
    }

    sim900.print(F("AT+CUSD=2\r"));
    delay(200);
    drainSim(50);

    char* cusd = strstr(simBuf, "+CUSD:");
    char* q1 = cusd ? strchr(cusd, '"') : nullptr;
    char* q2 = q1 ? strrchr(q1 + 1, '"') : nullptr;
    if (q1 && q2 && q2 > q1 + 1) {
      *q2 = '\0';
      char* balText = q1 + 1;
      cleanInPlace(balText);
      if (balText[0] != '\0') {
        Serial.print(F("BALANCE:"));
        Serial.println(balText);
        return;
      }
    }
  }

  sim900.print(F("AT+CUSD=2\r"));
  delay(200);
  drainSim(50);
  cleanInPlace(simBuf);
  Serial.print(F("BALANCE_ERR:"));
  Serial.println(simBuf[0] != '\0' ? simBuf : "No USSD response (try SMS Balance Inquiry)");
}

void loop() {
  // 1. INBOUND: Incoming SMS (+CMT) or unsolicited USSD (+CUSD)
  if (sim900.available()) {
    handleIncomingSimData();
  }

  // 2. OUTBOUND: Commands from C# SmsBackgroundWorker via USB Serial
  if (Serial.available()) {
    size_t len = Serial.readBytesUntil('\n', cmdBuf, sizeof(cmdBuf) - 1);
    cmdBuf[len] = '\0';

    // Trim trailing \r or spaces
    while (len > 0 && (cmdBuf[len - 1] == '\r' || cmdBuf[len - 1] == ' ')) {
      cmdBuf[--len] = '\0';
    }
    if (len == 0) return;

    if (strncmp(cmdBuf, "SEND,", 5) == 0) {
      char* pStart = cmdBuf + 5;
      char* comma2 = strchr(pStart, ',');
      if (comma2 != nullptr) {
        *comma2 = '\0';
        char* msgStart = comma2 + 1;

        // Trim phone spaces
        while (*pStart == ' ') pStart++;
        strncpy(phoneBuf, pStart, sizeof(phoneBuf) - 1);
        phoneBuf[sizeof(phoneBuf) - 1] = '\0';

        Serial.println(F("System requested Outbound SMS."));
        sendSMSOutbound(phoneBuf, msgStart);
      }
    } else if (strncmp(cmdBuf, "CHECKBAL,", 9) == 0) {
      char* ussd = cmdBuf + 9;
      while (*ussd == ' ') ussd++;
      checkSimBalance(ussd);
    } else {
      sim900.print(cmdBuf);
      sim900.print('\r');
    }
  }
}
