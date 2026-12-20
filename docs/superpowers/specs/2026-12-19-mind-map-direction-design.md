# 思维导图方向显示方式（Mind Map Direction）— 设计

## 1. 意图与背景

思维导图视图的"思维导图"结构目前只有一种方向：根节点在左，分支向右展开（`MindMapLayout.ArrangeMindMap`）。在 16:9 这类横向屏幕上，根节点偏在一侧，整张图只朝一个方向铺开，横向空间用得不充分。

`docs/superpowers/specs/2026-12-05-mind-map-view-design.md` 第 1 节把"右往左、上下、双侧"列为第一版不做的内容。现在补上其中的"向左"和"两侧"，并让方向键跟上屏幕方向。

## 2. 目标、非目标、反目标

**目标**

- "思维导图"结构支持三种方向：向右（现状）、向左、两侧。
- 方向键跟着屏幕方向走，并且能走到"显示更多"行、用键盘展开它。
- 方向为"向右"时，现有布局数值、键盘行为和导出结果都不变。

**非目标**

- 不改其他四种结构（组织架构图、树状图、鱼骨图、括号图）的方向。
- 不做上下方向。
- 不做按窗口宽高比自动切换方向。
- 不改"显示更多"行的鼠标点击行为，不让它进入选择。

**反目标**

- 两侧模式下，展开、折叠、重新列出根以下的文件夹、「全部折叠」、调整行数上限或搜索揭示导致分支换边。
- "显示更多"行进入选择，使命令作用到它背后的合成项。
- 升级后已有用户的地图发生变化。

## 3. 术语

- **方向模式**（growth）：`MindMapGrowthDirection`，取 `Right`、`Left`、`Both`。
- **侧**：分支所在的一侧。根节点不属于任何一侧。
- **分支**：根节点的一个显示子项，连同它整棵子树。
- **权重**：一个分支在两侧分配里的份量，等于它当前占的行数。被根的上限扣住、尚未显示的子项算 1，其余是它子树里可见叶子的个数。
- **键盘焦点**：方向键当前所在的节点。普通节点由选择表示；"显示更多"行不能被选中，由页面单独记录并画焦点描边。

## 4. 维护者已确定的需求

1. 三种方向：向右（现状）、向左、两侧。目的是充分利用横向屏幕，特别是 16:9。
2. 方向只对"思维导图"结构生效。
3. 两侧模式按子树大小均衡分配；只在根的子项增删时重算，展开或折叠不会让分支换边。
4. 方向键跟着屏幕方向走：指向子节点的一侧进入分支，反方向返回父级或折叠。
5. 方向键能走到"显示更多"行；按朝子节点方向的方向键展开它；展开后焦点落在第一个新显示的项目上。

## 5. 由助手提出的设计（需要维护者确认）

1. 默认方向是"向右"，已有用户升级后地图不变。
2. 两侧模式把前一半子项放在右边、后一半放在左边，分界点让左右权重最接近；两侧各自围绕根节点垂直居中，根节点在整张图的垂直正中；根节点左右各有一个展开手柄。
3. 单侧模式下根节点仍在第一行（顶部）；展开手柄画在子节点那一侧，所以"向左"时手柄在卡片左边。
4. 上下键、Home、End 仍按绘制顺序走，两侧模式下可能跨到另一侧；End 落在最后一个可见节点上，它可能是"显示更多"行。
5. "显示更多"行不进入选择，键盘焦点用和选中一样的描边单独表示；任何选择变化都清掉这个焦点。
6. "定位到根"和"滚到顶部"都把视图移到根节点：单侧模式滚到根所在的角（向右是左上，向左是右上），两侧模式把根放在视图正中；切换方向后自动定位到根。
7. 工具栏的"方向"菜单在非"思维导图"结构下置灰。
8. 两侧模式里，根的"显示更多"行跟随它前面最后一个真实子项所在的一侧。

## 6. 行为规格

