# 思维导图时间轴结构 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 思维导图视图加第六种结构"时间轴"：当前文件夹的子项按修改时间或创建时间从新到旧排在一根轴上，每个项目在轴上标出时间；点开一个节点后，子级按思维导图的画法挂在它下面。

**架构：** 布局层新增一个时间轴重载：先按规格 6.3 的公式沿轴放刻度、卡片和时间标签，再把每个轴上项目展开的子树按思维导图画法排成一个块；逆向不另算一套，整图镜像。页面在时间轴下把根的子项按时间稳定降序排序后交给树，渲染时把布局给出的标签框填上时间文本发给画布。四个新设置、四个新按钮、导出与键盘跟随。

**技术栈：** C# / .NET 10、WinUI 3、WebView2 画布（`src/Files.App/Assets/MindMapWeb/map.js`）、源生成的 `WebViewMessageContext`、MSTest（`tests/Files.App.UnitTests`）。

**规格：** `docs/superpowers/specs/2026-12-19-mind-map-timeline-design.md`

## 开工前要确认

- 规格第 5 节整体标着"需要维护者确认"。本计划按它当前文字编写（维护者 2026-12-19 确认）。
- 前置：方向计划 `2026-12-19-mind-map-direction.md` 已落地。本计划直接复用它的 `MapNode.HandleLeft` / `HandleLeftX`（含画布命中、绘制和 SVG 输出）、`MindMapNavigation.Move(tree, current, direction, growth, leftBranches)`、键盘焦点和"视图没就绪时记住定位请求"的机制。若方向计划尚未落地，按规格 6.5 与 6.7 在任务 2、6、7 里补上同一组字段和参数，绘制与命中照方向规格 6.3。
- 前置：AI 译文与摘要计划 `2026-12-19-mind-map-ai-lines.md` 已落地，批量决策 D2 的默认是时间轴不显示 AI 行：`ShowsAiLines` 只认 `MindMap / Tree / Bracket`，时间轴天然不在其中；Markdown 导出传 `includeAiLines: false`。
- 批量决策 D3、D4（`docs/superpowers/plans/2026-12-19-mind-map-batch-execution.md`）已拍板：D3 键盘沿用方向计划的行为（方向键能停在"显示更多"行）；D4 时间轴的横向 / 竖向按钮叫"横竖"，不与方向功能的"方向"按钮重名。

## 全局约束

- 改动文本文件保持 CRLF、遵循 `.editorconfig`；注释简洁，不复述 obvious code。
- 不新增 `DllImport` / `ComImport`；不新增运行时反射。消息 DTO 的新字段走已有的源生成 `WebViewMessageContext`。
- `MindMapStructure` 只能末尾追加 `Timeline`（按 long 持久化）。
- 不改其他五种结构的行为，不改树的上限和"显示更多"机制，不改 Markdown 导出的格式。
- 轴的长度只由画出来的项目、卡片大小和时间文字宽度决定，不按时间跨度拉开。
- 用户可见文案只加到 `en-US` 和 `zh-Hans` 的 `Resources.resw`，其他语言由 Crowdin 同步。
- 构建命令：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`；`msbuild` 不在 PATH 时先进 VS DevShell，实例 ID 以 `vswhere` 实测为准。
- 测试命令：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`。本机 `dotnet test` 的 IPC 被策略阻断：在能跑测试的机器上执行，或随 `.github/scripts/Build-Internal.ps1` 的全量测试执行。
- 界面验证只能在虚拟机里做；宿主机只构建、编排、投放、归档。
- 宣告完成前必须先提交，再走 `.github/scripts/Build-Internal.ps1` 打包；改内部版本号前先问维护者。

## 审查重点（Review Focus）

1. **轴上的先后顺序和时间不一致，或时间未知的项目没排在最后。** 正常人会期待：最新的紧挨根，越往外越旧，没时间的在末尾。任务 1 的排序用例与任务 2 的"刻度严格递增"钉住它。
2. **撑开巨大一张。** 正常人会期待：把项目的时间拉得再开，轴的长度不变。任务 2 的固定数值（只由宽度和标签宽决定）钉住它。
3. **时间标签压住连接线、卡片或别的标签。** 正常人会期待：窄卡片、宽卡片、长标签、两侧交替都不重叠。任务 2 的 `Arrange_Timeline_Horizontal_KeepsTheLabelsClearOfTheCardsAndTheLines` 钉住它。
4. **切换结构、时间轴、方向、走向或目录更新时丢掉已展开的子级。** 正常人会期待：已展开的子级还在。任务 6 用 `RefreshChildren` 而不是重建树来钉住它，虚拟机清单复核。
5. **块越过轴，或同侧相邻的块重叠。** 正常人会期待：块整体在轴的一侧，之间留 `SiblingGap`。任务 4 的 `Arrange_Timeline_Block_StaysOnItsSideOfTheAxis` 钉住它。

---

### 任务 1：枚举、结构入口与时间排序

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapStructure.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapTimelineOrientation.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapTimelinePlacement.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapTimelineFlow.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapTimeAxis.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapTimelineOrder.cs`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapTimelineOrderTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Order_PutsTheNewestFirst()
[TestMethod] public void Order_KeepsTheInputOrderOfItemsWithTheSameTime()
[TestMethod] public void Order_PutsItemsWithoutATimeLast()
[TestMethod] public void Order_UsesTheCreatedTimeWhenAsked()
[TestMethod] public void Order_LeavesAnEmptyListAlone()
```

- `Order_PutsTheNewestFirst`：三个文件的 `ItemDateModifiedReal` 分别是 2026-12-01、2026-12-19、2026-12-10 → 结果顺序 12-19、12-10、12-01。
- `Order_KeepsTheInputOrderOfItemsWithTheSameTime`：两个时间相同的项，输入 `[b, a]` → 输出 `[b, a]`。
- `Order_PutsItemsWithoutATimeLast`：`default(DateTimeOffset)`、`DateTimeOffset.MinValue`、`1600-12-31` 三项与两个有时间项混排 → 三个未知项排在最后，且彼此保持输入顺序。
- `Order_UsesTheCreatedTimeWhenAsked`：修改时间与创建时间顺序相反时，`MindMapTimeAxis.Created` 按 `ItemDateCreatedReal` 排。
- `Order_LeavesAnEmptyListAlone`：空列表 → 空列表。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败。

