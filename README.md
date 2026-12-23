# ABC-homework · Robocode Tank Royale 3V3

我们用 C# 和 .NET 8 开发 3 个能自主作战的坦克程序。先跑通第一场比赛，再用相同的对手、地图、轮数和随机种子比较每次改动的得分和胜率。

第一次参加？先看 [3V3 坦克赛 · 五问五答](docs/Robocode-3V3坦克赛-五问五答.pdf)，了解怎么参赛、练习和计分。

## 第一次下载

在准备存放项目的位置打开终端：

```sh
git clone https://github.com/flow-fine/ABC-homework.git
cd ABC-homework
```

只想阅读资料也可以用 GitHub 的 **Code → Download ZIP** 下载快照。想持续同步，请使用上面的 Git 命令克隆。

## 以后更新

在已有的 `ABC-homework` 文件夹里打开终端，切到主分支后执行：

```sh
git pull --ff-only
```

## 团队开发

- 参与开发的队友先接受仓库协作者邀请，从更新后的 `main` 新建自己的功能分支。
- 每次只改一项策略，记录提交号、测试条件和成绩，方便比较和回退。
- 正式比赛前断网试跑全部 3 个 Bot，每个 Bot 的内存上限为 200M。
