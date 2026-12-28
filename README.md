# SimRipper for macOS（命令行原型）

从《模拟人生 4》存档里导出小人，得到带骨骼、材质和贴图的 `.glb`（glTF）模型。游戏文件、存档和 Mods 只读取，不修改。

```bash
./simripper list                              # 列出你玩的家庭里的小人
./simripper list --all                        # 列出存档里所有人
./simripper export "Starling Reynard"         # 导出到 export/
./simripper export "Starling Reynard" --outfit 2 --hq
./simripper export "Starling Reynard" --format dae   # 旧格式，给 Blender 4.5 及更早版本
```

其他选项见 `./simripper --help`。需要 .NET 11 SDK（`brew install dotnet`）。

每次导出还会生成 `_report.txt`，写明用到的 CC、捏脸参数，以及没找到的资源。

## 导入 Blender

File → Import → glTF 2.0，选 `.glb`，贴图已经包含在文件里。要摆姿势的话，在右侧导入选项里把 Bone Dir 设为 **Temperance**，骨骼才会顺着手臂和腿的方向。每个身体部位是一个网格，共用一套骨架。材质：

- `Sim_Skin_Clothes`：皮肤和衣服（粗糙度贴图的红色通道是皮肤遮罩，给插件用）
- `Sim_Eyes`、`Sim_Mouth`：眼球、牙齿和口腔
- `Sim_Hair`、`Sim_Hair_Strands`：头发和 3D 睫毛，用裁切透明
- `Sim_Glass`、`Sim_Wings`：眼镜、薄纱、翅膀，用半透明

粗糙度由游戏的高光贴图换算而来，是近似值，可以在 Blender 里自己调。

## Blender 插件 Sim Studio

安装：Blender 5.0 或更新版本，Edit → Preferences → Get Extensions → 右上角箭头 → Install from Disk，选 `blender_addon/sim_studio-1.1.0.zip`。也可以把 zip 直接拖进 Blender 窗口。

使用：在 3D 视图按 N 打开侧边栏，点 **Sims**：

1. 点刷新按钮读取存档，选存档、小人和服装。
2. 点 **导出并导入**。导出在后台进行，完成后骨骼方向、材质、布光和镜头会自动设好。

已经导出过的文件可以用 **导入 .glb 文件** 直接打开。插件默认在 `~/Documents/Electronic Arts/SimRipperMac/` 里找 `simripper`，放在别处的话，在插件设置里选择它的位置。

- 布光：奶白清透、窗边侧光、韩式证件照、粉调爱豆
- 镜头：特写、半身、全身
- 材质滑块：皮肤通透、皮肤水光、眼神光、头发光泽、发丝柔软
- 渲染：“快速”用 EEVEE 调整，“成片”用 Cycles 出图

加入插件支持之前导出的旧 `.glb` 没有材质标记，需要重新导出一次。

修改插件后重新打包：`blender --command extension build --source-dir blender_addon/sim_studio --output-dir blender_addon`

## 代码结构

- `upstream/TS4SimRipper`：原版代码（[CmarNYC-Tools/TS4SimRipper](https://github.com/CmarNYC-Tools/TS4SimRipper)，2026-02-08 的版本），主要改动用 `mac:` 注释标出
- `upstream/s4pi`：[s4pi](https://github.com/s4ptacle/Sims4Tools) 的 DDS / RLE 贴图解码
- `shim`：代替 Windows 图像、窗口控件和 DXT 解码 DLL 的部分
- `cli`：命令行入口和 glTF 导出（`Glb.cs`）
- `blender_addon/sim_studio`：Blender 插件

相对原版的改动：Mac 路径；资料片补丁优先于旧文件；支持第 9 版变形文件；文件名保留中文；关掉一条无害的 DDS 提示；`--separate` 不再重复网格。

## 已知限制

- 在 Blender 5.3.1 里测试过成人、老人、儿童和猫；狗、马、幼儿、婴儿和神秘生物还没试过
- 眼球材质只用于人类小人，宠物和狼人用普通毛皮材质
- 还没有和 Windows 原版的输出逐像素对比过；贴图缩放算法是自己写的，边缘可能有细微差别
- 没有原版的 Troubleshoot 打包功能

许可证：GPL-3.0，与原版相同。
