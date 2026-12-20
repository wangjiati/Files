# 思维导图时间轴结构（Mind Map Timeline）— 设计

日期：2026-12-19。状态：待维护者批准。

## 1. 意图与背景

维护者原话：按修改时间看最近改哪些文件夹和文件。

现有五种结构都按目录层级摆放节点，没有一种能一眼看出"最近动过什么"。本设计在思维导图视图里加第六种结构"时间轴"：把当前文件夹里的文件夹和文件按时间排在一根轴上，每个项目的时间标在轴上；时间可以在"修改时间"和"创建时间"之间切换。

时间轴只表达一层。点开一个节点后，它的子级按思维导图的画法挂在这个节点下面。

## 2. 目标、非目标、反目标

**目标**

- 第六种结构"时间轴"，与现有五种并列，可切换，四个新设置可持久化。
- 轴上只放当前文件夹的子项（文件夹和文件混排），按所选时间从新到旧排列。
- 每个轴上项目在轴上标出时间；卡片保持单行，与其他结构相同。
- 时间轴在"修改时间"和"创建时间"之间可切换。
- 默认横向，可切换成竖向。
- 时间从新到旧可以沿轴的两个方向走：横向从左到右或从右到左，竖向从上到下或从下到上。
- 项目可摆在轴的上侧、下侧或上下两侧，由用户选。
- 轴上项目数量有上限，超出的折成"显示更多"，与现有文件夹、文件的"显示更多"是同一套机制。
- 轴的长度由画出来的项目和它们的时间文字决定，不按时间跨度拉开；没有项目的空档不占长度。
- 展开、折叠、选中、右键、重命名、拖放、搜索、导出与现有结构一致。

**非目标**

- 不按真实时长等比例摆放。
- 时间轴不表达层级：轴上只有一层，子级靠展开。
- 不自动加载根以下的层级；"显示层级"在时间轴下只影响"展开全部"。
- 不改其他五种结构的行为，不改树的上限、"显示更多"和现有设置。
- 不做轴上的范围标签（如"最近 3 天"）和断轴标记。
- 不改 Markdown 导出的格式。

**反目标**

- 撑开巨大一张：项目很多或时间跨度很长时，图的长度和高度只由项目数量、卡片大小和时间文字宽度决定。
- 轴上项目的先后顺序和它们的时间不一致。
- 时间文字和连接线、卡片、其他时间文字重叠。
- 展开后的子级与思维导图画法不一致（父在左、子在右、父在子项正中、曲线连线）。
- 切换结构、切换时间轴或目录更新时丢掉用户已展开的子级。

## 3. 术语

| 术语 | 含义 |
| --- | --- |
| 轴 | 一根直线，根节点在轴头，项目沿轴排列 |
| 轴上项目（一级项目） | 根节点的显示子项里的真实项目（文件夹或文件），不含"显示更多"行 |
| 刻度 | 项目在轴上的点，连接线从这里伸向卡片 |
| 时间标签 | 刻度旁的时间文字 |
| 子级块 | 一个轴上项目展开后的整棵子树，按思维导图画法排好的矩形 |
| 侧 | 横向时是轴的上侧和下侧，竖向时是轴的右侧和左侧 |
| 走向 | 时间从新到旧沿轴走的方向：横向从左到右或从右到左，竖向从上到下或从下到上 |
| 时间 | 所选时间轴（修改时间或创建时间）下的时间值 |

## 4. 维护者已确定的需求

| 编号 | 需求 | 原话 |
| --- | --- | --- |
| R1 | 用途是按修改时间看最近改过哪些文件夹和文件 | "按修改时间看最近改哪些文件夹和文件." |
| R2 | 它是思维导图的一种结构 | "它属于思维导图的一种结构" |
| R3 | 时间按创建时间或修改时间，可切换 | "时间按照创建时间或修改l时间, 可切换时间轴" |
| R4 | 上限和"显示更多"与现有文件夹、文件的设计一样 | "跟显示更多文件夹,更多文件一样的设计" |
| R5 | 轴的时间范围不写死，按数据动态算 | "这个长度范围不好定死多久, 得动态算. 有些文件夹短时间修改特别多." |
| R6 | 不要撑开巨大一张 | "总总之不要撑开巨大一张;" |
| R7 | 时间轴只摆一层，点开后与思维导图一样，要显示子级 | "时间轴无法表达子节点和子文件夹. 子节点点开之后跟思维导图一样了.要显示子级;" |
| R8 | 默认横向，用户可切换成竖向 | "默认横向显示, 可用让用户去切换成竖向显示;" |
| R9 | 项目可由用户选摆在上、下或上下两侧 | "文件夹或文件可以让用户选摆放在上或下或上下两侧." |
| R10 | 轴上默认只画最近的项目，这批项目跨多长时间轴就多长，更早的折成"显示更多"，大空档不按真实时长拉开 | 助手复述后维护者确认："轴长度理解对" |
| R11 | 时间从新到旧；横向从左到右或反过来从右到左，竖向用上下表示远近 | "时间轴方向最近到之前的方式 左右到右或反过来右到左;如果竖向排列则是上下标识远近." |
| R12 | 时间标在轴上 | "标在轴上" |