- [ ] **步骤 3：实现**

```csharp
public enum MindMapStructure { MindMap, OrgChart, Tree, Fishbone, Bracket, Timeline }
public enum MindMapTimelineOrientation { Horizontal, Vertical }
public enum MindMapTimelinePlacement { Top, Bottom, Both }
public enum MindMapTimelineFlow { Forward, Backward }
public enum MindMapTimeAxis { Modified, Created }
```

```csharp
public static class MindMapTimelineOrder
{
	public static List<ListedItem> Order(IReadOnlyList<ListedItem> items, MindMapTimeAxis axis);
}
```

- 排序键：`axis is Created ? ItemDateCreatedReal : ItemDateModifiedReal`。
- 未知时间：`value == default`、`DateTimeOffset.MinValue`，或早于 `1601-01-01`（UTC）。未知项的键取 `DateTimeOffset.MinValue`，排在最后。
- 用 `OrderByDescending`（稳定排序），时间相同的项保持输入顺序。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapTimelineOrderTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapStructure.cs src/Files.App/Helpers/MindMap/MindMapTimelineOrientation.cs src/Files.App/Helpers/MindMap/MindMapTimelinePlacement.cs src/Files.App/Helpers/MindMap/MindMapTimelineFlow.cs src/Files.App/Helpers/MindMap/MindMapTimeAxis.cs src/Files.App/Helpers/MindMap/MindMapTimelineOrder.cs tests/Files.App.UnitTests/MindMap/MindMapTimelineOrderTests.cs
git commit -m "Add the timeline enums and the time order of a folder"
```

---

### 任务 2：时间轴布局（横向、顺向）

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`（`MindMapEdgeKind` :16-33、`MindMapLayoutResult` :49-50、`Arrange` 终态重载 :98-108、新增常量与 `ArrangeTimeline`）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapTimelineTests.cs`

- [ ] **步骤 1：编写失败的测试**

新测试文件沿用其他测试的 `Folder` / `File` 工厂。夹具：根 `Root`（自然宽 100），子项 `a.txt`（80）和 `b.txt`（120），标签宽都是 40，`MindMapZoomMetrics.Natural`，位置 `Both`、方向 `Horizontal`、走向 `Forward`；用 `tree.SetChildren(tree.Root, [a, b])` 建树。

```csharp
[TestMethod] public void Arrange_Timeline_Horizontal_PutsTheRootAtTheHeadAndTheNewestNext()
[TestMethod] public void Arrange_Timeline_Horizontal_KeepsTheTicksIncreasing()
[TestMethod] public void Arrange_Timeline_Horizontal_KeepsTheLabelsClearOfTheCardsAndTheLines()
[TestMethod] public void Arrange_Timeline_Horizontal_PutsTheShowMoreRowsAfterTheAxis()
[TestMethod] public void Arrange_Timeline_Horizontal_PlacementTopAndBottomKeepEverythingOnOneSide()
[TestMethod] public void Arrange_Timeline_IsTheSameForATreeThatDidNotChange()
```

- 第一个的断言（数值来自规格 6.3 的公式）：

```csharp
Assert.AreEqual(24, nodes["Root"].X);
Assert.AreEqual(62, nodes["Root"].Y);     // 中心 76 = axisY
Assert.AreEqual(140, nodes["a.txt"].X);   // 24 + 100 + 16
Assert.AreEqual(24, nodes["a.txt"].Y);    // 上侧：块底 76 − 24
Assert.AreEqual(178, nodes["b.txt"].X);
Assert.AreEqual(100, nodes["b.txt"].Y);   // 下侧：块顶 76 + 24
Assert.AreEqual(322, result.Width);
Assert.AreEqual(152, result.Height);      // 24 + 52 + 52 + 24
Assert.AreEqual(2, result.LeafCount);
```

  标签：`a.txt` 是 `(184, 56, 40, 16, AlignEnd: false)`，`b.txt` 是 `(242, 80, 40, 16, false)`。轴线：一条 `MindMapEdgeKind.Axis` 的边，`Child` 是根，点 `[124, 76, 286, 76]`。连接线：到 `a.txt` 的是 `[180, 76, 180, 52]`，到 `b.txt` 的是 `[238, 76, 238, 100]`，都是 `Polyline`，`Child` 是各自的项目。
- `KeepsTheTicksIncreasing`：两条连接线的 x（180、238）严格递增，差 ≥ `MinTickSpacing`（28）。
- `KeepsTheLabelsClearOfTheCardsAndTheLines`：每个标签框与所有卡片矩形、轴线的 y（76）、两条连接线（x = 180 与 x = 238 的竖线）都不相交。
- `PutsTheShowMoreRowsAfterTheAxis`：根有 9 个文件（自然宽 80，标签宽 40），上限 8。断言"更多文件"行的 `X` 等于轴线末端 x + 16、`CenterY` 等于 76，且 `X` 大于所有卡片的右边缘。
- `PlacementTopAndBottomKeepEverythingOnOneSide`：`Top` 时两个项目的 `Y` 都是 24、`X` 是 140 与 236，总宽 380、总高 114；`Bottom` 时两个项目的 `Y` 都是 62，根的 `CenterY` 是 38，总宽 380、总高 114。
- `IsTheSameForATreeThatDidNotChange`：同一棵树排两次，`Nodes`、`Edges`、`Labels` 逐项相同。
- 两侧的判断（布局、页面、手柄、键盘共用）：

```csharp
[TestMethod] public void TimelineSides_AlternateFromTheFirstSide()
[TestMethod] public void TimelineSides_PutEverythingOnTheSecondSideForBottom()
[TestMethod] public void TimelineSides_AreAllLeftForHorizontalBackward()
[TestMethod] public void TimelineSides_GiveTheShowMoreRowTheSideOfTheLastRealItem()
[TestMethod] public void IsLeftBranch_FollowsTheAxisItem_AndTheRootRule()
```

  - `AlternateFromTheFirstSide`：3 个文件、两侧、横向、顺向 → `[false, true, false]`。
  - `PutEverythingOnTheSecondSideForBottom`：位置 `Bottom`（横向和竖向都一样）→ `[true, true, true]`；位置 `Top` → `[false, false, false]`。
  - `AreAllLeftForHorizontalBackward`：横向逆向 → 全部 `true`。
  - `GiveTheShowMoreRowTheSideOfTheLastRealItem`：9 个文件、上限 8、两侧 → 结果与 `GetShownChildren(root)` 等长，最后一项（"更多文件"行）等于第 8 个项目的侧。
  - `IsLeftBranch_*`：块里的节点跟随它所属的轴上项目；根：横向顺向为 false，横向逆向为 true，竖向 `Bottom` 为 true，竖向 `Top` 与竖向 `Both` 为 false；不在树里的节点为 false。
- 现有 `MindMapLayoutTests`、`MindMapStructureTests` 不改，继续通过。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败，时间轴重载不存在。

- [ ] **步骤 3：实现布局的类型与入口**

```csharp
public enum MindMapEdgeKind { Curve, Polyline, Brace, Axis }

