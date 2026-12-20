# 思维导图方向显示方式 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** "思维导图"结构支持向右（现状）、向左、两侧三种方向；方向键跟着屏幕方向走，并能走到"显示更多"行、用键盘展开它。

**架构：** 布局层给终态 `Arrange` 加方向和分支侧两个参数：向左是向右结果的整图镜像，两侧按侧各排各的列；`MindMapBranchSides` 只在根的真实子项序列变化时重算每个分支在哪一侧；页面把侧同时交给布局、手柄、键盘和滚动。方向键的"进入 / 返回"由 `GoesIntoBranch` 按方向和侧决定；"显示更多"行不进入选择，页面用 `focusedMore` 单独记键盘焦点。

**技术栈：** C# / .NET 10、WinUI 3、WebView2 画布（`src/Files.App/Assets/MindMapWeb/map.js`）、源生成的 `WebViewMessageContext`、MSTest（`tests/Files.App.UnitTests`）。

**规格：** `docs/superpowers/specs/2026-12-19-mind-map-direction-design.md`

## 开工前要确认

- 规格第 5 节七条标着"需要维护者确认"（默认向右、两侧分配、键盘焦点描边、定位到根、菜单置灰、"显示更多"行跟随侧）。本计划按这七条的当前文字编写（维护者 2026-12-19 确认）。
- 批量决策 D1（`docs/superpowers/plans/2026-12-19-mind-map-batch-execution.md`）已拍板：先做 AI 译文与摘要。本计划的布局数值与"行高由布局当前使用的行高决定"一致：AI 行落地后是"图上最高的节点加 4"，未落地时是 `zoom.RowHeight`；两种情况下本计划的测试数值都成立（测试里的节点都是单行）。
- 时间轴规格 6.5、6.7 要复用本计划的 `HandleLeft` / `HandleLeftX` 和"进入分支的方向"规则，字段名与参数名按本计划固定。

## 全局约束

- 改动文本文件保持 CRLF、遵循 `.editorconfig`；注释简洁，不复述 obvious code。
- 不新增 `DllImport` / `ComImport`；不新增运行时反射。消息 DTO 的新字段和新消息走已有的源生成 `WebViewMessageContext`。
- 方向只对"思维导图"结构生效；其他四种结构的布局、手柄、键盘、导出不变。
- 方向为"向右"时，布局数值、键盘行为和导出结果与现在完全相同；现有 `MindMapLayoutTests`、`MindMapStructureTests` 的断言不改即通过。
- 用户可见文案只加到 `en-US` 和 `zh-Hans` 的 `Resources.resw`，其他语言由 Crowdin 同步。
- 构建命令：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`；`msbuild` 不在 PATH 时先进 VS DevShell，实例 ID 以 `vswhere` 实测为准。
- 测试命令：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`。本机 `dotnet test` 的 IPC 被策略阻断：在能跑测试的机器上执行，或随 `.github/scripts/Build-Internal.ps1` 的全量测试执行。
- 界面验证只能在虚拟机里做；宿主机只构建、编排、投放、归档。
- 宣告完成前必须先提交，再走 `.github/scripts/Build-Internal.ps1` 打包；改内部版本号前先问维护者。

## 审查重点（Review Focus）

1. **升级后已有用户的地图变了。** 正常人会期待：没动过设置时一切照旧。任务 1 的现有用例不改即通过、任务 7 的默认值测试钉住它。
2. **两侧模式下分支换边。** 正常人会期待：展开、折叠、重新列出根以下的文件夹、「全部折叠」、改上限、搜索揭示、根的"显示更多"行出现或展开都不换边。任务 3 的 `Of_KeepsTheSidesWhileTheRootChildrenStayTheSame` 钉住它。
3. **"显示更多"行进了选择。** 正常人会期待：命令永远作用不到它背后的合成项。任务 5 的 `Move_StopsOnTheShowMoreRows` 与页面"走到它时清空选择"钉住它。
4. **第一次打开"向左"或"两侧"时看不到根。** 正常人会期待：切换方向后根就在视图里。任务 6 的"ready 之后补发定位请求"钉住它，虚拟机清单复核。
5. **`leftBranches` 为空或数量与显示子项不符。** 正常人会期待：按全部在右处理，不越界、不花屏。任务 2 的 `Arrange_Both_WithoutLeftBranches_KeepsEverythingOnTheRight` 钉住它。

---

### 任务 1：方向枚举、布局参数与向左镜像

**文件：**

- 创建：`src/Files.App/Helpers/MindMap/MindMapGrowthDirection.cs`
- 修改：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`（`Arrange` 终态重载 :98-108、`ArrangeMindMap` :182-216）
- 修改：`src/Files.App/Data/Contracts/ILayoutSettingsService.cs`（`MindMapStructure` 之后 :279-282）
- 修改：`src/Files.App/Services/Settings/LayoutSettingsService.cs`（`MindMapStructure` 之后 :388-392）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs`、`tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Arrange_Left_MirrorsTheRightLayout()
[TestMethod] public void Arrange_Left_KeepsTheSizeAndTheLeafCount()
[TestMethod] public void Arrange_WithoutChildren_DrawsTheRootAtThePaddingInEveryDirection()
```

