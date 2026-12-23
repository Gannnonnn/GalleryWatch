# Gallery 更新监测

本工具针对当前 EMM 漫画库设计。仅查询来源的版本元数据，不下载图片、不写 EMM 数据库、不删除或替换文件。

## 使用方法（PowerShell，在 `legacy/cli` 目录中执行）

日常使用时不需要输入命令：双击 `scan.cmd` 执行一次全库扫描并打开报告；双击 `open.cmd` 查看上一次报告；双击 `check.cmd` 选择手动下载的 ZIP/CBZ（也可将文件拖到 `check.cmd` 上）。默认只手动扫描，不安装任何常驻进程或定时任务。

```powershell
powershell -ExecutionPolicy Bypass -File .\monitor.ps1 inventory
powershell -ExecutionPolicy Bypass -File .\monitor.ps1 scan --open-on-new
powershell -ExecutionPolicy Bypass -File .\monitor.ps1 open
```

`inventory` 只读本地库；`scan` 扫描所有有可识别来源 ID 的记录，输出 `data/dashboard.html` 与 `data/updates.csv`。每批最多 25 个，分批等待并保存进度。全库首次扫描需要几分钟。若全库扫描中断、库内来源列表未改变，在 24 小时内重新运行可复用已经成功查询的批次。`scan --limit 5` 可测试连通性，但不计为完整扫描。若来源 API 不可达或返回错误，会在报告中明确显示，不能据此断定没有更新。无需向工具提供网站登录凭据。

### 可选的定时监测（默认不启用）

```powershell
powershell -ExecutionPolicy Bypass -File .\schedule.ps1 install
```

每六小时运行一次，电脑需开机且当前用户已登录。发现一个或多个新的待下载任务时打开本地报告。不会重复弹出已知任务。卸载定时任务：

```powershell
powershell -ExecutionPolicy Bypass -File .\schedule.ps1 remove
```

## 手动下载后的查重

在尚未把新版导入 EMM 之前，执行（将路径和 GID 替换为实际值）：

```powershell
powershell -ExecutionPolicy Bypass -File .\monitor.ps1 check '.\example.cbz' --gid 123456
```

`--gid` 对应报告里的**新版 GID**。如果仅想全库查找完全相同的图片集合，可以省略该参数。

- `duplicate_content`：库内已存在同一批图片（包括图片重排序），不要重复导入。
- `target_already_in_library` / `already_in_library`：该来源 ID 或文件已经入库。
- `replacement_candidate`：已确认版本链、实际图片数匹配、旧版全部图片按原顺序保留、新版有新增页，可以考虑在 EMM 中手动替换。仍不自动删除文件。
- `manual_review`：修订、重压、图片数变化、多个旧版或其他不确定情况，需要自己核实。若另一档案与候选文件至少共享 3 张完全相同的图片，且达到较小档案页数的 90%，也会列为高重叠疑似重复。若存在无法访问的库内档案，亦不会宣称全库查重完整。
- `no_exact_duplicate_found`：未发现相同图片集合；不等于没有重新编码的相似版本。

## 判定及边界

- 根据官方元数据 API 的 `first_gid` 和 `current_gid` 判定版本关系；目标必须独立查询并确认属于同一版本链，不依赖标题相似度。
- EMM 源链接缺失或无效的条目不能自动监测；导入新版并完成 EMM 元数据标注后，下次扫描会自动将原任务标记为新版已入库。
- 查重先用压缩包的 CRC 和长度进行候选筛选，再以 SHA-256 逐页确认。ZIP/CBZ 原生读取，非 ZIP 压缩包（包括伪装为 CBZ 的 RAR）可调用已安装的 7-Zip 从标准输出读取，不解压到磁盘。首次检查建立本地签名缓存，后续检查复用未修改文件的签名；重压、翻译、裁剪或修订图片不会被误判为可无损替换。页数仅计可识别图片格式，不包括视频。部分档案需要人工核验。
- 不自动写 EMM，不自动删除文件。所有状态与报告位于本工具 `data` 子目录（包含本地标题、路径和来源 ID，请勿公开分享）。如需清空监测历史，可在停止扫描后自行移走该子目录。
- 本地报告的通过不证明下载文件与线上全部内容逐字节一致；应从可信来源手动下载并核对版本 GID。新版的标题、分类、标签由 EMM 自身管理。
- 官方 API 文档：https://ehwiki.org/wiki/API
