# NI 4139 IV 对比报告工具

一个面向 Windows 的图形界面工具，用于读取 NI SMU Sweep 的 TDMS 数据，比较多组 IV 曲线，并自动生成可编辑的 PowerPoint 报告和汇总 CSV。

## 下载

前往 [Releases](https://github.com/longxiaoxiaoqi/NI-IV/releases) 下载完整 Windows 包：

- [NI-IV-v1.0.0-windows-x64.zip](https://github.com/longxiaoxiaoqi/NI-IV/releases/download/v1.0.0/NI-IV-v1.0.0-windows-x64.zip)

SHA256：

```text
23A5CD093D546109D67A1C74B8515C224F8FFC4144A8DB550FAB211F3DC3D311
```

> 必须完整解压 ZIP 后运行。不要只复制 `IV曲线对比报告工具.exe`，程序运行时需要旁边完整的 `backend` 文件夹。

## 主要功能

- 支持拖入多个 TDMS 文件或包含 TDMS 的文件夹
- 自动查找 Sweep 电压和电流通道
- 比较具有相同电压范围、点数和步进的多组 IV 曲线
- 自动生成可编辑的 PowerPoint 报告（`.pptx`）
- 同时导出曲线数据汇总（`.csv`）
- 根据电流范围自动选择 `mA`、`µA` 或 `nA` 单位
- 0.2 V 步进会自动校正为名义电压刻度
- 每页最多显示 5 条曲线，超过后自动分页
- 自动记录 Compliance 事件数量

## 使用方法

1. 下载并完整解压 `NI-IV-v1.0.0-windows-x64.zip`。
2. 双击 `IV曲线对比报告工具.exe`。
3. 将一个或多个文件夹或 `.tdms` 文件拖入窗口，也可以使用“添加”按钮。
4. 填写报告名称并选择输出文件夹。
5. 点击“生成对比报告”。
6. 生成完成后，在输出目录中查看 PowerPoint 报告和数据 CSV。

也可以直接把文件夹或 TDMS 文件拖到 `IV曲线对比报告工具.exe` 图标上，程序会自动加入这些文件。

## 数据要求

- TDMS 文件中需要包含 Sweep 电压和电流通道。
- 同一批次比较的文件必须具有相同的电压范围、点数和步进。
- 电压点必须严格递增。
- 数据中不能包含 NaN 或无穷值。
- 如果某个文件无法解析，程序会显示具体错误并停止生成报告。

## 运行要求

- Windows x64
- 完整保留下载包中的 `backend/` 文件夹
- 安装并保留 Codex Desktop，因为 PowerPoint 生成过程依赖其随附的 Node.js 和 `@oai/artifact-tool` 组件

如果程序提示找不到运行组件，可以设置：

```text
IV_REPORT_NODE=node.exe 的完整路径
IV_REPORT_ARTIFACT_TOOL=@oai/artifact-tool 包目录
```

运行日志保存在：

```text
%LOCALAPPDATA%\IVReportTool\app.log
```

## 仓库结构

```text
source/
  IVReportTool.cs       # Windows 图形界面与后端进程调用
  backend.py            # 后端命令行入口和日志配置
  iv_core.py            # TDMS 解析、数据校验与报告任务编排
  report_generator.mjs  # PowerPoint 图表与页面生成
使用说明.txt             # 简明使用说明
```

打包后的主程序和 Python 运行环境不进入源码历史，完整 Windows 包通过 [GitHub Releases](https://github.com/longxiaoxiaoqi/NI-IV/releases) 发布。

## 隐私与数据安全

TDMS 数据在本机处理，不会上传到 GitHub。生成的 PPTX、CSV 和日志文件也保存在本地。建议在正式批量处理前先用少量样本验证结果。