public sealed record MindMapLabel(MindMapNode Node, double X, double Y, double Width, double Height, bool AlignEnd);

public sealed record MindMapLayoutResult(
	IReadOnlyList<MindMapNodeLayout> Nodes,
	IReadOnlyList<MindMapEdge> Edges,
	double Width,
	double Height,
	int LeafCount,
	IReadOnlyList<MindMapLabel>? Labels = null);

public static MindMapLayoutResult Arrange(
	MindMapTree tree,
	Func<MindMapNode, double> naturalWidth,
	MindMapZoomMetrics zoom,
	MindMapTimelineOrientation orientation,
	MindMapTimelinePlacement placement,
	MindMapTimelineFlow flow,
	Func<MindMapNode, double> labelWidth)
```

终态重载的 `switch` 加 `MindMapStructure.Timeline => ArrangeTimeline(tree, naturalWidth, zoom, MindMapTimelineOrientation.Horizontal, MindMapTimelinePlacement.Both, MindMapTimelineFlow.Forward, _ => 0)`。常量（私有）：`Stem = 24`、`AxisTail = 16`、`MinTickSpacing = 28`、`LabelGap = 4`；`SiblingGap` 用现有的 16。标签高 = `zoom.FontSize + 2`。

两侧的判断做成两个静态方法：

```csharp
public static IReadOnlyList<bool> TimelineSides(MindMapTree tree, MindMapTimelineOrientation orientation, MindMapTimelinePlacement placement, MindMapTimelineFlow flow)
public static bool IsLeftBranch(MindMapTree tree, MindMapNode node, MindMapTimelineOrientation orientation, MindMapTimelinePlacement placement, MindMapTimelineFlow flow)
```

- `TimelineSides` 与 `tree.GetShownChildren(tree.Root)` 一一对应：真实项目按顺序，位置 `Top` 全部在第一侧（false），`Bottom` 全部在第二侧（true），`Both` 从第一侧开始交替；"显示更多"行跟随它前面最后一个真实项目的侧。竖向时第一侧是右侧、第二侧是左侧，规则相同。横向逆向时全部为 true；竖向逆向不改变侧。
- `IsLeftBranch`：节点的顶层轴上项目（祖先里 `Parent == tree.Root` 的那个）在 `TimelineSides` 里的值；根：横向逆向或竖向 `Bottom` 时为 true，否则 false；找不到的节点为 false。

- [ ] **步骤 4：实现横向顺向的排列**

逐字照规格 6.3 的"横向、顺向"小节；本任务里轴上项目没有显示子项，块就是卡片本身（宽 = 卡片宽，高 = `zoom.NodeHeight`）：

- 上侧伸展 = max(根卡片高 / 2, 上侧各项的 `Stem` + 块高)，下侧同理；`axisY = Padding + 上侧伸展`。根：`X = Padding`，`CenterY = axisY`。
- 侧：`Top` 全部在第一侧（上），`Bottom` 全部在第二侧（下），`Both` 从第一侧开始交替。
- 第一个项目的卡片左边缘 = `Padding + 根宽 + SiblingGap`，刻度在卡片水平正中。之后每个项目的刻度 `tickX_i = max(该侧游标 + cardW_i / 2, tickX_{i−1} + stagger)`，`stagger = max(MinTickSpacing, (cardW_{i−1} + cardW_i) / 4 + SiblingGap / 2)`；卡片左边缘 = `tickX_i − cardW_i / 2`；放置后该侧游标 = `max(卡片左边缘 + 块宽 + SiblingGap, tickX_i + LabelGap + 标签宽 + LabelGap)`。
- 时间标签：左对齐，`X = tickX_i + LabelGap`，宽 = 标签宽，高 = 标签高；上侧项目的 `Y = axisY − LabelGap − 标签高`，下侧项目的 `Y = axisY + LabelGap`。
- 轴线：从 `(Padding + 根宽, axisY)` 到 `(最后一个刻度 + max(AxisTail, LabelGap + 最后一个标签宽 + LabelGap), axisY)`；没有真实项目时不画。
- 连接线：每个真实项目一条，从 `(tickX_i, axisY)` 到卡片靠轴的边。
- "显示更多"行：从轴线末端 + `SiblingGap` 起沿轴依次排开，垂直居中于轴线。
- 总宽 = 最右边缘 + `Padding`；总高 = `Padding + 上侧伸展 + 下侧伸展 + Padding`。

`Nodes` 与 `tree.Visible` 按 `node.Index` 一一对应（含"显示更多"行）；`LeafCount` 是没有显示子项的可见节点数；标签只为真实轴上项目产生，`labelWidth` 返回 0 的节点没有标签。

- [ ] **步骤 5：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapTimelineTests` 与现有布局测试全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapLayout.cs tests/Files.App.UnitTests/MindMap/MindMapTimelineTests.cs
git commit -m "Lay the timeline out along a horizontal axis"
```

---

### 任务 3：竖向与逆向

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`（`ArrangeTimeline`）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapTimelineTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Arrange_Timeline_Vertical_PutsTheRootOnTopAndAlternatesTheSides()
[TestMethod] public void Arrange_Timeline_Backward_IsTheMirrorOfForward()
[TestMethod] public void Arrange_Timeline_BackwardVertical_IsTheMirrorOfForward()
```

- 第一个（同一夹具，竖向、两侧、顺向）：

```csharp
Assert.AreEqual(118, nodes["Root"].X);   // 中心 168 = axisX
Assert.AreEqual(24, nodes["Root"].Y);
Assert.AreEqual(192, nodes["a.txt"].X);  // 右侧：轴 + 24
Assert.AreEqual(76, nodes["a.txt"].Y);   // 24 + 28 + 16 + 8
Assert.AreEqual(24, nodes["b.txt"].X);   // 左侧：168 − 24 − 120
Assert.AreEqual(104, nodes["b.txt"].Y);
Assert.AreEqual(296, result.Width);      // 24 + 144 + 104 + 24
Assert.AreEqual(158, result.Height);     // 134 + 24
```

  标签：`a.txt` 是 `(172, 56, 40, 16, false)`，`b.txt` 是 `(124, 84, 40, 16, AlignEnd: true)`。轴线 `[168, 52, 168, 134]`；连接线 `[168, 90, 192, 90]` 与 `[168, 118, 144, 118]`。
- `Backward_IsTheMirrorOfForward`（横向逆向）：总宽高不变（322、152）；根 `X == 198`，`a.txt.X == 102`，`b.txt.X == 24`；轴线 `[198, 76, 36, 76]`；连接线 `[142, 76, 142, 52]` 与 `[84, 76, 84, 100]`；标签 `a.txt` 是 `(98, 56, 40, 16, true)`，`b.txt` 是 `(40, 80, 40, 16, true)`。
- `BackwardVertical_IsTheMirrorOfForward`（竖向逆向）：总宽高不变（296、158）；根 `Y == 106`，`a.txt.Y == 54`，`b.txt.Y == 26`；轴线 `[168, 106, 168, 24]`；连接线 `[168, 68, 192, 68]` 与 `[168, 40, 144, 40]`；标签 `a.txt` 是 `(172, 86, 40, 16, false)`，`b.txt` 是 `(124, 58, 40, 16, true)`（对齐方式不变）。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：三个新用例失败。

- [ ] **步骤 3：实现竖向顺向与整图镜像**

竖向顺向逐字照规格 6.3 的"竖向、顺向"小节：左侧伸展 = max(根宽 / 2, 左侧各项的 max(`Stem` + 块宽, `LabelGap` + 标签宽))，右侧同理，`axisX = Padding + 左侧伸展`；根 `Y = Padding`、`CenterX = axisX`；第一个项目的卡片上边缘 = `Padding + 根高 + 标签高 + 2 × LabelGap`；刻度 `tickY_i = max(该侧游标 + cardH / 2, tickY_{i−1} + stagger)`，`stagger = max(MinTickSpacing, (cardH_{i−1} + cardH_i) / 4 + SiblingGap / 2)`；放置后该侧游标 = 卡片上边缘 + 块高 + max(`SiblingGap`, 标签高 + 2 × `LabelGap`)；标签 `Y = 卡片上边缘 − LabelGap − 标签高`，右侧项目左对齐 `X = axisX + LabelGap`，左侧项目右对齐 `X = axisX − LabelGap − 标签宽`；轴线从 `(axisX, Padding + 根高)` 到 `(axisX, 最后一个刻度 + AxisTail)`；"显示更多"行从轴线末端 + `SiblingGap` 起沿轴排开、水平居中于轴线；总宽 = `Padding + 左侧伸展 + 右侧伸展 + Padding`，总高 = 最下边缘 + `Padding`。竖向时第一侧是右侧，第二侧是左侧。

逆向不另算一套：把顺向结果整图镜像。横向镜像：每个节点 `X = 总宽 − X − 宽`、`CenterX = 总宽 − CenterX`，连线的每个坐标点（含 `Points` 与 `X1`、`X2`）的 x 取 `总宽 − x`，时间标签 `X = 总宽 − X − 标签宽` 且 `AlignEnd` 取反。竖向镜像对 y 做同样的事，标签的对齐方式不变。总宽和总高不变。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapTimelineTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapLayout.cs tests/Files.App.UnitTests/MindMap/MindMapTimelineTests.cs
git commit -m "Lay the timeline out vertically and in both flows"
```

