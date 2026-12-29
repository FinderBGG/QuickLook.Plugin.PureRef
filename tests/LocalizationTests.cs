using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.PureRef;

internal static class LocalizationTests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + CultureInfo.CurrentUICulture.Name + " " + label);
    }

    static void Wait(Func<bool> ready)
    {
        var stop = DateTime.UtcNow.AddSeconds(15);
        while (!ready())
        {
            if (DateTime.UtcNow >= stop) throw new TimeoutException();
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    static void Verify(Window window, string root, string language, bool chinese)
    {
        // Deliberately mismatch format and display languages.
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(chinese ? "en-GB" : "zh-CN");
        Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var messages = typeof(UiText).GetProperties(BindingFlags.Static | BindingFlags.NonPublic)
            .Select(p => (string)p.GetValue(null, null)).ToArray();
        Check(messages.Length >= 60 && messages.All(t => !string.IsNullOrWhiteSpace(t)
            && Regex.IsMatch(t, @"[\u3001\u4e00-\u9fff]") == chinese), "complete message catalog");
        Check(PreviewFailure.Describe(new TimeoutException()).Contains(chinese ? "超时" : "timed out")
            && new SourceBusyException().Message.Contains(chinese ? "占用" : "in use"), "busy and timeout diagnostics");
        var issues = new Diagnostics { PlainTextFallback = true, Partial = true };
        issues.Skip(UiText.Hidden);
        issues.Skip(UiText.Damaged);
        var notice = issues.UserSummary();
        Check(notice.Contains(chinese ? "、" : ", ") && notice.Contains(chinese ? "纯文本" : "plain text")
            && !notice.Contains(chinese ? "Hidden" : "隐藏"), "combined notices and separators");

        var context = new ContextObject();
        using (var pane = new PreviewPane(Path.Combine(root, "extended.pur"), context,
            _ => { throw new IOException("simulated busy destination"); }))
        {
            context.ViewerContent = pane;
            window.Content = pane;
            Wait(() => pane.State == Stage.Full || pane.State == Stage.Error);
            Check(pane.State == Stage.Full && pane.Board.UICulture == language, "background loader follows UI culture " + pane.State + " " + (pane.Board == null ? "missing" : pane.Board.UICulture));
            var buttons = pane.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
            string[] labels = chinese ? new[] { "复制预览图", "画布信息", "切换背景" }
                : new[] { "Copy preview", "Board info", "Switch background" };
            Check(buttons.Select(b => AutomationProperties.GetName(b)).SequenceEqual(labels)
                && buttons.All(b => b.ToolTip == null), "accessible button labels, no idle tooltips");
            buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var info = pane.Children.OfType<TextBlock>().Single();
            Check(info.IsVisible && info.Text.StartsWith(chinese ? "画布范围" : "Board size")
                && info.Text.Contains(chinese ? "已跳过" : "Skipped")
                && info.Text.Contains(chinese ? "外链 1" : "Linked images 1"), "localized board info and skipped items");
            Check(context.Title.EndsWith(": extended.pur") && context.Title.Contains("×"), "unchanged file name and dimensions");
            if (language == "en-US" || language == "zh-CN")
            {
                buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => buttons[0].ToolTip != null);
                Check(((string)buttons[0].ToolTip).Contains(chinese ? "复制失败" : "copy the preview")
                    && AutomationProperties.GetName(buttons[0]) == (string)buttons[0].ToolTip, "copy error feedback");
                Wait(() => buttons[0].ToolTip == null);
                Check(AutomationProperties.GetName(buttons[0]) == labels[0], "copy label restored");
            }
            window.Content = null;
        }
        using (var pane = new PreviewPane(Path.Combine(root, "corrupt.pur")))
        {
            window.Content = pane;
            Wait(() => pane.State == Stage.Error);
            var error = pane.Children.OfType<Grid>().Single().Children.OfType<TextBlock>().Single();
            Check(error.Text == (chinese ? "无法预览" : "Preview unavailable"), "unreadable board");
            window.Content = null;
        }
    }

    [STAThread] static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window { Width = 820, Height = 540, ShowActivated = false, ShowInTaskbar = false,
            Left = -30000, Top = -30000, WindowStyle = WindowStyle.None };
        try
        {
            window.Show();
            Verify(window, args[0], "en-US", false);
            Verify(window, args[0], "zh-CN", true);
            Verify(window, args[0], "en-GB", false);
            Verify(window, args[0], "zh-TW", true);
            Verify(window, args[0], "fr-FR", false);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { window.Close(); app.Shutdown(); }
    }
}
