# AI 名称翻译与摘要（AI Name Translation & Summary）— 功能规格

日期：2026-12-12
状态：已批准（2026-12-12；原型已体验，尚未实现）
原型：`docs/prototypes/ai-name-translation/index.html`（浏览器直接打开，1:1 还原 Files / WinUI 3 视觉与控件尺寸，全流程可点击）
后续：§5.4 / §5.5（AI 服务配置与请求形状）已被 `2026-12-13-ai-service-presets-design.md` 取代（双服务槽、预设模板、内置示例服务、流式）；其余章节仍然有效。

## 1. 意图与背景

用户诉求：打开一个陌生的文件夹时看不懂里面的外文名称。希望用 AI 把文件夹名、文件名翻译成自己看得懂的语言，并让 AI 说明这个文件夹大致是干什么用的。翻译是主要需求，摘要是第二维度。

现状（代码事实，已核对）：

- **详细视图的列是声明式的**：`DetailsLayoutColumnDefinition` 记录 + `DetailsLayoutColumnDefinitions.BuiltIn` 列表（`src/Files.App/Data/Items/DetailsLayoutColumnDefinitions.cs`），列 id 在 `src/Files.App/Data/Items/DetailsLayoutColumnIds.cs`。带 `GetText` / `TextProperties` 的列由 `DetailsLayoutRowPanel` 在代码里生成 TextBlock 单元格，并订阅 `ListedItem.PropertyChanged` 自动刷新（`src/Files.App/Views/Layouts/DetailsLayoutRowPanel.cs` 的 `SyncGeneratedCells` / `RefreshGeneratedCells` / `_textProperties`）。**新增两列不需要改 XAML 模板**。
- **排序**：`ColumnValueHelper.GetValue` 按列 id 取值（`src/Files.App/Utils/Storage/Collection/ColumnValueHelper.cs`），`SortingHelper` 用它做按属性排序（`src/Files.App/Utils/Storage/Collection/SortingHelper.cs:105-106`）。加两个 case 即可让新列可排序。
- **列可见性**：详情页持有自己的 `ColumnsViewModel` 实例（`src/Files.App/Views/Layouts/DetailsLayoutPage.xaml.cs:70`）。页面自己就是用 `GetColumn(id).Show()/Hide()` 或给 `UserCollapsed` 赋值来切列的（`src/Files.App/Data/Items/DetailsLayoutColumnItem.cs`：`UserCollapsed` 的 setter 与 `Show()`/`Hide()` 都会调 `UpdateVisibility()`，发出 `Length*` / `Visibility` 通知）。`ColumnsViewModel.SetColumnVisibility` 对内置列也只是给 `UserCollapsed` 赋值。**动作类要改的是当前详情页实例**，而 `IBaseLayoutPage`（`src/Files.App/Views/Layouts/IBaseLayoutPage.cs`）不暴露 `ColumnsViewModel`，需要新增访问通路。
- **命令与工具栏**：`[GeneratedRichCommand]` + `IToggleAction` 的动作类（模板：`src/Files.App/Actions/Show/ToggleInfoPaneAction.cs`），命令名 = 类名去掉 `Action` 后缀，由 `CommandManagerGenerator` 自动注册。**主工具栏是 `src/Files.App/UserControls/Toolbar.xaml`**（`NavigationToolbar.xaml` 是导航/地址栏，不放文件操作按钮）；其按钮由 `ToolbarDefaultsTemplate.DefaultItemsByContext`（`src/Files.App/Data/Items/ToolbarSections.cs`）数据驱动生成，并可被用户在设置里自定义；渲染器支持开关型命令（`Toolbar.xaml.cs:401-455` 的 `CreateToggleButton` 绑定 `cmd.IsOn`）。要让新按钮默认出现，应往 `DefaultItemsByContext` 加条目，而不是硬编码 XAML。
- **设置**：契约形如 `I*SettingsService : IBaseSettingsService, INotifyPropertyChanged`（例：`src/Files.App/Data/Contracts/IDevToolsSettingsService.cs`），实现继承 `BaseObservableJsonSettings`，在 `src/Files.App/Helpers/Application/AppLifecycleHelper.cs` 注册；不必加进 `IUserSettingsService`（DevTools / Actions / FileTags 就不在）。**新增的持久化值类型必须登记到 `UserSettingsJsonSerializationContext`**（`src/Files.App/Services/Settings/UserSettingsService.cs:12-48`），否则序列化失败。新增设置页要改 4 处：`SettingsPageKind.cs`、`SettingsPageViewModel.cs:40-48`、`SettingsPage.xaml.cs:133-141`、`SettingsSearchIndexer.cs:19-27`；模板见 `DevToolsPage.xaml` / `DevToolsViewModel.cs`。
- **本地化**：只在 `src/Files.App/Strings/en-US/Resources.resw` 加 `<data name="X">`，`Strings.X` 由源生成器自动产出；XAML 里用 `{helpers:ResourceString Name=X}`。
- **凭据**：唯一现成的秘密存储是 `PasswordVault` 封装 `src/Files.App/Helpers/CredentialsHelpers.cs`，GitHub PAT 在用（资源名常量在 `src/Files.App/Utils/Git/GitHelpers.cs:73-77`，实际调用分布在 `GitHelpers.cs` 与 `src/Files.App/Services/Git/LibGit2Service.cs`）。注意 `CredentialsHelpers` 只有 `GetPassword` 吞异常，**`SavePassword` / `DeleteSavedPassword` 没有 try/catch**——包一层异常处理是本功能的新增工作。**用户设置是明文 JSON，并且支持导出/导入**——API Key 绝不能进设置服务。
- **便携版**：`PortableAppRuntimeEnvironment.SupportsSystemIntegration => false`（`src/Files.App/PortableAppRuntimeEnvironment.cs:24`），MSIX 版为 `true`。凭据库在便携版是否可用必须实测；设计上必须能在拿不到凭据库时照常工作。
- **本地 AI 先例**：`src/Files.App/Utils/Storage/Search/NaturalLanguageSearch.cs` 用 Windows AI 内置模型做自然语言搜索。它的形状值得照搬：提示词常量模板、`SemaphoreSlim` 超时锁、宽容 JSON 提取、失败返回 `null` 而不抛异常。**但它的可用性探测在便携版直接判不可用（`NaturalLanguageSearch.cs:69-73`），本功能必须反过来：便携版可用，只是 Key 不落盘。**
- **HTTP 先例**：`GitHubUpdateService`（静态 `HttpClient` + 5 秒超时）与 `GitHelpers` 的设备码轮询。**没有任何重试、限流或缓存层**，需要自己设计。
- **落盘目录**：`Constants.LocalSettings`（`src/Files.App/Constants.cs`）只是一组文件名常量，不是目录。真实目录来自 `AppRuntime.Current.SettingsDirectory` / `CacheDirectory`（便携版为 `<安装目录>/Data/{settings,cache}`，见 `PortableAppRuntimeEnvironment`）。
- **取消/去抖的现成写法**：`InfoPaneViewModel` 的 `CancellationTokenSource` + 单调版本号 + 先取消再启动（`src/Files.App/ViewModels/UserControls/InfoPaneViewModel.cs`）。
- **可直接复用的现成资产**：`src/Files.App/Helpers/LruCache.cs`（线程安全、带容量与最近使用淘汰——用于翻译缓存）、`src/Files.App/Utils/Storage/Helpers/TextFileEncoding.Decode`（文本解码，与预览一致）、`AppLanguageHelper.SupportedLanguages` / `PreferredLanguage`（目标语言选项与默认值）、`src/Files.App/Services/Update/GitHubReleaseParser`（用 `JsonDocument` 读回复的既有做法）、`AtomicFile.WriteAllText` + `src/Files.App/Utils/Rename/RenamePresetStore`（带源生成上下文的 JSON 文件读写）。**不新增同类实现。**

