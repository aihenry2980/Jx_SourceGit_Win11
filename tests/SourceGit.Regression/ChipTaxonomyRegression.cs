using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SourceGit.Models;
using SourceGit.Views;
using Decorator = SourceGit.Models.Decorator;

internal static partial class Program
{
    private static void TestChipTaxonomy()
    {
        const uint identity = 0xFF744DA9;
        const string sha = "f8c2cc84401a63ed43f27b8309662ee7ef173625";
        const string name = "feature/chip-consistency";
        var oldTheme = Application.Current.RequestedThemeVariant;
        var gallery = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        var branch = SourceGit.Views.ControlExtensions.CreateBranchChip("upstream/" + name, identity, 260);
        var revision = SourceGit.Views.ControlExtensions.CreateShaChip(sha);
        var local = new Border { Classes = { "chip", "status_chip", "local" }, Child = new TextBlock { Text = "LOCAL" } };
        var remote = new Border { Classes = { "chip", "status_chip", "remote" }, Child = new TextBlock { Text = "REMOTE: upstream" } };
        var tag = new Border { Classes = { "chip", "git_tag" }, Child = new TextBlock { Text = "v2026.12" } };
        var rules = new[] { "exact_rule", "contains_rule", "exclude_rule" }.Select((kind, index) => new Border
        {
            Classes = { "chip", "rule_chip", kind }, Child = new TextBlock { Text = new[] { "= feature/chip-consistency", "* release/", "- archived/old" }[index] },
        }).ToArray();
        var file = new FileTypeTag { FilePath = "src/example.cpp" };
        var copy = gallery.CreateCopyBranchNameMenuItem(new Branch { Name = name, Remote = "upstream", IsLocal = false }, identity);
        var copyHeader = (Control)copy.Header;
        copy.Header = null;
        var renderer = new CommitRefsPresenter
        {
            FontSize = 16, CompactTrackingBranches = true, Height = 34,
            DataContext = new Commit
            {
                Decorators = [new Decorator { Name = name, Type = DecoratorType.CurrentBranchHead, Color = identity },
                    new Decorator { Name = "upstream/" + name, Type = DecoratorType.RemoteBranchHead, Color = identity },
                    new Decorator { Name = "v2026.12", Type = DecoratorType.Tag }],
            },
        };
        foreach (var control in new Control[] { branch, revision, local, remote, tag, file }) gallery.Children.Add(control);
        foreach (var rule in rules) gallery.Children.Add(rule);
        gallery.Children.Add(copyHeader);
        gallery.Children.Add(renderer);
        var window = new Window { Content = gallery, Width = 900, Height = 620 };
        try
        {
            window.Show();
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var width in new[] { 460, 900 })
            {
                Application.Current.RequestedThemeVariant = theme;
                window.Width = width;
                PumpFor(80);
                var branchText = (TextBlock)branch.Child;
                Check(((ISolidColorBrush)branch.Background).Color.ToUInt32() == identity &&
                    WorkspaceContrast(((ISolidColorBrush)branchText.Foreground).Color, ((ISolidColorBrush)branch.Background).Color) >= 4.5,
                    "Branch chips retain identity color with contrasting text: " + theme + "/" + width);
                Check(branch.CornerRadius.TopLeft > local.CornerRadius.TopLeft && revision.CornerRadius.TopLeft > rules[0].CornerRadius.TopLeft,
                    "Branch, status, SHA and rule chips have distinct, stable corner treatments");
                Check(((ISolidColorBrush)revision.Background).Color == ((ISolidColorBrush)window.FindResource(theme, "Chip.SHA.Background")).Color &&
                    ((TextBlock)revision.Child).FontFamily.Equals(window.FindResource("Fonts.Monospace")),
                    "SHA chips use the shared silver palette and monospace font in " + theme);
                Check(((TextBlock)revision.Child).Text == sha[..10] && Equals(ToolTip.GetTip(revision), sha), "SHA abbreviation never loses the full revision tooltip");
                foreach (var chip in new[] { revision, local, remote, tag })
                    Check(WorkspaceContrast(((ISolidColorBrush)((TextBlock)chip.Child).Foreground).Color, ((ISolidColorBrush)chip.Background).Color) >= 4.5,
                        "Semantic chip labels stay readable in " + theme);
                Check(rules.Select(rule => ((ISolidColorBrush)rule.Background).Color).SequenceEqual(new[]
                    { Color.Parse("#C62828"), Color.Parse("#1565C0"), Color.Parse("#16743A") }), "Exact, contains and exclude rules keep their dedicated red/blue/green colors");
                var fileBorder = file.GetVisualDescendants().OfType<Border>().Single();
                Check(fileBorder.Bounds.Width < 60 && fileBorder.Bounds.Height == 18 && fileBorder.CornerRadius.TopLeft == 1,
                    "Custom file-type colors retain a compact content-sized square label");
                var preview = copyHeader.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Classes.Contains("branch_name_preview"));
                Check(((Border)preview.Parent).CornerRadius == branch.CornerRadius && ((Border)preview.Parent).Padding == branch.Padding &&
                    ((ISolidColorBrush)((Border)preview.Parent).Background).Color == ((ISolidColorBrush)branch.Background).Color,
                    "Copy previews reuse the branch chip geometry and identity color");
                var items = (List<CommitRefsPresenter.RenderItem>)typeof(CommitRefsPresenter).GetField("_items", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(renderer);
                var tagItem = items.Single(item => item.Decorator.Type == DecoratorType.Tag);
                Check(((ISolidColorBrush)tagItem.Brush).Color == ((ISolidColorBrush)tag.Background).Color,
                    "Graph Git tags follow the same tag palette and update on a theme switch");
                Check(items.Single(item => item.IsBranch).IsTrackingPair && items.Single(item => item.IsBranch).HeadLabel != null,
                    "The chip classification preserves the existing L+R and HEAD markers");
                CaptureUxFrame(window, $"chip-taxonomy-{theme}-{width}");
            }
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            PumpFor(30);
            Check(Wait(window.Clipboard.TryGetTextAsync()) == name, "Classifying the copy preview does not change the copied branch name");
            var qualified = copyHeader.GetVisualDescendants().OfType<Button>().Single();
            qualified.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpFor(30);
            Check(Wait(window.Clipboard.TryGetTextAsync()) == "upstream/" + name, "Qualified copy still uses the actual remote instead of a hardcoded origin prefix");
            var accent = 0xFF16743Au;
            var head = (ISolidColorBrush)SourceGit.Converters.CommitConverters.SHABackground.Convert(
                new object[] { new Commit { Decorators = [new Decorator { Type = DecoratorType.CurrentBranchHead, Name = "main" }] }, accent }, typeof(IBrush), null, null);
            Check(head.Color.ToUInt32() == accent, "HEAD SHA keeps its deliberate main-accent exception to the neutral SHA palette");
        }
        finally { window.Close(); Application.Current.RequestedThemeVariant = oldTheme; }
    }
}
