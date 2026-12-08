# 从源码构建 Windows 桌面守护版

DesktopWatch 的发布包包含上游 Windows 桌面外壳、本仓库的工作台和用本仓库 C# 源码编译的守护程序。此构建仅支持 Windows x64。要给 Apple 芯片的 Mac 安装上游原版，请参阅[上游发布页](https://github.com/AACS111/EnvGuardCC/releases)。

## 本地构建

使用 Windows x64、PowerShell 7、Node.js 22、pnpm 10.34.5 和 NSIS 3。构建脚本还会调用 Windows 自带的 .NET Framework 4.x x64 C# 编译器。从本仓库干净检出的根目录运行以下命令；如果 NSIS 安装在其他位置，请调整 `$makeNsis`。

```powershell
pnpm install --frozen-lockfile
node --test scripts/check-on-demand.mjs scripts/check-desktop-network-watch.mjs scripts/check-watch-updates.mjs

$official = Join-Path $env:TEMP 'EnvGuardCC-v0.3.4-Windows-x64.zip'
Invoke-WebRequest 'https://github.com/AACS111/EnvGuardCC/releases/download/v0.3.4/EnvGuardCC-Windows-x64.zip' -OutFile $official
$makeNsis = Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe'
./scripts/package-watch-windows.ps1 -OfficialZip $official -MakeNsis $makeNsis -OutputDirectory ./dist
Get-FileHash -Path ./dist/*.exe, ./dist/*.zip -Algorithm SHA256
```

打包脚本首先检查上游 v0.3.4 便携 ZIP 的 SHA-256 为 `e6ac8e7a5a695bd39b727688c68d52b5885b2661ff8d49621908dd03a7d2ead9`。之后它重新构建网页和守护进程，生成同版本的 Windows 安装器和便携 ZIP。便携包的 `backend/watch-build.json` 记载上游包、外壳和守护程序的摘要。构建时写入时间戳，使用文件摘要核验同一次构建的产物。[上游 v0.3.4 下载与校验值](https://github.com/AACS111/EnvGuardCC/releases/tag/v0.3.4)

## 自动构建和发布验收

在 GitHub Actions 选择 **DesktopWatch Windows build → Run workflow**，或向 `main`、`develop` 发起拉取请求。工作流在临时 Windows 主机上构建、安装并比对安装版和便携版的外壳与守护程序摘要，然后在安装版运行故障模拟自检。成功后可在该次 Actions 运行的 **Artifacts → desktopwatch-windows-x64** 下载 EXE、ZIP 和这次构建的 `SHA256SUMS.txt`。这些附件保留 14 天。

GitHub Releases 由维护者单独发布。发布前，在独立 Windows 测试账户完成手动启动、异常断开与可见弹窗、恢复、升级和卸载验收。对准备发布的那一份 EXE、ZIP 重新核实摘要，然后用新的守护版版本号创建 GitHub Release 并附上校验文件。已有版本仍指向原来通过验收的二进制文件。
