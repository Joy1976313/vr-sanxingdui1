// ============================================================
// 三星堆 VR · 自制手柄固件（ESP32-C3 SuperMini）
// 硬件：BMI270(I2C 0x68) + 双轴摇杆(ADC) + 2×轻触 + 微动扳机
// 输出：USB 数据线串口 115200，50Hz 一行 JSON → Unity WandLink（自动扫描 COM 口）
//       无需 WiFi/热点；USB 线兼任供电/烧录/数据传输
//
// 依赖库：库管理器 "SparkFun BMI270 Arduino Library"（你已装 1.0.3，API 已按它适配：
//         类名 BMI270，imu.getSensorData() 无参数，数据在 imu.data.accelX/gyroX，
//         加速度单位 g，角速度单位 deg/s）。
//         没装该库也能编译：摇杆/按键照常发送，仅姿态(cal=0)不可用。
//
// 注意：摇杆按压开关(GPIO4)故意不读取——摇杆按压有硬件故障（胶带固定）。
// 指向不对时调 INVERT_GX/GY/GZ 与 Unity 端 WandLink.AimAxis，侧键2长按可归中。
// ============================================================
#include <Arduino.h>
#include <Wire.h>
#include <math.h>

// 依赖库：必须安装 "SparkFun BMI270 Arduino Library"（1.0.3 已验证）。
// 注意：不能用 __has_include 做可选门控——Arduino 的库发现机制不评估它，
// 门控写法会让库永远不被链接（现象：编译通过但姿态永远是"无IMU"）。
// 缺库时编译直接报 "No such file"，装上库即可。
#include <SparkFun_BMI270_Arduino_Library.h>
#define HAS_BMI270_LIB 1

// ====== 引脚（沿用旧调试固件的接线） ======
const int PIN_JOY_X   = 0;   // ADC 摇杆 X
const int PIN_JOY_Y   = 1;   // ADC 摇杆 Y
const int PIN_TRIGGER = 5;   // 微动开关 扳机 = E 等效（抓取·确认·推门）
const int PIN_B1      = 10;  // 轻触 侧键1 = F 等效（金杖光束/使用）
const int PIN_B2      = 3;   // 轻触 侧键2 = 跳跃；长按 0.8s = 指向归中

// ====== 陀螺仪轴向（指向不对时调这里） ======
// v1.0.3 库 gyro 单位是 deg/s，固件内部统一转成 rad/s
const float DEG2RAD_F = 0.01745329f;
const bool  INVERT_GX = false;
const bool  INVERT_GY = false;
const bool  INVERT_GZ = false;

#if HAS_BMI270_LIB
BMI270 imu;          // SparkFun v1.0.3 的类名
#endif
bool bmiOk = false;

// —— 摇杆中心标定 ——
float joyCx = 2048, joyCy = 2048;

// —— 姿态（互补滤波：静止3s标定陀螺零偏 + 陀螺积分 + 加速度修正 roll/pitch） ——
// 世界系 = 标定完成瞬间的机体朝向；yaw 只有陀螺积分，会缓慢漂移，指向归中可纠正。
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
  Serial.println("[BOOT] 手柄固件启动（USB 串口 JSON 输出）");

  pinMode(PIN_TRIGGER, INPUT_PULLUP);
  pinMode(PIN_B1,      INPUT_PULLUP);
  pinMode(PIN_B2,      INPUT_PULLUP);
  Wire.begin(8, 9);                                  // SDA=GPIO8, SCL=GPIO9（沿用旧调试固件）
  Wire.setTimeOut(50);

#if HAS_BMI270_LIB
  if (imu.beginI2C() == BMI2_OK) {                   // 默认地址 0x68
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
  Serial.println("[OUT] JSON 数据流开始（50Hz，Unity WandLink 会自动扫描到本串口）");
}

