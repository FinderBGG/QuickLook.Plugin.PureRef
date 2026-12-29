# QuickLook 的 PureRef 预览插件

[English](README.md) · **简体中文**

在 Windows 资源管理器中选中 `.pur` 文件，按**空格键**就能查看整张画布。可以放大查看参考图、拖动画布或复制整板预览，无需启动 PureRef。

**[下载插件](https://github.com/FinderBGG/QuickLook.Plugin.PureRef/releases/latest/download/QuickLook.Plugin.PureRef.qlplugin)** · [全部版本](https://github.com/FinderBGG/QuickLook.Plugin.PureRef/releases) · [更新记录](CHANGELOG.md)

![在 QuickLook 窗口中预览包含三幅风景插画和一组配色的 PureRef 画布](docs/preview.png)

## 安装

1. 安装并启动 [QuickLook Windows 版](https://github.com/QL-Win/QuickLook/releases/latest)。预览时无需安装 PureRef。
2. 点击上方下载链接，保存 **QuickLook.Plugin.PureRef.qlplugin**，无需解压。
3. 在资源管理器中选中这个文件，按**空格键**，点击**安装**，然后重启 QuickLook。
4. 选中支持的 `.pur` 文件，按**空格键**预览，再按一次即可关闭。

升级时重复第 2、3 步即可。如需回退，可以在对应版本发布页的 **Assets** 中下载旧版 `.qlplugin`。

## 常用操作

| 想做什么 | 操作 |
| --- | --- |
| 查看细节 | 将鼠标移到目标位置，滚动滚轮。放大后会自动补充可见区域的细节。 |
| 移动画布 | 放大后，按住鼠标左键拖动。 |
| 恢复整板视图 | 双击画布。 |
| 复制透明预览图 | 点击右上角的**复制预览图**。放大后仍复制整张画布，长边最多 2048 像素。 |
| 查看画布尺寸和跳过的内容 | 悬停在**画布信息**上。点击可固定，再点一次或按下画布即可收起。 |
| 看清过亮或过暗的素材 | 点击**切换背景**。切换只影响预览，不改变文件和复制结果。 |

插件跟随 QuickLook 的显示语言。中文环境使用简体中文，其他语言环境使用英语。画布里的文字和文件名保持原样。

## 文件支持

- **PureRef 2.1 和结构兼容的 2.0 画布**支持内嵌图片、分组、裁剪、透明度、文字、背景色框和常用手绘笔画。已在 64 位 Windows 和 QuickLook 4.5.0 上测试。
- **大画布**可能先显示文件自带的缩略图。如果最后只显示缩略图，复制的也是这张缩略图。旧版文件可以先用新版 PureRef 另存一份再试。
- **外链图片**会跳过。需要预览时，请先在 PureRef 中嵌入图片并保存。插件在本机只读打开画布，不访问外链。
- **精确排版和导出**请使用 PureRef。字体、复杂文字和部分笔画效果可能有差异。标题栏尺寸表示画布在场景中的范围。

按空格没有反应时，先确认 QuickLook 已启动，再试试预览 PNG。若只有某个画布无法预览，欢迎[提交问题](https://github.com/FinderBGG/QuickLook.Plugin.PureRef/issues)，附上 QuickLook、PureRef 的版本和复现步骤。请勿上传私人素材。

[构建与测试](docs/BUILD.md) · [读取和绘制说明](FORMAT.md) · [MIT 许可](LICENSE) · [Open Sans 字体许可](Fonts/LICENSE)

本项目是为 [QuickLook](https://github.com/QL-Win/QuickLook) 和 [PureRef](https://www.pureref.com/) 开发的独立社区插件。
