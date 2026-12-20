# 思维导图里的 AI 译文与摘要 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 导图节点在原名下面另起一行显示译文、再一行显示 AI 摘要；「开始翻译」「生成 AI 摘要」在导图下可用，会话按"当前画出来的节点"持续工作。

**架构：** 分四层落地。一层纯逻辑（`MindMapAiLines`）决定一个节点显示几行、卡片多高；二层布局（`MindMapLayout`）按节点自己的高度排行，行高取图上最高的节点加 4；三层页面与画布（`MindMapLayoutPage`、`map.js`）测量三行、画三行、给悬停提示和镜像行；四层会话（`AiTranslationSession`）多接受一个"活来源"，导图页实现它，会话在两条链空转后等待来源变化。详细列视图继续用固定快照，语义和现有测试不变。

**技术栈：** C# / .NET 10、WinUI 3、WebView2 画布（`src/Files.App/Assets/MindMapWeb/map.js`）、源生成的 `WebViewMessageContext`、MSTest（`tests/Files.App.UnitTests`）。

**规格：** `docs/superpowers/specs/2026-12-19-mind-map-ai-lines-design.md`

## 开工前要确认

- 规格第 4 节整体标着"可推翻"，第 3 节是维护者已定的需求。本计划按第 4 节当前文字编写（维护者 2026-12-19 确认）。
- 批量决策 D2（`docs/superpowers/plans/2026-12-19-mind-map-batch-execution.md`）已拍板：时间轴结构不显示 AI 行。本计划把"显示 AI 行的结构"写成 `MindMap / Tree / Bracket`；以后加结构时改这一处。

## 全局约束

- 改动文本文件保持 CRLF、遵循 `.editorconfig`；注释简洁，不复述 obvious code。
- 不新增 `DllImport` / `ComImport`；不新增运行时反射。消息 DTO 的新字段走已有的源生成 `WebViewMessageContext`。
- 不新增用户可见字符串：进度提示沿用 `Strings.AiTranslateProgress`。
- 行高 18、字号 14 / 12、透明度 0.7、字体栈 `"FangSong", "仿宋"` 加应用默认字体，逐字取自规格 4.1。
- 详细列视图的会话语义不变：固定快照、追完即结束、`SummarizeFilesAsync` 在翻译运行中直接返回；`AiTranslationSessionTests` 现有 35 个用例全部保持通过。
- 构建命令：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`；`msbuild` 不在 PATH 时先进 VS DevShell，实例 ID 以 `vswhere` 实测为准。
- 测试命令：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`。本机 `dotnet test` 的 IPC 被策略阻断：在能跑测试的机器上执行，或随 `.github/scripts/Build-Internal.ps1` 的全量测试执行。
- 界面验证只能在虚拟机里做；宿主机只构建、编排、投放、归档。
- 宣告完成前必须先提交，再走 `.github/scripts/Build-Internal.ps1` 打包；改内部版本号前先问维护者。

## 审查重点（Review Focus）

1. **离开导图、切换目录或刷新之后，会话还在发请求，或旧结果画进新图。** 正常人会期待：离开即停，新树没有 AI 行。任务 7 的 `StartAsync_WithLiveSource_StopsWhenTheTargetIsNoLongerCurrent` 与任务 8 的"离开时停止"钉住它。
2. **详细列视图的翻译和摘要被改坏。** 正常人会期待：详细列视图的行为与今天完全一致。任务 7 不改固定来源的代码路径，现有 35 个用例就是钉子。
3. **失败条目把错误文本画到图上。** 正常人会期待：`*Error` 非空时那一行不画，原因只在悬停提示里。任务 1 的 `LineCount_LeavesOutALineThatFailed` 与 `HasFailureToExplain_*` 钉住它。
4. **译文与原文只差大小写或首尾空白时多画一行。** 正常人会期待：只有一行。任务 1 的 `LineCount_IsOneWhenTheTranslationOnlyDiffersInCaseOrSpaces` 钉住它。
5. **组织架构图和鱼骨图出现 AI 行、发请求或命令可用。** 正常人会期待：与今天完全一样。任务 3 的 `ShowsAiLines` 与任务 8 的命令条件钉住它，虚拟机清单复核。

---

### 任务 1：行模型、仿宋常量与带字体族的测量

**文件：**

