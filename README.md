# GTA6-SDUQD

山东大学（青岛校区）开放世界图形学课程项目。项目使用 Unity 6.6，当前主场景为
`Assets/Scenes/FullCampus.unity`。

## 开发环境

- Unity `6000.6.11f1`
- Universal Render Pipeline
- Windows 64 位
- Git LFS（克隆项目和提交二进制资源时必须安装）

## 获取并打开项目

```powershell
git lfs install
git clone https://github.com/coding-coding123/GTA6-SDUQD.git
cd GTA6-SDUQD
git config core.autocrlf false
git config core.quotepath false
git lfs pull
```

用 Unity Hub 或 Unity `6000.6.11f1` 打开仓库根目录，然后打开
`Assets/Scenes/FullCampus.unity`。首次导入资源会耗时较长；不要提交 Unity 生成的
`Library`、`Temp`、`Logs`、`Recordings` 或构建目录。

## 当前功能

- 青岛校区主地图、天气和昼夜循环
- 第一/第三人称切换与三名玩家角色
- 60 名道路 NPC、步行/奔跑、战斗、死亡与重生
- 19 种可驾驶车辆，每种 3 辆
- 玩家/NPC/车辆碰撞、草坪和道路防跌落
- 西门出生点、育贤广场和图书馆实拍对照细化
- 1600×900（16:9）Windows 构建

## 构建与验证

Unity 菜单中的 `Campus` 项包含场景设置、专项审计和 Windows 构建命令。提交前可在
PowerShell 中运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\Tools\Repository\check_before_commit.ps1
```

测试报告和审核截图位于本机 `Logs`，该目录按设计不进入 Git。Windows 独立版构建
输出也位于仓库外部，不随源码提交。

## 第三方资源

项目包含 Unity Asset Store 资源和其他第三方模型、动画、车辆及贴图。详见
[`THIRD_PARTY_ASSETS.md`](THIRD_PARTY_ASSETS.md)。仓库应保持私有，除非已逐项确认
每份资源允许公开再分发源文件。第三方资源仍受各自原始许可证约束。

## 仓库规则

- 模型、贴图、音频、视频和压缩包通过 Git LFS 管理。
- Unity 资源文件必须连同对应 `.meta` 文件一起提交。
- 不提交录屏、构建产物、缓存、崩溃恢复场景或本机 IDE 配置。
- 不要使用 `git add -f` 强制加入被忽略的生成文件。
- 当前仓库未声明覆盖所有内容的开源许可证；第三方资源不得被项目许可证重新授权。