## 5. 由助手提出的设计（需要维护者确认）

1. 根在轴头，最新的项目紧挨着根，往外越来越旧，"显示更多"行在轴的末端。
2. "从左到右或从右到左"按"两个方向都支持、用户可切换"理解：加一个"走向"设置，默认从左到右（竖向默认从上到下）。如果只需要一个方向，删掉这个设置即可。
3. 时间标签在卡片所在的一侧、紧挨轴线：横向时在连接线脚边（轴与卡片之间），竖向时在卡片靠轴一角的外面。字号小一号、淡一些。
4. 默认位置是"上下两侧"交替，最省长度；默认时间轴是"修改时间"；默认方向是横向。
5. 竖向时"上侧"对应"右侧"、"下侧"对应"左侧"（把横向图顺时针转 90°），菜单文字随之换成"右侧 / 左侧 / 两侧"。
6. 展开后的子级块向右生长；竖向时左侧分支的块向左生长，是思维导图的镜像；横向"从右到左"时所有块向左生长。块整体放在轴的一侧，不越过轴。
7. "显示更多"行排在轴的末端之后，与轴线对齐，不占上侧或下侧。
8. 进入时间轴时不自动加载根以下的层级；切换结构时保留已展开的子级。
9. 目录内容变化时，时间轴只重排根的子项并重绘，不重启会话。
10. "显示更多"一次放开全部，与现有设计一致；放开后轴会变长，这是用户主动操作的结果。
11. 时间未知的项目排在最后，时间标签显示"—"。

## 6. 行为规格

### 6.1 结构与入口

- `MindMapStructure` 末尾追加 `Timeline`（`src/Files.App/Helpers/MindMap/MindMapStructure.cs`）。枚举按 long 持久化，只能追加。
- `MindMapLayout.Arrange` 增加 `MindMapStructure.Timeline` 分支；现有三个重载原样保留。
- 工具栏"结构"菜单加第六项，`Tag="Timeline"`。
- 时间轴自己的四个按钮（时间、方向、走向、位置）只在结构为时间轴时出现。

### 6.2 根的子项顺序、上限与"显示更多"

- 时间轴结构下，页面把根的子项按所选时间**从新到旧**排序后再交给树：先按文件夹现有的排序设置排（`SortingHelper.OrderFileList`），再做一次稳定的时间降序排序，时间相同的项目保持文件夹排序的相对顺序。根以下的层级仍按文件夹的排序设置，不按时间。
- 排序键是 `ListedItem.ItemDateModifiedReal` 或 `ItemDateCreatedReal`（`DateTimeOffset`）。
- 树的文件夹上限、文件上限和"显示更多"行原样生效。`GetShownChildren` 按子项顺序取前 `FolderCap` 个文件夹和前 `FileCap` 个文件，所以轴上画的是最近的 `FolderCap` 个文件夹和最近的 `FileCap` 个文件（默认各 8 个，可在"布局"面板调到各 100 个），其余折成"更多文件夹""更多文件"两行。
- 轴上项目的顺序就是 `GetShownChildren(tree.Root)` 的顺序，布局不再排序。"显示更多"行跟在真实项目后面。
- 时间未知（`ItemDate*Real` 为 `default`、`DateTimeOffset.MinValue`，或早于 1601-01-01）的项目排在最后。

### 6.3 布局：轴、刻度、时间标签与两侧

新枚举（`src/Files.App/Helpers/MindMap/`）：

- `MindMapTimelineOrientation { Horizontal, Vertical }`
- `MindMapTimelinePlacement { Top, Bottom, Both }`
- `MindMapTimelineFlow { Forward, Backward }`：顺向是横向从左到右、竖向从上到下，逆向相反。
- `MindMapTimeAxis { Modified, Created }`（页面用，布局不用）

`MindMapLayout` 增加一个带时间轴选项的重载：方向、位置、走向，以及一个量时间标签宽度的函数 `labelWidth`（对没有标签的节点返回 0）。现有重载以横向、两侧、顺向、空标签宽度委托到它。

数值（100% 缩放下的自然度量）：

| 名称 | 值 | 含义 |
| --- | --- | --- |
| `Stem` | 24 | 轴到块的最近边 |
| `AxisTail` | 16 | 轴越过最后一个刻度后的尾巴 |
| `MinTickSpacing` | 28 | 相邻刻度的最小间距 |
| `SiblingGap` | 16 | 同侧相邻两块之间（现有私有常量） |
| `LabelGap` | 4 | 时间标签与轴、连接线、卡片之间的空隙 |
| 时间标签字号 | `zoom.FontSize − 2` = 12 | |
| 时间标签高 | `zoom.FontSize + 2` = 16 | |

