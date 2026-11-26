# ImageView

Windows 原生图片查看与像素分析工具。中文深色界面，所有处理在本地完成。

## 直接使用

- 打开 [release/ImageView-1.2.0-win-x64/](release/ImageView-1.2.0-win-x64/)，运行 **ImageView.exe**。
- 分发文件：[ImageView-1.2.0-win-x64.zip](release/ImageView-1.2.0-win-x64.zip)。
- Windows 10/11 x64；内置运行时，使用电脑无需安装 Python/.NET。
- 完整说明：[使用说明](docs/USER_GUIDE.zh-CN.md)。

## 功能

- 单张打开自动建立同目录自然排序浏览列表，左右键直接切图；对比图片默认不勾选。
- 普通模式常显分辨率与源文件大小，顶部小图标直接旋转/裁剪；编辑后显示保存入口。
- 深色系统标题栏；高级侧栏按组折叠，只在需要时展开图片列表与灰度剖面。
- 默认简洁看图界面；点击“高级工具”才展开完整菜单，侧边栏/底部区域独立折叠。
- 普通模式后台按需解码，显示缓存复用，快速切图不被旧结果覆盖；原始精度数据延迟到分析/编辑时加载。
- “⋯ → 设为默认看图程序”：当前用户候选项注册 + Windows 设置入口，不强改系统默认项。

- 多文件/文件夹/拖放打开、缩放、平移、100%、全屏、上一张/下一张、幻灯片、多页 TIFF。
- 原始 RGB/灰度/Alpha 像素检查，8/16 位整数与受支持的 32 位浮点 TIFF 读取。
- 直线灰度剖面、鼠标/键盘采样检查、数据表与 CSV。
- 裁剪、双线性 resize、亮度/对比度/Gamma、镜像、90° 旋转。
- 文字、圆、矩形、椭圆、直线标注与自定颜色；撤销/重做。
- 最多四张图的同坐标像素对比、同步缩放和平移。
- TIFF/PNG 高位保存，JPEG/BMP 转 8 位前提示；默认另存为，失败保护。

## 构建与一键打包

仅**构建电脑**需要 Windows 与 .NET 9 SDK 或更新版本，以及首次发布时访问 NuGet 下载微软运行时包。应用没有第三方 NuGet 业务依赖。

双击根目录 [一键打包.bat](一键打包.bat)。它编译、运行核心测试、发布自包含单文件 EXE，并生成便携目录、ZIP 和 SHA256。旧发布会先备份到 `.agent-artifacts/`，再更新同名交付文件；不会删除无关文件。

```powershell
# 仅开发编译
 dotnet build ImageView.sln -c Release
# 核心测试（控制台自行断言，不是 dotnet test）
 dotnet run --project tests/ImageView.Core.Tests -c Release
# 启动开发版本
 dotnet run --project src/ImageView.App
# 一键发布
 powershell -NoProfile -File scripts/package.ps1
# 追加真实窗口自动验证，需要桌面保持解锁、允许鼠标操作
 powershell -NoProfile -File scripts/package.ps1 -VerifyUI
```

临时数据和截图在 `.agent-artifacts/`；构建中间产物在各项目 bin/obj。发布目录不需要源码或测试文件。

## 结构

```text
src/ImageView.Core/       WIC 解码/编码、原始像素、图像运算与剖面
src/ImageView.App/        WPF 窗口、画布、标注、编辑历史、交互曲线
 tests/ImageView.Core.Tests/  无外部测试框架的正式核心测试
 scripts/package.ps1     构建、测试、自包含发布、压缩与哈希
 docs/                   中文用户指南和启动说明
 release/                便携目录与 ZIP
```

## 验证与限制

具体发布验证记录见 [验证说明](docs/VALIDATION.md)。目标为 Windows x64，不提供 macOS/Linux。高位图像显示为 8 位，但原始检查/分析保留精度。浮点 TIFF 无损输出受系统编码器限制，会拒绝降精度保存；标注保存时合并，元数据不保留。详情见用户指南。

此项目交付源码及本地构建，未进行数字签名；分发前可按组织要求签名及开展独立验收。微软组件的许可与引用见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
