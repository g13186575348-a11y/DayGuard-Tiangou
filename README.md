# DayGuard · 天狗

Windows 桌面服务保活看门狗：守住本机常驻代理进程，死了自动拉起、计划任务丢了自动重注册，托盘图标按健康状态变色。

## 核心功能
- 周期探活本机回环端口上的常驻代理，异常时自动重启并气泡通知
- 计划任务缺失时自动重注册；目标未安装时只报告、不反复修复
- 无窗口守护进程（`DayGuardWatch`，GUI 子系统编译，每分钟任务不再闪终端窗抢焦点）
- agent CLI：`--help` / `status --json` / `repair`；纯逻辑层 `core/dayguard_core.py` 附单元测试
- 界面跟随系统深浅主题

## 状态
进行中。桌面端 v1.1.1 已在真机日常运行；核心逻辑层 v2.0.0。

## 构建
Windows 上用系统自带 C# 编译器（csc）编译 `src/ChaiGuard.cs`（托盘程序）与 `src/DayGuardWatch.cs`（`/target:winexe`）。
令牌从同目录 `token.txt` 读取（不入库，见 `.gitignore`），首次运行前自行生成随机令牌写入该文件。