---

### 任务 4：子级块

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`（`ArrangeTimeline` 的块尺寸与块内布局）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapTimelineTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Arrange_Timeline_Block_GrowsLikeTheMindMap()
[TestMethod] public void Arrange_Timeline_Block_OnTheLeftSide_IsMirrored()
[TestMethod] public void Arrange_Timeline_Block_StaysOnItsSideOfTheAxis()
```

- 第一个：根（100）→ `D`（文件夹，100）→ `d1`、`d2`（文件，各 100），`D` 已展开；横向、两侧、顺向。断言：`D.X == 140`、`D.Y == 42`；`d1.X == 296`、`d1.Y == 26`；`d2.X == 296`、`d2.Y == 58`；`D` 到 `d1` 的边从 `(240, 56)` 到 `(296, 40)`、到 `d2` 的边从 `(240, 56)` 到 `(296, 72)`，都是 `Curve`；到 `D` 的连接线是 `[190, 112, 190, 88]`；总高 150。
- 第二个：同一棵树，竖向、位置 `Bottom`（块在左侧）。断言 `d1.X + 100 < D.X`（子级在父节点左边），`D` 到 `d1` 的边从 `D` 的左边缘到 `d1` 的右边缘。
- 第三个：横向两侧时，`D` 这一支的所有节点 `X >= axisX + 24`；竖向 `Bottom` 时 `D` 这一支的所有节点 `X + Width <= axisX − 24`。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：三个新用例失败。

