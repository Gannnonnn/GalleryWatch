# Gallery Watch 桌面设计与迁移表

以 Microsoft WinUI Gallery 中 NavigationView、ListView、SplitButton、ContentDialog、NumberBox、InfoBar 为交互基准。
https://github.com/microsoft/WinUI-Gallery/tree/main/WinUIGallery/Samples
https://learn.microsoft.com/windows/apps/develop/ui/controls/listview-and-gridview
https://learn.microsoft.com/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps

| 1.9.1 来源 | 用户操作与约束 | WinUI 实现 |
|---|---|---|
| App.cs | 全库检查、仅复查、取消、保留失败记录 | CheckBox、AppBarButton、ProgressBar |
| App.cs / Integrated.cs | 搜索、15 种筛选、原版与新版、GID、页数、状态、双击 | TextBox、ComboBox、ListView、Grid、MenuFlyout |
| Queue.cs | 下载所选、未下载候选、全选清空、补下 | SplitButton、ContentDialog、多选 ListView |
| Queue.cs / Cookies.cs | 本地登录、原图报价、重试跳过、停止、提交保护 | PasswordBox、WebView2、Button、ContentDialog |
| Integrated.cs | 核验、待整理、选可入库或仅同步、确认覆盖 | AppBarButton、ContentDialog、ListView |
| Integrated.cs | 进度、耗时、日志、清理副本、恢复 | ProgressBar、TextBlock、Expander、Button |
| Settings.cs | 目录、下载、请求节奏、清理、默认值 | NavigationView、Expander、文件夹选择器、NumberBox、CheckBox |
| Cookies.cs | Netscape 导入、当前用户加密 | FileOpenPicker、InfoBar |
| Python worker | 核验令牌、错误、逐项状态、恢复 | UTF-8 JSON 行协议，后台读取，返回 UI 线程 |

## 原生控件取舍
原 DataGridView 用于只读浏览和批量选择，无单元格编辑需求。采用原生虚拟化 ListView，Extended 选择，Grid 对齐列。窄窗口合并次要字段，详情保留完整路径和标识。无需第三方 DataGrid。主流程使用四个带编号的 SplitButton，宽屏从左至右，窄屏分两行。低频命令归入各自步骤的 MenuFlyout。Tab、方向键、Ctrl/Shift、Enter 和上下文菜单提供键盘路径。

## 视觉规范
共享 Styles.xaml，仅引用系统 ThemeResource、默认字体层级和控件模板，使用 4 的倍数间距，保留系统焦点、禁用和高对比状态。操作以更新列表为中心，设置单独导航，队列只在下载时创建。主题立即预览，保存后保留。状态以文字和进度反馈，危险操作默认取消。
## WebUI 登录

凭据仅发往配置的本机 BitComet。保存时用 Windows DPAPI CurrentUser 加密，附加上下文绑定用户名及端口。设置页只显示已保存状态，清除密码后需保存设置。交互登录勾选记住时，验证成功才写入。不得在日志或分发包中放入个人配置。
