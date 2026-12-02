# 额度台 · Quota Desk

额度台是一个 Windows 托盘看板，可以并排查看 AI 套餐余量、API 余额和系统状态，也能阅读 RSS 新闻与博客。

![额度台桌面看板，左侧是各 AI 账户的套餐余量和 API 余额，右侧是 CPU、内存、网络和磁盘状态](./preview-quota-detail.png)

*图中账户和读数均为模拟数据。*

## 下载 Windows 便携版

1. 下载 [Quota Desk v1.12.0 便携包](https://github.com/bubbleyang90/QuotaDesk/releases/download/v1.12.0/QuotaDesk-1.12.0-windows-portable.zip)。
2. 将整个 ZIP 解压到一个文件夹。双击 `QuotaDesk.exe` 打开桌面看板。同目录的 `RssReader.exe` 既可从看板启动，也可独立运行。
3. 要显示自己的额度，在「账户面板 → 添加账户」中选择厂商，按提示连接账户或录入余额。

运行环境为 Windows 和 .NET Framework 4.8 或更高版本。已有版本可先从托盘菜单选择「退出额度台」，关闭独立阅读器，再将新版解压到原程序文件夹。

## 从源码构建

在源码根目录打开 PowerShell。构建使用 Windows 上 .NET Framework 自带的 C# 编译器，两个可执行文件会写入 `release` 文件夹。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -OutputDirectory .\release
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

测试使用模拟厂商响应、临时加密存储和本地界面渲染。无需真实密钥。

## 开始使用

双击 `QuotaDesk.exe` 或单击托盘图标打开卡片看板。「AI 额度」直接显示套餐余量和 API 余额。点「系统状态」或「世界时钟」，详情在当前行下方展开，再点一次或按 Esc 即可折叠。点「订阅阅读」会启动独立的 RSS 阅读器。

按住卡片右上角的六点把手拖动，看到插入线后松手即可保存顺序。卡片内部也能调整：拖账户标题可在同组账户间排序，拖额度读数可调整同一账户内的指标。处理器、内存、网络和磁盘可直接拖动，世界时钟展开后可拖城市表盘。用键盘聚焦拖动把手或小项后，按 Alt 加方向键可逐项移动。

在「管理组件」中可调整顺序，并为每个组件或额度账户选择「独占一行」或「半行并排」。相邻的两张半行卡左右并排。右键卡片也可以直接改宽度。系统状态默认占一整行，框内的四项指标随卡片宽度排成四列、两列或一列。缩窄窗口时整个看板会改为单列，拉宽后恢复原排布，重启后保留选择。

### 阅读新闻和博客

点「订阅阅读」或单独双击 `RssReader.exe`。点文章标题后，阅读器优先显示订阅源附带的正文，并将文章记为已读。如果来源只附摘要，阅读器先显示摘要，再自动从该篇原文链接读取正文。完成后，下方显示「网页正文」，可在当前窗口直接滚动到末尾。点「看订阅内容」可以切回。宽窗并排显示列表和正文，窄窗可点「列表」返回。默认订阅少数派和阮一峰的网络日志。[少数派订阅说明](https://sspai.com/post/24194) · [阮一峰订阅说明](https://www.ruanyifeng.com/feed.html)

如果原文网站需要登录、执行脚本或暂时无法连接，摘要仍可阅读。点「重试全文」可再次读取，点「浏览器打开」可查看原版排版、图片及登录后内容。

在阅读器中点「订阅源」，每行填写一个 RSS 或 Atom 地址，最多 10 个，也可清空后保存。打开阅读器或更改订阅源时会取回当前订阅文件中的文章，合并去重并按时间排序。按 F5 或点「刷新」可再次更新。网页正文按点选加载，关闭阅读器时释放。

关闭阅读器即结束阅读器进程和它发起的订阅请求。托盘额度台可继续独立运行。升级后首次启动额度台，会将已有订阅源、已读记录和配色复制到当前用户加密保存的 `%LOCALAPPDATA%\QuotaDesk\reader.bin`。

### 查看系统状态

「系统状态」用趋势线显示 CPU 占用和网络吞吐，用圆环显示物理内存和本地固定卷的已用比例。上下行速率分别显示，内存和磁盘的可用容量直接列在百分比下方。[查看界面示例](preview-system-status.png)

点「系统状态」可在原位展开，查看 CPU 用户态、内核态和空闲占比，核对物理内存用量与系统提交量，或逐卷查看磁盘空间。

「网络」概览汇总 Windows 识别为物理网卡的上下行速率和趋势，包含 Wi-Fi、以太网等物理接口上的局域网流量。例如，代理流量经过 Clash TUN 再从 Wi-Fi 发出时，概览只取 Wi-Fi 的发送速率。只检测到虚拟接口或接口类型无法确认时，仍可点「网络」查看各接口的读数。

网卡明细显示各接口的实时速率、累计流量，以及 Windows 提供的链路速率、地址、网关和 DNS。驱动提供包计数时，还能对照每秒收发包数和平均每包字节数，判断某个接口的高吞吐是否伴随大量小包。速率使用二进制单位，1 KiB/s 等于每秒 1,024 字节。概览可见时约每 3 秒采样，收起后约每 20 秒更新。首次采集或长时间休眠后，需要两次有效读数才能计算速率。

点「世界时钟」，当前行下方会显示本地、北京、东京、伦敦、纽约和 UTC 的指针表盘。表盘下方有数字时间、与本地的日期关系及当前 UTC 偏移。点「查看其他时区」可额外查看任一已安装的 Windows 时区，夏令时随系统时区规则换算。

### 查看 AI 额度

打开桌面看板即可在「AI 额度」中读到各账户明细。每个套餐时间窗口用一个小环显示额度，旁边是窗口名称和重置时间。多个账户随可用宽度并排，窗口较多的账户分到更多空间，缩窄后自动换行。同组账户若在同一分钟更新，时间只在组标题显示一次。

API 余额保留原币种和金额，有明确上限的额度可对照环形比例。一个账户超过四项指标时，可点「展开其余」查看全部。

有历史读数的账户刷新失败时，卡片保留上次成功的数值、时间及失败原因。等待首次读数的账户集中在「暂无读数」。点「AI 额度」右上角的「小窗 ↗」可进入独立额度视图，在「账户面板 → 添加账户」可连接新的数据源。

在「账户面板 → ⋯ → 配色」中选择「雾白鸢尾」或「极夜冰蓝」，也可在额度小窗直接切换。浅色方案使用 Radix 的 Slate 和 Iris 色阶，深色方案取自 Nord 的 Polar Night 与 Frost。[Radix Colors](https://www.radix-ui.com/colors/docs/palette-composition/understanding-the-scale) · [Nord](https://www.nordtheme.com/docs/colors-and-palettes/)

| 数据源 | 显示什么 | 如何接入 |
| --- | --- | --- |
| DeepSeek | 每种返回币种的 API 可用余额 | 开放平台 API Key。[余额文档](https://api-docs.deepseek.com/api/get-user-balance/) |
| MiniMax Global 套餐 | 按模型显示窗口剩余量及重置时间，厂商提供加成时保留加成后的上限 | 国际站套餐密钥。[套餐文档](https://platform.minimax.io/docs/m-plan/faq) |
| MiniMax Global API | 按量账户的可用余额原值 | 国际站按量 API Key。官方 CLI 原样显示该数值，币种与单位请对照自己的控制台。[官方 CLI 实现](https://github.com/MiniMax-AI/cli/blob/main/src/output/balance.ts) |
| OpenCode Go | 5 小时、每周、每月剩余百分比与重置时间 | Go 订阅对应的密钥。[Go 用量文档](https://opencode.ai/docs/console/go/) |
| OpenCode 钱包 | 手动记录的账户余额 | 在 Console 的 Billing 页面核对后填写。[Billing 文档](https://opencode.ai/docs/console/billing/) |
| OpenRouter | 账户美元余额，或单把密钥的剩余限额 | 账户余额使用 Management Key。普通 API Key 可查询密钥限额、生效预算及免费模型次数，具体字段取决于账户。[账户余额](https://openrouter.ai/docs/api/api-reference/credits/get-remaining-credits) · [密钥额度](https://openrouter.ai/docs/api/api-reference/api-keys/get-current-api-key) |
| ChatGPT · Codex | 本机当前登录账户的 Codex 各窗口剩余百分比及重置时间 | 先在本机 Codex 使用 ChatGPT 登录，再在额度台保存此数据源。自定义路径安装的 Codex CLI 可将其目录加入 PATH。[Codex 本机协议](https://developers.openai.com/codex/app-server) |
| ChatGPT · 网页聊天 | 手动维护各模型的额度、单位和重置时间 | 可给每个模型单独建一条记录，在卡片的「⋯」里更新。 |
| OpenAI · API 余额 | 手动记录 API 组织的余额 | 从 API 组织的 Billing 页面读取并填写。[账单说明](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform) |

## 查看与更新

- 「订阅套餐」和「API 额度」可分别筛选。一个厂商支持添加多个密钥账户，Codex 始终跟随本机当前的登录。
- 账户额度默认每 15 分钟刷新。账户面板右上角「⋯」可改为 5、15、30、60 分钟，或关闭定时刷新。底部按钮可随时重新查询。
- 刷新失败会保留上次成功的数值与时间。窗口重置时间按电脑当地时区显示。手动账户到期后会提示核对，可编辑更新。
- 拖动任意边角可以调整宽高，拖动标题可以移动位置。小看板与账户面板分别记住尺寸。额度账户默认采用半行卡片，同一行最多两个。曾成功读取的账户优先显示，无历史读数且查询失败的账户合并在「需检查的账户」，点开可看原因。有重置时间的额度会按时间排列在卡片下方。
- 宽窗底部的「适应内容」会把窗口高度收至刚好容纳当前卡片和时间表，并保留宽度。
- 「置顶」让看板悬浮在其他窗口上方。点底部「账户面板」可管理账户，再点「桌面看板」回到小窗。
- 看板右上角的横线、窗口关闭或最小化都会收起到系统托盘。后台继续按设置刷新，任务栏不显示应用按钮。单击托盘图标或再次双击程序可唤回看板。要彻底退出，可右击托盘图标选择「退出额度台」。
- 在「账户面板 → ⋯」中可以启用「登录 Windows 后在托盘启动」。如需从快捷方式或命令行直接静默启动，在可执行文件路径后加 `--background`。重复后台启动会保留当前窗口状态。
- 账户密钥和快照通过 Windows 当前用户的 DPAPI 加密，保存在 `%LOCALAPPDATA%\QuotaDesk\settings.json`。密钥只在所选数据源的查询中使用。移除卡片会删除该账户的本地记录。

## 开源许可

Quota Desk 与随附的 RSS 阅读器采用 MIT 许可。Radix Colors 和 Nord 配色的版权及许可声明随便携包分发。[项目 MIT 许可证](LICENSE) · [第三方许可声明](THIRD-PARTY-NOTICES.txt)
