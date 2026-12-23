# 批改邦「教室远程喊话」→ ClassIsland 主界面文本组件

老师用批改邦发教室远程喊话时，教室机的 ClassIsland 主界面组件行里会多出一段文字：**「⚠ 王老师：请各班班长现在到广播室领跳绳」**，无底色黑字、开头红黄交错闪几下，普通喊话显示到设定时长（上限默认 15 分钟）后收回成浅灰的「无通知」；老师在批改邦里选了「长时间显示」的那条则一直保留到关机，上课也不隐藏。

整件事由两部分组成：

| 组件 | 作用 | 产物 |
| --- | --- | --- |
| `PigaibangShout`（ClassIsland 插件） | 在本机 `127.0.0.1:52100` 收喊话，把「批改邦喊话」组件插入主界面并显示文字 | `PigaibangShout/cipx/PigaibangShout.cipx` |
| `PigaibangPatcher`（补丁工具） | 在批改邦 `app.asar` 里装一个**页面钩子**，接管业务页的 WebSocket 消息，把喊话 POST 给插件 | `PigaibangPatcher/dist/PigaibangPatcher.exe` + `重打补丁.cmd` |

数据流：

```
老师发喊话 → 批改邦服务器 → 教室机批改邦业务页（WebSocket 收到 remote_shout_v2）
   → 补丁装的页面钩子解析这条帧
   → POST http://127.0.0.1:52100/shout
   → 插件收到 → 主界面插入「王老师：喊话正文」→ 到时自动隐藏
```

## 为什么必须钩住页面里的 WebSocket

这是整件事最容易踩空的一环，实测结论：

- 早期做法是接管主进程的 `ipcMain.handle("shout-popup:show")`，以为喊话会走这条 IPC。用 CDP 手工调用时确实能转发成功，**但真实喊话从来不调它**——抓包显示真实喊话是服务器通过 WebSocket 推一条 `announcement` 帧（内容 `{"type":"remote_shout_v2","text":"…","displayDurationMs":30000,...}`），业务页自己就用页面内全屏 + TTS 播报了，压根不碰 `desktopApp.shoutPopup.show`，所以 IPC 补丁永远等不到消息。
- 因此补丁点必须下沉到页面主世界的 `window.WebSocket`：在构造器上挂钩，任何喊话帧进来都先被我们看一遍再交给页面。
- 注入方式：主进程在 `app.whenReady()` 里生成 `<userData>\pgb-ws-hook.js`，用 `session.setPreloads()` 附加成第二个 preload；该 preload 只用 `require('electron').webFrame.executeJavaScript()` 在**页面脚本之前**执行钩子代码。窗口是 `sandbox: true`，但 `webFrame` 在沙箱 preload 里可用，这就绕开了"沙箱没有 node 模块"和"CSP 挡注入"两个坑。

## 安装

1. **装插件**：ClassIsland → 设置 → 插件 → 从本地安装 → 选 `PigaibangShout.cipx`，重启 ClassIsland。启动后约半分钟插件就位，主界面会自动插入喊话组件（平时隐藏、不占位）。
2. **打补丁**：完全退出批改邦（托盘图标右键 → 退出），双击 `PigaibangPatcher/dist/重打补丁.cmd`，直接回车用默认路径。看到「补丁完成」后重新打开批改邦。
3. **自检**（ClassIsland 开着时执行，主界面应出现这段文字，到点自动消失）：

```powershell
Invoke-RestMethod -Uri http://127.0.0.1:52100/shout -Method Post -ContentType "application/json; charset=utf-8" `
  -Body ([Text.Encoding]::UTF8.GetBytes('{"message":"测试喊话","senderName":"测试老师","durationMs":15000}'))
