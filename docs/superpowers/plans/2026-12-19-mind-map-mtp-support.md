# 思维导图支持 MTP 等虚拟文件夹 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 让思维导图在 MTP 设备（如 `\\?\Xiaomi 17 Pro\内部存储设备`）这类 Win32 打不开的文件夹里，像普通文件夹一样自动画出各层子节点，用户不需要任何额外操作。

**架构：** 思维导图按层加载子文件夹时调用 `ShellViewModel.ListFolderItemsAsync`，它只走 Win32（`FindFirstFileExFromAppSafe` + `Win32StorageEnumerator`），句柄无效时静默返回空列表，于是子文件夹被当成"已加载的空文件夹"。本计划把它拆成两层：Win32 列举（打不开时返回 `null`）与 StorageFolder 回退（`DangerousGetFolderWithPathFromPathAsync` 从设备根链式解析 + `UniversalStorageEnumerator` 列举）。Win32 打得开就完全沿用现状，只有打不开才走主列表已经在用的那条 WinRT 路线；回退只给思维导图用，递归筛选继续用 Win32-only 的原方法。

**技术栈：** C# / .NET 10、WinUI 3、现有 `Win32PInvoke`（CsWin32）、Windows.Storage（WinRT）、现有 `StorageFileExtensions` / `UniversalStorageEnumerator` / `FilesystemTasks` / `LogPathHelper`。

**规格：** 本计划自带设计依据（见下）；背景规格见 `docs/superpowers/specs/2026-12-05-mind-map-view-design.md`（思维导图视图）。

## 设计依据（已在插着设备的机器上核实）

一次性探针程序在 `C:\Users\win11\AppData\Local\Temp\opencode\mtpprobe`（不进仓库），结论：

1. **Win32 打不开 MTP 路径，而且立刻失败。** `[System.IO.Directory]::Exists('\\?\Xiaomi 17 Pro\内部存储设备')` 为 False；`EnumerateFileSystemEntries` 抛"未能找到路径的一部分"。设备本身在线（PnP 状态 OK，Shell 命名空间可见）。
2. **MTP 的 WinRT 项 `Path` 为空。** `StorageDevice.FromId` 的根与其子项的 `Path` 都是 `''`。应用因此用 `PathNormalization.Combine(currentStorageFolder.Path, 名字)` 拼出条目路径（`UniversalStorageEnumerator.cs:268`、`:289`），所以思维导图节点路径形如 `\\?\Xiaomi 17 Pro\内部存储设备\DCIM`。
3. **不能按路径直接解析 MTP 文件夹。** `StorageFolder.GetFolderFromPathAsync(<MTP 路径>)` 抛 `COMException`"指定的路径无效"。
4. **必须从设备根对象链式解析，这正是应用导航用的路线。** `DriveHelpers.cs:54-84` 对 `\\?\` 路径返回 `new StorageFolderWithPath(设备根 StorageFolder, rootPath)`；`StorageFileExtensions.cs:306-354` 在 `value.IsSubPathOf(rootFolder.Path)` 时从根逐级 `GetFolderAsync(组件名)`。探针验证：设备根 → `GetFolderAsync("内部存储设备")` 得到 31 项 → 再逐级 `GetFolderAsync(子项名)` 全部成功。
5. **自动加载的闸门不需要改。** .NET 10 下 `Path.GetDirectoryName('\\?\Xiaomi 17 Pro\内部存储设备\DCIM')` = `\\?\Xiaomi 17 Pro\内部存储设备`，等于工作目录，`MindMapLayoutPage.cs:902` 的 `ListsItemsBelowTheFolder` 判定为"不跳过自动加载"。
6. **MTP 文件夹会进入自动加载队列。** `MindMapNode.cs:121` 的 `IsRealDirectory` 只排除快捷方式、符号链接、联接、卷挂载点。

## 全局约束

- 不新增 `DllImport` / `ComImport`；Win32 与 WinRT 调用沿用现有封装。
- 改动文本文件保持 CRLF、遵循 `.editorconfig`；注释简洁，不复述 obvious code。
- 不新增用户可见文案，不动本地化资源。
- 日志里出现路径必须经 `LogPathHelper.RedactPath`。
- 不改变递归筛选（`CollectRecursiveItemsAsync` / `FillRecursiveFolderAsync`）的行为。
- 不新增人工超时：回退路径与主列表（`EnumFromStorageFolderAsync`）一致，只靠取消令牌。
- 构建命令：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`；`msbuild` 不在 PATH 时先进 VS DevShell，实例 ID 以 `vswhere` 实测为准。
- 界面验证只能在虚拟机里做；宿主机只构建、编排、投放、归档。
- 宣告完成前必须走 `.github/scripts/Build-Internal.ps1` 打包；改内部版本号前先问维护者；打包前先提交。

