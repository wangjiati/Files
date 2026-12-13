# AI 服务层重构（双服务槽、预设模板、内置示例服务、流式）实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 把"一个 AI 服务同时管翻译和摘要"改成"两个服务槽 + 预设模板"，自带腾讯免费体验包的两个示例服务（翻译 Hy MT、摘要 Hy4 flash），并让结果流式逐条显示。

**架构：** 预设（`AiServicePreset`）把协议、提示词风格、回复解析、能力、预算、语言名写法、内置密钥与到期日收在一处；`AiServiceResolver` 把"槽"解析成 `AiServiceConfig`；每个槽一个 `AiClient`（按预设选提示词与解析器，流式优先、整包回退）；`AiTranslationSession` 先保持单链整包，再升级为翻译链与摘要链并行、逐条写回；设置页分两段。

**技术栈：** C# / .NET 10、WinUI 3、CommunityToolkit.Mvvm、MSTest（Microsoft.Testing.Platform）、`HttpClient`（`ResponseHeadersRead` + SSE）、源生成 `JsonSerializerContext`（请求体）、`JsonDocument`（回复与 SSE 帧）、`PasswordVault`。

**规格：** `docs/superpowers/specs/2026-12-13-ai-service-presets-design.md`（取代 `2026-12-12-ai-name-translation-design.md` 的 §5.4 / §5.5；其余章节仍有效）

## 全局约束