- [ ] **步骤 3：实现块**

块内布局与思维导图完全相同（规格 6.4）：每层一列，列宽取该层最宽的节点并夹在 `MinColumnWidth` 与 `MaxColumnWidth` 之间，列间距 `ColumnGap`；每个叶子占一行（行高用布局当前的行高）；父节点在第一个和最后一个显示子项的正中；`rootAtTop` 不起作用；块里的连线是 `Curve`。可以给 `Measure` / `Columns` / `Rows` / `Place` 加一个"从哪个节点开始"的参数，或另写一个块内布局，只要几何成立。

- 横向顺向：所有块向右生长。竖向：右侧的块向右生长，左侧的块是镜像（每个节点 `X = 块右边缘 − X − 宽`、`CenterX = 块右边缘 − CenterX`，连线从父节点左边缘到子节点右边缘）。横向逆向：整图镜像后所有块向左生长。
- 块整体放在轴的一侧、不越过轴：靠轴的边离轴 `Stem`。块的宽高参与任务 2、3 的伸展、游标和总尺寸计算（块宽代替卡片宽，块高代替卡片高）；连接线仍然从刻度连到卡片靠轴的边。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapTimelineTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapLayout.cs tests/Files.App.UnitTests/MindMap/MindMapTimelineTests.cs
git commit -m "Hang the children of a timeline item beside it like a mind map"
```

---

### 任务 5：设置、工具栏与字符串

**文件：**

- 修改：`src/Files.App/Data/Contracts/ILayoutSettingsService.cs`（`MindMapStructure` 之后 :279-282）
- 修改：`src/Files.App/Services/Settings/LayoutSettingsService.cs`（`MindMapStructure` 之后 :388-392）
- 修改：`src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs`（`IsMindMapLayout` :120、`FolderSettings_PropertyChanged` :1593-1620、`UserSettingsService_OnSettingChangedEvent` :436-463）
- 修改：`src/Files.App/UserControls/Toolbar.xaml`（结构菜单 :180-206；`MindMapDirectionButton` 之后）
- 修改：`src/Files.App/UserControls/Toolbar.xaml.cs`（`MindMapStructureItem_Click` 之后 :823）
- 修改：`src/Files.App/Strings/en-US/Resources.resw`（:6115 之后）、`src/Files.App/Strings/zh-Hans/Resources.resw`（:5987 之后）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void MindMapTimelineSettings_DefaultAndAreKept()
```

用现有的 `LoadSettings()`：默认 `MindMapTimeAxis == Modified`、`MindMapTimelineOrientation == Horizontal`、`MindMapTimelineFlow == Forward`、`MindMapTimelinePlacement == Both`；四个都改成非默认值后重新 `LoadSettings()` 仍是改后的值。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败。

- [ ] **步骤 3：设置与 ViewModel**

四个设置都按 long 存取，写法同 `MindMapStructure`：

```csharp
MindMapTimeAxis MindMapTimeAxis { get; set; }                       // 默认 Modified
MindMapTimelineOrientation MindMapTimelineOrientation { get; set; } // 默认 Horizontal
MindMapTimelineFlow MindMapTimelineFlow { get; set; }               // 默认 Forward
MindMapTimelinePlacement MindMapTimelinePlacement { get; set; }     // 默认 Both
```

`NavigationToolbarViewModel`：

```csharp
public bool IsMindMapTimeline
	=> IsMindMapLayout && UserSettingsService.LayoutSettingsService.MindMapStructure is MindMapStructure.Timeline;
```

在 `FolderSettings_PropertyChanged` 的 `LayoutMode` 分支和 `UserSettingsService_OnSettingChangedEvent` 的 `MindMapStructure` 分支里通知它。

- [ ] **步骤 4：结构菜单第六项与四个按钮**

- 结构菜单加第六个 `RadioMenuFlyoutItem`：`Tag="Timeline"`，`Text` 用 `MindMapStructureTimeline`，`Click` 与 `GroupName` 同前五项。
- 在方向按钮之后加四个 `AppBarButton`，写法同 `MindMapStructureButton`，都带 `x:Load="{x:Bind ViewModel.IsMindMapTimeline, Mode=OneWay}"`，各带一个 `MenuFlyout`：
  - `MindMapTimeAxisButton`：两项，`Tag` 为 `Modified` / `Created`。
  - `MindMapTimelineOrientationButton`：两项，`Tag` 为 `Horizontal` / `Vertical`。
  - `MindMapTimelineFlowButton`：两项，`Tag` 为 `Forward` / `Backward`；两项要 `x:Name`，菜单打开时按方向换文字。
  - `MindMapTimelinePlacementButton`：三项，`Tag` 为 `Top` / `Bottom` / `Both`；三项要 `x:Name`，菜单打开时按方向换文字。
- `Toolbar.xaml.cs`：每个菜单一个 `*Menu_Opening`（`CheckMenuItems(sender, 设置.ToString())`）和一个 `*Item_Click`（`Enum.TryParse` 后写设置），写法同 `MindMapStructureItem_Click`。走向菜单打开时：横向写 `MindMapTimelineFlowForward` / `MindMapTimelineFlowBackward`，竖向写 `MindMapTimelineFlowDown` / `MindMapTimelineFlowUp`。位置菜单打开时：横向写 `MindMapTimelineTop` / `MindMapTimelineBottom` / `MindMapTimelineBoth`，竖向写 `MindMapTimelineRight` / `MindMapTimelineLeft` / `MindMapTimelineBoth`。`x:Load` 的元素可能不存在，处理方法里先判空。

