# 批改邦喊话通知（ClassIsland 插件）

把「批改邦 · 教室远程喊话」的内容直接显示在 **ClassIsland 主界面**上：老师一发喊话，主界面的组件行里就多出一段「王老师：请各班班长到广播室」的文本，停留设定时长后自动收起、布局复原。

可选：同时在屏幕顶部弹一个 ClassIsland 原生提醒遮罩（默认关闭）。

## 工作原理

```
老师发喊话
      ↓
教室机 批改邦（已打补丁：页面钩子接住 WebSocket 喊话帧）
      ↓  HTTP POST http://127.0.0.1:52100/shout
插件 ShoutBridgeServer（极简 TcpListener）
      ↓
插件把「批改邦喊话」组件插入主界面 → 填入文字 → 到时自动隐藏
```

补丁为什么必须钩页面里的 WebSocket：真实喊话是批改邦服务器通过 WebSocket 推 `remote_shout_v2` 帧，业务页自己全屏播报，**从不调用** `desktopApp.shoutPopup.show`，所以接管主进程 IPC 的老方案收不到真喊话（手工 CDP 调用倒是能通，容易误判）。现在补丁用 preload + `webFrame.executeJavaScript` 在页面脚本之前改写 `window.WebSocket`，任意喊话帧都会被旁听一份再转给插件。

- 接口对跨域放行（`Access-Control-Allow-Origin: *`、`Allow-Private-Network: true`），页面里直接 `fetch` 也能到。
- 同一条喊话 15 秒内重复到达（主窗口、班务大屏各收到一次）只显示一次。
- 每条请求都会在 `log.txt` 记 `请求 POST /shout body=…`，方便排查。
- 组件是插件自己注册的主界面组件（`ComponentBase<ShoutTextSettings>`），插件启动时会把它插到主界面第一行的第 2 个位置；平时隐藏、不占位。
- 组件只存在于运行时的布局里，**不会写进你的主界面布局文件**；每次启动 ClassIsland 由插件自动重新插入，所以不会重复堆叠。
- 想在「主界面编辑」里手动调整它的位置/宽度也可以，那时 ClassIsland 会把它存进布局，之后插件就不会再插入第二份。

## 安装

1. ClassIsland → 设置 → 插件 → 从本地安装，选择 `PigaibangShout.cipx`。
2. 重启 ClassIsland。
3. 打批改邦补丁（见项目根目录 README），否则批改邦不会把喊话转发过来。

程序集实际落在 `ClassIsland 安装目录\data\Plugins\doubao.pigaibang.shout\`。

## 配置

**全部设置都在插件自己的设置页里**：ClassIsland → 设置 → 插件 → 「批改邦喊话」（设置页分组在 `External`，也就是插件分区）。改一项就即时写入配置文件并生效，不用重启。

| 设置页里的项 | 默认 | 说明 |
| --- | --- | --- |
| 显示时间（秒） | 30 | 喊话在主界面停留多久 |
| 字体大小 | 22 | 喊话正文字号 |
| 显示发送人 | 开 | 正文前是否带「王老师：」 |
| 用户名 → 老师名字 | 空 | 按批改邦用户名逐个指定显示成哪位老师，用「＋」增加多条；用户名留空表示任意用户名都用这条 |
| 默认名字 | 空 | 对照表里没匹配到的用户名统一显示成这个名字，留空则显示原用户名 |
| 空闲时隐藏组件 | 关 | 关着时没有喊话显示一行浅灰「无通知」；打开则整段不显示 |
| 固定使用上面的显示时间 | 关 | 关时优先用老师发喊话时选的时长，没带时长才用上面的秒数；打开则一律按上面的秒数 |
| 上课时隐藏普通喊话 | 开 | 上课期间不显示普通喊话，已显示的也立刻收起，下课恢复；老师选了「长时间显示」的那条不受影响 |
| 下课时一直显示到上课 | 开 | 下课时收到的喊话不按秒数倒计时，一直挂到上课（最多保持 30 分钟） |
| 开头红黄交错闪烁 | 开 | 喊话刚出现时文字在红色和黄色之间来回闪，闪完回到正常黑字 |
| 闪烁时长（秒） | 6 | 红黄交错闪烁持续多久，0 表示不闪 |
| 监听端口 | 52100 | 必须与批改邦补丁里的端口一致，改了要重启并重打补丁 |
| 最长显示时间（秒） | 900（15 分钟） | 普通喊话最多显示多久，填 0 = 不限制；长期保留的那条不受限制 |
| 抑制批改邦自己的弹窗 | 开 | ClassIsland 显示喊话时让批改邦不再弹自己的窗口 |
| 测试 | — | 点「发送一条测试喊话」，直接打一次本地接口验证插件这一侧 |

配置文件仍是 `<ClassIsland 安装目录>\data\Config\Plugins\doubao.pigaibang.shout\settings.json`，设置页只是它的可视化界面（另外还有 `ShowTextComponent`、`AlsoShowNativeNotification`、`AccentColor` 只存在于 JSON 里）。

主界面组件本身没有独立设置项（`ShoutTextSettings` 是空的占位类），避免和插件设置页出现两套互相打架的配置。

视觉：空闲时是一行浅灰「无通知」、无底色；收到喊话时是无底色的黑字（`#1F1F1F`），开头在红色（`#E53935`）和黄色（`#FFC107`）之间每 450ms 交替闪，闪完回到黑字，前面是 ClassIsland 自带的 Fluent 三角感叹号图标（`FluentIcons.WarningFilled`，黄色），正文加粗，停留结束后自动回到「无通知」。

## 自检

- 端口在听：`Get-NetTCPConnection -LocalPort 52100 -State Listen`
- 插件日志：`<ClassIsland 安装目录>\data\Config\Plugins\doubao.pigaibang.shout\log.txt`
- 手动发一条测试喊话（ClassIsland 开着时，主界面应出现这段文字）：

```powershell
Invoke-RestMethod -Uri http://127.0.0.1:52100/shout -Method Post -ContentType "application/json; charset=utf-8" `
  -Body ([Text.Encoding]::UTF8.GetBytes('{"message":"测试喊话","senderName":"测试老师","durationMs":15000}'))
```

## 兼容性

- ClassIsland 2.1.0.1（PluginSdk 2.1.0.1，.NET 8），仅 Windows
- 批改邦自动更新会覆盖 `app.asar`，更新后需重新运行一次 `PigaibangPatcher.exe`

## 更新日志

### 1.0.2

- 长期保留只给老师在批改邦里选了「长时间显示」的那条（payload `durationMs = 0`）：不自动消失、上课也不隐藏，一直留到关机
- 其他普通喊话：上课时隐藏，「最长显示时间」默认 900 秒（15 分钟），可自行调整
- 长期喊话写入 `long-shout.json`，ClassIsland 重启（未关机）后自动恢复；关机后自动丢弃
- 设置页改为「上课时隐藏普通喊话」开关与「清除长期喊话」按钮，去掉按秒数猜长期保留的阈值

### 1.0.1

- 去掉正文后的黄色底块，改成无底色
- 正文配色改为黑字；开头闪烁改为红（`#E53935`）黄（`#FFC107`）交错
- 新增「自定义发送人名字」：留空时自动使用批改邦里老师的默认用户名
- 修正插件安装位置（`data\Plugins`）与打包内容

