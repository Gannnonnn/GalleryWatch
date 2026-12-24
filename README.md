# Gallery Watch

面向 Windows x64 的 EMM 漫画库更新工具。按 Gallery 版本关系检查更新，跟踪下载，核验整理后的 CBZ，再更新原书条目。

**2.0 开发预览** · WinUI 3 / C# / XAML + Python 后端。1.9.1 旧版代码可供对照。仓库提供源码，尚未发布 2.0 安装包。当前测试环境中 WebView2 初始化返回 `0x8000FFFF`，在线登录、下载和付费流程仍待验收。详见 [验收记录](Modern/ACCEPTANCE.md)。

![使用合成数据的多选界面](docs/images/selected.png)

## 操作流程

| 步骤 | 如何操作 | 边界 |
| --- | --- | --- |
| 1 检查更新 | 首次手动检查全库，批次中可只复查已有更新 | 只查询版本信息，复查不会发现范围外的更新 |
| 2 下载 | 选择条目，或从菜单下载尚未提交的更新 | 优先有效 BT，必要时转 Archive。确认 GP 花费后再继续 |
| 3 核验 | 将下载整理为下载目录顶层的 CBZ。多文件种子按原文件夹命名 | 未完成的 BT、页数不符和文件错误分别提示。必要时手动选择补下 |
| 4 入库 | 退出 EMM 和托盘进程，复核选择后执行 | 同页数仍检查内容。按核验结果替换原文件或仅同步数据库，成功后按设置清理 |

**入库会修改真实文件和数据库。** 请先用独立样例库确认兼容性。程序不保留长期备份。若中断，保留程序目录和暂存内容，恢复完成前不要启动 EMM 或改动路径。

[核验与日志](docs/images/verified.png) · [窄窗口](docs/images/narrow.png) · [设计规范](DESIGN.md) · [变更记录](CHANGELOG.md)

## 从源码启动

使用 Windows 10 2004（19041）或更新的 x64 系统、.NET 10 SDK、带 Tcl/Tk 的官方 Python 3.12 x64 和 PowerShell。首次还原需要访问 NuGet。网页交互需要 Microsoft Edge WebView2 Runtime。

在仓库根目录执行，第一条只需在缺少 runtime 时执行一次。

```powershell
py -3.12 -I -B tools/prepare_runtime.py
.\tools\test.ps1
.\Modern\build.ps1 restore
.\Modern\build.ps1 build
.\Modern\build.ps1 publish
.\GalleryWatch.cmd
```

`publish` 只在本机生成或原位升级 unpackaged、self-contained 目录。启动器指向 `Modern/bin/Release/net10.0-windows10.0.19041.0/win-x64/publish/GalleryWatch.exe`。升级前退出程序并处理未完成批次，保留原目录。新克隆不会自动带入其他目录的配置。

首次使用请填写下载目录、库根目录、EMM 数据目录和 BitComet 参数，按需导入自己的 Cookie。WebUI 密码可由 Windows 当前用户加密保存，更换用户、电脑、端口或用户名后需要重新输入。请勿分享使用过的程序目录。

## 源码导航

- [Modern](Modern/) 包含当前 WinUI 3 界面、设置、下载会话、构建和升级工具。
- [library_update.py](library_update.py) 负责核验、入库、恢复和清理。构建时由 [stage.py](Modern/stage.py) 提取后端。
- [gui](gui/) 保存 1.9.1 WinForms 实现。[使用说明](使用说明.txt) 是历史说明及构建输入。
- [legacy/cli](legacy/cli/) 保存早期命令行实现，独立于当前手动扫描流程。
- [贡献与测试](CONTRIBUTING.md) · [项目约定](AGENTS.md)

## 许可证

Gallery Watch 原创代码及文档采用 [GNU GPL v3.0 only](LICENSE)。允许使用、修改和商业分发。分发修改版时须遵守 GPLv3，提供二进制时须按许可提供对应源码。随附的第三方依赖保留各自条款。当前自包含包尚未完成分发许可核验，详见 [授权范围与发布检查](LICENSING.md)。