用现有的 `ThreeLevelTree()`（Root → A、b；A → a1、a2）和 `_ => 100`，`Zoom100`，`rootAtTop: false`：

- `Arrange_Left_MirrorsTheRightLayout`：`Arrange(tree, _ => 100, Zoom100, MindMapStructure.MindMap, rootAtTop: false, null, MindMapGrowthDirection.Left)`。断言 `Root.X == 336`、`A.X == 180`、`b.X == 180`、`a1.X == 24`、`a2.X == 24`；Y 与向右相同（a1 26、a2 58、b 90、A 42、Root 66）；`Root.CenterX == 386`；到 A 的边 `X1 == 336 && Y1 == 80 && X2 == 280 && Y2 == 56`（父节点左边缘到子节点右边缘）。
- `Arrange_Left_KeepsTheSizeAndTheLeafCount`：`Width == 460`、`Height == 144`、`LeafCount == 3`。
- `Arrange_WithoutChildren_...`：`new MindMapTree(Folder(@"C:\Root"))`，三种方向各排一次，都只有根且 `Root.X == 24`。
- 现有八个用例不改一个字，继续通过。

`MindMapSettingsTests` 用现有的 `LoadSettings()` 加一个用例：

```csharp
[TestMethod] public void MindMapDirection_DefaultsToRight_AndIsKept()
```

默认 `MindMapDirection == MindMapGrowthDirection.Right`；设为 `Left` 后重新 `LoadSettings()` 仍是 `Left`。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败，`MindMapGrowthDirection` 不存在。

- [ ] **步骤 3：实现**

```csharp
// MindMapGrowthDirection.cs
public enum MindMapGrowthDirection { Right, Left, Both }
```

设置（页面和工具栏都要读它，写法同 `MindMapStructure`）：

```csharp
// ILayoutSettingsService
MindMapGrowthDirection MindMapDirection { get; set; }

// LayoutSettingsService
public MindMapGrowthDirection MindMapDirection
{
	get => (MindMapGrowthDirection)Get((long)MindMapGrowthDirection.Right);
	set => Set((long)value);
}
```

终态重载追加两个可选参数（现有三个重载和所有调用、测试不变）：

```csharp
public static MindMapLayoutResult Arrange(
	MindMapTree tree,
	Func<MindMapNode, double> naturalWidth,
	MindMapZoomMetrics zoom,
	MindMapStructure structure,
	bool rootAtTop,
	Func<MindMapNode, (double Width, double Height)>? uprightCardSize,
	Func<MindMapNode, double>? nodeHeight = null,
	MindMapGrowthDirection growth = MindMapGrowthDirection.Right,
	IReadOnlyList<bool>? leftBranches = null)
```

