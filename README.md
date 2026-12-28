**English** | [中文](README.zh-CN.md)

# SimRipper for macOS + Sim Studio

Bring your Sims 4 characters into Blender on a Mac. Pick a sim and an outfit from your save, click once, and get a rigged model with materials and studio lighting. No Windows needed.

![The four lighting presets](docs/showcase.jpg)

*All sims and clothes shown come with the game. Lit with Sim Studio, rendered in Cycles.*

## Install

You need an Apple silicon Mac with macOS 14 or later, [Blender](https://www.blender.org/download/) 5.0 or later, and The Sims 4 for Mac.

1. Download `sim_studio-…-macos-arm64.zip` from [Releases](https://github.com/dannihuang178-star/simripper-mac/releases/latest). **Do not unzip it.** If Safari unpacks it for you, right-click the link and choose Download Linked File, or use another browser.
2. Open Blender, drag the zip into its window and confirm.

## Use

![The Sims panel](docs/panel.jpg)

1. Press **N** in the 3D viewport and open the **Sims** tab.
2. Click the refresh button next to the save, then choose a save, a sim and an outfit. If macOS asks whether Blender may access your Documents folder, allow it.
3. Click **导出并导入** (Export and import). Lights and camera are set up for you, and the file is kept in `Documents/Sim Studio`.

The panel is in Chinese for now:

| Label | Meaning |
|---|---|
| 显示所有人 | Show everyone, not only households you play |
| 服装 / 布光 | Outfit / lighting preset |
| 带上 Mods | Include custom content (slower) |
| 高清贴图 | 2048×4096 textures |
| 导入 .glb 文件 | Import a file you exported earlier |
| 奶白清透 / 窗边侧光 / 韩式证件照 / 粉调爱豆 | Clean beauty / Window light / Korean ID photo / Pink idol |
| 灯光强度 / 背景颜色 | Light strength / backdrop colour |
| 特写 / 半身 / 全身 | Close-up / half body / full body |
| 皮肤通透 / 皮肤水光 | Skin translucency / dewy skin |
| 眼神光 / 头发光泽 / 发丝柔软 | Eye reflections / hair shine / soft hair edges |
| 快速 / 成片 / 渲染图片 | EEVEE preview / Cycles final / render image |

Saves, game files and mods are only read, never changed.

## Custom content

Exported models include the custom content you have installed. Please follow each creator's terms, do not redistribute models that contain other people's work, and consider crediting creators when you post renders.

## Command line

With the .NET 11 SDK (`brew install dotnet`) you can run the tool from source:

```bash
./simripper list --all                        # everyone in the save
./simripper export "Bella Goth"               # writes a .glb to export/
./simripper export "Bella Goth" --outfit 2 --hq
./simripper export "Bella Goth" --format dae  # for Blender 4.5 and older
```

See `./simripper --help` for the rest. Every export also writes a `_report.txt` with the custom content used and anything that could not be found.

When you import a `.glb` without the add-on, set Bone Dir to **Temperance** so that bones point along the limbs.

## How it is built

- `upstream/TS4SimRipper`: the original code (version of 2026-02-08); most changes are marked with `mac:`
- `upstream/s4pi`: DDS and RLE texture decoding from [s4pi](https://github.com/s4ptacle/Sims4Tools)
- `shim`: replaces the Windows imaging, window controls and DXT library
- `cli`: command line and glTF export
- `blender_addon/sim_studio`: the Blender add-on
- `release.sh`: builds the add-on package with the export tool inside

## Known limits

- Tested with adults, elders, children and cats in Blender 5.3.1. Dogs, horses, toddlers, infants and occult sims have not been tried.
- Pets and werewolves use a plain fur material.
- Output has not been compared with the Windows version pixel by pixel.

## Credits and licence

Built on [TS4 SimRipper](https://github.com/CmarNYC-Tools/TS4SimRipper) by CmarNYC and the community developers who maintain it. This project would not exist without their years of research.

GPL-3.0, like the original. See [THIRD_PARTY.md](THIRD_PARTY.md) for other components. Not affiliated with or endorsed by EA.
