// ============================================================
// 三星堆 VR · 自制手柄固件（ESP32-C3 SuperMini）
// 硬件：BMI270(I2C 0x68) + 双轴摇杆(ADC) + 2×轻触 + 微动扳机
// 输出：50Hz 一行 JSON → WiFi UDP → Unity WandLink（端口 9752）
//
// 依赖库：库管理器安装 "SparkFun BMI270 Arduino Library"（作者 SparkFun Electronics）。
//         注意别装成别的 BMI270 库（类名不同会编译失败——报错里若提示 BMI270_SensorData
//         就说明装了别的库）。没装该库也能编译：摇杆/按键照常发送，仅姿态(cal=0)不可用。
// 烧录前修改下方 WIFI_SSID / WIFI_PASS / PC_IP 三处。
//
// 注意：摇杆按压开关(GPIO4)故意不读取——摇杆按压有硬件故障（胶带固定）。
// BMI270 装在握把中段：Y 轴沿握把轴向、X/Z 视装配而定；
// 指向不对时调 INVERT_GX/GY/GZ 与 Unity 端 WandLink.AimAxis，侧键2长按可归中。
// ============================================================
#include <WiFi.h>
#include <WiFiUdp.h>
#include <Wire.h>
#include <math.h>

#if __has_include(<SparkFun_BMI270_Arduino_Library.h>)
  #define HAS_BMI270_LIB 1
  #include <SparkFun_BMI270_Arduino_Library.h>
#else
  #define HAS_BMI270_LIB 0
  #warning "未检测到 SparkFun BMI270 库：请在库管理器安装 'SparkFun BMI270 Arduino Library'（作者 SparkFun Electronics）。当前固件仍会发送摇杆/按键，仅姿态不可用。若你已装了别的 BMI270 库，把库名/作者告诉我来适配。"
#endif

// ====== 烧录前按你的环境修改这三处 ======
const char* WIFI_SSID = "Tsinghua-Secure";
const char* WIFI_PASS = "wly232010607294";
IPAddress PC_IP(101, 5, 158, 182);   // 运行 Unity 的电脑局域网 IP（ipconfig 查看）
// ========================================
const uint16_t PC_PORT = 9752;       // Unity WandLink 监听端口（防火墙需放行 UDP 9752）

// ====== 引脚（沿用旧调试固件的接线） ======
const int PIN_JOY_X   = 0;   // ADC 摇杆 X
const int PIN_JOY_Y   = 1;   // ADC 摇杆 Y
const int PIN_TRIGGER = 5;   // 微动开关 扳机 = E 等效（抓取·确认·推门）
const int PIN_B1      = 10;  // 轻触 侧键1 = F 等效（金杖光束/使用）
const int PIN_B2      = 3;   // 轻触 侧键2 = 跳跃；长按 0.8s = 指向归中

// ====== 陀螺仪单位与轴向（指向不对时调这里） ======
const bool  GYRO_IN_RADS = true;     // SparkFun 库输出 rad/s；若实测是 deg/s 改 false
const float DEG2RAD_F    = 0.01745329f;
const bool  INVERT_GX = false;
const bool  INVERT_GY = false;
const bool  INVERT_GZ = false;

WiFiUDP udp;
#if HAS_BMI270_LIB
SparkFun_BMI270_Arduino_Library bmi;
#endif
bool bmiOk = false;

// —— 摇杆中心标定 ——
float joyCx = 2048, joyCy = 2048;

// —— 姿态（互补滤波：静止3s标定陀螺零偏 + 陀螺积分 + 加速度修正 roll/pitch） ——
// 世界系 = 标定完成瞬间的机体朝向；yaw 只有陀螺积分，会缓慢漂移，指向归中按键可纠正。
float roll = 0, pitch = 0, yaw = 0;  // rad
float gb[3] = {0, 0, 0};
bool  calibrated = false;
unsigned long calibStart = 0;
int   calibCount = 0;
float gAccum[3] = {0, 0, 0};