- 创建：`src/Files.App/Helpers/MindMap/MindMapAiLines.cs`
- 修改：`src/Files.App/Helpers/MindMap/MindMapStyle.cs`
- 修改：`src/Files.App/Helpers/UI/UIHelpers.cs:246-270`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapAiLinesTests.cs`

- [ ] **步骤 1：编写失败的测试**

测试类与现有 `MindMapLayoutTests` 同一种写法（`[TestClass] public sealed class`，`Folder` / `File` 两个 `ListedItem` 工厂）。用例与断言：

```csharp
[TestMethod] public void LineCount_IsOneWithoutTranslationAndSummary()
[TestMethod] public void LineCount_IsTwoWithATranslationThatDiffersFromTheName()
[TestMethod] public void LineCount_IsOneWhenTheTranslationOnlyDiffersInCaseOrSpaces()
[TestMethod] public void LineCount_IsThreeWithTranslationAndSummary()
[TestMethod] public void LineCount_LeavesOutALineThatFailed()
[TestMethod] public void LineCount_LeavesOutTheLinesOfAShowMoreRow()
[TestMethod] public void NodeHeight_GrowsByEighteenPerLine()
[TestMethod] public void HasFailureToExplain_IsTrueForATranslationOrASummaryError()
```

- `LineCount_IsOneWithoutTranslationAndSummary`：`File(@"C:\Root\a.txt")` → `Assert.AreEqual(1, MindMapAiLines.LineCount(item, isMore: false))`。
- `LineCount_IsTwoWithATranslationThatDiffersFromTheName`：`item.TranslatedName = "甲.txt"` → 2。
- `LineCount_IsOneWhenTheTranslationOnlyDiffersInCaseOrSpaces`：`item.ItemNameRaw = "Report.TXT"; item.TranslatedName = "  report.txt  ";` → 1。
- `LineCount_IsThreeWithTranslationAndSummary`：再设 `item.AiSummary = "摘要"` → 3。
- `LineCount_LeavesOutALineThatFailed`：`TranslatedName = "甲"` 且 `TranslatedNameError = "失败"` → 1；只设 `AiSummaryError = "失败"` → 1。
- `LineCount_LeavesOutTheLinesOfAShowMoreRow`：两项都有值时 `LineCount(item, isMore: true)` → 1。
- `NodeHeight_GrowsByEighteenPerLine`：`MindMapZoomMetrics.Natural` 下 1 / 2 / 3 行分别是 28 / 46 / 64。
- `HasFailureToExplain_*`：`TranslatedNameError` 或 `AiSummaryError` 非空 → true；都为空 → false。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapAiLinesTests` 编译失败，`MindMapAiLines` 不存在。

- [ ] **步骤 3：实现 `MindMapAiLines`**

```csharp
public static class MindMapAiLines
{
	public static bool ShowsTranslation(ListedItem item, bool isMore);
	public static bool ShowsSummary(ListedItem item, bool isMore);
	public static int LineCount(ListedItem item, bool isMore);
	public static double NodeHeight(MindMapZoomMetrics zoom, int lineCount);
	public static bool HasFailureToExplain(ListedItem item);
}
```

规则固定：

- `ShowsTranslation`：`!isMore` 且 `TranslatedNameError` 为空、`TranslatedName` 不是空白、且与 `ItemNameRaw` 去首尾空白后按 `OrdinalIgnoreCase` 比较不相等。
- `ShowsSummary`：`!isMore` 且 `AiSummaryError` 为空、`AiSummary` 不是空白。
- `LineCount` = 1 + 两个布尔的个数。
- `NodeHeight` = `zoom.NodeHeight + (lineCount - 1) * (zoom.FontSize + 4)`。
- `HasFailureToExplain` = 两个错误里有一个非空。

- [ ] **步骤 4：在 `MindMapStyle` 加仿宋字体栈，加 `UIHelpers` 的字体族重载**

```csharp
// MindMapStyle
public const string TranslationFontFamily = "\"FangSong\", \"仿宋\"";
```

```csharp
// UIHelpers：现有两个重载改为委托到它，默认字体族不变
public static double MeasureTextWidth(string text, Windows.UI.Text.FontWeight fontWeight, double fontSize, FontFamily fontFamily)
```

方法体与现有三参数重载相同，只是把缓存的 `TextBlock.FontFamily` 从写死改成赋 `fontFamily`；做资源类型转换的方法保留 `[DynamicWindowsRuntimeCast(typeof(FontFamily))]`。

- [ ] **步骤 5：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapAiLinesTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapAiLines.cs src/Files.App/Helpers/MindMap/MindMapStyle.cs src/Files.App/Helpers/UI/UIHelpers.cs tests/Files.App.UnitTests/MindMap/MindMapAiLinesTests.cs
git commit -m "Add the line model of the AI lines of a mind map node"
```

---

### 任务 2：布局按节点自己的高度排行

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`（`Arrange` 终态重载 :98-108、`Measure` :111-127、`Rows` :152-170、`Place` :174-180、`ArrangeMindMap` :182-216、`ArrangeTree` :427、`ArrangeBracket` :219）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs`

- [ ] **步骤 1：编写失败的测试**

在 `MindMapLayoutTests` 里加三个用例，沿用现有的 `ThreeLevelTree()` 与 `Zoom100`：

```csharp
[TestMethod] public void Arrange_WithHeights_RowsAreAsTallAsTheTallestNodePlusFour()
[TestMethod] public void Arrange_WithHeights_KeepsTheEdgesBetweenTheCenters()
[TestMethod] public void Arrange_WithHeights_OrgChartAndFishboneStaySingleLine()
```

- 第一个：高度委托 `node => node.Name switch { "Root" => 64, "A" => 46, _ => 28 }`，调用新的终态重载。断言（行高 68）：

```csharp
Assert.AreEqual(44, nodes["a1"].Y);     // 中心 58
Assert.AreEqual(112, nodes["a2"].Y);    // 中心 126
Assert.AreEqual(180, nodes["b"].Y);     // 中心 194
Assert.AreEqual(69, nodes["A"].Y);      // 中心 92，高 46
Assert.AreEqual(111, nodes["Root"].Y);  // 中心 143，高 64
Assert.AreEqual(64, nodes["Root"].Height);
Assert.AreEqual(46, nodes["A"].Height);
Assert.AreEqual(460, result.Width);
Assert.AreEqual(252, result.Height);    // 24 × 2 + 3 × 68
Assert.AreEqual(3, result.LeafCount);
```

- 第二个：同一次布局里，根到 A 的边从 `(124, 143)` 到 `(180, 92)`，A 到 a1 的边从 `(280, 92)` 到 `(336, 58)`。
- 第三个：对 `MindMapStructure.OrgChart` 与 `MindMapStructure.Fishbone` 各排一次，传入 `_ => 64` 的高度委托，断言所有节点 `Height == 28`，并且 `Width` / `Height` 与不传委托时相同。
- 现有八个用例不改一个字，继续通过。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：三个新用例编译失败，终态重载没有高度参数。

- [ ] **步骤 3：给终态重载加高度委托，让三种结构用它**

```csharp
public static MindMapLayoutResult Arrange(
	MindMapTree tree,
	Func<MindMapNode, double> naturalWidth,
	MindMapZoomMetrics zoom,
	MindMapStructure structure,
	bool rootAtTop,
	Func<MindMapNode, (double Width, double Height)>? uprightCardSize,
	Func<MindMapNode, double>? nodeHeight = null)