`ArrangeMindMap` 接收 `growth` 与 `leftBranches`：先按现状算出向右的结果；`Left` 时整图镜像——每个节点 `X = 总宽 - X - Width`、`CenterX = 总宽 - CenterX`，每条边的 `X1`、`X2` 以及 `Points` 里每个 x 坐标取 `总宽 - x`；`Y`、`CenterY`、`Width`、`Height`、`LeafCount` 不变。`Right` 时什么都不改。其他四种结构不读这两个参数。根没有子项时三种方向都只画根，`X = Padding`。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapLayoutTests`、`MindMapSettingsTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapGrowthDirection.cs src/Files.App/Helpers/MindMap/MindMapLayout.cs src/Files.App/Data/Contracts/ILayoutSettingsService.cs src/Files.App/Services/Settings/LayoutSettingsService.cs tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs
git commit -m "Lay the mind map out towards the left"
```

---

### 任务 2：两侧布局

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`（`ArrangeMindMap`）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Arrange_Both_PutsTheRootBetweenTheSidesAndCentersIt()
[TestMethod] public void Arrange_Both_DrawsTheEdgesFromTheEdgeOfTheSide()
[TestMethod] public void Arrange_Both_IgnoresRootAtTop()
[TestMethod] public void Arrange_Both_WithoutLeftBranches_KeepsEverythingOnTheRight()
```

- 前三个：`ThreeLevelTree()`、`leftBranches: [false, true]`（A 在右，b 在左）。断言：

```csharp
Assert.AreEqual(180, nodes["Root"].X);   // 24 + 左侧宽 156
Assert.AreEqual(42, nodes["Root"].Y);    // 中心 56 = 24 + 2 × 32 / 2
Assert.AreEqual(336, nodes["A"].X);      // 根右边缘 280 + 56
Assert.AreEqual(492, nodes["a1"].X);     // 280 + 56 + 100 + 56
Assert.AreEqual(26, nodes["a1"].Y);
Assert.AreEqual(58, nodes["a2"].Y);
Assert.AreEqual(24, nodes["b"].X);       // 根左边缘 180 − 56 − 100
Assert.AreEqual(42, nodes["b"].Y);       // 左侧整体下移 (2 − 1) × 16
Assert.AreEqual(616, result.Width);      // 24 + 156 + 100 + 312 + 24
Assert.AreEqual(112, result.Height);     // 24 × 2 + 2 × 32
Assert.AreEqual(3, result.LeafCount);    // 两侧叶子数之和
```

- `Arrange_Both_DrawsTheEdgesFromTheEdgeOfTheSide`：根到 A 的边 `(280, 56) → (336, 56)`；根到 b 的边 `(180, 56) → (124, 56)`；A 到 a1 的边 `(436, 56) → (492, 40)`；A 到 a2 的边 `(436, 56) → (492, 72)`。
- `Arrange_Both_IgnoresRootAtTop`：`rootAtTop: true` 与 `false` 的 `Nodes`、`Edges`、`Width`、`Height` 逐项相同。
- `Arrange_Both_WithoutLeftBranches_KeepsEverythingOnTheRight`：`leftBranches` 传 `null`、`[]`、`[true]`（数量不符）三种情况，结果都与向右布局逐项相同。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：四个新用例失败。

- [ ] **步骤 3：实现两侧布局**

`leftBranches` 与 `tree.GetShownChildren(tree.Root)` 一一对应，`true` 表示该分支在左；为空或数量不符时按全部在右处理。数值逐字照规格 6.1 的"两侧"小节：

- 每一侧只包含自己分支的节点；列宽按该侧各层最宽的节点算，根的宽度两侧共用。
- 第 L 层（L ≥ 2）离根内侧边缘的距离 = `ColumnGap` + Σ（l 从 2 到 L−1，该侧第 l 层列宽 + `ColumnGap`）。右侧节点 `X = 根右边缘 + 距离`；左侧节点 `X = 根左边缘 − 距离 − 节点宽`。
- 一侧的宽度 = 该侧所有层里"距离 + 列宽"的最大值，没有分支的一侧为 0。根 `X = Padding + 左侧宽度`；总宽 = `Padding + 左侧宽度 + 根宽 + 右侧宽度 + Padding`。
- 父节点在它的第一个和最后一个显示子项的正中。
- 行数 = 两侧可见叶子数的较大者，至少为 1。根 `CenterY = Padding + 行数 × 行高 / 2`。每一侧整体上下偏移（行数 − 该侧可见叶子数）× 行高 / 2。总高 = `Padding × 2 + 行数 × 行高`。
- `LeafCount` 是两侧可见叶子数之和。
- 连线：右侧从父节点右边缘到子节点左边缘，左侧从父节点左边缘到子节点右边缘；根同样按侧。

行高用布局当前使用的行高（与向右布局同一个来源），不要另写死一个。`Measure` / `Columns` / `Rows` / `Place` 可以加带侧过滤的重载，也可以另写一个按侧排列的私有方法，只要上面的数值成立。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapLayoutTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapLayout.cs tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs
git commit -m "Lay the mind map out on both sides of the root"
```

---

### 任务 3：分支在哪一侧

**文件：**

