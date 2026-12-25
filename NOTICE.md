# 项目说明

AgentQuota 是独立的第三方桌面工具。产品名称与商标归相应权利人所有。本项目未指定开源许可证。

## 公开数据与实现参考

- [Data: codex-reset.com](https://codex-reset.com/) 提供公开重置线索和观测记录。[开发者说明](https://codex-reset.com/developers) · [其他来源](docs/PRIVACY.md)
- [Codex App Server](https://learn.chatgpt.com/docs/app-server) 与 [Claude Code 认证说明](https://code.claude.com/docs/en/authentication) 提供本地客户端接口和账号配置背景。
- [Claude 套餐与用量页](https://support.claude.com/en/articles/9797557-usage-limit-best-practices) 和 [Claude Code 状态行](https://code.claude.com/docs/en/statusline) 说明各类窗口与可选字段。
- [Claude Agent SDK 更新记录](https://github.com/anthropics/claude-agent-sdk-typescript/blob/d4a2192f785bdfd1b2e7a0f561ce1ed2b4986b1f/CHANGELOG.md#L1313-L1316) 提供实验性用量查询的背景。
- [dsh-usage-mini](https://github.com/teethyachi/dsh-usage-mini/blob/006de8a115ca886268fab39651bb789ba6147ea6/lib/client.js#L534-L567) 和 [dsh-plugin-subscriptions](https://github.com/V1ki/dsh-plugin-subscriptions/blob/3aef10b10e8f4ae55819f66e7965e8defceccb4f/src/providers/pool-usage.ts#L23-L33) 是区分界面、用量来源与刷新周期的设计参考。AgentQuota 无需安装这些项目。