- [ ] **步骤 5：字符串**

写在现有 `MindMapStructure*` 之后，18 个键，en-US / zh-Hans 如下：

| 键 | en-US | zh-Hans |
| --- | --- | --- |
| `MindMapStructureTimeline` | Timeline | 时间轴 |
| `MindMapTimeAxis` | Time | 时间 |
| `MindMapTimeAxisModified` | Modified | 修改时间 |
| `MindMapTimeAxisCreated` | Created | 创建时间 |
| `MindMapTimelineOrientation` | Orientation | 横竖 |
| `MindMapTimelineHorizontal` | Horizontal | 横向 |
| `MindMapTimelineVertical` | Vertical | 竖向 |
| `MindMapTimelineFlow` | Flow | 走向 |
| `MindMapTimelineFlowForward` | Left to right | 从左到右 |
| `MindMapTimelineFlowBackward` | Right to left | 从右到左 |
| `MindMapTimelineFlowDown` | Top to bottom | 从上到下 |
| `MindMapTimelineFlowUp` | Bottom to top | 从下到上 |
| `MindMapTimelinePlacement` | Placement | 位置 |
| `MindMapTimelineTop` | Top | 上侧 |
| `MindMapTimelineBottom` | Bottom | 下侧 |
| `MindMapTimelineBoth` | Both sides | 两侧 |
| `MindMapTimelineRight` | Right | 右侧 |
| `MindMapTimelineLeft` | Left | 左侧 |

`MindMapTimelineOrientation` 的 zh-Hans 值按 D4 的默认写"横竖"；维护者若决定保留"方向"，只改这一个值。

- [ ] **步骤 6：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapSettingsTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 7：Commit**

```bash
git add src/Files.App/Data/Contracts/ILayoutSettingsService.cs src/Files.App/Services/Settings/LayoutSettingsService.cs src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs src/Files.App/UserControls/Toolbar.xaml src/Files.App/UserControls/Toolbar.xaml.cs src/Files.App/Strings/en-US/Resources.resw src/Files.App/Strings/zh-Hans/Resources.resw tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs
git commit -m "Add the timeline menu and its settings"
```

---

### 任务 6：页面集成

**文件：**

- 修改：`src/Files.App/Views/Layouts/WebViewMessages.cs`（`MapMessage` :14）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`StartSessionCore` :863-898、`OrderChildren` :938-950、`HasRootContentChanged` :953-963、`LayoutSettingsChanged` :766-813、`ShellViewModel_DirectoryInfoUpdated` :825-849、`ScrollToRoot` :1174、`ScrollToTop` :296-297、`RenderMapCore` :1559-1639、`NaturalWidth` :1643-1649、`BuildNode` :1702-1773）

页面方法不进单元测试，以构建和任务 8 的虚拟机清单验证。

- [ ] **步骤 1：消息字段**

```csharp
internal sealed record MapLabel(double X, double Y, double W, double H, string Text, bool End);
```

`MapMessage` 末尾追加 `MapLabel[]? Labels = null`（C# 的默认参数不能写数组字面量，用 null 表示没有标签；画布和导出把 null 当空数组）。JSON 走驼峰：`labels`、`x`、`y`、`w`、`h`、`text`、`end`。

- [ ] **步骤 2：根的子项按时间排序**

新增 `OrderRootChildren(List<ListedItem> items)`：结构是时间轴时返回 `MindMapTimelineOrder.Order(OrderChildren(items), LayoutSettingsService.MindMapTimeAxis)`，否则返回 `OrderChildren(items)`。`StartSessionCore` 和 `HasRootContentChanged` 都改用它。

- [ ] **步骤 3：进入、切换与目录更新**

- `StartSessionCore`：结构是时间轴时不调用 `LoadLevelsAsync`（`ListsItemsBelowTheFolder` 那段跳过）；其余不变。
- `LayoutSettingsChanged`：
  - `MindMapStructure`：记录切换前的结构（页面字段 `drawnStructure`，`RenderMapCore` 里更新）；`tree.RefreshChildren(tree.Root, OrderRootChildren(Snapshot(shellViewModel)))`；`RenderMap()`；从时间轴切到其他结构时 `_ = LogFailureAsync(ExpandAllAsync())`；切到时间轴时定位到根。
  - `MindMapTimeAxis`：同样重排根的子项并重绘。
  - `MindMapTimelineOrientation`、`MindMapTimelineFlow`：重绘并定位到根。
  - `MindMapTimelinePlacement`：只重绘。
  - `MindMapInitialDepth`：结构是时间轴时什么都不做。
- `ShellViewModel_DirectoryInfoUpdated`：结构是时间轴且 `HasRootContentChanged` 为真时，用 `tree.RefreshChildren(tree.Root, OrderRootChildren(Snapshot(shellViewModel)))` 重排并重绘，不调 `StartSession()`；其他结构不变。
- 定位到根：方向计划的 `LocateRoot()` 加一个时间轴分支——结构是时间轴时发 `ScrollToNodeMessage("scrollToNode", Tree.Root.Index)`（不带 `Center`）。`ScrollToRoot()` 调它；`ScrollToTop()` 在时间轴下发 `scrollTo(0, 0)`，其他结构沿用方向计划的行为。

- [ ] **步骤 4：渲染**

