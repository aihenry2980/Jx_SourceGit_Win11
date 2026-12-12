using System;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace SourceGit.Views
{
    public static class ControlExtensions
    {
        public static Control CreateFromViewModels(object data)
        {
            var dataTypeName = data.GetType().FullName;
            if (string.IsNullOrEmpty(dataTypeName) || !dataTypeName.Contains(".ViewModels.", StringComparison.Ordinal))
                return null;

            var viewTypeName = dataTypeName.Replace(".ViewModels.", ".Views.");
            var viewType = Type.GetType(viewTypeName);
            if (viewType != null)
                return Activator.CreateInstance(viewType) as Control;

            return null;
        }

        public static async Task CopyTextAsync(this Control control, string text)
        {
            var topLevel = TopLevel.GetTopLevel(control) as Window;
            if (topLevel == null)
                return;

            try
            {
                if (topLevel.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(text);
                    App.ShowCopyToast(text);
                }
            }
            catch (Exception e)
            {
                await new Alert().ShowAsync(topLevel, "Failed to copy text to clipboard: " + e.Message, true);
            }
        }

        public static Path CreateMenuIcon(this Control control, string iconKey)
        {
            if (control?.FindResource(iconKey) is StreamGeometry geo)
            {
                return new Path()
                {
                    Data = geo,
                    Width = 12,
                    Height = 12,
                    Stretch = Stretch.Uniform
                };
            }

            return null;
        }

        public static Border CreateBranchChip(string name, uint color, double maxWidth = 300)
        {
            var identityColor = Color.FromUInt32(color);
            color = Color.FromRgb(identityColor.R, identityColor.G, identityColor.B).ToUInt32();
            var chip = new Border
            {
                Classes = { "chip", "branch_chip" },
                Background = new SolidColorBrush(Color.FromUInt32(color)),
                BorderBrush = new SolidColorBrush(Color.FromUInt32(color)),
                Child = new TextBlock
                {
                    Text = name,
                    MaxWidth = maxWidth,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = Converters.CommitConverters.GetAccentForeground(color),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                },
            };
            ToolTip.SetTip(chip, name);
            return chip;
        }

        public static Border CreateShaChip(string sha, int displayLength = 10)
        {
            var chip = new Border
            {
                Classes = { "chip", "sha_chip" },
                Child = new TextBlock
                {
                    Text = sha[..Math.Min(sha.Length, displayLength)],
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                },
            };
            ToolTip.SetTip(chip, sha);
            return chip;
        }

        public static MenuItem CreateCopyBranchNameMenuItem(this Control control, Models.Branch branch, uint branchColor = 0)
        {
            if (branchColor == 0 && control.DataContext is ViewModels.Repository repository)
                branchColor = repository.GetEffectiveBranchDisplayColor(branch);
            if (branchColor == 0)
                branchColor = 0xFF287B58;
            var color = Color.FromUInt32(branchColor);
            var prefixColor = Color.FromRgb((byte)(color.R + (255 - color.R) * 0.22),
                (byte)(color.G + (255 - color.G) * 0.22), (byte)(color.B + (255 - color.B) * 0.22));
            var name = branch.Name;
            var copy = new MenuItem
            {
                Icon = control.CreateMenuIcon("Icons.Copy"),
                Classes = { "copy_branch_name" },
            };
            var label = new TextBlock { Text = App.Text("BranchCM.CopyName"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            label.Bind(TextBlock.ForegroundProperty, new Avalonia.Data.Binding(nameof(MenuItem.Foreground)) { Source = copy });
            var previewFrame = CreateBranchChip(name, branchColor, 360);
            var preview = (TextBlock)previewFrame.Child;
            preview.Classes.Add("branch_name_preview");
            var prefix = branch.IsLocal ? "origin/" : branch.Remote + "/";
            var prefixedName = prefix + name;
            var copyWithRemote = new Button
            {
                Classes = { "flat", "copy_branch_with_remote" },
                MinWidth = 74,
                MaxWidth = 180,
                Height = 24,
                Padding = new Thickness(4, 2),
                Background = new SolidColorBrush(prefixColor),
                Foreground = Converters.CommitConverters.GetAccentForeground(prefixColor.ToUInt32()),
                BorderBrush = new SolidColorBrush(color),
                Content = new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 3,
                    Children =
                    {
                        new ContentControl { Content = control.CreateMenuIcon("Icons.Copy"), Width = 12, Height = 12 },
                        new TextBlock
                        {
                            Text = prefix,
                            FontSize = 12,
                            MaxWidth = 140,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        },
                    },
                },
            };
            AutomationProperties.SetName(copyWithRemote, "Copy branch name with " + prefix + " prefix");
            ToolTip.SetTip(copyWithRemote, "Copy: " + prefixedName);
            copyWithRemote.Click += async (_, e) =>
            {
                e.Handled = true;
                await control.CopyTextAsync(prefixedName);
                copy.GetLogicalAncestors().OfType<ContextMenu>().FirstOrDefault()?.Close();
            };
            Grid.SetColumn(previewFrame, 1);
            Grid.SetColumn(copyWithRemote, 2);
            copy.Header = new Grid
            {
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                ColumnSpacing = 8,
                Children =
                {
                    label,
                    previewFrame,
                    copyWithRemote,
                },
            };
            ToolTip.SetTip(copy, name);
            copy.Click += async (_, e) =>
            {
                await control.CopyTextAsync(name);
                e.Handled = true;
            };
            return copy;
        }

        public static void AddCheckoutSubmoduleShortcut(this MenuItem checkout, ViewModels.Repository repository, Models.Branch branch)
        {
            var local = branch.IsLocal ? branch : repository.Branches.Find(candidate => candidate.IsLocal &&
                candidate.Upstream == branch.FullName && candidate.Ahead.Count == 0);
            if (repository.IsBare || local is { IsCurrent: false, WorktreePath.Length: > 0 })
                return;

            var shortcut = new Button
            {
                Classes = { "flat", "primary", "checkout_submodules_shortcut" },
                Content = "Checkout & SubUpdt",
                Padding = new Thickness(8, 3),
                MinHeight = 30,
            };
            shortcut.Bind(Button.FontSizeProperty, new Avalonia.Data.Binding(nameof(ViewModels.Preferences.DefaultFontSize))
                { Source = ViewModels.Preferences.Instance });
            ToolTip.SetTip(shortcut, "Checkout this branch and update its submodules recursively");
            AutomationProperties.SetName(shortcut, "Checkout and update submodules");
            shortcut.Click += async (_, e) =>
            {
                e.Handled = true;
                checkout.GetLogicalAncestors().OfType<ContextMenu>().FirstOrDefault()?.Close();
                await repository.CheckoutBranchAsync(branch, true);
            };
            var original = checkout.Header;
            checkout.Header = null;
            var label = original as Control ?? new TextBlock { Text = original?.ToString(), Classes = { "menu_action_text" } };
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            header.Children.Add(label);
            Grid.SetColumn(shortcut, 1);
            header.Children.Add(shortcut);
            checkout.Header = header;
        }

        public static Control CreateDeleteBranchHeader(Models.Branch branch, Control branchLabel = null)
        {
            var header = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            var scope = new Border
            {
                Classes = { "chip", "status_chip", "branch_delete_scope", branch.IsLocal ? "local" : "remote" },
                Padding = new Thickness(6, 1),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = branch.IsLocal ? "LOCAL" : $"REMOTE: {branch.Remote}",
                    Classes = { "branch_delete_scope_label" },
                    FontWeight = FontWeight.Bold,
                    MaxWidth = 200,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            ToolTip.SetTip(scope, branch.FullName);
            var parts = App.Text("BranchCM.Delete", string.Empty).Split('$');
            for (var i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 1)
                {
                    header.Children.Add(scope);
                    header.Children.Add(branchLabel ?? new TextBlock
                    {
                        Text = branch.FriendlyName,
                        MaxWidth = 360,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    });
                }
                else if (!string.IsNullOrEmpty(parts[i]))
                {
                    var text = parts[i].Trim();
                    if (text.Trim('.', '\u2026').Length > 0)
                        header.Children.Add(CreateBranchDeleteActionBadge(text));
                    else if (text.Length > 0)
                        header.Children.Add(new TextBlock { Text = text, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                }
            }
            return header;
        }

        public static Border CreateBranchDeleteActionBadge(string text)
        {
            return new Border
            {
                Classes = { "branch_delete_action" },
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Padding = new Thickness(6, 1),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = text,
                    FontWeight = FontWeight.Bold,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                },
            };
        }

        public static void ShowWindow(this Control control, object data)
        {
            if (data == null)
                return;

            if (data is not ChromelessWindow window)
            {
                window = CreateFromViewModels(data) as ChromelessWindow;
                if (window == null)
                    return;

                window.DataContext = data;
            }

            do
            {
                var owner = TopLevel.GetTopLevel(control) as Window;
                if (owner != null)
                {
                    // Get the screen where current window locates.
                    var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
                    if (screen == null)
                        break;

                    // Calculate the startup position (Center Screen Mode) of target window
                    var rect = new PixelRect(PixelSize.FromSize(window.ClientSize, owner.DesktopScaling));
                    var centeredRect = screen.WorkingArea.CenterRect(rect);
                    if (owner.Screens.ScreenFromPoint(centeredRect.Position) == null)
                        break;

                    // Use the startup position
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Position = centeredRect.Position;
                }
            } while (false);

            window.Show();
        }

        public static Task ShowDialogAsync(this Control control, object data)
        {
            var owner = TopLevel.GetTopLevel(control) as Window;
            if (owner == null)
                return null;

            if (data is ChromelessWindow window)
                return window.ShowDialog(owner);

            window = CreateFromViewModels(data) as ChromelessWindow;
            if (window != null)
            {
                window.DataContext = data;
                return window.ShowDialog(owner);
            }

            return null;
        }
    }
}