- 创建：`src/Files.App/Helpers/MindMap/MindMapBranchSides.cs`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapBranchSidesTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Of_BalancesTheBranchesByTheirRows()
[TestMethod] public void Of_TakesTheLargerSplitOnATie()
[TestMethod] public void Of_PutsASingleBranchOnTheRight()
[TestMethod] public void Of_KeepsTheSidesWhileTheRootChildrenStayTheSame()
[TestMethod] public void Of_RecomputesWhenTheRootChildrenChange()
[TestMethod] public void Of_GivesTheShowMoreRowTheSideOfTheLastRealChildBeforeIt()
[TestMethod] public void IsLeft_FollowsTheTopLevelBranch_AndIsFalseForTheRoot()
```

- `Of_BalancesTheBranchesByTheirRows`：根的子项 D1（已加载并展开，有 2 个子项）、D2（已加载并展开，有 1 个子项）、f（文件）。权重 2、1、1，分界点 k = 1 → `Of(tree)` 等于 `[false, true, true]`。
- `Of_TakesTheLargerSplitOnATie`：根有 3 个文件（权重 1、1、1），k = 1 与 k = 2 的差都是 1 → 取较大的 2 → `[false, false, true]`。
- `Of_PutsASingleBranchOnTheRight`：只有 1 个子项 → `[false]`。
- `Of_KeepsTheSidesWhileTheRootChildrenStayTheSame`：根的子项是 D1（2 个子项）、D2（1 个子项）和 9 个文件 f1…f9。权重 2、1、1×9，分界点 k = 6 → 第一次 `Of(tree)` 是 `[false × 6, true × 5]`。然后依次做：折叠 D1（`tree.Toggle(D1)`）、重新列出 D1 的子项（`RefreshChildren`）、`CollapseAll()`、`SetFileCap(3)`、`Reveal` 被扣住的 f9、根的"更多文件"行出现后再 `ShowAllFiles(root)`。每一步之后，`Of(tree)` 里仍显示的真实子项的侧与第一次相同（折叠 D1 后重算会得到 `[false × 5, true × 5]`，所以这条断言能区分"重算了"和"没重算"）。
- `Of_RecomputesWhenTheRootChildrenChange`：给根加一个文件（`RefreshChildren(root, 原列表 + 新文件)`）后 `Of(tree)` 等于 `[false, false, true, true]`（权重 2、1、1、1，k = 2）；换一棵新树（`new MindMapTree(...)`）后也按新树重算。
- `Of_GivesTheShowMoreRowTheSideOfTheLastRealChildBeforeIt`：根有 9 个文件夹、上限 8；`Of(tree)` 的长度与 `GetShownChildren(root)` 相同，最后一项（"更多文件夹"行）的值等于第 8 个文件夹的侧。
- `IsLeft_*`：D1 下面第二层的节点 `IsLeft` 为 false，D2 下面的为 true；根为 false；不在树里的节点（`new MindMapNode(File(@"C:\x.txt"), 2, null)`）为 false。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败，`MindMapBranchSides` 不存在。

- [ ] **步骤 3：实现**

```csharp
public sealed class MindMapBranchSides
{
	public IReadOnlyList<bool> Of(MindMapTree tree);
	public bool IsLeft(MindMapNode node);
}
```

- 保存：上次算侧时根的真实子项（`tree.Root.Children` 的引用数组）和每个子项的侧（`Dictionary<MindMapNode, bool>`，按引用比较）。
- `Of(tree)`：根的真实子项序列与保存的按引用逐项比较（数量或任一项不同就算变了）；变了才重算，否则直接用保存的侧。输出与 `tree.GetShownChildren(tree.Root)` 一一对应：真实子项用保存的侧（包括重算之后才被放开上限显示出来的子项）；"显示更多"行跟随它前面最后一个真实显示子项的侧，前面没有时为右（`false`）。
- 权重：一个子项当前占的行数 = 它子树里可见叶子的个数（递归 `GetShownChildren`，没有显示子项的节点算一个叶子）；被根的上限扣住、尚未显示的子项算 1。
- 分界点：取 k，使前 k 个的权重和与后 n−k 个的权重和之差最小，一样时取较大的 k；前 k 个在右，其余在左；n = 1 时在右。
- `IsLeft(node)`：从节点向上找保存在表里的祖先，返回它的侧；根节点和找不到的节点返回 `false`。

- [ ] **步骤 4：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapBranchSidesTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapBranchSides.cs tests/Files.App.UnitTests/MindMap/MindMapBranchSidesTests.cs
git commit -m "Keep every mind map branch on its side"
```

---

### 任务 4：手柄与卡片

**文件：**

- 修改：`src/Files.App/Views/Layouts/WebViewMessages.cs`（`MapNode` :47）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`RenderMapCore` :1584-1598、`NaturalWidth` :1643-1649、`BuildNode` :1702-1773）
- 修改：`src/Files.App/Assets/MindMapWeb/map.js`（`hit` :117-142、`drawCard` :263-372、`buildMirror` :474-531）
- 修改：`src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs`（手柄部分 :102-125）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapSvgExporterTests.cs`

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod] public void Export_DrawsALeftHandleWithAChevronThatPointsLeft()
[TestMethod] public void Export_DrawsBothHandlesOfANode()
```

- 第一个：`ChildNode()` 设 `Handle = false`、`HandleLeft = true`、`HandleLeftX = 10`、`Expanded = false`。断言 SVG 里有 `x="10.5"` 的手柄矩形，路径是 `M {cx + 2} {cy − 4} L {cx − 2.5} {cy} L {cx + 2} {cy + 4}`（cx = 21，cy = `HandleY + 11`）。
- 第二个：节点同时有右边缘手柄和左边缘手柄，断言两个矩形都在。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败，`MapNode` 没有 `HandleLeft` 字段。

- [ ] **步骤 3：消息字段与页面几何**

`MapNode` 末尾追加（带默认值）：`bool HandleLeft = false, double HandleLeftX = 0, bool Focused = false`。

页面：