卡片都是单行，高 `zoom.NodeHeight`。

侧：`Top` 全部在第一侧（上 / 右），`Bottom` 全部在第二侧（下 / 左），`Both` 从第一侧开始交替。

**横向、顺向**（轴沿 +x，根在左）：

- 上侧伸展 = max(根卡片高 / 2, 上侧各项的 `Stem` + 块高)，下侧同理；`axisY = Padding + 上侧伸展`。
- 根：`X = Padding`，`CenterY = axisY`。
- 第一个项目的卡片左边缘 = `Padding + 根宽 + SiblingGap`，刻度在卡片水平正中。之后每个项目的刻度 `tickX_i = max(该侧游标 + cardW_i / 2, tickX_{i−1} + stagger)`，其中 `stagger = max(MinTickSpacing, (cardW_{i−1} + cardW_i) / 4 + SiblingGap / 2)`；卡片左边缘 = `tickX_i − cardW_i / 2`；放置后该侧游标 = `max(卡片左边缘 + 块宽 + SiblingGap, tickX_i + LabelGap + 标签宽 + LabelGap)`。
- 时间标签：左对齐，X = `tickX_i + LabelGap`，宽 = 标签宽，高 = 标签高；上侧项目的 Y = `axisY − LabelGap − 标签高`，下侧项目的 Y = `axisY + LabelGap`。标签落在轴与卡片之间的空隙里、连接线的右边。
- 轴线：从 (Padding + 根宽, axisY) 到 (最后一个刻度 + max(AxisTail, LabelGap + 最后一个标签宽 + LabelGap), axisY)。没有真实项目时不画。
- 连接线：每个真实项目一条，从 (tickX_i, axisY) 到卡片靠轴的边。
- "显示更多"行：从轴线末端 + SiblingGap 起沿轴依次排开，垂直居中于轴线。
- 总宽 = 最右边缘 + Padding；总高 = Padding + 上侧伸展 + 下侧伸展 + Padding。

**竖向、顺向**（轴沿 +y，根在上）：

- 左侧伸展 = max(根宽 / 2, 左侧各项的 max(`Stem` + 块宽, `LabelGap` + 标签宽))，右侧同理；`axisX = Padding + 左侧伸展`。
- 根：`Y = Padding`，`CenterX = axisX`。
- 第一个项目的卡片上边缘 = `Padding + 根高 + 标签高 + 2 × LabelGap`，刻度在卡片垂直正中。之后每个项目的刻度 `tickY_i = max(该侧游标 + cardH / 2, tickY_{i−1} + stagger)`，其中 `stagger = max(MinTickSpacing, (cardH_{i−1} + cardH_i) / 4 + SiblingGap / 2)`；卡片上边缘 = `tickY_i − cardH / 2`；放置后该侧游标 = 卡片上边缘 + 块高 + max(SiblingGap, 标签高 + 2 × LabelGap)。
- 时间标签：Y = `卡片上边缘 − LabelGap − 标签高`；右侧项目左对齐，X = `axisX + LabelGap`；左侧项目右对齐，X = `axisX − LabelGap − 标签宽`。标签在卡片靠轴一角的外面、连接线的上方。
- 轴线：从 (axisX, Padding + 根高) 到 (axisX, 最后一个刻度 + AxisTail)。
- 连接线：每个真实项目一条，从 (axisX, tickY_i) 到卡片靠轴的边。
- "显示更多"行：从轴线末端 + SiblingGap 起沿轴依次排开，水平居中于轴线。
- 总宽 = Padding + 左侧伸展 + 右侧伸展 + Padding；总高 = 最下边缘 + Padding。

**走向**：逆向不另算一套布局，而是把顺向的结果整图镜像。横向镜像时，每个节点 `X' = 总宽 − X − 宽`、`CenterX' = 总宽 − CenterX`，连线的每个坐标点（含 `Points` 和 X1、X2）的 x 取 `总宽 − x`，时间标签 `X' = 总宽 − X − 标签宽` 且对齐方式取反。竖向镜像时对 y 做同样的事，时间标签的对齐方式不变。总宽和总高不变，所有不重叠的关系都保持。

结果仍满足：刻度沿轴的方向严格递增（每个刻度至少比前一个远 `MinTickSpacing`），轴上的先后顺序就是时间顺序；`Nodes` 与 `tree.Visible` 一一对应（按 `node.Index`），包括"显示更多"行；同一棵树两次布局结果相同；`LeafCount` 是没有显示子项的可见节点数。

### 6.4 子级块

