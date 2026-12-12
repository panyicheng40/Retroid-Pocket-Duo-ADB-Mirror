# Retroid Pocket Duo ADB Mirror

在 Windows 上通过 ADB 实时查看 **Retroid Pocket Duo** 上下两块屏幕。

不是把 scrcpy 窗口塞进一个壳里，而是用 **DWM 缩略图**把两路 scrcpy 的画面合成到自己的窗口里，
所以整个画面区域都是本程序的，**可以在画面里直接点击操作，也可以把 APK 直接拖进窗口安装**。

- 主屏 = 1920×1080（16:9），副屏 = 1280×960（4:3），两屏等高、副屏宽度是主屏的 0.75 倍
- 机身按真机毫米尺寸绘制（Material Design 极简外壳，无图片依赖），屏间距按产品图实测 ≈ 25.2 mm
- 单文件 C# 5 语法、只依赖 .NET Framework 4.x 自带程序集，**免安装、免运行时、免 NuGet**
- 自带 scrcpy-server、自动查找 adb，配置写在程序目录，整个文件夹拷到 U 盘即可带走

---

## 功能

| 功能 | 说明 |
| --- | --- |
| 双屏实时镜像 | 主屏 + 副屏两路 scrcpy 同时推流，副屏用 `--display-id=2` 指定 |
| 画面内直接操作 | 鼠标点击/拖动按屏幕坐标换算成 `adb shell input -d <n> tap/swipe` |
| 键盘直接输入 | 窗口获得焦点时，按键转成 `input -d <n> text`；副屏有输入框时键盘直达副屏 |
| 拖入 APK 即安装 | 从资源管理器把 `.apk` 拖到窗口任意位置即 `adb install -r`，画面边缘高亮 + 文件名提示 |
| 一键重连 | scrcpy 掉线后点「重连」，自动清理本标题的残留进程再重开 |
| 真机比例机身 | 上屏宽下屏窄、两屏等高、中间空档放机型字样，比例与实机一致 |
| 无图回退 | `device\duo-body.png` 存在就贴图，不存在就用内置矢量机身 |

## 为什么不用 scrcpy 原生窗口

scrcpy 自带窗口当然能看，但它有两个绕不过去的点：

1. **没有双屏合成视图**。RP Duo 要同时看上下两屏，开两个 scrcpy 窗口很别扭。
2. **`SetParent` 把 scrcpy 窗口嵌进来后，拖放会失效**。
   拖放命中测试走的是「光标下那个 HWND」，嵌进来的子窗口属于 scrcpy 进程，
   OLE 拖放会直接交给它，而我们收不到 `DragEnter`。

所以这里用 **`DwmRegisterThumbnail`**：把 scrcpy 窗口挪到屏幕外（`-8000,-8000`）并加
`WS_EX_TOOLWINDOW` 隐藏任务栏项，然后在自己的窗口里开一个「缩略图」矩形显示它的内容。
缩略图是 DWM 合成的画面，不产生子窗口，**拖放和鼠标事件都归本程序**。

## 屏幕几何（按真机）

| | 上屏 | 下屏 |
| --- | --- | --- |
| 分辨率 | 1920×1080（16:9） | 1280×960（4:3） |
| 尺寸 | 5.5" ≈ 121.8×68.5 mm | 4.5" ≈ 91.4×68.6 mm |
| 宽度比 | 1.00 | 0.75 |

两屏等高、屏间距按产品图实测 129 px ≈ **25.2 mm**，机身宽 162 mm。
所有数值固化在 `src\RpDuoMirror.cs` 顶部：

```csharp
private const int BodyW = 829;   // 参考坐标（机身正面图像素系）
private const int BodyH = 919;
private static readonly Rectangle BodyTopSrc    = new Rectangle(109, 49, 610, 342);
private static readonly Rectangle BodyBottomSrc = new Rectangle(184, 520, 461, 342);
private static readonly Rectangle M3Shell       = new Rectangle(78, 18, 672, 877);
```