### 6.1 方向模式与布局

新枚举 `MindMapGrowthDirection`（`src/Files.App/Helpers/MindMap/MindMapGrowthDirection.cs`）：

- `Right`：根在左，分支向右（现状）。
- `Left`：根在右，分支向左。
- `Both`：根居中，分支分在两侧。

`MindMapLayout.Arrange` 参数最多的那个重载增加两个参数：`MindMapGrowthDirection growth` 和 `IReadOnlyList<bool>? leftBranches`。现有三个重载原样保留，以 `Right` 和 `null` 委托到新重载，现有调用和测试不变。其他结构忽略这两个参数。

`leftBranches` 与 `tree.GetShownChildren(tree.Root)` 一一对应，`true` 表示该分支画在左边，只在 `Both` 下读取。它为空或数量不符时，按全部在右处理。

**向右**：布局与现在完全相同，同样的列、行和坐标。

**向左**：向右布局的镜像。每个节点 `X' = 总宽 - X - 节点宽`，`CenterX' = 总宽 - CenterX`；连线从父节点左边缘到子节点右边缘；总宽和总高不变。

**两侧**：

- 每一侧只包含自己分支的节点。列宽按该侧各层最宽的节点计算，根节点的宽度两侧共用。每一侧可见的叶子按绘制顺序各占一行。
- 第 L 层（L ≥ 2）离根内侧边缘的距离 = `ColumnGap` + Σ（l 从 2 到 L-1，该侧第 l 层列宽 + `ColumnGap`）。右侧节点的 `X` = 根右边缘 + 距离；左侧节点的 `X` = 根左边缘 − 距离 − 节点宽。
- 一侧的宽度 = 该侧所有层里"距离 + 列宽"的最大值，没有分支的一侧为 0。根的 `X` = `Padding` + 左侧宽度；总宽 = `Padding` + 左侧宽度 + 根宽 + 右侧宽度 + `Padding`。
- 父节点仍在它的第一个和最后一个显示子项的正中。
- 行数 = 两侧可见叶子数的较大者，至少为 1。根的 `CenterY` = `Padding` + 行数 × `RowHeight` / 2。每一侧整体上下偏移（行数 − 该侧可见叶子数）× `RowHeight` / 2，使两侧都围绕根垂直居中。总高 = `Padding` × 2 + 行数 × `RowHeight`。
- `rootAtTop` 在两侧模式下不起作用。
- `LeafCount` 是两侧可见叶子数之和。
- 连线：右侧从父节点右边缘到子节点左边缘，左侧从父节点左边缘到子节点右边缘；根同样按侧。

根没有子项时，三种方向都只画根，根的 `X` 都是 `Padding`。

### 6.2 两侧模式的分配

新类 `MindMapBranchSides`（`src/Files.App/Helpers/MindMap/MindMapBranchSides.cs`），页面持有一个实例：

- `IReadOnlyList<bool> Of(MindMapTree tree)`：返回与 `tree.GetShownChildren(tree.Root)` 一一对应的分配，`true` 表示在左。
- `bool IsLeft(MindMapNode node)`：节点所属的分支在哪一侧。根节点和找不到的节点返回 `false`。

**什么时候重算**：只在根的真实子项序列（`tree.Root.Children`，按节点引用逐项比较）变了的时候。变的情况只有两种：新会话（新树），根的子项被重新列出（增删或顺序变化）。

以下情况都不重算，分支不换边：展开或折叠根以下的文件夹；重新列出根以下的文件夹；「全部折叠」；文件行数或文件夹行数上限变化；搜索揭示；根的"显示更多"行出现、消失或被展开。

**怎么算**：按顺序遍历根的真实子项，每个子项的权重见第 3 节。取 k，使前 k 个的权重和与后 n−k 个的权重和之差最小，一样时取较大的 k。前 k 个在右，其余在左。n = 1 时在右。

**怎么用**：分配按真实子项保存。`Of(tree)` 对根的每个显示子项给出侧：

