ABC 小组   |   Robocode Tank Royale 3V3   |   Windows x64

一、裁判机启动
1. 完整解压 ZIP 到本地可读目录。运行平台：Robocode Tank Royale 1.6.0。
2. 在平台的 Bot Directories 中添加本说明旁边的 bots 文件夹。
3. 选择 ABC 整队并点击 Boot。确认 ABC-A、ABC-B、ABC-C 三辆车均已加入。
4. 添加我方与对方各三辆车，按课程要求设置地图和轮数，再开始比赛。

请只启动一次 ABC 整队。不要再单独启动成员，不要直接双击成员的 CMD。
比赛主机无需联网、安装 .NET SDK 或下载依赖。平台及其 Java 环境由裁判机提供。
计分主机需允许 bot 连接比赛服务器；同机运行时使用本机回环连接。

二、目录说明
bots             三辆车的启动文件与 ABC 整队配置；请保持原有相对位置。
artifacts/Pilot  三辆车共用的 C# 程序和 Bot API，正式策略为 balance。
tmp/runtime      随包提供的 .NET 8 运行环境，是必需目录，不能当缓存删除。
source/Pilot     提交源码、项目定义与依赖版本锁，评测时不需要编译。
report           实验报告和四份逐场成绩。课堂评分以正式比赛结果为准。
licenses         第三方组件的许可说明。

若找不到队伍，检查是否添加了包含 ABC、ABC-A、ABC-B、ABC-C 的 bots 目录。
若无法启动，先检查是否完整解压，是否保留上述目录以及是否是 Windows x64 主机。