void loop() {
  unsigned long now = millis();
  float dt = (lastLoop ? (now - lastLoop) : 10) / 1000.0f;
  if (dt > 0.05f) dt = 0.05f;
  lastLoop = now;

  // —— BMI270 读数 ——
  float ax = 0, ay = 0, az = 0, gx = 0, gy = 0, gz = 0;   // 加速度 g / 角速度 rad·s
#if HAS_BMI270_LIB
  if (bmiOk) {
    imu.getSensorData();                               // 数据落在 imu.data
    ax = imu.data.accelX; ay = imu.data.accelY; az = imu.data.accelZ;   // g
    gx = imu.data.gyroX * DEG2RAD_F;
    gy = imu.data.gyroY * DEG2RAD_F;
    gz = imu.data.gyroZ * DEG2RAD_F;                   // deg/s → rad/s
    if (INVERT_GX) gx = -gx;
    if (INVERT_GY) gy = -gy;
    if (INVERT_GZ) gz = -gz;
  }
#endif

  // —— 静止 3 秒标定陀螺零偏（开机保持握稳）；BMI270 未初始化成功时不能标定 ——
  if (!calibrated) {
    if (bmiOk) {
      gAccum[0] += gx; gAccum[1] += gy; gAccum[2] += gz; calibCount++;
      if (now - calibStart >= 3000 && calibCount > 100) {
        gb[0] = gAccum[0] / calibCount;
        gb[1] = gAccum[1] / calibCount;
        gb[2] = gAccum[2] / calibCount;
        roll = pitch = yaw = 0;
        calibrated = true;
        Serial.println("[姿态] 零偏标定完成，开始解算");
      }
    }
  } else if (bmiOk) {
    // 陀螺积分 + 加速度互补修正（roll/pitch）；yaw 仅积分（缓慢漂移，归中键纠正）
    roll  += (gx - gb[0]) * dt;
    pitch += (gy - gb[1]) * dt;
    yaw   += (gz - gb[2]) * dt;
    float amag = sqrtf(ax * ax + ay * ay + az * az);   // 单位 g
    if (amag > 0.4f && amag < 1.6f) {                  // 静态/缓动时加速度可信（排除挥动大加速度）
      float aRoll  = atan2f(ay, az);
      float aPitch = atan2f(-ax, sqrtf(ay * ay + az * az));
      roll  = 0.98f * roll  + 0.02f * aRoll;
      pitch = 0.98f * pitch + 0.02f * aPitch;
    }
    if (yaw > 3.14159f)  yaw -= 6.28318f;
    if (yaw < -3.14159f) yaw += 6.28318f;
  }

  // —— 50Hz 发包（一行 JSON，Unity JsonUtility 直接解析） ——
  if (now - lastPacket >= 20) {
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
      "{\"jx\":%.3f,\"jy\":%.3f,\"trig\":%d,\"b1\":%d,\"b2\":%d,\"cal\":%d,\"ax\":%.3f,\"ay\":%.3f,\"az\":%.3f,\"qw\":%.4f,\"qx\":%.4f,\"qy\":%.4f,\"qz\":%.4f}",
      joyAxis(PIN_JOY_X, joyCx), joyAxis(PIN_JOY_Y, joyCy),
      digitalRead(PIN_TRIGGER) ? 0 : 1,
      digitalRead(PIN_B1) ? 0 : 1,
      digitalRead(PIN_B2) ? 0 : 1,
      (calibrated && bmiOk) ? 1 : 0,
      ax, ay, az,
      qw, qx, qy, qz);
    Serial.println(buf);
  }

  // —— 串口状态（2 秒一条，不刷屏） ——
  if (now - lastStatus >= 2000) {
    lastStatus = now;
    Serial.printf("[输入] X=%.2f Y=%.2f 扳机=%d 侧键1=%d 侧键2=%d | 姿态:%s roll=%.0f pitch=%.0f yaw=%.0f\n",
      joyAxis(PIN_JOY_X, joyCx), joyAxis(PIN_JOY_Y, joyCy),
      !digitalRead(PIN_TRIGGER), !digitalRead(PIN_B1), !digitalRead(PIN_B2),
      calibrated ? "OK" : (bmiOk ? "标定中" : "无IMU"),
      roll * 57.2958f, pitch * 57.2958f, yaw * 57.2958f);
  }

  // ≈100Hz 姿态环
  unsigned long elapsed = millis() - now;
  delay(elapsed < 10 ? 10 - elapsed : 1);
}