- `RenderMapCore`：结构是时间轴时改用时间轴重载 `MindMapLayout.Arrange(tree, NaturalWidth, metrics, orientation, placement, flow, LabelWidth)`；其他结构沿用现有调用。
- 标签文本 `LabelText(MindMapNode node)`：只对真实轴上项目（`GetShownChildren(tree.Root)` 里的非"更多"节点）有值；优先用条目的 `ItemDateModified` / `ItemDateCreated`（按时间轴设置选一个），为空时用对应的 `ItemDate*Real` 按 `yyyy-MM-dd HH:mm`（`CultureInfo.InvariantCulture`）格式化，时间未知时为"—"。`LabelWidth(node)`：有标签文本的节点返回 `MeasureName(文本, FontWeights.Normal, zoomMetrics.FontSize - 2)`，其余返回 0。
- 把 `layout.Labels` 填成 `MapLabel[]`：文本为空的不发。
- 边的种类映射加 `MindMapEdgeKind.Axis => "axis"`；轴线的颜色直接用 `palette.Connector`，不走 `ConnectorColor`。
- `MapMessage` 末尾传 `Labels`。

- [ ] **步骤 5：左边缘手柄与键盘**

- `BuildNode` 与 `NaturalWidth`：结构是时间轴时，用 `MindMapLayout.IsLeftBranch(tree, node, orientation, placement, flow)`（任务 2 定义）判断节点是否在左侧分支；是则 `HandleLeft = true`、`HandleLeftX = place.X + 10`，图标和名称整体右移 36，名称可用宽度减 36，`NaturalWidth` 多算 36。其余与方向计划相同。
- `NavigateAsync`：结构是时间轴时，改调 `MindMapNavigation.Move(tree, current, direction, MindMapGrowthDirection.Both, MindMapLayout.TimelineSides(tree, orientation, placement, flow))`（时间轴没有"两侧"布局，用 `Both` 让 `Move` 按侧决定进入键）；就地展开和折叠沿用方向计划按 `GoesIntoBranch` 判断的逻辑。方向键能停在"显示更多"行（D3）。

- [ ] **步骤 6：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 7：Commit**

```bash
git add src/Files.App/Views/Layouts/WebViewMessages.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs
git commit -m "Draw the timeline in the mind map page"
```

---

### 任务 7：画布与 SVG 导出

**文件：**

- 修改：`src/Files.App/Assets/MindMapWeb/map.js`（`applyMap` :567-590、`paint` :170-215）
- 修改：`src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs`（`Export` :24-131）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapSvgExporterTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Export_WritesTheTimeLabels()
[TestMethod] public void Export_DrawsAnAxisAsAPolyline()
```

- 第一个：地图消息带两个标签，`(10, 20, 40, 16, "12-19 10:00", false)` 与 `(60, 20, 40, 16, "12-18 09:00", true)`。断言 SVG 含 `x="10" y="28"`（y 是标签框的垂直中心）、`font-size="12"`、`fill-opacity="0.7"`，第二个标签含 `x="100"` 与 `text-anchor="end"`。
- 第二个：一条 `Kind = "axis"`、点 `[0, 10, 100, 10]` 的边，断言 SVG 含 `d="M 0 10 L 100 10"`。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：两个新用例失败。

- [ ] **步骤 3：实现**

- `map.js`：`applyMap` 里 `state.labels = message.labels || []`。`paint` 在画完连线、画卡片之前，细节级别不小于 1 时画标签：先按 `shown(...)` 剔除视图外的；每个标签 `save` → 按标签框 `rect` + `clip` → `font = '400 ' + (m.fontSize − 2) + 'px ' + state.font`、`fillStyle = theme.text`、`globalAlpha = 0.7`、`textBaseline = 'middle'`、`textAlign = label.end ? 'right' : 'left'`、`fillText(label.text, label.end ? label.x + label.w : label.x, label.y + label.h / 2)` → `restore`。缩放、拖动、裁剪、导出图片不变。
- 轴线：`kind` 为 `"axis"` 走现有的折线分支，不需要新代码。
- 左边缘手柄：方向计划已在 `hit`、`drawCard`、`buildMirror` 里支持 `handleLeft` / `handleLeftX`，本任务不改。镜像行保持现状，不带上时间。
- `MindMapSvgExporter`：`map.Labels` 里每个标签写一个 `<text>`：`x` 取 `label.X`（`End` 为真时取 `label.X + label.W` 并加 `text-anchor="end"`），`y` 取 `label.Y + label.H / 2`，`font-family="{Escape(map.Font)}" font-size="{metrics.FontSize − 2}" font-weight="400" fill="{theme.Text}" fill-opacity="0.7" dominant-baseline="middle"`，内容 `Escape(label.Text)`。写在所有卡片之后。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapSvgExporterTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Assets/MindMapWeb/map.js src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs tests/Files.App.UnitTests/MindMap/MindMapSvgExporterTests.cs
git commit -m "Draw and export the time labels of the timeline"
```

---

### 任务 8：虚拟机验证与打包

**文件：** 无代码改动。

- [ ] **步骤 1：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 2：在虚拟机里跑冒烟清单**

宿主机不得启动被测应用；在客户机交互会话里逐条确认（规格第 9 节）：