- 遵循 `.editorconfig`；文本文件保持 CRLF、Tab 缩进；注释简洁、不重述代码。
- 禁止新增 `DllImport` / `ComImport`。
- 用户可见文案一律走资源：只改 `src/Files.App/Strings/en-US/Resources.resw`，追加到 `</root>` 之前；XAML 用 `{helpers:ResourceString Name=X}`，代码用 `Strings.X.GetLocalizedResource()`。
- **密钥**：用户密钥只经 `PasswordVault`（翻译槽 `Files:AiApiKey`，摘要槽 `Files:AiApiKey:Summary`），所有凭据库调用 try/catch；**内置密钥是代码常量，绝不进设置服务 / `user_settings.json` / 设置导出 / 日志**；内置密钥只用于"内置预设 + 端点与模型仍是该预设默认值 + 用户没填自己的密钥"。
- JSON：请求体走源生成 `JsonSerializerContext`；回复与 SSE 帧用 `JsonDocument` 读；禁止反射序列化与手写 `JsonSerializerOptions`。
- 不改动磁盘上的任何文件 / 文件夹名与内容；读文件只读开头 8192 字节。
- 请求参数：翻译每批 `min(20, 预设单批上限)`；摘要每批 20 条、文件夹子项最多 50 个；空闲超时 60 秒（流式）；网络错误 / 5xx / 429 在**尚未产出任何结果**时重试 1 次，4xx 不重试，用户取消不重试。
- 缓存键不变：翻译 `tr|{ItemPath}|{ItemNameRaw}|{语言}`，摘要 `sum|{ItemPath}|{语言}|{ItemDateModifiedReal.UtcTicks}`；容量 5000；落在 `AppRuntime.Current.CacheDirectory`。
- 写进条目的错误文本必须是资源文案；异常细节只进 `App.Logger`。
- 构建（不并行）：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`。本机没有 `pwsh.exe`，用 `powershell.exe -NoProfile -Command "& { Import-Module 'C:\Program Files\Microsoft Visual Studio\18\Professional\Common7\Tools\Microsoft.VisualStudio.DevShell.dll'; Enter-VsDevShell 7ac2ee5b -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64'; <msbuild 命令> }"`（实例 ID 由 `vswhere -latest -property instanceId` 实测）。
- 测试：`msbuild tests\Files.App.UnitTests\Files.App.UnitTests.csproj -restore -t:Build -p:Configuration=Debug -p:Platform=x64 -p:Distribution=Portable -m:1 -nr:false -v:quiet -clp:ErrorsOnly`，然后 `dotnet test tests\Files.App.UnitTests\Files.App.UnitTests.csproj -c Debug -p:Platform=x64 -p:Distribution=Portable --no-build --no-restore`（必须在 DevShell 内）。基线 715/715。**每个任务结束时应用与测试工程都必须能编译、全量测试通过。**
- 每个任务结束 commit；只改与任务相关的文件；不顺手重构。UI 验证只能在虚拟机 / Windows Sandbox 里做。

## 取舍与假设

- **两把内置密钥的明文只在任务 1 的分派说明里给出**，不写进计划与规格文档；代码里集中放在 `AiBuiltInServices.cs`。
- 旧设置（`ApiType` / `EndpointUrl` / `ModelName` / `IsConfigured`）直接废弃，不做迁移：功能尚未发布；`UserSettingsJsonSerializationContext` 里保留 `AiApiType` 登记无害。
- 「测试连接」与单文件摘要走整包路径；只有批量翻译与批量文件夹摘要走流式。
- 内置到期判断用系统时钟（UTC），只对"正在使用内置密钥"的请求生效。
- 任务划分保证每一步都能编译：接口的破坏性变更与它们的调用点放在同一个任务里。

---

## 任务 1：预设、双槽设置、密钥分槽与调用点适配

**文件：**
- 创建：`src/Files.App/Utils/AI/AiServicePreset.cs`、`src/Files.App/Utils/AI/AiBuiltInServices.cs`、`src/Files.App/Data/Contracts/IAiServiceResolver.cs`、`src/Files.App/Utils/AI/AiServiceResolver.cs`
- 修改：`src/Files.App/Data/Contracts/IAiSettingsService.cs`、`src/Files.App/Services/Settings/AiSettingsService.cs`、`src/Files.App/Data/Contracts/IAiApiKeyStore.cs`、`src/Files.App/Utils/AI/AiApiKeyStore.cs`、`src/Files.App/Utils/AI/AiLanguage.cs`、`src/Files.App/Utils/AI/AiClient.cs`（仅请求 DTO 与 `AiJsonContext`）、`src/Files.App/Data/Contracts/IAiTranslationService.cs`、`src/Files.App/Services/App/AiTranslationService.cs`（仅加 `CanSummarize`）、`src/Files.App/Actions/Content/AI/TranslateNamesAction.cs`、`GenerateAiSummaryAction.cs`、`src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs`、`src/Files.App/ViewModels/Settings/AiViewModel.cs`、`src/Files.App/Views/Settings/AiPage.xaml(.cs)`（仅适配编译）
- 测试：`tests/Files.App.UnitTests/AI/AiServicePresetsTests.cs`、`AiServiceResolverTests.cs`、`AiLanguageTests.cs`（新建）；`AiApiKeyStoreTests.cs`、`AiClientTests.cs`（适配新接口）

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiServicePresetsTests
{
    [TestMethod]
    public void BuiltInPresets_HaveExpectedShape()
    // tencent-hy-mt: OpenAiCompatible, Delimited, ChineseName, SupportsSummary=false, MaxBatchSize=20, MaxFolderChildren=0, 内置端点/模型/密钥/到期日非空
    // tencent-hy4-flash: OpenAiCompatible, JsonObjects, EnglishName, SupportsSummary=true, MaxFolderChildren=50, Tuning.DisableThinking=true, 内置非空
    // openai-chat / anthropic-messages: 无内置密钥与到期日, SupportsSummary=true, SupportsStreaming=true
    [TestMethod]
    public void Get_UnknownId_Throws()
}

[TestClass]
public class AiServiceResolverTests
{
    // FakeSettings : IAiSettingsService（内存字典）, FakeKeyStore : IAiApiKeyStore
    [TestMethod] public void Resolve_Translation_DefaultsToBuiltInTencentHyMt()
    [TestMethod] public void Resolve_Summary_DefaultsToBuiltInTencentHy4Flash()
    [TestMethod] public void Resolve_UserEndpointOrModel_DropsBuiltInKey()      // 改了端点或模型 → 不带内置密钥
    [TestMethod] public void Resolve_UserKey_OverridesBuiltInKey()
    [TestMethod] public void Resolve_UsesOtherService_DelegatesToOtherSlot()
    [TestMethod] public void Resolve_BuiltInAfterExpiry_IsExpired()
    [TestMethod] public void IsAvailable_EmptyEndpointAndModelAndNoBuiltIn_False()
}

[TestClass]
public class AiLanguageTests
{
    [TestMethod]
    [DataRow("zh-CN", AiLanguageStyle.ChineseName, "中文")]
    [DataRow("en", AiLanguageStyle.ChineseName, "英语")]
    [DataRow("ja", AiLanguageStyle.ChineseName, "日语")]
    public void ToLanguageName_ChineseStyle(string code, AiLanguageStyle style, string expected)
    [TestMethod] public void ToLanguageName_ChineseStyle_UnknownCode_FallsBackToNativeName()
    [TestMethod] public void ToLanguageName_EnglishStyle_UsesEnglishName()
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：全局约束里的测试命令。预期：编译失败。

- [ ] **步骤 3：实现预设与配置层**

`AiServicePreset.cs`：
```csharp
internal enum AiPromptStyle { Delimited, JsonObjects }
internal enum AiLanguageStyle { ChineseName, EnglishName }
internal sealed record AiRequestTuning(bool DisableThinking = false, string? ReasoningEffort = null);
internal sealed record AiServicePreset(
    string Id, AiApiType ApiType, AiPromptStyle PromptStyle, AiLanguageStyle LanguageStyle,
    bool SupportsSummary, bool SupportsStreaming, int MaxBatchSize, int MaxFolderChildren,
    string? DefaultEndpointUrl, string? DefaultModel, string? BuiltInApiKey, DateOnly? BuiltInExpiresOn,
    AiRequestTuning Tuning);