- 真实子项用它保存的侧，包括重算之后才被放开上限显示出来的子项。
- "显示更多"行不在真实子项里，它跟随前面最后一个真实显示子项的侧；前面没有真实显示子项时在右。

页面在 `Both` 下把 `sides.Of(tree)` 传给布局，把 `sides.IsLeft` 传给键盘导航；其他方向不读它。

### 6.3 手柄与卡片

"思维导图"结构下，展开手柄画在子节点所在的一侧：

- 向右：右边缘（现状）。
- 向左：左边缘。
- 两侧：根左右各一个，其余节点按所在侧。

其他结构不变，手柄仍在右边缘。

卡片内容的位置（`MindMapLayoutPage.BuildNode`）：

- 右边缘手柄：现状。
- 左边缘手柄：`HandleLeftX = X + 10`；图标和名称整体右移"手柄宽 22 + 间距 14"，没有手柄时不动；名称可用宽度相应减少。
- 两侧模式下根有两个手柄，卡片要宽出 22 + 14，`NaturalWidth` 对这种节点多算这一段。

`MapNode` 增加三个字段：`bool HandleLeft`、`double HandleLeftX`、`bool Focused`。

`map.js`：

- 命中：右边缘手柄的判定不变（`mapX >= handleX`）；左边缘手柄是 `mapX <= handleLeftX + 22`；先判手柄，再判名称和图标。
- 绘制：左边缘手柄画在 `handleLeftX`，折叠时的箭头朝左；右边缘手柄不变。
- 无障碍镜像：折叠时左边缘手柄显示 `◂`，右边缘显示 `▸`。
- 焦点描边：`node.selected || node.focused` 画选中描边；拖拽仍只认 `node.selected`。

`MindMapSvgExporter` 同样画左边缘手柄和朝左的箭头。

### 6.4 键盘导航

`MindMapNavigation.Move(tree, current, direction, growth = Right, isLeftBranch = null)`。`Neighbor` 不再跳过"显示更多"行，现有测试 `Move_SkipsTheShowMoreRows` 改为断言会停在它上面。

新方法 `GoesIntoBranch(tree, current, key, growth, isLeftBranch)`：只对左右键有意义，返回这个键是否指向当前节点的子节点。

- `Right` 模式：右键是"进入"，左键是"返回"。
- `Left` 模式：相反。
- `Both` 模式：根节点上，右键指向右侧第一个子项，左键指向左侧第一个子项；其他节点看它所属分支在哪一侧，朝那一侧的键是"进入"。
- `isLeftBranch` 为空时按全部在右。

"进入"：折叠且可展开的文件夹返回 `null`（请求就地展开）；否则到第一个显示子项；没有子项返回 `null`。"显示更多"行不是文件夹，"进入"返回 `null`。

"返回"：已展开的文件夹返回 `null`（请求就地折叠）；否则到父节点。"显示更多"行到父节点。

上下键、Home、End 按绘制顺序走，不跳过"显示更多"行。Home 到根，End 到最后一个可见节点。

页面 `NavigateAsync`：

- 当前节点是键盘焦点（见 6.5），没有焦点时是选中的节点。
- `Move` 返回 `null` 时：焦点在"显示更多"行且是"进入"键，展开它（见 6.5）；否则"进入"键加折叠的文件夹，就地展开；"返回"键加已展开的文件夹，就地折叠。
- 走到根：除 Home 外保持选择不变（现状）。
- 走到普通节点：选中它并滚动到它（现状）。走到"显示更多"行：见 6.5。
- 没有当前节点时：上下键和 Home 到第一个非根节点，End 到最后一个非根节点，它可能是"显示更多"行。
- `IsMapDirectionKey` 改用"当前节点"判断。

### 6.5 "显示更多"行的键盘焦点

页面字段 `focusedMore`（`MindMapNode?`）：方向键停在"显示更多"行上时记录它，其他时候为 `null`。

