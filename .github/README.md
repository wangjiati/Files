<p align="center">
  <img alt="Files 文件管理器" src="./assets/ReadmeHero.png" />
</p>

# Files Internal

一个面向 Windows 的开源文件管理器。用思维导图浏览目录，用筛选和只读 SQL 查找文件，再把结果导出为清单或批量重命名。

**[下载最新版本](https://github.com/wangjiati/Files/releases/latest)** · [安装指南](../docs/install-guide/install-guide.md) · [功能对照与截图](https://wangjiati.github.io/Files/) · [反馈问题](https://github.com/wangjiati/Files/issues)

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

## 在思维导图上显示文件属性

打开文件夹，按 **Ctrl + Shift + 7** 进入[思维导图视图](https://wangjiati.github.io/Files/#mindmap)。例如，你可以把修改时间放在文件名下方，把大小放在右侧。

1. 选择「思维导图」「树状图」或「括号图」，打开「思维导图设置 → 显示 → 节点属性」。
2. 按属性名称或系统属性名（如 `System.DateModified`）搜索，勾选需要显示的属性。可选范围涵盖 Windows 提供的系统属性和当前文件夹的补充属性。
3. 调整已选属性的顺序和默认位置，或为每项单独指定上、下、左、右。没有值的属性会自动隐藏。

导图还支持组织架构图、鱼骨图和时间轴。PNG 和 SVG 保留属性布局，Markdown 按选择顺序列出属性。

## 更多功能

- **理解文件内容**　可分别配置 AI 名称翻译与识别摘要，在详细信息视图中查看结果。
- **筛选和查询**　使用顶部筛选栏、列头筛选、正则表达式或可复制的视图地址，也可用只读 SQL 查询目录。
- **整理文件**　预览批量重命名结果，指定子目录深度，支持整批撤销。可自定义新建文件夹的命名规则。
- **查看与导出**　按全局、列或目录设置时间格式，识别文件系统链接，导出 CSV 或 Excel 清单。

## 源码与贡献

本仓库基于 [files-community/Files](https://github.com/files-community/Files)，已同步至上游 [v4.4.2 · `d91275117`](https://github.com/files-community/Files/commit/d91275117ec7dc28bae4a78a9bfd0efc2124a47c)。

[从源码构建](https://files.community/docs/contributing/building-from-source) · [本分支打包说明](./scripts/INTERNAL-RELEASE.md) · [贡献指南](./CONTRIBUTING.md) · [历史版本](https://github.com/wangjiati/Files/releases)

本分支保留原项目的版权与许可声明。详见 [MIT](../LICENSE-MIT) 和 [MPL](../LICENSE-MPL) 许可文件。
