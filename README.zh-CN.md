[English](README.md) | **中文**

# SimRipper for macOS + Sim Studio

在 Mac 上把《模拟人生 4》的小人带进 Blender：从存档里选人、选服装，点一下就得到带骨骼、材质和影棚布光的模型。不需要 Windows。

![四套布光效果](docs/showcase.jpg)

*图中都是游戏自带的小人和服装，用 Sim Studio 布光，Cycles 渲染。*

## 安装

需要：Apple 芯片的 Mac、macOS 14 或更新版本、[Blender](https://www.blender.org/download/) 5.0 或更新版本、Mac 版《模拟人生 4》。

1. 在 [Releases](https://github.com/dannihuang178-star/simripper-mac/releases/latest) 下载 `sim_studio-…-macos-arm64.zip`，**不要解压**。如果 Safari 自动解压了，请右键下载链接，选“下载链接文件”，或换一个浏览器。
2. 打开 Blender，把 zip 拖进窗口，确认安装。

## 使用

![Sims 面板](docs/panel.jpg)

1. 在 3D 视图按 **N**，点 **Sims**。
2. 点存档右边的刷新按钮，选存档、小人和服装。第一次使用时，如果 macOS 询问是否允许访问“文稿”文件夹，请点允许。
3. 点 **导出并导入**。完成后灯光和镜头会自动摆好，文件保存在 `文稿/Sim Studio`。

- 布光：奶白清透、窗边侧光、韩式证件照、粉调爱豆
- 镜头：特写、半身、全身
- 材质滑块：皮肤通透、皮肤水光、眼神光、头发光泽、发丝柔软
- 渲染：“快速”用 EEVEE 调整，“成片”用 Cycles 出图

存档、游戏文件和 Mods 只读取，不会被修改。

## 关于 CC

导出的模型会包含你安装的自定义内容。请遵守 CC 作者的使用条款，不要转发含有别人作品的模型；发布渲染图时，建议注明作者。

## 命令行

安装 .NET 11 SDK（`brew install dotnet`）后，可以从源码直接运行：

```bash
./simripper list --all                        # 列出存档里所有人
./simripper export "Starling Reynard"         # 导出 .glb 到 export/
./simripper export "Starling Reynard" --outfit 2 --hq
./simripper export "Starling Reynard" --format dae   # 给 Blender 4.5 及更早版本
```

其他选项见 `./simripper --help`。每次导出还会生成 `_report.txt`，写明用到的 CC、捏脸参数和没找到的资源。

不用插件、直接在 Blender 里导入 `.glb` 时，把 Bone Dir 设为 **Temperance**，骨骼才会顺着手臂和腿的方向。

## 代码结构

- `upstream/TS4SimRipper`：原版代码（[CmarNYC-Tools/TS4SimRipper](https://github.com/CmarNYC-Tools/TS4SimRipper)，2026-02-08 的版本），主要改动用 `mac:` 注释标出
- `upstream/s4pi`：[s4pi](https://github.com/s4ptacle/Sims4Tools) 的 DDS / RLE 贴图解码
- `shim`：代替 Windows 图像、窗口控件和 DXT 解码 DLL 的部分
- `cli`：命令行入口和 glTF 导出（`Glb.cs`）
- `blender_addon/sim_studio`：Blender 插件
- `release.sh`：生成内置导出工具的插件下载包

相对原版的改动：Mac 路径；资料片补丁优先于旧文件；支持第 9 版变形文件；文件名保留中文；关掉一条无害的 DDS 提示；`--separate` 不再重复网格。

## 已知限制

- 在 Blender 5.3.1 里测试过成人、老人、儿童和猫；狗、马、幼儿、婴儿和神秘生物还没试过
- 眼球材质只用于人类小人，宠物和狼人用普通毛皮材质
- 还没有和 Windows 原版的输出逐像素对比过；贴图缩放算法是自己写的，边缘可能有细微差别
- 没有原版的 Troubleshoot 打包功能

## 致谢和许可证

基于 CmarNYC 的 [TS4 SimRipper](https://github.com/CmarNYC-Tools/TS4SimRipper)，以及后来接手维护它的社区开发者。没有他们多年的研究，就没有这个项目。

许可证为 GPL-3.0，与原版相同。第三方组件见 [THIRD_PARTY.md](THIRD_PARTY.md)。本项目与 EA 无关，也未获得 EA 认可。