- 它不进入选择。走到它时先清空选择，再记录 `focusedMore`，发 `focus` 消息（新的 `FocusMessage(string Type, int Id)`，id 为 −1 表示清除），滚动到它，并让地图获得键盘焦点。
- `OnSelectionChanged` 里清掉 `focusedMore` 并通知页面。任何选择变化都让键盘焦点回到选择上。
- 重新绘制时 `MapNode.Focused = (node == focusedMore)`。`focusedMore` 不再可见（`Index < 0`）或换了树时视为 `null`。
- 鼠标点"显示更多"行：行为不变，展开它，不改选择和焦点。
- 键盘展开：`tree.ShowAllFolders(folder)` 或 `tree.ShowAllFiles(folder)` 之后，选中"第一个新显示的项目"，也就是该文件夹子项里第 `FolderCap + 1` 个文件夹或第 `FileCap + 1` 个文件（`MindMapTree` 加一个方法返回它）；清掉 `focusedMore`，滚动到它。鼠标展开不做这一步。
- 焦点在"显示更多"行时："进入"键展开；"返回"键到父文件夹；上下键、Home、End 照常走。

### 6.6 滚动与"定位到根"

`ScrollToTop()` 和 `ScrollToRoot()` 按当前方向把视图移到根节点：

- 向右：发 `scrollTo(0, 0)`，与现在完全相同。
- 向左：发 `scrollTo(总宽, 0)`。页面脚本的 `clampView` 把它收到地图右上角，根在右上。
- 两侧：发 `scrollToNode`（根的 `Index`，`Center` 为真），把根放在视图正中。

`ScrollToNodeMessage` 增加 `bool Center`。`map.js` 的 `scrollToNode(id, center)` 在 `center` 为真时把节点中心放到视图中心，再 `clampView`；为假时保持现在的最小滚动。`ScrollItemIntoView` 仍用最小滚动。

总宽取最近一次布局的结果（`sentLayout.Width`）；还没有布局时什么都不做。

切换方向后重新绘制，然后定位到根。

页面脚本还没发 `ready` 时的定位请求被记住，`ready` 之后补发，这样第一次打开"向左"或"两侧"时根节点就可见。

### 6.7 工具栏与设置

- `ILayoutSettingsService.MindMapDirection`（类型 `MindMapGrowthDirection`），默认 `Right`，按 long 存取，写法同 `MindMapStructure`。
- 工具栏 `MindMapTools` 里、"结构"按钮之后加"方向"按钮：`MenuFlyout` 加三个 `RadioMenuFlyoutItem`，`Tag` 分别是 `Right`、`Left`、`Both`；菜单打开时按当前设置勾选，点击写设置，写法同 `MindMapStructureItem_Click`。
- 按钮的 `IsEnabled` 绑定 `NavigationToolbarViewModel` 的新属性（思维导图布局且结构为"思维导图"），结构或布局变化时通知。
- 页面 `LayoutSettingsChanged` 对 `MindMapDirection` 重新绘制并定位到根。
- 新字符串加到 en-US 和 zh-Hans 的 `Resources.resw`：`MindMapDirection`（Direction / 方向）、`MindMapDirectionRight`（Right / 向右）、`MindMapDirectionLeft`（Left / 向左）、`MindMapDirectionBoth`（Both sides / 两侧）。其他语言由 Crowdin 同步。

### 6.8 导出

SVG 和 PNG 来自发给页面的同一份地图消息，自动跟随方向；Markdown 导出不变。

## 7. 技术约束与已知事实

**接入点**

