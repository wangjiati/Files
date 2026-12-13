# AI 名称翻译与摘要 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 在详细信息视图新增「翻译名」「AI 摘要」两列与工具栏开关，用用户自配的 AI 服务（OpenAI 兼容 / Anthropic）把当前目录条目名译成目标语言、同时给出文件夹用途的一句话摘要，并支持按需生成文件摘要；全程只读、不改名，结果落盘缓存。

**架构：** 一条请求链：`AiClient`（HTTP、请求头、一次重试、`JsonDocument` 读回复）→ `AiTranslationSession`（按 20 条分批、单链串行、取消、写回 `ListedItem`、缓存）→ `AiTranslationService`（按 `IShellPage` 管会话）→ 两个动作接到现有命令 / 工具栏 / 菜单体系。两列走现有声明式列系统；缓存复用现成 `LruCache`；文本解码复用 `TextFileEncoding`；目标语言复用 `AppLanguageHelper`。

**技术栈：** C# / .NET 10、WinUI 3、CommunityToolkit.Mvvm、MSTest（Microsoft.Testing.Platform）、`HttpClient`、源生成 `JsonSerializerContext`（仅请求体）、`JsonDocument`（仅回复）、`Windows.Security.Credentials.PasswordVault`。

**规格：** `docs/superpowers/specs/2026-12-12-ai-name-translation-design.md`（1:1 交互原型：`docs/prototypes/ai-name-translation/index.html`）

## 全局约束