## 2. 目标、非目标、反目标

**目标**

1. 详细视图新增两列「翻译名」「AI 摘要」，只读显示。
2. 工具栏按钮：开始翻译 / 停止翻译。
3. 用户自配 AI 服务：URL、Key、模型名称、接口类型；支持本地模型服务（Key 可留空）。
4. 结果缓存，重复打开同一个目录不重复计费。

**非目标**

- 不重命名、不以任何方式修改磁盘上的文件或文件夹名；不修改文件内容。
- 不解析 PDF / Office / 图片内容；不读二进制文件内容。
- 不递归子文件夹，只处理当前目录的条目。
- 不覆盖详细视图以外的布局（网格、卡片、列、思维导图）。
- 不覆盖搜索结果、回收站、FTP、zip 内条目（非普通本地目录页不提供本功能）。
- 不做后台预取、自动刷新或文件夹监听。

**反目标（做错即失败）**

- API Key 出现在 `user_settings.json` 或设置导出文件里。
- 任何情况下改动磁盘上的名称。
- 未经用户点击就自动向外部服务发请求（隐私与花费）；缓存回填只能读本地文件，而且只有用户点了「开始翻译」或「生成 AI 摘要」才会显示译文。
- 切换目录后旧请求继续跑，或把结果写回已经卸载的条目；一个标签页的操作取消另一个标签页的请求。
- 一批里个别条目出问题，导致整批的翻译结果都丢掉。
- 硬编码 XAML 绕过工具栏定制体系。