- 字段 `private readonly MindMapBranchSides branchSides = new();`。
- `RenderMapCore`：读 `var growth = LayoutSettingsService.MindMapDirection;`；`growth is Both` 时先 `branchSides.Of(tree)` 取得侧，再把 `growth` 和 `leftBranches` 传给 `Arrange`；`BuildNode` 多传 `growth`。
- 一个共用判断 `HasLeftHandle(node, growth)`：结构是"思维导图"、`node.IsExpandable`，并且（`growth is Left`，或 `growth is Both` 且（节点是根或 `branchSides.IsLeft(node)`））。
- `NaturalWidth`：有左边缘手柄的节点多算 `22 + 14 = 36`。
- `BuildNode` 横排分支：有左边缘手柄时 `HandleLeftX = place.X + 10`，`HandleLeft` 为 true，纵坐标与右边缘手柄相同；图标和名称整体右移 36（`iconX = place.X + 10 + 36`，`nameX = iconX + IconSize + 7`），`nameW` 相应减 36。竖排卡片和其他结构不变。

- [ ] **步骤 4：画布与 SVG**

- `hit`（横排）：先判右边缘手柄（`node.handle && mapX >= node.handleX`），再判左边缘手柄（`node.handleLeft && mapX <= node.handleLeftX + 22`），然后才是名称和图标。
- `drawCard`：左边缘手柄画在 `node.handleLeftX`，样式与右边缘相同；折叠时的箭头朝左（`moveTo(cx + 2, cy − 4); lineTo(cx − 2.5, cy); lineTo(cx + 2, cy + 4)`），展开时与右边缘相同。焦点描边：`node.selected || node.focused` 画选中描边；拖拽仍只认 `node.selected`。
- `buildMirror`：折叠时左边缘手柄显示 `◂`，右边缘显示 `▸`；展开时都是 `▾`。
- `MindMapSvgExporter`：`node.HandleLeft` 时画同样的矩形和箭头，位置取 `node.HandleLeftX`。

- [ ] **步骤 5：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapSvgExporterTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Views/Layouts/WebViewMessages.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/Assets/MindMapWeb/map.js src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs tests/Files.App.UnitTests/MindMap/MindMapSvgExporterTests.cs
git commit -m "Draw the handle of a mind map node on the side of its children"
```

---

### 任务 5：键盘导航与"显示更多"行的键盘焦点

**文件：**

- 修改：`src/Files.App/Helpers/MindMap/MindMapNavigation.cs`
- 修改：`src/Files.App/Helpers/MindMap/MindMapTree.cs`（加一个方法）
- 修改：`src/Files.App/Views/Layouts/WebViewMessages.cs`（加 `FocusMessage` 与上下文注册）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`IsMapDirectionKey` :674-675、`GetUnselectedTarget` :682-688、`NavigateAsync` :692-752、`OnSelectionChanged` :308-313、`StartSessionCore` :863、`RenderMapCore` :1559、`BuildNode`）
- 修改：`src/Files.App/Assets/MindMapWeb/map.js`（宿主消息处理 :851-896）
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapNavigationTests.cs`、`tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs`

- [ ] **步骤 1：编写失败的测试**

`MindMapNavigationTests`：

```csharp
[TestMethod] public void Move_StopsOnTheShowMoreRows()          // 取代 Move_SkipsTheShowMoreRows
[TestMethod] public void Move_Left_EntersWithTheLeftKey()
[TestMethod] public void Move_Both_EntersTowardTheSideOfTheBranch()
[TestMethod] public void GoesIntoBranch_FollowsTheDirectionAndTheSide()
[TestMethod] public void Move_End_LandsOnTheLastVisibleNodeEvenIfItIsAShowMoreRow()
```

- `Move_StopsOnTheShowMoreRows`：9 个文件、上限 8。`Down` 从第 7 个到第 8 个；`Down` 从第 8 个到"更多文件"行；`Down` 从"更多文件"行返回 null；`End` 从根到"更多文件"行。文件夹那组同样断言。
- `Move_Left_EntersWithTheLeftKey`：Root → A → a1。`Move(tree, A, Left, growth: Left)` 到 a1；`Move(tree, a1, Right, growth: Left)` 到 A；A 折叠时 `Move(tree, A, Left, growth: Left)` 返回 null。
- `Move_Both_EntersTowardTheSideOfTheBranch`：`leftBranches: [false, true]`（A 在右，b 在左）。`Move(tree, b, Left, Both, [false, true])` 到父节点；`Move(tree, b, Right, Both, [false, true])` 返回 null；`Move(tree, A, Right, Both, [false, true])` 到 a1；`Move(tree, A, Left, Both, [false, true])` 返回 null（A 已展开，请求就地折叠）。
- `GoesIntoBranch_*`：`Right` 模式下右键 true、左键 false；`Left` 模式相反；`Both` 模式下 `leftBranches` 为 null、为空或数量与显示子项不符时按全部在右；`Both` 模式下根上右键指向右侧第一个子项、左键指向左侧第一个子项（该侧没有子项时为 false）。
- 现有 `Move_UpAndDown_StepThroughVisibleNodes`、`Move_Right_GoesToTheFirstChildOfAnExpandedFolder_OrRequestsExpand`、`Move_Left_CollapsesAnExpandedFolder_OrMovesToTheParent` 不改，继续通过。

`MindMapTreeTests`：

