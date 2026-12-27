# Files Internal

用[思维导图](https://wangjiati.github.io/Files/#mindmap)看清目录层级，用[翻译列](https://wangjiati.github.io/Files/#ai)对照外文文件名和中文译名。这个开源 Windows 文件管理器保留原有文件名和路径，让你在两种视图之间切换时也能看到已有译文。

**[下载最新版本](https://github.com/wangjiati/Files/releases/latest)** · [安装指南](../docs/install-guide/install-guide.md) · [功能对照与截图](https://wangjiati.github.io/Files/) · [反馈问题](https://github.com/wangjiati/Files/issues)

![Files 思维导图中展开的桜鉄道制作资料目录，日文、英文和西班牙文原名下方显示中文译名与摘要](../site/assets/fork/mind-map-translation.png)

## 思维导图

按 **Ctrl + Shift + 7** 展开当前文件夹。图中的 `Artwork` 分支下有 `estaciones`、`personajes` 和 `trenes`，看译文就知道它们分别存放车站、角色和列车素材。

- **查看属性**　在「思维导图设置 → 显示 → 节点属性」中，按名称或系统属性名搜索，勾选 Windows 提供的系统属性和当前文件夹的补充属性。
- **调整位置**　可调整显示顺序、统一设置默认位置，也可以把修改时间放在下方，大小放在右侧。无值的属性自动隐藏。
- **选择结构**　思维导图、树状图和括号图支持节点属性、译文与摘要。另有组织架构图、鱼骨图和时间轴可选。

[查看导图用法与导出方式](https://wangjiati.github.io/Files/#mindmap)

## 翻译列

按 **Ctrl + Shift + 1** 切到「详细信息」，点击工具栏的「开始翻译」。「翻译名」和「AI 识别摘要」两列会自动出现，结果逐行填入。

| 名称 | 翻译名 | AI 识别摘要 |
| --- | --- | --- |
| Artwork | 美术设计 | 角色、列车与站点美术资源 |
| SourceCode | 源代码 | 游戏源代码与构建文件 |
| Notas_de_entrega.md | 交付笔记.md | Hanami Rail 项目交付说明与待办清单 |

文件夹可以自动生成摘要。要了解某个文件的内容，选中文件，右键选择「生成 AI 摘要」。如使用在线服务，文件名、文件夹的子项名称及手动请求摘要时的文本片段会发送到所配置的服务。

[查看翻译列实图](https://wangjiati.github.io/Files/#ai) · [服务设置与数据范围](https://wangjiati.github.io/Files/#ai-settings)

## 下载与安装

**4.4.2.1** 适用于 Windows 10 2004 及以上版本和 Windows 11，支持 x64。

| 版本 | 适用场景 | 下载 |
| --- | --- | --- |
| 便携版 | 在可写目录或 U 盘中运行，设置和标签随 `Data` 目录一起迁移 | [便携版 ZIP](https://github.com/wangjiati/Files/releases/download/v4.4.2.1/Files.Internal_4.4.2.1_x64-portable.zip) |
| MSIX 安装版 | 安装到当前用户，需要时可开启文件关联和右键菜单等系统集成 | [安装版 ZIP](https://github.com/wangjiati/Files/releases/download/v4.4.2.1/Files.Internal_4.4.2.1_x64-msix.zip) |

1. 在[发布页](https://github.com/wangjiati/Files/releases/tag/v4.4.2.1)核对所选 ZIP 的 SHA-256，完整解压。
2. 首次使用时运行 `Start-FilesInternal.bat`。确认来源和证书可信后再同意管理员授权。脚本会把随包证书加入本机「受信任人」，然后启动便携版或打开 MSIX 安装向导。
3. 以后可直接运行便携版的 `Files.exe`，或从开始菜单打开安装版。升级便携版前请退出程序并备份 `Data`，将其保留在新版程序目录中。

默认每天最多检查一次本仓库的正式发布，下载和安装由你决定。可在「设置 → 关于」中管理更新检查。

## 更多功能

- **筛选和查询**　使用顶部筛选栏、列头筛选、正则表达式或可复制的视图地址，也可用只读 SQL 查询目录。
- **整理文件**　预览批量重命名结果，指定子目录深度，支持整批撤销。可自定义新建文件夹的命名规则。
- **查看与导出**　按全局、列或目录设置时间格式，识别文件系统链接，导出 CSV 或 Excel 清单。

## 源码与贡献

本仓库基于 [files-community/Files](https://github.com/files-community/Files)，已同步至上游 [v4.4.2 · `d91275117`](https://github.com/files-community/Files/commit/d91275117ec7dc28bae4a78a9bfd0efc2124a47c)。

[从源码构建](https://files.community/docs/contributing/building-from-source) · [本分支打包说明](./scripts/INTERNAL-RELEASE.md) · [贡献指南](./CONTRIBUTING.md) · [历史版本](https://github.com/wangjiati/Files/releases)

本分支保留原项目的版权与许可声明。详见 [MIT](../LICENSE-MIT) 和 [MPL](../LICENSE-MPL) 许可文件。