- 块内布局与思维导图完全相同：每层一列（列宽取该层最宽的节点，夹在 `MinColumnWidth` 和 `MaxColumnWidth` 之间），列间距 `ColumnGap`；每个叶子占一行（`RowHeight`）；父节点在第一个和最后一个显示子项的正中；`rootAtTop` 不起作用。
- 横向顺向：所有块向右生长。竖向：右侧的块向右生长，左侧的块是镜像——每个节点 `X' = 块右边缘 − X − 宽`，`CenterX' = 块右边缘 − CenterX`，连线从父节点左边缘到子节点右边缘。横向逆向：整图镜像后所有块向左生长。
- 块里的连线是 `Curve`，和思维导图一样。

### 6.5 卡片、手柄与时间标签

- 卡片：所有节点都是单行卡片，与其他结构相同。`NaturalWidth` 不变，只有左边缘手柄的节点要加宽"手柄宽 22 + 间距 14"。
- 时间标签文本：优先用条目已有的 `ItemDateModified` / `ItemDateCreated`（与详细列表同一套格式）；为空时用 `ItemDate*Real` 按 `yyyy-MM-dd HH:mm` 格式化；时间未知时显示"—"。页面用 `MeasureName(文本, Normal, FontSize − 2)` 量宽度，交给布局。
- 时间标签的位置由布局给出：`MindMapLayoutResult` 增加 `IReadOnlyList<MindMapLabel> Labels`（带默认值，其他结构为空），`MindMapLabel(MindMapNode Node, double X, double Y, double Width, double Height, bool AlignEnd)`。页面填上文本，随地图消息发给脚本：新记录 `MapLabel(double X, double Y, double W, double H, string Text, bool End)`，加在 `MapMessage` 末尾，带默认值（空数组）。
- 手柄在卡片朝向子级的一边，默认在右边缘。竖向左侧分支的节点、横向逆向时的所有节点，手柄在左边缘：`HandleLeftX = X + 10`，图标和名称整体右移"手柄宽 22 + 间距 14"（没有手柄时不移），名称可用宽度相应减少，折叠时箭头朝左。`MapNode` 增加 `bool HandleLeft` 和 `double HandleLeftX`。这与 `2026-12-19-mind-map-direction-design.md` 6.3 是同一能力，字段名固定为 `HandleLeft` 和 `HandleLeftX`。实现时先看 `MapNode` 里有没有这两个字段：已经有（方向功能先落地）就复用它的命中、绘制和 SVG 输出；没有就按这里加，绘制与该设计 6.3 相同。时间轴先落地时，方向功能之后复用同一组字段。
- 命中判定不变，时间标签不参与命中。悬停提示不变。
- 页面和布局用同一条规则判断一个节点是否在左侧分支：结构是时间轴、方向是竖向、该节点所属轴上项目在 `GetShownChildren(root)` 的真实项目里排第几、位置是哪一个。横向逆向时所有节点都算左侧。建议把它做成 `MindMapLayout` 的一个静态方法，两边都调它。

### 6.6 轴线与连线

- `MindMapEdgeKind` 增加 `Axis`（两点）。页面把它映射成 `"axis"`，颜色直接用 `palette.Connector`，不走 `ConnectorColor`（根节点在分支配色下会取到第 0 条分支的颜色）。map.js 和 SVG 导出按折线画，走现有的默认分支。
- 连接线用现有的 `Polyline`（两点），`Child` 是项目节点，颜色走现有的 `ConnectorColor`。
- 子级块里的连线是 `Curve`，颜色走现有的 `ConnectorColor`。

### 6.7 键盘导航

- 上下键：上一个 / 下一个可见节点，跳过"显示更多"行，与现在相同。时间轴下根的子项按时间排序，所以上下键在轴上按时间走。
- 右键进入（折叠的可展开文件夹就地展开，否则到第一个显示子项），左键返回（已展开的文件夹就地折叠，否则到父节点），与现在相同。
- 子级在左边的节点左右对调：左键进入，右键返回。`MindMapNavigation.Move` 增加一个可选参数，表示"进入分支的方向是左"；页面的 `NavigateAsync` 用同一个参数处理就地展开和折叠。是否在左侧分支按 6.5 的规则判断。
- Home、End 与现在相同。

### 6.8 页面的反应

- 进入视图（`StartSessionCore`）：时间轴下根的子项按时间排序；不调用 `LoadLevelsAsync`。新树本来就只有根和它的子项。
- 进入时间轴、切换方向或走向之后：重绘并把视图定位到根。视图还没就绪时的定位请求记下来，就绪后补发。
- 切换结构（`MindMapStructure`）：按新结构重新排根的子项（`tree.RefreshChildren`），保留已展开的子级，重绘。从时间轴切到其他结构时再调用 `ExpandAllAsync`，把层级补到"显示层级"。
- 切换时间轴（`MindMapTimeAxis`）：按新的时间重排根的子项并重绘，已展开的子级保留。
- 切换位置：只重绘。
- 改"显示层级"（`MindMapInitialDepth`）：时间轴下不自动展开，只影响之后的"展开全部"。
- 改文件数、文件夹数上限：与现在相同。
- 目录更新（`DirectoryInfoUpdated`）：时间轴下用 `tree.RefreshChildren(tree.Root, …)` 重排并重绘，不重启会话。
- "定位到根"：时间轴下把视图滚到根节点（`ScrollToNodeMessage`）；"滚到顶部"仍是 (0, 0)。
- 展开、折叠、"显示更多"、选中、Shift 范围（按 `tree.Visible`，即轴上的时间顺序）、右键、重命名、拖放、搜索、状态栏项目数：与现在相同。