```csharp
[TestMethod] public void FirstNewlyShownChild_IsTheOneAfterTheCap()
```

根有 9 个文件夹和 2 个文件、上限各 8：`FirstNewlyShownChild(root, folders: true)` 是第 9 个文件夹；`FirstNewlyShownChild(root, folders: false)` 是 null（文件不足 9 个）。

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：编译失败。

- [ ] **步骤 3：实现导航与树方法**

```csharp
public static MindMapNode? Move(MindMapTree tree, MindMapNode current, MindMapDirection direction, MindMapGrowthDirection growth = MindMapGrowthDirection.Right, IReadOnlyList<bool>? leftBranches = null)
public static bool GoesIntoBranch(MindMapTree tree, MindMapNode current, MindMapDirection key, MindMapGrowthDirection growth, IReadOnlyList<bool>? leftBranches)
```

- `leftBranches` 与 `tree.GetShownChildren(tree.Root)` 一一对应，`true` 表示该分支在左；为 null 或数量不符时按全部在右。
- `Neighbor` 不再跳过 `IsMore`：上下键和 End 按绘制顺序走，Home 到根，End 到最后一个可见节点。
- `GoesIntoBranch` 只对左右键有意义：`Right` 模式右键进入、左键返回；`Left` 模式相反；`Both` 模式根上右键指向右侧第一个子项、左键指向左侧第一个子项（该侧没有子项时为 false），其他节点看它所属的顶层分支（祖先里 `Parent == tree.Root` 的那个）在 `leftBranches` 里的侧，朝那一侧的键是进入。
- `Move` 的左右键按 `GoesIntoBranch` 分成"进入"和"返回"：进入——折叠且可展开的文件夹返回 null（请求就地展开），否则到第一个显示子项，没有子项返回 null，"显示更多"行返回 null；返回——已展开的文件夹返回 null（请求就地折叠），否则到父节点，"显示更多"行到父节点。
- `MindMapTree.FirstNewlyShownChild(MindMapNode folder, bool folders)`：按 `folder.Children` 的顺序数文件夹（或文件），返回第 `FolderCap + 1` 个（或 `FileCap + 1` 个）；不足时返回 null。

- [ ] **步骤 4：页面与画布**

- `WebViewMessages.cs` 加 `internal sealed record FocusMessage(string Type, int Id);`，并在 `WebViewMessageContext` 上加 `[JsonSerializable(typeof(FocusMessage))]`。
- 字段 `private MindMapNode? focusedMore;`。`StartSessionCore` 里换树时清空它；`RenderMapCore` 开头若 `focusedMore` 的 `Index < 0` 也清空。`BuildNode` 填 `Focused = node == focusedMore`。
- `IsMapDirectionKey`：当前节点是 `focusedMore ?? GetSelectedNode(tree)`；没有当前节点时用 `GetUnselectedTarget`。
- `GetUnselectedTarget`：上下键和 Home 到第一个非根节点，End 到最后一个非根节点（都不再排除"显示更多"行）。
- `NavigateAsync`：当前节点取 `focusedMore ?? GetSelectedNode(tree)`；`Move` 带 `growth` 与 `leftBranches`（`Both` 时传 `branchSides.Of(tree)`，其他方向传 null）。`Move` 返回 null 时：焦点在"显示更多"行且是进入键 → 键盘展开（`ShowAllFolders` / `ShowAllFiles`，再选 `FirstNewlyShownChild`、清空 `focusedMore`、滚到它）；进入键加折叠的文件夹 → `ToggleNodeAsync` 就地展开；返回键加已展开的文件夹 → `tree.Toggle` 就地折叠；之后让视图获得键盘焦点。走到根时除 Home 外保持选择不变。走到普通节点时选中并滚动到它。走到"显示更多"行时：清空选择，记 `focusedMore`，发 `FocusMessage("focus", node.Index)`，发 `ScrollToNodeMessage("scrollToNode", node.Index)`，让视图获得键盘焦点。
- `OnSelectionChanged`：基类调用之后，若 `focusedMore` 非空则清空并发 `FocusMessage("focus", -1)`。
- 鼠标点"显示更多"行（`OnMore` → `ShowMore`）行为不变：只展开，不改选择和焦点。
- `map.js` 宿主消息处理加 `case 'focus'`：把每个节点的 `focused` 设为 `node.id === message.id`，然后 `draw()` 与 `buildMirror(true)`。

