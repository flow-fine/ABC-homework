# Neon 战队（独立 3V3 策略）

本目录是独立实现的 C# / .NET 8 3V3 战队（不依赖 `src/Pilot` 的策略逻辑），包含核心源码、Tank Royale 启动配置、换边测试裁判、一键打包脚本及全部实验 CSV。

## 策略核心

- **队内通信与集火**：每回合广播自身与敌情，基于血量、距离与队友投票做去中心化集火；
- **5 虚拟炮 + GuessFactor**：实时追踪 Head-On / Linear / Circular / Anti-Reversal / 分段 GuessFactor 命中率，自动切换最准火炮；
- **全敌轮扫雷达 + 波检测 MRM 避弹**：轮扫捕捉敌方能量下降（开火波），16 方向风险评估躲避交叉火力；
- **防误伤与残局压近**：预测式队友弹道遮挡检测，被挡时自动切打备选目标，人数占优时缩短交战距离。

## 实测战绩（全新种子 2001–2008 换边，共 80 局）

| 对手 | 战绩 | 局均分 (Neon : 对手) | 净分差 | 跳帧 / 峰值内存 |
| :--- | :---: | :---: | :---: | :---: |
| `ABC (balance)` | **15 胜 1 负** | 653.6 : 263.0 | **+6249** | 0 / 72.2 MiB |
| `Rival (comet)` | **16 胜 0 负** | 796.1 : 112.4 | **+10939** | 0 / 71.6 MiB |
| `Rival (orca)` | **16 胜 0 负** | 772.5 : 122.2 | **+10405** | 0 / 70.3 MiB |
| `Pilot (rush)` | **14 胜 2 负** | 734.6 : 316.6 | **+6689** | 0 / 71.8 MiB |
| `Rival (kite)` | **13 胜 3 负** | 638.8 : 294.0 | **+5516** | 0 / 72.1 MiB |
| **合计** | **74 胜 6 负 (92.5%)** | — | **+39798** | **0 / ≤72.2 MiB** |

完整消融与逐场数据见 `logs/` 目录。

## 快速上手（给想下载和我们对战的同学）

在仓库根目录执行过 `Build.cmd` 后：

```powershell
# 1. 编译 Neon 战队与换边裁判
powershell -ExecutionPolicy Bypass -File .\NeonTeam\build.ps1

# 2. 让 Neon 与 ABC(balance) 换边打 16 局（也可换成 comet / kite / orca / rush / all）
powershell -ExecutionPolicy Bypass -File .\NeonTeam\battle.ps1 -Opponent balance

# 3. 打包完全离线的 Tank Royale 参赛包（生成 artifacts\Neon-3V3-Submit-Win64.zip）
powershell -ExecutionPolicy Bypass -File .\NeonTeam\package.ps1
```

如果要在 **Robocode Tank Royale 1.6.0 GUI** 里直接和你的队伍打：
1. 先运行上面的 `build.ps1`（或直接解压 `package.ps1` 生成的离线包）；
2. 打开 Tank Royale GUI → `Config` → `Bot Root Directories` → 添加 `NeonTeam\bots`（或离线包里的 `Neon-Team\bots`）；
3. 添加你的队伍和 `Neon` 整队（包含 `Neon-A`、`Neon-B`、`Neon-C`），直接开打即可。