internal static class AiServicePresets { /* All 四个预设；Get(id) 未知抛 KeyNotFoundException */ }
```
四个预设取值见规格 §5.2；`tencent-hy-mt`：`MaxBatchSize = 20`、`MaxFolderChildren = 0`、`SupportsSummary = false`；`tencent-hy4-flash`：`MaxFolderChildren = 50`、`Tuning = new(DisableThinking: true)`。

`AiBuiltInServices.cs`：`EndpointUrl = "https://tokenhub.tencentmaas.com/v1"`、`TranslationModel = "hy-mt3-plus"`、`SummaryModel = "hy4-flash"`、`TranslationApiKey`、`SummaryApiKey`、`ExpiresOn = new DateOnly(2027, 12, 13)`；注释写明"公开的一次性免费密钥，随二进制分发，被滥用即轮换"。

`IAiSettingsService` 改为双槽：`TranslationPresetId`（默认 `"tencent-hy-mt"`）、`TranslationUsesSummaryService`、`TranslationEndpointUrl`、`TranslationModelName`；`SummaryPresetId`（默认 `"tencent-hy4-flash"`）、`SummaryUsesTranslationService`、`SummaryEndpointUrl`、`SummaryModelName`；`TargetLanguage` 与 `ResolveTargetLanguage()` 保留。字符串默认空 = 用预设默认。实现照 `DevToolsSettingsService` 的写法；**删除** `ApiType` / `EndpointUrl` / `ModelName` / `IsConfigured`。

`IAiApiKeyStore` 分槽：`GetApiKey(AiServiceSlot)` / `SetApiKey(AiServiceSlot, string)` / `IsPersisted(AiServiceSlot)`，`AiServiceSlot { Translation, Summary }`；凭据名 `Files:AiApiKey`（翻译）、`Files:AiApiKey:Summary`（摘要），user `ApiKey`。

`AiServiceResolver`（单例，注入 `IAiSettingsService` + `IAiApiKeyStore`）：`AiServiceConfig Resolve(AiServiceSlot slot)`、`bool IsAvailable(AiServiceSlot slot)`。`AiServiceConfig(AiServicePreset Preset, string EndpointUrl, string ModelName, string ApiKey, bool IsBuiltIn, bool IsExpired)`。规则：`UsesOtherService` 为真 → 解析另一个槽；**内置模式**（预设带内置默认值且该槽 `*UsesBuiltInService` 为真）：端点 = 预设默认、模型 = 预设默认、密钥 = 预设内置密钥、`IsBuiltIn = true`，并**忽略**用户保存的密钥与填写的端点 / 模型；**自定义模式**：端点与模型取用户填写的值（必须非空，不回退预设默认）、密钥取用户保存的（可空）、`IsBuiltIn = false`；`IsExpired = IsBuiltIn && BuiltInExpiresOn < DateOnly.FromDateTime(DateTime.UtcNow)`；无端点或无模型 → 不可用。（执行时此项按裁决改过：原计划的"用户密钥优先、空值回退预设默认"会让用户已保存的密钥被发往内置端点，见文末裁决表。）

`AiLanguage.ToLanguageName(string? code, AiLanguageStyle style)`：中文风格用内置映射表（`zh-CN`/`zh-TW`/`en`/`ja`/`ko`/`de`/`fr`/`es`/`ru`/`pt`/`it`/`ar`），未知代码回退 `CultureInfo.NativeName`；英文风格用 `EnglishName`。

`AiClient.cs` 的请求 DTO 增加可选字段（空则省略）：`AiChatRequest(..., bool? Stream, AiThinkingOptions? Thinking, string? ReasoningEffort)`、`AiAnthropicRequest(..., bool? Stream, AiThinkingOptions? Thinking)`、`AiThinkingOptions(string Type)`；`AiJsonContext` 登记 `AiThinkingOptions`。

- [ ] **步骤 4：适配调用点（保持行为、保证编译）**

`IAiTranslationService` 增加 `bool CanSummarize { get; }`；`AiTranslationService` 用 `IAiServiceResolver` 计算（摘要槽可用且预设 `SupportsSummary`）。`TranslateNamesAction.IsExecutable` 的"已配置"改为 `resolver.IsAvailable(AiServiceSlot.Translation)`；`GenerateAiSummaryAction` 改为 `resolver.IsAvailable(AiServiceSlot.Summary) && service.CanSummarize`（并在 `!CanSummarize` 时 `ExecuteAsync` 直接返回）；菜单项 `IsVisible` 同步。`AiViewModel` / `AiPage.xaml` 改为绑定**翻译槽**的成员（预设、端点、模型、密钥），「测试连接」暂时仍用现有 `IAiClient.CompleteAsync`（任务 2 会换成 `TestAsync`）；其余 UI 不动。适配 `AiClientTests` / `AiApiKeyStoreTests` 里用到的旧接口成员。

- [ ] **步骤 5：运行测试验证通过，并构建应用**

运行：测试命令 + `Files.App` 构建。预期：全部通过；构建 0 错误。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Utils/AI src/Files.App/Data/Contracts src/Files.App/Services src/Files.App/Actions src/Files.App/Data/Factories src/Files.App/ViewModels/Settings src/Files.App/Views/Settings tests/Files.App.UnitTests/AI
git commit -m "feat: add AI service presets, two service slots and per-slot key storage"
```