```

返回 `{"ok":true,"suppress":true}` 即正常。

## 配置

所有设置都在 **ClassIsland → 设置 → 插件 → 「批改邦喊话」** 这一页里，改完即时保存生效：

| 设置项 | 默认 | 说明 |
| --- | --- | --- |
| 显示时间（秒） | 30 | 喊话在主界面停留多久 |
| 字体大小 | 22 | 正文表号 |
| 显示发送人 | 开 | 正文前是否带「王老师：」 |
| 用户名 → 老师名字 | 空 | 按批改邦用户名逐个指定显示成哪位老师，用「＋」加多条 |
| 默认名字 | 空 | 对照表没匹配到的用户名统一用它，留空显示原用户名 |
| 空闲时隐藏组件 | 关 | 关着时没喊话显示一行浅灰「无通知」 |
| 固定使用上面的显示时间 | 关 | 关：优先用老师发的时长；开：一律用上面的秒数 |
| 上课时隐藏普通喊话 | 开 | 上课期间不显示普通喊话，已显示的立刻收起；长期保留的那条不受影响 |
| 下课时一直显示到上课 | 开 | 下课时收到的喊话一直挂到上课（最多 30 分钟） |
| 开头红黄交错闪烁 | 开 | 刚出现时文字在红黄之间来回闪，闪完回黑字 |
| 闪烁时长（秒） | 6 | 红黄交错闪烁持续多久，0 表示不闪 |
| 监听端口 | 52100 | 改了要重启 ClassIsland 并用新端口重打补丁 |
| 最长显示时间（秒） | 900 | 普通喊话最多显示多久（15 分钟），0 = 不限制 |
| 抑制批改邦自己的弹窗 | 开 | 让批改邦不再弹它自己的桌面窗口 |
| 测试 | — | 「发送一条测试喊话」直接打本地接口自检 |

这些值实际写在 `<ClassIsland 安装目录>\data\Config\Plugins\doubao.pigaibang.shout\settings.json`，设置页是它的可视化界面（`ShowTextComponent`、`AlsoShowNativeNotification`、`AccentColor` 三个只在 JSON 里）。

日志：同目录 `log.txt`，每条请求都会记一行 `请求 POST /shout body=…`，便于排查。

接口对跨域已放行（`Access-Control-Allow-Origin: *` + `Allow-Private-Network: true`），所以页面里直接 `fetch` 也能到；同一条喊话在 15 秒内重复到达（例如主窗口和班务大屏各收一次）只显示一次。

主界面组件本身没有独立设置项，避免和插件设置页出现两套配置。空闲态默认显示一行浅灰「无通知」，喊话到达时切成无底色黑字 + 黄色三角感叹号。插件启动时会把组件插到主界面第一行第 2 个位置，**不写进你的布局文件**，重启后自动重新插入，所以不会越积越多。想固定位置就在「主界面编辑」里手动调一次并保存。

## 维护

- **批改邦自动更新会覆盖 `app.asar`（补丁失效）**：退出批改邦后重跑一次 `重打补丁.cmd`。工具对已打过的包会直接提示「无需重复处理」，重装后若已失效，先 `copy /y D:\pigaibang\resources\app.asar.bak D:\pigaibang\resources\app.asar` 还原再打。
- **排查"喊话没反应"**：按顺序看三处——
  1. 批改邦 `%APPDATA%\批改邦\startup.log` 有没有 `pgb page hook installed: …\pgb-ws-hook.js`（没有说明补丁没生效）；
  2. 插件 `log.txt` 有没有 `请求 POST /shout`（没有说明页面钩子没接住帧，可能要重启批改邦让钩子早于页面加载）；
  3. 有请求但界面没字，说明组件没挂上主界面（重启 ClassIsland，等 30 秒）。
- **还原批改邦**：`copy /y D:\pigaibang\resources\app.asar.bak D:\pigaibang\resources\app.asar`（每次打补丁前都会把原件备份成 `app.asar.bak`）。
- **确认插件在跑**：`Get-NetTCPConnection -LocalPort 52100 -State Listen`。
- 新版批改邦若改了主进程结构，工具会报「结构与预期不一致」或「找不到 app.whenReady 段落」，需要重新适配 `PigaibangPatcher/Program.cs` 里的 `HandlerAnchor` / `ReadyAnchor`。

## 已知限制

- 转发走本机回环（127.0.0.1），批改邦与 ClassIsland 必须装在同一台教室机上。
- 页面钩子依赖 preload 早于页面脚本执行。若某次打开批改邦时钩子没抢到（页面先建好了 WebSocket 连接），重启一次批改邦即可；正常冷启动不会发生。
- 批改邦自己的全屏播报仍然会出现（我们只是"旁听"它的 WebSocket，不去拦它的播放）。如果教室里不想让它同时全屏，需要在批改邦侧关掉或后续再加抑制。
- 只在 Windows + ClassIsland 2.1.0.1 上验证过。插件里自绘置顶窗口的方案在这版 ClassIsland 上不稳定（`PlatformImpl is null`，窗口不显示甚至进程退出），因此走的是 ClassIsland 自己的组件体系，不要回退。
