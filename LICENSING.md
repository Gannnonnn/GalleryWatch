# Gallery Watch licensing

Copyright (C) 2026 Gannnonnn

Gallery Watch is free software. You can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, version 3 only (GPL-3.0-only).

Gallery Watch is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY, without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License in LICENSE for details.

This grant covers the original Gallery Watch code, scripts, documentation and screenshots in this repository unless otherwise stated. Third-party materials remain under their respective licenses.

## 授权范围

本项目原创内容仅采用 GNU GPL 第 3 版。未授予专有库链接例外。当前自包含构建随附专有组件，不能默认适用系统库例外。在有权授权的著作权人明确许可、确认兼容性或调整依赖之前，请勿对外分发该组合包。仅在本机编译测试不等于对外分发。

## 第三方组件与发布检查

本次检查基于 Windows x64 的本地构建、NuGet 包内条款和应用依赖清单。第三方代码保留各自的许可。下表记录当前构建，升级依赖后须重新核对。

| 组件 | 核查结果与分发要求 |
| --- | --- |
| .NET Runtime 10.0.16、ProtectedData 10.0.0、System.Numerics.Tensors 9.0.0 | MIT，保留版权、许可和随附的第三方声明。 |
| CPython 3.12 x64 | Python 本体采用与 GPL 兼容的 PSF 等条款。随附 runtime/LICENSE.txt 和 Tcl/Tk 声明。另行核对 OpenSSL、VC 运行库等随附文件。 |
| Microsoft.Web.WebView2 1.0.3719.77 | SDK 包为 BSD 三条款式许可，保留 LICENSE 和 NOTICE。浏览器运行时由系统另行提供，不在本包内分发。 |
| Windows App SDK 2.7.2（含 WinUI 3）及 Windows ML 2.5.103 | 以实际 NuGet 包中微软许可第 3 节为准。允许按条件分发指定文件，要求应用提供实质功能、分发方及最终用户接受相应保护条款，并规定赔偿责任及商标限制。不得将微软代码改授 GPL。 |
| Microsoft.Windows.SDK.NET.Ref 10.0.19041.57 | 包元数据指向 [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL)。发布前逐项核对投影程序集、WinRT、DirectML、ONNX 及其他原生文件的再分发权和声明。 |
| BitComet | 仅通过 WebUI 通信，未捆绑其程序。 |

### 公开二进制包前

1. 从干净环境构建，核对实际文件与 `licenses/` 清单。打包脚本收集 NuGet 包根目录声明及程序许可，不能代替逐项审核。不得分发开发 SDK、用户配置或已使用的安装目录。
2. 对微软可再分发组件落实必要的条款接受流程。只复制许可文件不足以证明已满足该要求。第三方限制仅适用于其组件，不能附加到 Gallery Watch 的 GPL 代码。
3. 在下载二进制的同一页面免费提供对应版本完整源码、构建和安装脚本，包含所需的修改与许可声明。不要只链接不断变化的 main 分支。
4. 对外发布仍须通过 [功能验收](Modern/ACCEPTANCE.md)。本记录没有批准任何二进制发布。

参考 [GNU GPLv3](https://www.gnu.org/licenses/gpl-3.0.html)、[GNU 链接例外说明](https://www.gnu.org/licenses/gpl-faq.html#GPLIncompatibleLibs)、[Python 许可](https://docs.python.org/3.12/license.html)。
