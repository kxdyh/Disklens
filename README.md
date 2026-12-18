<div align="center">

# DiskLens · 磁盘透镜

**看清空间，从容整理。**

Windows 磁盘空间可视化工具，支持云端经验、可选 AI 分析和安全清理。

[官网与下载](https://disklens.site/) · [更新日志](CHANGELOG.md) · [历史发行](https://github.com/kxdyh/Disklens/releases) · [问题反馈](https://github.com/kxdyh/Disklens/issues) · [English](README.en.md)

Windows 10 / 11 · x64 · MIT 许可证

</div>

> **当前版本 1.1.7**（2026-12-18）
>
> [Windows 安装包](https://github.com/kxdyh/Disklens/releases/download/v1.1.7/DiskLens-Setup-1.1.7-x64.exe) · [免安装 ZIP](https://github.com/kxdyh/Disklens/releases/download/v1.1.7/DiskLens-1.1.7-win-x64.zip)
>
> **本版新增：批量删除。** 在空间地图中点击「批量删除」，勾选文件或文件夹，核对路径、数量和大小后一次移入 Windows 回收站。不会永久删除，也不会改动已保存的清理清单。

## 1. 解决的问题

磁盘快满时，你往往要逐个打开目录才知道哪些文件占得最多。遇到陌生的文件名，即使找到了占用大户，也很难判断那是工作文件、程序组件，还是可以整理的缓存。

DiskLens 把文件和文件夹绘制成空间地图。从占用最大的文件块开始，逐层查看大小和用途，把反复要清理的位置记下来，下次一起检查。

## 2. 最亮眼的功能

### 空间地图

文件块越大，占用空间越多。扫描磁盘或文件夹后，双击进入下一层，悬浮看简短说明，单击看详情。可以切换到全屏专注视图，也可以同时扫描最多三个位置，通过顶部标签切换。

### 云端经验

开启后，匹配成功的文件块会显示用途标签和已有分析结论。经验来自参与者贡献的脱敏路径特征和合格分析结论，匹配无需配置模型 API Key。功能默认关闭，启用前可查看协议、共享范围与排除目录。[云端经验与隐私说明](SHARED-EXPERIENCE.md)

### 可选 AI 分析

遇到缺少用途说明的文件，可以配置自己的 DeepSeek 或 OpenAI 兼容服务，选择范围并确认提交。可按删除建议筛选结果，逐项核对用途和风险。模型服务商可能按 API 用量计费。

### 一键安全清理

从首页检查常见临时文件、应用缓存、着色器缓存和日志，查看路径与占用，并一键全选可清理项目。

在空间地图中点「批量加入清理清单」，把常清理的文件或文件夹一起保存。下次打开清理窗口时，完整路径和项目类型匹配的条目会自动勾选。清单保存在本机，应用升级后仍可使用。

### 文件操作由你确认

清理前可核对选中的类别和自定义路径，选择移入回收站或永久删除，再确认执行。单独对文件或文件夹使用「移入回收站」时，Windows 会处理进度、文件占用及容量不足时的提示。

## 3. 演示动画

### 云端经验标签与文件详情

文件块匹配后出现用途标签。双击进入文件夹，悬浮查看简短说明，单击查看完整结论。

![DiskLens 云端经验标签、逐层浏览与悬浮详情演示](assets/demos/cloud-experience-labels.gif)

### 扫描与日夜主题

扫描时实时查看空间分布，切换浅色和深色界面。

![DiskLens 扫描与日夜主题演示](assets/demos/scan-day-night.gif)

### 全屏专注浏览

放大空间地图，从大目录进入下一层。

![DiskLens 全屏浏览与目录进入演示](assets/demos/browse-day-night.gif)

### 多任务扫描

同时扫描多个位置，在标签间切换进度和结果。

![DiskLens 多任务扫描与标签切换演示](assets/demos/multi-task-day-night.gif)

### 云端经验如何共享

合格的分析结论加入经验库，供后续匹配成功的用户参考。

![DiskLens 云端经验工作流程示意](assets/demos/shared-experience-mechanism.gif)

## 4. 安装、数据和许可说明

### 安装方式

支持 **Windows 10 / 11 x64**，运行环境已随包提供。

1. **安装包 EXE**。先退出正在运行的 DiskLens，再按安装器提示操作。
2. **免安装 ZIP**。完整解压，双击其中的 `DiskLens.App.exe`。浏览器拦截 EXE 下载时可选择此方式。

应用启动时，Windows 会请求管理员权限以读取更多系统目录。使用指南包含扫描报告、分析设置和常见问题。[官网下载](https://disklens.site/#download) · [中文使用指南](docs/releases/1.1-使用说明.md)

### 数据处理

- 磁盘扫描在本机完成。清理清单保存在当前 Windows 用户的应用数据目录。
- AI 分析由你发起并确认。提交的文件元数据由你配置的模型服务处理。
- 云端经验默认关闭。开启后，共享范围限于脱敏路径特征、合格结论和授权管理信息。合格贡献上传失败时，会在后台每隔一分钟重试，最多三次。[共享范围与管理方式](SHARED-EXPERIENCE.md)

### 源码与许可

DiskLens 源码与官方发行包采用 **MIT 许可证**，允许商用、修改和再分发。分发软件或其主要部分时须保留版权与许可声明。第三方组件适用各自的许可。[许可证全文](LICENSE) · [版权与许可说明](NOTICE.md)

### 作者独立维护的组件

作者在仓库之外维护私有运营控制台，仅用于发布版本、发布公告和控制云端经验功能的新用户加入。加入控制仅作用于新用户，已开启功能的用户可继续使用。

官方发行版的「为爱发电」组件和赞赏码也在仓库之外维护。官方收款入口的改动由作者直接提交和发布。[赞赏码图片](https://disklens.site/media/author-reward.png)

### 构建客户端

在 Windows 安装与 `global.json` 兼容的 .NET 8 SDK，然后在仓库根目录运行。

```powershell
dotnet build DiskLens.sln -c Release
dotnet publish src/DiskLens.App/DiskLens.App.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
```

构建结果可从 `artifacts/win-x64/DiskLens.App.exe` 启动。分发时请保留许可证、版权说明和相关第三方许可文件。[许可证全文](LICENSE) · [版权说明](NOTICE.md)

### 反馈问题

报告问题时请提供应用版本、Windows 版本、复现步骤和已脱敏的截图。[提交 Issue](https://github.com/kxdyh/Disklens/issues)
