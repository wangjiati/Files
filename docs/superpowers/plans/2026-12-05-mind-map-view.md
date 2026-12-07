# 思维导图视图（Mind Map View）实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）或 executing-plans 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法来跟踪进度。

**目标：** 在 Files 里新增一种布局模式“思维导图”：把当前文件夹下的目录树画成从左往右的图，文件夹是节点、文件是子节点，默认画 4 层（可设 1 到 16），并完整保留现有视图的选中、右键菜单、预览和命令。

**架构：** 节点是同一个 `ListView` 里的行，由一个非虚拟化的自定义面板 `MindMapPanel` 按布局结果摆放，所以选中、右键菜单、预览和命令全部沿用现有机制。树的展开状态和布局数学是纯逻辑，放在 `Helpers/MindMap/` 下并带单元测试。子文件夹按层枚举，复用 `ShellViewModel` 现成的枚举方法，过期结果靠代数计数丢弃。工具做成 `[GeneratedRichCommand]` 动作，设置存进 `ILayoutSettingsService`。

**技术栈：** C# / .NET 10、WinUI 3、CommunityToolkit.Mvvm、MSTest。

**规格：** `docs/superpowers/specs/2026-12-05-mind-map-view-design.md`（1:1 原型：`docs/prototypes/mind-map-view/index.html`）

## 全局约束

- 遵循 `.editorconfig`；文本文件保持 CRLF；每个新 `.cs` 文件带同目录相邻文件的版权头；注释简洁、不重述代码。
- 命名空间沿用现状：`Helpers/MindMap/` 下用 `Files.App.Helpers`，页面与面板用 `Files.App.Views.Layouts`，动作用 `Files.App.Actions`。
- 禁止新增 `DllImport` / `ComImport`。枚举沿用 `ShellViewModel` 现有的调用路径。
- 不得在 `ContainerContentChanging`、`PrepareContainerForItemOverride`、布局回调里发起跨进程调用（`AGENTS.md` 的 “WinUI callers must leave protected callbacks before calling COM”）。容器回调只读页面预先算好的快照。
- 数值照抄规格：层级上限 16；默认显示层级 4，范围 1 到 16；每个文件夹默认先画 8 个文件；缩放 5 档 75%、90%、100%、115%、130%，默认 100%；`FolderLayoutModes.MindMapView = 6` 必须排在 `Adaptive = 5` 之后。
- 用户可见文案一律走资源：新键加入 `src/Files.App/Strings/en-US/Resources.resw`，并同步补 `zh-Hans`；XAML 里用 `helpers:ResourceString`。
- 新布局图标要有 16 像素和 28 像素两份样式，键名 `App.ThemedIcons.IconLayout.MindMap`。
- 禁止在宿主机上启动应用、做 UI 自动化、截图或录屏。界面任务的验证是“构建通过”，最终由任务 9 打包后在虚拟机里冒烟。
- 构建：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`，在 VS DevShell 内执行，不并行构建。改到 `Files.App.Controls` 时先构建 `src/Files.App.Controls/Files.App.Controls.csproj`。
- 测试：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~<测试类名>" -v:quiet`。本机 MTP IPC 命名管道被机器级策略阻断（`UnauthorizedAccessException`）：本地跑不动时按 `AGENTS.md` 的备注换机或用独立宿主执行，并如实报告。
- 在特性分支上工作，不在 `main` 上直接提交。每个任务结束 commit；提交前执行 `git status --short` 和 `git diff --check`；只暂存属于本任务的文件；不改与任务无关的文件，不顺手重构。

## 取舍与假设

**只做够用的。** 规格里原型有、第一版不做（聚焦当前分支、显示项目数、Markdown 以外的导出格式、点缩放百分比回到 100%、读不了的文件夹重试），本计划都不实现。两处有意从简，是已经定下的取舍，不是遗漏：

- 读不了的文件夹按空文件夹显示。`ShellViewModel.ListFolderItemsAsync` 只把 `private` 改成 `internal`，不改它的返回值和错误处理。
- 当前文件夹的内容变化后整张图重新加载，不做增量合并。

**规格第 9 节的四个问题还没有得到答复。** 本计划按下面的默认值编写；任何一个被推翻，受影响的任务要同步修改。

| 问题 | 默认值 | 影响的任务 |
| --- | --- | --- |
| Q1 进入子文件夹后是否保持思维导图 | 保持：图里发起的导航带上临时的布局覆盖 | 7 |
| Q2 根节点位置 | 靠顶 | 2、5 |
| Q3 每个文件夹最多先画几个文件 | 8 | 1 |
| Q4 缩放档数 | 5 档 | 2、4 |

**计划另外加入三个决定**（规格只提出了“控制可见节点数”的目标）：

- 每一层最多自动加载前 200 个文件夹，其余保留为边界节点，由用户点手柄展开。
- 自动加载不进入重解析点文件夹（目录联接、符号链接）和快捷方式，只能手动展开，同样受 16 层上限约束。
- 重新绘制时保留仍然可见的节点的选中状态。

**按独立审阅的意见定下、并已写回规格书的三条：**

- 从图里进入子文件夹，用 `NavigationArguments.ViewOverrides` 里的临时布局覆盖保持思维导图；后退和前进会重放它。
- 根节点不参与选中，也不出项目菜单。
- 所有层级统一使用当前文件夹的排序设置。

## 审查重点（Review Focus）

1. **扇出过大**：某一层有几千个文件夹。只自动加载前 200 个（按可见顺序）。任务 1 的 `GetFoldersToLoad_SkipsUnsuitableFolders_AndCapsAtTwoHundred`。
2. **重解析点成环**：目录联接指回上级。自动加载不进入重解析点和快捷方式。任务 1 的同一个测试。
3. **加载途中快速切换目录**：上一层还没画完就切换文件夹或布局，旧结果不得画到新图上。任务 6 用代数计数实现，由任务 9 的冒烟第 5 项验证。
4. **文件名里的特殊字符和非 ASCII 名称**：搜索不区分大小写。任务 1 的 `FindAll_...`；导出的 Markdown 在任务 9 的冒烟第 11 项里用中文文件名验证。
5. **层数与文件数的边界**：显示层级 1 和 16、恰好 8 个和 9 个文件、第 16 层的文件夹。任务 1 的 `FileCap_...`、`NodesAtLevelSixteen_NeverExpand`、`CollapseDeeperThan_...`，任务 2 的 `Arrange_HeightCountsOnlyLeaves_WithAtLeastOneRow`。

---

## 文件结构

**创建**

| 文件 | 职责 |
| --- | --- |
| `src/Files.App/Helpers/MindMap/MindMapNode.cs` | 节点：包一个 `ListedItem`，带层级、父节点、加载与展开状态 |
| `src/Files.App/Helpers/MindMap/MindMapTree.cs` | 树：挂接子项、可见顺序（先序）、文件数上限、折叠与展开、搜索 |
| `src/Files.App/Helpers/MindMap/MindMapZoom.cs` | 缩放档位枚举，以及每一档的度量 |
| `src/Files.App/Helpers/MindMap/MindMapLayout.cs` | 布局数学：每层一列、叶子逐行、父节点居中、连线端点、画布尺寸 |
| `src/Files.App/Helpers/MindMap/MindMapNavigation.cs` | 纯逻辑：按方向键之后哪个节点该获得焦点 |
| `src/Files.App/Helpers/MindMap/MindMapExporter.cs` | 导出 Markdown |
| `src/Files.App/Views/Layouts/MindMapPanel.cs` | 自定义面板：量行宽、算列、按布局结果摆放，给每个容器下发连线和节点状态 |
| `src/Files.App/Views/Layouts/MindMapLayoutPage.xaml` 和 `.xaml.cs` | 页面：`ListView`、节点模板、加载编排、交互 |
| `src/Files.App/Actions/Display/LayoutMindMapAction.cs` | 切换到思维导图的命令 |
| `src/Files.App/Actions/Display/MindMapAction.cs` | 工具命令：折叠全部、展开全部、回到根节点、导出 |
| `tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs` | 树与节点的测试 |
| `tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs` | 布局与缩放的测试 |
| `tests/Files.App.UnitTests/MindMap/MindMapNavigationTests.cs` | 方向键移动规则的测试 |
| `tests/Files.App.UnitTests/MindMap/MindMapExporterTests.cs` | 导出的测试 |
| `tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs` | 设置的默认值与钳制 |

**改造**

| 文件 | 变更 |
| --- | --- |
| `src/Files.App/Data/Enums/FolderLayoutModes.cs` | 追加 `MindMapView = 6` |
| `src/Files.App/Data/Contexts/DisplayPage/LayoutTypes.cs` | 追加 `MindMap` |
| `src/Files.App/Data/Contexts/DisplayPage/DisplayPageContext.cs` | 两个枚举的映射 |
| `src/Files.App/Helpers/Layout/LayoutPreferencesManager.cs` | `ToggleLayoutModeMindMap`；布局到页面类型的映射 |
| `src/Files.App/Helpers/Layout/LayoutSizeKindHelper.cs` | 思维导图的图标尺寸 |
| `src/Files.App/Utils/Storage/Filtering/DirectoryFilterAddress.cs` | 视图地址的布局标记 `mindmap` |
| `src/Files.App/Actions/Display/LayoutAction.cs` | 缩小、放大两个命令在思维导图下改为调缩放 |
| `src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs` | `IsMindMapLayout`、`MindMapZoomPercent`、`LayoutThemedIcon` |
| `src/Files.App.Controls/ThemedIcon/Styles/Icons.SizeLayout.xaml` 和 `Icons.SizeLayout28.xaml` | 思维导图图标 |
| `src/Files.App/UserControls/Toolbar.xaml` 和 `.xaml.cs` | “布局”面板的单选块、显示层级滑块、分支配色开关；思维导图工具组和搜索框 |
| `src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs` | 背景菜单“布局”子菜单加一项 |
| `src/Files.App/Views/Settings/LayoutPage.xaml` | 默认布局下拉框加一项 |
| `src/Files.App/Data/Contracts/ILayoutSettingsService.cs` 和 `src/Files.App/Services/Settings/LayoutSettingsService.cs` | 显示层级、缩放、分支配色 |
| `src/Files.App/ViewModels/ShellViewModel.cs` | `ListFolderItemsAsync` 改为 internal |
| `src/Files.App/Strings/en-US/Resources.resw` 和 `src/Files.App/Strings/zh-Hans/Resources.resw` | 新文案 |
| `tests/Files.App.UnitTests/Filtering/DirectoryFilterAddressTests.cs` | `mindmap` 布局标记的往返测试 |

---

## 任务 1：树与节点

**文件：**
- 创建：`src/Files.App/Helpers/MindMap/MindMapNode.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapTree.cs`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs`

**接口（后续任务依赖）：**

```csharp
namespace Files.App.Helpers;

public sealed class MindMapNode
{
	public MindMapNode(ListedItem item, int level, MindMapNode? parent);   // 由 MindMapTree 创建
	public ListedItem Item { get; }
	public int Level { get; }                     // 根为 1
	public MindMapNode? Parent { get; }
	public IReadOnlyList<MindMapNode>? Children { get; internal set; }    // 加载前为 null
	public bool IsLoaded { get; internal set; }
	public bool IsLoading { get; internal set; }
	public bool IsExpanded { get; internal set; }
	public bool ShowAllFiles { get; internal set; }
	public int FolderCount { get; internal set; }
	public int FileCount { get; internal set; }
	public int HiddenFileCount { get; internal set; }
	public int Index { get; internal set; }      // 在 Visible 里的位置；不可见为 -1
	public string Name => Item.ItemNameRaw ?? string.Empty;
	public string Path => Item.ItemPath ?? string.Empty;
	public bool IsFolder => Item.IsFolder;
	public bool IsVisible => Index >= 0;
	public bool CanExpand => IsFolder && Level < MindMapTree.MaxLevel;
	public bool IsExpandable { get; }            // 规则见步骤 3
	public bool IsRealDirectory { get; }         // 文件夹，且既不是重解析点也不是 ShortcutItem
}

public sealed class MindMapTree
{
	public const int MaxLevel = 16;
	public const int DefaultInitialDepth = 4;
	public const int DefaultFileCap = 8;
	public const int MaxAutoLoadPerLevel = 200;

	public MindMapTree(ListedItem rootItem, int fileCap = DefaultFileCap);
	public MindMapNode Root { get; }              // 构造后 IsExpanded 为 true，始终展开
	public IReadOnlyList<MindMapNode> Visible { get; }
	public int FileCap { get; }

	// 改动状态的每个方法在返回前都会调用 Refresh
	public void BeginLoad(MindMapNode folder);
	public void SetChildren(MindMapNode folder, IReadOnlyList<ListedItem> items);
	public IReadOnlyList<MindMapNode> GetShownChildren(MindMapNode node);
	public IReadOnlyList<MindMapNode> GetFoldersToLoad(int level);
	public void Refresh();
	public void ExpandLoadedFolders(int level);
	public void ExpandAfterLoad(MindMapNode folder);   // 有子项且 CanExpand 才展开
	public bool Toggle(MindMapNode node);        // 只用于已加载的节点；返回调用后是否展开
	public void ShowAllFiles(MindMapNode node);
	public void CollapseAll();
	public bool CollapseDeeperThan(int depth);   // 折叠层级不小于 depth 的已加载文件夹，根除外；返回是否有变化
	public IReadOnlyList<MindMapNode> FindAll(string? query);
	public bool Reveal(IEnumerable<MindMapNode> nodes);
	public int GetBranchIndex(MindMapNode node); // 所在的一级分支在 Root.Children 里的下标；根为 0
	public MindMapNode? Find(ListedItem item);   // 按 Item 的引用查找已加载的节点
}
```

- [ ] **步骤 1：编写失败的测试**

测试文件带版权头，`namespace Files.App.UnitTests.MindMap`。三个辅助方法，后面几个任务的测试也要用：

```csharp
private static ListedItem Folder(string path, FileAttributes attributes = FileAttributes.Directory) => new(null)
{
	ItemPath = path,
	ItemNameRaw = Path.GetFileName(path),
	PrimaryItemAttribute = StorageItemTypes.Folder,
	ItemType = "Folder",
	ItemFileAttributes = attributes,
};

private static ListedItem File(string path) => new(null)
{
	ItemPath = path,
	ItemNameRaw = Path.GetFileName(path),
	PrimaryItemAttribute = StorageItemTypes.File,
	ItemType = "File",
};

// Root → A（文件夹）、b（文件）；A → a1、a2
private static MindMapTree ThreeLevelTree()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	tree.SetChildren(tree.Root, [Folder(@"C:\Root\A"), File(@"C:\Root\b")]);
	tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\A\a1"), File(@"C:\Root\A\a2")]);
	tree.ExpandLoadedFolders(2);
	return tree;
}
```

```csharp
[TestMethod]
public void Visible_IsPreOrder_WithRootFirst()
{
	var tree = ThreeLevelTree();
	CollectionAssert.AreEqual(new[] { "Root", "A", "a1", "a2", "b" }, tree.Visible.Select(n => n.Name).ToArray());
	CollectionAssert.AreEqual(new[] { 1, 2, 3, 3, 2 }, tree.Visible.Select(n => n.Level).ToArray());
	Assert.AreEqual(0, tree.Root.Index);
	Assert.IsTrue(tree.Root.Children![1].IsVisible);

	// 按 Item 反查：容器回调、双击和键盘都靠它
	var a1 = tree.Root.Children[0].Children![0];
	Assert.AreSame(a1, tree.Find(a1.Item));
	Assert.IsNull(tree.Find(File(@"C:\Elsewhere\x.txt")));
}