unsigned long lastPacket = 0, lastStatus = 0, lastLoop = 0;

float joyAxis(int pin, float center) {
  float v = (analogRead(pin) - center) / 2048.0f;
  v = constrain(v, -1.0f, 1.0f);
  if (fabs(v) < 0.10f) return 0.0f;                 // 死区
  float mag = (fabs(v) - 0.10f) / 0.90f;            // 死区外重新拉伸到 0..1
  return (v > 0 ? mag : -mag);
}

void setup() {
  Serial.begin(115200);
  delay(1500);                                       // 等 USB 枚举，保证开头日志不丢
  Serial.println("[BOOT] 手柄固件启动");

  pinMode(PIN_TRIGGER, INPUT_PULLUP);
  pinMode(PIN_B1,      INPUT_PULLUP);
  pinMode(PIN_B2,      INPUT_PULLUP);
  Wire.begin(8, 9);                                  // SDA=GPIO8, SCL=GPIO9（沿用旧调试固件）
  Wire.setTimeOut(50);

#if HAS_BMI270_LIB
  if (bmi.beginI2C() == BMI2_OK) {
    bmiOk = true;
    Serial.println("[BMI270] 初始化成功 (0x68)");
  } else {
    Serial.println("[BMI270] 初始化失败——检查接线/地址后重启（输入仍会照常发送）");
  }
#endif

  // 摇杆中心标定：开机 1 秒内不要碰摇杆
  long sx = 0, sy = 0;
  for (int i = 0; i < 200; i++) { sx += analogRead(PIN_JOY_X); sy += analogRead(PIN_JOY_Y); delay(5); }
  joyCx = sx / 200.0f;
  joyCy = sy / 200.0f;
  Serial.printf("[摇杆] 中心标定 X=%.0f Y=%.0f\n", joyCx, joyCy);

  calibStart = millis();                             // BMI270 静止 3 秒标定开始

  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_PASS);
  Serial.print("[WiFi] 连接中");
  unsigned long t0 = millis();
  while (WiFi.status() != WL_CONNECTED && millis() - t0 < 20000) { Serial.print("."); delay(300); }
  if (WiFi.status() == WL_CONNECTED) {
    Serial.printf("\n[WiFi] 已连接，本机 IP %s → 目标 %s:%u\n",
                  WiFi.localIP().toString().c_str(), PC_IP.toString().c_str(), PC_PORT);
    udp.begin(PC_PORT);
  } else {
    Serial.println("\n[WiFi] 连接失败——检查 SSID/密码；UDP 不发送，串口日志照常输出");
  }
}