- 遵循 `.editorconfig`；文本文件保持 CRLF；注释简洁、不重述代码。
- 禁止新增 `DllImport` / `ComImport`；本功能不涉及 Win32 / COM。
- 用户可见文案一律走资源：只改 `src/Files.App/Strings/en-US/Resources.resw`，XAML 用 `{helpers:ResourceString Name=X}`，代码用 `Strings.X.GetLocalizedResource()`。
- **API Key 绝不进入设置服务 / `user_settings.json` / 设置导出**；只经 `PasswordVault`，所有凭据库调用必须 try/catch，拿不到凭据库时退化为"仅本次会话内存"。
- JSON：请求体与持久化文件用源生成 `JsonSerializerContext`；**回复一律用 `JsonDocument` 读**（照 `src/Files.App/Services/Update/GitHubReleaseParser.cs`），不再为回复建 DTO。禁止反射序列化与手写 `JsonSerializerOptions`。
- 不改动磁盘上的任何文件 / 文件夹名与内容；读文件只读开头 8192 字节。
- 请求参数（规格钉死）：20 条/批；**单链串行，一次一个请求**；单请求超时 60 秒；`HttpRequestException`、超时、5xx、429 重试 1 次，4xx 不重试；用户取消不重试。
- 缓存键：翻译 `tr|{ItemPath}|{ItemNameRaw}|{语言}`，摘要 `sum|{ItemPath}|{语言}|{ItemDateModifiedReal.UtcTicks}`；容量 5000；落在 `AppRuntime.Current.CacheDirectory`，不进 `user_settings.json`。
- **复用优先，不得新建同类实现**：缓存用 `src/Files.App/Helpers/LruCache.cs`；文本解码用 `src/Files.App/Utils/Storage/Helpers/TextFileEncoding.Decode`；目标语言用 `AppLanguageHelper.SupportedLanguages` / `PreferredLanguage`；JSON 文件读写用 `AtomicFile.WriteAllText` + 源生成上下文（照 `src/Files.App/Utils/Rename/RenamePresetStore.cs`）；分批用 `Enumerable.Chunk`。
- 构建（不并行）：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`。本机没有 `pwsh.exe`，用 `powershell.exe -NoProfile -Command "& { Import-Module 'C:\Program Files\Microsoft Visual Studio\18\Professional\Common7\Tools\Microsoft.VisualStudio.DevShell.dll'; Enter-VsDevShell 7ac2ee5b -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64'; <msbuild 命令> }"`（实例 ID 由 `vswhere -latest -property instanceId` 实测，2026-12-12 预检通过）。
- 测试：`msbuild tests\Files.App.UnitTests\Files.App.UnitTests.csproj -restore -t:Build -p:Configuration=Debug -p:Platform=x64 -p:Distribution=Portable -m:1 -nr:false -v:quiet -clp:ErrorsOnly`，然后 `dotnet test tests\Files.App.UnitTests\Files.App.UnitTests.csproj -c Debug -p:Platform=x64 -p:Distribution=Portable --no-build --no-restore`。本机 `dotnet test` 的 MTP 命名管道被机器级策略阻断（`UnauthorizedAccessException`）：跑不动时改为直接运行构建产物 `Files.App.UnitTests.exe`（独立宿主）并把 `TMP` / `TEMP` 重定向到工作区目录；不得跳过验证，不得把"跑不了"当成通过。
- 每个任务结束 commit；只改与任务相关的文件；不顺手重构。UI 验证只能在虚拟机里做（宿主机禁止启动被测应用、UI 自动化、截图）。

## 取舍与假设

- **翻译与文件夹摘要合并成一个请求**（每批一次回复里同时给 `t` 与 `s`）：请求数减半、去掉第二条链与并发控制；个别条目的摘要缺失只影响该条目，整批解析失败才整批标错。
- **只有用户点了才显示译文**：两列默认隐藏；点「开始翻译」时先回填缓存（零请求）再补请求。不做"进入目录自动回填"的导航钩子。
- **非普通目录页**：按钮不可用；两列按列偏好显示（默认隐藏），不为它们改详情页的列可用性循环。
- **工具栏按钮走数据驱动**（`ToolbarDefaultsTemplate.DefaultItemsByContext`）。要让「开始翻译 / 停止翻译 (n / m)」实时刷新，需给 `Toolbar.CreateToggleButton` 的属性监听补一个 `ExtendedLabel` 分支（现有只监听 `IsOn` / `IsExecutable`）——这是本计划唯一改动的核心文件，5 行。
- **图标不随状态切换**（`ActionCommand` 不转发 `Glyph` 变化）；状态靠按下态 + 文案 + tooltip。按钮图标与设置页图标复用现有 `App.ThemedIcons.Settings.General.Translate`，**不新增图标资源**。
- **动作分类用默认 `ActionCategory.Unspecified`**（工具栏自定义里归到"常规"），不为此改 `ActionCategory` 与转换器。
- **翻译与摘要用 `ItemNameRaw`（含扩展名）**，不用显示名 `Name`（受"隐藏扩展名"设置影响）。
- **写回 `ListedItem` 属性直接在后台线程**：`DetailsLayoutRowPanel` 对 `TextProperties` 里列出的属性会自行 `TryEnqueue`。
- **可用页面**：`ContentPageTypes.Folder` 与 `ContentPageTypes.Library`；其余页面按钮不可用。
- **初始状态未配置**：URL 与模型名默认为空，工具栏按钮初始不可用。
- **文件摘要生成中**不显示"生成中"文本（单元格是纯 `TextBlock`），只用 tooltip 表达。

## 审查重点（Review Focus）

1. **端点地址填错**：填基础地址、尾斜杠、或已含完整路径——两种写法都要拼出正确地址，且"测试连接"与真实请求共用同一个拼装逻辑（任务 1）。
2. **模型回复不规范**：回复混入解释文字、缺索引、索引重复、条数不符、`t` 不是字符串——不得写错行、不得抛未捕获异常；缺 `t` 的条目标记失败，同批其余照常（任务 1、任务 4）。
3. **取消与换目录**：点停止、切换目录、切换标签页——在途请求必须取消且不重试；结果不写到别的目录；别的标签页不受影响（任务 4）。
4. **凭据安全**：Key 不得出现在设置文件与导出结果里；凭据库不可用时不得抛异常，Key 只留在内存（任务 1、任务 5）。
5. **大目录与隐私边界**：上千条目仍按 20 条/批、单链串行、进度不卡 UI；非文本文件不读内容；读文本只读开头 8192 字节（任务 4）。

---

## 文件结构

**创建**

| 文件 | 职责 |
| --- | --- |
| `src/Files.App/Data/Enums/AiApiType.cs` | 接口类型枚举（OpenAI 兼容 / Anthropic Messages） |
| `src/Files.App/Data/Contracts/IAiSettingsService.cs` | AI 设置契约 |
| `src/Files.App/Services/Settings/AiSettingsService.cs` | AI 设置实现 |
| `src/Files.App/Data/Contracts/IAiClient.cs` | 客户端契约 |
| `src/Files.App/Utils/AI/AiPrompts.cs` | 提示词构造 + `AiChatMessage` / `AiPromptItem` / `AiReplyItem` / `AiPromptKind` |
| `src/Files.App/Utils/AI/AiReplyParser.cs` | 宽容提取 JSON、按索引还原 `AiReplyItem` |
| `src/Files.App/Utils/AI/AiClient.cs` | HTTP、请求头、重试、请求体 DTO 与 `AiJsonContext`、读回复 |
| `src/Files.App/Data/Contracts/IAiApiKeyStore.cs` | Key 存储契约 |
| `src/Files.App/Utils/AI/AiApiKeyStore.cs` | Key 的凭据库读写 + 内存回退（含 `IAiCredentialVault` 薄适配） |
| `src/Files.App/Data/Contracts/IAiTranslationCache.cs` | 缓存契约 |
| `src/Files.App/Utils/AI/AiTranslationCache.cs` | `LruCache` + JSON 落盘（含 `AiCacheJsonContext`） |
| `src/Files.App/Utils/AI/AiFileHeadReader.cs` | 只读文件开头 8192 字节并解码；文本类扩展名白名单 |
| `src/Files.App/Utils/AI/AiTranslationSession.cs` | 一次翻译会话：分批、取消、写回、缓存、进度 |
| `src/Files.App/Data/Contracts/IAiTranslationService.cs` | 按页面的会话服务契约 |
| `src/Files.App/Services/App/AiTranslationService.cs` | 会话表、启动 / 停止、文件摘要入口 |
| `src/Files.App/Actions/Content/AI/TranslateNamesAction.cs` | 工具栏开关动作 |
| `src/Files.App/Actions/Content/AI/GenerateAiSummaryAction.cs` | 上下文菜单动作 |
| `src/Files.App/Views/Settings/AiPage.xaml(.cs)` | AI 设置页 |
| `src/Files.App/ViewModels/Settings/AiViewModel.cs` | AI 设置页 VM |
| `tests/Files.App.UnitTests/AI/AiReplyParserTests.cs`、`AiClientTests.cs`、`AiApiKeyStoreTests.cs`、`AiTranslationCacheTests.cs`、`AiFileHeadReaderTests.cs`、`AiTranslationSessionTests.cs` | 单元测试 |
| `tests/Files.App.UnitTests/Storage/AiColumnsTests.cs` | 列定义测试 |

**改造**

| 文件 | 变更 |
| --- | --- |
| `src/Files.App/Data/Items/DetailsLayoutColumnIds.cs` | 两个列 id |
| `src/Files.App/Data/Items/DetailsLayoutColumnDefinitions.cs` | 两个列定义 |
| `src/Files.App/Utils/Storage/Collection/ColumnValueHelper.cs` | `GetValue` 两个 case（排序） |
| `src/Files.App/Data/Items/ListedItem.cs` | 五个可观察属性 |
| `src/Files.App/Views/Layouts/DetailsLayoutPage.xaml.cs` | `SetAiColumnsVisible(bool)` |
| `src/Files.App/Constants.cs` | `LocalSettings.AiTranslationCacheFileName` |
| `src/Files.App/Services/Settings/UserSettingsService.cs` | `[JsonSerializable(typeof(AiApiType))]` |
| `src/Files.App/Helpers/Application/AppLifecycleHelper.cs` | 注册 6 个服务（任务 1 / 2 / 4） |
| `src/Files.App/Data/Enums/SettingsPageKind.cs`、`ViewModels/Settings/SettingsPageViewModel.cs`、`Views/Settings/SettingsPage.xaml.cs`、`ViewModels/Settings/SettingsSearchIndexer.cs` | 登记 AI 设置页 |
| `src/Files.App/Data/Items/ToolbarSections.cs` | 默认工具栏项 |
| `src/Files.App/UserControls/Toolbar.xaml.cs` | 开关按钮监听 `ExtendedLabel` |
| `src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs` | 「生成 AI 摘要」菜单项 |
| `src/Files.App/Strings/en-US/Resources.resw` | 全部新文案 |

---

## 任务 1：设置服务、客户端、提示词、回复解析与凭据

**文件：**
- 创建：`src/Files.App/Data/Enums/AiApiType.cs`；`src/Files.App/Data/Contracts/IAiSettingsService.cs`、`IAiClient.cs`、`IAiApiKeyStore.cs`；`src/Files.App/Services/Settings/AiSettingsService.cs`；`src/Files.App/Utils/AI/AiPrompts.cs`、`AiReplyParser.cs`、`AiClient.cs`、`AiApiKeyStore.cs`
- 修改：`src/Files.App/Services/Settings/UserSettingsService.cs`、`src/Files.App/Helpers/Application/AppLifecycleHelper.cs`
- 测试：`tests/Files.App.UnitTests/AI/AiReplyParserTests.cs`、`AiClientTests.cs`、`AiApiKeyStoreTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiReplyParserTests
{
    [TestMethod]
    public void TryParseBatchReply_IgnoresSurroundingText()
    // "好的：\n[{\"i\":0,\"t\":\"文档\",\"s\":\"说明\"},{\"i\":1,\"t\":\"源码\",\"s\":\"\"}]\n以上。"
    // → [ ("文档","说明"), ("源码","") ]

    [TestMethod]
    public void TryParseBatchReply_MissingIndex_YieldsNull()
    // [{"i":0,"t":"a"},{"i":2,"t":"c"}]，expectedCount 3 → [item, null, item]

    [TestMethod]
    public void TryParseBatchReply_DuplicateIndex_KeepsFirst()
    [TestMethod]
    public void TryParseBatchReply_NonStringValue_YieldsNullFields()
    [TestMethod]
    public void TryParseBatchReply_OutOfRangeIndex_IsIgnored()
    [TestMethod]
    public void TryParseBatchReply_MissingSummary_IsNullSummaryOnly()
    // {"i":0,"t":"文档"} → Translation "文档"，Summary null
    [TestMethod]
    [DataRow("")][DataRow("没有 JSON")][DataRow("[{")]
    public void TryParseBatchReply_Invalid_ReturnsFalse(string reply)
}