```

- 现有三个重载以 `null` 委托，签名不变。
- `ArrangeMindMap`、`ArrangeTree`、`ArrangeBracket` 用 `nodeHeight`（为 null 时取 `zoom.NodeHeight`）；`ArrangeOrgChart`、`ArrangeFishbone` 不读它，代码不改。
- 行高 = 图上最高节点的高度 +（`zoom.RowHeight - zoom.NodeHeight`）。`Rows` 增加行高参数，三种结构里凡是写死 `zoom.RowHeight` 的地方都改用它；总高 = `Padding * 2 + max(1, leafCount) * 行高`。
- `Place` 增加高度参数：`Y = Math.Round(centerY - height / 2, MidpointRounding.AwayFromZero)`，`Height = height`，`CenterX = x + width / 2` 不变。
- 连线端点不变：父节点右边缘到子节点左边缘，纵坐标是各自的 `CenterY`。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapLayoutTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapLayout.cs tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs
git commit -m "Lay mind map rows out by the height of each node"
```

---

### 任务 3：页面测量、三行卡片与消息字段

**文件：**

- 修改：`src/Files.App/Views/Layouts/WebViewMessages.cs`（`MapMessage` :14、`MapNode` :47）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`RenderMapCore` :1559-1639、`NaturalWidth` :1643-1649、`NameWidth` :1651-1652、`MeasureName` :1664-1675、`BuildNode` :1702-1773、`FitName` :1913-1926）

页面方法不进单元测试，以构建和任务 10 的虚拟机清单验证。

- [ ] **步骤 1：给消息 DTO 加字段**

`MapNode` 末尾追加（带默认值，现有构造调用不变）：

```csharp
string? Translation = null,
string? Summary = null,
string? TranslationError = null,
string? SummaryError = null,
double TranslationY = 0,
double SummaryY = 0
```

`MapMessage` 末尾追加：

```csharp
string TranslationFont = ""
```

`WebViewMessageContext` 不改：源生成器按记录的新形状生成，JSON 走驼峰命名（`translation`、`summary`、`translationError`、`summaryError`、`translationY`、`summaryY`、`translationFont`）。

- [ ] **步骤 2：页面属性与测量**

- 新增 `internal bool ShowsAiLines => LayoutSettingsService.MindMapStructure is MindMapStructure.MindMap or MindMapStructure.Tree or MindMapStructure.Bracket;`
- `MeasureName` 改为 `MeasureName(string text, Windows.UI.Text.FontWeight weight, double size, string? family = null)`：缓存键加 `family ?? string.Empty`；`family` 为 null 时走三参数重载，否则 `new FontFamily($"{family}, {FontFamily}")` 走四参数重载。
- `NaturalWidth`：文本宽取原文、译文、摘要三行里最宽的一行，其余项（20 + 21 + 图标 + 手柄 + 2）不变。译文宽 = `MeasureName(译文, FontWeights.Normal, zoomMetrics.FontSize, MindMapStyle.TranslationFontFamily)`；摘要宽 = `MeasureName(摘要, FontWeights.Normal, zoomMetrics.FontSize - 2)`。只有 `ShowsAiLines` 且该行按 `MindMapAiLines` 显示时才计入。
- `FitName` 泛化为 `FitText(string text, Windows.UI.Text.FontWeight weight, double size, string? family, double room)`，`FitName` 调用它；任务 5 的导出用同一个方法裁译文和摘要。

- [ ] **步骤 3：`BuildNode` 填三行**