### 6.9 工具栏、设置与字符串

- 设置（`ILayoutSettingsService` / `LayoutSettingsService`，按 long 存取，写法同 `MindMapStructure`）：
  - `MindMapTimeAxis`，默认 `Modified`。
  - `MindMapTimelineOrientation`，默认 `Horizontal`。
  - `MindMapTimelineFlow`，默认 `Forward`。
  - `MindMapTimelinePlacement`，默认 `Both`。
- 工具栏 `MindMapTools` 里、"结构"按钮之后加四个按钮，写法同 `MindMapStructureButton`（`MenuFlyout` + `RadioMenuFlyoutItem`，`Tag` 是枚举名，菜单打开时 `CheckMenuItems` 勾选，点击写设置）：
  - "时间"：修改时间 / 创建时间。
  - "方向"：横向 / 竖向。
  - "走向"：从左到右 / 从右到左；竖向时菜单文字换成从上到下 / 从下到上。
  - "位置"：上侧 / 下侧 / 上下两侧；竖向时菜单文字换成右侧 / 左侧 / 两侧。
- 四个按钮只在结构为时间轴时出现：`NavigationToolbarViewModel` 加 `IsMindMapTimeline`（思维导图布局且结构为时间轴），结构或布局变化时通知。
- 字符串加到 en-US 和 zh-Hans 的 `Resources.resw`，放在现有 `MindMapStructure*` 之后：`MindMapStructureTimeline`、`MindMapTimeAxis`、`MindMapTimeAxisModified`、`MindMapTimeAxisCreated`、`MindMapTimelineOrientation`、`MindMapTimelineHorizontal`、`MindMapTimelineVertical`、`MindMapTimelineFlow`、`MindMapTimelineFlowForward`、`MindMapTimelineFlowBackward`、`MindMapTimelineFlowDown`、`MindMapTimelineFlowUp`、`MindMapTimelinePlacement`、`MindMapTimelineTop`、`MindMapTimelineBottom`、`MindMapTimelineBoth`、`MindMapTimelineRight`、`MindMapTimelineLeft`。其他语言由 Crowdin 同步。

### 6.10 导出

- SVG：与图上一致——轴线、连接线、时间标签、左边缘手柄。
- PNG：与图上一致，走同一套绘制。
- Markdown：不变（按 `tree.Visible` 输出；时间轴下根的子项按时间顺序）。

### 6.11 map.js

- 地图消息多一个 `labels` 数组，没有时按空数组处理。
- `paint`：画完连线、画卡片之前，在细节级别不小于 1 时画时间标签：按标签的框裁剪，字号 `metrics.fontSize − 2`、字体同名称、常规字重，颜色是文字色、透明度 0.7，`end` 为真时右对齐，否则左对齐，垂直居中于标签框。
- 手柄：`node.handleLeft` 为真时画在 `handleLeftX`，折叠箭头朝左；命中判定 `mapX <= handleLeftX + 22`。
- 轴线：`kind` 为 `"axis"` 走现有的折线分支。
- 缩放、拖动、裁剪、导出图片不变。

## 7. 技术约束与已知事实

**接入点**