[TestClass]
public class AiClientTests
{
    // StubHandler : HttpMessageHandler —— 记录 RequestUri / 请求头 / 请求体，按队列返回响应
    [TestMethod] public async Task CompleteAsync_OpenAi_PostsToChatCompletionsWithBearer()
    // "https://api.openai.com/v1" → ".../v1/chat/completions"；Authorization = "Bearer k"；请求体含 model、messages、temperature=0
    [TestMethod] public async Task CompleteAsync_BaseUrlWithTrailingSlashOrFullPath_IsNotDoubled()
    [TestMethod] public async Task CompleteAsync_EmptyKey_OmitsAuthorizationHeader()
    [TestMethod] public async Task CompleteAsync_Anthropic_SendsApiKeyAndVersionHeaders()
    // x-api-key = k；anthropic-version = 2023-06-01；请求体含 system 与 messages
    [TestMethod] public async Task CompleteAsync_FolderPayload_CapsChildrenAtFifty()
    // 传入 60 个子项 → 请求体里 children 长度为 50
    [TestMethod] public async Task CompleteAsync_FilePayload_OmitsChildrenAndHeadWhenNull()
    [TestMethod] public async Task CompleteAsync_ReadsOpenAiChoicesMessageContent()
    [TestMethod] public async Task CompleteAsync_ReadsAnthropicTextBlock()
    [TestMethod] public async Task CompleteAsync_ServerError_RetriesOnceThenThrows()
    // 第一次 500、第二次 200 → 成功且请求数 2；两次都 500 → 抛 AiClientException，请求数 2
    [TestMethod] public async Task CompleteAsync_BadRequest_DoesNotRetry()
    [TestMethod] public async Task CompleteAsync_Cancelled_DoesNotRetry()
    [TestMethod] public async Task CompleteAsync_UnparsableReply_Throws()
    [TestMethod] public async Task CompleteAsync_NotConfigured_Throws()
}

