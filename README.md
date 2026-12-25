# AgentQuota

**在 Windows 桌面看 Codex 和 Claude 还剩多少额度、什么时候重置。** 拖动悬浮球到屏幕角落，点一下看本轮、每周和分模型明细。v7.1.0 会自动识别 Claude 订阅计划，也可以只显示 Codex。

**[下载 Windows x64 便携包 · v7.1.0](https://github.com/Zeno01Lab/AgentQuota/releases/download/v7.1.0/AgentQuota-v7.1.0-windows-x64.zip)**　·　[版本说明与源码](https://github.com/Zeno01Lab/AgentQuota/releases/tag/v7.1.0)　·　[SHA-256 校验值](https://github.com/Zeno01Lab/AgentQuota/releases/download/v7.1.0/SHA256SUMS.txt)　·　[数据与隐私](docs/PRIVACY.md)

![AgentQuota 示例。蓝色是 Codex，橙色是 Claude，展开面板可以查看各自的剩余额度和重置时间。](assets/hero.png)

图中使用示例数据。**蓝色看 Codex，橙色看 Claude**。比如官方显示本轮已用 25%，小球就显示剩余 75%。底部倒计时对应两行主指标中更早重置的一项。数字反映当前账号的额度，不能用来计算单个对话的 token 数或团队账单。

## 第一次使用

1. **下载、解压、双击 `AgentQuota.exe`。** 需要 Windows x64 和 .NET Framework 4.8。完整解压到固定目录即可运行，无需管理员权限和安装脚本。程序未做代码签名，建议先[核对下载文件](docs/USAGE.md)。首次启动会联网。
2. **连接 Codex。** 用 `codex login status` 检查[官方 Codex CLI](https://learn.chatgpt.com/docs/developer-commands?surface=cli)。未登录时运行 `codex login`，选择与桌面端一致的 ChatGPT 账号和工作区，回到面板点刷新。仅有 API Key 时可能没有订阅额度。
3. **连接 Claude。** 在受支持的 Windows 打包版 Claude Desktop 中切换到目标工作区，打开 **Settings → Usage**。页面加载后停留约 12 秒。程序从用量页识别套餐，默认无需安装 Claude Code。切回聊天后会保留上次读数，倒计时继续走，百分比可能已经变化。
4. **单击看详情，右键改设置。** 可以打开「开机自启」，或关闭「显示 Claude」只看 Codex。关闭后会暂停小球对 Claude 的读取，重新打开恢复原设置。新安装默认不自启。找不到小球时，再次双击程序可唤出面板。

从 v7.0.x 升级时，请先退出旧版。移动安装位置前先关闭旧版自启，启动新版后按需重新开启。旧版 Claude 桌面缓存不会导入，请重新打开一次用量页。详见[更新与移除](docs/USAGE.md#更新与移除)。

## Claude 支持哪些套餐？

程序只显示当前来源实际提供、能够核对的窗口。**有 5 小时额度时优先显示 5h，只有周额度时显示 7d。** 缺少重置时间时不猜时间，缺少有效百分比时不补成 0%。无需手工选择订阅计划。

| 登录或订阅 | 小球会显示什么 |
| --- | --- |
| Pro、Max | 识别套餐名，按返回值显示本轮和每周额度。Max 的不同倍率统一标为 Max。 |
| Ultra | 按实际窗口显示。经验证的 Ultra 账号可能只有周限额，此时主球直接显示 7d。 |
| Team、提供固定窗口的 Enterprise | 显示当前账号在当前工作区的额度。分模型周限额在有数据时出现在详情里。 |
| 按量计费的 Enterprise | 如果没有固定额度，提示查看组织用量与支出。不会把费用或预算换算成剩余额度。 |
| Free | 识别到免费计划时只显示状态。无法从消息条数可靠推算剩余百分比。 |
| API Key、Console | 只标注命令行认证状态。桌面端仍可独立显示已登录的订阅。 |

[Claude 官方用量页说明](https://support.claude.com/en/articles/9797557-usage-limit-best-practices) · [各类限额说明](https://support.claude.com/en/articles/11647753-how-do-usage-and-length-limits-work)

支持范围取决于官方客户端的版本、语言、工作区和返回字段。Team 有此前的实机核对记录，其他套餐使用模拟页面文本和响应做了回归测试，尚未逐一用真实订阅验证。遇到未知格式时，请先在官方用量页或 Claude Code 的 `/usage` 中核对。

## 不想一直开着 Claude 用量页？

**方式一 · 打开「Claude 后台同步」**　使用受支持的原生 [Claude Code](https://code.claude.com/docs/en/authentication)，运行 `claude auth login` 登录对应订阅。在有 Desktop 配置时，两端账号和组织必须一致。只有 Claude Code 的电脑也可以在身份可核对时使用。右键悬浮球打开这个开关，通常约 5 分钟更新一次。该功能默认关闭，依赖实验性接口。无法核对身份、签名或返回格式时，不使用该轮后台读数。

**方式二 · 复用个人订阅的 Claude Code 状态行**　使用 Pro、Max 或 Ultra 且愿意配置终端状态行时，可选用包内的 `QuotaLine.exe`。先启动悬浮球，将下列字段合并到 `%USERPROFILE%\.claude\settings.json`，路径换成你的实际位置。建议使用不含空格的路径。已有自定义 `statusLine` 时请先备份，直接替换会改变原有状态行。

```json
{
  "statusLine": {
    "type": "command",
    "command": "C:/Tools/AgentQuota/QuotaLine.exe"
  }
}
```

重开 Claude Code 并正常使用。收到响应且[官方状态行](https://code.claude.com/docs/en/statusline)提供 `rate_limits` 后，助手程序才会转发可用的百分比和重置时间。无需打开后台同步。小球核对账号和组织，只采纳较新的有效读数。这个程序无需双击，安装脚本也不会替你修改终端配置。

## 额度和重置时间是怎么拿到的？

| 来源 | 读取方法 | 何时更新 |
| --- | --- | --- |
| Codex | 本机 `codex app-server` 通过标准输入输出接收 `account/rateLimits/read` 请求，返回 `usedPercent` 和 `resetsAt`。 | 通常每 2 分钟。发现会话文件变化可以提前，最短间隔约 30 秒。连续失败会放慢。 |
| Claude Desktop · 默认 | Windows UI Automation 从打开的用量页读取套餐、已用百分比及重置时间。 | 约每 12 秒检查页面。页面开着时默认约每 5 分钟尝试刷新。检查页面并不保证服务器已更新。 |
| Claude Code · 可选后台 | 验证客户端签名、账号、组织和订阅，通过独立子进程请求 `get_usage`。只调整该进程的 API 环境，保留平时终端配置。 | 通常每 5 分钟，手动刷新也至少间隔 1 分钟。失败后延长间隔。 |
| Claude Code · 可选状态行 | 过滤 `five_hour` 和 `seven_day` 中的 `used_percentage`、`resets_at`，通过本机共享内存交给小球。 | 随正常使用更新，不会为了刷新而调用模型。 |

时间换算到电脑所在时区。到点后先等新的有效读数，**不会自动跳回 100%**。桌面读数超过约 10 分钟会提示较旧。不同账号、套餐或时刻的窗口不会拼成一份余额。

查询使用客户端的额度或状态请求，不会为了测额度发送聊天消息。客户端仍会联网，服务方的接口、限流和计费规则可能变化。具体账号以官方客户端为准。

[Codex App Server 文档](https://learn.chatgpt.com/docs/app-server) · [请求与刷新](Viewer.cs) · [套餐与换算](Quota.cs) · [桌面窗口定位](DesktopPage.cs) · [用量解析](TeamUsage.cs) · [快照保护](DesktopReader.cs) · [后台查询](TeamProbe.cs) · [状态行](Bridge.cs)

## 公开重置提醒和个人额度有什么关系？

打开「重置消息」可以看公开的 Codex、ChatGPT 和 Claude 动态。捕捉到可关联到 Tibo 的 Codex 预告时，程序会结合历史间隔估算时间范围，标明 **未确认**。点击预测可查看原帖和依据，新消息可能调整或撤销预测。

线索主要来自第三方公开转录，可能遗漏或延迟。历史样本少，预测不会改动个人余额，也不能证明某个账号会得到重置。实际到账以新的账号读数为准。

[Data: codex-reset.com](https://codex-reset.com/) · [预测依据与局限](docs/FORECAST.md)

## 隐私和联网

- **账号用量**由本机客户端提供。程序检查 Codex 会话文件是否变化，不读对话正文。Claude Desktop 读取设置窗口的可访问文本和本机工作区信息。即使关闭后台同步，也可能检查 Claude Code 登录状态和本地账号、组织标识。
- **本机缓存**位于 `%LOCALAPPDATA%\AgentQuota`。偏好、公开消息和最近一次桌面快照在这里保存。Claude 桌面快照使用 Windows 当前用户的数据保护机制。状态行传递的额度只保留在当前会话的共享内存里。反馈问题时请遮挡账号和真实用量，无需发送令牌、登录文件或完整日志。
- **公开重置提醒默认联网**。公开查询使用固定地址和查询词，不附带你的额度或账号凭据。站点仍会收到 IP 等网络信息。右键关闭「重置提醒」可停用后续公开查询。
- 若想从第一次启动就关闭公开消息、Claude 后台同步和用量页自动刷新，请在解压目录运行 `.\AgentQuota.exe --passive`。仅对新进程生效，仍会执行 Codex 查询和命令行状态检查。自行配置的状态行也可继续运行。

## 从源码构建

在 Windows x64 上用 PowerShell 进入源码根目录，运行以下两行。构建脚本使用系统 .NET Framework 编译器、WPF 和 UI Automation，并执行本地界面及逻辑测试。无需下载 NuGet 包。

```powershell
.\build.ps1
.\out-v7\AgentQuota.exe
```

AgentQuota 是独立开发的第三方工具。客户端版本、页面语言、安装位置及服务可用性都可能影响读取。当前版本仅提供 Windows x64 构建，未指定开源许可证。

[安装与排错](docs/USAGE.md) · [数据与隐私](docs/PRIVACY.md) · [离线说明源文件](使用与隐私.html) · [版本记录](CHANGELOG.md) · [参考与许可状态](NOTICE.md)
