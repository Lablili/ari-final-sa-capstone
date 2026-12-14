#include <SoftwareSerial.h>

// Measures real electrical activity on Pin 7 (from SIM900 TX)
// AND optional voltage probe on A0.
// Keep Serial Monitor at 115200 baud.

volatile unsigned long edgeCount = 0;
volatile unsigned long lastEdgeUs = 0;
volatile unsigned long minPulseUs = 999999UL;

// Measure edges on Pin 7 without SoftwareSerial interfering
void scanEdges(unsigned long durationMs) {
  pinMode(7, INPUT); // No pullup - see true voltage from SIM900
  int lastState = digitalRead(7);
  unsigned long startMs = millis();
  unsigned long edges = 0;
  unsigned long prevUs = micros();
  unsigned long shortestUs = 999999UL;

  while (millis() - startMs < durationMs) {
    int s = digitalRead(7);
    if (s != lastState) {
      unsigned long nowUs = micros();
      unsigned long dt = nowUs - prevUs;
      if (dt > 3 && dt < shortestUs) {
        shortestUs = dt;
      }
      prevUs = nowUs;
      lastState = s;
      edges++;
    }
  }

  float a0Volts = analogRead(A0) * (5.0 / 1023.0);

  Serial.print("Pin7 state=");
  Serial.print(lastState == HIGH ? "HIGH(idle-OK)" : "LOW(0V!)");
  Serial.print(" | Signal pulses=");
  Serial.print(edges);
  if (edges > 0 && shortestUs < 999999UL) {
    Serial.print(" | shortestPulse=");
    Serial.print(shortestUs);
    Serial.print("us (~");
    Serial.print(1000000UL / shortestUs);
    Serial.print(" baud)");
  }
  Serial.print(" | A0=");
  Serial.print(a0Volts, 2);
  Serial.println("V");
}

void sendPulseAT(long baud) {
  SoftwareSerial gsm(7, 8);
  gsm.begin(baud);
  gsm.print("AT\r");
  gsm.end();
}

void setup() {
  Serial.begin(115200);
  delay(1000);
  Serial.println("\n=== SIM900 Electrical Signal & Baud Detector ===");
  Serial.println("1. Watch 'Pin7 state': UART TX idle MUST be HIGH.");
  Serial.println("   If Pin7 is LOW(0V!), the wire has no power/signal.");
  Serial.println("2. Hold SIM900 PWRKEY 2s OFF, then 2s ON while watching 'Signal pulses'.");
  Serial.println("3. Optional: touch a wire from Uno A0 to any pin to read its exact voltage.\n");
}

void loop() {
  // Send AT at 9600 on Pin 8, then listen for ANY electrical pulse on Pin 7
  sendPulseAT(9600);
  scanEdges(600);

  // Also send AT at 19200 on Pin 8, then listen on Pin 7
  sendPulseAT(19200);
  scanEdges(600);

  // Also send AT at 115200 on Pin 8, then listen on Pin 7
  sendPulseAT(115200);
  scanEdges(600);
}
