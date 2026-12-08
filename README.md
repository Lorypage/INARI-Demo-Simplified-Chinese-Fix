# INARI Playtest 简体中文像素字体汉化补丁

为 **INARI Playtest** 制作的简体中文汉化补丁。

---

## v1.0.1 更新

- 修复加载界面 CRT 电报正文的中文自动换行和标点避头尾。

## 安装方法

1. 在 Steam 中右键 **INARI Playtest** → **管理** → **浏览本地文件**，打开游戏根目录。

<img width="800" height="450" alt="open folder" src="https://github.com/user-attachments/assets/4b79f859-d264-4a25-8ac0-6e52626f24a0" />

2. 将 [INARI-Playtest-ZH-CN-v1.0.1.zip](INARI-Playtest-ZH-CN-v1.0.1.zip) 中的全部文件直接解压到游戏根目录。

<img width="800" height="450" alt="install" src="https://github.com/user-attachments/assets/14a51a07-ff2f-4a12-b2bc-ed307fe20899" />

3. 通过 Steam 正常启动游戏即可。

---

## 卸载方法

直接删除游戏根目录下的：
- `winhttp.dll`
- `doorstop_config.ini`
- `.doorstop_version`
- `BepInEx/`

---

## 开源许可与致谢

补丁作者原创的代码、译文和文档采用 [MIT 许可证](LICENSE)。游戏原作及原始文本的权利归各自权利人所有。附带的第三方组件适用各自的许可证。

- 字体：[TakWolf/fusion-pixel-font](https://github.com/TakWolf/fusion-pixel-font)（SIL Open Font License 1.1，详见 `patch/BepInEx/plugins/InariChinesePatch/FUSION_PIXEL_OFL.txt`）
- 加载框架：[BepInEx/BepInEx](https://github.com/BepInEx/BepInEx) v5.4.23.6（MIT，详见 `patch/BepInEx/licenses/BepInEx.txt`）
- 其他依赖：HarmonyX、BepInEx.Harmony、Mono.Cecil、MonoMod 和 UnityDoorstop 的许可文本见 [第三方许可证目录](patch/BepInEx/licenses/)。