## 3. 术语

| 术语 | 含义 |
| --- | --- |
| 翻译名 | AI 把条目显示名译成目标语言后的文本；已是目标语言则原样返回 |
| 摘要 | AI 对该条目用途的一句话描述 |
| 批次 | 一次请求里打包的若干条目 |
| 翻译会话 | 某个页面（标签/窗格）上正在跑或已跑完的一轮翻译及其取消令牌 |

## 4. 维护者已确定的需求（对话确认）

| # | 需求 | 依据 |
| --- | --- | --- |
| R1 | 目的是便于理解陌生文件夹 | "翻译功能是便于理解陌生文件夹" |
| R2 | 翻译之外还需要 AI 摘要，描述文件夹大致作用；两者是两个维度，翻译更重要 | "摘要与翻译是两个维度的东西. 翻译更重要一些" |
| R3 | 只读，不改名，列表多一列 | "不改名, 只是多一列翻译后的名称" |
| R4 | 两列：翻译名 + AI 摘要 | "翻译名, AI识别摘要 两列." |
| R5 | 服务配置四项：URL、Key、模型名称、接口类型；支持本地模型服务 | "填url, key, 模型名称, 接口类型. 也要支持本地模型服务;" |
| R6 | 工具栏按钮：开始翻译、停止翻译 | "工具按钮可以操作: 开始翻译, 停止翻译" |
| R7 | 文件摘要由用户自己点击触发，平时不主动识别 | "文件摘要用户自己点是否要识别, 平常不去主动识别, 由用户自己触发." |
| R8 | 范围确认：文件夹摘要看子项名字；文件摘要由用户触发，文本类文件读开头几 KB，其余类型只看名字/扩展名/大小；目标语言可设、默认跟随界面语言；结果按"路径 + 名字 + 目标语言"缓存 | 助手提出，维护者回"好" |

## 5. 由助手提出的设计（可推翻）

### 5.1 两列的落点

- 列 id：`Files.Ai.TranslatedName`、`Files.Ai.Summary`（加到 `DetailsLayoutColumnIds`）。
- 列定义（加到 `DetailsLayoutColumnDefinitions.BuiltIn`，紧跟 `Name` 之后）：

  | 列 | 表头资源键 | 默认宽 | 默认可见 | 取值 |
  | --- | --- | --- | --- | --- |
  | 翻译名 | `AiTranslatedNameColumn` | 220 | 否 | `item.TranslatedName` |
  | AI 摘要 | `AiSummaryColumn` | 320 | 否 | `item.AiSummary` |

  两列都带 `TextProperties`，让单元格随属性变化自动刷新；摘要列带 `GetToolTip`，文本被裁剪时显示全文。
- 数据：给 `ListedItem`（`src/Files.App/Data/Items/ListedItem.cs:22`，`ObservableObject`）加 `TranslatedName` / `AiSummary` 两个 `SetProperty` 属性。Git 列用接口是因为只有 Git 条目才有这两项；这两列所有条目都有，所以放基类，一次覆盖 `RecycleBinItem` / `FtpItem` / `ShortcutItem` / `ZipItem` / `LibraryItem` / `GitItem`。
- 排序：`ColumnValueHelper.GetValue` 加两个 case，两列按文本排序。
- 可见性：两列默认隐藏（`IsVisibleByDefault: false`）；点「开始翻译」时在**当前详情页实例**上把两列的 `UserCollapsed` 置为 `false`（`ColumnsViewModel.GetColumn(id)` + `DetailsLayoutColumnItem` 的通知），让两列出现。列可见性本身就是每文件夹的列偏好，所以这两列会随该文件夹记住；用户可在列自定义里随时关掉。
- 范围：只在详细信息视图存在（列系统即详细视图的机制）；非普通目录页按钮不可用，两列按列偏好显示（默认隐藏）。

