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