| 文件 | 已知事实 |
| --- | --- |
| `src/Files.App/Helpers/MindMap/MindMapStructure.cs` | 枚举 `MindMap, OrgChart, Tree, Fishbone, Bracket`，按 long 持久化（`LayoutSettingsService.cs:388-392`），只能末尾追加 |
| `src/Files.App/Helpers/MindMap/MindMapTree.cs` | `SetChildren(folder, items, expand)` 按给定顺序挂子项（:96）；`RefreshChildren(folder, items)` 按路径保留节点，保留已加载和展开状态，按新顺序重排，顺序和内容都相同时返回 false（:129-172）；`GetShownChildren` 按子项顺序取前 `FileCap` 个文件和前 `FolderCap` 个文件夹，顺序不变，然后是"更多文件夹"行和"更多文件"行（:189-231）；`Visible` 是先序列表，`Index` 是节点在其中的位置；上限默认各 8、最大各 100，`MaxLevel = 16`（:15-23）；`GetBranchIndex(root)` 返回 0（:490） |
| `src/Files.App/Helpers/MindMap/MindMapNode.cs` | `Item` 是 `ListedItem`（:28）；`Level` 根为 1；`IsMore`、`IsFolder`、`IsExpandable`、`CanExpand`；节点本身不带时间 |
| `src/Files.App/Helpers/MindMap/MindMapLayout.cs` | `Arrange` 三个重载（:80、:88、:98），按结构分派，默认落到 `ArrangeMindMap`（:101-108）；`Measure` / `Columns` / `Rows` / `Place`（:111-180），`Place` 把卡片高写死为 `zoom.NodeHeight`；`ArrangeMindMap` 每层一列、父在子项正中、`Curve` 连线（:182-216）；`MindMapNodeLayout`、`MindMapEdge`、`MindMapEdgeKind { Curve, Polyline, Brace }`、`MindMapLayoutResult`（:10-50）；`SiblingGap = 16`（:61） |
| `src/Files.App/Helpers/MindMap/MindMapZoom.cs` | `Natural` = (100, 32, 28, 14, 16, 56, 24, 64, 240)：Percent、RowHeight、NodeHeight、FontSize、IconSize、ColumnGap、Padding、MinColumnWidth、MaxColumnWidth |
| `src/Files.App/Helpers/MindMap/MindMapNavigation.cs` | `Move(tree, current, direction)`（:29）：上下按 `Visible` 跳过"显示更多"行，右键进入或请求展开，左键返回或请求折叠 |
| `src/Files.App/Views/Layouts/MindMapLayoutPage.xaml.cs` | `StartSessionCore`（:863）：`SetChildren(root, OrderChildren(Snapshot(shellViewModel)))`、`CollapseDeeperThan`、`RenderMap`、`LoadLevelsAsync`；`OrderChildren` 用 `SortingHelper.OrderFileList`（:938）；`LayoutSettingsChanged`（:766）逐个处理 11 个设置；`RenderMapCore`（:1559）按 `Arrange → BuildNode → MapEdge → MapMessage` 的顺序；`NaturalWidth`（:1643）、`MeasureName`（:1664）和 `BuildNode`（:1702）算出卡片各部分的位置；`ConnectorColor`（:1776）；`NavigateAsync`（:692）；`ToggleNodeAsync`（:1259）按需加载并展开；`RefreshFoldersAsync`（:1315）用 `RefreshChildren`；`ExpandAllCoreAsync`（:1140）；`ScrollToRoot`（:1174）现在等于滚到顶部 |
| `src/Files.App/Views/Layouts/WebViewMessages.cs` | `MapMessage`（:14）、`MapEdge(Kind, Color, Points)`（:41）、`MapNode`（:47，现有 30 个字段）；源生成的 `WebViewMessageContext`，驼峰命名（:119-129）；`MindMapPalette` 随 `MapMessage` 序列化，没有单独注册 |
| `src/Files.App/Assets/MindMapWeb/map.js` | `hit`（:117）非竖排卡片按 x 分成手柄、名称、图标；`paint`（:170）按颜色批量画连线，细节级别由 `metrics.nodeHeight * scale` 决定（:207），连线之后才画卡片；`trace`（:219）画 curve、brace，其余按折线；`drawCard`（:263）画卡片、图标、名称、手柄（22×22，折叠箭头朝右） |
| `src/Files.App/Helpers/MindMap/MindMapSvgExporter.cs` | `Export(MapMessage, iconUrls, fitName)`（:24）；`PathOf`（:135）与 `trace` 对应；逐节点画矩形、图标、名称、手柄 |
| `src/Files.App/Helpers/MindMap/MindMapExporter.cs` | `ExportMarkdown(tree)`（:20）按 `tree.Visible` 输出，跳过"显示更多"行 |
| `src/Files.App/Data/Items/ListedItem.cs` | `ItemDateModifiedReal`（:408）、`ItemDateCreatedReal`（:419）是非空 `DateTimeOffset`；`ItemDateModified`（:383）、`ItemDateCreated`（:390）是字符串标签，由 ShellViewModel 的 `RefreshDateLabels` 填充；FTP 条目可能给 `DateTimeOffset.MinValue`（:681-682）；WinRT 路线（`UniversalStorageEnumerator.cs:221-222`、:305-306）从 `basicProperties.DateModified` 和 `DateCreated` 取时间，取不到时是 WinRT 的默认值 |
| `src/Files.App/UserControls/Toolbar.xaml`、`Toolbar.xaml.cs`、`src/Files.App/ViewModels/UserControls/NavigationToolbarViewModel.cs` | `MindMapTools` 用 `x:Load` 绑定 `IsMindMapLayout`（Toolbar.xaml:97）；结构菜单五个 `RadioMenuFlyoutItem`（:180-206）；`MindMapStructureMenu_Opening`、`MindMapStructureItem_Click`、`CheckMenuItems`（Toolbar.xaml.cs:813-842）；`IsMindMapLayout`（NavigationToolbarViewModel.cs:120） |
| `src/Files.App/Data/Contracts/ILayoutSettingsService.cs`、`src/Files.App/Services/Settings/LayoutSettingsService.cs` | `MindMapStructure` 按 long 存取，默认 `MindMap`（:388-392）；设置变化通过 `PropertyChanged` 通知页面 |
| `src/Files.App/Strings/en-US/Resources.resw`、`src/Files.App/Strings/zh-Hans/Resources.resw` | `MindMapStructure*` 等键的位置和写法（en-US :6098 起，zh-Hans :5970 起） |
| `tests/Files.App.UnitTests/MindMap/` | `MindMapLayoutTests`、`MindMapStructureTests`、`MindMapTreeTests`、`MindMapNavigationTests`、`MindMapSettingsTests`、`MindMapSvgExporterTests`；测试用 `new ListedItem(null)` 造文件夹和文件 |

