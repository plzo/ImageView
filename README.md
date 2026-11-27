# ImageView

Windows 原生图片查看与像素分析工具。中文深色界面，所有处理在本地完成。

## 直接使用

### 安装版（新增）

- 双击 **[ImageView-1.2.0-win-x64-Setup.exe](release/installer/ImageView-1.2.0-win-x64-Setup.exe)**，按中文向导安装。
- 默认安装到 `%LOCALAPPDATA%\Programs\ImageView`，可选择其他可写的专用目录。
- 默认创建桌面快捷方式、开始菜单入口，并提供系统“应用和功能”卸载入口。
- 仅为当前用户安装，无需管理员权限；内置运行时，目标电脑不需要配置环境。
- 不更改默认看图关联，不覆盖现有便携版。详见 [安装说明](docs/INSTALLATION.zh-CN.txt)。

### 便携版（原样保留）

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

### 安装版独立打包

双击 **[一键打包安装版.bat](一键打包安装版.bat)**，读取现有对应版本便携文件，额外输出 `release/installer/*-Setup.exe`、SHA256 和构建来源记录，**不重编译、不覆盖便携版**。仅复制固定交付清单，不会把便携目录中的用户图片或日志装入安装包。

首次需要联网获取固定版本 Inno Setup 编译器与中文语言资源到 `.agent-artifacts/`，校验下载哈希和编译器签名；不安装全局工具。后续可复用已校验缓存。普通安装包封装只要求 Windows PowerShell 5.1+、curl 和已有便携版；隔离验证会启动实际程序，需要 Windows 桌面环境。

```powershell
# 独立生成安装包
powershell -NoProfile -File scripts/package-installer.ps1
# 同时验证隔离安装、快捷方式、重装、启动、卸载及便携版保护
powershell -NoProfile -File scripts/package-installer.ps1 -VerifyInstaller
```

`-VerifyInstaller` 编译专门测试配置，安装位置和快捷方式均重定向到 `.agent-artifacts/`，关闭真实卸载注册；不会把软件正式安装到本机。完整发行配置仍需在目标电脑验收真实桌面/开始菜单及系统卸载项。当前编译器启动信息显示 `Non-commercial use only`；商业发行前应核对 Inno Setup 的最新商业使用授权要求，不能仅凭构建通过推断授权完备。

临时数据和截图在 `.agent-artifacts/`；构建中间产物在各项目 bin/obj。发布目录不需要源码或测试文件。

## 结构

```text
src/ImageView.Core/       WIC 解码/编码、原始像素、图像运算与剖面
src/ImageView.App/        WPF 窗口、画布、标注、编辑历史、交互曲线
 tests/ImageView.Core.Tests/  无外部测试框架的正式核心测试
 scripts/package.ps1     便携版构建、测试、自包含发布、压缩与哈希
 scripts/package-installer.ps1  独立安装版封装、来源校验与可选隔离验收
 installer/ImageView.iss  中文/英文当前用户安装向导配置
 docs/                   中文用户指南和启动说明
 release/                便携目录与 ZIP
```

## 验证与限制

具体发布验证记录见 [验证说明](docs/VALIDATION.md)。目标为 Windows x64，不提供 macOS/Linux。高位图像显示为 8 位，但原始检查/分析保留精度。浮点 TIFF 无损输出受系统编码器限制，会拒绝降精度保存；标注保存时合并，元数据不保留。详情见用户指南。

此项目交付源码及本地构建，未进行数字签名；分发前可按组织要求签名及开展独立验收。微软组件的许可与引用见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
