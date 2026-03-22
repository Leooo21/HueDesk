# HueDesk (Windows)

按桌面图标主色（HSV 色相）对 Windows 桌面图标进行排序，并支持备份与恢复原始布局。

## 功能

- sort：按图标色谱排序并重排桌面图标
- backup：只保存当前图标坐标
- restore：恢复此前保存的坐标

## 环境要求

- Windows 10/11
- .NET 8 SDK
- 关闭桌面“自动排列图标”

## 本地运行

```powershell
dotnet build
dotnet run -- sort
dotnet run -- backup
dotnet run -- restore
```

可选参数：

- --backup-file <path>：指定备份文件（默认 desktop-icon-layout.json）
- --dry-run：仅预览排序顺序，不修改桌面

## 开源协作

- 许可证：见 LICENSE（MIT）
- 贡献指南：见 CONTRIBUTING.md
- 行为准则：见 CODE_OF_CONDUCT.md
- Bug 与需求：使用 .github/ISSUE_TEMPLATE

## 可执行文件 vs 安装包

### 1) 可执行文件（EXE）

- 形式：直接分发 HueDesk.exe（可单文件）
- 优点：制作快、便携、适合自己用或技术用户
- 缺点：无安装向导、无开始菜单/卸载入口

生成方式：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1 -Runtime x64 -SelfContained
```

输出目录：dist/win-x64

### 2) 安装包（Installer）

- 形式：Setup.exe 安装向导
- 优点：有安装目录选择、开始菜单快捷方式、卸载入口，更适合公开发布
- 缺点：打包流程更长，需要安装打包工具

本项目提供 Inno Setup 脚本：installer/DesktopManager.iss

步骤：

1. 先执行 publish.ps1 产出 dist/win-x64
2. 用 Inno Setup 打开并编译 installer/DesktopManager.iss
3. 得到 HueDesk-Setup.exe

建议：

- 给自己或小范围使用：优先 EXE
- 对外发布给普通用户：优先安装包

## 发布为开源仓库（GitHub）

1. 创建 GitHub 仓库并推送 main 分支。
2. 在仓库设置中启用 Issues 和 Discussions（可选）。
3. 保护 main 分支，要求 CI 通过后合并。
4. 打首个版本标签，例如 v0.1.0。
5. 在 Releases 中发布版本说明与已知限制。

## 已知限制

- 图标主色提取为近似算法。
- 低饱和或高透明图标可能归入中性后段。
- 需要在真实桌面会话运行（远程/受限会话可能失败）。
