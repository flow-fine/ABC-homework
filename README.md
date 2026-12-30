# Challenger 3V3 — Robocode Tank Royale 1.6.0

> 本文档与代码由 **claude第一版**（Claude，Anthropic）协助开发完成。

本项目是课程结课任务：为 Robocode Tank Royale 1.6.0 的 3V3 坦克对抗赛实现一支由三辆 Bot 组成的战队 **Challenger**（ChallengerAegis / ChallengerLancer / ChallengerOracle）。

> 所有测试数据均来自本机真实运行结果，原始 JSON 与日志保存在 `experiments/`、`logs/`，未修改或干扰官方引擎。

## 1. 目录结构

```
ChallengerTeam/
├─ src/main/java/challenger/        # 正式 Bot 源码（ChallengerBot、Geometry、Launcher）
├─ lib/                             # 官方 bot API jar
├─ build.cmd                        # Windows 构建脚本（调用 tools/build_dist.ps1）
├─ tools/
│  ├─ build_dist.sh                 # Git Bash 构建脚本（开发用）
│  ├─ build_dist.ps1                # PowerShell 构建脚本
│  ├─ build_sparring.sh             # 生成陪练战队
│  ├─ eval_one.sh / eval_suite.sh   # 自动评测脚本
│  ├─ java/                         # EvalRunner / Summarize / BattleAnalysis
│  └─ sparring/java/                # 7 种风格陪练 Bot 源码
├─ sparring/                        # 已生成的陪练战队（Rush/Orbit/Snipe/Mixed/Focus/Evade/Ram/Flank）
├─ dist/
│  ├─ Challenger3V3/                # 可直接参赛的离线战队文件夹
│  └─ Challenger3V3_0.2.8_offline.zip  # 离线参赛包（含 jlink runtime）
├─ versions/v0.2.8/                 # 最终最佳版本源码快照
├─ experiments/                     # 真实评测结果 JSON
├─ logs/                            # 对局日志（server/booter）
└─ REPORT.md                        # 实验报告
```

自动化评测工具、陪练对手和实验记录均放在 `dist/` 之外，与正式参赛程序分开存放。

## 2. 环境要求

- 运行参赛包：Windows x64 + Robocode Tank Royale 1.6.0，**无需联网，无需安装 Java**。
  - `dist/Challenger3V3/runtime/` 是 jlink 生成的精简 Java 17 运行时（`java.base, java.management, java.net.http, java.sql`，约 31 MB）。
- 重新编译：JDK 17（本机使用 `_materials/jdk17`），以及官方 `robocode-tankroyale-bot-api-java.jar`（已放在 `lib/`）。

## 3. 编译

Windows：

```powershell
.\build.cmd
```

或 Git Bash：

```bash
CHALLENGER_VERSION=0.2.8 bash tools/build_dist.sh
```

构建产物位于 `dist/Challenger3V3/`：`ChallengerTeam/ChallengerTeam.json` 为战队入口，三个 Bot 目录各含 JSON、`.cmd` 启动脚本、`classes/`，`lib/` 为官方 API，`runtime/` 为离线 JRE。

## 4. 启动与参赛步骤

1. 将 `dist/Challenger3V3_0.2.8_offline.zip` 解压到任意目录（或直接使用 `dist/Challenger3V3/`）。
2. 启动 Robocode Tank Royale 1.6.0 官方平台（GUI 或 CLI server + booter）。
3. 在平台中添加战队目录：
   `...\Challenger3V3\ChallengerTeam\ChallengerTeam.json`
   （或把 `Challenger3V3\ChallengerTeam` 作为 boot dir 加入）。
4. 选择 3V3 模式（custom / melee 均可，Bot 声明支持 `custom, melee, 1v1, classic`）并开始比赛。
5. 每个 Bot 由同目录 `.cmd` 启动：优先使用随包 `runtime\bin\java.exe`；若 runtime 不存在才回退到 `CHALLENGER_JAVA`、`JAVA_HOME`、`java`。
6. 内存参数：`-Xms16m -Xmx48m -XX:MaxMetaspaceSize=64m -XX:ReservedCodeCacheSize=32m -XX:+UseSerialGC`；实测单 Bot 峰值约 **23.3 MB**（进程 PeakWorkingSet64），远低于 200 MB。

## 5. 自动化评测与复现

```bash
# 单个对手，例如 9 回合 800x600
bash tools/eval_one.sh Rush v028_Rush_800x600 9 800 600

# 批量评测
bash tools/eval_suite.sh v028 6 1000 800 Rush Mixed Flank

# 汇总
JAVA=_materials/jdk17/bin/java.exe
"$JAVA" -cp "build/tools;_materials/platform_lib/robocode-tankroyale-server.jar" \
  Summarize experiments/v028_*.json

# 单局事件级分析（得分构成、死亡时间线、误伤、命中率）
"$JAVA" -cp "build/tools;_materials/platform_lib/robocode-tankroyale-server.jar" \
  BattleAnalysis experiments/v028_Rush_800x600.json
```

`eval_one.sh` / `eval_suite.sh` 使用 `EvalRunner` 启动官方 server 与 booter 完成真实 3V3 对局，并记录每回合得分、胜负、耗时、跳过回合数、Bot 内存峰值等。

## 6. 最终验证结果（v0.2.8）

- 99 回合（7 种陪练风格 + 未参与调参的 Flank；800×600 / 1000×800 / 1200×900）
- 79 胜 / 99 回合，胜率 **79.8%**
- 场均得分 **728.6**，对手 **468.0**，场均净胜 **+260.6**
- 跳过回合 **0**，未完成对局 **0**，单 Bot 峰值内存 **23.3 MB**

详细数据、迭代过程、失败分析与已知弱点见 [REPORT.md](REPORT.md)。
