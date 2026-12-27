# HDBYvv MultiPlatform

<!-- android -->[下载 Android 1.0.6 修复版（261225）](https://github.com/lvyremix/HDBYvv-MultiPlatform/releases/download/android-v1.0.6-261225-fix1/HDBYvv-1.0.6-fixed-android.apk)<!-- /android -->

[Windows 和 iOS 下载](https://github.com/lvyremix/HDBYvv-MultiPlatform/releases/tag/v1.0.4-fix1) · [Android 同步记录](https://github.com/lvyremix/HDBYvv-MultiPlatform/actions/workflows/android-sync.yml)

Android 每 6 小时检查 [上游 Releases](https://github.com/leonwu85/HDBYvv/releases)，按 APK 文件名中的版本和日期判断更新。可在 Actions → Android upstream sync 手动运行。首次适配见下方 1.0.4 记录，新版本按方法结构定位，混淆类名可能不同。

发布前检查 GitHub 附件摘要、上游证书、包名、版本、补丁定位、重新打包结果、对齐和修复版签名。定位失败或有歧义时停止发布，请查看 Actions 失败日志。自动验证不包含真机播放和弹幕测试。

**安装注意**　Android 修复版沿用公开调试签名，签名不能作为发布者身份证明。请从本仓库 Releases 下载并核对 SHA256。上游原版与修复版签名不同，卸载前请备份数据。

## 1.0.4 初始适配记录

基于上游项目 [`leonwu85/HDBYvv`](https://github.com/leonwu85/HDBYvv) (`v1.0.4`) 进行反编译定位与修复，解决在透明代理 / Fake-IP / 软路由分流网络环境下无法加载抖音直播弹幕的问题，并同时提供 **Android 修复版 APK**、**Windows 单文件免安装客户端** 与 **iOS 原生 SwiftUI 客户端**。

---

## 一、抖音弹幕失效根因分析（逆向 `HDBYvv-1.0.4-release-261218.apk`）

1. **DNS / Fake-IP 与强制 `NO_PROXY` 问题（`vv5` / `n22` / `ls6`）**
   - `vv5.<clinit>` 仅在部分 Android SDK 版本启用了自定义 DNS `n22`；
   - `ls6` 对 `ds6.DOUYIN` 域名限制了仅 `live.douyin.com` 走自定义 DNS，且在未配置应用内代理时强制 `Proxy.NO_PROXY`，导致在旁路由 / Fake-IP (`198.18.0.0/15`) 或系统代理网络环境中连接失败；
   - IPv6/AAAA 查询或 Fake-IP 返回异常时未回退至国内权威 DNS（AliDNS `223.5.5.5` / `223.6.6.6`、DNSPod `119.29.29.29`）。
2. **硬编码 / 过期 `ttwid` Cookie（`q32`）**
   - 抖音 Webcast 弹幕拉取依赖有效的 `ttwid` Cookie；上游静态 Cookie 失效或未动态刷新时，`im/fetch` 会返回空数据或被拒绝。
3. **`im/fetch` 缺少 `fetch_rule=2` 与完整请求头（`s57`）**
   - `s57.p` 未附加 `fetch_rule=2`，`s57.q` 缺少默认 `Referer: https://live.douyin.com/` 与动态刷新后的 `Cookie`。
4. **Protobuf 响应缺少 GZIP 自动解压（`j22`）**
   - 部分抖音边缘节点返回带 `1f 8b` 头的 gzip 压缩 `Response` payload，直接送入 Protobuf 解码器会静默失败。
5. **缺失 `WebcastScreenChatMessage` 弹幕类型（`t22`）**
   - 飘屏/特别弹幕消息类型未加入解析白名单。

---

## 二、Android 端 7 处 Smali 修复明细

所有补丁脚本与 Java 辅助源码位于 [`android-patch/`](android-patch/)：

| 序号 | 目标类 | 修复内容 |
| --- | --- | --- |
| 1 | `com.hdbyvv.fix.DouyinFixHelper` | 新增工具类：Fake-IP 检测、IPv4 优先 DNS + AliDNS/DNSPod 回退、动态获取/缓存 `ttwid`、`fetch_rule=2` URL 补丁、`Referer`/`Cookie` 注入、gzip 自动解压 |
| 2 | `vv5.smali` | 移除 `if-lt v1, v4, :cond_2` 限制，所有 Android 版本均启用 `n22` DNS |
| 3 | `n22.smali` | 将 `:pswitch_0` 解析逻辑委托给 `DouyinFixHelper.resolveDns(String)` |
| 4 | `ls6.smali` | 移除 `"live.douyin.com"` 域名白名单限制，并移除无应用内代理时强制 `Proxy.NO_PROXY` |
| 5 | `q32.smali` | 在 `q32.r(String)` 与 `q32.p()` 中调用 `DouyinFixHelper.ensureCookie(...)` 自动补全最新 `ttwid` |
| 6 | `s57.smali` | 在 `s57.p(...)` 中调用 `patchImFetchUrl(...)`，在 `s57.q(qk1)` 中调用 `enrichImHeaders(...)` |
| 7 | `j22.smali` & `t22.smali` | `dm1` 解码前调用 `decompressIfGzip([B)[B`；`t22.a` 白名单补充 `WebcastScreenChatMessage` |

---

## 三、三端成品与安装说明

前往 [Releases (`v1.0.4-fix1`)](https://github.com/lvyremix/HDBYvv-MultiPlatform/releases/tag/v1.0.4-fix1) 下载对应平台成品：

### 1. Android 修复版 (`HDBYvv-1.0.4-fixed-android.apk`)
- 基于官方 `HDBYvv-1.0.4-release-261218.apk`（SHA256: `c78f6b98bc0da70c0ee3cbe5c4ee2cb2d2367cad3803ab1a9b410d24af82f6e8`）打补丁并完成 `zipalign` 与 `v1 / v2 / v3` 重签名。
- **注意**：由于签名与上游官方原包不同，请先卸载手机上的旧版 `HDBYvv` 后再安装此修复版。

### 2. Windows 单文件版 (`HDBYvv-Windows.exe`)
- `.NET 10` 自包含单文件客户端（内置离线 `hls.min.js` 与 `mpegts.js`，基于 WebView2，无 WebView2 时自动回退系统浏览器）。
- 支持 **抖音 / 哔哩哔哩 / 虎牙 / 斗鱼 / IPTV (M3U)**、直播流本地代理重写（解决 Referer 与跨域）、60fps 滚动弹幕、字号/透明度/速度/行数/描边设置、聊天侧栏、收藏与观看历史。
- 支持命令行无头模式：`HDBYvv-Windows.exe --headless --port 19527`。

### 3. iOS 原生 SwiftUI 版 (`HDBYvv-iOS-unsigned.ipa` & `HDBYvv-iOS-XcodeProject.zip`)
- 纯 SwiftUI + `AVPlayer` + `libz` (`15+32` 自动 gzip/zlib) + 原生 Swift Protobuf 解析器，零第三方 SPM 依赖。
- 已配置 `NSAppTransportSecurity` (`NSAllowsArbitraryLoads: true`) 以兼容抖音明文 `http://` HLS 拉流，并通过 `AVURLAssetHTTPHeaderFieldsKey` 注入 `Referer`/`User-Agent`。
- 使用 **AltStore / SideStore / TrollStore / Sideloadly** 自签安装 `HDBYvv-iOS-unsigned.ipa`；或解压 `HDBYvv-iOS-XcodeProject.zip` 后运行 `xcodegen generate` 使用 Xcode 编译。

---

## 四、本地测试与 CI 构建

桌面和 iOS 使用独立构建流程。
- `build-ios` (`macos-15`)：XcodeGen + `xcodebuild` 生成无签名 `.ipa`
- `build-windows` (`windows-latest`)：运行离线单元测试 + 发布单文件 `.exe`
- Android 使用 `.github/workflows/android-sync.yml` 独立检测、构建和发布。

### 免责声明
本项目仅供学习与网络协议调试交流使用，直播流及弹幕数据版权归各原平台及主播所有。