[TestClass]
public class AiApiKeyStoreTests
{
    [TestMethod] public void GetApiKey_VaultHasValue_ReturnsVaultValue()
    [TestMethod] public void SetApiKey_VaultUnavailable_KeepsKeyInMemoryOnly()
    // FakeVault.TrySave 返回 false → IsPersisted 为 false，GetApiKey 仍返回该值
    [TestMethod] public void GetApiKey_VaultThrows_FallsBackToMemory()
    [TestMethod] public void SetApiKey_Empty_ClearsVaultAndMemory()
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：先构建测试工程，再跑 `dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -c Debug -p:Platform=x64 -p:Distribution=Portable --no-build --no-restore --filter "FullyQualifiedName~Files.App.UnitTests.AI"`（本机被 MTP 策略阻断时按全局约束改用独立宿主）。
预期：编译失败（`AiApiType`、`IAiClient` 等不存在）。

- [ ] **步骤 3：实现设置服务**

`AiApiType { OpenAiCompatible, AnthropicMessages }`。

`IAiSettingsService : IBaseSettingsService, INotifyPropertyChanged`：`AiApiType ApiType { get; set; }`（默认 `OpenAiCompatible`）、`string EndpointUrl { get; set; }`（默认空）、`string ModelName { get; set; }`（默认空）、`string TargetLanguage { get; set; }`（默认空 = 跟随界面语言）、`bool IsConfigured { get; }`（URL 与模型名均非空白）、`string ResolveTargetLanguage()`（非空直接返回；空 → `AppLanguageHelper.PreferredLanguage.Code ?? "en-US"`）。

`AiSettingsService : BaseObservableJsonSettings, IAiSettingsService`：构造 `(ISettingsSharingContext settingsSharingContext)` 调 `RegisterSettingsContext`；字符串用 `get => Get(string.Empty) ?? string.Empty; set => Set(value);`；`IsConfigured` / `ResolveTargetLanguage()` 不持久化；重写 `RaiseOnSettingChangedEvent` 调基类（照抄 `DevToolsSettingsService`）。`UserSettingsJsonSerializationContext` 增加 `[JsonSerializable(typeof(AiApiType))]`。`AppLifecycleHelper` 的 `// Settings services` 块增加 `.AddSingleton<IAiSettingsService, AiSettingsService>(sp => new AiSettingsService(((UserSettingsService)sp.GetRequiredService<IUserSettingsService>()).GetSharingContext()))`。

- [ ] **步骤 4：实现提示词、解析器、客户端与 Key 存储**

`AiPrompts.cs` 里的类型：
```csharp
internal enum AiPromptKind { TranslateAndSummarizeFolders, SummarizeFiles }
internal sealed record AiChatMessage(string Role, string Content);
internal sealed record AiPromptItem(string Name, string? Size, IReadOnlyList<string>? Children, string? Head);
internal sealed record AiReplyItem(string? Translation, string? Summary);
```
`AiPrompts.BuildMessages(AiPromptKind kind, string languageName, IReadOnlyList<AiPromptItem> items)` 返回 `IReadOnlyList<AiChatMessage>`（一条 system + 一条 user）。文案钉死：
- `TranslateAndSummarizeFolders` system：「You translate file and folder names into {languageName}. For each input item, also write a one-sentence summary (at most 30 characters, or 12 words) describing what the folder is for; items without children are files, so their summary must be an empty string. Reply with JSON only: an array of objects {"i": <index>, "t": <translated name>, "s": <summary>}, one per input item, in the same order. Keep the file extension and separators such as ., _ and - unchanged. If a name is already in {languageName}, or is a technical identifier that should not be translated (for example .gitignore, LICENSE, package.json), return it unchanged. Do not add explanations.」
- `SummarizeFiles` system：「You describe what a file is, in {languageName}, in one short sentence of at most 30 characters (or 12 words). Reply with JSON only: an array with a single object {"i": 0, "t": "", "s": <summary>}. If file content is not provided, infer from the name, extension and size only. Do not add explanations.」
- user 消息是 `AiPromptItem[]` 的 JSON（空值字段省略）；`Children` 超过 50 个时截断到 50（顺序不变）。

`AiReplyParser.TryParseBatchReply(string reply, int expectedCount, out IReadOnlyList<AiReplyItem?> items)`：取首个 `[` 与最后一个 `]` 之间的子串，`JsonDocument.Parse`；遍历数组元素，读 `i`（整数）、`t`、`s`（字符串，缺失或非字符串 → `null`）；`i` 越界或重复（保留首个）→ 该位为 `null`；`items` 长度恒为 `expectedCount`；任何解析异常 → 返回 `false` 且 `items` 为空数组。

`IAiClient`：`Task<IReadOnlyList<AiReplyItem?>> CompleteAsync(AiPromptKind kind, IReadOnlyList<AiPromptItem> items, CancellationToken cancellationToken);`

`AiClient`：
- `private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(60) };`；公共构造 `(IAiSettingsService settings, IAiApiKeyStore keyStore)` 委托给 `internal AiClient(IAiSettingsService settings, IAiApiKeyStore keyStore, HttpClient httpClient)`。
- 私有静态 `BuildRequestUri(AiApiType type, string baseUrl)`：去尾斜杠；已以该类型路径（`/chat/completions` 或 `/v1/messages`）结尾则原样；否则追加；空白 → `AiClientException`。`!settings.IsConfigured` 也抛 `AiClientException`。
- 请求头：OpenAI 且 Key 非空 → `Authorization: Bearer {key}`；Anthropic → `x-api-key: {key}`（非空时）与 `anthropic-version: 2023-06-01`；正文 `StringContent(json, Encoding.UTF8, "application/json")`。
- 请求体 DTO（同文件内）：`AiChatRequest(Model, Messages, Temperature, MaxTokens)`（OpenAI，`max_tokens`）与 `AiAnthropicRequest(Model, System, Messages, MaxTokens, Temperature)`（Anthropic，`system` 取 system 消息内容，`messages` 只放 user）。`temperature = 0`，`max_tokens = 4096`。`AiJsonContext`（同文件）：`[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]` + 两个请求、`AiChatMessage`、`AiPromptItem[]` 的 `[JsonSerializable]`；用 `JsonSerializer.Serialize(x, AiJsonContext.Default.X)`。
- 语言名：`CultureInfo.GetCultureInfo(settings.ResolveTargetLanguage()).EnglishName`（`CultureNotFoundException` 时用代码本身）。
- 回复：OpenAI 读 `choices[0].message.content`、Anthropic 读第一个 `type == "text"` 的 `content[].text`（`JsonDocument`，读不到 → `AiClientException`）；再交给 `AiReplyParser`，解析失败抛 `AiClientException`。
- 重试：`HttpRequestException`、超时（`TaskCanceledException` 且用户 token 未取消）、5xx、429 → `Task.Delay(500, ct)` 后重试 1 次；其余非 2xx → `AiClientException`（消息含状态码）；用户取消 → `OperationCanceledException`。
- `internal sealed class AiClientException(string message) : Exception(message)`。

`AiApiKeyStore`：`internal interface IAiCredentialVault { bool TrySave(string resource, string user, string secret); bool TryDelete(string resource, string user); string? TryGet(string resource, string user); }` + `PasswordVaultCredentialVault`（内部全部 try/catch）；`IAiApiKeyStore`：`string GetApiKey(); void SetApiKey(string key); void ClearApiKey(); bool IsPersisted { get; }`；常量 resource `Files:AiApiKey`、user `ApiKey`；`SetApiKey` 空值 → 清凭据库与内存；否则先写凭据库，失败只留内存且 `IsPersisted = false`；`GetApiKey` 优先凭据库、否则内存。构造 `(IAiCredentialVault vault)`。`AppLifecycleHelper` 注册 `IAiCredentialVault` / `IAiApiKeyStore` / `IAiClient`。

- [ ] **步骤 5：运行测试验证通过**

运行：同步骤 2。预期：`Files.App.UnitTests.AI` 全部通过。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Data/Enums/AiApiType.cs src/Files.App/Data/Contracts src/Files.App/Services/Settings src/Files.App/Utils/AI src/Files.App/Helpers/Application/AppLifecycleHelper.cs tests/Files.App.UnitTests/AI
git commit -m "feat: add AI settings, HTTP client, prompts, reply parsing and API key store"
```

---

## 任务 2：翻译缓存（复用 LruCache）

**文件：**
- 创建：`src/Files.App/Data/Contracts/IAiTranslationCache.cs`；`src/Files.App/Utils/AI/AiTranslationCache.cs`
- 修改：`src/Files.App/Constants.cs`、`src/Files.App/Helpers/Application/AppLifecycleHelper.cs`
- 测试：`tests/Files.App.UnitTests/AI/AiTranslationCacheTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiTranslationCacheTests
{
    // private sealed class TemporaryDirectory : IDisposable（参照 tests/Files.App.UnitTests/LocalStateTests.cs）
    [TestMethod] public void Constructor_MissingFile_StartsEmpty()
    [TestMethod] public void Constructor_CorruptFile_PreservesFileAndStartsEmpty()
    // 写入 "{ not json" → 缓存为空，且目录里出现 .corrupt- 前缀的备份
    [TestMethod] public void SetThenGet_ReturnsValueAndTranslationKeyFormat()
    // Set(AiTranslationCache.TranslationKey(@"C:\a\docs", "docs", "zh-CN"), "文档") → Get 返回 "文档"
    [TestMethod] public async Task SaveAsync_NewInstance_LoadsSavedEntries()
    [TestMethod] public void Set_OverCapacity_KeepsAtMostFiveThousand()
    [TestMethod] public async Task Clear_RemovesAllEntriesAndPersists()
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：同任务 1。预期：编译失败。

- [ ] **步骤 3：实现**

`Constants.LocalSettings` 增加 `public const string AiTranslationCacheFileName = "ai_translations.json";`。

`IAiTranslationCache`：`string? Get(string key); void Set(string key, string value); Task SaveAsync(CancellationToken cancellationToken = default); void Clear(); int Count { get; }`。

`AiTranslationCache(string filePath)`：
- 内存用现成的 `LruCache<string, string>(capacity: 5000)`（`src/Files.App/Helpers/LruCache.cs`）；**不自己写淘汰逻辑**。
- 两个公开静态键方法：`TranslationKey(string itemPath, string itemName, string language)` → `$"tr|{itemPath}|{itemName}|{language}"`；`SummaryKey(string itemPath, string language, DateTimeOffset modified)` → `$"sum|{itemPath}|{language}|{modified.UtcTicks}"`。
- 构造时同步加载：文件不存在或零长度 → 空；反序列化失败 → 把原文件改名为 `{filePath}.corrupt-{DateTime.UtcNow.Ticks}` 后置空。
- 落盘格式：`Dictionary<string, string>`（键 → 值），`AiCacheJsonContext`（同文件，`[JsonSourceGenerationOptions(WriteIndented = true)]` + `[JsonSerializable(typeof(Dictionary<string, string>))]`），`SaveAsync` 用 `AtomicFile.WriteAllText(filePath, json)`；`Clear` 清 `LruCache` 并立即落盘。
- `AppLifecycleHelper` 注册 `.AddSingleton<IAiTranslationCache>(sp => new AiTranslationCache(Path.Combine(AppRuntime.Current.CacheDirectory, Constants.LocalSettings.AiTranslationCacheFileName)))`。

- [ ] **步骤 4：运行测试验证通过**

运行：同步骤 2。预期：全部通过。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Data/Contracts/IAiTranslationCache.cs src/Files.App/Utils/AI/AiTranslationCache.cs src/Files.App/Constants.cs src/Files.App/Helpers/Application/AppLifecycleHelper.cs tests/Files.App.UnitTests/AI/AiTranslationCacheTests.cs
git commit -m "feat: add persisted AI translation cache on top of LruCache"
```

---

## 任务 3：两列与条目属性

**文件：**
- 修改：`src/Files.App/Data/Items/DetailsLayoutColumnIds.cs`、`DetailsLayoutColumnDefinitions.cs`、`src/Files.App/Utils/Storage/Collection/ColumnValueHelper.cs`、`src/Files.App/Data/Items/ListedItem.cs`、`src/Files.App/Views/Layouts/DetailsLayoutPage.xaml.cs`、`src/Files.App/Strings/en-US/Resources.resw`
- 测试：`tests/Files.App.UnitTests/Storage/AiColumnsTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiColumnsTests
{
    [TestMethod]
    public void AiTranslatedNameColumn_ReadsItemPropertyAndDeclaresDependencies()
    {
        var item = new ListedItem { ItemPath = @"C:\a", ItemNameRaw = "docs" };
        var definition = DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiTranslatedName);
        Assert.IsNotNull(definition);
        Assert.IsNull(definition.GetText!(item));
        item.TranslatedName = "文档";
        Assert.AreEqual("文档", definition.GetText!(item));
        CollectionAssert.Contains(definition.TextProperties!, nameof(ListedItem.TranslatedName));
        CollectionAssert.Contains(definition.TextProperties!, nameof(ListedItem.TranslatedNameError));
    }

    [TestMethod]
    public void AiSummaryColumn_ToolTipPrefersErrorThenPending()
    {
        var item = new ListedItem { ItemPath = @"C:\a", ItemNameRaw = "a.pdf" };
        var definition = DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiSummary);
        item.AiSummaryError = "HTTP 503";
        Assert.AreEqual("HTTP 503", definition.GetToolTip!(item));
        item.AiSummaryError = null;
        item.IsAiSummaryPending = true;
        Assert.IsFalse(string.IsNullOrEmpty(definition.GetToolTip!(item)));
    }

