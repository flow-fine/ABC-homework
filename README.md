# ABC · Robocode Tank Royale 3V3

**当前默认：按需控火（balance）。** [稳分对照战报](docs/稳分对照.md) · [逐场数据](docs/稳分对照.csv) · [原开局复测](docs/稳分复测.html) · [新版最低分回放](docs/稳分低分局.html)。已有项目请先运行 **Build.cmd** 重新编译。

**离线交付**：[实验报告 PDF](docs/ABC-3V3-实验报告.pdf) · [裁判机启动说明](tools/submission/README.txt)。在已完成 Build.cmd 的 Windows x64 开发机上运行 `powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1`。打包脚本会重新发布参赛程序，首次准备时下载并校验 .NET 8 运行时。提交 `artifacts/ABC-3V3-Submit-Win64.zip`，完整解压后将 `ABC-Team/bots` 加入比赛平台，仅启动 **ABC** 整队。包内有源码、PDF 与逐场成绩，不附练习裁判或陪练。

**先看比赛**：下载后双击 [第一场回放.html](docs/第一场回放.html)。用 Edge 或 Chrome 打开，青色是 ABC，橙色是本地陪练。空格暂停，方向键逐回合查看。单独转发这个 HTML 也能看，无需安装开发环境。

**自己打一场**：Windows 10/11 x64，先完整解压项目，在项目根目录双击 **Start.cmd**。第一次从 GitHub 获取源码时需联网下载 .NET 8 SDK、Java 17、官方服务器与 NuGet 包，之后的本地练习只连接本机。等命令窗口生成成绩后，浏览器自动打开本场回放。比赛先由官方裁判跑完，再播放记录。每次运行都会覆盖 artifacts/replay.html 和 artifacts/last.json，想保留就先另存。

- 没有自动打开浏览器：直接打开 artifacts/replay.html。启动报错先查看窗口提示和 artifacts/match.log；修改代码或拉取新版后双击 **Build.cmd** 重建，再运行 Start.cmd。
- 下载源码：GitHub 页面选 **Code → Download ZIP** 并解压；或执行下方命令。安装包、缓存和编译产物不随 Git 上传。

~~~sh
git clone https://github.com/flow-fine/ABC-homework.git
cd ABC-homework
~~~

已有 Git 副本，在主分支执行 git pull --ff-only。参与开发前接受邀请，更新后从 main 开自己的功能分支。

## 和 AI 队伍打

[新开局挑战报告](docs/新开局挑战.md) · [128 场逐场成绩](docs/新开局挑战.csv) · [对阵彗星回放](docs/彗星换边赛.html)

双击 **vs-Comet.cmd** 挑战彗星（Gemini），**vs-Kite.cmd** 挑战风筝（DeepSeek），或 **vs-Orca.cmd** 挑战虎鲸。三支队伍的打法来自不同的子代理，比赛时在本机运行 C# 程序，不需要调用在线模型。青色始终是 ABC。已有旧版的同学先运行 **Build.cmd**。

[32 场换边赛战报](docs/AI擂台赛.md) · [逐场数据](docs/AI擂台赛.csv) · [对阵虎鲸回放](docs/对阵虎鲸.html) · [对阵风筝回放](docs/对阵风筝.html)

## 怎么练

直接双击默认用按需控火对阵基础巡航陪练，随机生成开局。想比较打法，在项目文件夹的地址栏输入 cmd，回车后任选一行：

~~~bat
Start.cmd balance comet 6116 --swap
Start.cmd balance kite 512
Start.cmd limit weave 3201 --swap
Start.cmd weave kite 501
Start.cmd nearest kite 501
Start.cmd nearest spar 42
Start.cmd nearest rush 105
Start.cmd focus rush 105
Start.cmd nearest nearest 211
Start.cmd nearest orca 301
Start.cmd nearest orca 301 --swap
Start.cmd nearest kite 301
~~~

第一个参数是我方策略：balance 根据移动预判误差在错峰变向和控火稳分间选择，bank 按扫描轨迹调整瞄准和走位、就近补刀，limit 采用同样的瞄准与补刀但降低远射火力并保留旧走位，weave 就近选敌并错峰变向，nearest 原版就近攻击，focus 原版协同集火。第二个是陪练：spar 基础巡航，rush 突击追击，nearest 同款就近策略。另有 comet 彗星、orca 虎鲸、kite 风筝和 weave 旧版 ABC。第三个数字控制六车初始位置与朝向。加 --swap 在相同开局下互换两队的位置和朝向。同一开局不保证战斗过程和比分完全相同。

稳分对照：先运行 Build.cmd，然后用 `powershell -NoProfile -ExecutionPolicy Bypass -File tools\challenge.ps1 -ScoreCheck` 复跑 B 组 352 场；末尾追加 `-SetA` 改为 A 组 352 场。分组统计会列出 ABC 总分、最低两成场次的平均得分、低于 300 分及落后至少 300 分的次数。

[上版错峰变向战报](docs/错峰变向.md)。在项目根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File tools\challenge.ps1 -Stability` 可复跑 112 场对照，逐场数据和回放保存在 artifacts 的新目录里。无参数运行脚本仍使用旧版 nearest，以复现原擂台赛。

## 版本与交付

- [课程五问五答](docs/Robocode-3V3坦克赛-五问五答.pdf) · [实验方法及结论](docs/实验记录.md) · [逐场数据](docs/对照赛.csv)
- src/Pilot：C#、.NET 8、官方 Bot API 1.6.0。A/B/C 是三个独立进程，靠官方队伍频道互报位置与发现的敌人。共享逻辑，各自独立决策。集火模式按距离、队友可达性、敌人能量、情报时效和当前目标加权选择，不保证三车永远同一目标。
- src/Rivals：独立的本地陪练项目，不加入 ABC 参赛包。tools/challenge.ps1 可自动打完换边赛。
- src/Arena：启动官方 Tank Royale Server 1.6.0，连接裁判和观战接口，检查 3+3 阵容、出生位置和两行团队计分，输出对局记录。观战数据只用于统计和回放，不发送给 Bot。
- bots：在本地构建完成后，向官方 GUI 添加项目的 bots 目录，选择 **ABC 整队** 启动，不要再单独加入 A/B/C。比赛机器需保留 bots、artifacts/Pilot 以及 tmp/runtime（或 tmp/sdk）相对位置。不要只交三个 JSON，也不要用练习脚本作为正式参赛入口。最终目录格式及评测参数以老师要求为准。
- tools/compare.ps1：自动重复 32 场对照并保存结果。tools/build.ps1：下载并校验工具链，按 NuGet 锁文件发布；运行期不还原依赖。

[官方入门教程](https://robocode.dev/tutorial/getting-started.html) · [比赛平台 1.6.0](https://github.com/robocode-dev/tank-royale/releases/tag/v1.6.0) · [C# API 1.6.0](https://www.nuget.org/packages/Robocode.TankRoyale.BotApi/1.6.0)