---

## 任务 2：客户端按预设驱动（整包路径）、错误分类、到期、调参

**文件：**
- 修改：`src/Files.App/Data/Contracts/IAiClient.cs`、`src/Files.App/Utils/AI/AiClient.cs`、`src/Files.App/Utils/AI/AiPrompts.cs`、`src/Files.App/Utils/AI/AiReplyParser.cs`、`src/Files.App/Utils/AI/AiTranslationSession.cs`、`src/Files.App/Services/App/AiTranslationService.cs`、`src/Files.App/Helpers/Application/AppLifecycleHelper.cs`、`src/Files.App/Strings/en-US/Resources.resw`
- 测试：`tests/Files.App.UnitTests/AI/AiClientTests.cs`（重写）、`AiReplyParserTests.cs`（扩展）、`AiTranslationSessionTests.cs`（适配）

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiClientTests
{
    // StubHandler : HttpMessageHandler —— 记录请求，按队列返回响应
    [TestMethod] public async Task TranslateNamesAsync_DelimitedPreset_SendsChinesePromptAndSplitsReply()
    // 请求体含 "stream": false 与中文 system 提示词；回复 "文档<SEP>设计书" → ["文档","设计书"]
    [TestMethod] public async Task TranslateNamesAsync_DelimitedPreset_CountMismatch_ThrowsReplyMismatch()
    [TestMethod] public async Task TranslateNamesAsync_DelimitedPreset_TrimsSegmentsAndIgnoresTrailingSeparator()
    [TestMethod] public async Task SummarizeFoldersAsync_JsonPreset_ParsesIndexAndSummary()
    // 回复 [{"i":0,"s":"项目文档"},{"i":2,"s":"依赖包"}]，期望 3 → ["项目文档", null, "依赖包"]
    [TestMethod] public async Task SummarizeFoldersAsync_DisableThinkingPreset_SendsThinkingDisabled()
    [TestMethod] public async Task SummarizeFoldersAsync_TuningRejected400_RetriesWithoutTuning()
    [TestMethod] public async Task Complete_Unauthorized_ThrowsUnauthorizedKind()   // 401 / 403
    [TestMethod] public async Task Complete_RateLimited_RetriesOnceThenThrowsRateLimitedKind()
    [TestMethod] public async Task Complete_BadRequest_DoesNotRetry()
    [TestMethod] public async Task Complete_ExpiredConfig_ThrowsBeforeSending()     // 请求数为 0
    [TestMethod] public async Task Complete_Cancelled_DoesNotRetry()
    [TestMethod] public async Task Complete_NotAvailable_Throws()
}