    [TestMethod]
    public void AiColumns_AreHiddenByDefaultAndSortable()
    {
        Assert.IsFalse(DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiTranslatedName)!.IsVisibleByDefault);
        Assert.IsFalse(DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiSummary)!.IsVisibleByDefault);
        var item = new ListedItem { ItemPath = @"C:\a", ItemNameRaw = "docs", TranslatedName = "文档" };
        Assert.AreEqual("文档", ColumnValueHelper.GetValue(item, DetailsLayoutColumnIds.AiTranslatedName));
    }
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：同任务 1（过滤 `FullyQualifiedName~AiColumnsTests`）。预期：编译失败。

- [ ] **步骤 3：实现**

`DetailsLayoutColumnIds` 增加 `AiTranslatedName = "Files.Ai.TranslatedName"` 与 `AiSummary = "Files.Ai.Summary"`。`DetailsLayoutColumnDefinitions.BuiltIn` 在 `Name` 之后插入：
```csharp
new(DetailsLayoutColumnIds.AiTranslatedName, Strings.AiTranslatedNameColumn, false, 220, false, null,
    item => item.TranslatedName, [nameof(ListedItem.TranslatedName), nameof(ListedItem.TranslatedNameError)],
    item => item.TranslatedNameError is { Length: > 0 } error ? error : item.TranslatedName, MaxWidth: 600),
new(DetailsLayoutColumnIds.AiSummary, Strings.AiSummaryColumn, false, 320, false, null,
    item => item.AiSummary, [nameof(ListedItem.AiSummary), nameof(ListedItem.AiSummaryError), nameof(ListedItem.IsAiSummaryPending)],
    item => item.AiSummaryError is { Length: > 0 } error ? error
        : item.IsAiSummaryPending ? Strings.AiSummaryPending.GetLocalizedResource()
        : item.AiSummary, MaxWidth: 800),
```
`ColumnValueHelper.GetValue` 增加两个 case（`item.TranslatedName` / `item.AiSummary`，排序按文本，无需改 `LayoutSortGroupOptions`）。`ListedItem.cs` 增加 5 个 `SetProperty` 属性：`TranslatedName`、`TranslatedNameError`、`AiSummary`、`AiSummaryError`、`IsAiSummaryPending`。

`DetailsLayoutPage.xaml.cs` 增加：
```csharp
public void SetAiColumnsVisible(bool visible)
{
    ColumnsViewModel.GetColumn(DetailsLayoutColumnIds.AiTranslatedName).UserCollapsed = !visible;
    ColumnsViewModel.GetColumn(DetailsLayoutColumnIds.AiSummary).UserCollapsed = !visible;
}
```
`Resources.resw` 增加 `AiTranslatedNameColumn` = `Translated name`、`AiSummaryColumn` = `AI summary`、`AiSummaryPending` = `Generating summary…`。

- [ ] **步骤 4：运行测试验证通过，并构建应用**

运行：测试命令 + 全局约束里的 `Files.App` 构建。预期：测试全部通过；构建 0 错误。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Data/Items src/Files.App/Utils/Storage/Collection/ColumnValueHelper.cs src/Files.App/Views/Layouts/DetailsLayoutPage.xaml.cs src/Files.App/Strings/en-US/Resources.resw tests/Files.App.UnitTests/Storage/AiColumnsTests.cs
git commit -m "feat: add translated name and AI summary columns"
```

---

## 任务 4：会话与服务（含文件开头读取）

**文件：**
- 创建：`src/Files.App/Utils/AI/AiFileHeadReader.cs`、`AiTranslationSession.cs`；`src/Files.App/Data/Contracts/IAiTranslationService.cs`；`src/Files.App/Services/App/AiTranslationService.cs`
- 修改：`src/Files.App/Helpers/Application/AppLifecycleHelper.cs`、`src/Files.App/Strings/en-US/Resources.resw`
- 测试：`tests/Files.App.UnitTests/AI/AiFileHeadReaderTests.cs`、`AiTranslationSessionTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiFileHeadReaderTests
{
    [TestMethod] public async Task ReadHeadAsync_ReadsAtMostEightKilobytes()
    [TestMethod] public async Task ReadHeadAsync_DecodesText()
    [TestMethod] public async Task ReadHeadAsync_InvalidUtf8_DoesNotThrow()
    [TestMethod] public async Task ReadHeadAsync_MissingFile_ReturnsNull()
    [TestMethod] public async Task ReadHeadAsync_DirectoryPath_ReturnsNull()
    [TestMethod] public void IsTextFile_MatchesWhitelist()
    // .md/.txt/.json/.cs/.log/.yaml/.gitignore/无扩展名 → true；.pdf/.png/.docx/.mp4/.zip → false
}