详见 [`docs/屏幕几何.md`](docs/屏幕几何.md)。

## 使用

1. 设备打开「开发者选项 → USB 调试」，连上电脑
2. 双击 `RpDuoMirror.exe`
3. 看到两块屏幕即成功；标题栏右侧三个按钮：`主屏`（只开主屏）/`副屏`（只开副屏）/`控制`（开一个可交互的独立窗口）
4. 想装 APK：直接从资源管理器把 `.apk` 拖进窗口
5. 想点哪就点哪：鼠标在画面里点击 = 设备上点击；拖动 = 滑动

**注意**：点击/输入走的是 `adb shell input`，所以有一两百毫秒延迟。

## 环境要求

- Windows 10/11 x64
- .NET Framework 4.x（系统自带，无需安装）
- adb：程序按 `PATH` → 自带 `bin\` → `%ANDROID_HOME%\platform-tools` → `C:\Android\platform-tools` → 程序目录 的顺序查找
- scrcpy-server：本仓库不包含 scrcpy 本体，请把 [scrcpy release](https://github.com/Genymobile/scrcpy/releases) 解压后把
  `scrcpy-server` 放到程序目录的 `scrcpy\` 下（也可整份 scrcpy 目录放进去）

## 目录结构

```
RpDuoMirror.exe          主程序（58 KB，x64）
config.ini               窗口位置/大小等（首次运行自动生成）
app.log                  运行日志（含 layout/input/drag 关键行）
scrcpy\scrcpy-server     可选：自带服务端，免去推流时再找
bin\adb.exe              可选：自带 adb
device\duo-body.png      可选：自定义机身图（829×919 PNG，见 device/README.md）
app.ico                  图标
```

## 从源码构建

需要 Windows 自带的 .NET Framework 4.0 csc（`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）：

```powershell
powershell -ExecutionPolicy Bypass -File make-icon.ps1   # 可选：生成 app.ico
powershell -ExecutionPolicy Bypass -File build.ps1
```

`build.rsp` 里包含全部编译参数（x64、winexe、UTF-8 源码、图标、清单、程序集引用）。
源码是**单文件、C# 5 语法**（不用 `$""`、`?.`、`=>` 等新语法），所以在没有 VS 的机器上也能直接编译。

## 常见问题

**`Display Id '2' is not valid`**
`screencap -d` 收的是 SurfaceFlinger display id，不是 `displayId`。先
`adb shell dumpsys SurfaceFlinger --display-id` 拿到形如 `4630946671160541331` 的 id 再用。
本程序内部用的是 `displayId`，不受此影响。

**`adb exec-out screencap -p` 出来的 PNG 打不开**
Windows 下 adb 会做 CRLF 转换，多屏时还会往 stdout 混一段 `[Warning] Multiple displays...`。
要么走「设备端文件 → `adb pull`」，要么用二进制模式读取。

**副屏看着是黑的**
正常。副屏只有在有应用把 `Presentation` 挂上去之后才有内容；没有副屏界面时它就是黑的。

**两个 scrcpy 抢音频 / 端口冲突**
两路 scrcpy 必须用不同的 `--port`（本程序用 27183 / 27184），副屏那路要加 `--no-audio`。

**被安全软件拦**
程序会 `Start-Process` scrcpy 并执行 adb，属于正常行为；加白名单即可。

## 致谢 / Credits

- 屏幕尺寸、机身比例、两屏间距等**真机参数**来自 **[sf1110074/dual-screen-wallpaper](https://github.com/sf1110074/dual-screen-wallpaper)**
  （通用双屏掌机壁纸工作台）的机型参数与标定工具，感谢作者整理并公开这些数据。
- 推流内核：[Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)（Apache-2.0）
- 设备通信：[Android Platform Tools / adb](https://developer.android.com/tools/releases/platform-tools)

## License

代码以 MIT 协议发布，见 [LICENSE](LICENSE)。
scrcpy、adb 等第三方组件遵循各自协议，本仓库不包含它们。