[TestClass]
public class AiReplyParserTests
{
    // 既有 TryParseBatchReply 测试保留；新增：
    [TestMethod] public void TryParseDelimited_ExactCount_ReturnsSegments()
    [TestMethod] public void TryParseDelimited_CountMismatch_ReturnsFalse()
    [TestMethod] public void TryParseDelimited_IgnoresSurroundingWhitespaceAndProse()
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：同任务 1。预期：编译失败（`IAiClient` 签名与 `AiClient` 构造已变）。

- [ ] **步骤 3：实现客户端**

`AiClient` 构造 `(AiServiceConfig config, HttpClient httpClient)`；属性 `bool SupportsSummary => _config.Preset.SupportsSummary`、`int MaxBatchSize => _config.Preset.MaxBatchSize`。方法（整包路径）：
- `Task<IReadOnlyList<string?>> TranslateNamesAsync(IReadOnlyList<string> names, CancellationToken ct)`
- `Task<IReadOnlyList<string?>> SummarizeFoldersAsync(IReadOnlyList<AiFolderDescriptor> folders, CancellationToken ct)`
- `Task<string> SummarizeFileAsync(AiFileDescriptor file, CancellationToken ct)`
- `Task TestAsync(CancellationToken ct)`（翻译一个 `"test"`）

提示词（钉死）：
- 分隔符翻译 system：「你是一个专业的翻译助手。」；user：「请把下面用 `<SEP>` 分隔的每一项翻译成{targetLanguage}。输出必须包含相同数量的项，用 `<SEP>` 分隔，顺序与输入一致，只输出翻译结果，不要输出解释。」+ 空行 + 名称用 `<SEP>` 连接。`targetLanguage` = `AiLanguage.ToLanguageName(settings.ResolveTargetLanguage(), preset.LanguageStyle)`。
- JSON 摘要 system：「You describe what each folder is for, in {language}, in one short sentence of at most 30 characters. Reply with JSON only: an array of objects `{"i": <index>, "s": <summary>}`, one per input folder, in the same order. Do not add explanations.」；user 为 `AiPromptItem[]` 的 JSON（含 `children`，上限 `preset.MaxFolderChildren`）。
- 单文件摘要沿用现有英文提示词，只取 `s`。

解析：分隔符预设用 `AiReplyParser.TryParseDelimited(reply, expected, out segments)`（按 `<SEP>` 切分、逐段 `Trim`、去掉首尾空段、数量必须等于 `expected`）；JSON 预设用既有 `TryParseBatchReply` 取 `Summary` 字段。

调参：`preset.Tuning.DisableThinking` 为真时请求带 `thinking: {"type":"disabled"}`；收到 400 时去掉调参重发一次（只一次）。

错误分类：`AiClientException` 增加 `AiFailureKind Kind`（`RequestFailed` / `Unauthorized` / `RateLimited` / `Expired` / `ReplyMismatch` / `NotAvailable`）；401/403 → `Unauthorized`，429 → `RateLimited`（仍按现有规则重试 1 次），`IsExpired` → 发请求前抛 `Expired`，其余非 2xx / 传输失败 / 解析失败 → `RequestFailed`，条数不符 → `ReplyMismatch`。超时与用户取消的区分沿用 `cancellationToken.IsCancellationRequested`。

`AppLifecycleHelper`：不再注册单例 `IAiClient`；注册 `IAiServiceResolver`（单例）与按槽创建 `AiClient` 的工厂（`Func<AiServiceSlot, IAiClient>`，内部用共享 `HttpClient`）。

- [ ] **步骤 4：会话与服务最小适配（单链、顺序、整包）**

`AiTranslationSession` 构造改为 `(IReadOnlyList<ListedItem> items, IAiClient translationClient, IAiClient? summaryClient, IAiTranslationCache cache, string language, Func<bool> isCurrent)`；`public bool CanSummarize => _summaryClient is not null`。批循环内：先 `TranslateNamesAsync` 写 `TranslatedName`，再对同批文件夹 `SummarizeFoldersAsync` 写 `AiSummary`（摘要客户端为 null 时跳过）；其余行为（缓存、续翻、取消、错误位）不变。`AiTranslationService` 从解析器取两个客户端传给会话；`GenerateFileSummariesAsync` 在 `!CanSummarize` 时直接返回。

`Resources.resw` 新增：`AiRequestUnauthorized` = `The AI service rejected the API key, or the built-in free quota is used up.`；`AiRequestRateLimited` = `The AI service is rate limiting requests. Try again later.`；`AiBuiltInExpired` = `The built-in free quota expired on 2027-12-13. Configure your own AI service.`；`AiReplyMismatch` = `The AI service returned an unexpected number of results.`。会话按 `Kind` 选文案。

- [ ] **步骤 5：运行测试验证通过，并构建应用**

运行：测试命令 + `Files.App` 构建。预期：全部通过；构建 0 错误。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Data/Contracts/IAiClient.cs src/Files.App/Utils/AI src/Files.App/Services/App src/Files.App/Helpers/Application/AppLifecycleHelper.cs src/Files.App/Strings/en-US/Resources.resw tests/Files.App.UnitTests/AI
git commit -m "feat: drive the AI client from service presets with failure classification"
```

---

## 任务 3：流式、逐条写回与双链并行

**文件：**
- 创建：`src/Files.App/Utils/AI/AiSseReader.cs`、`src/Files.App/Utils/AI/AiIncrementalReplyParser.cs`
- 修改：`src/Files.App/Data/Contracts/IAiClient.cs`、`src/Files.App/Utils/AI/AiClient.cs`、`src/Files.App/Utils/AI/AiTranslationSession.cs`
- 测试：`tests/Files.App.UnitTests/AI/AiSseReaderTests.cs`、`AiIncrementalReplyParserTests.cs`、`AiClientStreamingTests.cs`、`AiTranslationSessionTests.cs`（扩展）

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestClass]
public class AiSseReaderTests
{
    // StubStream：按段吐出字节（可切成任意边界）
    [TestMethod] public async Task ReadTextDeltas_OpenAi_ReadsDeltaContent()
    [TestMethod] public async Task ReadTextDeltas_IgnoresReasoningContent()
    [TestMethod] public async Task ReadTextDeltas_Anthropic_ReadsContentBlockDeltaText()
    [TestMethod] public async Task ReadTextDeltas_HandlesDataPrefixWithoutSpace_AndComments()
    [TestMethod] public async Task ReadTextDeltas_StopsAtDoneSentinel()
    [TestMethod] public async Task ReadTextDeltas_InvalidUtf8_DoesNotThrow()
}

[TestClass]
public class AiIncrementalReplyParserTests
{
    [TestMethod] public void Delimited_EmitsSegmentWhenSeparatorCompletes()      // "文档<SE" + "P>设计书" → 先出 "文档"，再出 "设计书"
    [TestMethod] public void Delimited_FinalSegmentEmittedOnComplete()
    [TestMethod] public void Delimited_CountMismatchOnComplete_ReturnsFalse()
    [TestMethod] public void Json_EmitsObjectWhenBraceCloses()                  // 对象被拆成多段
    [TestMethod] public void Json_IgnoresProseBeforeArray()
    [TestMethod] public void Json_MalformedObject_IsSkipped()
}

[TestClass]
public class AiClientStreamingTests
{
    [TestMethod] public async Task TranslateNamesStreamingAsync_YieldsItemsInOrder()
    [TestMethod] public async Task SummarizeFoldersStreamingAsync_YieldsItemsInOrder()
    [TestMethod] public async Task Streaming_NonSseResponse_FallsBackToWholeBody()
    [TestMethod] public async Task Streaming_TransportErrorBeforeFirstItem_RetriesOnce()
    [TestMethod] public async Task Streaming_ErrorAfterFirstItem_DoesNotRetry()
    [TestMethod] public async Task Streaming_Cancelled_Stops()
    [TestMethod] public async Task Streaming_IdleTimeout_Cancels()
}

[TestClass]
public class AiTranslationSessionTests
{
    // 既有测试适配为新客户端接口；新增：
    [TestMethod] public async Task StartAsync_WritesEachTranslationAsItArrives()      // 产出 3 条 → 写回顺序与产出顺序一致，每条都触发 ProgressChanged
    [TestMethod] public async Task StartAsync_SummaryChainRunsInParallelWhenClientProvided()
    [TestMethod] public async Task StartAsync_ItemsNotEmitted_GetMissingItemError()
    [TestMethod] public async Task StartAsync_StreamFailureAfterSomeItems_KeepsResultsAndMarksRest()
    [TestMethod] public async Task Stop_CancelsBothChainsAndKeepsResults()
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：同任务 1。预期：编译失败。

- [ ] **步骤 3：实现 SSE 读取与增量解析**

`AiSseReader`：`IAsyncEnumerable<string> ReadTextDeltasAsync(Stream stream, AiApiType type, CancellationToken ct)`——逐行读；`data:` 前缀（有无空格均可）后的 JSON 用 `JsonDocument` 解析：OpenAI 兼容取 `choices[0].delta.content`（**忽略** `reasoning_content` 等其他字段），Anthropic 取 `type == "content_block_delta"` 的 `delta.text`；`data: [DONE]` 结束；空行与 `:` 开头的注释行跳过；非法 UTF-8 用替换解码不抛。空闲超时 60 秒：每读一行用带超时的取消令牌（链接外部 `ct`），超时按取消处理。

`AiIncrementalReplyParser`：`Feed(string chunk)` / `Complete()`；分隔符模式（缓冲到 `<SEP>` 即产出前一段，`Complete()` 产出尾段，段数与期望不符返回 false）与 JSON 对象模式（跟踪 `[` 之后的对象边界：字符串与转义、嵌套深度；对象闭合即用 `JsonDocument` 解析并产出 `(index, text)`；数组前的文字忽略；解析失败的对象跳过）。产出类型 `AiStreamItem(int Index, string Text)`。

`IAiClient` 增加 `IAsyncEnumerable<AiStreamItem> TranslateNamesStreamingAsync(IReadOnlyList<string> names, CancellationToken ct)` 与 `SummarizeFoldersStreamingAsync(IReadOnlyList<AiFolderDescriptor> folders, CancellationToken ct)`。`AiClient` 实现：请求带 `stream: true`，`SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)`；响应 `Content-Type` 含 `text/event-stream` → 走 SSE；否则读整包后按任务 2 的整包解析逐条产出。**只有在尚未产出任何条目时**才对传输错误 / 5xx / 429 重试 1 次；产出过条目后不再重试，直接抛。

- [ ] **步骤 4：会话改为双链并行、逐条写回**

翻译链：缺 `TranslatedName` 的条目按 `Chunk(min(20, 翻译客户端 MaxBatchSize))`；`await foreach` 流式产出，**每条**写 `TranslatedName` / 清错误位 / 写缓存 / 重算 `Done` / 触发 `ProgressChanged`；流结束后没产出到的条目标 `Strings.AiReplyMissingItem`；异常按 `AiClientException.Kind` 选文案，已产出的保留、未产出的标错。摘要链（摘要客户端非空时）：缺 `AiSummary` 的文件夹按 `Chunk(20)` 流式逐条写 `AiSummary`。两条链 `Task.WhenAll` 并行、各自串行；`Stop()` 取消两条；`isCurrent()` 在每批开始前与每条产出前检查；结束时 `SaveAsync()` 一次。`SummarizeFilesAsync` 用摘要客户端的整包 `SummarizeFileAsync`。

- [ ] **步骤 5：运行测试验证通过，并构建应用**

运行：测试命令 + `Files.App` 构建。预期：全部通过；构建 0 错误。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Utils/AI src/Files.App/Data/Contracts/IAiClient.cs tests/Files.App.UnitTests/AI
git commit -m "feat: stream AI replies and write results as they arrive"
```

---

## 任务 4：设置页两段、动作与菜单的最终行为、文案

**文件：**
- 修改：`src/Files.App/Views/Settings/AiPage.xaml(.cs)`、`src/Files.App/ViewModels/Settings/AiViewModel.cs`、`src/Files.App/Actions/Content/AI/TranslateNamesAction.cs`、`GenerateAiSummaryAction.cs`、`src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs`、`src/Files.App/Strings/en-US/Resources.resw`
- 测试：无（UI；构建 + 任务 5 的沙盒冒烟）

- [ ] **步骤 1：实现设置页两段**

模板仍是 `DevToolsPage`。两段卡片——**名称翻译服务**、**摘要服务**，每段含：预设下拉（四个预设 + 「与另一个服务相同」）、端点 URL、模型、API Key（`PasswordBox` + `PasswordChanged`，值未变不写）、测试连接按钮与结果（对当前槽的客户端调用 `TestAsync`，限时 30 秒；失败只显示资源文案，细节进 `App.Logger`）。顶部一条内置服务说明 `TextBlock`：使用腾讯免费体验包、作者未充值、不保证可用、到期时间 2027-12-13、文档链接 `https://cloud.tencent.com/document/product/1823/132252`、以及"名称会发送到该端点"的隐私提示。底部保留「目标语言」「清除翻译缓存」。摘要槽不可用时显示 `Strings.SettingsAiSummaryUnavailable`。

- [ ] **步骤 2：动作与菜单**

- `TranslateNamesAction.IsExecutable`：`IsOn || (resolver.IsAvailable(Translation) && 页面类型 && 详细信息视图)`。
- `GenerateAiSummaryAction.IsExecutable`：`resolver.IsAvailable(Summary) && service.CanSummarize && !IsRunning && 选中项全是文件`；`ExecuteAsync` 在不可执行时直接返回；生成前先 `SetAiColumnsVisible(true)`。
- 菜单项 `IsVisible` 同步含 `CanSummarize`。
- 动作与菜单订阅设置服务的 `PropertyChanged` 刷新。

- [ ] **步骤 3：新增文案（en-US）**

`SettingsAiTranslationService` = `Name translation service`；`SettingsAiSummaryService` = `Summary service`；`SettingsAiPreset` = `Preset`；`SettingsAiUseOtherService` = `Use the other service`；`SettingsAiBuiltInNotice` = `The built-in services use Tencent's free trial package. The app author has not paid for it, so availability is not guaranteed. The free trial expires on 2027-12-13.`；`SettingsAiBuiltInDocs` = `Tencent documentation`；`SettingsAiPresetTencentHyMt` = `Tencent Hunyuan Hy MT (built-in example)`；`SettingsAiPresetTencentHy4Flash` = `Tencent Hunyuan Hy4 flash (built-in example)`；`SettingsAiPresetOpenAi` = `OpenAI compatible`；`SettingsAiPresetAnthropic` = `Anthropic Messages`；`SettingsAiSummaryUnavailable` = `No summary service is configured, so folder and file summaries are unavailable.`

- [ ] **步骤 4：构建验证**

运行：`Files.App` Debug x64 构建 + 全量单测。预期：0 错误；单测全通过。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Views/Settings src/Files.App/ViewModels/Settings src/Files.App/Actions src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs src/Files.App/Strings/en-US/Resources.resw
git commit -m "feat: configure translation and summary services separately in settings"
```

---

## 任务 5：整体验证与打包

**文件：** 无新增源码；产物在 `artifacts/internal/<version>/`

- [ ] **步骤 1：构建与全量单测**

运行：全局约束里的构建与测试命令。预期：0 错误；全部通过。

- [ ] **步骤 2：Commit（如有未提交改动）并打包**

确认工作树干净；不 bump 版本；`.github/scripts/Build-Internal.ps1 -PortableOnly -ReplaceExistingRelease`。预期：产物 `artifacts/internal/4.4.0.1/portable/Files.Internal_4.4.0.1_x64-portable.zip`。

- [ ] **步骤 3：沙盒校验与冒烟**

在 Windows Sandbox 内跑**未修改**的 `Test-ReleaseArtifacts.ps1`（官方 wrapper 若因沙盒镜像缺 `Microsoft.PowerShell.Archive` 而失败，沿用既有自写驱动）；最小冒烟尽量覆盖：全新安装即可用（内置服务）、翻译逐条出现、摘要链可用、断开摘要槽后右键无「生成 AI 摘要」、内置密钥未发往自定义端点。**不要**在沙盒里用内置密钥打真实端点（共享额度）；用本地 stub 验证链路。

- [ ] **步骤 4：更新验证报告并报告**

更新 `docs/superpowers/plans/2026-12-13-ai-name-translation-verification.md`；报告产物路径、校验结果、未验证项、任何阻塞。

---

## 自检记录（计划作者执行）

- **规格覆盖**：双槽（任务 1）、预设（任务 1）、内置密钥与到期（任务 1 / 2）、整包按预设（任务 2）、流式（任务 3）、双链与逐条写回（任务 3）、设置页（任务 4）、动作与菜单（任务 1 / 4）、缓存（沿用）、验收（任务 5）。
- **步骤扫描**：实现步骤给签名、钉死的提示词与取值（批次、预算、超时、重试、到期日、内置端点与模型），不写函数体；测试步骤给测试名与断言；UI 任务以构建 + 沙盒清单验收。
- **类型一致性**：`AiServiceConfig`（任务 1）→ `AiClient`（任务 2 / 3）→ `AiTranslationSession`（任务 2 / 3）→ `IAiTranslationService.CanSummarize`（任务 1）→ 动作与菜单（任务 1 / 4）；`AiFailureKind`（任务 2）被任务 3 用于选文案；`AiStreamItem`（任务 3）被任务 3 的会话消费。
- **审查重点**：内置密钥不得发往自定义端点；到期后不得发请求；流式断流与重试语义；分隔符数量不符；JSON 增量解析的边界；两把内置密钥不进设置文件与日志。
- **比例**：任务以签名、取值与验证步骤为主；提示词与字符串表是钉死的文案，保留全文。

## 实现期裁决与偏差（执行期间追加）

| # | 裁决 / 偏差 | 原因 |
| --- | --- | --- |
| 1 | 槽解析改为显式「使用内置示例服务」开关（默认开）：内置模式全取预设内置值并忽略用户密钥与端点；自定义模式端点 / 模型必须用户填写 | 原规则的"用户密钥优先、空值回退预设默认"会把用户已保存的密钥（如试用的 DeepSeek 密钥）发往内置腾讯端点 |
| 2 | 未知预设 id 视为不可用，不抛异常 | 设置文件被手改或来自更新版本时，按钮与右键菜单求值会崩 |
| 3 | 目标语言改为方法参数传入客户端；语言名查表按「精确代码 → 两字母 ISO → `NativeName`」 | 客户端用服务定位器会带来隐藏依赖与跨机器不确定的测试；原映射表对应用实际产生的代码几乎全不命中 |
| 4 | Hy4 flash 预设发 `thinking: {"type":"disabled"}` | 实测默认深度思考 3.4 s、关闭后 1.8 s |
| 5 | 400 / 422 时去掉 `stream` 或调参重发一次，不占重试预算；429 仍走退避重试 | 共享免费密钥下 429 是常态 |
| 6 | 会话双链并行、逐条写回、`Done` 增量自增、进度事件每链 100 ms 节流 | 万级目录逐条全量重扫与逐条 UI 事件不可接受 |
| 7 | 设置页：共用槽隐藏三张卡并给说明；摘要不可用文案覆盖"预设不支持摘要"；改写两条旧文案 | 避免展示不生效的值与自相矛盾的提示 |
