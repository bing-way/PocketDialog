# PocketDialog　随身文件窗

**给 Windows 的「打开」窗口接上手机相机。用「另存为」把文件交回手机。**

Use your phone from Windows Open and Save As dialogs. Capture pages, fit them into one PDF, or pick up an export in your phone browser.

**[下载 Windows x64 免安装版 · 3.2 MB](https://github.com/bing-way/PocketDialog/releases/download/v0.2.0/PocketDialog-0.2.0-Windows-x64.zip)**　·　[22 秒演示](https://github.com/bing-way/PocketDialog/releases/download/v0.2.0/PocketDialog.mp4)　·　[版本说明](https://github.com/bing-way/PocketDialog/releases/tag/v0.2.0)　·　[English](README.en.md)

> v0.2.0 预览版。解压后运行 `PocketDialog.exe`，点「本机走一遍」即可试用。程序尚未签名。真机连接只限可信局域网，请用非敏感示例。

![实测演练，三张材料生成小于 100 KB 的 PDF，再取回一份回执](media/demo.gif)

## 一次填表

电脑上的报名表只接受一个小于 100 KB 的 PDF。材料是手里的三张纸。

1. 运行 `PocketDialog.exe`。真机试用时，点「连接手机」，选择可信局域网对应的私有 IPv4 网卡。
2. 在网页点「选择文件」。等 Windows 文件窗口出现，按 **Ctrl + Alt + J**，再点「开始接收」。
3. 手机扫码打开浏览器，点「多张照片合成 PDF」。拍摄或从相册选图，调整页序、旋转方向，设定大小上限。
4. 手机先生成 PDF。可先存一份查看清晰度，再把文件名和大小发给电脑确认。
5. 核对两端的六码，在电脑上点「接收并填入」。检查原窗口里的路径，由你点「打开」。网站随后可能立即上传。

反向操作也用 **Ctrl + Alt + J**。在「另存为」窗口让工具填入一次性的本机中转路径，由你点击「保存」。写入稳定后，再决定是否发给已配对的浏览器。页面收到文件后还需点「保存到本机」。

## 无需手机的演练

完整解压 Windows x64 预览包，保留旁边的 `engine` 目录。双击 `PocketDialog.exe`，点「本机走一遍」。在本机浏览器点「多张照片合成 PDF」后，会多出「用三张示例材料体验」按钮。程序另起独立进程显示真实的 Windows 文件框，最后核对 Windows 返回给应用的文件路径。

也可单独打开 [离线报名表](demo/报名表.html) 试用自己的浏览器。表单仅检查大小、后缀和开头的 PDF 标记。演练输出包括 [三页示例 PDF](demo/申请材料.pdf) 与 [活动回执](demo/活动回执.txt)。[完整快速开始](demo/快速开始.txt) 包含适用格式、目录和故障处理。

## 接入方式

| 部分 | 工作方式 |
| --- | --- |
| [文件对话框](windows/DialogTarget.cs) | 仅在调用时检查目标窗口。按类名、控件层次与按钮语义识别两类标准对话框，记录窗口、控件、进程、线程和原文字。写入前再核验。 |
| [保存路径](windows/SaveSlot.cs) | 每次创建独立目录。等窗口关闭，按原名或软件补充的单个后缀找候选文件，多次核对长度和修改时间。 |
| [传输引擎](core/main.go) | 用标准输入输出与桌面端通信。只绑定指定 IPv4 地址和一个临时端口，配对一个浏览器。关闭、断开、父进程输入结束或到期后停止。 |
| [手机页面](core/phone.js) | 打包在引擎内。拍照与选图使用系统文件输入框，生成 PDF 使用浏览器 Canvas 和[图片式 PDF 编码](core/stack.js)。 |
| [传输记录](core/frames.go) | Go 和浏览器使用 NaCl secretbox 分块处理内容，每块检查方向、任务号和顺序。浏览器收到并验证文件后再回执。 |

桌面端不安装驱动、后台服务或浏览器扩展，不模拟确认点击。正式版只在运行时注册快捷键。无匹配或窗口改变时，使用文件卡片、复制路径或直接收发。关闭不会删除已接收、已导出的文件。主窗口「收发目录」指向 `%LOCALAPPDATA%\PocketDialog`。

## 限制与隐私

- 当前预览面向 Windows x64 与 .NET Framework 4.8。可执行文件未做代码签名。非标准对话框、管理员程序、特定语言的自定义按钮和文件夹选择窗口未保证兼容。
- 默认使用 `127.0.0.1`。选择真实网卡后，同一局域网的设备才能尝试连接。防火墙或无线客户端隔离可能阻断连接。程序不会自动改规则。
- 同一页面可在十分钟内分次收发，每次一份，每份最多 128 MiB。先保存当前取件再开始下一次。用手机合成时每次最多 12 页，按最终 PDF 字节数比较上限。压缩可能使小字不清，合成页不含 OCR 文字层。
- 新建会话的随机密钥放在二维码网址的片段内。片段由浏览器处理，常规 HTTP 请求不会发送该片段。[MDN 对 URL 片段的说明](https://developer.mozilla.org/en-US/docs/Web/URI/Reference/Fragment)
- 内容和文件名使用 [Go secretbox](https://pkg.go.dev/golang.org/x/crypto/nacl/secretbox) 与 [TweetNaCl.js](https://github.com/dchest/tweetnacl-js) 保护。首次网页和脚本通过 HTTP 分发，无法验证网页来源，主动篡改页面仍可能取得数据。设备地址、请求路径和近似流量大小可见。**只在可信网络使用，请勿传敏感资料。** [MDN 对 TLS 的说明](https://developer.mozilla.org/en-US/docs/Web/Security/Defenses/Transport_Layer_Security)
- 只接收可信内容。扩展名与文件头检查无法替代安全扫描。浏览器和 Windows 可能保留下载、最近使用记录等本地信息。不要分享二维码或链接。
- 已用手机尺寸的 Chromium 页面、本机 Windows 文件框、Edge 与 Chromium 验证。实体安卓、iOS、跨设备 Wi-Fi、其他桌面软件需继续实测。详见 [测试记录与复现](test/README.md)。

## 本地构建

使用 64 位 Windows，安装 .NET Framework 4.8 和 Go 1.26 以上。二维码、浏览器脚本和 Go 模块已随源码提供，构建脚本使用 vendor 模式。构建无需 npm。

```powershell
.\build.ps1 -OutputDir "$PWD\out"
.\package.ps1 -BuildDir "$PWD\out" -ZipPath "$PWD\PocketDialog-preview.zip"
```

进入 `core` 后执行 `go test -mod=vendor ./...` 运行传输层测试。桌面演练用 `-TestBuild` 独立构建，不能将测试二进制混入预览包。

## 帮忙验证兼容性

欢迎在 [Issues](https://github.com/bing-way/PocketDialog/issues) 说明你使用的 Windows 版本、桌面软件、手机系统和浏览器，以及哪一步成功或失败。请用示例材料复现，避免贴出二维码、配对链接、完整路径或个人文件。

第三方组件及许可证见 [依赖说明](THIRD_PARTY.md)。
