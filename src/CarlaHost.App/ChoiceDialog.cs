using System.Windows;
using System.Windows.Controls;

namespace CarlaHost.App;

/// <summary>
/// 文章と、縦に並んだ選択肢のボタンだけの小さなダイアログ。
/// 画面スレッドが止まっていても出せるように、Web 画面ではなく WPF で作る（別スレッドからも使える）。
/// </summary>
internal sealed class ChoiceDialog : Window
{
    /// <summary>押されたボタンの番号。押されずに閉じたら -1。</summary>
    public int Result { get; private set; } = -1;

    public ChoiceDialog(string message, string? detail, IReadOnlyList<string> choices)
    {
        Title = "Chainlet";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var panel = new StackPanel { Margin = new Thickness(20), MaxWidth = 480 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (!string.IsNullOrEmpty(detail))
        {
            panel.Children.Add(new TextBlock
            {
                Text = detail,
                TextWrapping = TextWrapping.Wrap,
                Foreground = SystemColors.GrayTextBrush,
                Margin = new Thickness(0, 8, 0, 0),
            });
        }
        for (int i = 0; i < choices.Count; i++)
        {
            int index = i;
            var button = new Button
            {
                Content = new TextBlock { Text = choices[i], TextWrapping = TextWrapping.Wrap },
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, i == 0 ? 16 : 6, 0, 0),
                IsDefault = i == 0,
            };
            button.Click += (_, _) => { Result = index; Close(); };
            panel.Children.Add(button);
        }
        Content = panel;
    }

    /// <summary>画面スレッドで、メインウィンドウの上に出して答えを待つ。</summary>
    public static int Ask(string message, string? detail, IReadOnlyList<string> choices)
    {
        var dlg = new ChoiceDialog(message, detail, choices);
        if (Application.Current?.MainWindow is { IsVisible: true } owner)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        dlg.ShowDialog();
        return dlg.Result;
    }
}