- 图标对齐第一行：`iconY = place.Y + zoomMetrics.NodeHeight / 2 - zoomMetrics.IconSize / 2`（原来用 `place.Height / 2`，单行时两者相等）。
- 第 i 行的中心 = `place.Y + zoomMetrics.NodeHeight / 2 + i * (zoomMetrics.FontSize + 4)`；`TranslationY` 取 i = 1，`SummaryY` 取 i = 2。
- `ShowsAiLines && !node.IsMore` 时：`Translation` / `Summary` 填显示行的文本（不显示则为 null），`TranslationError` / `SummaryError` 填非空的错误原文（为空则 null）。其余情况六个字段保持默认值。
- 手柄位置不变（卡片垂直正中）。

- [ ] **步骤 4：`RenderMapCore` 传高度委托与译文字体**

- `Arrange` 调用追加 `nodeHeight: ShowsAiLines ? NodeHeightOf : null`，其中 `NodeHeightOf(node) = MindMapAiLines.NodeHeight(metrics, MindMapAiLines.LineCount(node.Item, node.IsMore))`。
- `MapMessage` 末尾传 `TranslationFont: $"{MindMapStyle.TranslationFontFamily}, {FontFamily}"`。

- [ ] **步骤 5：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Views/Layouts/WebViewMessages.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs
git commit -m "Measure and send the AI lines of a mind map node"
```

---

### 任务 4：画布绘制、悬停提示、镜像行与重命名框

**文件：**

- 修改：`src/Files.App/Assets/MindMapWeb/map.js`（`applyMap` :567-590、`drawCard` :263-372、`updateTip` :418-465、`buildMirror` :474-531、`placeEditor` :648-666）
- 修改：`src/Files.App/Assets/MindMapWeb/index.html`（`#tip` 样式 :22-26）

脚本不进编译检查，运行时错误由页面脚本的 `window error` 上报成 `log` 消息；任务 10 在虚拟机里看。

- [ ] **步骤 1：`applyMap` 记下译文字体**

`state.translationFont = message.translationFont || state.font;`

- [ ] **步骤 2：`drawCard` 画三行**

- `node.renaming` 时不再整段返回：只跳过原文那一行，译文和摘要照画。
- 译文行：`target.font = '400 ' + m.fontSize + 'px ' + state.translationFont`，颜色 `node.textColor || theme.text`，`fillText(trim(target, node.translation, node.nameW, font), node.nameX, node.translationY + 1)`。
- 摘要行：`target.font = '400 ' + (m.fontSize - 2) + 'px ' + state.font`，在当前 `globalAlpha` 上乘 0.7 后画 `trim(target, node.summary, node.nameW, font)` 于 `(node.nameX, node.summaryY + 1)`，画完恢复。
- `detail === 0` 仍然只画卡片；两行都只在 `detail >= 1` 时画。

- [ ] **步骤 3：`updateTip` 的触发与内容**

- 触发：显示出来的任意一行被截断（用该行自己的字体量，`measureText(line).width > node.nameW`），或 `node.translationError` / `node.summaryError` 有一个非空。竖排卡片保持现状。
- 内容：原文、译文、摘要各占一行（只含非空的行），每个失败原因单独一行；`tip.textContent = lines.join('\n')`。
- `index.html` 的 `#tip` 加 `white-space: pre-line`。

- [ ] **步骤 4：镜像行与重命名框**

- `buildMirror`：行的 `aria-label` 改为原文、译文、摘要用空格连接（只含非空的）；`span#ItemName` 的文本仍是原文。
- `placeEditor`：横排卡片的框只盖住原文那一行：`top = ((node.y - state.view.y) * scale) + 'px'`，`height = Math.max(22, state.metrics.nodeHeight * scale) + 'px'`。

- [ ] **步骤 5：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Assets/MindMapWeb/map.js src/Files.App/Assets/MindMapWeb/index.html
git commit -m "Draw the AI lines of a mind map node in the page"
```

---

### 任务 5：SVG 与 Markdown 导出

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs`（`Export` :24-131，文本部分 :68-100）
- 修改：`src/Files.App/Helpers/MindMap/MindMapExporter.cs`（`ExportMarkdown` :20-31）
- 修改：`src/Files.App/Actions/Display/MindMapAction.cs:163`
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`ExportSvg` :1859-1860）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapSvgExporterTests.cs`、`tests/Files.App.UnitTests/MindMap/MindMapExporterTests.cs`

- [ ] **步骤 1：编写失败的测试**

`MindMapSvgExporterTests` 沿用现有的 `RootNode()` / `ChildNode()` / `Map(nodes, edges)` 工厂，加：

```csharp
[TestMethod] public void Export_WritesTheTranslationInItsOwnFontAndTheSummarySmallerAndFainter()
[TestMethod] public void Export_LeavesOutTheLinesOfAnUprightCard()
```

- 第一个：节点设 `Translation = "译文"`, `TranslationY = 32`, `Summary = "摘要"`, `SummaryY = 50`，地图消息设 `TranslationFont = "FangSong, 仿宋"`。断言 SVG 含 `font-family="FangSong, 仿宋" font-size="14" font-weight="400"`，含 `font-size="12"`，含 `fill-opacity="0.7"`，含 `y="33"` 与 `y="51"`，含 `>译文<` 与 `>摘要<`。
- 第二个：同节点加 `Upright = true`，断言不含 `译文`。

`MindMapExporterTests` 加：

```csharp
[TestMethod] public void ExportMarkdown_WritesTheTranslationAndTheSummaryAsQuoteLines()
[TestMethod] public void ExportMarkdown_WithoutAiLines_WritesTheNameOnly()
```

- 第一个：`ExportMarkdown(tree, includeAiLines: true)`，根的条目带译文和摘要时，根的标题行之后是 `> 译文` 和 `> 摘要` 两行；没有值的条目只有标题行。
- 第二个：`ExportMarkdown(tree)` 的输出与今天逐字相同（现有四个用例不改，继续通过）。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：四个新用例失败。

- [ ] **步骤 3：实现 SVG 的两行**

`Export` 签名加两个可选参数：

```csharp
public static string Export(
	MapMessage map,
	IReadOnlyDictionary<string, string> iconUrls,
	Func<MapNode, string> fitName,
	Func<MapNode, string>? fitTranslation = null,
	Func<MapNode, string>? fitSummary = null)