- [ ] **步骤 5：运行测试验证通过，再构建**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj -p:Configuration=Debug -p:Platform=x64`
预期：`MindMapNavigationTests`、`MindMapTreeTests` 全部通过。
运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 6：Commit**

```bash
git add src/Files.App/Helpers/MindMap/MindMapNavigation.cs src/Files.App/Helpers/MindMap/MindMapTree.cs src/Files.App/Views/Layouts/WebViewMessages.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/Assets/MindMapWeb/map.js tests/Files.App.UnitTests/MindMap/MindMapNavigationTests.cs tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs
git commit -m "Let the arrow keys follow the direction of the mind map"
```

---

### 任务 6：滚动与定位到根

**文件：**

- 修改：`src/Files.App/Views/Layouts/WebViewMessages.cs`（`ScrollToNodeMessage` :92）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`ScrollItemIntoView` :290-294、`ScrollToTop` :296-297、`ScrollToRoot` :1174、`OnWebMessageCore` 的 `ready` 分支 :336-338）
- 修改：`src/Files.App/Assets/MindMapWeb/map.js`（`scrollToNode` :614-626、宿主消息处理 :865-867）

- [ ] **步骤 1：消息与画布**

- `ScrollToNodeMessage` 改为 `internal sealed record ScrollToNodeMessage(string Type, int Id, bool Center = false);`
- `map.js`：`scrollToNode(id, center)` 在 `center` 为真时把节点中心放到视图中心（`x = node.x + node.w / 2 - w / 2`，`y = node.y + node.h / 2 - h / 2`，其中 `w`、`h` 是视图在地图坐标里的宽高），再走 `scrollTo`（它会 `clampView`）；为假时保持现在的最小滚动。宿主消息处理传 `message.center`。

- [ ] **步骤 2：页面按方向定位**

- 新增 `private void LocateRoot()`：`sentLayout` 为 null 时什么都不做；`MindMapDirection` 为 `Right` 发 `ScrollToMessage("scrollTo", 0, 0)`；`Left` 发 `ScrollToMessage("scrollTo", sentLayout.Width, 0)`（页面脚本的 `clampView` 收到右上角）；`Both` 发 `ScrollToNodeMessage("scrollToNode", Tree.Root.Index, Center: true)`。
- `ScrollToRoot()` 与 `ScrollToTop()` 都改为调 `LocateRoot()`。
- `ScrollItemIntoView` 不变（最小滚动，不带 `Center`）。
- 视图没就绪时：`LocateRoot()` 记 `locateRootPending = true` 并返回；`OnWebMessageCore` 的 `ready` 分支在 `RenderMap()` 之后清标志并补发一次。

- [ ] **步骤 3：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 4：Commit**

```bash
git add src/Files.App/Views/Layouts/WebViewMessages.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/Assets/MindMapWeb/map.js
git commit -m "Bring the root of the mind map into view in every direction"
```

---

### 任务 7：工具栏与字符串

**文件：**

- 修改：`src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs`（`IsMindMapLayout` :120、`FolderSettings_PropertyChanged` :1593-1620、`UserSettingsService_OnSettingChangedEvent` :436-463）
- 修改：`src/Files.App/UserControls/Toolbar.xaml`（`MindMapStructureButton` 之后 :208）
- 修改：`src/Files.App/UserControls/Toolbar.xaml.cs`（`MindMapStructureItem_Click` 之后 :823）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`（`LayoutSettingsChanged` :803-812）
- 修改：`src/Files.App/Strings/en-US/Resources.resw`（:6115 之后）、`src/Files.App/Strings/zh-Hans/Resources.resw`（:5987 之后）

- [ ] **步骤 1：ViewModel 属性**

`NavigationToolbarViewModel`：

```csharp
public bool IsMindMapDirectionEnabled
	=> IsMindMapLayout && UserSettingsService.LayoutSettingsService.MindMapStructure is MindMapStructure.MindMap;
```

在 `FolderSettings_PropertyChanged` 的 `LayoutMode` 分支里 `OnPropertyChanged(nameof(IsMindMapDirectionEnabled))`；在 `UserSettingsService_OnSettingChangedEvent` 里加 `case nameof(UserSettingsService.LayoutSettingsService.MindMapStructure)` 分支，同样通知。

- [ ] **步骤 2：工具栏按钮与字符串**

`Toolbar.xaml` 在 `MindMapStructureButton` 之后加 `MindMapDirectionButton`：写法与 `MindMapStructureButton` 相同（`AppBarButton`，`Style="{StaticResource ToolBarAppBarButtonFlyoutStyle}"`，`MenuFlyout Opening="MindMapDirectionMenu_Opening"`），加 `IsEnabled="{x:Bind ViewModel.IsMindMapDirectionEnabled, Mode=OneWay}"`；三个 `RadioMenuFlyoutItem`，`GroupName="MindMapDirection"`，`Click="MindMapDirectionItem_Click"`，`Tag` 分别是 `Right`、`Left`、`Both`，`Text` 用 `MindMapDirectionRight` / `MindMapDirectionLeft` / `MindMapDirectionBoth`。图标字形由实现者选一个现有的（规格第 8 节）。

`Toolbar.xaml.cs`：