[TestClass]
public class AiTranslationSessionTests
{
    // FakeAiClient : IAiClient —— 记录调用；可挂起直到取消；可对指定批次抛异常或返回 null
    [TestMethod] public async Task StartAsync_SplitsItemsIntoBatchesOfTwenty()          // 45 项 → 3 次调用（20/20/5）
    [TestMethod] public async Task StartAsync_FolderItemsCarryChildrenCappedAtFifty()  // 断言传给客户端的 AiPromptItem
    [TestMethod] public async Task StartAsync_FillsFromCacheWithoutRequestingCachedItems()
    [TestMethod] public async Task StartAsync_SkipsItemsThatAlreadyHaveValues()         // 续翻
    [TestMethod] public async Task StartAsync_NullTranslation_MarksItemError()          // 其余条目照常
    [TestMethod] public async Task StartAsync_BatchFailure_MarksBatchAndContinues()
    [TestMethod] public async Task Stop_CancelsInFlightRequestAndKeepsResults()
    [TestMethod] public async Task StartAsync_WhenTargetNoLongerCurrent_StopsAtBatchBoundary()
    [TestMethod] public async Task StartAsync_EmptyItems_SendsNoRequests()
    [TestMethod] public async Task StartAsync_RaisesProgressOncePerBatch()
    [TestMethod] public async Task SummarizeFilesAsync_ReadsHeadOnlyForTextFiles()
    [TestMethod] public async Task SummarizeFilesAsync_SetsPendingFlagAroundRequest()
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：同任务 1。预期：编译失败。

- [ ] **步骤 3：实现**

`AiFileHeadReader`：`static bool IsTextFile(string extension)`（大小写不敏感；白名单 `{ "", ".md", ".txt", ".json", ".cs", ".sql", ".log", ".yaml", ".yml", ".csv", ".html", ".htm", ".xml", ".gitignore" }`）；`static Task<string?> ReadHeadAsync(string path, CancellationToken cancellationToken = default)`：`FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)` 读最多 8192 字节 → `TextFileEncoding.Decode(bytes)`（**复用现成解码**）；`IOException` / `UnauthorizedAccessException` / `ArgumentException` → `null`。

`AiTranslationSession`：
```csharp
internal sealed class AiTranslationSession
{
    public AiTranslationSession(IReadOnlyList<ListedItem> items, IAiClient client, IAiTranslationCache cache, string language, Func<bool> isCurrent);
    public bool IsRunning { get; }
    public int Done { get; }
    public int Total { get; }
    public event EventHandler? ProgressChanged;   // 每批一次
    public Task StartAsync(CancellationToken cancellationToken = default);
    public void Stop();
    public Task SummarizeFilesAsync(IReadOnlyList<ListedItem> files, CancellationToken cancellationToken = default);
}
```
行为（钉死）：
- `StartAsync`：`IsRunning` 已为 `true` 则直接返回；否则置 `true`、`Total = items.Count`；先对所有条目回填缓存（翻译键 / 摘要键，命中即写 `TranslatedName` / `AiSummary`）；待处理 = 缺 `TranslatedName` 的条目 **或** 缺 `AiSummary` 的文件夹；`Enumerable.Chunk(20)` 后**单链串行**逐批处理。
- 每批开始前检查 `isCurrent()` 与取消令牌；`isCurrent()` 为 `false` → `Stop()` 并结束。
- 每批的 `AiPromptItem`：名称用 `ItemNameRaw`；文件夹附带子项名（`System.IO.Directory.EnumerateFileSystemEntries(item.ItemPath)`，取前 50 个，`IOException` / `UnauthorizedAccessException` / `ArgumentException` 时给空列表）；文件不带子项。
- 批次返回后逐条写回：`Translation` 非空 → 写 `TranslatedName`、清 `TranslatedNameError`、写缓存；`Translation` 为 `null` → 写 `TranslatedNameError`（`Strings.AiReplyMissingItem.GetLocalizedResource()`）且值保持为空；文件夹的 `Summary` 非空 → 写 `AiSummary`、清 `AiSummaryError`、写缓存；`Summary` 为 `null` 时摘要保持空白（不标错）。
- 批次抛异常：取消 → 结束；其余 → 该批条目写错误位（`Strings.AiRequestFailed`，**不是** `ex.Message`——错误位会作为单元格 tooltip 显示；异常细节用 `App.Logger?.LogWarning(ex, …)` 记录，每批一次），继续下一批。
- 每批结束重算 `Done`（`TranslatedName` 非空的条目数）并触发一次 `ProgressChanged`；全部结束或 `Stop()` 后 `IsRunning = false`，并 `SaveAsync()` 一次。
- `Stop()`：取消内部 `CancellationTokenSource`；在途请求被取消且不重试。
- `SummarizeFilesAsync`：逐个文件串行；`IsAiSummaryPending = true` → `IsTextFile` 为真才 `ReadHeadAsync` → `CompleteAsync(AiPromptKind.SummarizeFiles, [item], ct)` → 写 `AiSummary` / 清错误位 / 写缓存 → `IsAiSummaryPending = false`；异常写 `AiSummaryError`；结束后 `SaveAsync()` 一次。

`IAiTranslationService` / `AiTranslationService`（单例）：
```csharp
internal interface IAiTranslationService
{
    event EventHandler<IShellPage>? SessionChanged;
    bool IsRunning(IShellPage page);
    (int Done, int Total) GetProgress(IShellPage page);
    Task StartAsync(IShellPage page);
    void Stop(IShellPage page);
    Task GenerateFileSummariesAsync(IShellPage page, IReadOnlyList<ListedItem> files);
}
```
- 会话表按 `IShellPage` 实例保存；`StartAsync` 先停掉该页旧会话，再以 `items = page.ShellViewModel?.GetFullItemListSnapshot() ?? []`、`isCurrent = () => page.ShellViewModel?.CurrentFolder?.ItemPath == folderPath`（`folderPath` 为启动时捕获的 `CurrentFolder?.ItemPath ?? string.Empty`）新建并启动；状态变化时触发 `SessionChanged`。
- `GenerateFileSummariesAsync` 走该页会话的 `SummarizeFilesAsync`。
- 注册 `.AddSingleton<IAiTranslationService, AiTranslationService>()`。

`Resources.resw` 增加 `AiReplyMissingItem` = `The reply did not contain a translation for this item` 与 `AiRequestFailed` = `The AI request failed`。

- [ ] **步骤 4：运行测试验证通过，并构建应用**

运行：测试命令 + `Files.App` 构建。预期：测试全部通过；构建 0 错误。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Utils/AI src/Files.App/Data/Contracts/IAiTranslationService.cs src/Files.App/Services/App/AiTranslationService.cs src/Files.App/Helpers/Application/AppLifecycleHelper.cs src/Files.App/Strings/en-US/Resources.resw tests/Files.App.UnitTests/AI
git commit -m "feat: add AI translation session with batching, cancellation and caching"
```

---

## 任务 5：AI 设置页

**文件：**
- 创建：`src/Files.App/Views/Settings/AiPage.xaml`、`AiPage.xaml.cs`、`src/Files.App/ViewModels/Settings/AiViewModel.cs`
- 修改：`src/Files.App/Data/Enums/SettingsPageKind.cs`、`src/Files.App/ViewModels/Settings/SettingsPageViewModel.cs`、`src/Files.App/Views/Settings/SettingsPage.xaml.cs`、`src/Files.App/ViewModels/Settings/SettingsSearchIndexer.cs`、`src/Files.App/Strings/en-US/Resources.resw`
- 测试：无（设置页无 UI 测试基建；构建 + 任务 7 的虚拟机清单验收）

- [ ] **步骤 1：登记设置页（4 处）**

- `SettingsPageKind.cs`：`DevToolsPage,` 之后加 `AiPage,`
- `SettingsPageViewModel.cs`：`NavigationItems.Add(CreateNavigationItem(SettingsPageKind.AiPage, "SettingsItemAi", Strings.Ai.GetLocalizedResource(), "App.ThemedIcons.Settings.General.Translate"));`（复用现有图标键，**不新增图标资源**）
- `SettingsPage.xaml.cs`：`SettingsPageKind.AiPage => typeof(AiPage),`
- `SettingsSearchIndexer.cs`：`(SettingsPageKind.AiPage, Strings.Ai.GetLocalizedResource(), () => new AiPage()),`

- [ ] **步骤 2：实现设置页与 VM**

`AiPage.xaml`（模板 `DevToolsPage.xaml`）：`Page.DataContext` 放 `AiViewModel`；`wctcontrols:SettingsCard` 排 7 张卡——接口类型（`ComboBox`）、端点 URL（`TextBox`，`Text="{x:Bind ViewModel.EndpointUrl, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"`，`PlaceholderText="http://localhost:11434/v1"`）、API Key（`PasswordBox`）、模型名称（`TextBox`，`PlaceholderText="qwen2.5:7b"`）、目标语言（`ComboBox`，`ItemsSource="{x:Bind ViewModel.Languages}"`，另含一项"跟随界面语言"）、测试连接（`Button Command="{x:Bind ViewModel.TestConnectionCommand, Mode=OneWay}"` + 结果 `TextBlock`）、清除翻译缓存（`Button Command="{x:Bind ViewModel.ClearCacheCommand, Mode=OneWay}"`）；页首一段隐私说明 `TextBlock`。`PasswordBox.Password` 不可双向绑定：code-behind 里 `PasswordChanged` → `ViewModel.SetApiKey(PasswordBox.Password)`；`Loaded` 时若 `ViewModel.GetApiKey()` 非空则回填到 `PasswordBox.Password`；`Loaded` / `Unloaded` 调 `ViewModel.StartListening()` / `StopListening()`。

`AiViewModel`：`Ioc.Default.GetRequiredService<IAiSettingsService>() / IAiApiKeyStore / IAiClient / IAiTranslationCache`；显式 `ICommand` 属性 + `new RelayCommand(...)`（照 `DevToolsViewModel`）；属性 setter 直接写设置服务（即时生效，无"保存"按钮）；`Languages` 来自 `AppLanguageHelper.SupportedLanguages`（**复用**，不硬编码语言表）；`TestConnectionCommand` 用 `AiClient.CompleteAsync(AiPromptKind.TranslateAndSummarizeFolders, [new AiPromptItem("test", null, null, null)], ct)`，成功写 `Strings.SettingsAiTestSucceeded`、失败写 `Strings.SettingsAiTestFailed`（**不含异常消息**——它是英文且含请求 URI 与响应体；细节用 `App.Logger?.LogWarning(ex, …)` 记录），并用 `CancellationTokenSource` 限时 30 秒（超时按取消处理，客户端不再重试）；`ClearCacheCommand` 调 `IAiTranslationCache.Clear()`；`IsKeyPersisted` 来自 `IAiApiKeyStore.IsPersisted`，为 `false` 时显示便携版提示。

- [ ] **步骤 3：新增文案（en-US，追加到 `</root>` 之前）**

| 键 | 值 |
| --- | --- |
| `Ai` | `AI` |
| `SettingsAiApiType` | `API type` |
| `SettingsAiApiTypeDescription` | `OpenAI-compatible covers cloud services and local model servers such as Ollama, LM Studio and llama.cpp` |
| `SettingsAiApiTypeOpenAi` | `OpenAI compatible` |
| `SettingsAiApiTypeAnthropic` | `Anthropic Messages` |
| `SettingsAiEndpointUrl` | `Endpoint URL` |
| `SettingsAiEndpointUrlDescription` | `Base address; the request path is appended for the selected API type` |
| `SettingsAiApiKey` | `API key` |
| `SettingsAiApiKeyDescription` | `Stored in Windows Credential Manager; never written to the settings file. Leave empty for local model servers.` |
| `SettingsAiApiKeyNotPersisted` | `Portable build: the key is kept in memory for this session only and must be entered again next launch.` |
| `SettingsAiModelName` | `Model name` |
| `SettingsAiTargetLanguage` | `Target language` |
| `SettingsAiTargetLanguageFollow` | `Follow app language` |
| `SettingsAiTestConnection` | `Test connection` |
| `SettingsAiTestSucceeded` | `Connection succeeded` |
| `SettingsAiTestFailed` | `Connection failed` |
| `SettingsAiClearCache` | `Clear translation cache` |
| `SettingsAiClearCacheDescription` | `Cached translations and summaries are keyed by path, name and target language` |
| `SettingsAiPrivacyNote` | `Item names, and the beginning of text files you explicitly summarize, are sent to the endpoint above. Nothing is sent until you start a translation or generate a summary.` |

- [ ] **步骤 4：构建验证**

运行：全局约束里的 `Files.App` Debug x64 构建。预期：0 错误。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Data/Enums/SettingsPageKind.cs src/Files.App/ViewModels/Settings src/Files.App/Views/Settings src/Files.App/Strings/en-US/Resources.resw
git commit -m "feat: add AI settings page"
```

---

## 任务 6：接线——动作、工具栏与上下文菜单

**文件：**
- 创建：`src/Files.App/Actions/Content/AI/TranslateNamesAction.cs`、`GenerateAiSummaryAction.cs`
- 修改：`src/Files.App/Data/Items/ToolbarSections.cs`、`src/Files.App/UserControls/Toolbar.xaml.cs`、`src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs`、`src/Files.App/Strings/en-US/Resources.resw`
- 测试：无（构建 + 任务 7 的虚拟机清单验收）

- [ ] **步骤 1：实现两个动作**

`TranslateNamesAction`（`[GeneratedRichCommand]`，`ObservableObject, IToggleAction`，模板 `ToggleInfoPaneAction`）：
- 构造里取 `IContentPageContext`、`IAiTranslationService`、`IAiSettingsService`，订阅三者的 `PropertyChanged` / `SessionChanged`。
- `IsOn => context.ShellPage is { } page && service.IsRunning(page)`。
- `IsExecutable => settings.IsConfigured && context.PageType is ContentPageTypes.Folder or ContentPageTypes.Library`。
- `Label`：未运行 → `Strings.StartTranslating`；运行中 → `Strings.StopTranslating`。`ExtendedLabel`：未运行同 `Label`；运行中 → `Strings.AiTranslateProgress.GetLocalizedFormatResource(done, total)`（`service.GetProgress(page)`）。
- `Description` 随状态在 `StartTranslatingDescription` / `StopTranslatingDescription` 间切换；`Category` 用默认（不改 `ActionCategory`）；`Glyph => new(themedIconStyle: "App.ThemedIcons.Settings.General.Translate")`。
- `ExecuteAsync`：不可执行时直接返回；`IsOn` 时 `service.Stop(page)`，否则先 `detailsPage.SetAiColumnsVisible(true)`（`context.ShellPage?.SlimContentPage is DetailsLayoutPage`，照 `AutoFitColumnsAction` 的写法）再 `await service.StartAsync(page)`。
- 状态变化时 `OnPropertyChanged(nameof(IsOn))`、`nameof(Label)`、`nameof(ExtendedLabel)`、`nameof(Description)`、`nameof(IsExecutable)`。

`GenerateAiSummaryAction`（`[GeneratedRichCommand]`，`ObservableObject, IAction`）：`IsExecutable => settings.IsConfigured && context.PageType is ContentPageTypes.Folder or ContentPageTypes.Library && context.SelectedItems.Count > 0 && context.SelectedItems.All(i => i.PrimaryItemAttribute == StorageItemTypes.File)`；`ExecuteAsync` → `service.GenerateFileSummariesAsync(page, context.SelectedItems)`；订阅 `context.PropertyChanged` 与设置服务的 `PropertyChanged` 刷新 `IsExecutable`。

`Resources.resw` 增加 `StartTranslating` = `Start translating`、`StartTranslatingDescription` = `Translate the names in this folder and summarize its folders with the configured AI service`、`StopTranslating` = `Stop translating`、`StopTranslatingDescription` = `Stop the running translation`、`AiTranslateProgress` = `Stop translating ({0} / {1})`、`GenerateAiSummary` = `Generate AI summary`、`GenerateAiSummaryDescription` = `Summarize the selected files with the configured AI service`。

- [ ] **步骤 2：工具栏默认项与标签刷新**

- `ToolbarSections.cs` 的 `DefaultItemsByContext[AlwaysVisibleContextId]` 增加 `new(commandCode: nameof(CommandCodes.TranslateNames)),`（已有用户的布局由 `MergeNewDefaults` 自动补上，无需迁移）。
- `Toolbar.xaml.cs` 的 `CreateToggleButton` 里，给 `commandPropertyChanged` 增加分支：
  ```csharp
  else if (e.PropertyName is nameof(IRichCommand.ExtendedLabel))
  {
      button.Label = cmd.ExtendedLabel;
      ToolTipService.SetToolTip(button, cmd.HotKeyText is null ? cmd.ExtendedLabel : $"{cmd.ExtendedLabel} ({cmd.HotKeyText})");
  }
  ```

- [ ] **步骤 3：上下文菜单**

`ContentPageContextFlyoutFactory.GetBaseItemMenuItems` 的列表里加入：
```csharp
new ContextMenuFlyoutItemViewModelBuilder(Commands.GenerateAiSummary)
{
    IsVisible = AiSettings.IsConfigured
        && selectedItems.Count > 0
        && selectedItems.All(i => i.PrimaryItemAttribute == StorageItemTypes.File)
        && !currentInstanceViewModel.IsPageTypeSearchResults
        && !currentInstanceViewModel.IsPageTypeRecycleBin
        && !currentInstanceViewModel.IsPageTypeFtp
        && !currentInstanceViewModel.IsPageTypeZipFolder,
}.Build(),
```
（`AiSettings` 为该文件里新增的 `private static readonly IAiSettingsService AiSettings = Ioc.Default.GetRequiredService<IAiSettingsService>();`，与现有 `Commands` / `ModifiableCommands` 静态字段同款。）

- [ ] **步骤 4：构建验证**

运行：全局约束里的 `Files.App` Debug x64 构建。预期：0 错误（源生成器产出 `CommandCodes.TranslateNames` / `Commands.TranslateNames` / `Commands.GenerateAiSummary`）。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Actions src/Files.App/Data/Items/ToolbarSections.cs src/Files.App/UserControls/Toolbar.xaml.cs src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs src/Files.App/Strings/en-US/Resources.resw
git commit -m "feat: wire AI translation actions into toolbar and context menu"
```

---

## 任务 7：整体验证与打包

**文件：** 无新增源码；产物在 `artifacts/internal/<version>/`

- [ ] **步骤 1：构建与单元测试**

运行：`Files.App` Debug x64 构建；`Files.App.UnitTests` 构建 + 全量测试（本机被阻断时用独立宿主 + TMP 重定向）。
预期：0 错误；全部测试通过（含既有测试）。

- [ ] **步骤 2：虚拟机冒烟（逐条对照规格 §10 验收清单）**

在虚拟机里启动 Debug 构建并逐条核对（宿主机不得启动被测应用或截图）：
1. 设置未填 URL / 模型时工具栏按钮不可用；填好后可用。
2. 点「开始翻译」：两列出现，翻译名与文件夹摘要按批填入；按钮变为「停止翻译 (n / m)」并显示进度。
3. 翻译中途点「停止翻译」：在途批次取消，已得结果保留；再点「开始翻译」只补翻剩余条目。
4. 在第二个标签页同样开始翻译：两边互不取消、互不覆盖。
5. 再次点「开始翻译」（或重新进入同一目录）：缓存命中，不发请求。
6. 右键一个文本文件与一个 PDF（多选）→「生成 AI 摘要」：两格都出结果；文本文件请求带开头片段、PDF 不读内容。
7. 把当前目录换成搜索结果 / 回收站 / zip：按钮不可用，右键菜单无「生成 AI 摘要」。
8. 设置导出文件与 `user_settings.json` 中搜索不到 API Key；便携版下 Key 不落盘且设置页有提示。
9. 目标语言切换后重新点「开始翻译」：按新语言回填或请求。
10. 失败场景（端点指向不存在的地址）：批次失败、单元格留空且 tooltip 显示原因，界面不卡死。

- [ ] **步骤 3：Commit（如有未提交改动）并打包**

向维护者确认是否需要 bump 内部版本迭代（**不得自动 bump**）；提交后运行 `.github/scripts/Build-Internal.ps1 -PortableOnly`（需要签名 MSIX 时去掉该参数）。脚本会跑全量单测并在失败时中止。
预期：脚本成功产出 `artifacts/internal/<version>/portable/Files.Internal_<version>_x64-portable.zip`。

- [ ] **步骤 4：报告**

报告：产物路径、冒烟结果、任何未验证项或阻塞。若打包在本环境跑不通，如实报告阻塞，不得声称完成。

---

## 自检记录（计划作者执行）

- **规格覆盖**：两列（任务 3）、按钮与按页会话（任务 4 / 6）、文件摘要按需入口（任务 6）、AI 服务配置与凭据（任务 1 / 5）、请求形状与容错（任务 1 / 4）、缓存与回填（任务 2 / 4）、状态与验收（任务 7）。
- **简化（2026-12-12 审查后）**：与初版相比砍掉 `AiEndpoint` / `AiLanguage` / `AiCacheKeys` / `AiTextFileTypes` / `AiContracts` 五个小文件（并入所属类）、回复 DTO（改 `JsonDocument`）、自写 LRU（改用 `LruCache`）、第二条请求链（合并进同一请求）、导航回填钩子、列可用性钩子、`ActionCategory.Ai` 与转换器改动；源文件从 15 个降到 8 个，测试从 11 个文件降到 7 个，任务从 8 个降到 7 个。
- **步骤扫描**：实现步骤给签名、规则与钉死取值（20 条/批、单链串行、60 秒、重试 1 次、8192 字节、5000 条、列宽 220 / 320、提示词文案、字符串表），不写函数体；测试步骤给测试名与断言；UI 任务以构建 + 虚拟机清单验收（项目无 UI 单测基建）。
- **类型一致性**：`IAiClient.CompleteAsync`（任务 1）→ `AiTranslationSession`（任务 4）→ `IAiTranslationService`（任务 4）→ 两个动作（任务 6）；`AiTranslationCache`（任务 2）被任务 4 使用；`ListedItem` 五个属性（任务 3）被任务 4 / 6 使用；`AiApiType`（任务 1）被任务 5 使用；`SetAiColumnsVisible`（任务 3）被任务 6 调用。
- **审查重点**：五类风险分别落在任务 1（端点与回复）、任务 4（取消、换目录、大目录、隐私边界）、任务 1 / 5（凭据）。
- **比例**：任务以签名、取值与验证步骤为主，不复制实现；提示词与字符串表是钉死的文案，保留全文。

## 实现期裁决与偏差（执行期间追加）

| # | 裁决 / 偏差 | 原因 |
| --- | --- | --- |
| | | |