## 不做的事

- 不改 `ListFolderItemsAsync` 对递归筛选的语义（保持 Win32-only）。
- 不改 `ListsItemsBelowTheFolder`、`IsRealDirectory`、图标加载、文件/文件夹上限与显示层级。
- 不给思维导图加"要手动展开才加载"的降级：自动加载必须直接生效。

## 审查重点（Review Focus）

1. **加载中拔线 / 设备无响应**：不能崩溃、不能卡死界面；该文件夹显示为空；离开再进入能恢复。
2. **慢设备 + 深目录**：图必须边到边画（现有 120ms 定时重绘），离开页面或切换目录必须取消在飞的列举。
3. **本地盘与网络盘不能回归**：Win32 打得开时绝不触发 WinRT 回退。
4. **递归筛选不能回归**：`ListFolderItemsAsync` 行为与今天完全一致。
5. **"空文件夹"不能被当成"打不开"**：Win32 打开成功但没有条目时不得回退。

第 1、2 条由任务 3 的虚拟机清单验证；第 3、4、5 条由任务 1 的代码审阅点与任务 3 的清单共同验证。

---

### 任务 1：ShellViewModel 拆出 Win32 列举核并新增 StorageFolder 回退

**文件：**

- 修改：`src/Files.App/ViewModels/ShellViewModel.cs`（`ListFolderItemsAsync` 约 1622-1688、`OpenFolderFindHandle` 约 1690、超时常量约 221-224）

- [ ] **步骤 1：把现有方法体搬进可空的 Win32 列举核**

新增私有方法，签名固定为：

```csharp
private async Task<List<ListedItem>?> ListFolderItemsFromWin32Async(string path, CancellationToken token)
```

方法体就是现有 `ListFolderItemsAsync` 的全部内容，只有两处改动：

- 现有"句柄无效"的 `return [];`（约 1649-1650）改成 `return null;`。
- 其余 `return [];` 全部保持不变：打开超时（约 1644）、列举超时（约 1665）、两个 catch。

XML 注释写明：`null` 表示 Win32 根本打不开这个路径（虚拟位置如 MTP 就是这样），空列表表示打开成功但没有可显示的条目、超时或读取失败。

- [ ] **步骤 2：让原方法保持行为不变**

```csharp
internal async Task<List<ListedItem>> ListFolderItemsAsync(string path, CancellationToken token)
    => await ListFolderItemsFromWin32Async(path, token) ?? [];
```

签名、返回语义、异常与取消行为都不变；注释补一句"仅覆盖 Win32 可枚举的文件夹，递归筛选依赖这一点"。

- [ ] **步骤 3：新增带 StorageFolder 回退的方法**

```csharp
internal async Task<List<ListedItem>> ListFolderItemsWithStorageFallbackAsync(string path, CancellationToken token)
{
    var items = await ListFolderItemsFromWin32Async(path, token);

    return items ?? await ListFolderItemsFromStorageFolderAsync(path, token);
}
```

- [ ] **步骤 4：新增 StorageFolder 回退列举**

新增私有方法，签名固定为：

```csharp
private async Task<List<ListedItem>> ListFolderItemsFromStorageFolderAsync(string path, CancellationToken token)
```

要点（顺序与行为固定）：

