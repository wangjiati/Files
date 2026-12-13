# AI 名称翻译与摘要 — 验证与交付报告

日期：2026-12-13（AI 服务层重构后重跑）
分支：`feature/ai-name-translation`（HEAD `d974fce1f`）
规格：`docs/superpowers/specs/2026-12-12-ai-name-translation-design.md`
计划：`docs/superpowers/plans/2026-12-12-ai-name-translation.md`
原型：`docs/prototypes/ai-name-translation/index.html`

> 本文件已按「AI 服务层重构（双槽 + 预设 + 内置示例服务 + 流式）」后的最新构建重写。
> 上一版（HEAD `beb12afcb`）的产物已作废。

## 1. 产物

| 项 | 值 |
| --- | --- |
| 便携包 | `artifacts/internal/4.4.0.1/portable/Files.Internal_4.4.0.1_x64-portable.zip`（60,717,315 字节） |
| SHA-256 | `292eb4eac9ab2238eeec616f64a7078b0077303c104be7600e199f1d69752671`（与 `SHA256SUMS.txt` 一致，已用 `Get-FileHash` 独立复核） |
| `RELEASE-INFO.txt` | `Version: 4.4.0.1`（未 bump）；`Commit: d974fce1fb6dfc37a0372531130dc24a006a856a`；`Working-Tree: Clean`；`Built-Utc: 2026-12-13T07:35:24Z`；`MSIX: Not included (portable-only build)` |
| 打包命令 | `.github/scripts/Build-Internal.ps1 -PortableOnly -ReplaceExistingRelease`（exit 0，695 秒） |

## 2. 自动化验证

| 步骤 | 结果 |
| --- | --- |
| `Files.App` Debug x64 构建 | exit 0，202 秒，0 错误 |
| 全量单元测试（`Files.App.UnitTests`） | **797/797** 通过 |
| Windows Sandbox 内运行**未修改**的 `Test-ReleaseArtifacts.ps1` | 11 项 PASS（launcher、app executable、release info、resource index 6,945,856 字节、launcher QA opt-out、repository fallback、release metadata `commit=d974fce1f tree=Clean`、plain launch window / title / startup error / no identity）；2 项 identity 检查 FAIL（portable-only 不含身份包与证书，预期） |

宿主机未启动被测应用（AGENTS.md 全局硬约束）；全部产物校验与 UI 冒烟都在 Windows Sandbox 客户机内完成，所有请求都打到沙盒内本地 stub，**没有**用内置密钥访问真实腾讯端点。

## 3. 沙盒冒烟已覆盖（本地 stub 端点）

| 目标 | 结果 |
| --- | --- |
| 1. 全新安装即可用（两槽默认内置服务） | 无任何设置文件时工具栏 AI 按钮 `Start translating`、`IsEnabled=True`；未点击，未发出任何请求 |
| 2. 翻译逐条出现（流式） | 单元格计数随时间递增 `1,2,2,3,3,4,5,5,6`（不是整批刷屏）；请求体带 `stream=true` |
| 2b. 断流时已得结果保留 | stub 在 2 条后断流，界面保留 `SMOKE-T-0`、`SMOKE-T-1` |
| 6. 摘要槽不可用 | 摘要槽指向不支持摘要的预设（`tencent-hy-mt`）时：翻译单元格 6 个、**摘要单元格 0 个**；右键菜单无「生成 AI 摘要」条目（菜单项为 打开 / 打开方式 / 复制项目路径 / 用选中的项目创建文件夹 / 创建快捷方式 / 压缩 / 发送到 / 编辑文件标签 / 显示更多选项） |
| 7. 非详细信息布局 | 卡片布局下工具栏 AI 按钮 `IsEnabled=False` |
| 8. 自定义端点不带内置密钥 | 自定义端点（`openai-chat` 预设、内置开关关闭）的请求头记录为 `auth=<none>`，未附带内置密钥 |

## 4. 未在本环境验证（需在有真实桌面的虚拟机里走查）

1. **摘要链**：文件夹摘要逐条出现；右键「生成 AI 摘要」可用且生成前先显示两列（本轮右键菜单在多数尝试中未能被 UIA 打开，未取到证据）。
2. **设置页两段卡片与「使用内置示例服务」开关**：拨到关后端点 / 模型 / 密钥可编辑且密钥框刷新；拨回开后只读并显示内置值（设置页导航未能自动化：侧栏「设置」项可调用，但 AI 设置页导航项始终未定位到）。
3. **「与另一个服务相同」**时隐藏端点 / 模型 / 密钥并显示说明行（同上）。
4. 摘要槽不可用时的**设置页提示**（同上；行为面已验证：菜单无条目、文件夹不出摘要）。
5. 上一轮仍未验证的条目：换目录 / 刷新时在途翻译立即取消；翻译进行中右键摘要不可点；「跑完一轮 → 换目录 → 再右键摘要」；填了 Key 且未落盘时的便携版提示；停止 / 续翻、多标签页互不取消、文本与 PDF 按需摘要、搜索结果 / 回收站 / zip 页面禁用、凭据不进设置文件与导出、目标语言切换、测试连接 30 秒上限、跨线程进度刷新。

> **更正**：上一版报告把「未填 API Key 时不显示便携版提示」记为已验证。本轮复查发现那一轮的设置页其实并未打开（`Ctrl+,` 在沙盒里没有导航成功），该结论属于假阴性，现改列为未验证。

## 5. 已知限制（环境，非本功能缺陷）

- 官方 `Invoke-SandboxReleaseTest.ps1` 在本机沙盒镜像上无法完成（沙盒缺 `Microsoft.PowerShell.Archive`，内层脚本在 `Expand-Archive` 中止）。改用自写驱动把宿主模块带进客户机，再以相同参数运行**未修改**的校验脚本；未修改任何仓库脚本。
- 沙盒内应用启动后 10–45 秒偶发退出，日志为既有代码路径的未观察任务异常（`DriveCatalog.Start()` → `CreateWatcher`，`COMException 0x80073B01`，沙盒镜像缺 MUI 资源）。同一会话的 A/B 对照中两个构建均存活 70 秒且 unhandled=0，没有证据表明与本次改动有关；但它使自动化 UI 冒烟很不稳定（本轮多次重试）。
- 沙盒内应用界面为中文，而新增的 AI 字符串没有 zh-CN 翻译，按钮与设置页文案回退到英文；冒烟脚本里所有中文匹配都改用码点构造，避免 PowerShell 5.1 把无 BOM 的 UTF-8 脚本按 ANSI 读取。
- `artifacts/internal/4.4.0.1/portable/` 下上一轮记录的非脚本创建的已解压便携包目录**已不在**：本轮 `Build-Internal.ps1` 会整体替换 `portable\` 目录（先改名为 `.old-<guid>` 再删除），该目录随之被脚本清除；本次未手动删除任何内容。
