# PureRef for QuickLook

**English** · [简体中文](README.zh-CN.md)

Select a `.pur` file in Windows File Explorer and press **Space** to see the board. Zoom in to check a reference, pan across a group, or copy the entire preview. You can leave PureRef closed.

**[Download the plugin](https://github.com/FinderBGG/QuickLook.Plugin.PureRef/releases/latest/download/QuickLook.Plugin.PureRef.qlplugin)** · [All releases](https://github.com/FinderBGG/QuickLook.Plugin.PureRef/releases) · [What’s new](CHANGELOG.md)

![A PureRef board with three landscape illustrations and a color palette in QuickLook](docs/preview.png)

## Install in a minute

1. Install and start [QuickLook for Windows](https://github.com/QL-Win/QuickLook/releases/latest). The plugin works without PureRef installed.
2. Download **QuickLook.Plugin.PureRef.qlplugin** above. Leave the file as it is.
3. In File Explorer, select the downloaded file and press **Space**. Choose **Install**, then restart QuickLook.
4. Select any supported `.pur` board and press **Space**. Press **Space** again to close it.

To update, repeat steps 2 and 3 with the latest plugin. For an older version, choose the `.qlplugin` file under **Assets** on its release page.

## Explore a board

| What you want to do | How |
| --- | --- |
| See a detail | Scroll over it. The visible images sharpen as you zoom in. |
| Move around | Drag with the left mouse button while zoomed in. |
| Fit the whole board | Double-click the canvas. |
| Copy a transparent preview | Click **Copy preview** in the upper right. It copies the full board, even when zoomed, up to 2048 px on the longer side. |
| Check the board size or skipped items | Hover over **Board info**. Click to pin it, then click again or press on the canvas to dismiss. |
| See light or dark artwork more clearly | Click **Switch background**. The board and the copied image stay unchanged. |

The plugin follows QuickLook’s display language. Chinese locales use Simplified Chinese. All other locales use English. Your notes and file names stay in their original language.

## File support

- **PureRef 2.1 and compatible 2.0 boards** support embedded images, groups, cropping, transparency, notes, backgrounds and common drawing strokes. Tested with QuickLook 4.5.0 on 64-bit Windows.
- **Large boards** may show a saved thumbnail first. If loading stops there, copying uses that thumbnail. Save a fresh copy in PureRef if the file is from an older version.
- **Linked images** are skipped. Embed them in PureRef and save the board to include them in the preview. The plugin reads the board locally and leaves it unchanged.
- **Precise layout and export** belong in PureRef. Fonts, complex text and some drawing effects may look different. The title shows the board’s extent in scene units.

If Space does nothing, check that QuickLook is running and try previewing a PNG. If only one board fails, [report the issue](https://github.com/FinderBGG/QuickLook.Plugin.PureRef/issues) with the QuickLook and PureRef versions and the steps to reproduce. Please omit private artwork.

[Build and test](docs/BUILD.md) · [MIT license](LICENSE) · [Open Sans license](Fonts/LICENSE)

An independent community plugin for [QuickLook](https://github.com/QL-Win/QuickLook) and [PureRef](https://www.pureref.com/).