- 整个方法体包在 `try` 里：先 `await storageFolderEnumerationGate.WaitAsync(token)`，`finally` 里 `Release()`；解析与列举都在闸门内。
- 解析：`var folder = await StorageFileExtensions.DangerousGetFolderWithPathFromPathAsync(path, workingRoot, currentStorageFolder);`（沿用导航用的链式解析，**不要**用 `BaseStorageFolder.GetFolderFromPathAsync(path)`，MTP 按路径解析会失败）。
- `folder.Item is null` 时返回 `[]`。
- 列举：`return await UniversalStorageEnumerator.ListEntries(folder.Item, folder, token, -1, GetPreloadIconSize(), intermediateAction: null!)`。
- 异常：`catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }`（让调用方的会话取消照常生效）；`catch (Exception ex)` 记一条 `App.Logger.LogWarning(ex, "Skipped a folder that only a storage folder could list: {Path}", LogPathHelper.RedactPath(path))` 后返回 `[]`。
- 不得给 `workingRoot`、`currentStorageFolder` 赋值。

- [ ] **步骤 5：新增并发闸门与常量**

放在现有超时常量旁：

```csharp
private const int MaxStorageFolderEnumerationsAtOnce = 3;
private static readonly SemaphoreSlim storageFolderEnumerationGate = new(MaxStorageFolderEnumerationsAtOnce, MaxStorageFolderEnumerationsAtOnce);
```

理由：MTP 每次列举都是一串设备往返，8 路并发（思维导图自己的闸门）可能把设备拖慢；3 是保守默认，评审时可调。

- [ ] **步骤 6：代码审阅点（对照"审查重点"）**

- Win32 句柄有效时没有任何路径会走到步骤 4 的方法。
- 打开超时（`handle is null`）不触发回退，避免对不可达的网络共享再等一轮。
- `ListFolderItemsAsync` 的行为与改动前逐条一致（递归筛选依赖它）。

- [ ] **步骤 7：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`

预期：无错误输出。此任务不改变任何调用方行为，思维导图与递归筛选都还走旧路径。

- [ ] **步骤 8：Commit**

```bash
git add src/Files.App/ViewModels/ShellViewModel.cs
git commit -m "Add a storage-folder fallback for listing folders Win32 cannot open"
```

---

### 任务 2：思维导图三处调用改用带回退的列举

**文件：**

- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（约 1054、1291、1335）

- [ ] **步骤 1：替换三处调用**

把三处 `shellViewModel.ListFolderItemsAsync(...)` 全部改成 `shellViewModel.ListFolderItemsWithStorageFallbackAsync(...)`，参数与周围的空路径判断、取消令牌、异常处理都不动：

- 按层自动加载（约 1052-1054）
- 手动展开 `ToggleNodeAsync`（约 1291）
- 操作后刷新 `RefreshFoldersAsync`（约 1335）

三处必须一起改，否则会出现"自动不出现、点了才出现"或"复制/重命名后图不更新"。

- [ ] **步骤 2：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`

预期：无错误输出。

- [ ] **步骤 3：Commit**

```bash
git add src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs
git commit -m "Load mind map folders through the storage-folder fallback"
```

---

### 任务 3：虚拟机验证与打包

**文件：** 无代码改动。

- [ ] **步骤 1：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`

预期：无错误输出。

- [ ] **步骤 2：在虚拟机里跑冒烟清单（设备已连接）**

宿主机不得启动被测应用；在客户机交互会话里逐条确认：

1. 打开 `\\?\Xiaomi 17 Pro\内部存储设备` 的思维导图：第一层出现，**不点击任何节点**，第二层及更深层自动补齐。
2. 手动折叠再展开某个已加载文件夹，行为与普通文件夹一致。
3. 把"显示层级"调大/调小，图按新层级自动重载。
4. 在某个子文件夹里重命名、复制、粘贴、删除，思维导图随之刷新。
5. 加载过程中拔出设备：不崩溃、不弹错误框，该文件夹显示为空；重新插上后离开再进入能恢复。
6. 加载过程中切换到别的文件夹再回来：没有旧结果画进新图。
7. 本地磁盘文件夹的思维导图与改动前一致（不产生 WinRT 回退）。
8. 递归筛选/搜索在 MTP 上仍按现状跳过虚拟文件夹（未因本次改动开始慢枚举）。

- [ ] **步骤 3：打包**

先确认工作区已提交，再运行 `.github/scripts/Build-Internal.ps1`（需要签名 MSIX 时不加 `-PortableOnly`）。脚本会跑全量单元测试，失败即中止。记录输出目录与产物路径。

- [ ] **步骤 4：用打包产物复验**

在虚拟机里用打包后的构建重跑清单第 1、5、7 条。
