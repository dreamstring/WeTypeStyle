<div align="center">

<img src="docs/icon.png" width="112" alt="WeType Style">

# WeType Style

**给 Windows 版微信输入法的候选栏换个颜色**

[![Release](https://img.shields.io/github/v/release/dreamstring/WeTypeStyle?style=flat-square)](https://github.com/dreamstring/WeTypeStyle/releases)
[![License](https://img.shields.io/badge/license-MIT-blue?style=flat-square)](LICENSE)
![Platform](https://img.shields.io/badge/Windows%2010%2F11-07C160?style=flat-square)
![Runtime](https://img.shields.io/badge/.NET%208%20Desktop-512BD4?style=flat-square)

</div>

---

微信输入法的候选框由 `wetype_renderer.exe` 用 Direct2D 绘制，选中项的绿色和白色文字都写死在代码里，没有配置或皮肤文件可改。WeType Style 通过改写这几处颜色常量，让候选条和展开面板的选中项变成你想要的样子。词库、云候选、V 模式都不受影响。

![主界面](docs/main.png)

## 功能

| 功能 | 说明 |
|---|---|
| **任意配色** | 选中项的底色、文字色任意设置；内置"微软浅灰"预设 |
| **颜色选择器** | 色相条 + 饱和度/明度面板，`#RRGGBB` 直接输入，H / S / L 数值微调，全屏吸色 |
| **实时预览** | 浅色、深色两种候选条按原生尺寸绘制，随系统深浅色突出当前生效的那种 |
| **试打区** | 在面板里输入拼音，候选条按当前颜色临时绘制，选词和上屏仍由输入法完成 |
| **一键应用 / 恢复** | 自动备份原版，替换前后校验，重启输入法服务后立即生效 |
| **U 模式** | 像微软拼音一样按 `u` 进入：笔画、拆字拼音、混合输入和 `uu` 符号模式，不切换输入法 |

## U 模式

U 模式默认关闭。在面板里勾选"输入 u 时打开 U 模式"，关闭面板后它会留在托盘里继续工作。之后在任意应用的输入框里：

| 输入 | 得到 | 说明 |
|---|---|---|
| `u` + `hspn` | 想、本、相…… | 笔画：h 横、s 竖、p 撇、n 捺、z 折 |
| `ushuishuishui` | 淼 | 拆字拼音：按部件的读音依次输入 |
| `uniuniuphhs` | 犇 | 拆字与笔画混合：每个部件写拼音或笔画都可以 |
| `uu` | 符号分类 | 再输入 `dw` 单位、`xh` 序号、`ts` 特殊、`bd` 标点、`jh` 几何、`sz` 数字、`zm` 字母 |

空格或数字 1–9 选字，`PageUp/Down` 或 `-` `=` 翻页，`Esc` 关闭。如果按 `u` 只是想用微信输入法原本的候选，按 `Esc` 或空格即可，那个 `u` 会交还给微信输入法。

按 `Enter` 选当前页的第一项。没有匹配时，原始字母串会成为唯一候选，例如 `uub` 上屏为 `uub`，继续输入 `d` 后则可选择 `【】〖〗` 等标点。单按左或右 `Shift` 始终输入原始字母串（包含实际键入的起始 `u`），并将切换键交给输入法处理。按空格或数字仍然选字。

可以单独启用 `Ctrl+Shift+U`。两个选项都关闭时不安装 U 模式键盘钩子，关闭面板即退出。启用任一选项后关闭面板会保留托盘图标，再次双击程序会唤回原窗口。升级前请从托盘退出旧版。新版不再把 U 模式的输入和选字写入临时日志。

U 面板贴着光标弹出，选中的字直接写入当前应用；整个过程不切换输入法，也不改动微信输入法的文件。数据来自开源的笔顺表（rime-stroke）、汉语拆字字典（chaizi）和拼音表（pinyin-data），约 11 万字，内嵌在程序里，不联网。候选顺序按字频排列，和微软拼音不会完全一致。

<details>
<summary><b>颜色选择器</b></summary>

<img src="docs/picker.png" width="400" alt="颜色选择器">

</details>

## 安装

1. 在 [Releases](https://github.com/dreamstring/WeTypeStyle/releases) 下载 `WeTypeStyle-x.y.z-win-x64.zip`，解压到任意目录。
2. 双击 `WeTypeStyle.exe`。这是自包含的单文件程序，不需要另装 .NET 运行时（所以体积约 140 MB）。
3. 选好颜色，点"应用到输入法"，在 UAC 弹窗中确认。

> 想换回去随时点"恢复原版"，文件会还原为和腾讯原版逐字节一致。

## 支持范围

| 项目 | 状态 |
|---|---|
| 候选条、展开面板选中项的底色和文字色 | 支持 |
| 新版本微信输入法 | 通过特征码定位绘制代码，绘制逻辑不变即可继续使用；未经实机验证的版本会提示 |
| V 模式面板 | 保持微信原样 |
| U 模式 | 由本面板提供，不依赖微软拼音 |
| 深色模式单独配色 | 暂不支持，浅色和深色共用同一组颜色 |
| 磨砂 / 透明面板 | 暂不支持 |

已在 **WeType 3.0.4.27 (x64)** 上验证。

## 注意

- 修改后文件的腾讯数字签名会失效（Authenticode 显示 `HashMismatch`）。实测候选框和输入法工作正常；区别是 Windows 不再给渲染进程 UIAccess 特权，在"以管理员身份运行"的窗口里候选框可能无法显示在窗口上方。
- 安全软件可能提示"签名失效的腾讯程序"，属于预期现象。
- 应用和恢复都需要管理员权限（写入 `Program Files`），每次会弹一次 UAC。
- 输入法升级后颜色会恢复为绿色，重新应用一次即可。如果新版本的绘制代码变化导致无法定位，面板会明确提示不支持，不会强行替换。
- 这是修改第三方程序文件的个人定制做法，仅限在自己的电脑上使用。

## 工作原理

面板在渲染器里通过字节特征码找到以下几处并改写：

1. 选中底色的两组 RGB 分量（浅色 / 深色主题各一组，`#00B176` / `#00A86F`）
2. 另一处列表绘制分支使用的浮点颜色
3. 选中文字画刷指向的 RGBA 颜色块，改指向放在只读数据节尾部空白区域里的自定义值

整个过程只改颜色，不改任何逻辑。"恢复原版"则逆向这些修改。因为是按特征码而不是固定偏移定位，所以新版本只要绘制逻辑不变就能继续使用。

## 开发

```powershell
cd src
dotnet build -c Release                                   # 开发
dotnet publish -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ../app   # 发布单文件
```

WPF / .NET 8，无第三方依赖。`WeTypeStyle.exe --shot <目录>` 可以重新生成文档截图。

## 许可

[MIT](LICENSE)
