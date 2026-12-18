# DayGuard·天狗 — agent CLI

快桥保活托盘 App（原 ChaiGuard）。每 10 秒守 ChaiAgent(28765)/MuseWinClient(28766)，
连续 2 次无响应自动修复（任务缺失则重注册，schtasks /end+/run，20 秒复探），
气泡通知 + `~/ChaiGuard/guard.log`。ChaiGuardWatch 任务每分钟守它本身
（RestartCount 对外部杀进程不触发，别只靠它）。

## 界面（v1.1.1，2026-12-15，未部署真机）

窗口/托盘菜单/标题栏跟随系统深浅主题（AppsUseLightTheme + 主题变更
实时重刷）；托盘图标按健康变色（黄=检查中、绿=正常、红=有部件无响应）；
日志列表禁选中、只在贴底时自动滚动；收起到托盘的气泡只弹第一次。
控件为原生 WinForms 不透明面，未做合成玻璃（要真玻璃须整窗改合成树，
工具窗暂不值得）。构建仍单文件 csc，换 exe 前停 DayGuard+Watch 的
规矩不变。

## CLI（v1.1.0 起，2026-12-14）

```
DayGuard.exe --help            全部命令
DayGuard.exe status --json     探活+安装+任务状态，结构化输出
DayGuard.exe repair --json     对已安装但无响应的部件 schtasks /run 拉起后回报状态
DayGuard.exe                   无参数 = 托盘保活窗口（单实例 Mutex）
DayGuard.exe --tray            只进托盘不弹窗（部署/自启不抢前景）
```

status --json 字段：`ok/app/version/home/agent{installed,ok,task,port}/winclient{...}/guard_task`。
`installed=false` 表示目标目录缺本体（ChaiAgent.ps1 / MuseWinClient.exe），
此时保活只报「未安装」、不反复修复不弹气泡，等目标先装好。

## 路径与别名

- 路径跟当前用户目录走：`%USERPROFILE%\ChaiGuard|ChaiAgent|MuseWinClient`
  （v1.1.0 修掉旧版写死的 `C:\Users\your-user`，jy 上用户是 your-user）。
- 界面名 DayGuard·天狗；计划任务名、目录名、源码名保留 ChaiGuard 作别名。
- 换 exe 前先停 DayGuard/ChaiGuard 进程（它 3 秒内拉回旧进程，copy 会静默失败），
  且停 ChaiGuardWatch 防分钟守卫拉回；换完核文件大小/哈希再启动。
- 注册计划任务走 SSH 会话；桌面会话建任务被拒 0x80070005，schtasks /run、/end 可用。
- 编译：`csc /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll`（.NET Framework csc）。
  云端 mcs 编译只作语法冒烟，真机验收以 jy 上 status --json 与托盘实测为准。
