INARI Playtest 简体中文像素字体汉化补丁 v1.0.0
==================================================

1. 功能说明
- 全文本简体中文汉化：覆盖全部 6 张官方本地化文本表（界面 UITable、剧情对话 DialogueTable、场景杂谈 BarkTable、道具与文献 ItemTable、教程指引 TutorialTable、加载电报 ReportTable），共 977 条文本。
- 像素字体渲染：内置开源《缝合像素字体》（Fusion Pixel Font 12px 比例简体中文版，SIL OFL 1.1 协议，收录 38,213 个 Unicode 字符，完整覆盖简体中文、繁体中文、日文假名、韩文制作人员名单及符号）。
- 零「口口字」防缺字机制：
  * 动态多图集（Multi-Atlas Dynamic SDF）实时按需生成字形，无字库容量上限；
  * 已将加载电报摩尔斯码中的特殊减号 U+2212 ('−') 映射为像素破折号字形；
  * 内置多级回退字体链（像素主字体 -> 游戏原字体 -> 系统字体兜底），确保不会出现缺字方块。
- 保留三语切换：启动默认进入「简体中文」，在主菜单点击「语言 - 简体中文」仍可在 简体中文 / English / 한국어 之间自由切换。

2. 文件结构（不修改任何游戏原文件）
- 游戏根目录：winhttp.dll、doorstop_config.ini、BepInEx\
- 补丁目录：BepInEx\plugins\InariChinesePatch\
  * InariChinesePatch.dll                      — 汉化与字体插件
  * translations.json                          — 简体中文文本表（可直接用记事本/VS Code 按 UTF-8 编辑微调）
  * fusion-pixel-12px-proportional-zh_hans.ttf — 像素字体文件
  * FUSION_PIXEL_OFL.txt                       — 字体开源许可协议
- 配置文件：BepInEx\config\com.inari.chinesepatch.cfg（可调节锐度 Sharpness、采样尺寸 SamplingPointSize、行高 LineHeightMultiplier）

3. 卸载方法
直接删除游戏根目录下的 winhttp.dll、doorstop_config.ini、.doorstop_version 与 BepInEx 文件夹即可完全还原，无需验证游戏完整性。
