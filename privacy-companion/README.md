# 浏览器站点隐私

Windows 本地小工具，帮助你在平时使用的 Chrome、Edge 或 Firefox 中管理网站授权和浏览记录。

## 安装与使用

1. 运行 `BrowserSitePrivacy-Setup-1.0.0.exe`，按提示安装到当前 Windows 账户。
2. 从开始菜单打开「浏览器站点隐私」。选择浏览器，确认网站域名，默认是 `claude.ai`。
3. 点「打开权限设置」。在浏览器中检查相机、麦克风、位置和通知，对不需要的授权选择「阻止」。多个浏览器个人资料分别管理自己的权限。
4. 点「打开历史记录」，在浏览器里搜索域名并核对条目。Firefox 可按 Ctrl+Shift+H。如果浏览器已开启历史同步，删除条目可能也会影响其他设备。

网站的账号菜单可用于确认目前登录的身份，并根据需要退出。打开过某一页面无法单独证明网站会话仍有效。本工具只打开浏览器的内置页面和复制设置地址，个人资料、网站数据以及设备标识由原浏览器管理。它不提供账号身份隔离。

安装路径为当前用户的 `%LOCALAPPDATA%\Programs\BrowserSitePrivacy`，可以从 Windows「设置 → 应用」卸载。它独立于 EnvGuardCC，升级时使用同名安装程序。版本 1.0.0 未做 Authenticode 签名。

## 从源码构建

Windows 上安装 PowerShell 7、.NET Framework 4.8 和 NSIS 3，解压源码，在此目录运行：

```powershell
./build.ps1 -MakeNsis 'C:/Program Files (x86)/NSIS/makensis.exe'
```

默认输出到 `dist`。构建过程会测试域名校验、浏览器内置页面地址，并校验安装程序中的可执行文件与已构建的文件逐字节一致。按需发布 `dist` 中的安装包、源码压缩包和 SHA-256 清单即可。