```

横排卡片在原文 `<text>` 之后、`node.Translation` 非空时写：

```xml
<text x="{NameX}" y="{TranslationY + 1}" font-family="{Escape(map.TranslationFont)}" font-size="{metrics.FontSize}" font-weight="400" fill="{TextColor}" dominant-baseline="middle">{Escape(fitTranslation?.Invoke(node) ?? node.Translation)}</text>
```

`node.Summary` 非空时写同式，`font-family` 用 `map.Font`，`font-size` 用 `metrics.FontSize - 2`，多一个 `fill-opacity="0.7"`。竖排卡片不写。页面的 `ExportSvg()` 传入用 `FitText` 裁好的译文和摘要。

- [ ] **步骤 4：实现 Markdown 的引用行**

```csharp
public static string ExportMarkdown(MindMapTree tree, bool includeAiLines = false)
```

`includeAiLines` 为 true 时，节点行之后为显示译文、摘要的节点各加一行 `> {文本}`，先译文后摘要，不写标签；"显示更多"行照旧跳过。`MindMapExportAction` 改为 `MindMapExporter.ExportMarkdown(tree, page.ShowsAiLines)`。

- [ ] **步骤 5：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapSvgExporterTests`、`MindMapExporterTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs src/Files.App/Helpers/MindMap/MindMapExporter.cs src/Files.App/Actions/Display/MindMapAction.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs tests/Files.App.UnitTests/MindMap/MindMapSvgExporterTests.cs tests/Files.App.UnitTests/MindMap/MindMapExporterTests.cs
git commit -m "Export the AI lines of a mind map"
```

---

### 任务 6：搜索匹配译文和摘要

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapTree.cs:431-446`
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`RenderMapCore` :1573、`SetSearch` :1180、`NextSearchHitCore` :1212）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void FindAll_AlsoReturnsWhatTheExtraMatchSays()
[TestMethod] public void FindAll_WithoutAnExtraMatch_MatchesTheNameOnly()
```

- 第一个：树里 `b.txt` 的名字不含查询，但 `extraMatch` 对它返回 true → 结果里有它；名字命中的节点照常在结果里。
- 第二个：不传 `extraMatch` 时结果与今天相同（现有 `FindAll_IsCaseInsensitiveSubstring_OverLoadedNodesIncludingCollapsed` 不改，继续通过）。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败，`FindAll` 没有第二个参数。

- [ ] **步骤 3：实现**

```csharp
public IReadOnlyList<MindMapNode> FindAll(string? query, Func<MindMapNode, bool>? extraMatch = null)
```

命中条件 = 名字包含去首尾空白后的查询（`OrdinalIgnoreCase`）或 `extraMatch?.Invoke(node) == true`。页面三处调用都传同一个谓词：

```csharp
private bool MatchesAiText(MindMapNode node)
	=> !node.IsMore
		&& ((node.Item.TranslatedName?.Contains(searchQuery.Trim(), StringComparison.OrdinalIgnoreCase) ?? false)
			|| (node.Item.AiSummary?.Contains(searchQuery.Trim(), StringComparison.OrdinalIgnoreCase) ?? false));
```

`ShowsAiLines` 为 false 时传 `null`。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapTreeTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapTree.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs
git commit -m "Search the translations and summaries of a mind map"
```

---

### 任务 7：会话的活来源

**文件：**

- 创建：`src/Files.App/Data/Contracts/IAiItemSource.cs`
- 修改：`src/Files.App/Utils/AI/AiTranslationSession.cs`
- 修改：`src/Files.App/Services/App/AiTranslationService.cs`
- 测试：`tests/Files.App.UnitTests/AI/AiTranslationSessionTests.cs`

- [ ] **步骤 1：编写失败的测试**

在 `AiTranslationSessionTests` 里加一个假来源和六个用例：

```csharp
private sealed class FakeItemSource : IAiItemSource
{
	public IReadOnlyList<ListedItem> Items = [];
	public event EventHandler? ItemsChanged;
	public IReadOnlyList<ListedItem> GetItems() => Items;
	public void Push(params ListedItem[] items) { Items = items; ItemsChanged?.Invoke(this, EventArgs.Empty); }
}