### 5.2 工具栏按钮、会话作用域与运行状态

- 新建 `TranslateNamesAction`（`[GeneratedRichCommand]`、`IToggleAction`），命令名自动成为 `Commands.TranslateNames`。
  - `IsOn` = **当前页面**正在翻译（翻译或按需文件摘要在跑）；`Label` 在「开始翻译」/「停止翻译」之间切换；图标不随状态切换（现有命令体系不转发图标变化）。
  - `IsExecutable` = 运行中（保证「停止」始终可达）**或**（已填 URL 与模型名称（Key 可为空，本地服务不需要）**且**当前页是普通本地目录页 **且**当前布局是详细信息视图）。非详细信息视图下不提供：点下去会发出请求并计费，却看不到结果。
- 位置：主工具栏 `Toolbar.xaml`，默认项登记到 `ToolbarDefaultsTemplate.DefaultItemsByContext`（放进 `AlwaysVisibleContextId` 或最贴切的上下文），走现有的数据驱动 + 用户自定义体系，不硬编码 XAML。精确位置与图标留给建造者。
- **会话作用域 = 每个页面（标签/窗格）一份**：`IsOn`、进度与取消令牌都按页面保存。停止只停当前页；切换标签不算"切换目录"，不影响别的页面的在途请求。动作类需要拿到当前页的会话（新增访问通路，见 §7）。
- 开始：显示两列 → 收集当前目录条目 → 命中缓存的直接填（不发请求）→ 剩余条目分批发请求 → 结果逐条写回 `ListedItem`，单元格自动刷新。
- 停止：`CancellationTokenSource.Cancel()`；已拿到的结果保留，未完成的条目保持空白。
- 再次开始 = 续翻：已有结果的条目跳过。
- 当前页切换目录、刷新、再次点击开始：先取消本页上一轮，再启动新一轮（照搬 `InfoPaneViewModel` 的 CTS + 版本号写法），避免把结果写回已卸载的条目。
- 进度与失败：按钮 tooltip 显示「已翻译 n / m」；单条失败时单元格留空，tooltip 显示失败原因。不接入 StatusCenter（先不碰长任务中心）。
- 翻译与文件夹摘要在**同一个请求**里返回（每批一次）：个别条目的摘要缺失不影响同批的翻译；只有整批解析失败才整批标错。

### 5.3 文件摘要的按需触发

- 入口：右键菜单项「生成 AI 摘要」，加在 `ContentPageContextFlyoutFactory.GetBaseItemMenuItems`，仅对文件显示（文件夹摘要随批量翻译自动生成）。支持多选，一次对所有选中文件逐个生成。生成前先把两列设为可见——两列默认隐藏，否则用户点了看不到任何结果。
- 不做单元格内的点击热区：入口只用右键菜单（维护者已确认）。单元格是代码生成的 TextBlock，没有命令通路，改造收益低于菜单项。
- 读取范围：
  - 文本类文件（`.txt`、`.md`、`.json`、`.cs`、`.log` 等可按文本解码的扩展名）：读开头约 8 KB（UTF-8 解码，非法字节替换），连同文件名一起发给 AI。
  - 其余类型（PDF、图片、Office、二进制）：不读内容，只发 名称 + 扩展名 + 大小。
- 生成后写入 `AiSummary`；对已有摘要的文件再点一次 = 重新生成并覆盖（不另设"重新生成"菜单项）。
- 仅普通本地目录页提供：FTP、zip 内条目、回收站条目、搜索结果不提供摘要。

### 5.4 AI 服务配置

新增设置页「AI」（`SettingsPageKind.AiPage`），模板 `DevToolsPage` / `DevToolsViewModel`：

| 项 | 控件 | 存储 |
| --- | --- | --- |
| 接口类型 | 下拉，枚举 `AiApiType` | 设置服务 |
| 端点 URL | TextBox | 设置服务 |
| API Key | PasswordBox | **PasswordVault**（`CredentialsHelpers`，资源名如 `Files:AiApiKey`） |
| 模型名称 | TextBox | 设置服务 |
| 目标语言 | 下拉 | 设置服务，默认跟随应用界面语言 |
| 测试连接 | 按钮 | — |
| 清除翻译缓存 | 按钮 | — |

