# PhotoCut

<img src="PhotoCut/Assets/AppIcon.png" width="88" align="right" alt="PhotoCut 图标" />

一个面向 **Windows 的摄影批量挑片 / 删除工具**，用 WinUI 3 构建。

导入一个文件夹，缩略图里快速勾选、框选要保留的照片，然后一键删掉没勾的——删除走系统回收站，同名 **JPG / ARW 会成对处理**，适合从相机卡导出后清洗废片。

![PhotoCut 界面](docs/preview.png)

## 功能

**挑选**
- 按修改时间倒序扫描文件夹，支持 `.jpg` / `.jpeg` / `.arw`
- 同名 JPG / ARW 自动配对：删任意一个，另一个一起删（可在预览里看到配对信息）
- 勾选角标：未选是半透明细环，已选是纯白圆 + 深色对勾
- 当前预览的那张以「卡片抬升阴影」标出，不再是刺眼的蓝色描边

**框选（拖拽取框）**
- 独立的透明指针层接管拖拽，不与列表滚动抢手势；超过 3px 才算拖动，避免误触
- 拖动过程中实时高亮，靠近上下边缘会自动滚屏
- **扫过即选中**：向下拖超过一屏时，先前框住的不再被撤销
- `Shift` 追加、`Ctrl` / `Alt` 从已有选择中减去
- 框选结果可以「进入局部筛选」只看这批照片，处理完点「返回」回到全量（默认隐藏未框选的图，避免误判）

**筛选**
- 格式：全部 / JPG / ARW 分段控件
- 日期：全部 / 今天 / 昨天 / 最近 7 天 / 最近 30 天 / 自定义区间
- 重新导入文件夹时**沿用当前筛选**，不需要先切「全部」再切回来
- 计数显示「已选 M 张 / 显示 X / 共 Y 张」

**预览**
- 滚轮缩放（10% – 1000%）、拖拽平移（带边界夹紧）、双击复位
- 旋转 90° 查看
- 正确识别 **EXIF 方向**，竖拍照片不再躺倒
- 信息栏显示文件名、体积、修改时间与操作提示

**删除**
- 「删除选中」：删除勾选的照片
- 「删除未勾选」：**保留**勾选的、删掉其余，挑片工作流的主力操作
- 两种删除都有二次确认，且都走回收站，可找回

## 快捷键

| 按键 | 作用 |
| --- | --- |
| `Ctrl` + `A` | 全选当前筛选结果 |
| `Esc` | 取消正在进行的框选，或清空上一次框选结果 |
| `Shift` + 拖拽 | 框选追加到已有选择 |
| `Ctrl` / `Alt` + 拖拽 | 框选从已有选择中减去 |
| 双击预览 | 缩放复位 |

## 快速开始

**环境要求**

- Windows 10 1809（10.0.17763）及以上，推荐 Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows App SDK 运行时（2.1）；未安装时可改用自包含构建，见下

**构建与运行**

```bash
git clone https://github.com/Zefusn/PhotoCut.git
cd PhotoCut

# 运行
dotnet run --project PhotoCut/PhotoCut.csproj

# 仅构建
dotnet build PhotoCut/PhotoCut.csproj -c Release
```

仓库里没有 `.sln`，直接用 csproj 即可；如果系统里没有 Windows App SDK 运行时，加一个参数打成自包含：

```bash
dotnet build PhotoCut/PhotoCut.csproj -c Release -p:WindowsAppSDKSelfContained=true
```

产物在 `PhotoCut/bin/<Configuration>/net8.0-windows10.0.26100.0/win-x64/PhotoCut.exe`。

## 项目结构

```
PhotoCut/
├─ MainWindow.xaml.cs     主窗口：布局、缩略图网格、框选交互、预览手势（约 1900 行，UI 都在这）
├─ PreviewWindow.xaml     独立的预览窗口（辅助）
├─ App.xaml.cs            应用启动、窗口最大化、任务栏图标
├─ UI/AppTheme.cs         设计令牌（颜色/控件尺寸/字体）+ 按钮与分段控件工厂
├─ ViewModels/MainViewModel.cs  筛选、选择、局部视图、删除编排
├─ Models/PhotoItem.cs    单张照片的状态与角标画刷
└─ Services/
   ├─ FileService.cs      扫描目录、JPG/ARW 配对、回收站删除
   ├─ ImageService.cs     WIC 解码、缩略图、EXIF 方向校正
   └─ WindowIcon.cs       未打包应用的窗口图标
tools/icon/make_icon.py   应用图标生成脚本（Pillow）
docs/preview.png          README 截图
```

## 技术要点

几个实现上值得记一笔的结论，都来自实际踩坑：

- **框选**：用一层透明的 `Canvas` 独占指针事件，`CapturePointer` 并在捕获丢失时兜底，才能和 `ScrollViewer` 的滚动手势共存；提交时必须先记录松手位置再释放捕获——否则同步触发的 `PointerCaptureLost` 会丢掉最后一段位移，表现为「下拉时少选」。
- **滚动后的选择**：拖动中按「扫过的矩形」累积（只增不减），而不是每帧用当前矩形与可见区取交集再 diff，否则滑出视口的照片会被撤掉。
- **EXIF 方向**：`BitmapDecoder` 的 `ScaledWidth/Height` 作用在**旋转前**的坐标系，`RespectExifOrientation` 后要按 `OrientedPixelWidth/Height` 交换宽高再算缩放。
- **抬升阴影**：`ThemeShadow` 写在 `DataTemplate` 内部元素上静默不渲染，必须挂在容器（`GridViewItem`）上并设 `Translation=(0,0,28)`。
- **圆角**：`Border.CornerRadius` 不裁剪子元素，缩略图用 `ImageBrush` 当 `Border` 背景解决；预览区的圆角只能用合成层 `Compositor` 几何裁剪（XAML 的 `Clip` 只支持矩形）。
- **按钮文字竖直居中**：`ContentPresenter` 按字体行盒居中，中文字形只占行盒上方约 0.92em，直接放字符串会整体偏下；把内容换成自建 `TextBlock` 并设 `LineHeight = FontSize` + `BlockLineHeight` 才真正居中。
- **列表性能**：缩略图靠 `ContainerContentChanging` 懒加载并按令牌去重，批量填充用只发一次 `Reset` 的集合，勾选计数加抑制开关，几千张的目录也能秒开。

## 已知限制

- 只在 Windows 上运行；文件系统相关能力（回收站、Shell API）是 Windows 专有实现。
- 目前支持的扩展名是 `.jpg` / `.jpeg` / `.arw`，其它 RAW 需要自行在 `FileService` 里扩展。
- 不做任何图像编辑，旋转仅用于预览，不写回文件。

## 图标

`tools/icon/make_icon.py` 用 Pillow 生成 9 帧多尺寸 `.ico` 与 1024px PNG：

```bash
python tools/icon/make_icon.py
```

## 许可

本项目暂未声明开源许可证。如需在其它项目中使用，请先联系仓库作者。