**未实现的相关设计**

`MindMapGrowthDirection` 在 `src` 下不存在，`BuildNode` 也不处理 AI 译文和摘要。时间轴不依赖这两份设计；左边缘手柄与方向设计 6.3 是同一能力。

**构建与验证**

- `msbuild -restore src/Files.App/Files.App.csproj -p:Configuration=Debug -p:Platform=x64 -v:quiet -clp:ErrorsOnly`。
- 单元测试在 `tests/Files.App.UnitTests`；本机 `dotnet test` 的 IPC 被策略阻断，需要独立宿主或换机。
- UI 冒烟只能在虚拟机里做。

## 8. 留给建造者决定的部分

- 子级块怎么复用 `Measure` / `Columns` / `Rows` / `Place`（给它们加子树根参数，或另写一个块内布局），只要 6.4 的几何成立。
- `Arrange` 新重载的参数形式（三个枚举加一个函数，还是一个选项记录）。
- 四个新按钮的图标字形。
- 竖向时菜单文字的切换放在工具栏代码后台还是 ViewModel。
- 无障碍镜像里轴上项目的标签是否带上时间。
- 单元测试用例的具体写法。

## 9. 验收清单

- [ ] 结构菜单里有"时间轴"。切换后图变成一根轴，根在轴头，根的子项按所选时间从新到旧排在轴上。切回其他结构后根的子项恢复文件夹排序，已展开的子级还在。
- [ ] 轴上只画最近的 `FolderCap` 个文件夹和 `FileCap` 个文件，其余折成"更多文件夹""更多文件"排在轴的末端之后；点一下放开。
- [ ] 每个轴上项目在轴上有一个时间标签，格式与详细列表一致。切换"创建时间"后顺序和标签都跟着变，已展开的子级保留。
- [ ] 时间标签不压住连接线、卡片和别的标签：窄卡片、宽卡片、长标签、展开的块、两侧交替时都不重叠。
- [ ] 时间相同的项目保持文件夹排序的相对顺序；时间未知的项目排在最后并显示"—"。
- [ ] 轴的长度只由项目数量、卡片大小和标签宽度决定：把项目的时间拉得再开，轴的长度不变。
- [ ] 横向是默认。切到竖向后根在上、项目左右交替；切回横向结果与原来相同。
- [ ] 走向：从左到右是默认；从右到左时根在右、项目向左排、子级向左展开、手柄在卡片左边；竖向时从上到下是默认，从下到上时根在下。两种走向互为镜像。
- [ ] 位置的上侧、下侧、上下两侧（默认）三种都正确：同侧相邻的块不重叠，刻度沿轴严格递增（顺序与时间一致），块不越过轴。
- [ ] 展开一个文件夹：子级按思维导图画法出现在它旁边（父在左、子在右、父在子项正中、曲线连线）。子级里的"显示更多"、再展开、折叠都正常。
- [ ] 键盘：上下键沿轴按时间走；右键进入或展开，左键返回或折叠；子级在左边的节点左右对调；Home、End 正常。
- [ ] 选中、右键菜单、重命名、拖放、搜索、Shift 范围、状态栏项目数与现有结构一致。
- [ ] 目录里改动一个文件的时间：轴上顺序更新，已展开的子级不丢。
- [ ] 四个新设置重启后仍在；四个按钮只在时间轴结构下出现。
- [ ] SVG、PNG 导出与图上一致（轴线、时间标签、左边缘手柄）；Markdown 不变。
- [ ] 其他五种结构的布局、导航和现有单元测试不变；Debug x64 构建通过。

---

## 执行期修订（2026-12-20，待维护者确认）

实现与上面规格的偏离，以实际代码为准（分支 `mind-map-timeline`，最终提交 `9a478c400`）：