1. 结构菜单里有"时间轴"。切换后图变成一根轴，根在轴头，根的子项按所选时间从新到旧排在轴上。切回其他结构后根的子项恢复文件夹排序，已展开的子级还在。
2. 轴上只画最近的 `FolderCap` 个文件夹和 `FileCap` 个文件，其余折成"更多文件夹""更多文件"排在轴的末端之后；点一下放开。
3. 每个轴上项目在轴上有一个时间标签，格式与详细列表一致。切换"创建时间"后顺序和标签都跟着变，已展开的子级保留。
4. 时间标签不压住连接线、卡片和别的标签：窄卡片、宽卡片、长标签、展开的块、两侧交替时都不重叠。
5. 时间相同的项目保持文件夹排序的相对顺序；时间未知的项目排在最后并显示"—"。
6. 轴的长度只由项目数量、卡片大小和标签宽度决定：把项目的时间拉得再开，轴的长度不变。
7. 横向是默认。切到竖向后根在上、项目左右交替；切回横向结果与原来相同。
8. 走向：从左到右是默认；从右到左时根在右、项目向左排、子级向左展开、手柄在卡片左边；竖向时从上到下是默认，从下到上时根在下。两种走向互为镜像。
9. 位置的上侧、下侧、上下两侧（默认）三种都正确：同侧相邻的块不重叠，刻度沿轴严格递增，块不越过轴。
10. 展开一个文件夹：子级按思维导图画法出现在它旁边（父在左、子在右、父在子项正中、曲线连线）。子级里的"显示更多"、再展开、折叠都正常。
11. 键盘：上下键沿轴按时间走；右键进入或展开，左键返回或折叠；子级在左边的节点左右对调；Home、End 正常。
12. 选中、右键菜单、重命名、拖放、搜索、Shift 范围、状态栏项目数与现有结构一致。
13. 目录里改动一个文件的时间：轴上顺序更新，已展开的子级不丢。
14. 四个新设置重启后仍在；四个按钮只在时间轴结构下出现。
15. SVG、PNG 导出与图上一致（轴线、时间标签、左边缘手柄）；Markdown 不变。
16. 其他五种结构的布局、导航和现有单元测试不变。

- [ ] **步骤 3：打包**

先确认工作区已提交，再运行 `.github/scripts/Build-Internal.ps1`（需要签名 MSIX 时不加 `-PortableOnly`）。脚本会跑全量单元测试，失败即中止。记录输出目录与产物路径。

- [ ] **步骤 4：用打包产物复验**

在虚拟机里用打包后的构建重跑清单第 1、3、7、8、10 条。

---

## 执行后记（2026-12-20）

分支 `mind-map-timeline`（从 `mind-map-direction` 的 `e1fded318` 分出，所以带着 AI 译文与摘要、方向两个项目），最终提交 `9a478c400`，全套单元测试 912 项通过，便携包在 `artifacts\internal\4.4.1.2-timeline-verify\portable\Files.Internal_4.4.1.2_x64-portable.zip`（`RELEASE-INFO.txt` 记录的提交是 `9a478c400`、工作树 Clean；便携版，不含 MSIX）。任务 1–7 合成一批实现（五个提交），整分支审查后两轮修复（六个提交）。实现与上面计划的偏离，以实际代码为准；行为上的修订和虚拟机清单的加验写在规格文件末尾的"执行期修订"里。

**与计划不同的做法**

- **左侧规则只有一条**：`MindMapLayout.IsLeftBranch`。任务 6 的字面规则（把上 / 下当成"侧"传给 `Move`）与规格 6.4、6.5 矛盾，会让下侧项目的手柄画到左边。页面、布局、键盘都调它；`TimelineSides` 没有留。
- **竖向的刻度与游标**（任务 3）按块里项目的中心行算，否则同侧相邻的块会重叠。没有子级块的项目数值不变，任务 3 的夹具断言照旧成立。
- **连接线**（任务 4）到卡片靠轴的边：任务 4 里按任务 2 几何写出的断言数值 `[190, 112, 190, 88]` 作废，改为 `[190, 112, 190, 70]`。
- 任务 4 第三个用例的横向断言按 Y 写（计划里的 `X >= axisX + 24` 是竖向条件的误抄）。
- `TimeOf` 把恰好 1601-01-01T00:00:00Z 的时间也当作未知（任务 1 写的是"早于"）。
- `MindMapTree.RefreshChildren` 多一个 `takeItems` 开关（默认关闭）：顺序相同时把保留节点的条目换成清单里的新条目。现有用例"顺序相同时节点继续持有旧条目"不改，其他结构的调用不变。
- "滚到顶部"在时间轴逆向时到轴头所在的角（任务 6 写的是 (0, 0)）。

**计划之外加的**

- 时间轴竖向 / 逆向下锚定根；切到时间轴时在途的层级加载不再展开文件夹；从时间轴切回时层级加载完成后按行数再分两侧；时间轴分支的目录更新处理有异常护栏（事件在外壳枚举的 `finally` 里触发，抛出会跳过信号量的释放）；时间轴下监听画出来的条目的日期标签变化；标签宽度多 2 像素；SVG 的标签移到连线之后、卡片之前。
- 测试：`Arrange_Timeline_Vertical_KeepsTheBlocksOfASideApartAndInsideTheMap`（竖向 Top、A(2) + B(8) 的数值，加上上 / 下 / 两侧 × 顺 / 逆六种组合下所有卡片两两不相交、不出界）；`IsLeftBranch` 五条；`RefreshChildren_OfTheSameListing_TakesTheItemsOnlyWhenAsked_AndKeepsTheNodes`；1601 边界。

**留给维护者的**

- 原地修改一个文件的时间后，时间轴只刷新标签、不重排顺序（外壳对纯修改不发 `DirectoryInfoUpdated`，所有结构都是这样）。
- 时间轴下每次目录更新（含文件夹大小的每一条上报）都重排重绘一次，子文件夹多的目录里是否闪烁只能在虚拟机里看。
- 页面级的订阅（时间标签监听）没有单元测试覆盖。
- `WatchAiLines` / `aiWatched` / `aiDirty` 现在也管时间标签，名字里的 "Ai" 已不准确。
- `IsLeftBranch` 在每次绘制时逐节点重算显示子项和侧表；项目很多时的开销没有测。
- 清单换成新实例后，选区里的旧实例不再画成选中。
- 竖向的长标签可能伸进子级第一列（标签宽超过"20 + 第一列宽 + 56"且项目卡片在前三行内）。
- 测试的构建方式：直接 `dotnet test` 时，测试项目和 `Files.App` 各把 `Files.App.Controls` 构建一遍（同一个 `obj`），XAML 编译器会互相踩踏，能不能过看时序。本轮的构建锁脚本改成"先用 `msbuild -m:1 -nr:false` 构建测试项目，再 `dotnet test --no-build --no-restore`"，并且总计为 0 时判失败；项目文件里的重复配置没有动。
