# ImageView 项目协作说明

## 项目与边界
- 项目根目录为本文件所在目录；初始目录为空，非 Git 仓库。
- 交付目标：Windows x64 原生桌面图片查看与分析工具，便携发布、目标电脑无需安装运行环境，提供一键打包脚本。
- 使用 C# / WPF；当前开发机已确认 Windows 10、.NET SDK 9.0.308。业务实现尽量使用系统及 .NET 库，避免引入非必要依赖。
- 16 位图像必须保留原始采样精度；显示映射与原始像素/剖面数据分离。保存格式不支持原始精度时必须明确提示，不得静默降为 8 位。

## 协作与产物
- 中文界面与中文使用说明；错误必须可见，不得把未验证事项写成通过。
- 临时测试数据、截图与实验文件统一放在 `.agent-artifacts/`，正式测试放在 `tests/`，正式发布放在 `release/`。
- 不自动提交、推送或更改全局配置。更新本文件前重新读取，保留其他会话修改。
- 无外部 NuGet 业务依赖；图像编解码依赖 Windows WIC。目标 `net9.0-windows`，当前分发仅 Windows x64。

## 源码入口与不变量
- `src/ImageView.Core/PixelImage.cs`：原始交错 Gray/RGB/RGBA `float[]`，整数采样范围保持 0..255/65535；数组由实例持有，调用者不得修改。
- `src/ImageView.Core/ImageOperations.cs`：裁剪、像素中心双线性 resize、亮度/对比度/gamma、镜像、90°旋转、标注合成、原始精度剖面。RGB 灰度为 BT.601；剖面间距≤1像素、双线性采样。
- `src/ImageView.App/MainWindow.xaml(.cs)`：中文主窗口、文件库、最多四图同步对比、异步操作与保存。`ImageCanvas.cs` 处理图像坐标和鼠标；`ProfileChart.cs` 处理曲线与键盘采样。
- `Models.cs`：普通查看用冻结的 WIC BitmapSource 显示缓存，原始 `DocumentState` 通过 `EnsureLoadedAsync` 按需读取，`State` 在未加载时抛错。不要为了显示/元信息在 UI 线程访问原始像素或重复解码。已有原始状态使用 ConditionalWeakTable 复用显示缓存；不可见普通显示缓存预算约96MB。
- 文档状态、撤销/重做、标注栅格化也在 `Models.cs`。图像编辑前合并标注；合并灰度升级为同位深 RGB，不损失未覆盖区域原值。
- `MainWindow.Layout.cs`：每次启动简洁模式；仅用户开启高级工具后展示完整菜单和分析侧栏，高级默认不展开图片列表/剖面/信息栏，标注样式/增强/尺寸镜像/多页按组折叠。图片列表/工具侧栏/底部剖面/信息栏独立折叠，Tab统一切换。隐藏面板必须同时将其行列尺寸清零，保留恢复入口；普通模式禁用像素检查与十字线。
- `FolderImageIndex.cs`：单文件打开自动枚举同目录支持的图片，仅列名字不解码；采用Windows自然排序，当前图片仍为用户点开的文件。左右键按浏览列表导航；不同目录单文件打开替换旧列表，有未保存编辑须确认。图片默认不勾选，对比选择仅由用户勾选改变，切图不得偷偷加入对比。
- `MainWindow.QuickEdit.cs`：顶部常驻逆/顺时针90°及裁剪图标，普通模式也可用；裁剪确认/取消用临时浮条。编辑后才显示保存按钮，默认另存为。普通分辨率跟随编辑，文件大小是后台读取的源文件字节数，不把它当成未保存图像的编码大小。
- `WindowTheme.cs`：DWM深色系统标题栏，保留系统缩放/拖动/关闭等行为；Win10使用immersive dark，Win11可设caption/text颜色。实际外观仍受系统支持与高对比度控制。
- `ImageCanvas` 后台解码并发上限2，版本号丢弃过时结果；缩放/平移时快速插值，停止后恢复高质量。不要从UI线程等待显示解码锁；不要在OnRender或普通鼠标悬停重建BitmapSource。
- `WindowsIntegration.cs`：仅经用户确认后写HKCU候选项并打开默认应用设置，不写UserChoice/扩展名默认值、不提权、不自动更改本机默认程序。便携目录移动后重新注册；注销只清理匹配的本应用值，保留共享键和第三方数据。
- 原始数据与 BGRA32 显示分开；预览不改变分析值，必须应用后生效。JPEG/BMP高位导出须确认，透明 JPEG 在核心显式合成黑色背景。
- 核心保存先编码临时文件并检查实际格式再替换目标。多页文件仅导出当前页，覆盖原多页文件必须额外确认。EXIF/ICC/DPI等元数据不保留。

## 构建、测试与发布
- Windows + .NET SDK 9 或更新：`dotnet build ImageView.sln -c Release`。
- 正式核心测试为控制台自行断言：`dotnet run --project tests/ImageView.Core.Tests -c Release`，不是 `dotnet test`。默认输出根 `.agent-artifacts/core-tests`，可传目录参数。
- `dotnet run --project src/ImageView.App` 启动；`ImageView.exe --smoke-test --output <目录>` 执行真实 WPF 窗口、原生鼠标及按钮自动化测试，需要解锁的交互桌面，会移动鼠标。远程/锁屏导致原生输入不可用时可回退相同生产手势处理器，结果必须标记 `nativeMouseDrags=false`，不可把回退通过写成原生鼠标通过。
- `--viewing-test --output <目录>` 验证12张4096×3072 JPEG按需显示、缓存、连续切图与UI脉冲，产物位于指定临时目录；性能观测不等于无卡顿承诺。
- `dotnet run --project tests/ImageView.Integration.Tests -c Release` 默认不写注册表，仅校验路径/扩展名；带 `--allow-registry-writes` 的隔离HKCU测试需明确授权，不因功能开发自动运行。
- 根 `一键打包.bat` 调用 `powershell -NoProfile -File scripts/package.ps1`；脚本编译、核心测试、自包含单文件发布、打包和 SHA256。首次发布需下载微软 NuGet 运行时包。
- `scripts/package.ps1 -VerifyUI` 可追加发布 EXE 窗口验证。旧发布先备份到 `.agent-artifacts` 再更新交付文件；不要重命名可能正被编辑器占用的发布目录。
- Windows PowerShell 5.1 对无 BOM UTF-8 脚本的非 ASCII 字符不可靠，打包脚本保持 ASCII 字面量，中文说明文件按原字节复制。
- 使用程序无需安装 .NET；构建电脑需要 SDK。自包含 EXE 首次运行解压到用户临时目录。未签名，可能有 SmartScreen 提示。

## 已确认边界与验证要求
- 开发机 WIC 实测 Gray16/RGB48/RGBA64 的 TIFF/PNG 逐采样精确重读；支持原生 Gray32Float/RGBA128Float TIFF 读取。本机浮点 TIFF 编码会降到16位，核心检测后拒绝，不可声称浮点无损保存可用。
- 原生 RGB96Float、Gray64Float、BGR565、CMYK/未知格式不保证支持；拒绝未知高位格式，禁止用转8位来掩盖。
- 非分块大图工具，撤销限制约256MB/最多12步并至少留最近一步；大图仍受内存约束。
- 构建通过、核心测试、实际UI、跨电脑运行是不同验证等级。详见 `docs/VALIDATION.md`；尚未在干净的独立电脑验证时不得声称已做过该测试。
- 用户入口文档为 `README.md`、`docs/USER_GUIDE.zh-CN.md`；修改行为后同步修正文档，不记录临时测试目录或一次性进度。