[TestMethod] public async Task StartAsync_WithLiveSource_TranslatesItemsThatAppearLater()
[TestMethod] public async Task StartAsync_WithLiveSource_FillsNewItemsFromCacheWithoutRequestingThem()
[TestMethod] public async Task StartAsync_WithLiveSource_SavesTheCacheWhenCaughtUpAndWhenStopped()
[TestMethod] public async Task StartAsync_WithLiveSource_StopsWhenTheTargetIsNoLongerCurrent()
[TestMethod] public async Task SummarizeFilesAsync_WithLiveSource_QueuesFilesWhileTranslating()
[TestMethod] public async Task SummarizeFilesAsync_WithLiveSource_EndsWhenTheSessionStops()
```

- `TranslatesItemsThatAppearLater`：来源先放 1 个文件，`StartAsync` 后等第一批写回；再 `Push` 第二个文件；断言第二个文件也拿到译文，且 `session.IsRunning` 仍为 true、`session.Total == 2`。
- `FillsNewItemsFromCacheWithoutRequestingThem`：缓存里预置第二个文件的译文；`Push` 之后它直接有译文，客户端没有为它发请求。
- `SavesTheCacheWhenCaughtUpAndWhenStopped`：追上进度后 `FakeAiTranslationCache.SaveCount >= 1`；`Stop()` 并等 `StartAsync` 结束后 `SaveCount` 再加 1。
- `StopsWhenTheTargetIsNoLongerCurrent`：`isCurrent` 返回 false 后，`Push` 新文件不再发请求，`StartAsync` 结束。
- `QueuesFilesWhileTranslating`：会话开着时 `SummarizeFilesAsync(new[] { file })` 不立即返回（先断言任务未完成），文件随后拿到摘要，任务完成。
- `EndsWhenTheSessionStops`：`Stop()` 之后排队的 `SummarizeFilesAsync` 任务以无异常结束。
- 现有 35 个用例的构造调用 `new AiTranslationSession(items, client, summaryClient, cache, Language, () => true)` 一个字都不改。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败，`IAiItemSource` 不存在、构造函数没有来源参数。

- [ ] **步骤 3：加接口**

```csharp
namespace Files.App.Data.Contracts;

internal interface IAiItemSource
{
	IReadOnlyList<ListedItem> GetItems();
	event EventHandler? ItemsChanged;
}
```

- [ ] **步骤 4：会话接受活来源**

- 构造函数末尾追加 `IAiItemSource? source = null`，存进 `_source`。
- 唤醒：`private volatile TaskCompletionSource<bool> _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);`，`public void SourceChanged()` 用 `Interlocked.Exchange` 换一个新的未完成任务并 `TrySetResult(true)` 旧的。
- `StartAsync`：`_source` 为 null 时现有代码逐字不变；不为 null 时跳过调用线程上的 `FillFromCache()`，改为 `await Task.Run(() => RunLiveChainsAsync(translationCts.Token, summaryCts.Token))`，`finally` 里除了现有的释放与 `_cache.SaveAsync()`，再把排队的文件请求以无异常方式结束。
- 两条活链各自循环，每轮：先取 `var wake = _wake.Task;`，再 `var items = _source.GetItems();`；在一个 `lock` 里（两条链并发进入）把没见过的条目（`HashSet<ListedItem>` + `ReferenceEqualityComparer.Instance`）逐个从缓存回填，并更新 `Total = items.Count`、`Done`（有条目数变化时 `RaiseProgress()`）；翻译链处理 `items.Where(NeedsTranslation)` 的批次，摘要链处理 `items.Where(NeedsSummary)` 的批次再处理排队的文件；这一轮写过东西或收过新条目时 `await _cache.SaveAsync()`；然后 `await wake.WaitAsync(cancellationToken)`。每批之前照旧检查取消与 `IsCurrent()`。现有 `FillFromCache()` 拆成逐条目的 `FillFromCache(ListedItem item)`，固定来源的路径调用它遍历 `_items`，行为不变。
- `SummarizeFilesAsync`：`_source` 不为 null 时不检查 `_translationCts`、不占 `_summaryCts`，把文件排进 `ConcurrentQueue<(ListedItem File, TaskCompletionSource Completion)>`（同一次调用的文件共用一个 `Completion`），`SourceChanged()`，返回 `completion.Task`；`_source` 为 null 时现有代码逐字不变。

- [ ] **步骤 5：服务按页面类型建会话**

`AiTranslationService.CreateSession`：

```csharp
var source = page.SlimContentPage as IAiItemSource;
var session = new AiTranslationSession(
	source?.GetItems() ?? page.ShellViewModel?.GetFullItemListSnapshot() ?? [],
	_clientFactory(AiServiceSlot.Translation),
	CanSummarize ? _clientFactory(AiServiceSlot.Summary) : null,
	_cache,
	_settings.ResolveTargetLanguage(),
	() => weakPage.TryGetTarget(out var target)
		&& target.ShellViewModel?.CurrentFolder?.ItemPath == folderPath
		&& (source is null || target.SlimContentPage is IAiItemSource));
