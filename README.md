# EnvGuardCC 桌面守护版

这是基于 [EnvGuardCC v0.3.4](https://github.com/AACS111/EnvGuardCC/tree/v0.3.4) 独立维护的社区版。Windows 用户可以在一个工作台里核验网络、按需启动 Claude Desktop、在网络异常时收到弹窗，以及管理浏览器的网站权限。

## 下载

| 电脑 | 安装入口 | 能用的功能 |
| --- | --- | --- |
| Windows 10 / 11，x64 | [下载 Windows 桌面守护版安装包](https://github.com/songhaiyang0409-pixel/EnvGuardCC-DesktopWatch/releases/download/v0.3.4-watch.4/EnvGuardCC-DesktopWatch-Setup-0.3.4-watch.4-x64.exe) | 环境检测、桌面守护、浏览器隐私入口。安装到当前 Windows 用户，需要 Edge WebView2 和 .NET Framework 4.8。 |
| Mac，M 系列芯片，macOS 13 或更新 | 从[上游正式发布页](https://github.com/AACS111/EnvGuardCC/releases/tag/v0.3.4)下载 `EnvGuardCC-0.3.4-arm64.dmg` | 原版工作台、网络检测和 TUN 路由核验。此社区版的按需守护和异常弹窗目前只在 Windows 上运行。 |
| Intel Mac | [上游安装包清单](https://github.com/AACS111/EnvGuardCC/releases/expanded_assets/v0.3.4) | v0.3.4 没有 Intel 或通用安装包。 |

Windows 安装包未做代码签名。可在[本版发布页](https://github.com/songhaiyang0409-pixel/EnvGuardCC-DesktopWatch/releases/tag/v0.3.4-watch.4)核对 SHA-256，也可下载便携 ZIP。

## Windows 第一次使用

1. 打开自己的代理客户端，确认它支持 TUN 虚拟网卡。保留平时使用的规则模式与节点。启动「EnvGuardCC 桌面守护版」，确认本机服务已连接，按概览里的提示准备 TUN、开启环境防护。
2. 进入 **设置 → 桌面守护**，点击 **检测本机基线**。核对本机出口、路由和 DNS 后确认并启用。只在本机使用代理时，保留「代理仅供这台电脑使用」。
3. 需要平时待机、打开 Claude 时才开始保护，就勾选 **按需使用**。下次登录 Windows 后由轻量监听器等待。Claude Desktop 自己的开机启动可在 Windows 启动应用中关闭。
4. 从开始菜单点 **安全打开 Claude**。此入口等新的出口和 DNS 检查通过才启动桌面端。使用结束点 **设置 → 桌面守护 → 结束使用并恢复网络**。守护撤销自己对 TUN 的临时改动，原本开着的 TUN 可继续供其他软件使用。

打开工作台可以查看状态。按需会话沿用云梯当前的代理模式与节点；其他客户端请先自行启用 TUN。单纯查看网络用“复检”即可。“检修本机网络”在受支持的云梯配置上会将模式切到全局，并改写 TUN 和 DNS。需要一直使用规则模式时，请用“复检”，不要点这项检修。

## 检测范围

普通 Claude 图标由监听器在进程出现后发现。从这个入口启动可能先发出请求。守护发现网络或 DNS 偏离基线后，会尝试退出当前用户可识别的 Claude Desktop 并弹窗。监测按间隔采样，断线到退出之间可能仍有流量；Claude Code 的终端进程由使用者管理。采样周期、支持的入口以及升级与恢复步骤见[桌面守护指南](docs/desktop-network-watch.md)。

在 **设置 → 浏览器隐私** 中选 Chrome、Edge 或 Firefox，将设置地址复制到要管理的浏览器，核对网站已获准的位置、摄像头、麦克风或通知权限。只需要这个功能的 Windows 用户，也可以单独使用[浏览器站点隐私工具](privacy-companion/README.md)。

## 开发与来源

- [社区版构建说明](docs/community-release.md)提供依赖、构建和验证命令。
- [上游原版说明](docs/upstream-README.md)说明 EnvGuardCC 的原有功能和平台差异。
- [Mac 适配交接](docs/macos-handoff.md)列出在另一台 Mac 上安装原版、适配守护和实测的步骤。
- 上游许可为 MIT，原署名为 `Copyright (c) 2026 yacuo / CheckCC`。再分发须保留版权与许可声明。独立隐私工具及随包第三方组件保留各自声明。[项目许可证](LICENSE) · [隐私工具许可证](privacy-companion/LICENSE)
