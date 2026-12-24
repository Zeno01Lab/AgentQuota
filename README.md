# AgentQuota

在 Windows 桌面看 **Codex 和 Claude Team 还剩多少额度，什么时候重置**。小球可以拖到屏幕角落，点一下就能看本轮和每周的详情。

**[下载 Windows x64 便携包 · v7.0.2](https://github.com/Zeno01Lab/AgentQuota/releases/download/v7.0.2/AgentQuota-v7.0.2-windows-x64.zip)**　·　[版本说明与源码](https://github.com/Zeno01Lab/AgentQuota/releases/tag/v7.0.2)　·　[校验值](https://github.com/Zeno01Lab/AgentQuota/releases/download/v7.0.2/SHA256SUMS.txt)　·　[隐私说明](docs/PRIVACY.md)

![AgentQuota 示例。蓝色 Codex 剩余 68%，橙色 Claude Team 剩余 32%，展开后可分别查看本轮和每周额度。](assets/hero.png)

图中是示例数据。蓝色上行看 **Codex**，橙色下行看 **Claude Team**。底部倒计时对应两行中更早重置的一项，颜色和来源一致。小球显示个人账号的**剩余百分比**，无法据此计算每个对话用了多少 token 或整个团队的账单。

## 第一次使用

1. **下载并解压。** 需要 Windows x64 和 .NET Framework 4.8。下载文件名带 `windows-x64` 的 ZIP，完整解压到打算保留的文件夹。程序未做代码签名，建议先核对[下载来源和 SHA-256](docs/USAGE.md)。
2. **双击 `AgentQuota.exe`。** 便携运行无需管理员权限，也不用运行安装脚本。首次运行会联网。你只用其中一个客户端也可以，另一个来源会显示等待同步或不可用。
3. **接入自己的账号。** 按下面的说明登录对应的官方客户端。无需在小球里输入密码、API Key 或 Cookie。
4. **左键看详情，右键改设置。** 拖动可以移位。右键可选「开机自启」或「移回主屏」。新安装默认不自启。已运行时再次双击程序会唤出面板。

### 接入 Codex

在终端运行 `codex login status` 检查[官方 Codex CLI](https://learn.chatgpt.com/docs/developer-commands?surface=cli) 的登录状态。未登录时运行 `codex login`，选择与 Codex 桌面端相同的 ChatGPT 订阅账号和工作区，然后回到悬浮球刷新。

看到「未定位 CLI」时，请确认本机有受支持的原生 `codex.exe` 或 npm 安装布局。非标准路径可用 `AGENTQUOTA_CODEX_EXE` 指向可信的本地程序，详见[安装与排错](docs/USAGE.md)。如果只有 API Key，客户端可能不返回订阅额度。

### 接入 Claude Team

**只用 Claude Desktop** 就能读取 Team 用量。打开受支持的 Windows 打包版 Claude Desktop，切换到 Team 工作区，进入 **Settings → Usage**。等页面加载完，停留约 12 秒，再看橙色一行。切回聊天后，小球会保留上次读数和同步时间。倒计时继续走，百分比可能已经过时。

**想关掉 Usage 页面后继续同步**，可以在原生 [Claude Code](https://code.claude.com/docs/en/authentication) 中运行 `claude auth login`，登录与 Desktop 相同的账号和 Team，再右键小球打开「Claude 后台同步」。该选项默认关闭，依赖实验性接口。如果无法核实身份或接口不可用，会退回桌面读数。

> **Claude Code 显示 API Key，为什么桌面端仍然有 Team 额度？** 命令行和桌面客户端可使用不同的认证方式。小球单独标注命令行状态，不会把 API 用量当作 Team 额度。可选后台同步只调整查询子进程的环境，不改你平时的终端配置。

## 额度和重置时间是怎么拿到的？

| 数据来源 | 读取方法 | 多久更新 |
| --- | --- | --- |
| Codex | 本机 `codex app-server` 通过标准输入输出接收 `account/rateLimits/read` 请求。程序读取服务端返回的 `usedPercent` 和 `resetsAt`。 | 通常每 2 分钟。发现会话文件变化可提前刷新，最短间隔约 30 秒。连续失败会放慢。 |
| Claude Desktop · 默认 | Windows UI Automation 从已打开的 Team 用量页提取百分比和重置时间。不同账号和组织的快照分开处理。 | 约每 12 秒查看一次页面。页面开着时默认约每 5 分钟尝试一次刷新。离开后只保留上次读数。 |
| Claude Code · 可选 | 校验本机原生客户端的签名，核对 Desktop 与 CLI 的账号和组织，通过隔离子进程请求 `get_usage`。 | 通常每 5 分钟尝试一次，无需让 Usage 页面常开。 |

**举个例子。** 如果本轮已用 25%，小球显示剩余 75%。重置时间转换到电脑所在时区，倒计时在本机计算。到点后等待新的有效读数，不会自行跳回 100%。Claude 桌面快照约 10 分钟未更新会提示数据较旧。

查询使用客户端的额度或状态请求，不会为了测额度发一条模型对话。客户端仍会联网，服务方的接口、限流和计费规则可能变化。具体账号以官方客户端为准。

想核对实现，可以看 [Codex App Server 文档](https://learn.chatgpt.com/docs/app-server)、[请求与刷新](Viewer.cs)、[额度换算](Quota.cs)、[Claude 窗口读取](DesktopPage.cs)、[Team 用量解析](TeamUsage.cs)、[快照与过期处理](DesktopReader.cs) 和 [Claude 后台查询](TeamProbe.cs)。

## 公开重置提醒和个人额度有什么关系？

打开「重置消息」可以看公开的 Codex、ChatGPT 和 Claude 动态。捕捉到可关联到 Tibo 的 Codex 预告时，程序会结合历史间隔估算时间范围，标明 **未确认**。点击预测可查看原帖和依据，新消息可能调整或撤销预测。

线索主要来自第三方公开转录，可能遗漏或延迟。历史样本少，预测不会改动个人余额，也不能证明某个账号会得到重置。实际到账以新的账号读数为准。

[Data: codex-reset.com](https://codex-reset.com/) · [预测依据与局限](docs/FORECAST.md)

## 隐私和联网

- **账号用量**由本机客户端提供。程序检查 Codex 会话文件是否变化，不读对话正文。Claude Desktop 读取设置窗口中的可访问文本和本机工作区信息。即使关闭后台同步，也可能检查 Claude Code 的登录模式。
- **本机缓存**位于 `%LOCALAPPDATA%\AgentQuota`。偏好、公开消息和最近一次桌面快照在这里保存。Claude 桌面快照使用 Windows 当前用户的数据保护机制。反馈问题时请遮挡账号和真实用量，无需发送令牌、登录文件或完整日志。
- **公开重置提醒默认联网**。公开查询使用固定地址和查询词，不附带你的额度或账号凭据。站点仍会收到 IP 等网络信息。右键关闭「重置提醒」可停用后续公开查询。
- 若想从第一次启动就关闭公开消息、Claude 后台同步和用量页自动刷新，请在解压目录运行 `.\AgentQuota.exe --passive`。仅对新进程生效，仍会执行 Codex 查询和命令行状态检查。

## 从源码构建

在 Windows x64 上用 PowerShell 进入源码根目录，运行以下两行。构建脚本使用系统 .NET Framework 编译器、WPF 和 UI Automation，并执行本地界面及逻辑测试。无需下载 NuGet 包。

```powershell
.\build.ps1
.\out-v7\AgentQuota.exe
```

AgentQuota 是独立开发的第三方工具。客户端版本、页面语言、安装位置及服务可用性都可能影响读取。当前版本仅提供 Windows x64 构建，未指定开源许可证。

[安装与排错](docs/USAGE.md) · [数据与隐私](docs/PRIVACY.md) · [离线说明源文件](使用与隐私.html) · [版本记录](CHANGELOG.md) · [参考与许可状态](NOTICE.md)
