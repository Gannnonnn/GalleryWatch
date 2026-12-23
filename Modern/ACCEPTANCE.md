# Gallery Watch 2.0 本地验收记录

测试时间 2026-12-24。目标为 Windows x64、.NET 10、Windows App SDK 2.7.2 stable，独立目录运行。当前未达到发布条件，保留 1.9.1。

## 已验证

- WinUI 3 真实程序和 QA 项目编译成功。独立目录的主窗口已启动并正常关闭。此前部署缺失 App.xbf、MainWindow.xbf、Styles.xbf 与 GalleryWatch.pri，已加入构建目标，删除这四个产物后重新构建并验证。
- 在 150% 系统缩放下用 WinUI RenderTargetBitmap 捕获实际 XAML 根节点。截图来自 QA 版本和合成记录，不含真实库数据。浅色、深色、初次配置、窄窗口、多选、核验日志、五个设置分组和队列重复提交保护均已检查。截图不含 Windows 标题栏和网页内容。
- 11 条合成 EMM 记录、9 条待更新，搜索可缩为 1 条，选择 2 条。复查范围去重、核实失败保留旧值、链变更、已入库排除和无更新测试通过。新进程调回 --pending-gids 成功。已提交的模拟任务在队列中跳过。
- Python 回归使用隔离库副本。测试准备失败、写入中断后恢复、元数据合并、自选封面、仅数据库同步、CBZ 改名、临时文件过滤、内容变更、清理和模拟跨盘写入恢复。未在正式库执行覆盖。
- 独立部署目录拷贝至含中文和空格的路径并再次重命名，外部目录不变。两次均从其他工作目录启动，pending、missing、verify、other、resume、cleanup 均通过。后两项在无待恢复任务及无清理目标时验证。未在第二台电脑实测。

- 后续回归覆盖四步 SplitButton 布局、DPAPI 加解密、用户名及端口绑定、清除凭据、重复升级和 QA 目录隔离。模拟密码测试不含真实登录。

## 阻断与未验收

- WebView2 系统运行时已安装。真实 WinUI 控件初始化返回 0x8000FFFF，未取得 CoreWebView2。已试显式环境、默认环境指定程序内用户目录、英文短路径、独立缓存和临时路径。尚不能判定是运行环境限制还是控件集成故障。站点登录、Cookie 注入、在线 BT 与 Archive、补下和 GP 确认均不视为通过。未对外提交任务或付款。
- 未完整测试线上全库扫描、其他 DPI、辅助技术读屏、高对比度、全键盘路径和实际跨设备迁移。未发布发行包。

## 复现

在仓库根目录通过 PowerShell 运行。使用本地 .tools 下的开发 SDK 或系统 .NET 10 SDK。QA 只在独立的构建目录运行，禁止将正式用户配置复制进去。运行前确保没有启动旧 QA 实例。

```powershell
.\Modern\build.ps1 restore
.\Modern\build.ps1 qa
$dir=(Resolve-Path .\Modern\bin\QA\win-x64).Path
.\runtime\python.exe -B Modern/stage.py $dir
.\runtime\python.exe -B Modern/fixture.py $dir
Start-Process "$dir\GalleryWatch.exe" -ArgumentList '--qa','--browser-test' -WorkingDirectory $dir -Wait
Get-Content "$dir\qa.log" -Tail 12
.\runtime\python.exe -B test_library_update.py
.\Modern\build.ps1 publish
.\Modern\build.ps1 cleancheck
```

publish 原位更新本机使用目录，cleancheck 单独生成干净目录执行测试。正式验收后才允许从干净目录生成分发包。不要分享 QA 目录和用过的程序目录。
