# Helium 战队（多地图盲测版 3V3）

面向多尺寸地图（`800×600`、`1000×800`、`1200×900`）从零独立开发的 C# / .NET 8 3V3 战队，附带自制陪练、多地图真实平台评测器及一键离线打包脚本。

## 策略特点

- **地图尺度自适应**：自动按当前地图宽高缩放交战距离、墙距/角落惩罚、队友间距与 GuessFactor 距离分段；
- **20 方向波检测 MRM 避弹**：捕捉敌方开火波并同时评估 Head-On / Linear / 折中弹道风险，强化近身反贴脸排斥；
- **5 虚拟炮 + GuessFactor + 防误伤**：自动切换最准火炮，低血远程省能，队友挡弹道时切打备选目标。

## 实测战绩（三张地图换边，全程 0 skip，内存 ≤ 73.3 MiB）

| 对手 | `800×600` | `1000×800` | `1200×900` | 合计 |
| :--- | :---: | :---: | :---: | :---: |
| 留出强敌 `Vanguard` | 7胜 1负 (+4,233) | 8胜 0负 (+3,915) | 8胜 0负 (+5,349) | **23胜 1负 (95.8%)** |
| `ABC (balance)` | 6胜 2负 (+2,516) | 8胜 0负 (+3,271) | 5胜 3负 (+2,633) | **19胜 5负 (79.2%)** |
| `Neon (full)` | 3胜 5负 (-482) | 6胜 2负 (+739) | 5胜 3负 (+157) | **14胜 10负 (58.3%)** |

详细研发记录与逐场 CSV 见 [`PROGRESS.md`](PROGRESS.md) 和 [`logs/`](logs/)。

## 快速使用

在仓库根目录运行过 `Build.cmd` 后：

```powershell
# 1. 编译 Helium、自制陪练与多地图评测器
powershell -ExecutionPolicy Bypass -File .\HeliumTeam\build.ps1

# 2. 命令行换边对战（支持 balance / neon / vanguard / comet / kite / orca，可改 -Map）
powershell -ExecutionPolicy Bypass -File .\HeliumTeam\battle.ps1 -Opponent balance -Map 1000x800 -Seeds "6001,6002"

# 3. 打包完全离线的正式参赛包 -> artifacts\Helium-3V3-Submit-Win64.zip
powershell -ExecutionPolicy Bypass -File .\HeliumTeam\package.ps1
```

在 **Robocode Tank Royale 1.6.0 GUI** 里直接对战：
- 添加 `HeliumTeam\bots`（或离线包解压后的 `Helium-Team\bots`）到 `Bot Root Directories`，选择 **`Helium`** 整队即可。
