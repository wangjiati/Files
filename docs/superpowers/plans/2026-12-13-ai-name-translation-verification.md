# AI 名称翻译与摘要 — 验证与交付报告

日期：2026-12-13（最终审查修复波后重跑）
分支：`feature/ai-name-translation`（HEAD `8833c95a2`）
规格：`docs/superpowers/specs/2026-12-12-ai-name-translation-design.md`
计划：`docs/superpowers/plans/2026-12-12-ai-name-translation.md`
原型：`docs/prototypes/ai-name-translation/index.html`

> 本文件已按最终审查修复波（`4ebff44f1` + 文档同步 `8833c95a2`）后的构建重写。
> 上一版（HEAD `d974fce1f`）的产物已作废。
> 最终审查结论：**可以合并**；修复波已通过定向复审。

## 1. 产物

| 项 | 值 |
| --- | --- |
| 便携包 | `artifacts/internal/4.4.0.1/portable/Files.Internal_4.4.0.1_x64-portable.zip`（60,723,325 字节） |
| SHA-256 | `b0e4862801295f144abc0de656cd82e28f035218f63faa68a411240b78554893`（与 `SHA256SUMS.txt` 一致，已用 `Get-FileHash` 独立复核） |
| `RELEASE-INFO.txt` | `Version: 4.4.0.1`（未 bump）；`Commit: 8833c95a2ed8e01d4e9a17fed4b5c9b61d1f46a5`；`Working-Tree: Clean`；`Built-Utc: 2026-12-13T09:06:39Z`；`MSIX: Not included (portable-only build)` |
| 打包命令 | `.github/scripts/Build-Internal.ps1 -PortableOnly -ReplaceExistingRelease`（exit 0，767 秒） |

## 2. 自动化验证

| 步骤 | 结果 |
| --- | --- |
| `Files.App` Debug x64 构建 | exit 0，205 秒，0 错误 |
| 全量单元测试（`Files.App.UnitTests`） | **803/803** 通过 |
| Windows Sandbox 内运行**未修改**的 `Test-ReleaseArtifacts.ps1` | 11 项 PASS（launcher、app executable、release info、resource index 6,945,856 字节、launcher QA opt-out、repository fallback、release metadata `commit=8833c95a2 tree=Clean`、plain launch window / title / startup error / no identity）；2 项 identity 检查 FAIL（portable-only 不含身份包与证书，预期） |

宿主机未启动被测应用（AGENTS.md 全局硬约束）；全部产物校验与 UI 冒烟都在 Windows Sandbox 客户机内完成，所有请求都打到沙盒内本地 stub，**没有**用内置密钥访问真实腾讯端点。

## 3. 沙盒冒烟已覆盖（本地 stub 端点）

| 目标 | 结果 |
| --- | --- |
| 1. 全新安装即可用（两槽默认内置服务） | 无任何设置文件时工具栏 AI 按钮 `Start translating`、`IsEnabled=True`；未点击，未发出任何请求 |
| 2. 翻译逐条出现（流式） | 单元格计数随时间递增 `1,1,2,2,3,4,4,5,5,6`（不是整批刷屏）；请求体带 `stream=true` |
| 2b. 断流时已得结果保留 | stub 在 2 条后断流，界面保留 `SMOKE-T-0`、`SMOKE-T-1` |
| 6. 摘要槽不可用 | 摘要槽指向不支持摘要的预设（`tencent-hy-mt`）时：翻译单元格 6 个、**摘要单元格 0 个** |
| 7. 非详细信息布局 | 卡片布局下工具栏 AI 按钮 `IsEnabled=False` |
| 8. 自定义端点不带内置密钥 | 自定义端点（`openai-chat` 预设、内置开关关闭）全部请求头记录为 `auth=<none>`，未附带内置密钥 |

## 4. 未在本环境验证（需在有真实桌面的虚拟机里走查）

1. **摘要链**：文件夹摘要逐条出现（**已验证**）；右键「生成 AI 摘要」可用且生成前先显示两列（**未验证**：右键菜单在所有尝试中 UIA 都取不到菜单项）。
   - 排查结论：**上一版报告里“常规运行没有任何文件夹摘要请求、摘要列为空”是冒烟夹具问题**，不是回归。stub 旧判别式匹配 `"s":` / `\"s\":`，而应用用 `System.Text.Json` 把引号转义成 `"`，摘要请求被误判成翻译请求、回了 `t` 形状的 JSON。修正 `artifacts/task7-logs/ai-stub3.ps1` 的判别（改看提示词语义与 `children` 负载）后重跑：`t=6 s=1`，文件夹行同时出现 `SMOKE-T-0` 与 `SMOKE-S-0`，无错误 tooltip；完整请求/响应见 `artifacts/task7-logs/sandbox-evidence-run3/summary-rootcause/stub11-full.log`。
2. **设置页两段卡片与「使用内置示例服务」开关**：拨到关后端点 / 模型 / 密钥可编辑且密钥框刷新；拨回开后只读并显示内置值（设置页导航仍未自动化：侧栏「设置」项可调用，但 AI 设置页导航项始终未定位到，本轮已放宽到任意控件类型仍失败）。
3. **「与另一个服务相同」**时隐藏端点 / 模型 / 密钥并显示说明行（同上）。
4. 摘要槽不可用时的**设置页提示**（同上；行为面已验证：文件夹不出摘要）。
5. 上一轮仍未验证的条目：换目录 / 刷新时在途翻译立即取消；翻译进行中右键摘要不可点；「跑完一轮 → 换目录 → 再右键摘要」；填了 Key 且未落盘时的便携版提示；停止 / 续翻、多标签页互不取消、文本与 PDF 按需摘要、搜索结果 / 回收站 / zip 页面禁用、凭据不进设置文件与导出、目标语言切换、测试连接 30 秒上限、跨线程进度刷新。

> **更正**：更早一版报告把「未填 API Key 时不显示便携版提示」记为已验证；复查确认那一轮的设置页其实并未打开（`Ctrl+,` 在沙盒里没有导航成功），该结论属于假阴性，现改列为未验证。

## 5. 已知限制（环境，非本功能缺陷）

- 官方 `Invoke-SandboxReleaseTest.ps1` 在本机沙盒镜像上无法完成（沙盒缺 `Microsoft.PowerShell.Archive`，内层脚本在 `Expand-Archive` 中止）。改用自写驱动把宿主模块带进客户机，再以相同参数运行**未修改**的校验脚本；未修改任何仓库脚本。
- 沙盒内应用启动后 10–45 秒偶发退出，日志为既有代码路径的未观察任务异常（`DriveCatalog.Start()` → `CreateWatcher`，`COMException 0x80073B01`，沙盒镜像缺 MUI 资源）。同一会话的 A/B 对照中两个构建均存活 70 秒且 unhandled=0，没有证据表明与本次改动有关；但它使自动化 UI 冒烟很不稳定（本轮多次重试）。
- 沙盒内应用界面为中文，而新增的 AI 字符串没有 zh-CN 翻译，按钮与设置页文案回退到英文；冒烟脚本里所有中文匹配都改用码点构造，避免 PowerShell 5.1 把无 BOM 的 UTF-8 脚本按 ANSI 读取。
- `artifacts/internal/4.4.0.1/portable/` 下上一轮记录的非脚本创建的已解压便携包目录**已不在**：本轮 `Build-Internal.ps1` 会整体替换 `portable\` 目录（先改名为 `.old-<guid>` 再删除），该目录随之被脚本清除；本次未手动删除任何内容。