```

`PageSession` 在 `AttachCore` 订阅 `source.ItemsChanged`（处理方法调 `Session.SourceChanged()`），在 `DetachCore` 退订。

- [ ] **步骤 6：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`AiTranslationSessionTests` 全部通过（41 个）。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 7：Commit**

```bash
git add src/Files.App/Data/Contracts/IAiItemSource.cs src/Files.App/Utils/AI/AiTranslationSession.cs src/Files.App/Services/App/AiTranslationService.cs tests/Files.App.UnitTests/AI/AiTranslationSessionTests.cs
git commit -m "Let a translation session follow the items a mind map draws"
```

---

### 任务 8：页面接入与命令

**文件：**

- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（类声明 :27-28、`OnNavigatedTo` :166-184、`OnNavigatingFrom` :186-195、`Dispose` :197-207、`RenderMapCore` :1590-1591）
- 修改：`src/Files.App/Actions/Content/AI/TranslateNamesAction.cs`
- 修改：`src/Files.App/Actions/Content/AI/GenerateAiSummaryAction.cs`
- 修改：`src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs:531-540`

- [ ] **步骤 1：页面实现 `IAiItemSource`**

- 类声明改为 `public sealed partial class MindMapLayoutPage : WebViewLayoutPage, IAiItemSource`；加字段 `private IReadOnlyList<ListedItem> drawnItems = [];`、`public event EventHandler? ItemsChanged;`、`public IReadOnlyList<ListedItem> GetItems() => drawnItems;`。
- `RenderMapCore` 在 `sentNodes = tree.Visible;` 之后：`ShowsAiLines` 为 false 时取空数组，否则取 `tree.Visible.Where(node => !node.IsMore).Select(node => node.Item).Distinct(ReferenceEqualityComparer.Instance).ToArray()`；与 `drawnItems` 按引用逐项比较，不同则替换并 `ItemsChanged?.Invoke(this, EventArgs.Empty)`。换到组织架构图或鱼骨图时来源变空，会话不再发请求；换回来时来源恢复，会话接着跑。会话只在后台线程读这个数组引用，页面只在 UI 线程替换它。

- [ ] **步骤 2：进入导图时接手正在运行的会话，离开时停止**

- `OnNavigatedTo` 的布局切换分支：`StartSession()` 之后取 `Ioc.Default.GetRequiredService<IAiTranslationService>()`，若 `IsRunning(ParentShellPageInstance)` 为真则 `_ = LogFailureAsync(service.StartAsync(ParentShellPageInstance))`；没有运行中的会话时什么都不做。
- `OnNavigatingFrom` 与 `Dispose`：调 `Ioc.Default.GetRequiredService<IAiTranslationService>().Stop(ParentShellPageInstance)`（可空时跳过）。切换目录和刷新由服务自己的 `PageSession` 停止。

- [ ] **步骤 3：两个命令与右键菜单**

- `TranslateNamesAction.IsExecutable`：布局条件从 `context.PageLayoutType == typeof(DetailsLayoutPage)` 改为 `context.PageLayoutType == typeof(DetailsLayoutPage) || context.ShellPage?.SlimContentPage is MindMapLayoutPage { ShowsAiLines: true }`。`ExecuteAsync` 里 `SetAiColumnsVisible(true)` 仍只对 `DetailsLayoutPage`。构造函数加 `Ioc.Default.GetRequiredService<IUserSettingsService>().LayoutSettingsService.PropertyChanged` 订阅，`MindMapStructure` 变化时 `RefreshState()`。
- `GenerateAiSummaryAction.IsExecutable`：布局条件同上；"没有正在运行的翻译"改为 `context.PageLayoutType == typeof(DetailsLayoutPage) && (context.ShellPage is not { } page || !translationService.IsRunning(page))`。同样订阅布局设置的变化并 `OnPropertyChanged(nameof(IsExecutable))`。
- `ContentPageContextFlyoutFactory` 里 `Commands.GenerateAiSummary` 的 `IsVisible`：布局条件改为 `ContentPage.PageLayoutType == typeof(DetailsLayoutPage) || ContentPage.ShellPage?.SlimContentPage is MindMapLayoutPage { ShowsAiLines: true }`。

- [ ] **步骤 4：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/Actions/Content/AI/TranslateNamesAction.cs src/Files.App/Actions/Content/AI/GenerateAiSummaryAction.cs src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs
git commit -m "Offer translation and summaries in the mind map layout"
```

---

### 任务 9：重绘节流与订阅生命周期

**文件：**

- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`RenderMapCore` 末尾 :1637-1638、`OnNavigatingFrom` :186-195、`Dispose` :197-207、`Unsubscribe` :210-220）

- [ ] **步骤 1：订阅画出来的条目**

- 字段 `private readonly Dictionary<ListedItem, PropertyChangedEventHandler> aiWatched = [];`、`private bool aiDirty;`、`private DispatcherQueueTimer? aiRedrawTimer;`。
- `RenderMapCore` 末尾：与 `drawnItems` 对齐订阅——新出现的条目 `item.PropertyChanged += handler`，不再画出来的条目 `-=`。
- 处理方法只认四个属性（`TranslatedName`、`AiSummary`、`TranslatedNameError`、`AiSummaryError`），并且只做 `DispatcherQueue.TryEnqueue(() => { aiDirty = true; StartAiRedrawTimer(); })`。