- 契约 `IAiSettingsService : IBaseSettingsService, INotifyPropertyChanged`，实现 `AiSettingsService : BaseObservableJsonSettings`，在 `AppLifecycleHelper` 注册（不必加进 `IUserSettingsService`）；新增枚举 `AiApiType` 与目标语言值类型要登记到 `UserSettingsJsonSerializationContext`。
- 接口类型首版两种（维护者已确认）：**OpenAI 兼容**（默认）与 **Anthropic Messages**；Gemini / Azure OpenAI 留作后续。OpenAI 兼容同时覆盖云端（OpenAI、DeepSeek、通义、智谱、Kimi、各类中转）与本地服务（Ollama 的 `/v1`、LM Studio、llama.cpp server、vLLM）——本地服务只需把 Key 留空，此时请求不带 `Authorization` 头。
- **便携版下 Key 不落盘**：所有凭据库调用（读、写、删）都包 try/catch——`CredentialsHelpers` 目前只有读是吞异常的；`AppRuntime.Current.SupportsSystemIntegration == false` 或调用失败时，只在本会话内存中保留 Key，并在设置页明示"便携版不保存 Key，每次启动需重新填写"。**不把 Key 明文写进设置文件作为兜底。**
- 设置页要写明隐私边界：条目名称（以及用户主动触发的文本文件开头内容）会发送到所填端点。

### 5.5 请求形状、提示词与容错

- **端点 URL 的语义**：用户填**基础地址**（如 `https://api.openai.com/v1`、`http://localhost:11434/v1`），程序按接口类型补路径：OpenAI 兼容补 `/chat/completions`，Anthropic 补 `/v1/messages`。规范化：去掉尾斜杠；若填入的地址已包含对应完整路径则不再追加（两种写法都接受）。「测试连接」用同一套拼装逻辑，避免"填错地址"时页面和真实请求行为不一致。
- 翻译 + 文件夹摘要（**一次请求**）：把当前目录条目按批（20 条/批）打包，每个条目给名称，文件夹再附带最多 50 个子项名称（超出截断），要求模型返回严格 JSON 数组 `[{"i":0,"t":"译文","s":"摘要"}]`——`t` 是译成目标语言的名称（已是目标语言、或不宜翻译的技术标识原样返回，保留扩展名与分隔符），`s` 只对文件夹给一句话用途（不超过约 30 字/词）；不加解释。
- 文件摘要（按需）：名称 + 扩展名 + 大小，文本文件再加开头 8 KB 片段；同样的回复格式，只取 `s`。
- 解析：宽容 JSON 提取（取首个 `[` 与最后一个 `]` 之间），参照 `NaturalLanguageSearch` 的做法；单个条目缺 `t` 只标记该条目，整批解析失败才整批标错。
- 顺序与超时：单条链串行（一次一个请求）；单请求 60 秒超时；网络错误或 5xx/429 重试 1 次，4xx 不重试；`CancellationToken` 贯穿整条链路。
- 序列化：请求与响应的 DTO 一律走源生成的 `JsonSerializerContext`，不引入反射序列化（`AGENTS.md` 的 Native AOT 规则）。
- HTTP 客户端沿用 `GitHubUpdateService` 的静态 `HttpClient` 形状，但超时按上述取值单独配置。

### 5.6 缓存

- 翻译缓存键：`完整路径 + 名称 + 目标语言`（维护者已定，见 R8）。
- 摘要缓存键：`完整路径 + 目标语言 + 条目修改时间`（文件夹取目录 `LastWriteTime`，文件取文件 `LastWriteTime`），目录内容变了自动失效。
- 落盘：`AppRuntime.Current.CacheDirectory` 下的独立缓存文件（**不进 `user_settings.json`**）；带容量上限与淘汰（建议 5000 条，按最后使用时间）。
- **回填时机**：点「开始翻译」时先用本地缓存回填两列（**不发任何请求**），只对缺结果的条目发请求；「生成 AI 摘要」同理。两列默认隐藏，所以不点开始时列表里看不到缓存内容——这是有意的：只有用户主动触发才会显示译文。
- 换模型不会自动让旧译文失效，用户用「清除翻译缓存」手动清。

## 6. 行为规格