void loop() {
  unsigned long now = millis();
  float dt = (lastLoop ? (now - lastLoop) : 10) / 1000.0f;
  if (dt > 0.05f) dt = 0.05f;
  lastLoop = now;

  // —— BMI270 读数 ——
  float ax = 0, ay = 0, az = 0, gx = 0, gy = 0, gz = 0;
#if HAS_BMI270_LIB
  if (bmiOk) {
    bmi270SensorData d;
    bmi.getSensorData(&d);
    ax = d.acceleration.x; ay = d.acceleration.y; az = d.acceleration.z;
    gx = d.rotation.x;     gy = d.rotation.y;     gz = d.rotation.z;
    if (!GYRO_IN_RADS) { gx *= DEG2RAD_F; gy *= DEG2RAD_F; gz *= DEG2RAD_F; }
    if (INVERT_GX) gx = -gx;
    if (INVERT_GY) gy = -gy;
    if (INVERT_GZ) gz = -gz;
  }
#endif

  // —— 静止 3 秒标定陀螺零偏（开机保持握稳） ——
  if (!calibrated) {
    gAccum[0] += gx; gAccum[1] += gy; gAccum[2] += gz; calibCount++;
    if (now - calibStart >= 3000 && calibCount > 100) {
      gb[0] = gAccum[0] / calibCount;
      gb[1] = gAccum[1] / calibCount;
      gb[2] = gAccum[2] / calibCount;
      roll = pitch = yaw = 0;
      calibrated = true;
      Serial.println("[姿态] 零偏标定完成，开始解算");
    }
  } else if (bmiOk) {
    // 陀螺积分 + 加速度互补修正（roll/pitch）；yaw 仅积分（缓慢漂移，归中键纠正）
    roll  += (gx - gb[0]) * dt;
    pitch += (gy - gb[1]) * dt;
    yaw   += (gz - gb[2]) * dt;
    float amag = sqrtf(ax * ax + ay * ay + az * az);
    if (amag > 4.0f && amag < 16.0f) {               // ≈0.4g~1.6g：加速度可信（排除挥动时的大加速度）
      float aRoll  = atan2f(ay, az);
      float aPitch = atan2f(-ax, sqrtf(ay * ay + az * az));
      roll  = 0.98f * roll  + 0.02f * aRoll;
      pitch = 0.98f * pitch + 0.02f * aPitch;
    }
    if (yaw > 3.14159f)  yaw -= 6.28318f;
    if (yaw < -3.14159f) yaw += 6.28318f;
  }

  // —— 50Hz 发包（一行 JSON，Unity JsonUtility 直接解析） ——
  if (now - lastPacket >= 20 && WiFi.status() == WL_CONNECTED) {
    lastPacket = now;
    float cy = cosf(yaw * 0.5f), sy = sinf(yaw * 0.5f);
    float cp = cosf(pitch * 0.5f), sp = sinf(pitch * 0.5f);
    float cr = cosf(roll * 0.5f), sr = sinf(roll * 0.5f);
    float qw = cy * cp * cr + sy * sp * sr;   // ZYX 欧拉 → 四元数（机体→世界）
    float qx = cy * cp * sr - sy * sp * cr;
    float qy = cy * sp * cr + sy * cp * sr;
    float qz = sy * cp * cr - cy * sp * sr;
    char buf[200];
    snprintf(buf, sizeof(buf),
      "{\"jx\":%.3f,\"jy\":%.3f,\"trig\":%d,\"b1\":%d,\"b2\":%d,\"cal\":%d,\"qw\":%.4f,\"qx\":%.4f,\"qy\":%.4f,\"qz\":%.4f}",
      joyAxis(PIN_JOY_X, joyCx), joyAxis(PIN_JOY_Y, joyCy),
      digitalRead(PIN_TRIGGER) ? 0 : 1,
      digitalRead(PIN_B1) ? 0 : 1,
      digitalRead(PIN_B2) ? 0 : 1,
      calibrated ? 1 : 0,
      qw, qx, qy, qz);
    udp.beginPacket(PC_IP, PC_PORT);
    udp.print(buf);
    udp.endPacket();
  }

  // —— 串口状态（2 秒一条，不刷屏） ——
  if (now - lastStatus >= 2000) {
    lastStatus = now;
    Serial.printf("[输入] X=%.2f Y=%.2f 扳机=%d 侧键1=%d 侧键2=%d | 姿态:%s roll=%.0f pitch=%.0f yaw=%.0f | %s\n",
      joyAxis(PIN_JOY_X, joyCx), joyAxis(PIN_JOY_Y, joyCy),
      !digitalRead(PIN_TRIGGER), !digitalRead(PIN_B1), !digitalRead(PIN_B2),
      calibrated ? "OK" : (bmiOk ? "标定中" : "无IMU"),
      roll * 57.2958f, pitch * 57.2958f, yaw * 57.2958f,
      WiFi.status() == WL_CONNECTED ? WiFi.localIP().toString().c_str() : "WiFi未连接");
  }

  // ≈100Hz 姿态环
  unsigned long elapsed = millis() - now;
  delay(elapsed < 10 ? 10 - elapsed : 1);
}