[TestMethod]
public void FileCap_ShowsEightFilesAndCountsTheRest()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	// 文件夹与文件交错：文件夹全部显示，文件只显示前 8 个
	var items = new List<ListedItem> { Folder(@"C:\Root\Sub") };
	for (var i = 1; i <= 9; i++)
	{
		items.Add(File($@"C:\Root\f{i}.txt"));
		if (i == 4) items.Add(Folder(@"C:\Root\Zeta"));
	}
	tree.SetChildren(tree.Root, items);

	Assert.AreEqual(10, tree.GetShownChildren(tree.Root).Count);   // 2 个文件夹 + 8 个文件
	Assert.AreEqual(1, tree.Root.HiddenFileCount);
	Assert.IsFalse(tree.GetShownChildren(tree.Root).Any(n => n.Name == "f9.txt"));
	Assert.IsTrue(tree.GetShownChildren(tree.Root).Any(n => n.Name == "Zeta"));
}

[TestMethod]
public void FileCap_ExactlyEightFiles_HidesNothing()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	tree.SetChildren(tree.Root, Enumerable.Range(1, 8).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
	Assert.AreEqual(0, tree.Root.HiddenFileCount);
	Assert.AreEqual(8, tree.GetShownChildren(tree.Root).Count);
}

[TestMethod]
public void ShowAllFiles_ExposesWithheldFiles()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
	tree.ShowAllFiles(tree.Root);
	Assert.AreEqual(9, tree.GetShownChildren(tree.Root).Count);
	Assert.AreEqual(0, tree.Root.HiddenFileCount);
}

[TestMethod]
public void Toggle_OnCollapsedFolderWithWithheldFiles_ShowsAllFiles()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	tree.SetChildren(tree.Root, Enumerable.Range(1, 9).Select(i => File($@"C:\Root\f{i}.txt")).ToList());
	tree.Toggle(tree.Root);
	Assert.IsFalse(tree.Root.IsExpanded);
	tree.Toggle(tree.Root);
	Assert.IsTrue(tree.Root.IsExpanded);
	Assert.IsTrue(tree.Root.ShowAllFiles);
	Assert.AreEqual(9, tree.GetShownChildren(tree.Root).Count);
}

[TestMethod]
public void NodesAtLevelSixteen_NeverExpand()
{
	var tree = new MindMapTree(Folder(@"C:\L1"));
	var node = tree.Root;
	for (var level = 2; level <= MindMapTree.MaxLevel; level++)
	{
		tree.SetChildren(node, [Folder($@"C:\L{level}")]);
		node = node.Children![0];
	}

	Assert.AreEqual(MindMapTree.MaxLevel, node.Level);
	Assert.IsFalse(node.CanExpand);
	Assert.IsFalse(node.IsExpandable);

	// 即使有人把第 17 层的子项强行挂上去，第 16 层也不展开
	tree.SetChildren(node, [Folder(@"C:\L17")]);
	tree.ExpandAfterLoad(node);
	Assert.IsFalse(node.IsExpanded);
	Assert.IsFalse(tree.Toggle(node));
	Assert.IsFalse(node.IsExpandable);
	Assert.IsEmpty(tree.GetFoldersToLoad(MindMapTree.MaxLevel));
}

[TestMethod]
public void ExpandAfterLoad_ExpandsFolderWithChildren_ButNotAnEmptyOne()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	tree.SetChildren(tree.Root, [Folder(@"C:\Root\HasKids"), Folder(@"C:\Root\Empty")]);
	tree.SetChildren(tree.Root.Children![0], [File(@"C:\Root\HasKids\f.txt")]);
	tree.ExpandLoadedFolders(2);
	Assert.IsTrue(tree.Root.Children[0].IsExpanded);
	Assert.IsFalse(tree.Root.Children[1].IsExpanded);
	Assert.AreEqual(new[] { "Root", "HasKids", "f.txt", "Empty" }, tree.Visible.Select(n => n.Name).ToArray());
}

[TestMethod]
public void GetFoldersToLoad_SkipsUnsuitableFolders_AndCapsAtTwoHundred()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	var items = new List<ListedItem>
	{
		Folder(@"C:\Root\Junction", FileAttributes.Directory | FileAttributes.ReparsePoint),
		new ShortcutItem { ItemPath = @"C:\Root\link", ItemNameRaw = "link", PrimaryItemAttribute = StorageItemTypes.Folder, ItemType = "Folder" },
	};
	for (var i = 3; i <= 206; i++)
		items.Add(Folder($@"C:\Root\D{i:D3}"));
	tree.SetChildren(tree.Root, items);

	var toLoad = tree.GetFoldersToLoad(2);
	Assert.AreEqual(MindMapTree.MaxAutoLoadPerLevel, toLoad.Count);
	Assert.AreEqual("D003", toLoad[0].Name);
	Assert.AreEqual("D202", toLoad[^1].Name);
	Assert.IsFalse(toLoad.Any(n => !n.IsRealDirectory));
}

[TestMethod]
public void CollapseAll_KeepsOnlyRootExpanded_AndClearsShowAllFiles()
{
	var tree = ThreeLevelTree();
	tree.Root.ShowAllFiles = true;
	tree.CollapseAll();
	Assert.IsTrue(tree.Root.IsExpanded);
	Assert.IsFalse(tree.Root.Children![0].IsExpanded);
	Assert.IsFalse(tree.Root.ShowAllFiles);
	Assert.AreEqual(new[] { "Root", "A", "b" }, tree.Visible.Select(n => n.Name).ToArray());
}

[TestMethod]
public void FindAll_IsCaseInsensitiveSubstring_OverLoadedNodesIncludingCollapsed()
{
	var tree = ThreeLevelTree();
	tree.CollapseAll();
	Assert.AreEqual(new[] { "a2" }, tree.FindAll("  A2 ").Select(n => n.Name).ToArray());
	Assert.AreEqual(new[] { "A", "a1", "a2" }, tree.FindAll("a").Select(n => n.Name).ToArray());
	Assert.IsEmpty(tree.FindAll("   "));
	Assert.IsEmpty(tree.FindAll(null));
}

[TestMethod]
public void Reveal_ExpandsCollapsedAncestors_AndReportsWhetherAnythingChanged()
{
	var tree = ThreeLevelTree();
	tree.CollapseAll();
	var a1 = tree.Root.Children![0].Children![0];
	Assert.IsTrue(tree.Reveal([a1]));
	Assert.IsTrue(a1.IsVisible);
	Assert.IsFalse(tree.Reveal([a1]));
}

[TestMethod]
public void GetBranchIndex_FollowsTheTopLevelBranch_AndRootIsZero()
{
	var tree = ThreeLevelTree();
	Assert.AreEqual(0, tree.GetBranchIndex(tree.Root));
	Assert.AreEqual(0, tree.GetBranchIndex(tree.Root.Children![0].Children![1]));
	Assert.AreEqual(1, tree.GetBranchIndex(tree.Root.Children[1]));
}

[TestMethod]
public void IsExpandable_FalseForFilesAndEmptyFolders()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	tree.SetChildren(tree.Root, [Folder(@"C:\Root\Empty"), File(@"C:\Root\f.txt")]);
	Assert.IsFalse(tree.Root.Children![0].IsExpandable);
	Assert.IsFalse(tree.Root.Children[1].IsExpandable);
	Assert.IsTrue(tree.Root.IsExpandable);
}

