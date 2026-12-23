# Gallery Watch
- Modern 为新版桌面项目。gui 保留 1.9.1 基线，禁止将其窗体或控件引入新版。业务基线包括 library_update.py、gui 下的 App、Queue、Settings、Integrated 和 Cookies。
- 采用稳定 Windows App SDK、C#、XAML、MVVM 和原生模板。按 DESIGN.md 迁移。任何新控件例外先记录替代方案，禁止自绘模拟、商业组件、实验 API、HTML 界面。WebView2 只用于真实站点交互。
- 扫描、下载、核验、入库必须分别手动触发。保留 GID 版本链、重复提交防护、GP 人工确认、原位更新、临时恢复和清理规则。禁止改动 EMM schema。不得把私有路径、凭据、日志及任务记录打包。
- 以程序所在目录解析内部路径。用户选择的外部库、数据库、下载目标和 BitComet 缓存用途不变。测试只写隔离副本，不实际购买、提交种子或改动用户库。
- x64 unpackaged、.NET 和 Windows App SDK self-contained。先运行 tools/prepare_runtime.py 并执行 Modern/build.ps1 restore、build、publish。发布前检查真实窗口、浅深及系统主题、高 DPI、窄宽布局、键盘和读屏，执行 Python 回归、断点恢复、移目录和干净启动测试。未通过不得发布。每次交付说明实际运行逻辑及未验证项。
- 本机更新统一运行 Modern/build.ps1 publish，经独立暂存目录和 upgrade.py 更新 GalleryWatch.cmd 指向的现有安装。保留用户配置、凭据、历史及缓存。不得清空现有安装、直接运行 QA 目录版代替用户版或打包正在使用的目录。
