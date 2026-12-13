# AI 名称翻译与摘要 — 验证与交付报告

日期：2026-12-13
分支：`feature/ai-name-translation`（HEAD `beb12afcb`）
规格：`docs/superpowers/specs/2026-12-12-ai-name-translation-design.md`
计划：`docs/superpowers/plans/2026-12-12-ai-name-translation.md`
原型：`docs/prototypes/ai-name-translation/index.html`

## 1. 产物

| 项 | 值 |
| --- | --- |
| 便携包 | `artifacts/internal/4.4.0.1/portable/Files.Internal_4.4.0.1_x64-portable.zip`（60,644,733 字节） |
| SHA-256 | `60b8d1bb209bd217581e1dbe2661480b392b10a99e3dec219009ab405e0f3e3e`（与 `SHA256SUMS.txt` 一致） |
| `RELEASE-INFO.txt` | `Version: 4.4.0.1`（未 bump）；`Commit: beb12afcbf5a9bf301ec9fd4a2cb1b2e6414ba67`；`Working-Tree: Clean`；`MSIX: Not included (portable-only build)` |
| 打包命令 | `.github/scripts/Build-Internal.ps1 -PortableOnly -ReplaceExistingRelease`（exit 0，736 秒） |

## 2. 自动化验证

| 步骤 | 结果 |
| --- | --- |
| `Files.App` Debug x64 构建 | 0 错误 |
| 全量单元测试（`Files.App.UnitTests`） | 715/715 通过 |
| Windows Sandbox 内运行**未修改**的 `Test-ReleaseArtifacts.ps1` | 11 项 PASS（launcher、app executable、release info、resource index、launcher QA opt-out、repository fallback、release metadata `commit=beb12afcb tree=Clean`、plain launch window / title / startup error / no identity）；2 项 identity 检查 FAIL（portable-only 不含身份包与证书，预期） |

宿主机未启动被测应用（AGENTS.md 全局硬约束）；全部产物校验与 UI 冒烟都在 Windows Sandbox 客户机内完成。

## 3. 沙盒冒烟已覆盖

| 行为 | 结果 |
| --- | --- |
| 详细信息布局下按钮可用，点击后显示进度 | 按钮由 `Start translating` 变为 `Stop translating (0 / 6)` |
| 一轮翻译跑完并回填 | 7 个单元格回填（5 个名称 + 2 个文件夹摘要），单批 1 次请求 |
| 缓存命中 | 再次开始翻译零新增请求 |
| 失败端点 | 单元格留空、界面不卡死 |
| 非详细信息布局 | 工具栏 AI 按钮 `IsEnabled=False`（卡片布局，4 次启动一致） |
| 3xx 端点 | 不跟随重定向（302 的目标从未被请求），按带状态码失败 |
| 未填 API Key | 设置页不显示「便携版」提示 |

## 4. 未在本环境验证（需在有真实桌面的虚拟机里走查）

1. 换目录 / 刷新时在途翻译**立即**取消（按钮回到「开始翻译」、不再发请求）。
2. 右键「生成 AI 摘要」后两列出现并填入摘要；「跑完一轮 → 换目录 → 再右键摘要」仍有效。
3. 翻译进行中右键「生成 AI 摘要」不可点。
4. 填了 Key 且未落盘时显示便携版提示。
5. 停止 / 续翻、多标签页互不取消、文本与 PDF 的按需摘要（含"文本读开头片段、PDF 不读内容"）、搜索结果 / 回收站 / zip 页面禁用、凭据不进设置文件与导出、目标语言切换、设置页下拉、测试连接 30 秒上限、跨线程进度刷新。

## 5. 已知限制（环境，非本功能缺陷）

- 官方 `Invoke-SandboxReleaseTest.ps1` 在本机沙盒镜像上无法完成（沙盒缺 `Microsoft.PowerShell.Archive`，内层脚本在 `Expand-Archive` 中止）。改用自写驱动把宿主模块带进客户机，再以相同参数运行**未修改**的校验脚本；未修改任何仓库脚本。
- 沙盒内应用启动后 10–45 秒偶发退出，日志为既有代码路径的未观察任务异常（`DriveCatalog.Start()` → `CreateWatcher`，`COMException 0x80073B01`，沙盒镜像缺 MUI 资源）。同一会话的 A/B 对照中，`beb12afcb` 与 `89759a1b8` 均存活 70 秒且 unhandled=0，没有证据表明与本次改动有关；但它使自动化 UI 冒烟不稳定。
- `artifacts/internal/4.4.0.1/portable/` 下有一个非脚本创建的已解压便携包目录 `Files.Internal_4.4.0.1_x64-portable\`（维护者本机试用留下的实例，含真实用户设置）。它不属于发布产物，发布前应删除；本次未删除。
