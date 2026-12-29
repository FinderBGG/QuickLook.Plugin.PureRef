using System.Globalization;
using System.Threading;

namespace QuickLook.Plugin.PureRef
{
    // The UI language can differ from the user's regional number format.
    // Resolve on access so a newly opened preview picks up the host culture.
    internal static class UiText
    {
        // Some .NET Framework hosts do not flow CurrentUICulture into Task.Run.
        // Scope only synchronous work and restore each pooled thread on exit.
        internal struct Scope : System.IDisposable
        {
            readonly CultureInfo prior;
            internal Scope(CultureInfo requested)
            {
                var thread = Thread.CurrentThread;
                var original = thread.CurrentUICulture;
                prior = original.Name == requested.Name ? null : original;
                if (prior != null) thread.CurrentUICulture = requested;
            }
            public void Dispose()
            {
                if (prior != null) Thread.CurrentThread.CurrentUICulture = prior;
            }
        }

        static string Pick(string english, string chinese)
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? chinese : english;
        }
        internal static string Copy { get { return Pick("Copy preview", "复制预览图"); } }
        internal static string Information { get { return Pick("Board info", "画布信息"); } }
        internal static string Background { get { return Pick("Switch background", "切换背景"); } }
        internal static string Extent { get { return Pick("Board size", "画布范围"); } }
        internal static string Images { get { return Pick("Images", "图片"); } }
        internal static string Notes { get { return Pick("Notes", "文字"); } }
        internal static string Groups { get { return Pick("Groups", "分组"); } }
        internal static string Drawings { get { return Pick("Drawings", "手绘"); } }
        internal static string Strokes { get { return Pick("Strokes", "笔画"); } }
        internal static string Skipped { get { return Pick("Skipped", "已跳过"); } }
        internal static string CopyChanged { get { return Pick("The file changed. Reload the preview before copying.", "文件已更新，请重新加载后复制"); } }
        internal static string CopyFailed { get { return Pick("Couldn’t copy the preview. Try again.", "复制失败，请稍后重试"); } }
        internal static string Unavailable { get { return Pick("Preview unavailable", "无法预览"); } }
        internal static string Reload { get { return Pick("The file changed. Reload the preview.", "文件已更新，请重新加载"); } }
        internal static string FileChanged { get { return Pick("The file changed. Reload the preview.", "文件已更新，请重新加载。"); } }
        internal static string FileBusy { get { return Pick("The board is being saved or is in use. Try again shortly.", "场景正在保存或被占用，请稍后重新预览。"); } }
        internal static string Timeout { get { return Pick("The preview timed out. Try again.", "预览超时，请稍后重试。"); } }
        internal static string Moved { get { return Pick("The file was moved or deleted.", "原文件已移动或删除。"); } }
        internal static string Access { get { return Pick("QuickLook needs permission to read the file and write to the temporary folder.", "没有读取文件或写入临时目录的权限。"); } }
        internal static string SQLiteMissing { get { return Pick("The Windows SQLite component is unavailable.", "系统 SQLite 组件不可用。"); } }
        internal static string Incomplete { get { return Pick("The file header or board data is incomplete.", "文件头或场景数据不完整。"); } }
        internal static string ReadFailed { get { return Pick("Check that the file is available and there is enough temporary disk space.", "文件暂时不可读，请检查文件占用和临时磁盘空间。"); } }
        internal static string BoardFailed { get { return Pick("Couldn’t read this board. Try again.", "暂时无法读取场景。"); } }
        internal static string Version { get { return Pick("This plugin supports PureRef 2.1 and compatible 2.0 boards. Open older files in PureRef and save a new copy.", "仅支持 PureRef 2.1 和部分 2.0 场景，旧文件请用 PureRef 另存为新版。"); } }
        internal static string FileLimit { get { return Pick("This board exceeds the preview size limit.", "场景大小超出预览限制。"); } }
        internal static string FormattingLimit { get { return Pick("The note formatting is too complex to preview.", "文字格式过于复杂。"); } }
        internal static string PlainText { get { return Pick("Some notes appear as plain text.", "部分文字已按纯文本显示"); } }
        internal static string Partial { get { return Pick("Some items are only partially visible.", "部分数据未能完整显示"); } }
        internal static string Optional { get { return Pick("Some optional board data is missing.", "缺少部分可选数据"); } }
        internal static string InvalidHierarchy { get { return Pick("Invalid hierarchy or transform", "层级或变换异常"); } }
        internal static string Hidden { get { return Pick("Hidden", "隐藏"); } }
        internal static string TransformLimit { get { return Pick("Transform too large", "图片变换超限"); } }
        internal static string InvalidGroup { get { return Pick("Invalid group", "无效分组"); } }
        internal static string OrphanGroup { get { return Pick("Unattached group", "孤立分组"); } }
        internal static string MissingDrawing { get { return Pick("Missing drawing", "手绘数据缺失"); } }
        internal static string TableType { get { return Pick("Unsupported board table type.", "不支持该场景的表类型。"); } }
        internal static string MissingFields { get { return Pick("The board is missing its items table or required fields.", "缺少场景节点表或必要字段。"); } }
        internal static string FieldLimit { get { return Pick("Field too large", "字段超限"); } }
        internal static string InvalidData { get { return Pick("Invalid data", "数据异常"); } }
        internal static string Encoding { get { return Pick("Invalid encoding", "编码异常"); } }
        internal static string Duplicate { get { return Pick("Duplicate item", "重复节点"); } }
        internal static string Orphan { get { return Pick("Unattached record", "孤立记录"); } }
        internal static string Conflict { get { return Pick("Conflicting item references", "绑定冲突"); } }
        internal static string Linked { get { return Pick("Linked images", "外链"); } }
        internal static string MissingImage { get { return Pick("Missing or invalid image", "图片缺失或无效"); } }
        internal static string EmptyNote { get { return Pick("Empty note", "空标注"); } }
        internal static string DatabaseOpen { get { return Pick("Couldn’t open the board database in read-only mode.", "无法以只读方式打开场景数据库。"); } }
        internal static string ReadOnly { get { return Pick("Couldn’t enable read-only access to the board database.", "无法开启数据库只读保护。"); } }
        internal static string UpdateWindows { get { return Pick("Update Windows to enable read-only previews with SQLite.", "系统 SQLite 不支持当前只读预览保护，请更新系统。"); } }
        internal static string Incompatible { get { return Pick("The board layout is unsupported or its database is damaged.", "场景表结构不兼容或数据库已损坏。"); } }
        internal static string RecordLimit { get { return Pick("The board has too many entries to preview.", "场景表记录数超出预览限制。"); } }
        internal static string DataLimit { get { return Pick("The board data is damaged or a field exceeds the preview limit.", "场景数据损坏或字段超出预览限制。"); } }
        internal static string Transparent { get { return Pick("Transparent", "透明"); } }
        internal static string EmptyCrop { get { return Pick("Empty crop", "裁剪为空"); } }
        internal static string OutOfBounds { get { return Pick("Empty or out of bounds", "空白或越界"); } }
        internal static string DrawFailed { get { return Pick("Couldn’t draw item", "绘制失败"); } }
        internal static string GroupBounds { get { return Pick("Group background out of bounds", "分组背景越界"); } }
        internal static string NoContent { get { return Pick("No images, notes or drawings to display.", "没有可显示的图片、文字或手绘。"); } }
        internal static string InvalidBounds { get { return Pick("Invalid board bounds.", "画布范围无效。"); } }
        internal static string AssetLimit { get { return Pick("Asset too large", "素材超限"); } }
        internal static string Damaged { get { return Pick("Damaged image", "图片损坏"); } }
        internal static string ImageLimit { get { return Pick("Image too large", "图片超限"); } }
        internal static string Separator { get { return Pick(", ", "、"); } }
    }
}