- **竖向的刻度与游标按"块里项目的中心行"算（6.3）。** 已展开的项目在它的块里占中间一行，块有一段伸到卡片上方。按规格原来的公式（游标从卡片上边缘起算），同侧相邻的块会重叠，展开最新的文件夹时子级还会伸出图的上边缘。现在第一个项目的刻度 = 起点 + 项目的中心行，之后每个项目的刻度 = max(该侧游标 + 项目的中心行, 前一刻度 + stagger)，块顶 = 刻度 − 项目的中心行；放置后该侧游标 = 块顶 + 块高 + max(SiblingGap, 标签高 + 2 × LabelGap)，图的底边取块底和刻度里较大的一个。没有子级块的项目，中心行就是卡片高的一半，所以 6.3 的夹具数值不变；时间标签仍在卡片上缘的外面。
- **连接线到卡片靠轴的边（6.3、6.6）。** 已展开的项目的连接线穿过块的第一列里卡片下方的空白，止于卡片，不停在块的边。
- **左侧只有一条规则（6.5）。** `MindMapLayout.IsLeftBranch`：竖向时第二侧（左侧）的项目及其块里的节点在左；横向逆向时所有节点在左；横向顺向时一律不在左——下侧的项目也向右生长，手柄在卡片右边。根在横向逆向、或竖向下侧时算左。页面（手柄、卡片宽度、键盘的"侧"）和布局都调它。
- **时间未知的判定含 1601-01-01 当天（6.2）。** 不晚于 1601-01-01T00:00:00Z 的时间都算未知（`MindMapTimelineOrder.TimeOf` 返回 `DateTimeOffset.MinValue`）。日期格式器对 1601 年及以前返回空白，不这样判的话这类项目排在已知项前面、标签却是空白。
- **时间标签的"—"（6.5）。** 条目自带的日期字符串对未知时间是一个空格，不是空串，所以页面先按 `TimeOf` 判断，未知就显示"—"；已知但字符串空白时用 `yyyy-MM-dd HH:mm`。标签宽度比量出的多 2 像素（标签是硬裁剪的）。
- **键盘（6.7）。** 按 D3 沿用方向项目的行为：上下键能停在"显示更多"行上（规格写的"跳过"是当时的行为）。时间轴下根自己的"显示更多"行画在轴上、不属于任何一侧，左右键都能展开它；子级块里的"显示更多"行按所在块的那一侧。
- **根锚定（6.8）。** 竖向或逆向时地图会随展开和"显示更多"变宽或变高，`MapMessage.AnchorRoot` 让画布按根的位移平移视图；横向顺向不锚定（根本来就钉在左上）。
- **"滚到顶部"（6.8）。** 时间轴下顺向仍是 (0, 0)，逆向到轴头所在的角（横向逆向是右上，竖向逆向是左下），不再落在最旧的一端。
- **目录更新与时间变化（6.8）。** 时间轴下每次目录更新都重排并重绘，顺序没变也重绘；保留的节点换成清单里的新条目（`MindMapTree.RefreshChildren` 的 `takeItems` 开关，默认关闭，其他结构的调用不变），已展开的子级保留。页面另外在时间轴下监听画出来的条目的日期标签（`ItemDateModified` / `ItemDateCreated`），变了就走现有的 120 ms 合并重绘。已知局限：外壳原地修改一个文件（不替换条目）时不发目录更新，这时只刷新标签、不重排轴上的顺序，要等下一次目录事件或切换结构 / 时间轴才重排。
- **在途的层级加载（6.8）。** 切到时间轴时正在进行的层级加载不再展开文件夹；时间轴下"展开全部"只展开已加载的文件夹，不列更深层级。从时间轴切回其他结构时，层级加载完成后按行数再分一次两侧（沿用 `2026-12-19-mind-map-direction-design.md` 的初始加载重算）。
- **导出（6.10）。** SVG 里时间标签画在连线之后、卡片之前，与画布同一顺序。

**已知没做的**：改日期格式或相对时间后，时间轴的标签要到下一次重绘才更新（外壳只改条目属性，不发事件）；窗口很窄时，时间轴模式多出的四个按钮可能把工具栏右边的按钮挤掉；搜索时节点变暗，时间标签不变暗；显示层级为 1 时时间轴只剩根（与其他结构一致）。

虚拟机清单在第 9 节之外加验：竖向下连续展开两三个项目（含最新的文件夹）后同侧的块不重叠、子级不出界；竖向两侧下点开左侧项目后卡片是否留在指针下；横向逆向下点"显示更多"后视图是否停在根上；修改一个旧文件后标签是否在半秒内更新、顺序是否在下一次目录事件后归位，再用会替换文件的编辑器保存一次看是否立刻重排；在子文件夹多的目录里等大小计算完成，看时间轴是否闪烁、视图是否停在原处；窄窗口下时间轴模式的工具栏是否放得下；显示层级为 1 时切到时间轴；深色主题下标签的对比度；搜索时标签不变暗。