| 文件 | 已知事实 |
| --- | --- |
| `src/Files.App/Helpers/MindMap/MindMapLayout.cs` | `Arrange` 有三个重载；`ArrangeMindMap` 用 `Measure`、`Columns`、`Rows`、`Place`；曲线连线的控制点在两个端点 x 的中点，镜像后仍是镜像曲线；`LeafCount` 只被测试用到 |
| `src/Files.App/Helpers/MindMap/MindMapTree.cs` | `Visible` 是先序列表，`Index` 是节点在其中的位置；`GetShownChildren` 给出显示子项，末尾可能带"显示更多"行；`ShowAllFolders`、`ShowAllFiles` 放开上限；`Refresh` 让失效的"显示更多"节点 `Index` 变回 −1 |
| `src/Files.App/Helpers/MindMap/MindMapNode.cs` | `IsMore`、`IsMoreFiles`、`IsMoreFolders`、`IsExpandable`、`IsExpanded`、`IsFolder` |
| `src/Files.App/Helpers/MindMap/MindMapNavigation.cs` | 方向键枚举已经叫 `MindMapDirection`，所以新枚举叫 `MindMapGrowthDirection`；`Move` 按方向键给出下一个节点；`Neighbor` 跳过 `IsMore` |
| `src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs` | `RenderMapCore` 调 `Arrange`、`BuildNode`、`NaturalWidth`；`NavigateAsync`、`IsMapDirectionKey`、`GetUnselectedTarget`、`OnSelectionChanged`、`ScrollToTop`、`ScrollToRoot`、`ShowMore`、`LayoutSettingsChanged`；`OnWebMessageCore` 处理 `ready` |
| `src/Files.App/Views/Layouts/WebViewLayoutPage.cs` | 选择由 `SetSelection`、`ClearSelection`、`SendSelection`、`OnSelectionChanged` 管理；`FocusSelectedItems` 滚动到选中项并让视图获得焦点；`Send` 在视图没就绪时丢弃消息；只有 `MindMapLayoutPage` 一个派生类 |
| `src/Files.App/Views/Layouts/WebViewMessages.cs` | `MapNode`、`MapMessage`、`ScrollToNodeMessage`；`WebViewMessageContext` 是源生成的 JSON 上下文，属性用驼峰命名 |
| `src/Files.App/Assets/MindMapWeb/map.js` | `hit`、`drawCard`、`trace`、`buildMirror`、`scrollToNode`；消息 `map`、`select`、`scrollTo`、`scrollToNode`；`scrollTo(x, y)` 先设视图再 `clampView`，`scrollToNode` 是最小滚动，节点已可见时不动 |
| `src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs` | 按 `MapNode` 的坐标画卡片和手柄 |
| `src/Files.App/Data/Contracts/ILayoutSettingsService.cs`、`src/Files.App/Services/Settings/LayoutSettingsService.cs` | `MindMapStructure` 按 long 存取，默认 `MindMap` |
| `src/Files.App/UserControls/Toolbar.xaml`、`Toolbar.xaml.cs`、`src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs` | `MindMapTools` 在思维导图布局下加载；`MindMapStructureButton` 的菜单写法；`CheckMenuItems` 按 `Tag` 勾选；`IsMindMapLayout` 和设置变化通知 |
| `src/Files.App/Strings/en-US/Resources.resw`、`src/Files.App/Strings/zh-Hans/Resources.resw` | 现有 `MindMapStructure*`、`MindMapTheme*` 字符串的位置和写法 |
| `tests/Files.App.UnitTests/MindMap/` | `MindMapLayoutTests`、`MindMapStructureTests`、`MindMapNavigationTests`、`MindMapSettingsTests`、`MindMapSvgExporterTests`、`MindMapTreeTests` |

**数值**

- `MindMapZoomMetrics.Natural`：`RowHeight` 32、`NodeHeight` 28、`ColumnGap` 56、`Padding` 24、`MinColumnWidth` 64、`MaxColumnWidth` 240。
- 卡片内容：左右内边距各 10，图标后间距 7，名称后间距 14，手柄 22 × 22。`NaturalWidth` = 20 + 21 + 图标 + 名称 + 手柄 + 2。

**构建与验证**