- [ ] **步骤 2：120ms 合并重绘**

- 定时器懒创建：`DispatcherQueue.CreateTimer()`，`Interval = TimeSpan.FromMilliseconds(FillInRedrawIntervalMilliseconds)`（已有常量，120），`IsRepeating = true`。
- `Tick`：`if (!aiDirty) { timer.Stop(); return; } aiDirty = false; RenderMap();`。重命名期间的重绘由 `RenderMapCore` 已有的 `redrawPending` 延后。
- `OnNavigatingFrom` 与 `Dispose`：停表、`aiDirty = false`、退订 `aiWatched` 里的全部条目。

- [ ] **步骤 3：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 4：Commit**

```bash
git add src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs
git commit -m "Redraw the mind map as translations arrive"
```

---

### 任务 10：虚拟机验证与打包

**文件：** 无代码改动。

- [ ] **步骤 1：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 2：在虚拟机里跑冒烟清单**

宿主机不得启动被测应用；在客户机交互会话里逐条确认（规格第 9 节）：

1. 导图下「开始翻译」可用；译文逐条出现；「停止翻译」保留已得结果。
2. 根节点、各层文件夹、文件都显示译文行；根节点和文件夹显示摘要行；右键文件「生成 AI 摘要」之后文件显示摘要行；展开、懒加载、"显示更多"出来的节点随后自动补上译文和文件夹摘要。
3. 从详细列视图切到导图时，正在运行的翻译不中断，改为覆盖导图上的全部可见节点；没有运行时切过来不自动开始。
4. 译文行是仿宋，摘要行小一号、颜色淡一些；译文与原文相同时没有第二行。
5. 思维导图、树状图、括号图下文字不重叠、不溢出；节点高度随行数变化；低缩放下的表现与现在一致。
6. 组织架构图和鱼骨图与现在完全一样：没有 AI 行，「开始翻译」不可用，会话不发请求；换回其他结构后已有的值重新显示。
7. 悬停提示显示完整的三行和失败原因；搜索能搜到译文和摘要里的词。
8. 重命名时编辑框只盖住原文行。
9. 导图里右键文件「生成 AI 摘要」可用，会话开着时也能用。
10. 离开导图后不再为它发请求；切换目录或刷新后不串数据。
11. 没点「开始翻译」时不显示缓存里的译文，也不发请求。
12. SVG、PNG、Markdown 导出带译文和摘要。
13. 详细列视图行为不变。

- [ ] **步骤 3：打包**

先确认工作区已提交，再运行 `.github/scripts/Build-Internal.ps1`（需要签名 MSIX 时不加 `-PortableOnly`）。脚本会跑全量单元测试，失败即中止。记录输出目录与产物路径。

- [ ] **步骤 4：用打包产物复验**

在虚拟机里用打包后的构建重跑清单第 1、3、6、10 条。
---

## 执行后记（2026-12-20）

分支 `mind-map-ai-lines`，提交 `f714dc515` 到 `28bd9ec84`，全套单元测试 858 项通过，便携包在 `artifacts\internal\4.4.1.2-ai-lines-verify\portable\`。实现与上面计划的偏离，以实际代码为准：

- **行坐标按显示的行堆叠**（任务 3 步骤 3 的固定行号写错了）：译文显示时在第一行下一个行高，摘要显示时在译文之下或（没有译文时）紧接第一行。行坐标的数学在 `MindMapAiLines.LineOffsets` 里，带用例。
- **接手运行中的会话**（任务 8 步骤 2）：`OnNavigatedTo` 时 `SlimContentPage` 还是详细列页，所以改为等它变成本页再接手，而且只接手正在翻译的会话（`IsTranslating`），单独一次摘要不被打断。
- **「生成 AI 摘要」的条件**（任务 8 步骤 3 的写法有误）：详细列视图仍要求没有运行中的会话；导图下要求没有运行中的会话，或运行中的是跟着节点走的会话（`QueuesSummaries`）。
- **`HasFailureToExplain` 已删除**：画布的提示逻辑在脚本里自己判断，C# 这边用不上；它的用例一并删除。搜索匹配改由 `MindMapAiLines.MatchesQuery` 承担，带用例。
- **`CreateSession` 必须把 `source` 传给会话**（任务 7 步骤 5 的代码片段漏了这个参数，审查也漏了两轮）：没有它，活来源在应用里不可达。
- Markdown 深层列表项下的引用行跟随缩进，并把 AI 文本里的换行折成空格。
- 服务的 `isCurrent` 闭包用弱引用；会话结束后丢掉来源；一条活链失败时另一条也随之停止。
- 重绘节流的订阅对齐放在 `ItemsChanged` 之前，每次绘制都对齐。

虚拟机清单除任务 10 的 13 条外，加验：译文与原名相同的文件夹带摘要；翻译中途摘要先到；服务不可用时展开节点；展开、"显示更多"、懒加载出来的节点自动补译文和摘要；导图翻译期间「生成 AI 摘要」可点并按顺序处理；离开导图后不再发请求。