```csharp
private void MindMapDirectionMenu_Opening(object sender, object e)
	=> CheckMenuItems(sender, UserSettingsService.LayoutSettingsService.MindMapDirection.ToString());

private void MindMapDirectionItem_Click(object sender, RoutedEventArgs e)
{
	if (sender is RadioMenuFlyoutItem { Tag: string tag } && Enum.TryParse<MindMapGrowthDirection>(tag, out var direction))
		UserSettingsService.LayoutSettingsService.MindMapDirection = direction;
}
```

字符串（写在现有 `MindMapStructure*` 之后）：`MindMapDirection`（Direction / 方向）、`MindMapDirectionRight`（Right / 向右）、`MindMapDirectionLeft`（Left / 向左）、`MindMapDirectionBoth`（Both sides / 两侧）。

- [ ] **步骤 3：页面跟随设置**

`LayoutSettingsChanged`：`MindMapDirection` 变化时 `RenderMap()` 再 `LocateRoot()`（任务 6 已加；先确认它在）。

- [ ] **步骤 4：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 5：Commit**

```bash
git add src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs src/Files.App/UserControls/Toolbar.xaml src/Files.App/UserControls/Toolbar.xaml.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/Strings/en-US/Resources.resw src/Files.App/Strings/zh-Hans/Resources.resw
git commit -m "Add the direction menu of the mind map"
```

---

### 任务 8：虚拟机验证与打包

**文件：** 无代码改动。

- [ ] **步骤 1：构建**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无错误输出。

- [ ] **步骤 2：在虚拟机里跑冒烟清单**

宿主机不得启动被测应用；在客户机交互会话里逐条确认（规格第 9 节）：

1. 向右：与改动前完全一样；默认方向是向右，重启后仍是。
2. 向左：根在右，子项在左，连线从父节点左边缘到子节点右边缘；总宽和总高与向右相同。
3. 两侧：根水平位于左右两侧之间、垂直位于整体正中；左分支的节点全在根左边，右分支的节点全在右边；展开、折叠、重新列出根以下的文件夹、「全部折叠」、调整行数上限、搜索揭示、根的"显示更多"行展开都不换边；根的子项增删后重算。
4. 手柄：向左时在卡片左边，两侧时根左右各一个；点击判定和 SVG 导出与画法一致。
5. 键盘：向左模式左键进入分支、右键返回；两侧模式按所在侧；方向键能停在"显示更多"行，进入键展开后选中第一个新项目；"显示更多"行从不出现在选择里。
6. 滚动：向右时"定位到根"回到 (0, 0)；向左时回到地图右上角；两侧时把根放到视图正中；切换方向后根可见；第一次打开"向左"或"两侧"时根可见。
7. 非"思维导图"结构下方向按钮置灰；其他四种结构的布局、手柄、键盘、导出与改动前一致。
8. Markdown 导出不变；SVG、PNG 与图上一致。

- [ ] **步骤 3：打包**

先确认工作区已提交，再运行 `.github/scripts/Build-Internal.ps1`（需要签名 MSIX 时不加 `-PortableOnly`）。脚本会跑全量单元测试，失败即中止。记录输出目录与产物路径。

- [ ] **步骤 4：用打包产物复验**

在虚拟机里用打包后的构建重跑清单第 1、3、5、6 条。
---

## 执行后记（2026-12-20）

分支 `mind-map-direction`（包含 AI 译文与摘要分支的合并），最终提交 `e1fded318`，全套单元测试 885 项通过，便携包在 `artifacts\internal\4.4.1.2-direction-verify\portable\`。实现与上面计划的偏离，以实际代码为准；规格的修订写在规格文件末尾的"执行期修订"里：

- **初始加载完成时按行数再分一次**（计划没有，待维护者确认）：`MindMapBranchSides.Rebalance(tree)`，页面在会话第一轮层级加载的完成点调用。
- **两侧模式下显示的分支全在右时仍走两侧公式**（任务 2 的"数量相符但全为 false 按向右处理"作废）：根垂直居中。
- **手柄**：有左边缘手柄的节点不画右边缘手柄（两侧的根除外）；只有左手柄的节点不为右手柄留 22 像素；根的左手柄只在至少一个分支在左时才画；重命名框宽度按名称区算。
- **键盘**：计划里两条断言写反了，按规格规则实现；`NavigateAsync` 直接用 `branchSides.Of(tree)`；"有效方向"收成一个只读属性 `EffectiveGrowth`。
- **滚动**：`StartSession(showRoot: true)` 让首次打开有定位请求；根锚定 `MapMessage.AnchorRoot`；页面脚本每次发 `ready` 都定位到根；非"思维导图"结构下方向变化不定位。
- **测试**：补了"其他四种结构忽略方向参数"、左侧分支嵌套节点的键盘、`[false, false]` 的两侧布局。

虚拟机清单在第 8 任务之外加验：两侧模式下只有 20 个文件的文件夹；慢盘上初始加载完成时的换边；向左或两侧首次打开以及页面重载后根是否可见；键盘停在"显示更多"行后点空白处；带左边缘手柄的卡片上重命名。