- `msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`。
- 单元测试在 `tests/Files.App.UnitTests`；本机 `dotnet test` 的 IPC 被策略阻断，需要独立宿主或换机。
- UI 冒烟只能在虚拟机里做。

## 8. 留给建造者决定的部分

- "方向"按钮的图标字形。
- `ArrangeMindMap` 内部的代码组织（镜像怎么实现），只要 6.1 的数值成立。
- 键盘导航 API 的具体形状（`GoesIntoBranch` 的名字和参数形式），只要 6.4 的行为成立。
- 单元测试用例的具体写法。

## 9. 验收清单

- 向右：现有 `MindMapLayoutTests`、`MindMapStructureTests` 的断言不改即通过；`MindMapNavigationTests` 只有"跳过显示更多"那条改成新行为。
- 向左：根在右，子项在左，连线从父节点左边缘到子节点右边缘；总宽和总高与向右相同。
- 两侧：根水平位于左右两侧之间、垂直位于整体正中；左分支的节点全在根左边，右分支的节点全在右边；展开、折叠、重新列出根以下的文件夹、「全部折叠」、调整行数上限、搜索揭示、根的"显示更多"行展开都不换边；根的子项增删后重算。
- 手柄：向左时在卡片左边，两侧时根左右各一个；点击判定和 SVG 导出与画法一致。
- 键盘：向左模式左键进入分支、右键返回；两侧模式按所在侧；方向键能停在"显示更多"行，"进入"键展开后选中第一个新项目；"显示更多"行从不出现在选择里。
- 滚动：向右时"定位到根"仍是回到 (0, 0)；向左时回到地图右上角；两侧时把根放到视图正中；切换方向后根可见；第一次打开"向左"或"两侧"时根可见。
- 设置：默认向右；切换后重启仍在；非"思维导图"结构下方向按钮置灰。
- 构建通过；打包和虚拟机冒烟按 `AGENTS.md`。
---

## 执行期修订（2026-12-20，待维护者确认）

实现与上面规格的偏离，以实际代码为准（分支 `mind-map-direction`，最终提交 `e1fded318`）：

- **初始加载完成时再分一次（D6，待确认）。** 页面每个会话只列一次根，而且在第二层加载之前，所以第一次分配时每个分支的权重都是 1。实现里在会话第一轮层级加载完成时调用 `MindMapBranchSides.Rebalance(tree)`，按真实行数再分一次，之后严格遵守"不换边"。这改动了第 4 节第 3 条和反目标的字面：多出一次发生在加载时刻的重算。不想要的话，删掉 `Rebalance` 的调用和页面字段 `initialLevelsPending`（`MindMapLayoutPage.xaml.cs` 的 `StartSessionCore` 与 `LoadLevelsAsync`）即可。
- **两侧模式下显示的分支全在右时仍走两侧公式。** 根垂直居中，而不是回到向右布局的"根在第一行"。
- **根的左边缘手柄**只在至少有一个分支画在左边时才画；只有左边缘手柄的节点不为右边缘手柄留 22 像素。
- **首次打开定位到根。** 外壳的"滚到顶部"先于页面会话执行，所以页面在布局切换和列举完成两条进入路径上定位到根；目录更新导致的重启不定位。
- **根锚定。** 向左或两侧时地图变宽，`MapMessage.AnchorRoot` 让画布按根的位移平移视图，根留在原位。
- **页面脚本每次发 `ready` 都定位到根**，文档重载后也是。
- **键盘。** 其他四种结构的键盘一律按向右；方向键能停在根自己的"显示更多"行上，按返回键没有变化。
- **重命名框**在带左边缘手柄的卡片上按名称区算宽度。

虚拟机清单在第 9 节之外加验：两侧模式下只有 20 个文件的文件夹（初始样子，以及点"显示更多"前后的变化）；慢盘上初始加载完成时的换边；向左或两侧首次打开以及页面重载后根是否可见；键盘停在"显示更多"行后点空白处；带左边缘手柄的卡片上重命名。