[TestMethod]
public void CollapseDeeperThan_CollapsesLoadedFoldersAtOrBelowTheDepth_ExceptRoot()
{
	var tree = ThreeLevelTree();
	Assert.IsTrue(tree.CollapseDeeperThan(2));
	Assert.AreEqual(new[] { "Root", "A", "b" }, tree.Visible.Select(n => n.Name).ToArray());
	Assert.IsFalse(tree.CollapseDeeperThan(2));
	Assert.IsTrue(tree.Root.IsExpanded);

	// 显示层级设为 1：只剩根
	Assert.IsTrue(tree.CollapseDeeperThan(1));
	Assert.AreEqual(new[] { "Root" }, tree.Visible.Select(n => n.Name).ToArray());
	Assert.IsTrue(tree.Root.IsExpanded);
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapTreeTests" -v:quiet`
预期：编译失败，报 `MindMapTree`、`MindMapNode` 未定义。

- [ ] **步骤 3：实现 `MindMapNode` 和 `MindMapTree`**

- `IsExpandable`：文件为 false；未加载的文件夹为 `Level < MaxLevel`；已加载但 `HiddenFileCount > 0` 且未 `ShowAllFiles` 为 true；其余为 `Children.Count > 0 && CanExpand`。
- `IsRealDirectory`：`IsFolder`，且 `Item` 不是 `ShortcutItem`，且 `Item.ItemFileAttributes` 没有重解析点标志。
- `SetChildren`：按 `items` 的顺序建子节点，`Level = folder.Level + 1`；设 `Children`、`FolderCount`、`FileCount`、`IsLoaded = true`、`IsLoading = false`。不自动展开。
- `GetShownChildren`：仅当节点是已加载、已展开、有子项的文件夹时返回子项，否则返回空。`FileCap <= 0` 或 `ShowAllFiles` 或 `FileCount <= FileCap` 时返回全部；否则按顺序保留全部文件夹和前 `FileCap` 个文件。
- `Refresh`：从根先序遍历得到 `Visible` 并写入 `Index`；重建 `Find` 用的查找表（按 `Item` 的引用比较）；对已加载的文件夹计算 `HiddenFileCount`（`FileCap > 0` 且未 `ShowAllFiles` 且 `FileCount > FileCap` 时为 `FileCount - FileCap`，否则为 0）。
- `GetFoldersToLoad(level)`：`Visible` 中 `Level == level`、`CanExpand`、`IsRealDirectory`、未加载、未在加载的文件夹，取前 `MaxAutoLoadPerLevel` 个。
- `ExpandAfterLoad`：`IsExpanded = CanExpand && Children.Count > 0`。
- `Toggle`：`CanExpand` 为 false 时什么都不做并返回 false；否则若 `HiddenFileCount > 0` 且当前未展开，先把 `ShowAllFiles` 置 true，然后 `IsExpanded = !IsExpanded && Children.Count > 0`。
- `CollapseAll`：除根以外全部折叠，所有节点的 `ShowAllFiles` 清掉。
- `CollapseDeeperThan(depth)`：把 `Level >= depth` 的已加载文件夹全部折叠，根除外。
- `FindAll`：查询去空白后为空则返回空；否则对全部已加载节点（含折叠的）按 `Name` 做不区分大小写的子串匹配，`string.Contains(value, StringComparison.OrdinalIgnoreCase)`，结果为先序。
- `Reveal`：把给定节点的所有已折叠的上级展开；返回是否动过。
- `GetBranchIndex`：沿 `Parent` 上溯到根的直接子节点，返回它在 `Root.Children` 里的下标；节点是根时返回 0。

- [ ] **步骤 4：运行测试验证通过**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapTreeTests" -v:quiet`
预期：14 项全部通过。

- [ ] **步骤 5：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Helpers/MindMap/MindMapNode.cs src/Files.App/Helpers/MindMap/MindMapTree.cs tests/Files.App.UnitTests/MindMap/MindMapTreeTests.cs
git commit -m "Add the mind map tree model"
```

---

## 任务 2：缩放档位与布局

**文件：**
- 创建：`src/Files.App/Helpers/MindMap/MindMapZoom.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapLayout.cs`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs`

**接口（后续任务依赖）：**

```csharp
namespace Files.App.Helpers;

public enum MindMapZoomLevel { Compact75 = 0, Small90 = 1, Normal100 = 2, Large115 = 3, Relaxed130 = 4 }

public sealed record MindMapZoomMetrics(
	int Percent, double RowHeight, double NodeHeight, double FontSize, double IconSize,
	double ColumnGap, double Padding, double MinColumnWidth, double MaxColumnWidth)
{
	public const MindMapZoomLevel DefaultLevel = MindMapZoomLevel.Normal100;
	public static MindMapZoomMetrics Get(MindMapZoomLevel level);
}

public sealed record MindMapNodeLayout(MindMapNode Node, MindMapNode? Parent, double X, double Y, double CenterY, double Width, double Height);

public sealed record MindMapEdge(MindMapNode Child, double X1, double Y1, double X2, double Y2);

// Nodes[i] 对应 tree.Visible[i]
public sealed record MindMapLayoutResult(IReadOnlyList<MindMapNodeLayout> Nodes, IReadOnlyList<MindMapEdge> Edges, double Width, double Height, int LeafCount);

public static class MindMapLayout
{
	public static MindMapLayoutResult Arrange(MindMapTree tree, Func<MindMapNode, double> naturalWidth, MindMapZoomMetrics zoom, bool rootAtTop);
}
```

`MindMapZoomMetrics.Get` 返回的数值，每一档依次是：

| 档位 | Percent | RowHeight | NodeHeight | FontSize | IconSize | ColumnGap | Padding | MinColumnWidth | MaxColumnWidth |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Compact75 | 75 | 24 | 22 | 12 | 14 | 44 | 16 | 55 | 206 |
| Small90 | 90 | 28 | 25 | 13 | 15 | 50 | 20 | 59 | 223 |
| Normal100 | 100 | 32 | 28 | 14 | 16 | 56 | 24 | 64 | 240 |
| Large115 | 115 | 36 | 31 | 15 | 17 | 62 | 28 | 69 | 257 |
| Relaxed130 | 130 | 40 | 34 | 16 | 18 | 68 | 32 | 73 | 274 |

- [ ] **步骤 1：编写失败的测试**

`MindMapLayoutTests` 复用任务 1 的三个辅助方法（在自己的文件里再写一份）。

```csharp
private static MindMapZoomMetrics Zoom100 => MindMapZoomMetrics.Get(MindMapZoomLevel.Normal100);

[TestMethod]
[DataRow(MindMapZoomLevel.Compact75, 75, 24, 22, 12, 14, 44, 16, 55, 206)]
[DataRow(MindMapZoomLevel.Small90, 90, 28, 25, 13, 15, 50, 20, 59, 223)]
[DataRow(MindMapZoomLevel.Normal100, 100, 32, 28, 14, 16, 56, 24, 64, 240)]
[DataRow(MindMapZoomLevel.Large115, 115, 36, 31, 15, 17, 62, 28, 69, 257)]
[DataRow(MindMapZoomLevel.Relaxed130, 130, 40, 34, 16, 18, 68, 32, 73, 274)]
public void Get_ReturnsTheFiveSpecifiedSteps(MindMapZoomLevel level, int pct, double row, double nodeH, double font, double icon, double gap, double pad, double minCol, double maxCol)
{
	var z = MindMapZoomMetrics.Get(level);
	Assert.AreEqual(pct, z.Percent);
	Assert.AreEqual(row, z.RowHeight);
	Assert.AreEqual(nodeH, z.NodeHeight);
	Assert.AreEqual(font, z.FontSize);
	Assert.AreEqual(icon, z.IconSize);
	Assert.AreEqual(gap, z.ColumnGap);
	Assert.AreEqual(pad, z.Padding);
	Assert.AreEqual(minCol, z.MinColumnWidth);
	Assert.AreEqual(maxCol, z.MaxColumnWidth);
}

// 可见顺序：Root、A、a1、a2、b。叶子 a1、a2、b 依次占第 0、1、2 行
[TestMethod]
public void Arrange_LeavesTakeConsecutiveRows_AndParentCentersOnChildren()
{
	var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: false);
	var nodes = result.Nodes.ToDictionary(n => n.Node.Name);

	Assert.AreEqual(24, nodes["Root"].X);
	Assert.AreEqual(180, nodes["A"].X);
	Assert.AreEqual(180, nodes["b"].X);
	Assert.AreEqual(336, nodes["a1"].X);
	Assert.AreEqual(26, nodes["a1"].Y);
	Assert.AreEqual(58, nodes["a2"].Y);
	Assert.AreEqual(90, nodes["b"].Y);
	Assert.AreEqual(42, nodes["A"].Y);      // 居中于 a1（中线 40）和 a2（中线 72）
	Assert.AreEqual(66, nodes["Root"].Y);   // 居中于 A（中线 56）和 b（中线 104）
	Assert.AreEqual(100, nodes["A"].Width);
	Assert.AreEqual(28, nodes["A"].Height);
	Assert.AreEqual(460, result.Width);     // 336 + 100 + 24
	Assert.AreEqual(144, result.Height);    // 24 × 2 + 3 × 32
	Assert.AreEqual(3, result.LeafCount);
}

[TestMethod]
public void Arrange_RootAtTop_PutsRootOnFirstChildRow()
{
	var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: true);
	Assert.AreEqual(result.Nodes[1].Y, result.Nodes[0].Y);
	Assert.AreEqual(result.Nodes[1].CenterY, result.Nodes[0].CenterY);
}

[TestMethod]
public void Arrange_ClampsNodeWidths_AndNextColumnStartsAfterTheWidestNode()
{
	var result = MindMapLayout.Arrange(ThreeLevelTree(), n => n.Name == "A" ? 1000 : 10, Zoom100, rootAtTop: true);
	var nodes = result.Nodes.ToDictionary(n => n.Node.Name);
	Assert.AreEqual(240, nodes["A"].Width);   // MaxColumnWidth
	Assert.AreEqual(64, nodes["b"].Width);    // MinColumnWidth
	Assert.AreEqual(476, nodes["a1"].X);      // 180 + 240 + 56：第 3 列排在本层最宽的节点（A）之后
	Assert.AreEqual(64, nodes["a1"].Width);   // 10 向上钳到 64
}

[TestMethod]
public void Arrange_EdgesGoFromParentRightEdgeToChildLeftEdge()
{
	var result = MindMapLayout.Arrange(ThreeLevelTree(), _ => 100, Zoom100, rootAtTop: true);
	Assert.AreEqual(4, result.Edges.Count);   // 可见节点数减根
	var edge = result.Edges.Single(e => e.Child.Name == "a1");
	var a = result.Nodes.Single(n => n.Node.Name == "A");
	Assert.AreEqual(a.X + a.Width, edge.X1);
	Assert.AreEqual(a.CenterY, edge.Y1);
	Assert.AreEqual(result.Nodes.Single(n => n.Node.Name == "a1").X, edge.X2);
	Assert.AreEqual(result.Nodes.Single(n => n.Node.Name == "a1").CenterY, edge.Y2);
}

[TestMethod]
public void Arrange_HeightCountsOnlyLeaves_WithAtLeastOneRow()
{
	var tree = new MindMapTree(Folder(@"C:\Root"));
	var result = MindMapLayout.Arrange(tree, _ => 100, Zoom100, rootAtTop: true);
	Assert.AreEqual(80, result.Height);      // 24 × 2 + 1 × 32
	Assert.AreEqual(148, result.Width);      // 24 + 100 + 24
	Assert.AreEqual(1, result.LeafCount);
	Assert.IsEmpty(result.Edges);
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapLayoutTests" -v:quiet`
预期：编译失败，报 `MindMapLayout`、`MindMapZoomMetrics` 未定义。

- [ ] **步骤 3：实现 `MindMapZoomMetrics` 和 `MindMapLayout.Arrange`**

算法是从原型的布局引擎移植来的，数值必须与测试一致：

1. 每个可见节点的宽度：`naturalWidth` 四舍五入后，下限 40，再钳制到 `[MinColumnWidth, MaxColumnWidth]`。记下每一层的最宽值 `colMax[level]`。
2. 列的起点：第 1 层为 `Padding`；第 L 层（L 大于等于 2）为前一层的起点加 `colMax[L - 1]` 加 `ColumnGap`。
3. 先序遍历。没有可见子项的节点是叶子，按遍历顺序依次占一行：`CenterY = Padding + row × RowHeight + RowHeight / 2`。
4. 逆先序遍历（子节点先于父节点）。有可见子项的节点：`CenterY` 取第一个和最后一个可见子节点 `CenterY` 的平均值。所有节点 `Y = Round(CenterY - NodeHeight / 2)`。
5. `rootAtTop` 为 true 且根有可见子项时，根的 `CenterY` 改为第一个可见子节点的 `CenterY`，重算 `Y`。
6. `Width` 为最大的 `X + Width` 加 `Padding`；`Height` 为 `Padding × 2 + Max(1, 叶子数) × RowHeight`。
7. 每个父节点也在可见集合里的节点产生一条连线：从父节点的 `X + Width`、`CenterY` 到本节点的 `X`、`CenterY`。

- [ ] **步骤 4：运行测试验证通过**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapLayoutTests" -v:quiet`
预期：10 项全部通过（缩放表 5 项，布局 5 项）。

- [ ] **步骤 5：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Helpers/MindMap/MindMapZoom.cs src/Files.App/Helpers/MindMap/MindMapLayout.cs tests/Files.App.UnitTests/MindMap/MindMapLayoutTests.cs
git commit -m "Add the mind map layout math"
```

---

## 任务 3：注册布局模式

**文件：**
- 修改：`src/Files.App/Data/Enums/FolderLayoutModes.cs:36`
- 修改：`src/Files.App/Data/Contexts/DisplayPage/LayoutTypes.cs:14`
- 修改：`src/Files.App/Data/Contexts/DisplayPage/DisplayPageContext.cs:46`、`:250`
- 修改：`src/Files.App/Helpers/Layout/LayoutPreferencesManager.cs:381`
- 修改：`src/Files.App/Helpers/Layout/LayoutSizeKindHelper.cs:50`
- 修改：`src/Files.App/Utils/Storage/Filtering/DirectoryFilterAddress.cs:332`、`:547`
- 测试：`tests/Files.App.UnitTests/Filtering/DirectoryFilterAddressTests.cs`

- [ ] **步骤 1：编写失败的测试**

加在 `DirectoryFilterAddressTests` 里，紧跟 `RoundTrip_ViewOverrides`：

```csharp
[TestMethod]
public void RoundTrip_MindMapLayoutToken()
{
	Assert.AreEqual(6, (int)FolderLayoutModes.MindMapView);

	var view = new DirectoryViewOverrides { LayoutMode = FolderLayoutModes.MindMapView };
	var text = DirectoryAddressCodec.Format(@"C:\Work", DirectoryFilterSpec.Empty, view);
	StringAssert.Contains(text, "mindmap");

	Assert.IsTrue(DirectoryAddressCodec.TryParse(text, out var parsed, out var error), error.ToString());
	Assert.AreEqual(FolderLayoutModes.MindMapView, parsed.View.LayoutMode);
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~DirectoryFilterAddressTests" -v:quiet`
预期：编译失败，报 `MindMapView` 未定义。

- [ ] **步骤 3：实现**

- `FolderLayoutModes`：`Adaptive = 5` 后面加逗号，按同样的三行 `/// <summary>` 注释形式追加 `MindMapView = 6`。
- `LayoutTypes`：`Adaptive,` 之后追加 `MindMap,`。
- `DisplayPageContext.LayoutType` 的 setter：`Adaptive` 那个分支之后追加 `case LayoutTypes.MindMap: viewModel.ToggleLayoutModeMindMap(true); break;`。
- `DisplayPageContext.GetDisplayedLayoutType`：`_ => throw` 之前追加 `FolderLayoutModes.MindMapView => LayoutTypes.MindMap,`。漏掉这一条，切换到思维导图时会抛 `InvalidEnumArgumentException`。
- `LayoutPreferencesManager`：`ToggleLayoutModeGridView` 之后追加：

```csharp
public void ToggleLayoutModeMindMap(bool manuallySet)
{
	IsAdaptiveLayoutEnabled &= !manuallySet;

	// Mind Map View
	LayoutMode = FolderLayoutModes.MindMapView;

	LayoutModeChangeRequested?.Invoke(this, new LayoutModeEventArgs(FolderLayoutModes.MindMapView));
}
```

- `LayoutSizeKindHelper.GetIconSize`：`_ => 256` 之前追加 `FolderLayoutModes.MindMapView => Constants.ShellIconSizes.Small,`。
- `DirectoryFilterAddress.TryParseLayout`：`default` 之前追加 `case "mindmap":` 分支；`TryGetLayoutToken`：`default` 之前追加 `FolderLayoutModes.MindMapView => token = "mindmap"` 分支。写法照抄相邻分支。

`GetLayoutType` 里布局到页面类型的映射留到任务 6，因为那时页面类才存在。

- [ ] **步骤 4：运行测试验证通过**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~DirectoryFilterAddressTests" -v:quiet`
预期：全部通过，包括新加的一项。

- [ ] **步骤 5：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Data/Enums/FolderLayoutModes.cs src/Files.App/Data/Contexts/DisplayPage/LayoutTypes.cs src/Files.App/Data/Contexts/DisplayPage/DisplayPageContext.cs src/Files.App/Helpers/Layout/LayoutPreferencesManager.cs src/Files.App/Helpers/Layout/LayoutSizeKindHelper.cs src/Files.App/Utils/Storage/Filtering/DirectoryFilterAddress.cs tests/Files.App.UnitTests/Filtering/DirectoryFilterAddressTests.cs
git commit -m "Register the mind map layout mode"
```

---

## 任务 4：设置、切换命令、图标、文案和各个入口

做完这个任务，用户能在“布局”面板、右键菜单和设置页里选到“思维导图”，但选了之后显示的仍是详细信息视图，因为页面还不存在。

**文件：**
- 修改：`src/Files.App/Data/Contracts/ILayoutSettingsService.cs`（文件末尾）
- 修改：`src/Files.App/Services/Settings/LayoutSettingsService.cs`（文件末尾）
- 创建：`src/Files.App/Actions/Display/LayoutMindMapAction.cs`
- 修改：`src/Files.App/Actions/Display/LayoutAction.cs:272`、`:339`
- 修改：`src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs:119`、`:453-457`、`:1584`
- 修改：`src/Files.App.Controls/ThemedIcon/Styles/Icons.SizeLayout.xaml`、`Icons.SizeLayout28.xaml`
- 修改：`src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs:155`
- 修改：`src/Files.App/Views/Settings/LayoutPage.xaml:61`
- 修改：`src/Files.App/UserControls/Toolbar.xaml:431`、`:441`、`:774`、`:789-793`、`:850`
- 修改：`src/Files.App/Strings/en-US/Resources.resw`、`src/Files.App/Strings/zh-Hans/Resources.resw`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs`

**接口（后续任务依赖）：**

```csharp
// ILayoutSettingsService 追加
int MindMapInitialDepth { get; set; }               // 1 到 16，默认 4
MindMapZoomLevel MindMapZoomLevel { get; set; }     // 默认 Normal100
bool MindMapBranchColors { get; set; }              // 默认 false
```

- [ ] **步骤 1：编写失败的测试**

文件头和 `using` 照抄 `tests/Files.App.UnitTests/DateTimeFormatSettingsTests.cs:1-14`，再补上本任务用到的几个命名空间。

```csharp
namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapSettingsTests
	{
		private TemporaryDirectory _directory = null!;

		[TestInitialize]
		public void Initialize()
		{
			_directory = new TemporaryDirectory();
			AppRuntime.Initialize(DistributionKind.Portable, _directory.Path);
			Directory.CreateDirectory(AppRuntime.Current.SettingsDirectory);
		}

		[TestCleanup]
		public void Cleanup()
		{
			AppRuntime.Reset();
			_directory.Dispose();
		}

		private static ILayoutSettingsService LoadSettings()
			=> new LayoutSettingsService(new UserSettingsService().GetSharingContext());

		[TestMethod]
		public void MindMapInitialDepth_DefaultsToFour_AndIsClampedToOneThroughSixteen()
		{
			var settings = LoadSettings();
			Assert.AreEqual(4, settings.MindMapInitialDepth);

			settings.MindMapInitialDepth = 99;
			Assert.AreEqual(16, settings.MindMapInitialDepth);

			settings.MindMapInitialDepth = 0;
			Assert.AreEqual(1, settings.MindMapInitialDepth);

			settings.MindMapInitialDepth = 12;
			Assert.AreEqual(12, LoadSettings().MindMapInitialDepth);
		}

		[TestMethod]
		public void MindMapSettings_Defaults()
		{
			var settings = LoadSettings();
			Assert.AreEqual(MindMapZoomLevel.Normal100, settings.MindMapZoomLevel);
			Assert.IsFalse(settings.MindMapBranchColors);
		}
	}
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapSettingsTests" -v:quiet`
预期：编译失败，报 `MindMapInitialDepth` 未定义。

- [ ] **步骤 3：实现设置、命令和图标**

- `ILayoutSettingsService`：追加接口里列出的三个属性，每个前面带一行 `/// <summary>`，照该文件现有写法。
- `LayoutSettingsService`：枚举按 `long` 存取，和 `DefaultLayoutMode` 一样。数值在读取和写入时都钳制：

```csharp
public int MindMapInitialDepth
{
	get => Math.Clamp(Get(MindMapTree.DefaultInitialDepth), 1, MindMapTree.MaxLevel);
	set => Set(Math.Clamp(value, 1, MindMapTree.MaxLevel));
}

public MindMapZoomLevel MindMapZoomLevel
{
	get => (MindMapZoomLevel)Math.Clamp(Get((long)MindMapZoomMetrics.DefaultLevel), 0L, 4L);
	set => Set((long)value);
}

public bool MindMapBranchColors
{
	get => Get(false);
	set => Set(value);
}
```

- `LayoutMindMapAction`：文件头照抄同目录的 `LayoutAction.cs`。类声明和成员照 `LayoutGridAction`（`LayoutAction.cs:64-81`），取值是 `LayoutTypes.MindMap`、`Strings.MindMap`、`Strings.LayoutMindMapDescription`、`App.ThemedIcons.IconLayout.MindMap`。快捷键是 `HotKey.None`，因为 Ctrl+Shift+1 到 6 已经被六个布局命令占满。
- `LayoutAction.cs` 的缩小、放大两个命令：在各自 `switch` 的最后一个分支之后、调用 `LayoutCycler.Cycle` 之前，各加一个分支，思维导图下调缩放，到头不循环：

```csharp
// LayoutDecreaseSizeAction
case FolderLayoutModes.MindMapView when settings.MindMapZoomLevel > MindMapZoomLevel.Compact75:
	settings.MindMapZoomLevel -= 1;
	return Task.CompletedTask;

// LayoutIncreaseSizeAction
case FolderLayoutModes.MindMapView when settings.MindMapZoomLevel < MindMapZoomLevel.Relaxed130:
	settings.MindMapZoomLevel += 1;
	return Task.CompletedTask;
```

  `LayoutCycler.Order` 不改。这样其他布局的 Ctrl+滚轮行为不变。
- `NavigationToolbarViewModel`：
  - `IsListLayout` 之后追加 `public bool IsMindMapLayout => _InstanceViewModel?.FolderSettings.LayoutMode is FolderLayoutModes.MindMapView;`
  - 追加 `public string MindMapZoomPercent => $"{MindMapZoomMetrics.Get(UserSettingsService.LayoutSettingsService.MindMapZoomLevel).Percent}%";`
  - `FolderSettings_PropertyChanged` 的 `LayoutMode` 分支：`LayoutThemedIcon` 的 switch 加上 `FolderLayoutModes.MindMapView => Commands.LayoutMindMap.ThemedIconStyle!,`；在 `OnPropertyChanged(nameof(IsListLayout));` 之后加上 `OnPropertyChanged(nameof(IsMindMapLayout));`。
  - 布局设置变化的那个 `switch`（`:448-458`）加一个 `case nameof(UserSettingsService.LayoutSettingsService.MindMapZoomLevel):`，并入现有的分支组，并在该组里追加 `OnPropertyChanged(nameof(MindMapZoomPercent));`。
- 图标：两个文件各追加一个样式，放在布局图标那一组的末尾。结构照 `App.ThemedIcons.IconLayout.Grid`（`Icons.SizeLayout.xaml:7-32`），只保留 `IconSize`、`OutlineIconData`、`FilledIconData` 三个 Setter，不要 `Layers`。几何数据取 Fluent UI System Icons 的 `Organization` 图标：16 像素样式用 `ic_fluent_organization_16_regular` 和 `_16_filled` 的路径，28 像素样式（键名 `App.ThemedIcons.IconLayout.MindMap.28`，`IconSize` 为 28）用 28 尺寸的两个。路径数据原样照抄，不做换算。如果取不到这个图标，先借用 `Icons.Git.xaml:133-158` 里 `App.ThemedIcons.Git.Branch` 的路径，并在提交说明里写明这是替身。
- `ContentPageContextFlyoutFactory.cs:155`：`LayoutAdaptive` 那一项之后追加 `new ContextMenuFlyoutItemViewModelBuilder(Commands.LayoutMindMap) { IsToggle = true }.Build(),`。
- `LayoutPage.xaml:61`：`Adaptive` 那一项之后追加 `<ComboBoxItem Content="{helpers:ResourceString Name=MindMap}" />`。下拉框的序号等于枚举的整数值，所以必须排在最后。
- `Toolbar.xaml`：
  - 单选块：`Columns` 那一块（`:407-431`）之后照抄一块，`Commands.LayoutColumns` 换成 `Commands.LayoutMindMap`，`ViewModel.IsColumnLayout` 换成 `ViewModel.IsMindMapLayout`，图标样式换成 `App.ThemedIcons.IconLayout.MindMap.28`。
  - “大小”标题（`:441`）：加 `x:Name="LayoutSizeHeader"` 和 `Visibility="{x:Bind ViewModel.IsMindMapLayout, Mode=OneWay, Converter={StaticResource BoolNegationConverter}}"`。
  - 放各个布局尺寸的 `<Grid>`（`:442-774`）里，闭合之前追加：

```xml
<!--  Mind Map  -->
<StackPanel
	x:Name="MindMapLevels"
	Spacing="4"
	Visibility="{x:Bind ViewModel.IsMindMapLayout, Mode=OneWay}">
	<TextBlock FontWeight="Medium" Text="{helpers:ResourceString Name=MindMapDepth}" />
	<Slider
		x:Name="MindMapDepthSlider"
		Padding="4,0,4,0"
		Maximum="16"
		Minimum="1"
		SnapsTo="Ticks"
		TickFrequency="1"
		TickPlacement="BottomRight"
		Value="{x:Bind UserSettingsService.LayoutSettingsService.MindMapInitialDepth, Mode=TwoWay}" />
</StackPanel>
```

  - 开关区（`:789-850`）：再追加一个 `RowDefinition Height="Auto"` 和一组“文字加开关”，写法照抄“隐藏的项目”那一行（`:795-810`）。`TextBlock` 和 `ToggleSwitch` 都带 `Visibility="{x:Bind ViewModel.IsMindMapLayout, Mode=OneWay}"`，这样在非思维导图布局下这一行自动收起。文字是 `MindMapBranchColors`，`IsOn` 用 `TwoWay` 绑定到 `UserSettingsService.LayoutSettingsService.MindMapBranchColors`，不带 `AccessKey`。
- 文案：两个 `.resw` 各追加下列键，照文件里现有的三行 `<data>` 写法，追加在文件末尾的 `</root>` 之前。

| 键 | en-US | zh-Hans |
| --- | --- | --- |
| `MindMap` | Mind map | 思维导图 |
| `LayoutMindMapDescription` | Switch to mind map view | 切换到思维导图视图 |
| `MindMapDepth` | Levels to show | 显示层级 |
| `MindMapBranchColors` | Branch colors | 分支配色 |

- [ ] **步骤 4：运行测试验证通过**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapSettingsTests" -v:quiet`
预期：2 项通过。

- [ ] **步骤 5：构建并 Commit**

先改的是 `Files.App.Controls`，分两步构建，都不并行：

运行：`msbuild -restore src/Files.App.Controls/Files.App.Controls.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Data/Contracts/ILayoutSettingsService.cs src/Files.App/Services/Settings/LayoutSettingsService.cs src/Files.App/Actions/Display/LayoutMindMapAction.cs src/Files.App/Actions/Display/LayoutAction.cs src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs src/Files.App.Controls/ThemedIcon/Styles/Icons.SizeLayout.xaml src/Files.App.Controls/ThemedIcon/Styles/Icons.SizeLayout28.xaml src/Files.App/Data/Factories/ContentPageContextFlyoutFactory.cs src/Files.App/Views/Settings/LayoutPage.xaml src/Files.App/UserControls/Toolbar.xaml src/Files.App/Strings/en-US/Resources.resw src/Files.App/Strings/zh-Hans/Resources.resw tests/Files.App.UnitTests/MindMap/MindMapSettingsTests.cs
git commit -m "Add the mind map layout setting, command and entries"
```

---

## 任务 5：面板 `MindMapPanel`

**文件：**
- 创建：`src/Files.App/Views/Layouts/MindMapPanel.cs`

**接口（任务 6 的页面依赖）：**

```csharp
namespace Files.App.Views.Layouts;

public sealed partial class MindMapPanel : Panel
{
	public MindMapTree? Tree { get; set; }              // 依赖属性 TreeProperty
	public MindMapZoomMetrics? Zoom { get; set; }       // 依赖属性 ZoomProperty
	public bool RootAtTop { get; set; } = true;         // 依赖属性 RootAtTopProperty
	public MindMapLayoutResult? LayoutResult { get; private set; }   // 上一次布局的结果

	// 页面设在 ListViewItem 上、由节点模板绑定的附加属性，每个配一对静态 Get 和 Set
	public static readonly DependencyProperty ConnectorProperty;        // Geometry，坐标相对本节点的左上角
	public static readonly DependencyProperty ConnectorBrushProperty;   // Brush
	public static readonly DependencyProperty NodeBackgroundProperty;  // Brush
	public static readonly DependencyProperty NodeBorderBrushProperty;  // Brush
	public static readonly DependencyProperty NodeForegroundProperty;  // Brush
	public static readonly DependencyProperty NameFontWeightProperty;  // FontWeight
	public static readonly DependencyProperty NameFontSizeProperty;    // double
	public static readonly DependencyProperty IconSizeProperty;         // double
	public static readonly DependencyProperty NodeOpacityProperty;      // double，默认 1
	public static readonly DependencyProperty HandleVisibilityProperty; // Visibility
	public static readonly DependencyProperty IsHandleBusyProperty;     // bool
	public static readonly DependencyProperty IsHandleOpenProperty;      // bool
	public static readonly DependencyProperty HandleToolTipProperty;    // string
	public static readonly DependencyProperty ChipTextProperty;         // string
	public static readonly DependencyProperty ChipToolTipProperty;      // string

	protected override Size MeasureOverride(Size availableSize);
	protected override Size ArrangeOverride(Size finalSize);
}
```

界面代码，没有单元测试，验证是构建通过。

- [ ] **步骤 1：实现 `MeasureOverride`**

面板里第 `i` 个子元素对应 `Tree.Visible[i]`。`Tree` 或 `Zoom` 为空，或者子元素数和可见节点数不相等时，按自然尺寸度量所有子元素并返回，不做别的。

否则分两遍：

1. 每个子元素按 `new Size(double.PositiveInfinity, Zoom.NodeHeight)` 度量，取 `DesiredSize.Width` 作为这个节点的自然宽度。
2. 调用 `MindMapLayout.Arrange(Tree, node => 第 node.Index 个子元素的自然宽度, Zoom, RootAtTop)`，把结果存进 `LayoutResult`。
3. 每个子元素再按 `new Size(layout.Nodes[i].Width, Zoom.NodeHeight)` 度量一次。
4. 返回 `new Size(layout.Width, layout.Height)`。

度量回调里只读 `DesiredSize`，不发起新的加载，不调用任何可能进入消息循环的东西。

- [ ] **步骤 2：实现 `ArrangeOverride`**

`LayoutResult` 为空、或者子元素数和 `LayoutResult.Nodes.Count` 不相等时，返回 `finalSize`。否则对每个子元素：

- `Arrange(new Rect(node.X, node.Y, node.Width, node.Height))`，`node` 是 `LayoutResult.Nodes[i]`。
- 节点的 `Parent` 不为空时，设置 `ConnectorProperty`：一条从父节点右缘中点到本节点左缘中点的三次贝塞尔曲线。起点是 `(parent.X + parent.Width - node.X, parent.CenterY - node.Y)`，终点是 `(0, node.Height / 2)`，两个控制点的横坐标都是起点和终点横坐标的平均值。用 `PathGeometry`、`PathFigure` 和 `BezierSegment` 构造。

最后返回 `new Size(LayoutResult.Width, LayoutResult.Height)`。

- [ ] **步骤 3：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Views/Layouts/MindMapPanel.cs
git commit -m "Add the panel that lays out mind map rows"
```

---

## 任务 6：页面骨架

做完这个任务，切到思维导图能看到画出来的图：先出现第 2 层，随后逐层补到设定的层数；加载途中切换目录，旧结果不会出现。

**文件：**
- 创建：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml`、`MindMapLayoutPage.xaml.cs`
- 修改：`src/Files.App/Helpers/Layout/LayoutPreferencesManager.cs:325`
- 修改：`src/Files.App/ViewModels/ShellViewModel.cs:1582`
- 修改：`src/Files.App/Strings/en-US/Resources.resw`、`src/Files.App/Strings/zh-Hans/Resources.resw`

**接口（后续任务依赖）：**

```csharp
namespace Files.App.Views.Layouts;

public sealed partial class MindMapLayoutPage : BaseGroupableLayoutPage
{
	internal MindMapTree? Tree { get; private set; }
	internal int VisibleNodeCount { get; }            // 可见节点数，不含根

	internal void Redraw();                           // 用树的当前状态重画
	internal Task LoadLevelsAsync(int depth);         // 把没加载的层补到 depth，逐层绘制
}
```

- [ ] **步骤 1：两处小改动**

- `ShellViewModel.ListFolderItemsAsync`（`:1582`）：`private` 改为 `internal`，其余不动。它失败时返回空列表，思维导图就把读不了的文件夹画成空的，这是有意的取舍。
- `LayoutPreferencesManager.GetLayoutType` 的 switch（`:319-327`）里，`_ =>` 之前追加 `FolderLayoutModes.MindMapView => typeof(MindMapLayoutPage),`。

- [ ] **步骤 2：写 XAML**

页面根元素照 `GridLayoutPage.xaml:2-25`：`<local:BaseGroupableLayoutPage>`，带 `PointerPressed="LayoutPage_PointerPressed"` 和 `PointerWheelChanged="LayoutPage_PointerWheelChanged"`。不要设置 `NavigationCacheMode`，每次导航都用新实例。根下面是一个 `Grid`，里面一个 `SemanticZoom x:Name="MapZoom"`：`CanChangeViews="False"`，`IsZoomOutButtonEnabled="False"`。`ZoomedOutView` 放一个空的 `<ListView SelectionMode="None" />`，它永远不会显示，只是满足基类的要求。

`ZoomedInView` 是一个 `ListView`，名字 `FileList`，`x:FieldModifier="public"`：

- `SelectionMode="Extended"`，`ItemContainerTransitions="{x:Null}"`，`Loaded="FileList_Loaded"`。
- `ScrollViewer.HorizontalScrollMode="Enabled"`、`HorizontalScrollBarVisibility="Auto"`、`VerticalScrollMode="Auto"`、`VerticalScrollBarVisibility="Auto"`、`IsHorizontalScrollChainingEnabled="False"`。
- `ContainerContentChanging="FileList_ContainerContentChanging"`、`SelectionChanged="FileList_SelectionChanged"`。单击、双击和键盘事件到任务 7 再加。
- `ItemsPanel` 是 `<local:MindMapPanel />`。
- `ItemsSource` 不在 XAML 里绑定，由后面的 `Redraw` 赋值。

`ItemTemplate` 的 `x:DataType` 是 `filesystem:ListedItem`，根是一个带 `Background="Transparent"`、`IsRightTapEnabled="True"` 的 `Grid`，从下到上三层：

1. **连线层**：`<Canvas Width="0" Height="0" IsHitTestVisible="False">`，里面一个 `Path`，`Width` 和 `Height` 都是 0，`Stretch="None"`，`StrokeThickness="1.5"`。`Data` 和 `Stroke` 分别绑定到模板父元素的 `Connector` 和 `ConnectorBrush` 附加属性。画布尺寸固定为 0，连线再长也不参与布局。绑定写法是 `{Binding (local:MindMapPanel.Connector), RelativeSource={RelativeSource Mode=TemplatedParent}}`，下面的附加属性同理。
2. **卡片**：`Border x:Name="Card"`，`Padding="10,0"`，`CornerRadius="4"`，`BorderThickness="1"`。`Background`、`BorderBrush` 绑定 `NodeBackground`、`NodeBorderBrush`。里面一行水平的 `StackPanel Spacing="7"`，依次是图标、名称、重命名框、小标签、手柄。
   - 图标：照 `GridLayoutPage.xaml` 列表模板里的 `PicturePresenter` 那一段（约 `:286-316`），去掉链接徽章和盾牌叠加，宽高绑定 `IconSize`。
   - 名称：`TextBlock x:Name="ItemName"`，`Text="{x:Bind Name, Mode=OneWay}"`，`TextTrimming="CharacterEllipsis"`，`FontWeight`、`FontSize`、`Foreground` 绑定 `NameFontWeight`、`NameFontSize`、`NodeForeground`。
   - 重命名框和整个重命名流程照搬 `GridLayoutPage` 的列表模式：XAML 在 `:358-373`，`StartRenameItem` 在 `.xaml.cs:469`，`EndRename` 在 `:575-628`。
   - 小标签：`Border x:Name="Chip"`，`ToolTipService.ToolTip` 绑定 `ChipToolTip`，里面一个 `TextBlock` 绑定 `ChipText`，字号 11，半粗。点击到任务 7 再处理。
   - 手柄：`Button x:Name="ToggleHandle"`，宽高都是 22，`Visibility` 和 `ToolTipService.ToolTip` 绑定 `HandleVisibility` 和 `HandleToolTip`，里面一个右向的 `FontIcon` 字形 `&#xE76C;`，字号 10，`IsHandleOpen` 为 true 时旋转 90 度。`IsHandleBusy` 为 true 时改成一个 12 像素的 `ProgressRing`。点击到任务 7 再处理。
3. `Grid` 的 `Opacity` 绑定 `NodeOpacity`。

- [ ] **步骤 3：写代码后置**

类声明照 `GridLayoutPage.xaml.cs:41`，包括类上那个 `[WinRT.GeneratedBindableCustomProperty]` 特性，列表按实际绑定到页面的属性填写。

必须实现的抽象成员（声明见 `BaseGroupableLayoutPage.cs:39-58`、`:311`）：

- `ListViewBase => FileList`，`RootZoom => MapZoom`。
- `ItemManipulationModel_AddSelectedItemInvoked`、`RemoveSelectedItemInvoked`、`FocusSelectedItemsInvoked`、`ScrollIntoViewInvoked`、`ScrollToTopInvoked` 五个，照 `GridLayoutPage.xaml.cs:189-224`。
- `CanGetItemFromElement(object element) => element is ListViewItem;`。
- `OnSelectionChanged`：根节点不参与选中。如果 `e.AddedItems` 含有根的 `Item`，就把它从 `FileList.SelectedItems` 里移除。
- `FileList_PreviewKeyDown`：它是基类的抽象成员，本任务先给一个空实现，任务 7 会替换它。
- `EndRename` 按步骤 2 的重命名流程实现。

生命周期：

- `FileList_Loaded`：调一次 `Redraw()`。在这之前 `FileList.ItemsPanelRoot` 还是空的，更早的 `Redraw` 调用会什么都不画。
- `OnNavigatedTo`：先调 `base.OnNavigatedTo`。然后订阅 `GetRequiredShellViewModel()` 的 `ItemLoadStatusChanged` 和 `DirectoryInfoUpdated`，以及 `UserSettingsService.LayoutSettingsService.PropertyChanged`。如果 `eventArgs.Parameter` 是 `NavigationArguments { IsLayoutSwitch: true }`，说明是原地切换布局、列表已经就绪，直接调 `StartSession()`。
- `StartSession()`：
  1. `generation` 加一，取消并重建 `loadCts`。
  2. 根节点：`shellViewModel.CurrentFolder`；它为空时造一个 `ListedItem`，`ItemPath` 是工作目录，`PrimaryItemAttribute` 是 `Folder`，`ItemType` 是 `"Folder"`，`ItemNameRaw` 是目录名。
  3. `Tree = new MindMapTree(rootItem)`，用 `Tree.SetChildren(Tree.Root, OrderChildren(shellViewModel.FilesAndFolders.ToList()))` 接上第 2 层。
  4. `Redraw()`，然后不等待地调 `LoadLevelsAsync(settings.MindMapInitialDepth)`。
- `ShellViewModel_ItemLoadStatusChanged`：状态是 `Complete` 且路径等于工作目录时调 `StartSession()`。它的 `generation` 比较会让先开始的那一次作废。
- `ShellViewModel_DirectoryInfoUpdated`：当前文件夹的内容变了。直接调 `StartSession()` 整张图重新加载，不做增量合并。
- `OnNavigatingFrom`：`generation` 加一，`loadCts` 取消，退订上面三个事件，再调 `base`。
- `Dispose`：取消加载，调 `base.Dispose()`。

`OrderChildren(items)`：`SortingHelper.OrderFileList(items, FolderSettings.DirectorySortOption, FolderSettings.DirectorySortDirection, FolderSettings.SortDirectoriesAlongsideFiles, FolderSettings.SortFilesFirst, FolderSettings.DirectorySortPropertyId).ToList()`。

`LoadLevelsAsync(depth)`：

- `depth` 钳制到 1 和 16 之间。对 `level` 从 2 到 `depth - 1` 逐层处理，每层：
  1. `folders = Tree.GetFoldersToLoad(level)`。为空就结束整个循环。
  2. 对每个文件夹调 `Tree.BeginLoad`，`Redraw()`，让手柄转起来。
  3. 在 `Parallel.ForEachAsync` 里枚举，`MaxDegreeOfParallelism` 是 8，`CancellationToken` 是 `loadCts.Token`。每个文件夹调 `shellViewModel.ListFolderItemsAsync(folder.Path, ct)`。结果先收进一个 `ConcurrentDictionary<MindMapNode, List<ListedItem>>`，不在工作线程上碰树。
  4. 等全部结束后，先检查 `token` 和 `generation`：变了就直接返回，什么都不画。
  5. 回到界面线程逐个 `Tree.SetChildren(folder, OrderChildren(result))`。
  6. `Tree.ExpandLoadedFolders(level)`，`Redraw()`。
- 捕获 `OperationCanceledException` 后直接返回。

`Redraw()`：

1. `FileList.ItemsPanelRoot as MindMapPanel` 为空就返回。设置它的 `Tree`、`Zoom`（`MindMapZoomMetrics.Get(settings.MindMapZoomLevel)`）和 `RootAtTop`。
2. 记下 `SelectedItems`。
3. `FileList.ItemsSource = Tree.Visible.Select(n => n.Item).ToList()`。
4. `ItemManipulationModel.SetSelectedItems(刚才记下的、仍然可见的那些)`。
5. `StatusBarViewModel.DirectoryItemCount = $"{n} {Strings.Items.GetLocalizedFormatResource(n)}"`，`n` 是 `VisibleNodeCount`。

容器回调：

```csharp
[DynamicWindowsRuntimeCast(typeof(ListViewItem))]
private new void FileList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
```

先调 `base.FileList_ContainerContentChanging(sender, args)`。然后，如果不在回收队列里、`args.ItemContainer` 是 `ListViewItem`、`args.Item` 在 `Tree.Find` 里有节点，就调 `ApplyNodeVisual(container, node)`。这个方法只读节点状态、只设置附加属性：

- `NodeBackground`、`NodeBorderBrush`、`NodeForeground`、`NameFontWeight`、`NameFontSize`：根是主题色实心加白色粗体；文件夹是 `CardBackgroundFillColorDefaultBrush` 加 `CardStrokeColorDefaultBrush` 描边，半粗；文件透明、无描边、常规字重。字号取 `Zoom.FontSize`，根再加 1。
- `ConnectorBrush`：主题资源 `DividerStrokeColorDefaultBrush`。
- `IconSize` 是 `Zoom.IconSize`，`NodeOpacity` 是 1。
- `HandleVisibility`：节点 `IsExpandable` 时可见，否则折叠。`IsHandleBusy` 是 `IsLoading`，`IsHandleOpen` 是 `IsExpanded`。
- `HandleToolTip`：未加载时是 `Strings.MindMapOpenNextLevel` 填上 `node.Level + 1`；已展开是 `Strings.MindMapCollapse`；已折叠是 `Strings.MindMapExpand`。
- `ChipText`：`HiddenFileCount > 0` 且未展开时是 `"+" + HiddenFileCount`，提示是 `Strings.MindMapMoreFiles`；其余情况是空串，提示也是空。

节点模板根的 `Loaded` 处理方法照 `GridLayoutPage.xaml.cs:934-946` 找到所在的 `ListViewItem`。只有当它不是根节点时才赋 `ContextFlyout = ItemContextMenuFlyout`。

文案，两个 `.resw` 各追加：

| 键 | en-US | zh-Hans |
| --- | --- | --- |
| `MindMapOpenNextLevel` | Expand the next level (level {0}) without leaving this folder | 原地展开下一层（第 {0} 层），不离开当前文件夹 |
| `MindMapExpand` | Expand in place | 原地展开 |
| `MindMapCollapse` | Collapse | 折叠 |
| `MindMapMoreFiles` | {0} more files are not shown. Click to show all of them. | 还有 {0} 个文件未显示，单击全部显示 |

- [ ] **步骤 4：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Views/Layouts/MindMapLayoutPage.xaml src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/Helpers/Layout/LayoutPreferencesManager.cs src/Files.App/ViewModels/ShellViewModel.cs src/Files.App/Strings/en-US/Resources.resw src/Files.App/Strings/zh-Hans/Resources.resw
git commit -m "Add the mind map page with progressive level loading"
```

---

## 任务 7：交互

手柄、小标签、双击进入、键盘，以及显示层级和缩放变化后的重画。

**文件：**
- 创建：`src/Files.App/Helpers/MindMap/MindMapNavigation.cs`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapNavigationTests.cs`
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml`（`ListView` 上加 `Tapped="FileList_ItemTapped"`、`DoubleTapped="FileList_DoubleTapped"`、`PreviewKeyDown="FileList_PreviewKeyDown"`；手柄加 `Click` 和 `PointerPressed`；小标签加 `Tapped`）
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`

**接口（任务 8 依赖）：**

```csharp
namespace Files.App.Helpers;

public enum MindMapDirection { Up, Down, Left, Right, Home, End }

public static class MindMapNavigation
{
	// 按键之后应当获得焦点的节点。返回 null 表示这次按键应当改为原地折叠或展开，或者无处可去。
	public static MindMapNode? Move(MindMapTree tree, MindMapNode current, MindMapDirection direction);
}

// MindMapLayoutPage 追加
internal Task ToggleNodeAsync(MindMapNode node);   // 没加载就加载并展开；已加载就折叠或展开
```

- [ ] **步骤 1：编写失败的测试**

```csharp
[TestMethod]
public void Move_UpAndDown_StepThroughVisibleNodes()
{
	var tree = ThreeLevelTree();
	var a = tree.Root.Children![0];
	Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, a, MindMapDirection.Up));
	Assert.AreSame(a.Children![0], MindMapNavigation.Move(tree, a, MindMapDirection.Down));
	Assert.AreSame(a.Children[1], MindMapNavigation.Move(tree, a.Children[0], MindMapDirection.Down));
	Assert.IsNull(MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Up));
	Assert.IsNull(MindMapNavigation.Move(tree, tree.Root.Children[1], MindMapDirection.Down));
	Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, tree.Root.Children[1], MindMapDirection.Home));
	Assert.AreSame(tree.Root.Children[1], MindMapNavigation.Move(tree, tree.Root, MindMapDirection.End));
}

[TestMethod]
public void Move_Right_GoesToTheFirstChildOfAnExpandedFolder_OrRequestsExpand()
{
	var tree = ThreeLevelTree();
	var a = tree.Root.Children![0];
	Assert.AreSame(a, MindMapNavigation.Move(tree, tree.Root, MindMapDirection.Right));
	Assert.AreSame(a.Children![0], MindMapNavigation.Move(tree, a, MindMapDirection.Right));
	Assert.IsNull(MindMapNavigation.Move(tree, a.Children[0], MindMapDirection.Right));   // 文件没有子项

	tree.CollapseAll();
	Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Right));                 // 已折叠：请求原地展开
	var fresh = new MindMapTree(Folder(@"C:\Root"));
	fresh.SetChildren(fresh.Root, [Folder(@"C:\Root\New")]);
	Assert.IsNull(MindMapNavigation.Move(fresh, fresh.Root.Children![0], MindMapDirection.Right));   // 未加载：同上
}

[TestMethod]
public void Move_Left_CollapsesAnExpandedFolder_OrMovesToTheParent()
{
	var tree = ThreeLevelTree();
	var a = tree.Root.Children![0];
	Assert.IsNull(MindMapNavigation.Move(tree, a, MindMapDirection.Left));           // 已展开：请求折叠
	Assert.AreSame(a, MindMapNavigation.Move(tree, a.Children![0], MindMapDirection.Left));
	tree.CollapseAll();
	Assert.AreSame(tree.Root, MindMapNavigation.Move(tree, a, MindMapDirection.Left));   // 已折叠：回到上级
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapNavigationTests" -v:quiet`
预期：编译失败，报 `MindMapNavigation` 未定义。

- [ ] **步骤 3：实现 `Move`**

- `Up`、`Down`：`Visible` 里的前一个、后一个；到头返回 null。
- `Home`、`End`：`Visible` 的第一个和最后一个。
- `Right`：当前节点是未展开的、可展开的文件夹，返回 null（调用方原地展开）；否则返回第一个可见子项，没有子项返回 null。
- `Left`：当前节点是已展开的文件夹，返回 null（调用方折叠）；否则返回 `Parent`。

- [ ] **步骤 4：运行测试验证通过**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapNavigationTests" -v:quiet`
预期：3 项通过。

- [ ] **步骤 5：页面里实现交互**

- `ToggleHandle_Click`：从按钮的 `DataContext` 取 `ListedItem`，用 `Tree.Find` 得到节点，调 `await ToggleNodeAsync(node)`。
- `ToggleNodeAsync(node)`：`node.IsLoading` 时直接返回。没加载时：`Tree.BeginLoad(node)`，`Redraw()`，`await shellViewModel.ListFolderItemsAsync(node.Path, loadCts.Token)`。等回来先核对 `generation`，变了就返回；然后 `Tree.SetChildren(node, OrderChildren(result))` 和 `Tree.ExpandAfterLoad(node)`。已加载时只做 `Tree.Toggle(node)`。最后 `Redraw()`。捕获 `OperationCanceledException` 后返回。
- `ToggleHandle_PointerPressed`：把 `e.Handled` 设为 true。否则容器的按下处理会顺手把节点选中。
- `Chip_Tapped`：节点上 `Tree.ShowAllFiles(node)`，`Redraw()`，`e.Handled` 设为 true。
- `FileList_DoubleTapped`：照 `GridLayoutPage.xaml.cs:829-844`，包括判断“单击打开”偏好的两个条件。唯一的改动是：要打开的是文件夹、并且 `Tree.Find(item)` 是 `IsRealDirectory` 的节点时，不调 `Commands.OpenItem`，改调 `OpenInMindMap(item)`。其余情况（文件、快捷方式、目录联接）照旧调 `Commands.OpenItem.ExecuteAsync()`。
- `FileList_ItemTapped`：照 `GridLayoutPage.xaml.cs:754-828` 处理“单击打开”偏好，遇到要打开的文件夹时同样换成 `OpenInMindMap`。
- `OpenInMindMap`：

```csharp
private void OpenInMindMap(ListedItem item)
{
	// 临时的布局覆盖随导航参数走：后退和前进会重放它，但不会写进这个文件夹的布局偏好
	ParentShellPageInstance.NavigateToPath(item.ItemPath, typeof(MindMapLayoutPage), new NavigationArguments
	{
		NavPathParam = item.ItemPath,
		AssociatedTabInstance = ParentShellPageInstance,
		ViewOverrides = new DirectoryViewOverrides { LayoutMode = FolderLayoutModes.MindMapView },
	});
}
```

  页面类型必须显式传。传空的话 `NavigateToPath` 会按目标文件夹自己的布局来选页面（`ModernShellPage.xaml.cs:322-323`）。
- `FileList_PreviewKeyDown`（替换任务 6 的空实现）：`ParentShellPageInstance` 为空或正在重命名时直接返回。
  - 按下的方向键是 `Up`、`Down`、`Left`、`Right`、`Home`、`End` 之一，并且 `Tree.Find(SelectedItem)` 找得到当前节点时：`e.Handled = true`，调 `MindMapNavigation.Move`。结果不是 null，就 `ItemManipulationModel.SetSelectedItem(结果.Item)` 再 `FocusSelectedItems()`。结果是 null，按的是右键就 `await ToggleNodeAsync(当前节点)`，按的是左键就 `Tree.Toggle(当前节点)` 再 `Redraw()`。
  - `Ctrl+A`、`Enter`、`Ctrl+Enter`、`Ctrl+Shift+Enter`、`Alt+Enter` 和空格，照搬 `GridLayoutPage.xaml.cs:640-689`，其中打开所选文件夹的地方换成 `OpenInMindMap`。
  - 不给搜索框绑定 Ctrl+F。它已经被全局搜索占用（`Actions/Global/SearchAction.cs:21`）。
- `LayoutSettings_PropertyChanged`：
  - 收到 `MindMapInitialDepth`：先 `Tree.CollapseDeeperThan(新值)`，然后 `Redraw()`，再不等待地调 `LoadLevelsAsync(新值)`。
  - 收到 `MindMapZoomLevel`：`Redraw()`，然后 `ItemManipulationModel.FocusSelectedItems()`，让刚才选中的节点回到视口。
  - 收到 `MindMapBranchColors`：`Redraw()`（分支配色的画法在任务 8）。

Ctrl+滚轮不需要新代码：页面根上的 `PointerWheelChanged` 走现有的缩小、放大命令，任务 4 已经把它们在思维导图下改成调缩放。

- [ ] **步骤 6：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Helpers/MindMap/MindMapNavigation.cs tests/Files.App.UnitTests/MindMap/MindMapNavigationTests.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs
git commit -m "Add mind map interactions and keyboard navigation"
```

---

## 任务 8：工具栏工具、搜索、分支配色和导出

**文件：**
- 创建：`src/Files.App/Actions/Display/MindMapAction.cs`
- 创建：`src/Files.App/Helpers/MindMap/MindMapExporter.cs`
- 测试：`tests/Files.App.UnitTests/MindMap/MindMapExporterTests.cs`
- 修改：`src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs`
- 修改：`src/Files.App/UserControls/Toolbar.xaml:70-86`、`Toolbar.xaml.cs`
- 修改：`src/Files.App/Strings/en-US/Resources.resw`、`src/Files.App/Strings/zh-Hans/Resources.resw`

**接口：**

```csharp
namespace Files.App.Helpers;

public static class MindMapExporter
{
	public static string ExportMarkdown(MindMapTree tree);   // 行尾 \n，末尾带换行
}

// MindMapLayoutPage 追加
internal void CollapseAll();
internal Task ExpandAllAsync();
internal void ScrollToRoot();
internal void SetSearch(string? query);
internal void NextSearchHit(bool backward);
```

- [ ] **步骤 1：编写失败的测试**

```csharp
// 任务 1 的 ThreeLevelTree：Root → A → a1、a2；Root → b（文件）
[TestMethod]
public void ExportMarkdown_UsesHeadingsAndTrailingNewline()
{
	var text = MindMapExporter.ExportMarkdown(ThreeLevelTree());
	Assert.AreEqual("# Root\n## A\n### a1\n### a2\n## b\n", text);
}

[TestMethod]
public void ExportMarkdown_DeeperThanSixLevels_BecomesIndentedList()
{
	var tree = new MindMapTree(Folder(@"C:\L1"));
	var node = tree.Root;
	for (var level = 2; level <= 8; level++)
	{
		tree.SetChildren(node, [Folder($@"C:\L{level}")]);
		node.ExpandAfterLoad(node);
		node = node.Children![0];
	}
	StringAssert.Contains(MindMapExporter.ExportMarkdown(tree), "###### L6\n  - L7\n    - L8\n");
}

[TestMethod]
public void ExportMarkdown_OnlyIncludesVisibleNodes()
{
	var tree = ThreeLevelTree();
	tree.CollapseAll();
	Assert.AreEqual("# Root\n## A\n## b\n", MindMapExporter.ExportMarkdown(tree));
}
```

- [ ] **步骤 2：运行测试验证失败**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapExporterTests" -v:quiet`
预期：编译失败，报 `MindMapExporter` 未定义。

- [ ] **步骤 3：实现 `ExportMarkdown`**

对 `tree.Visible` 逐个输出：根是 `# 名称`；层级不超过 6 的节点是 `#` 重复（层级加 1）次加名称；层级 7 及以后是两个空格重复（层级减 6）次加 `- 名称`。不做任何转义。

- [ ] **步骤 4：运行测试验证通过**

运行：`dotnet test tests/Files.App.UnitTests/Files.App.UnitTests.csproj --filter "FullyQualifiedName~MindMapExporterTests" -v:quiet`
预期：3 项通过。

- [ ] **步骤 5：页面加工具方法**

- `CollapseAll()`：`Tree.CollapseAll()`，`Redraw()`，`ScrollToRoot()`。
- `ExpandAllAsync()`：对 `level` 从 2 到设定的显示层级减 1，逐个调 `Tree.ExpandLoadedFolders(level)`；`Redraw()`；然后 `await LoadLevelsAsync(设定值)`。
- `ScrollToRoot()`：`(FileList.ContainerFromIndex(0) as UIElement)?.StartBringIntoView()`。
- 搜索：页面保存 `searchQuery` 和 `searchHits`。`SetSearch(query)` 把查询去空白后存下，调 `Redraw()`。`Redraw()` 里在重画之前更新搜索状态：查询非空时 `searchHits = Tree.FindAll(查询)`，先 `Tree.Reveal(searchHits)`；然后算出要变淡的节点集合，存成页面字段 `dimmed`，也就是 `Tree.Visible` 里不在 `searchHits` 中的那些。查询为空时 `dimmed` 是空集合。`ApplyNodeVisual` 里在集合中的节点 `NodeOpacity` 是 0.4，其余是 1。
- `NextSearchHit(backward)`：没有命中时返回。按 `searchHits` 的顺序轮转，`ItemManipulationModel.SetSelectedItem` 选中下一个或上一个，再 `FocusSelectedItems()`。
- 分支配色：`ApplyNodeVisual` 里，`MindMapBranchColors` 打开时给连线和文件夹卡片的描边上色。根的子节点那条连线保持主题色，其余按 `Tree.GetBranchIndex(节点)` 对 8 取余取色。8 个纯色画刷各建一次，缓存成页面里的静态数组，颜色依次是 `#0078D4`、`#C239B8`、`#038387`、`#CA5010`、`#8764B8`、`#107C10`、`#D13438`、`#498205`。从根到当前选中节点的连线用主题色（`SystemAccentColor`），不受分支配色影响。

- [ ] **步骤 6：命令**

`MindMapAction.cs` 里四个动作，外形照 `Actions/Display/CustomizeColumnsAction.cs`（文件头也照它）：都实现 `IAction`，`Category` 是 `ActionCategory.Layout`，`IsExecutable` 是当前页面是 `MindMapLayoutPage`，构造函数里订阅 `context.PropertyChanged`，在 `ShellPage` 或 `PageLayoutType` 变化时通知 `IsExecutable`。

| 类 | `ExecuteAsync` 做什么 | `Label` 的键 | 字形 |
| --- | --- | --- | --- |
| `MindMapCollapseAllAction` | `page.CollapseAll()` | `MindMapCollapseAll` | `CollapseContent` |
| `MindMapExpandAllAction` | `await page.ExpandAllAsync()` | `MindMapExpandAll` | `ExpandContent` |
| `MindMapGoToRootAction` | `page.ScrollToRoot()` | `MindMapGoToRoot` | `Home` |
| `MindMapExportAction` | 见下 | `MindMapExport` | `Export` |

`MindMapExportAction.ExecuteAsync`：调 `MindMapExporter.ExportMarkdown(page.Tree)`；选保存位置，照 `Actions/FileSystem/ExportFileListAction.cs:197-212` 的 `PickDestinationFileAsync`：`FileSavePicker` 先过 `WinRT.Interop.InitializeWithWindow.Initialize`，`SuggestedFileName` 是当前目录名加 `"_MindMap_"` 加当天日期（`yyyyMMdd`），`FileTypeChoices` 只加一项 `Markdown`，扩展名 `.md`；用户取消就返回；否则用 `FileIO.WriteTextAsync(file, text, UnicodeEncoding.Utf8)` 写入。捕获 `IOException`、`UnauthorizedAccessException`、`InvalidOperationException`，用 `App.Logger.LogWarning` 记录，不抛出。

缩放不另做命令。缩小、放大两个按钮直接绑定现有的 `Commands.LayoutDecreaseSize` 和 `Commands.LayoutIncreaseSize`。

每个类都有 `Description`，用对应的 `...Description` 键。`Glyph` 是 `new("\uXXXX")` 这种字体字形形式；图标名是官方 Segoe Fluent Icons 里的名字，码位以微软的图标文档为准，不要凭记忆写。`CollapseContent` 和 `ExpandContent` 如果文档里没有，改用 `ChevronUp` 和 `ChevronDown`。

- [ ] **步骤 7：工具栏**

- `Toolbar.xaml:70-86`：包着 `ContextCommandBar` 的那个 `Grid` 加两列定义（`*` 和 `Auto`），`ContextCommandBar` 放进第 0 列。这样它计算溢出时不会算上工具组，两者不会重叠。第 1 列放工具组：

```xml
<!--  Mind Map tools  -->
<StackPanel
	x:Name="MindMapTools"
	Grid.Column="1"
	VerticalAlignment="Center"
	Orientation="Horizontal"
	Spacing="4"
	x:Load="{x:Bind ViewModel.IsMindMapLayout, Mode=OneWay}">
	<AutoSuggestBox
		x:Name="MindMapSearchBox"
		Width="220"
		KeyDown="MindMapSearchBox_KeyDown"
		PlaceholderText="{helpers:ResourceString Name=MindMapSearch}"
		TextChanged="MindMapSearchBox_TextChanged" />
	<AppBarButton
		AutomationProperties.Name="{x:Bind Commands.MindMapCollapseAll.AutomationName}"
		Command="{x:Bind Commands.MindMapCollapseAll}"
		IsEnabled="{x:Bind Commands.MindMapCollapseAll.IsExecutable, Mode=OneWay}"
		Label="{x:Bind Commands.MindMapCollapseAll.Label}"
		LabelPosition="Collapsed"
		Style="{StaticResource ToolBarAppBarButtonFlyoutStyle}"
		ToolTipService.ToolTip="{x:Bind Commands.MindMapCollapseAll.LabelWithHotKey, Mode=OneWay}">
		<FontIcon FontSize="16" Glyph="&#xXXXX;" />
	</AppBarButton>
</StackPanel>
```

  工具组里从左到右依次是搜索框、折叠全部、展开全部、回到根节点、缩小、缩放百分比、放大、导出。按钮都照第一个 `AppBarButton` 的写法；缩小和放大两个绑定现有的 `Commands.LayoutDecreaseSize` 和 `Commands.LayoutIncreaseSize`；中间放一个 `TextBlock`，`VerticalAlignment="Center"`，`Text="{x:Bind ViewModel.MindMapZoomPercent, Mode=OneWay}"`，只用来显示。每个按钮的 `Glyph` 是步骤 6 里对应图标的码位。
- `Toolbar.xaml.cs`：

```csharp
private static MindMapLayoutPage? MindMapPage
	=> Ioc.Default.GetRequiredService<IContentPageContext>().ShellPage?.SlimContentPage as MindMapLayoutPage;

// 只响应用户输入；程序改写文本不算
private void MindMapSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
{
	if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
		MindMapPage?.SetSearch(sender.Text);
}

// 回车跳到下一个匹配，Shift+回车跳到上一个，Esc 清空
private void MindMapSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
{
	if (e.Key == VirtualKey.Enter)
	{
		e.Handled = true;
		var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
		MindMapPage?.NextSearchHit(shift);
	}
	else if (e.Key == VirtualKey.Escape)
	{
		e.Handled = true;
		sender.Text = string.Empty;
		MindMapPage?.SetSearch(string.Empty);   // 程序改写文字不会触发 TextChanged，搜索状态要在这里清掉
	}
}
```

- 文案，两个 `.resw` 各追加。前三个工具另有一个 `...Description` 键，英文是同义的短句（例如 `Collapse every node in the mind map`），中文照标签写成短句。

| 键 | en-US | zh-Hans |
| --- | --- | --- |
| `MindMapCollapseAll` | Collapse all | 折叠全部 |
| `MindMapExpandAll` | Expand all | 展开全部 |
| `MindMapGoToRoot` | Go to root | 回到根节点 |
| `MindMapExport` | Export | 导出 |
| `MindMapExportDescription` | Export what the mind map shows as Markdown | 把思维导图当前显示的内容导出为 Markdown |
| `MindMapSearch` | Search this mind map | 搜索此思维导图 |

- [ ] **步骤 8：构建并 Commit**

运行：`msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`
预期：无输出，退出码 0。

```bash
git add src/Files.App/Actions/Display/MindMapAction.cs src/Files.App/Helpers/MindMap/MindMapExporter.cs tests/Files.App.UnitTests/MindMap/MindMapExporterTests.cs src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs src/Files.App/UserControls/Toolbar.xaml src/Files.App/UserControls/Toolbar.xaml.cs src/Files.App/Strings/en-US/Resources.resw src/Files.App/Strings/zh-Hans/Resources.resw
git commit -m "Add the mind map toolbar tools, search and Markdown export"
```

---

## 任务 9：打包与虚拟机冒烟

**文件：** 无新文件。结果记进本文件末尾的“实现期裁决与偏差”。

- [ ] **步骤 1：确认分支上的提交**

运行：`git status --short` 和 `git diff --check`
预期：没有未提交的改动，没有空白错误。

- [ ] **步骤 2：问维护者要不要递增内部版本号**

版本号不能自己加。维护者说加，才递增；说不加，就用当前版本号打一个验证包。

- [ ] **步骤 3：打包**

运行：`.github/scripts/Build-Internal.ps1`。不需要签名的 MSIX 时加 `-PortableOnly`。
预期：脚本跑完单元测试并产出产物。记录输出目录和产物路径，形如 `artifacts/internal/<版本>/portable/Files.Internal_<版本>_x64-portable.zip`。脚本失败就停下并如实报告，不要改成手工发布。

- [ ] **步骤 4：在虚拟机里冒烟**

把产物投到测试虚拟机，在那里的交互会话中启动并逐项检查。宿主机上不启动应用、不截图、不录屏。逐项记录通过与否，清单就是规格书第 11 节的 15 项：

1. 三个入口都有“思维导图”，Ctrl+滚轮行为正常。
2. 图画到设定的层数，父左子右。
3. 手柄追加一层，到第 16 层不再追加。
4. 双击进入子文件夹，地址栏跟着变，仍是思维导图；后退、前进、上一级正常。
5. 层级还在逐层出现时立刻切换到别的文件夹，新图里不出现旧文件夹的内容。
6. 双击文件按现有方式打开。
7. 选中后信息窗格和状态栏联动；根节点选不中。
8. 右键菜单完整，“属性”能打开。
9. 剪切、复制、粘贴、重命名、删除可用。
10. 折叠全部、展开全部、回到根节点、缩放、搜索都正确。
11. 导出一次 Markdown，打开确认内容正确，用含中文文件名的目录。
12. 显示层级滑块改到 1 和 16，图随之变化；分支配色开关生效。
13. 浅色和深色主题下都可读。
14. 在一个上千项的目录上打开视图，界面不长时间无响应。
15. 现有的其他布局行为没有变化。

任何一项不过：修复，回到对应的任务，然后从步骤 1 重新来。

- [ ] **步骤 5：记录结果**

在本文件末尾追加“实现期裁决与偏差”，写明产物路径、提交号、每项冒烟结果，以及执行期间对计划做的任何偏离和原因。

---

## 自检记录（计划作者执行）

**规格覆盖度。**

| 规格章节 | 任务 |
| --- | --- |
| 4.1 到 4.3 新增布局、左往右、层级 | 3、5、6 |
| 4.4 追加层级和 16 层上限 | 1、6、7 |
| 4.5、6.3 选中、右键、预览、属性与现有行为一致 | 6（沿用 `BaseGroupableLayoutPage`）、7 |
| 4.6、6.4 双击进入、地址栏跟着变 | 7 |
| 6.1 绘制与布局、手柄 | 5、6 |
| 6.2 层级与加载、逐层绘制、过期丢弃、文件数上限、每层 200 个 | 1、6、7 |
| 6.3 根节点不参与选中 | 6 |
| 6.5 设置：显示层级、缩放、分支配色 | 4；页面响应在 7、8 |
| 6.6 搜索、折叠全部、展开全部、回到根节点、缩放、分支配色、导出 | 7、8 |
| 7.1 接入点清单 | 3、4、6 |
| 11 验收清单 | 9 |

规格 6.3 写明搜索框不绑定 Ctrl+F，计划照此不实现。

**步骤扫描。** 没有定义任何类型的步骤都补上了签名；测试能决定的函数体只给规则，不给代码。任务 5、6、7 是界面代码，没有单元测试，验证是构建通过加任务 9 的冒烟。

**类型一致性。** 各任务共用的名字核对过：`MindMapTree`、`MindMapNode`、`MindMapZoomMetrics`、`MindMapZoomLevel`、`MindMapLayoutResult`、`MindMapNavigation`、`MindMapExporter`，页面上的 `Tree`、`ToggleNodeAsync`、`CollapseAll`、`ExpandAllAsync`、`ScrollToRoot`、`SetSearch`、`NextSearchHit`，设置上的三个属性，以及每个命令类名去掉 `Action` 之后生成的命令名。

**审查重点。** 五条各自有测试或冒烟项，见“审查重点”一节里的标注。

**有意不做、留给以后的事：** 聚焦当前分支、显示项目数、其他导出格式、读不了的文件夹重试、目录内容变化后的增量合并、节点很多时避免整表重建的增量绘制。前三项原型里有，其余是发现性能不够时再做的事。

**留给实现期的两处不确定：** 图标 `Organization` 的路径数据要从 Fluent UI System Icons 取；工具按钮的字体字形码位要从官方文档核对。计划里没有写具体码位和路径，是为了不凭记忆引入错误数据。

---

## 实现期裁决与偏差（执行期间追加）

本节由执行者在实现全部任务后追加，不回改上面的任务正文。裁决的完整原文在执行账本里（`.superpowers/sdd/2026-12-05-mind-map-view/progress.md`，不进产品分支）；这里按编号给出结论与代价。

### 提交

分支 `mind-map-view`（从 `main` 的 `7b6f4061e` 起，未推送）。代码提交 37 个：

| 提交 | 内容 |
| --- | --- |
| `fdafd72aa` | 规格、计划、原型 |
| `f79b58433`、`d9692bc00` | 任务 1：树与节点 |
| `a1fce168f`、`ae26562fa` | 任务 2、3：布局数学、注册布局模式 |
| `e6b3df354` | 任务 4：设置、切换命令、图标、文案和各个入口 |
| `daf001048`、`a6059edcb`、`873751cbb`、`4d578667f`、`dbde25f84` | 任务 5、6：面板与页面骨架，含两轮修复 |
| `9579a7168`、`ac70fb16b` | 任务 7：交互与键盘导航，含一轮修复 |
| `7107bf89c`、`13f5e7b5c` | 任务 8：工具栏工具、搜索、分支配色、导出，含一轮修复 |
| `8c1f9b4a1`、`9aed22c16` | 整分支最终审查后的修复波 |
| `55afdcb51` | 规格书批注与本节的第一版 |
| `b946bf8a7` | 虚拟机冒烟发现的运行期缺陷的修复 |
| `c3c4cdd48` | 维护者报告的布局弹框尺寸缺陷的修复 |
| `0878d120c` | 默认显示层级由 4 改为 3 |
| `4662b9e28` | 思维导图图标重画，并补上 `Layers` |
| `430718cb8` | 层级加载改为按目录推进 |
| `ece79408d` | 规格书相应更新（默认层级、按目录加载、图标、验收第 5 条的措辞） |
| `eb742e26e` | 自适应布局开关不再把思维导图换成详细信息 |
| `a749d5440` | 节点很多时的响应：增量行列表、行外观只在变化时写、连线合并、自然宽度缓存 |
| `972a26dea`、`367d7fcba` | 规格书相应更新（6.9 节与验收第 16 条） |
| `9bd7b6b76` | 基类抬升：非 ListView 页面也能用重命名提交体、菜单入口、拖放目标与拖放数据包 |
| `951a0af00` | 思维导图改由 WebView2 画布绘制；`MindMapPanel` 与原生渲染路径删除 |
| `a808d752b`、`b838c3600` | WebView2 环境在无包身份的构建里回退 |
| `ad8b22506` | 拖到文件夹节点与全局快捷键 |
| `5ecd555cd`、`06a0f0915` | WebView2 起不来不再拖垮窗口；消息改用源生成的序列化 |
| `80448e38d` | 页面不再逐次上报；规格书写入 WebView2 架构与代价 |
| `e6a684510` | 缩放改为 10%–1000% 的视图比例；分支配色默认开启 |
| `d12c31ec7` | 图比视图小时居中 |
| `e8ad382c1` | 内部版本号递增为 4.3.5.2 |
| 本提交 | 本节的最终版 |

### 产物

- 输出目录：`artifacts/internal/4.3.5.1-mind-map-view/`（只含 `portable/`），由 `.github/scripts/Build-Internal.ps1 -PortableOnly -ReplaceExistingRelease` 产出。
- `portable/Files.Internal_4.3.5.1_x64-portable.zip`（60,435,887 字节，SHA-256 `78134ca43721eee60059c5460cef2666357f858310810055b097054a5d003387`），`portable/RELEASE-INFO.txt` 记录提交 `80448e38d`、工作区干净。
- 版本号保持 `4.3.5.1`，没有递增：AGENTS.md 要求递增内部版本号前先问维护者。
- 没有覆盖 `artifacts/internal/4.3.5.1/` 里的正式产物：`-OutputDirectory` 指到了单独的目录。
- 本节是在打包之后提交的，所以产物记录的提交是 `80448e38d`，不是本提交。打包要求工作区干净，所以打包时本节与规格书都还没有改。
- 打包过程中换过几次输出目录（`-mind-map-view-2` 到 `-8`）：`-mind-map-view` 目录当时被维护者手动运行的应用占着，脚本拒绝替换；最终产物回到了 `-mind-map-view`。

### 冒烟结果

在 Win11 测试虚拟机（192.168.221.130，zh-CN）的交互会话里，对上面的打包产物跑了 28 个用例：**26 通过，2 失败**。运行器是 `smoke/publish/MindMapUiTest.exe`，结果在 `artifacts/ui-pipeline-mind-map/results/20261206-155832/192.168.221.130/`，整轮 4 分 52 秒。

| 验收项 | 结果 | 依据 |
| --- | --- | --- |
| 1 三个入口、Ctrl+滚轮 | 部分通过 | “布局”面板里的单选块选中、工具组齐全，弹框 530 像素宽、六个布局按钮都完整显示；Ctrl+滚轮升降档。设置页的默认布局下拉框没有自动化；空白处右键菜单的“布局”子菜单只记录不判定 |
| 2 画到设定层数、父左子右 | 通过 | 默认层级 3：32 行、只有 1–3 层，Beta 是边界节点；层级 4 时父节点右边缘在子节点左边缘之左、同层同列 |
| 3 手柄追加、16 层为止 | 通过 | Gamma 的手柄追加出 Delta；连续 12 次手柄到 16 层，第 16 层没有手柄 |
| 4 双击进入、后退前进上一级 | 通过 | 标题、地址栏跟着变，仍是思维导图；后退、前进、上移都保持 |
| 5 加载途中切换文件夹 | 通过 | 16 层的图刚重载就进入另一个文件夹，3 秒内只有它自己的 3 行 |
| 6 双击打开文件 | 未自动化 | 会在虚拟机里启动关联程序抢前台 |
| 7 选中联动、根选不中 | 部分通过 | 单击选中后状态栏显示“选中 1 个项目”；点根不选中，Ctrl+A 选中 36 个且不含根。信息窗格预览没有自动化 |
| 8 右键菜单、“属性” | 通过 | 文件夹菜单 18 项、文件菜单 16 项，“属性”能打开窗口；加载期间打开的项目菜单保持 18 项不丢 |
| 9 剪切、复制、粘贴、重命名、删除 | 部分通过 | 选中后复制、剪切变为可用。粘贴、重命名、删除没有自动化 |
| 10 折叠、展开、回到根、缩放、搜索 | 通过 | 折叠全部剩 9 行、展开全部恢复、滚到底后回到根节点、缩放五档两端停住、搜索命中/回车/Esc/大小写不敏感。搜索的“变淡”效果 UIA 读不到，没有判定 |
| 11 导出 Markdown | **未验证** | 保存对话框的选择器在这个会话里抛“拒绝访问”；仓库已有的“导出文件列表”同样打不开对话框（对照用例）。属于环境限制 |
| 12 层级滑块 1 和 16、分支配色 | 通过 | 滑块 1 只剩根、16 画 73 行（3.4 秒）；分支配色开关来回切换行集合不变。颜色本身没有自动判定，截图里能看到分支色 |
| 13 浅色与深色主题 | 未自动化 | 需要人眼看；截图里浅色主题的卡片、连线、图标正常 |
| 14 上千项的目录 | 通过 | 2000 个文件的目录里，根和前 8 个文件 1.4 秒画出，界面最长一次无应答 401 毫秒 |
| 15 其他布局不变 | 通过 | 列表与详细信息各有 8 行，切回思维导图 37 行 |

维护者这次三项改动的证据：

- **默认层级 3**：`default-depth-3`（深度 3 的图 32 行、只有 1–3 层）。出厂默认是 3 本身由单元测试 `MindMapInitialDepth_DefaultsToThree_...` 证明；虚拟机里的滑块由运行器显式设置。
- **图标**：`shot-layout-flyout.png` 与 `shot-default-depth-3.png` 的截图里，工具栏的布局按钮是新的树形图标（16 像素，分层画法），弹框里选中的“思维导图”是填充版（28 像素）。此前同一位置是空白。
- **逐个目录加载**：`progressive-load` 在夹具里临时建一个 3000 个文件、扩展名各不相同的文件夹（每个条目都要单独取图标，列得慢），双击进入空文件夹再按“后退”回到夹具根，然后采样：23 毫秒时已画 9 个节点（根的子项），348 毫秒时 37 个，1112 毫秒时读到的行名里小目录的子项已在、大目录的文件还没有。整层加载不会出现这种状态。`menu-during-load` 覆盖了加载期间打开右键菜单：18 项菜单在随后的重画里没有丢。

另外两个对照用例：详细信息布局里右键一行能打开项目菜单（说明右键菜单本身在虚拟机里正常）；已有的“导出文件列表”打不开保存对话框（说明导出的失败与思维导图无关）。

运行期间空闲提交内存保持在 4.2 GB 以上，没有再出现“内存资源不足”。流水线每次跑完会关掉运行器、应用和它自己开的命令行窗口。

因此：验收项 2、3、4、5、8、10、12、14、15 全部通过；1、7、9 部分通过；6、13 没有自动化；**11 因环境限制未验证**。按 AGENTS.md 的标准，这项开发**还不能算完成**：导出的验收没有做成，另有四项要靠人工在虚拟机里看。

### WebView2 版本的验证（2026-12-07）

- 单元测试 44/44：树、布局、导出、导航、设置都没动，测试原样通过。
- 虚拟机截图（`artifacts/ui-pipeline-mind-map/results/20261207-013042/192.168.221.130/failure-layout-select.png`）：地图正确绘制——根卡片、链式文件夹与文件、分支配色连线、展开手柄、工具栏的思维导图工具、状态栏“36 个项目”。
- 页面与宿主的跟踪日志（`C:\Testpp\lib\mindmap-webview.log`）确认消息往返：页面加载后收到 `map of 37 nodes, 799x976` 与 `map of 32 nodes, 612x912`。
- 完整冒烟 29 个用例：**1 通过、28 失败**。失败全部是同一个原因——UI 自动化只暴露视口内的行（`rows (1): FilterTest`），按行断言的用例全部报“缺少文件夹/文件”，随后时间预算耗尽，其余用例标为 NOT-RUN。`launch` 通过。
- 因此这一版的行级交互（选中、双击、手柄、小标签、右键菜单、重命名、搜索跳转、拖放）**没有自动化证据**，需要人工在虚拟机里过一遍；宿主侧的行为（工具栏、状态栏、缩放、设置联动）由截图与状态栏读数证明。

### 维护者 2026-12-07 的两项微调（缩放与配色）

维护者在 WebView2 版之后提了两项微调：缩放支持更多倍数（10–1000），分支配色默认开启。

- **缩放是视图的比例，不是重新排版。** 宿主始终按 100% 的尺寸算布局（`MindMapZoomMetrics.Natural`），把缩放百分比随 `map` 消息下发，并在设置变化时单发一条 `zoom` 消息；页面用 `ctx.scale` 画，裁剪、命中测试、滚轮与拖动平移、`scrollToNode`、重命名输入框和隐藏 DOM 镜像都按比例换算。缩放因此不再重算布局、不再重发整张图。
- **档位是一张表，不是一个乘数。** `MindMapZoomMetrics.Step` 在 23 个档位（10、15、20、25、33、40、50、60、75、90、100、110、125、150、175、200、250、300、400、500、600、750、1000）里取上一档或下一档：相邻两档大约差四分之一，100% 是其中一档，所以任何时候都能回到自然大小。设置项由枚举 `MindMapZoomLevel` 改为 `double MindMapZoomPercent`（夹在 10 到 1000，默认 100），旧配置里的 `MindMapZoomLevel` 不再被读取。
- **很小的时候降级。** 节点在屏幕上的高度不足 22 像素时不画图标，不足 7 像素时只画卡片；描边在缩到 40% 以下前保持屏幕上的 1 像素。
- **图比视图小时居中。** 缩到很小时整张图都在视图里，没有可以拖动的余地；这时它被放在视图中间，而不是贴在左上角（`clampView`）。
- **顺带修掉一个缺陷**：放大、缩小两个动作在思维导图到达档位两端时没有匹配到分支，会落到 `LayoutCycler.Cycle` 把布局切走；现在两端各有一个不做事的分支。
- **分支配色默认开启**：`LayoutSettingsService.MindMapBranchColors` 的默认值由 `false` 改为 `true`；已经存过 `false` 的配置不会被改写。

产物：`artifacts/internal/4.3.5.1-mind-map-view-10/portable/Files.Internal_4.3.5.1_x64-portable.zip`（60,446,481 字节，SHA-256 `8197051a14a91a9cfa5b6ae8c1927ab9429fbaef0d471d3e8e73a869da3e6af4`），`RELEASE-INFO.txt` 记录提交 `d12c31ec7`。第一次打包到 `4.3.5.1-mind-map-view` 时在发布阶段失败（输出目录里有维护者解压出来的应用目录），旧产物被脚本改名为 `portable.old-df960afba98b401999f306fa976f2055`，里面的 zip 与解压目录都没有动；之后改到 `-9`（`e6a684510`）与 `-10`（`d12c31ec7`）重新打包。

发布（维护者 2026-12-07 决定）：版本号由 `4.3.5.1` 递增为 `4.3.5.2`（`e8ad382c1`，改了 `Files.App.csproj` 的四处与 `Package.appxmanifest` 的一处），用与 4.3.5.1 同一张签名证书（`D:iles-internal-build.pfx`，指纹相同）打了**便携版 + 签名安装版**，产物在 `artifacts/internal/4.3.5.2/`；`artifacts/internal/4.3.5.1-mind-map-view*` 十个旧目录已清理，只留正式产物 `4.3.5.1`。GitHub 发布：<https://github.com/wangjiati/Files/releases/tag/v4.3.5.2>（`Files Internal 4.3.5.2`，两个 zip，正文含「本版变化」与两个校验值）；分支 `mind-map-view` 已推送到 `fork`。

验证：单元测试 41/41（新增 `Step` 的档位与两端、`MindMapZoomPercent` 的夹取、默认值 100% 与配色开启）；页面脚本过了 `node --check`。虚拟机冒烟（`-9` 上 4/4：`launch`、`zoom-buttons`、`zoom-ctrl-wheel`、`branch-colors`）：档位从 100% 走到 1000% 再回到 10%，两端停住，100% 能回到；Ctrl+滚轮一格一档；分支配色默认是开。`-10` 上重跑 `zoom-buttons` 并看了 10% 的截图：整张图居中。运行器为此改了三处：缩放文本按“像百分比”找（不再只找五个旧档位）；没有滚动条的 WebView2 地图改用 WebView2 控件当视口；每个用例前的“地图必须是某层”前置条件在 WebView2 地图上改为记一条日志（视口内的行读不到整张图）。

### 对计划的偏离

- **构建与测试口径**：本机 `dotnet test` 的命名管道被机器级策略阻断，改为构建测试工程（Portable 配置）后直接运行测试 exe，并重定向临时目录；打包脚本在重定向了临时目录的环境里运行。临时目录放在 C: 用户临时目录下，不放在仓库里（R57）。
- **任务 1 的测试代码**：计划正文里的任务 1 测试仍是旧版（数组断言、`CollapseDeeperThan(1)` 的断言、`ExpandAfterLoad` 的写法），以提交里的为准（R1、R9、R10）。
- **任务 2 的期望值**：`Arrange_ClampsNodeWidths_...` 的 `a1.X` 是 440，计划里的 476 是笔误（R13）。
- **任务 5 的面板度量**：计划的规则在“重画被推迟”时会散架，收紧为四条（R21）。面板不再生成每行的连线几何，也不再带附加属性（R59、R58）。
- **任务 6 的重画**：可见序列没变时不换数据源（R23）；根行的菜单在行配对时赋值（R24、R64）。
- **任务 7 的加载**：加了单飞与 `requestedDepth`（R27）；键盘对根的处理（R28）；打开文件夹遵循“在新标签页打开”（R33）。
- **任务 8 的搜索**：`Reveal` 只在查询变化和回车跳转时调用（R46）；零命中时全部变淡（R42）；搜索框跟随当前活动的页面（R40）。
- **计划遗漏、最终审查补上的**：ListView 的双击与拖放接线（R44）；深层节点改动后的刷新（R45）；`HasItem`（R47）；云同步目录（R49）；列视图的切换分支（R52）；面板连线几何的稳定性（R43）。
- **虚拟机冒烟发现并修掉的**（计划与审查都假定“构建通过”即可）：行配对不经过 `ContainerContentChanging`，页面自己处理（R64）；视觉属性直接赋给模板元素（R58）；连线画在列表后面的画布上（R59、R60）；图标由页面排队加载（R61）；四个命令的可用状态（R62）；临时布局覆盖不被自适应布局改动（R63）；折叠时点小标签同时展开。
- **维护者报告后修的**：布局弹框用默认呈现器样式时最大宽度是 456 像素，六个布局按钮（496 像素加内边距）放不下，最后一项被裁掉；已给这个弹框单独放宽最大宽度（R65），并加了回归用例。
- **维护者 2026-12-06 的三项改动**：
  - 默认显示层级由 4 改为 3（R66）。规格 4.3、6.2、9 相应改写；单元测试改名并断言 3；运行器不再假定“默认就是 4”，改为记住滑块当前值、只在与目标深度不同时设置，`default-depth-4` 用例改为 `default-depth-3`。虚拟机里滑块会被运行器显式设置，所以“出厂默认是 3”由单元测试证明，冒烟只证明“深度 3 的图正确”。
  - 思维导图图标重画，并补上 `Layers`（R67）。原来的样式只有 `OutlineIconData` 与 `FilledIconData`，而 `ThemedIcon.IconType` 默认是 `Layered`：没有 `Layers` 时它继承默认样式的两个空图层，工具栏按钮因此是空白。新图标是自绘的左→右树形（左侧根卡片、右侧两个子卡片、折线连接），16 与 28 像素各一套，路径数据在主机上用 WPF 几何解析并渲染预览过；`Layers` 按相邻图标的写法给 Alt（填充）与 Base（轮廓）两层。虚拟机截图确认工具栏按钮与弹框按钮都不再空白。
  - 层级加载由“整层并行、整层挂树”改为按目录推进（R68）：每个目录列完就把它的子项挂到树上并画出来，随即列出它下面的文件夹；重绘按 120 毫秒合并。规格 6.2 原文本来就写着“每一层到了就画，不等全部到齐”，实现此前是整层到齐才画，这次改回规格的意图并落到目录粒度。
- **留作已知限制**：非虚拟化面板没有视口过滤，大目录下每行都会排队加载图标（2000 个文件的目录冒烟通过，但图标排队量没有测）；深层文件夹重命名后变为未加载（R55）；深层粘贴后目标文件夹的选中丢失（R53）；刷新时清单读不到会清空该文件夹（R54，与规格 6.2 一致）；导出的保存对话框在本机虚拟机里被拒绝访问（见上）。
- **维护者 2026-12-07 的决定：思维导图改由 WebView2 绘制**（R69–R75）：原生 ListView 版在几百个节点时不可用（300 个节点画出 2.3 秒、一次缩放 15 秒），而 WinUI 3 无法为 `ListView` 写自定义虚拟化面板。同一份数据在 WebView2 画布上：679 个节点画出 20 毫秒、缩放 6 毫秒，6079 个节点平移仍 60 帧/秒。原生版按维护者的要求在第一个提交就删除，不留回退；机器上没有 WebView2 运行时时提示并引导安装，不安装则不能启用思维导图。
  - 基类：按独立评审的结论新增 `WebViewLayoutPage : BaseLayoutPage`，并从 `BaseGroupableLayoutPage` 抬升 5 个与行容器无关的成员；`MindMapLayoutPage` 保留类名和成员，工具栏与四个动作不变。
  - 布局与树留在 C#（`MindMapTree`、`MindMapLayout.Arrange` 及其单元测试原样保留），宿主量文字宽度并缓存，把节点矩形发给脚本；脚本绘制、裁剪、命中测试并回报操作。
  - 交互全部经宿主复用现有行为：选中走 `SelectedItems`，右键菜单走抬升后的入口，重命名走页面内的输入框加 `CommitRenameCoreAsync`，拖到文件夹节点走 `ResolveDragTarget`，其余按键按快捷键表执行。
  - 已知缺口：把节点拖出到操作系统的文件拖放没有实现（WebView2 不产生 XAML 指针事件，`UIElement.StartDragAsync` 需要 `PointerPoint`）。
  - 自动化：页面保留一份隐藏的 DOM 镜像，但 UI 自动化只暴露视口内的行；冒烟里按行断言的用例不再适用，地图的渲染由截图与状态栏、跟踪日志证明，行级交互需要人工在虚拟机里过一遍。
- **规格书的批注**：6.1 手柄、6.2 深层刷新与折叠时的小标签、6.4 新标签页偏好与链接目录与自适应布局、6.5 显示层级、6.6 搜索细则，都以“【实现期裁决/补充】”的形式加在原文下面，原文没有改写。

### 裁决一览

| 编号 | 裁决 | 错了的代价 |
| --- | --- | --- |
| R0 | 原地建特性分支，不建 worktree | 维护者的检出停在特性分支上 |
| R1 | 显示层级为 1 时根也被折叠 | 层级 1 时看到根加第 2 层 |
| R2 | 手柄在可展开时始终可见 | 图上多一些小箭头 |
| R3 | 层级变化 = 折叠更深 + 从根展开已加载的 | 调小层级会连带展开手动收起的文件夹 |
| R4 | 左键得到空结果时，只折叠已展开的文件夹 | 无 |
| R5 | 导出测试里是 `tree.ExpandAfterLoad(node)` | 无 |
| R6 | 页面类型判断只有预览窗格 Ctrl+空格一处要算进去（R52 补了一处布局分支） | 多一个入口条件 |
| R7 | 本机用 Portable 配置构建测试工程、直接运行 exe | 只在 Msix 条件编译下出现的错误晚到打包时暴露 |
| R8 | 代码风格以仓库为准（块作用域命名空间、两行版权头） | 无 |
| R9 | 数组断言用 `CollectionAssert.AreEqual` | 无 |
| R10 | 空文件夹的可展开性测试先加载该文件夹 | 无 |
| R11 | 搜索时解除把命中扣下的文件数上限 | 命中文件夹里被扣下的文件全部显示，直到“折叠全部” |
| R12 | `IsRealDirectory` 按 `IShortcutItem` 判断 | 无 |
| R13 | `a1.X` 期望值 440 | 无 |
| R14 | 注释一律英文 | 13 行注释要翻译回去（已翻译） |
| R15 | “大小”标题的可见性用 `NegatedBoolToVisibilityConverter` | 无 |
| R16 | 卡片内部用四列 Grid | 无 |
| R17 | ListView 加 `ItemContainerStyle` | 无 |
| R18 | 根项的图标走基类现有管线 | 多余加载 |
| R19 | 加载期间不因目录更新重载，按子项路径序列去重 | 约 15 行去重逻辑 |
| R20 | 重命名期间推迟重画 | 重命名期间到达的层级要等重命名结束 |
| R21 | 面板度量规则收紧为四条 | 每次度量多一次逐项引用比较 |
| R22 | 基类 `GetAllItems()` 改为 virtual，思维导图重写 | 基类多一个 virtual 修饰符 |
| R23 | 可见序列不变时不换数据源 | 若该路径有缺陷，在虚拟机冒烟里暴露 |
| R24 | 根行菜单的赋值放在行配对时 | 无 |
| R25 | 手柄与小标签吞掉双击 | 无 |
| R26 | 回车与右键“打开”在思维导图里保持布局（单选真实目录时） | 多改一个共享动作类 |
| R27 | 层级加载单飞 + `requestedDepth` | 多约 20 行状态 |
| R28 | 键盘目标是根时保持当前选中或落到第一个非根节点 | 无 |
| R29 | 双击与单击打开对根直接返回 | 无 |
| R30 | 手柄或小标签点击后 500ms 内忽略列表级的单击/双击 | 500ms 内对别的行的真实单击被忽略 |
| R31 | 快捷方式的手动展开用 `TargetPath` | 无 |
| R32 | 缩放后对选中项 `ScrollIntoView`，不抢焦点 | 自定义面板下的滚动行为待确认（冒烟里缩放用例通过） |
| R33 | “在新标签页打开文件夹”开启时回退到通用打开 | 这些用户打开文件夹不保持布局 |
| R34 | 缩放分支里先 `UpdateLayout` 再滚动 | 一次同步布局 |
| R35 | （已被 R41 取代）折叠全部后先 `UpdateLayout` | 无 |
| R36 | 回车跳转跳过根 | 无 |
| R37 | （已被 R46 取代）搜索期间折叠全部只折起不含命中的分支 | 无 |
| R38 | 新文件的版权头用两行 MIT | 无 |
| R39 | 搜索框的按键用 `PreviewKeyDown` | 无 |
| R40 | 搜索框始终显示当前活动页面的搜索；换文件夹时搜索从头开始 | 换文件夹后要重新输入搜索词 |
| R41 | “回到根节点”滚到左上角 | 无 |
| R42 | 查询非空而零命中时全部变淡 | 整图变淡比较醒目 |
| R43 | 布局不变时沿用同一批连线几何 | 每次度量多一遍比较 |
| R44 | ListView 补上双击、拖放、焦点框、中键滚动接线 | 无（冒烟里双击、拖放接线已随用例通过） |
| R45 | 应用自己改动深层节点后刷新所在的文件夹（四个挂钩） | 出问题时四处各是一行，可逐处撤掉 |
| R46 | `Reveal` 只在查询变化和回车跳转时调用 | 新加载的、位于已折叠文件夹里的命中要按回车才出现 |
| R47 | `UpdateItemCount` 里同步 `HasItem` | 无 |
| R48 | 换源时临时退订 `SelectionChanged` | 无 |
| R49 | `IsRealDirectory` 按 `LinkKind` 判断 | 只靠重解析点属性才能识别的链接目录会被自动加载（按枚举器分类不会发生） |
| R50 | 面板未就绪时挂一次性的 `LayoutUpdated` 补画 | 三行代码 |
| R51 | 根到选中节点的连线始终高亮；选中变化只重画两条路径 | 默认多一条主题色连线 |
| R52 | 列视图的布局切换 switch 补 `MindMapView` | 一行 |
| R53 | （搁置）深层粘贴后目标文件夹的选中丢失 | 重新点一下 |
| R54 | （搁置）刷新时清单读不到会清空该文件夹 | 重新进入视图才恢复 |
| R55 | （搁置）深层文件夹重命名后变为未加载 | 多一次点击 |
| R56 | （搁置）`RefreshChildren` 自身不检查 `IsLoading`，当前不可达 | 无 |
| R57 | 打包时临时目录重定向到 C: 用户临时目录下的私有子目录 | 无 |
| R58 | 行的视觉属性由页面直接赋给模板的命名元素，不用模板绑定 | 模板改名时页面要同步改 |
| R59 | 连线画在列表后面的一层画布上，面板只负责摆放行 | 多一层画布，绘制成本与边数成正比 |
| R60 | 连线层的原点相对页面根网格测量 | 一次 `TransformToVisual` |
| R61 | 页面为还没加载图标的行排队加载；模板不再用 `x:Load` 门控图标 | 每行多一个空的图标容器 |
| R62 | 外壳页的内容页变化时，内容页上下文也发出 `PageLayoutType` | 多一次通知 |
| R63 | 存在临时布局覆盖时视为“布局已固定”，自适应布局不改它 | 带覆盖的视图不再自适应 |
| R64 | 面板在行的项变化时发出 `RowPaired`，页面补上基类容器回调做的事 | 页面重复了基类的 7 个事件挂钩 |
| R65 | 布局弹框的呈现器最大宽度放宽到 600 像素 | 弹框整体变宽（530 像素），窄窗口上可能贴到屏幕右缘 |
| R66 | 默认显示层级由 4 改为 3 | 首次进入只画 3 层，更深的层级要手动展开或调滑块 |
| R67 | 思维导图图标改为自绘的左→右树形，并补上 `Layers`（Alt 填充、Base 轮廓） | 图标与相邻布局图标的两层画法一致；`Layers` 再缺一次，工具栏按钮会回到空白 |
| R68 | 层级加载按目录推进：每个目录列完即挂树并继续列出其子目录，重绘按 120 毫秒合并 | 每个目录到达都要重画一次树，大目录下列表重建的成本随之增加 |
| R69 | 思维导图改由 WebView2 画布绘制，原生 ListView 版删除 | 需要 WebView2 运行时；拖出到系统的拖放没有实现；UI 自动化只看到视口内的行 |
| R70 | 新增 `WebViewLayoutPage` 基类，并从 `BaseGroupableLayoutPage` 抬升 5 个与行容器无关的成员 | 抬升是加法且由编译器校验调用点，但重命名、Grid、Column、分组不在冒烟覆盖里 |
| R71 | 无包身份的构建让 WebView2 用它自己选的配置目录 | 同一台机器上的多个便携版共用一个配置目录 |
| R72 | 宿主与页面之间的消息用源生成的序列化上下文 | 新增一种消息要同时登记到上下文 |
| R73 | 页面保留一份隐藏的 DOM 镜像给 UI 自动化 | 只有视口内的行会暴露，冒烟里按行断言的用例不再适用 |
| R74 | （未实现）把节点拖出到操作系统 | 思维导图里拖出不可用；拖到文件夹节点、拖入当前文件夹可用 |
| R75 | 运行器改用滚轮滚动没有滚动条的地图，并从主窗口的子窗口里读 WebView2 的树 | 自动化只覆盖到视口内的行 |
| R76 | 缩放改为视图比例：宿主按 100% 布局，页面按比例画；设置项由枚举改为 10–1000 的百分比 | 缩放不再重算布局；节点很小时只画卡片 |
| R77 | 缩放档位用一张 23 个值的表，100% 是其中一档 | 档位不是任意值；旧配置里的 `MindMapZoomLevel` 不再被读取 |
| R78 | 分支配色默认开启 | 已经存过 `false` 的配置保持关闭，需要手动打开 |
| R79 | 图比视图小时居中，不贴左上角 | 小目录的图在 100% 下也会居中，而不是贴在左上角 |
| R80 | 4.3.5.2 用与 4.3.5.1 同一张证书打安装版与便携版，并发布到 fork 的 GitHub Release（不标预览） | `releases/latest` 会指向它，内部用户会收到更新提示 |