| 状态 | 按钮 | 单元格 |
| --- | --- | --- |
| 未配置（缺 URL 或模型） | 可见但不可用，tooltip 指向设置 | 两列隐藏 |
| 非普通本地目录页（搜索/回收站/FTP/zip） | 不可用 | 按列偏好显示（默认隐藏） |
| 非详细信息布局（网格/卡片/列/思维导图） | 不可用 | 该布局没有列 |
| 空闲（已配置） | 「开始翻译」 | 两列已显示时：缓存命中的有值，其余空 |
| 运行中 | 「停止翻译」，tooltip 显示进度 | 结果逐条出现 |
| 停止后 | 回到「开始翻译」 | 已得结果保留，未完成的空 |
| 当前页切换目录 / 刷新 | 回到「开始翻译」（先取消本页上一轮） | 新目录内容，不串数据 |
| 切换标签 / 窗格 | 各页各自保持自己的状态 | 不互相取消、不互相覆盖 |
| 单条失败 | 不影响整体 | 空白，tooltip 显示原因 |

## 7. 技术约束与已知事实

- **页面访问通路**：动作类用 `context.ShellPage?.SlimContentPage is DetailsLayoutPage` 取当前详情页并调用其公开方法（照 `AutoFitColumnsAction` 的写法），**不改 `IBaseLayoutPage`**；条目快照用 `ShellViewModel.GetFullItemListSnapshot()`。多标签/双栏下"当前页"由 `IContentPageContext.ShellPage` 决定。
- **异步与线程**：HTTP 请求在后台线程；`ListedItem` 属性直接在后台线程写回——`DetailsLayoutRowPanel` 对 `TextProperties` 里列出的属性会自行 `TryEnqueue` 刷新单元格。不新增大量 `Task.Run`。
- **取消**：每次开始翻译建立新的 CTS，目录变化或点击停止时取消；结果写回前校验条目仍然属于本轮（版本号或集合归属）。
- **文件读取**：只读、只读开头若干字节、不写入；按扩展名白名单判定"文本类"，不引入内容嗅探库。
- **本地化**：新增字符串只写 `en-US/Resources.resw`，命名沿用 `Settings…` / `DetailsPane…` 风格（建议 `Ai…` 前缀）。
- **图标**：用现有 `App.ThemedIcons.*` 体系，不自造一次性样式。
- **JSON**：新增持久化或网络 DTO 全部源生成登记。
- **构建验证**：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`。
- **UI 验证**：按 `AGENTS.md` 的全局硬约束，宿主机上不得启动被测应用、不得做 UI 自动化或截图；UI 验证只能在虚拟机里做。打包与完成标准按 `AGENTS.md` 的 Completion 一节执行。

## 8. 留给建造者决定的部分

- 按钮放进 `DefaultItemsByContext` 的哪个上下文、访问键。
- 提示词的最终措辞与是否加 few-shot 示例。
- 摘要单元格的文本截断与 tooltip 呈现细节。
- 进度数字的呈现位置（tooltip 或按钮副标题）。

## 9. 已确认的问题（维护者 2026-12-12 答复）

1. 接口类型首版范围：**OpenAI 兼容 + Anthropic**；Gemini / Azure OpenAI 留作后续。
2. 文件摘要入口：**右键菜单「生成 AI 摘要」**，不做单元格点击热区。

## 10. 验收清单

- [ ] 详细视图可以打开两列；默认隐藏，点「开始翻译」后自动显示。
- [ ] 「开始翻译」「停止翻译」可来回切换；停止后已得结果保留，再开始是续翻。
- [ ] 未配置 URL 或模型时按钮不可用；本地服务 Key 留空可以正常请求。
- [ ] 搜索结果、回收站、FTP、zip 内条目下按钮不可用。
- [ ] 二次点「开始翻译」（或再次打开同一目录）不重复发请求：缓存命中的条目直接回填。
- [ ] 文件摘要只有用户点击才发请求；非文本文件不读内容。
- [ ] 设置导出文件与 `user_settings.json` 中不出现 API Key；便携版下 Key 不落盘且有明确提示。
- [ ] 当前页切换目录后旧请求被取消，结果不串到新目录；切换标签不互相取消。
- [ ] 同一批里个别条目解析失败时，其余条目的翻译照常显示。
- [ ] 新按钮出现在工具栏默认项里，并可被工具栏自定义界面增删。
- [ ] `msbuild` Debug x64 构建通过。
