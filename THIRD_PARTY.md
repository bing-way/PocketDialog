# 随包依赖

运行时使用 Windows 自带的 .NET Framework 组件。手机浏览器页面所需脚本都在传输引擎中，运行时不从 CDN 加载脚本。

| 组件 | 固定版本 | 来源与随附许可 |
| --- | --- | --- |
| Go 标准库和运行时 | 本次构建 go1.27.5 windows/amd64 | [Go](https://go.dev/) 的 LICENSE 由构建脚本从编译器目录复制至 engine/Go-LICENSE.txt |
| skip2/go-qrcode | v0.0.0-20200617195104-da1b6568686e | [项目](https://github.com/skip2/go-qrcode) · [许可](core/vendor/github.com/skip2/go-qrcode/LICENSE) |
| golang.org/x/crypto | v0.62.0 | [项目](https://pkg.go.dev/golang.org/x/crypto) · [许可](core/vendor/golang.org/x/crypto/LICENSE) |
| golang.org/x/sys | v0.51.0 | [项目](https://pkg.go.dev/golang.org/x/sys) · [许可](core/vendor/golang.org/x/sys/LICENSE) |
| TweetNaCl.js | 1.0.3 的 nacl-fast.min.js | [项目](https://github.com/dchest/tweetnacl-js) · [许可](core/third_party/tweetnacl/LICENSE) |

Go 模块的版本和校验记录可在 [go.mod](core/go.mod)、[go.sum](core/go.sum) 和 [vendor/modules.txt](core/vendor/modules.txt) 中核对。浏览器依赖来自 npm 包 tweetnacl@1.0.3，下载包核对了仓库提供的完整性值。独立脚本 SHA-256 为 `3ec535c004aeeb225785d8e93fb33bf99f52e399bd7dfc01969b5629baea5131`。

Playwright、Chromium、Edge、Python 的测试库和 FFmpeg 用于验证或制作演示，不随应用二进制包分发。第三方许可只适用于对应组件。
