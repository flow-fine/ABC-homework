# ABC 战队 · Robocode Tank Royale 3V3

我们用 C# 和 .NET 8 写了三辆会互通敌情的坦克。你选对手，ABC-A、B、C 自己找目标、走位和开火。六辆车在本机打完一场，浏览器就会打开回放。

**[下载 Windows 免安装体验包（约 81 MB）](https://github.com/flow-fine/ABC-homework/releases/download/play-v1.0.0/ABC-3V3-Play-Win64.zip)**　·　[只看一场：ABC 对彗星（123 KB）](https://github.com/flow-fine/ABC-homework/releases/download/play-v1.0.0/ABC-vs-Comet-6116.html)　·　[四页实验报告](docs/ABC-3V3-实验报告.pdf)

## 第一次玩

1. 在 **Windows 10 / 11 x64** 上完整解压体验包，打开 **ABC-Play** 文件夹，双击 **Start.cmd**。保留旁边的 **game** 文件夹，无需安装 Java 或 .NET。
2. 按数字选对手。第一次可以按 **1** 熟悉画面，再按 **3** 看看风筝会不会抓住我们落单的车。
3. 等比赛结束，浏览器会打开 **Replay.html**。回到命令窗口就能再开一局，每局随机出生；按 **0** 退出。

| 按键 | 对手 | 观战时可以留意 |
| :--: | --- | --- |
| 1 | 基础陪练 | 看 ABC 三辆车怎么分开走位，靠近墙边时怎样转向。 |
| 2 | 彗星 Comet | 看它什么时候让几辆车一起瞄准能量较低的目标。 |
| 3 | 风筝 Kite | 留意哪队先损失一辆车，剩下两辆还能不能互相支援。 |
| 4 | 虎鲸 Orca | 观察它在近处的敌人和远处能量较低的敌人之间怎么选。 |

**只想看录像？** 用 Edge 或 Chrome 打开上方单独下载的 HTML，或体验包里的 **先看一场.html**。青色是 ABC，橙色是对方。空格暂停或继续，左右键逐帧看，也可以拖动进度条或调倍速。

![ABC 与彗星对战，第 110 帧，六辆坦克均在场；右侧显示两队的能量和最终比分](docs/abc-vs-comet.png)

*开局 6116，双方换边。图中能量条跟着回放变化，右上角 636∶372 是全场最终比分。*

<details>
<summary>下载、打开回放和保存比赛的常见问题</summary>

- **找不到菜单？** 在 [发布页](https://github.com/flow-fine/ABC-homework/releases/tag/play-v1.0.0) 的 Assets 里选 **ABC-3V3-Play-Win64.zip**。绿色 Code 菜单的 Download ZIP 和发布页的 Source code 都是开发源码，启动方式不同。
- **没弹出浏览器？** 比赛结束后，双击与 Start.cmd 同目录的 Replay.html。下一局会覆盖它，想保留就先改名或复制。单独发这个文件，队友也能看。
- **窗口报错？** 确认已经全部解压到可写的文件夹，只开一个练习窗口。还不行就查看 `game/artifacts/match.log`，把报错发给队友。
- **可以手动开车或联机吗？** 这个版本由程序驾驶，只做本地自动对战。下载完成后可断网运行。彗星、风筝和虎鲸分别由 Gemini、DeepSeek 和 GPT 协助编写，实战运行本机 C# 程序，不调用在线模型。

</details>

## 三辆车怎么配合

三辆车运行同一套 [驾驶程序](src/Pilot/Pilot.cs)，各自做决定。默认策略叫 **按需控火（balance）**。我们既看总分，也关心不利开局时还能拿多少分。

- **共享情报。** A、B、C 错开时间，在队伍频道报告自己的位置和刚扫到的敌人。每辆车优先考虑附近的威胁，过期的情报会被丢掉。
- **判断什么时候值得开火。** 坦克会用之后的扫描结果检查之前的预判。发现对方常变向、短距离预判更准时，就缩短瞄准提前量，降低远射火力。开炮前还会检查队友是否可能挡在弹道上。
- **分开走位。** 三辆车在不同时间改变方向，同时避开墙壁和队友。观战端记录全场数据供我们复盘，坦克决策只使用自身感知和队内消息。

## 实战结果与复盘

我们用 32 个新开局分别对阵两支陪练，每个开局再交换双方位置和朝向打一场。胜负按官方裁判给出的两队总分判断。

| 对手 | ABC 胜负 | ABC 累计得分 | 对手累计得分 |
| --- | ---: | ---: | ---: |
| 彗星 | 64 胜 0 负 | 50,350 | 8,909 |
| 风筝 | 54 胜 10 负 | 40,686 | 20,397 |
| **合计** | **118 胜 10 负** | **91,036** | **29,306** |

**为什么要换边？** 对风筝的开局 6110，ABC 在[原位](docs/风筝新开局换边.html)打出 760∶162，[换边](docs/风筝新开局败局.html)后却以 281∶707 落败。可以把两份 HTML 下载到本地，对照看哪辆车先离队、哪一方先减员。老师和其他小组的队伍没有参加这次测试，结果只代表本地陪练。

[128 场战报](docs/新开局挑战.md) · [逐场成绩 CSV](docs/新开局挑战.csv) · [课程五问五答](docs/Robocode-3V3坦克赛-五问五答.pdf)

<details>
<summary>从第一版到现在：选敌、走位和控火是怎么改的？</summary>

| 实验 | 当时要回答的问题 | 资料 |
| --- | --- | --- |
| 选敌 | 三辆车应该一起追一个目标，还是先处理近处的威胁？ | [实验记录](docs/实验记录.md) · [数据](docs/对照赛.csv) · [第一场回放](docs/第一场回放.html) |
| 早期擂台赛 | 换边后，对虎鲸和风筝的成绩有什么变化？ | [战报](docs/AI擂台赛.md) · [数据](docs/AI擂台赛.csv) · [虎鲸](docs/对阵虎鲸.html) · [风筝](docs/对阵风筝.html) |
| 走位 | 三辆车错开变向时间，能否减少被连续命中？ | [112 场对照](docs/错峰变向.md) · [数据](docs/错峰变向.csv) |
| 控火 | 哪套策略能让得分最低的两成对局也多拿一些分？ | [稳分对照](docs/稳分对照.md) · [数据](docs/稳分对照.csv) · [低分局](docs/稳分低分局.html) · [原开局复测](docs/稳分复测.html) |

在线浏览仓库时，HTML 文件会显示源代码。点文件页右上角的 **Download raw file**，再用浏览器打开下载的文件。

</details>

## 读代码、复跑实验或准备交作业

| 想做什么 | 从这里开始 |
| --- | --- |
| 看坦克如何决策 | [Pilot.cs](src/Pilot/Pilot.cs)：Run 负责每回合调度，SelectEnemy 选敌，Aim 瞄准，Move 走位。 |
| 研究三个对手 | [彗星](src/Rivals/Comet.cs) · [风筝](src/Rivals/Kite.cs) · [虎鲸](src/Rivals/Orca.cs) |
| 看裁判怎样计分、回放怎样生成 | [Arena](src/Arena/Arena.cs) 启动官方服务器并检查阵容，[Trace](src/Arena/Trace.cs) 记录成绩和每帧画面，[回放页面](src/Arena/replay.html) 负责展示。 |
| 复现一场或一批比赛 | [开发与复现实验指南](docs/开发与复现.md) |
| 准备正式比赛 | [裁判机启动说明](tools/submission/README.txt) · [打包脚本](tools/package.ps1) · [实验报告](docs/ABC-3V3-实验报告.pdf) |

**交作业用 Submit 包。** 体验版 Play 附带本地裁判和陪练。正式包由比赛主机提供平台和 Java，完整解压后添加 `ABC-Team/bots` 目录，只启动 **ABC** 整队一次。最终格式和比赛参数以老师通知为准。

[官方入门](https://robocode.dev/tutorial/getting-started.html) · [Tank Royale 1.6.0](https://github.com/robocode-dev/tank-royale/releases/tag/v1.6.0) · [C# Bot API 1.6.0](https://www.nuget.org/packages/Robocode.TankRoyale.BotApi/1.6.0)
