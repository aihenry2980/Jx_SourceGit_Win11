using System;
using System.Collections.Generic;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SourceGit.Views
{
    public class CommitRefsPresenter : Control
    {
        public double MeasuredContentHeight => ReferenceEquals(DataContext, _measuredCommit) ? _measuredContentHeight : 0;

        public class RenderItem
        {
            public Geometry Icon { get; set; } = null;
            public Geometry RebaseBaseIcon { get; set; } = null;
            public Geometry Arrow { get; set; } = null;
            public FormattedText PrefixLabel { get; set; } = null;
            public FormattedText Label { get; set; } = null;
            public FormattedText FoldLabel { get; set; } = null;
            public FormattedText HeadLabel { get; set; } = null;
            public double HeadBadgeWidth { get; set; } = 0;
            public string RawLabel { get; set; } = string.Empty;
            public Typeface LabelTypeface { get; set; } = new Typeface(FontFamily.Default);
            public double LabelFontSize { get; set; } = 0;
            public int LineBreak { get; set; } = -1;
            public FormattedText FirstLine { get; set; } = null;
            public FormattedText SecondLine { get; set; } = null;
            public IBrush Brush { get; set; } = null;
            public IBrush BorderBrush { get; set; } = null;
            public IBrush IconBrush { get; set; } = null;
            public IBrush PrimaryIconBackground { get; set; } = null;
            public IBrush PrimaryIconBorderBrush { get; set; } = null;
            public IBrush BadgeBackground { get; set; } = null;
            public IBrush LabelBrush { get; set; } = null;
            public IBrush FoldButtonBackground { get; set; } = null;
            public IBrush FoldButtonForeground { get; set; } = null;
            public bool IsHead { get; set; } = false;
            public bool IsCurrentCommitHead { get; set; } = false;
            public bool IsBranch { get; set; } = false;
            public bool IsTrackingPair { get; set; } = false;
            public bool IsAbbreviated { get; set; } = false;
            public bool IsMuted { get; set; } = false;
            public bool UseSolidBackground { get; set; } = false;
            public bool CanFold { get; set; } = false;
            public bool IsFolded { get; set; } = false;
            public double LeadingWidth { get; set; } = 16.0;
            public double Height { get; set; } = 16.0;
            public double Width { get; set; } = 0.0;
            public FormattedText TrackingPairLabel { get; set; } = null;
            public double TrackingPairBadgeWidth { get; set; } = TRACKING_PAIR_BADGE_WIDTH;
            public Models.Decorator Decorator { get; set; } = null;
        }

        public static readonly StyledProperty<FontFamily> FontFamilyProperty =
            TextBlock.FontFamilyProperty.AddOwner<CommitRefsPresenter>();

        public FontFamily FontFamily
        {
            get => GetValue(FontFamilyProperty);
            set => SetValue(FontFamilyProperty, value);
        }

        public static readonly StyledProperty<double> FontSizeProperty =
           TextBlock.FontSizeProperty.AddOwner<CommitRefsPresenter>();

        public double FontSize
        {
            get => GetValue(FontSizeProperty);
            set => SetValue(FontSizeProperty, value);
        }

        public static readonly StyledProperty<IBrush> BackgroundProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, IBrush>(nameof(Background), Brushes.Transparent);

        public IBrush Background
        {
            get => GetValue(BackgroundProperty);
            set => SetValue(BackgroundProperty, value);
        }

        public static readonly StyledProperty<IBrush> ForegroundProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, IBrush>(nameof(Foreground), Brushes.White);

        public IBrush Foreground
        {
            get => GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        public static readonly StyledProperty<bool> UseCompactBranchNamesProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, bool>(nameof(UseCompactBranchNames));

        public bool UseCompactBranchNames
        {
            get => GetValue(UseCompactBranchNamesProperty);
            set => SetValue(UseCompactBranchNamesProperty, value);
        }

        public static readonly StyledProperty<bool> HasSingleRemoteProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, bool>(nameof(HasSingleRemote));

        public bool HasSingleRemote
        {
            get => GetValue(HasSingleRemoteProperty);
            set => SetValue(HasSingleRemoteProperty, value);
        }

        public static readonly StyledProperty<bool> UseGraphColorProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, bool>(nameof(UseGraphColor));

        public bool UseGraphColor
        {
            get => GetValue(UseGraphColorProperty);
            set => SetValue(UseGraphColorProperty, value);
        }

        public static readonly StyledProperty<bool> AllowWrapProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, bool>(nameof(AllowWrap));

        public bool AllowWrap
        {
            get => GetValue(AllowWrapProperty);
            set => SetValue(AllowWrapProperty, value);
        }

        public static readonly StyledProperty<bool> ShowTagsProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, bool>(nameof(ShowTags), true);

        public bool ShowTags
        {
            get => GetValue(ShowTagsProperty);
            set => SetValue(ShowTagsProperty, value);
        }

        public static readonly StyledProperty<string> HighlightTextProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, string>(nameof(HighlightText), string.Empty);

        public string HighlightText
        {
            get => GetValue(HighlightTextProperty);
            set => SetValue(HighlightTextProperty, value);
        }

        public static readonly StyledProperty<bool> CompactTrackingBranchesProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, bool>(nameof(CompactTrackingBranches));

        public bool CompactTrackingBranches
        {
            get => GetValue(CompactTrackingBranchesProperty);
            set => SetValue(CompactTrackingBranchesProperty, value);
        }

        public static readonly StyledProperty<int> BranchNameWrapLengthProperty =
            AvaloniaProperty.Register<CommitRefsPresenter, int>(nameof(BranchNameWrapLength), Models.BranchLabelLayout.DefaultWrapLength);

        public int BranchNameWrapLength
        {
            get => GetValue(BranchNameWrapLengthProperty);
            set => SetValue(BranchNameWrapLengthProperty, value);
        }

        static CommitRefsPresenter()
        {
            AffectsMeasure<CommitRefsPresenter>(
                FontFamilyProperty,
                FontSizeProperty,
                ForegroundProperty,
                UseGraphColorProperty,
                UseCompactBranchNamesProperty,
                BackgroundProperty,
                ShowTagsProperty,
                HighlightTextProperty,
                AllowWrapProperty,
                HasSingleRemoteProperty,
                CompactTrackingBranchesProperty,
                BranchNameWrapLengthProperty);
        }

        public Models.Decorator DecoratorAt(Point point)
        {
            return TryGetItemAtPoint(point, out var item, out _) ? item.Decorator : null;
        }

        public bool TryGetFoldableDecoratorAt(Point point, out Models.Decorator decorator)
        {
            decorator = null;
            if (!TryGetItemAtPoint(point, out var item, out var foldRect))
                return false;

            if (!item.CanFold || !foldRect.Contains(point))
                return false;

            decorator = item.Decorator;
            return decorator != null;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);

            if (TryGetItemAtPoint(e.GetPosition(this), out var item, out _) &&
                item.IsBranch &&
                !string.IsNullOrWhiteSpace(item.RawLabel))
            {
                ToolTip.SetTip(this, item.HeadLabel != null ? "HEAD: " + item.RawLabel : item.RawLabel);
            }
            else
            {
                ToolTip.SetTip(this, null);
            }
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            ToolTip.SetTip(this, null);
        }

        public override void Render(DrawingContext context)
        {
            if (_items.Count == 0)
                return;

            var fg = Foreground;
            var bg = Background;
            var allowWrap = AllowWrap;
            var x = 1.5;
            var y = 0.5;
            var lineHeight = 0.0;
            var hasSingleRemote = HasSingleRemote;

            foreach (var item in _items)
            {
                if (allowWrap && x > 1.5 && x + item.Width > Bounds.Width)
                {
                    x = 1.5;
                    y += lineHeight + 4.0;
                    lineHeight = 0;
                }
                lineHeight = Math.Max(lineHeight, item.Height);

                var rightCornerRadius = item.IsBranch ? item.Height * 0.5 : 4.0;
                var entireRect = new RoundedRect(
                    new Rect(x, y, item.Width, item.Height),
                    new CornerRadius(4, rightCornerRadius, rightCornerRadius, 4));
                var centerY = y + item.Height * 0.5;
                var isSuperProjectPointer = item.Decorator?.Type == Models.DecoratorType.SuperProjectPointer;
                var arrow = item.Arrow;
                var hasCompactTrackingBadge = item.IsTrackingPair;
                var hasStandaloneRemoteBadge =
                    item.PrimaryIconBackground != null &&
                    !hasCompactTrackingBadge &&
                    item.Decorator?.Type == Models.DecoratorType.RemoteBranchHead;
                var rebaseBaseIconOffset = item.RebaseBaseIcon != null ? 14.0 : 0.0;
                var badgeSize = hasStandaloneRemoteBadge ? 16.0 : hasCompactTrackingBadge ? 15.0 : 12.0;
                var iconSize = hasStandaloneRemoteBadge ? 12.0 : hasCompactTrackingBadge ? 11.0 : 10.0;
                var iconBackgroundY = y + (item.Height - badgeSize) * 0.5;
                var iconY = y + (item.Height - iconSize) * 0.5;

                if (item.IsHead)
                {
                    if (item.IsCurrentCommitHead)
                    {
                        context.DrawRectangle(s_headTagBackgroundBrush, null, entireRect);
                    }
                    else
                    {
                        if (bg != null)
                            context.DrawRectangle(bg, null, entireRect);

                        if (hasCompactTrackingBadge)
                            DrawTrackingBranchBackground(context, entireRect, item, .68);
                        else
                        {
                            using (context.PushOpacity(.6))
                                context.DrawRectangle(item.Brush, null, entireRect);
                        }
                    }

                    var labelX = x + item.LeadingWidth;
                    DrawLabel(context, item, labelX, centerY);
                    if (item.LineBreak >= 0)
                        labelX += item.Label.Width;
                    else
                    {
                        if (item.PrefixLabel != null)
                        {
                            context.DrawText(item.PrefixLabel, new Point(labelX, centerY - item.PrefixLabel.Height * 0.5));
                            labelX += item.PrefixLabel.WidthIncludingTrailingWhitespace;
                        }

                        context.DrawText(item.Label, new Point(labelX, centerY - item.Label.Height * 0.5));
                        labelX += item.Label.Width;
                    }
                    if (item.HeadLabel != null)
                    {
                        var badgeX = labelX + 4;
                        var badgeHeight = item.Height - 4;
                        context.DrawRectangle(s_currentBranchBadgeBrush, null,
                            new RoundedRect(new Rect(badgeX, y + 2, item.HeadBadgeWidth, badgeHeight), new CornerRadius(3)));
                        context.DrawText(item.HeadLabel,
                            new Point(badgeX + (item.HeadBadgeWidth - item.HeadLabel.WidthIncludingTrailingWhitespace) * .5,
                                centerY - item.HeadLabel.Height * .5));
                    }
                }
                else
                {
                    if (item.UseSolidBackground)
                    {
                        if (arrow != null)
                        {
                            using (context.PushTransform(Matrix.CreateTranslation(x, y)))
                                context.DrawGeometry(item.Brush, null, arrow);
                        }
                        else
                            context.DrawRectangle(item.Brush, null, entireRect);
                    }
                    else
                    {
                        if (bg != null)
                            context.DrawRectangle(bg, null, entireRect);

                        if (hasCompactTrackingBadge)
                        {
                            DrawTrackingBranchBackground(context, entireRect, item, .48);
                        }
                        else
                        {
                            var labelRect = new RoundedRect(
                                new Rect(x + item.LeadingWidth, y, item.Width - item.LeadingWidth, item.Height),
                                new CornerRadius(0, rightCornerRadius, rightCornerRadius, 0));
                            if (item.BadgeBackground != null)
                            {
                                context.DrawRectangle(item.BadgeBackground, null, labelRect);
                            }
                            else
                            {
                                using (context.PushOpacity(.2))
                                    context.DrawRectangle(item.Brush, null, labelRect);
                            }
                        }

                        context.DrawLine(new Pen(item.Brush), new Point(x + item.LeadingWidth, y), new Point(x + item.LeadingWidth, y + item.Height));
                    }

                    if (item.Decorator?.Type == Models.DecoratorType.RemoteBranchHead)
                    {
                        using (context.PushOpacity(item.IsMuted ? .2 : 1.0))
                            DrawRemoteStripePattern(context, entireRect);
                    }

                    var labelX = x + item.LeadingWidth + 4;
                    DrawLabel(context, item, labelX, centerY);
                    if (item.LineBreak < 0)
                    {
                        if (item.PrefixLabel != null)
                        {
                            context.DrawText(item.PrefixLabel, new Point(labelX, centerY - item.PrefixLabel.Height * 0.5));
                            labelX += item.PrefixLabel.WidthIncludingTrailingWhitespace;
                        }

                        context.DrawText(item.Label, new Point(labelX, centerY - item.Label.Height * 0.5));
                    }
                }

                var borderBrush = item.HeadLabel != null ? fg : item.BorderBrush ?? item.Brush;
                var borderPen = new Pen(borderBrush, item.HeadLabel != null ? 2.5 : hasCompactTrackingBadge ? 2.0 : 1.0);
                if (arrow != null)
                {
                    using (context.PushTransform(Matrix.CreateTranslation(x, y)))
                        context.DrawGeometry(null, borderPen, arrow);
                }
                else
                    context.DrawRectangle(null, borderPen, item.HeadLabel != null
                        ? new RoundedRect(entireRect.Rect.Deflate(.75), entireRect.RadiiTopLeft,
                            entireRect.RadiiTopRight, entireRect.RadiiBottomRight, entireRect.RadiiBottomLeft)
                        : entireRect);

                if (!hasCompactTrackingBadge && item.PrimaryIconBackground != null)
                {
                    context.DrawRectangle(
                        item.PrimaryIconBackground,
                        new Pen(item.PrimaryIconBorderBrush ?? item.IconBrush ?? fg, 1.0),
                        new RoundedRect(new Rect(x + 2 + rebaseBaseIconOffset, iconBackgroundY, badgeSize, badgeSize), new CornerRadius(4)));
                }

                if (item.RebaseBaseIcon != null)
                {
                    using (context.PushTransform(Matrix.CreateTranslation(x + 2, iconY)))
                        context.DrawGeometry(item.IsMuted ? s_incidentalBranchForegroundBrush : s_rebaseBaseIconBrush,
                            new Pen(item.IsMuted ? s_incidentalBranchBorderBrush : s_rebaseBaseIconBorderBrush, 0.8), item.RebaseBaseIcon);
                }

                var primaryIconX = x + 2 + rebaseBaseIconOffset + (badgeSize - iconSize) * 0.5;
                if (isSuperProjectPointer)
                    primaryIconX += 5;
                if (!hasCompactTrackingBadge && item.Icon != null)
                {
                    using (context.PushTransform(Matrix.CreateTranslation(primaryIconX, iconY)))
                        context.DrawGeometry(item.IconBrush ?? fg, null, item.Icon);
                }

                if (hasCompactTrackingBadge)
                    DrawTrackingPairBadge(context, x + 2 + rebaseBaseIconOffset, y, item);

                if (item.CanFold)
                {
                    var foldButtonWidth = 15.0;
                    var foldButtonHeight = Math.Max(14.0, item.Height - 2.0);
                    var foldButtonX = x + item.Width - 17;
                    var foldButtonY = y + (item.Height - foldButtonHeight) * 0.5;
                    var foldButtonRightRadius = item.IsBranch ? foldButtonHeight * 0.5 : 3.0;
                    var foldButtonRect = new RoundedRect(
                        new Rect(foldButtonX, foldButtonY, foldButtonWidth, foldButtonHeight),
                        new CornerRadius(3, foldButtonRightRadius, foldButtonRightRadius, 3));

                    context.DrawRectangle(
                        item.FoldButtonBackground ?? Brushes.LightGray,
                        new Pen(borderBrush, 1.2),
                        foldButtonRect);

                    context.DrawLine(
                        new Pen(borderBrush, 1.2),
                        new Point(foldButtonX - 2, y + 2),
                        new Point(foldButtonX - 2, y + item.Height - 2));

                    if (item.FoldLabel != null)
                        context.DrawText(item.FoldLabel, new Point(foldButtonX + (foldButtonWidth - item.FoldLabel.Width) * 0.5, centerY - item.FoldLabel.Height * 0.5));
                }

                x += item.Width + 4;
            }
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property.Name == nameof(ActualThemeVariant) ||
                change.Property == FontFamilyProperty ||
                change.Property == FontSizeProperty ||
                change.Property == ForegroundProperty ||
                change.Property == UseGraphColorProperty ||
                change.Property == UseCompactBranchNamesProperty ||
                change.Property == HasSingleRemoteProperty ||
                change.Property == BackgroundProperty ||
                change.Property == ShowTagsProperty)
                InvalidateMeasure();
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            _items.Clear();
            _measuredCommit = DataContext as Models.Commit;
            _measuredContentHeight = 0;

            if (DataContext is not Models.Commit commit)
                return new Size(0, 0);

            var refs = commit.Decorators.ToArray();
            if (refs.Length > 0)
            {
                var typeface = new Typeface(FontFamily);
                var typefaceBold = new Typeface(FontFamily, FontStyle.Normal, FontWeight.Bold);
                var fg = Foreground;
                var normalBG = UseGraphColor ? Models.CommitGraph.GetPen(commit.Color).Brush : Brushes.Gray;
                var labelSize = FontSize;
                var requiredHeight = 0.0;
                var currentLineHeight = 0.0;
                var x = 0.0;
                var allowWrap = AllowWrap;
                var showTags = ShowTags;
                var compactTrackingBranches = CompactTrackingBranches;
                var consumedRemoteDecoratorIndexes = compactTrackingBranches ? new HashSet<int>() : null;

                for (var i = 0; i < refs.Length; i++)
                {
                    if (compactTrackingBranches && consumedRemoteDecoratorIndexes.Contains(i))
                        continue;

                    var decorator = refs[i];
                    if (decorator.Type == Models.DecoratorType.CurrentCommitHead)
                        continue;

                    if (!showTags && decorator.Type == Models.DecoratorType.Tag)
                        continue;

                    Models.Decorator secondaryDecorator = null;
                    if (compactTrackingBranches &&
                        decorator.Type is Models.DecoratorType.CurrentBranchHead or Models.DecoratorType.LocalBranchHead &&
                        !string.IsNullOrWhiteSpace(decorator.Name))
                    {
                        var remoteDecoratorIndex = Models.BranchLabelLayout.FindCompactRemoteMatch(refs, decorator.Name);
                        if (remoteDecoratorIndex >= 0 && remoteDecoratorIndex != i)
                        {
                            consumedRemoteDecoratorIndexes.Add(remoteDecoratorIndex);
                            secondaryDecorator = refs[remoteDecoratorIndex];
                        }
                    }

                    var isHead = decorator.Type is Models.DecoratorType.CurrentBranchHead or Models.DecoratorType.CurrentCommitHead;
                    var isCurrentCommitHead = decorator.Type == Models.DecoratorType.CurrentCommitHead;
                    var isBranch = decorator.Type is Models.DecoratorType.CurrentBranchHead or
                        Models.DecoratorType.LocalBranchHead or
                        Models.DecoratorType.RemoteBranchHead;
                    var isSuperProjectPointer = decorator.Type == Models.DecoratorType.SuperProjectPointer;
                    var isMutedIncidentalBranch = IsMutedIncidentalBranch(decorator);
                    var labelBrush = isCurrentCommitHead
                        ? s_headTagForegroundBrush
                        : isSuperProjectPointer
                            ? s_superProjectPointerForegroundBrush
                            : isMutedIncidentalBranch
                                ? s_incidentalBranchForegroundBrush
                                : fg;

                    var labelTypeface = isHead || isSuperProjectPointer ? typefaceBold : typeface;
                    var labelSizeForItem = isHead ? labelSize + 1 : labelSize;
                    FormattedText prefixLabel = null;
                    var labelText = isMutedIncidentalBranch
                        ? AbbreviateMutedBranchName(decorator.Name)
                        : decorator.Name;
                    if (!isMutedIncidentalBranch && decorator.Type == Models.DecoratorType.RemoteBranchHead)
                    {
                        var slashIdx = decorator.Name.IndexOf('/');
                        if (slashIdx > 0 && slashIdx + 1 < decorator.Name.Length)
                        {
                            prefixLabel = new FormattedText(
                                decorator.Name.Substring(0, slashIdx + 1),
                                CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight,
                                typefaceBold,
                                labelSizeForItem,
                                isMutedIncidentalBranch ? s_incidentalBranchForegroundBrush : s_remotePrefixAccentBrush);
                            labelText = decorator.Name.Substring(slashIdx + 1);
                        }
                    }

                    var label = new FormattedText(
                        labelText,
                        CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight,
                        labelTypeface,
                        labelSizeForItem,
                        labelBrush);

                    var item = new RenderItem()
                    {
                        PrefixLabel = prefixLabel,
                        Label = label,
                        RawLabel = decorator.Name,
                        LabelTypeface = labelTypeface,
                        LabelFontSize = labelSizeForItem,
                        Brush = normalBG,
                        BorderBrush = normalBG,
                        LabelBrush = labelBrush,
                        IconBrush = isCurrentCommitHead
                            ? s_headTagForegroundBrush
                            : isSuperProjectPointer
                                ? s_superProjectPointerForegroundBrush
                                : isMutedIncidentalBranch
                                    ? s_incidentalBranchForegroundBrush
                                    : fg,
                        UseSolidBackground = isSuperProjectPointer,
                        IsHead = isHead,
                        IsCurrentCommitHead = isCurrentCommitHead,
                        IsBranch = isBranch,
                        IsAbbreviated = isMutedIncidentalBranch,
                        IsMuted = isMutedIncidentalBranch,
                        Decorator = decorator,
                    };

                    if (isBranch && !isMutedIncidentalBranch)
                    {
                        item.LineBreak = Models.BranchLabelLayout.GetLineBreak(decorator.Name, BranchNameWrapLength);
                        if (item.LineBreak >= 0)
                        {
                            var first = decorator.Name.Substring(0, item.LineBreak);
                            var second = decorator.Name.Substring(item.LineBreak);
                            item.FirstLine = new FormattedText(first, CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight, labelTypeface, labelSizeForItem, labelBrush);
                            item.SecondLine = new FormattedText(second, CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight, labelTypeface, labelSizeForItem, labelBrush);
                            if (prefixLabel != null)
                            {
                                var prefixLength = decorator.Name.IndexOf('/') + 1;
                                item.FirstLine.SetForegroundBrush(s_remotePrefixAccentBrush, 0, Math.Min(prefixLength, first.Length));
                                item.FirstLine.SetFontWeight(FontWeight.Bold, 0, Math.Min(prefixLength, first.Length));
                                if (prefixLength > first.Length)
                                {
                                    item.SecondLine.SetForegroundBrush(s_remotePrefixAccentBrush, 0, prefixLength - first.Length);
                                    item.SecondLine.SetFontWeight(FontWeight.Bold, 0, prefixLength - first.Length);
                                }
                            }
                            item.PrefixLabel = null;
                            prefixLabel = null;
                            label = new FormattedText(first + "\n" + second, CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight, labelTypeface, labelSizeForItem, labelBrush);
                            item.Label = label;
                        }
                    }

                    if (secondaryDecorator != null)
                    {
                        item.IsTrackingPair = true;
                        item.TrackingPairLabel = new FormattedText(
                            "L+R",
                            CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,
                            typefaceBold,
                            Math.Max(9.0, labelSizeForItem - 2.0),
                            isMutedIncidentalBranch ? s_incidentalBranchForegroundBrush : Brushes.White);
                        item.TrackingPairBadgeWidth = Math.Max(TRACKING_PAIR_BADGE_WIDTH,
                            Math.Ceiling(item.TrackingPairLabel.WidthIncludingTrailingWhitespace + 8.0));
                        item.LeadingWidth = item.TrackingPairBadgeWidth + 4.0;
                    }
                    else if (decorator.Type is Models.DecoratorType.CurrentBranchHead or Models.DecoratorType.LocalBranchHead)
                    {
                        item.IconBrush = s_localIconBrush;
                        item.PrimaryIconBackground = s_compactLocalIconBackgroundBrush;
                        item.PrimaryIconBorderBrush = s_localIconBorderBrush;
                        item.LeadingWidth = 20.0;
                    }
                    else if (decorator.Type == Models.DecoratorType.RemoteBranchHead)
                    {
                        item.IconBrush = Brushes.White;
                        item.PrimaryIconBackground = s_remoteIconBackgroundBrush;
                        item.PrimaryIconBorderBrush = s_remoteIconBorderBrush;
                        item.LeadingWidth = 20.0;
                    }

                    if (decorator.Type == Models.DecoratorType.CurrentBranchHead)
                    {
                        item.HeadLabel = new FormattedText("HEAD", CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight, typefaceBold, Math.Max(9.0, labelSizeForItem - 2.0), Brushes.White);
                        item.HeadBadgeWidth = Math.Ceiling(item.HeadLabel.WidthIncludingTrailingWhitespace + 8);
                    }

                    if (isMutedIncidentalBranch)
                    {
                        item.IconBrush = s_incidentalBranchForegroundBrush;
                        item.PrimaryIconBackground = s_mutedIconBackgroundBrush;
                        item.PrimaryIconBorderBrush = s_incidentalBranchForegroundBrush;
                        item.BadgeBackground = null;
                    }

                    if (decorator.IsRebaseBaseBranch || secondaryDecorator?.IsRebaseBaseBranch == true)
                    {
                        item.RebaseBaseIcon = CreateIcon(this.FindResource("Icons.Star") as StreamGeometry, 10.0);
                        item.LeadingWidth += 14.0;
                    }

                    item.CanFold = decorator.IsBranchFoldable &&
                        decorator.Type is Models.DecoratorType.CurrentBranchHead or
                            Models.DecoratorType.LocalBranchHead or
                            Models.DecoratorType.RemoteBranchHead;
                    item.IsFolded = item.CanFold && decorator.IsBranchFolded;

                    if (decorator.Color != 0 &&
                        decorator.Type is Models.DecoratorType.CurrentBranchHead or
                                         Models.DecoratorType.LocalBranchHead or
                                         Models.DecoratorType.RemoteBranchHead)
                    {
                        item.Brush = new SolidColorBrush(Color.FromUInt32(decorator.Color));
                        item.BorderBrush = isMutedIncidentalBranch ? s_incidentalBranchBorderBrush : item.Brush;
                    }

                    if (isCurrentCommitHead)
                    {
                        item.Brush = s_headTagBackgroundBrush;
                        item.BorderBrush = s_headTagBorderBrush;
                    }

                    if (!isMutedIncidentalBranch && !isHead && secondaryDecorator == null)
                    {
                        if (decorator.Type == Models.DecoratorType.LocalBranchHead)
                        {
                            var branchColor = decorator.Color != 0
                                ? Color.FromUInt32(decorator.Color)
                                : GetLogicalBranchColor(decorator.Name, false);
                            item.BadgeBackground = CreateBranchBadgeBackground(branchColor, 0.54);
                            item.BorderBrush = new SolidColorBrush(branchColor);
                        }
                        else if (decorator.Type == Models.DecoratorType.RemoteBranchHead)
                        {
                            var branchColor = decorator.Color != 0
                                ? Color.FromUInt32(decorator.Color)
                                : GetLogicalBranchColor(decorator.Name, true);
                            item.BadgeBackground = CreateBranchBadgeBackground(branchColor, 0.78);
                            item.BorderBrush = new SolidColorBrush(branchColor);
                        }
                    }

                    StreamGeometry geo;
                    switch (decorator.Type)
                    {
                        case Models.DecoratorType.CurrentBranchHead:
                            geo = this.FindResource("Icons.Home") as StreamGeometry;
                            break;
                        case Models.DecoratorType.CurrentCommitHead:
                            geo = this.FindResource("Icons.Head") as StreamGeometry;
                            break;
                        case Models.DecoratorType.RemoteBranchHead:
                            geo = this.FindResource("Icons.Remote") as StreamGeometry;
                            break;
                        case Models.DecoratorType.LocalBranchHead:
                            geo = this.FindResource("Icons.Home") as StreamGeometry;
                            break;
                        case Models.DecoratorType.SuperProjectPointer:
                            item.LeadingWidth += 5;
                            item.Brush = s_superProjectPointerBackgroundBrush;
                            item.BorderBrush = s_superProjectPointerBorderBrush;
                            geo = this.FindResource("Icons.Submodule") as StreamGeometry;
                            break;
                        case Models.DecoratorType.Tag:
                            item.Brush = this.FindResource(ActualThemeVariant, "Chip.Tag.Background") as IBrush ?? Brushes.LightGoldenrodYellow;
                            item.BorderBrush = this.FindResource(ActualThemeVariant, "Chip.Tag.Border") as IBrush ?? Brushes.DarkGoldenrod;
                            item.LabelBrush = this.FindResource(ActualThemeVariant, "Chip.Tag.Foreground") as IBrush ?? Brushes.Black;
                            item.IconBrush = item.LabelBrush;
                            item.Label.SetForegroundBrush(item.LabelBrush);
                            item.UseSolidBackground = true;
                            geo = this.FindResource("Icons.Tag") as StreamGeometry;
                            break;
                        default:
                            geo = secondaryDecorator != null
                                ? this.FindResource("Icons.Home") as StreamGeometry
                                : this.FindResource("Icons.Branch") as StreamGeometry;
                            break;
                    }

                    item.Icon = CreateIcon(
                        geo ?? this.FindResource("Icons.Branch") as StreamGeometry,
                        decorator.Type == Models.DecoratorType.RemoteBranchHead
                            ? 12.0
                            : secondaryDecorator != null
                                ? 11.0
                                : 10.0);
                    if (item.CanFold)
                    {
                        item.FoldButtonBackground = isMutedIncidentalBranch
                            ? s_mutedIconBackgroundBrush
                            : item.IsFolded
                            ? new SolidColorBrush(Color.Parse("#FFD54F"))
                            : new SolidColorBrush(Color.Parse("#ECEFF1"));
                        item.FoldButtonForeground = isMutedIncidentalBranch ? s_incidentalBranchForegroundBrush : Brushes.Black;
                        item.FoldLabel = new FormattedText(
                            item.IsFolded ? "+" : "-",
                            CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,
                            typefaceBold,
                            labelSize + 2,
                            item.FoldButtonForeground);
                    }

                    var contentHeight = Math.Max(
                        item.Label.Height,
                        item.PrefixLabel?.Height ?? 0.0);
                    contentHeight = Math.Max(contentHeight, item.TrackingPairLabel?.Height ?? 0.0);
                    contentHeight = Math.Max(contentHeight, item.HeadLabel?.Height ?? 0.0);
                    item.Height = Math.Max(16.0, Math.Ceiling(contentHeight + 4.0));
                    if (isSuperProjectPointer)
                        item.Height += 4;

                    var prefixWidth = prefixLabel?.WidthIncludingTrailingWhitespace ?? 0.0;
                    var textWidth = item.LineBreak >= 0
                        ? Math.Max(item.FirstLine.WidthIncludingTrailingWhitespace, item.SecondLine.WidthIncludingTrailingWhitespace)
                        : label.WidthIncludingTrailingWhitespace;
                    item.Width = item.LeadingWidth + (isHead ? 0 : 4) + prefixWidth + textWidth + 4;
                    if (item.HeadLabel != null)
                        item.Width += item.HeadBadgeWidth + 6;
                    if (item.CanFold)
                        item.Width += 18;
                    else if (item.IsBranch)
                        item.Width += Math.Max(4.0, item.Height * 0.5 - 4.0);
                    if (isSuperProjectPointer)
                    {
                        item.Width += 10;
                        item.Arrow = SubmoduleUpdateBadgeShape.CreateArrowGeometry(new Rect(0, 0, item.Width, item.Height));
                    }
                    _items.Add(item);
                    if (allowWrap && x > 0 && x + item.Width + 3 > availableSize.Width)
                    {
                        requiredHeight += currentLineHeight + 4.0;
                        currentLineHeight = 0;
                        x = 0;
                    }
                    currentLineHeight = Math.Max(currentLineHeight, item.Height);
                    x += item.Width + 4;
                }

                if (_items.Count == 0)
                    return default;

                requiredHeight += currentLineHeight + 1;
                _measuredContentHeight = requiredHeight;

                var requiredWidth = allowWrap && requiredHeight > 16.0
                    ? (double.IsInfinity(availableSize.Width) ? x + 2 : availableSize.Width)
                    : x + 2;
                return new Size(requiredWidth, requiredHeight);
            }

            return new Size(0, 0);
        }

        private static void DrawTrackingBranchBackground(
            DrawingContext context,
            RoundedRect clipRect,
            RenderItem item,
            double opacity)
        {
            var rect = clipRect.Rect;
            using (context.PushClip(clipRect))
            {
                using (context.PushOpacity(opacity))
                {
                    if (item.Brush is ISolidColorBrush solid)
                    {
                        var halfHeight = rect.Height * 0.5;
                        var darkBrush = new SolidColorBrush(BlendColor(solid.Color, Colors.Black, 0.18));
                        var lightBrush = new SolidColorBrush(BlendColor(solid.Color, Colors.White, 0.48));
                        context.DrawRectangle(darkBrush, null, new Rect(rect.Left, rect.Top, rect.Width, halfHeight));
                        context.DrawRectangle(lightBrush, null, new Rect(rect.Left, rect.Top + halfHeight, rect.Width, rect.Height - halfHeight));
                    }
                    else
                    {
                        context.DrawRectangle(item.Brush, null, rect);
                    }
                }
            }
        }

        private static void DrawTrackingPairBadge(DrawingContext context, double x, double y, RenderItem item)
        {
            var height = Math.Max(14.0, item.Height - 4.0);
            var top = y + (item.Height - height) * 0.5;
            var rect = new Rect(x, top, item.TrackingPairBadgeWidth, height);
            var rounded = new RoundedRect(rect, new CornerRadius(4));

            using (context.PushClip(rounded))
            {
                context.DrawRectangle(item.IsMuted ? s_mutedIconBackgroundBrush : s_trackingLocalBackgroundBrush, null, new Rect(rect.Left, rect.Top, rect.Width * 0.5, rect.Height));
                context.DrawRectangle(item.IsMuted ? s_mutedIconBackgroundBrush : s_trackingRemoteBackgroundBrush, null, new Rect(rect.Center.X, rect.Top, rect.Width * 0.5, rect.Height));
            }

            context.DrawRectangle(null, new Pen(item.IsMuted ? s_incidentalBranchBorderBrush : s_trackingPairBorderBrush, 1.2), rounded);
            context.DrawLine(
                new Pen(item.IsMuted ? s_incidentalBranchBorderBrush : s_trackingPairDividerBrush, 1.0),
                new Point(rect.Center.X, rect.Top + 2),
                new Point(rect.Center.X, rect.Bottom - 2));

            if (item.TrackingPairLabel != null)
            {
                context.DrawText(
                    item.TrackingPairLabel,
                    new Point(
                        rect.Center.X - item.TrackingPairLabel.Width * 0.5,
                        rect.Center.Y - item.TrackingPairLabel.Height * 0.5));
            }
        }

        private static Color BlendColor(Color source, Color target, double amount)
        {
            static byte BlendChannel(byte sourceChannel, byte targetChannel, double blendAmount)
            {
                return (byte)Math.Clamp(
                    (int)Math.Round(sourceChannel + (targetChannel - sourceChannel) * blendAmount),
                    0,
                    255);
            }

            return Color.FromArgb(
                source.A,
                BlendChannel(source.R, target.R, amount),
                BlendChannel(source.G, target.G, amount),
                BlendChannel(source.B, target.B, amount));
        }

        private static void DrawRemoteStripePattern(DrawingContext context, RoundedRect clipRect)
        {
            var rect = clipRect.Rect;
            var spacing = Math.Max(7.0, rect.Height * 0.48);
            var pen = new Pen(s_remoteStripeBrush, 1.0);

            using (context.PushClip(clipRect))
            using (context.PushOpacity(0.38))
            {
                for (var startX = rect.Left - rect.Height; startX < rect.Right; startX += spacing)
                {
                    context.DrawLine(
                        pen,
                        new Point(startX, rect.Bottom),
                        new Point(startX + rect.Height, rect.Top));
                }
            }
        }

        private static IBrush CreateBranchBadgeBackground(Color branchColor, double whiteAmount)
        {
            return new SolidColorBrush(BlendColor(branchColor, Colors.White, whiteAmount));
        }

        private static Color GetLogicalBranchColor(string name, bool isRemote)
        {
            var logicalName = name ?? string.Empty;
            if (isRemote)
            {
                var slash = logicalName.IndexOf('/');
                if (slash >= 0 && slash + 1 < logicalName.Length)
                    logicalName = logicalName.Substring(slash + 1);
            }

            unchecked
            {
                uint hash = 2166136261;
                foreach (var c in logicalName)
                {
                    hash ^= c;
                    hash *= 16777619;
                }

                return s_logicalBranchPalette[(int)(hash % (uint)s_logicalBranchPalette.Length)];
            }
        }

        private void DrawLabelHighlights(DrawingContext context, RenderItem item, double x, double y)
        {
            var query = HighlightText;
            if (item.IsAbbreviated || string.IsNullOrWhiteSpace(query) || string.IsNullOrEmpty(item.RawLabel))
                return;

            var start = 0;
            while (true)
            {
                var found = item.RawLabel.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                    break;

                var matchEnd = found + Math.Min(query.Length, item.RawLabel.Length - found);
                for (var offset = found; offset < matchEnd;)
                {
                    var second = item.LineBreak >= 0 && offset >= item.LineBreak;
                    var lineStart = second ? item.LineBreak : 0;
                    var lineEnd = item.LineBreak >= 0 && !second ? item.LineBreak : item.RawLabel.Length;
                    var length = Math.Min(matchEnd, lineEnd) - offset;
                    var prefix = new FormattedText(item.RawLabel.Substring(lineStart, offset - lineStart),
                        CultureInfo.CurrentCulture, FlowDirection.LeftToRight, item.LabelTypeface, item.LabelFontSize, item.LabelBrush);
                    var match = new FormattedText(item.RawLabel.Substring(offset, length),
                        CultureInfo.CurrentCulture, FlowDirection.LeftToRight, item.LabelTypeface, item.LabelFontSize, s_highlightForeground);
                    var top = y + (second ? item.FirstLine.Height : 0);
                    var rect = new RoundedRect(new Rect(x + prefix.WidthIncludingTrailingWhitespace - 1, top,
                        match.WidthIncludingTrailingWhitespace + 2, match.Height), new CornerRadius(3));
                    context.DrawRectangle(s_highlightBackground, null, rect);
                    context.DrawText(match, new Point(x + prefix.WidthIncludingTrailingWhitespace, top));
                    offset += length;
                }
                start = matchEnd;
            }
        }

        private void DrawLabel(DrawingContext context, RenderItem item, double x, double centerY)
        {
            if (item.LineBreak < 0)
            {
                DrawLabelHighlights(context, item, x, centerY - item.Label.Height * .5);
                return;
            }

            var y = centerY - (item.FirstLine.Height + item.SecondLine.Height) * .5;
            context.DrawText(item.FirstLine, new Point(x, y));
            context.DrawText(item.SecondLine, new Point(x, y + item.FirstLine.Height));
            DrawLabelHighlights(context, item, x, y);
        }

        private bool TryGetItemAtPoint(Point point, out RenderItem found, out Rect foldRect)
        {
            found = null;
            foldRect = default;

            var allowWrap = AllowWrap;
            var x = 1.5;
            var y = 0.5;
            var lineHeight = 0.0;
            foreach (var item in _items)
            {
                if (allowWrap && x > 1.5 && x + item.Width > Bounds.Width)
                {
                    x = 1.5;
                    y += lineHeight + 4.0;
                    lineHeight = 0;
                }
                lineHeight = Math.Max(lineHeight, item.Height);

                var itemRect = new Rect(x, y, item.Width, item.Height);
                if (itemRect.Contains(point))
                {
                    found = item;
                    if (item.CanFold)
                        foldRect = new Rect(x + item.Width - 18, y, 18, item.Height);

                    return true;
                }

                x += item.Width + 4;
            }

            return false;
        }

        private static Geometry CreateIcon(StreamGeometry source, double size)
        {
            if (source == null)
                return null;

            var drawGeo = source.Clone();
            var iconBounds = drawGeo.Bounds;
            if (iconBounds.Width <= 0 || iconBounds.Height <= 0)
                return drawGeo;

            var translation = Matrix.CreateTranslation(-(Vector)iconBounds.Position);
            var scale = Math.Min(size / iconBounds.Width, size / iconBounds.Height);
            var transform = translation * Matrix.CreateScale(scale, scale);
            if (drawGeo.Transform == null || drawGeo.Transform.Value == Matrix.Identity)
                drawGeo.Transform = new MatrixTransform(transform);
            else
                drawGeo.Transform = new MatrixTransform(drawGeo.Transform.Value * transform);
            return drawGeo;
        }

        private static string AbbreviateMutedBranchName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            const int tailLength = 12;
            return name.Length > tailLength + 3 ? $"...{name.Substring(name.Length - tailLength)}" : name;
        }

        private const double TRACKING_PAIR_BADGE_WIDTH = 36.0;

        private List<RenderItem> _items = new List<RenderItem>();
        private Models.Commit _measuredCommit;
        private double _measuredContentHeight;
        private static readonly IBrush s_currentBranchBadgeBrush = new SolidColorBrush(Color.Parse("#263238"));
        private static readonly IBrush s_headTagBackgroundBrush = new SolidColorBrush(Color.Parse("#C62828"));
        private static readonly IBrush s_headTagBorderBrush = new SolidColorBrush(Color.Parse("#7F0000"));
        private static readonly IBrush s_headTagForegroundBrush = new SolidColorBrush(Color.Parse("#FFEB3B"));
        private static readonly IBrush s_superProjectPointerBackgroundBrush = new SolidColorBrush(Color.Parse("#005BBB"));
        private static readonly IBrush s_superProjectPointerBorderBrush = new SolidColorBrush(Color.Parse("#003A75"));
        private static readonly IBrush s_superProjectPointerForegroundBrush = new SolidColorBrush(Color.Parse("#FFEB3B"));
        private static readonly IBrush s_highlightBackground = new SolidColorBrush(Color.Parse("#E6F2C200"));
        private static readonly IBrush s_highlightForeground = Brushes.Black;
        private static readonly IBrush s_remotePrefixAccentBrush = new SolidColorBrush(Color.Parse("#1565C0"));
        private static readonly IBrush s_incidentalBranchForegroundBrush = new SolidColorBrush(Color.Parse("#FF9AA0A6"));
        private static readonly IBrush s_incidentalBranchBorderBrush = new SolidColorBrush(Color.Parse("#669AA0A6"));
        private static readonly IBrush s_mutedIconBackgroundBrush = new SolidColorBrush(Color.Parse("#189AA0A6"));
        private static readonly IBrush s_remoteIconBackgroundBrush = new SolidColorBrush(Color.Parse("#FF0B57D0"));
        private static readonly IBrush s_remoteIconBorderBrush = new SolidColorBrush(Color.Parse("#FF073B8C"));
        private static readonly IBrush s_remoteStripeBrush = new SolidColorBrush(Color.Parse("#FF3974A0"));
        private static readonly Color[] s_logicalBranchPalette =
        [
            Color.Parse("#FF2574C9"),
            Color.Parse("#FF2E8B57"),
            Color.Parse("#FF8E44AD"),
            Color.Parse("#FFE67E22"),
            Color.Parse("#FFC03970"),
            Color.Parse("#FF168A9A"),
            Color.Parse("#FFB44343"),
            Color.Parse("#FF738B21"),
        ];
        private static readonly IBrush s_localIconBrush = new SolidColorBrush(Color.Parse("#FFD97706"));
        private static readonly IBrush s_localIconBorderBrush = new SolidColorBrush(Color.Parse("#FFB45309"));
        private static readonly IBrush s_rebaseBaseIconBrush = new SolidColorBrush(Color.Parse("#FFFFC107"));
        private static readonly IBrush s_rebaseBaseIconBorderBrush = new SolidColorBrush(Color.Parse("#FF6D4C00"));
        private static readonly IBrush s_compactLocalIconBackgroundBrush = new SolidColorBrush(Color.Parse("#FFFFF1C2"));
        private static readonly IBrush s_trackingLocalBackgroundBrush = new SolidColorBrush(Color.Parse("#FFB45309"));
        private static readonly IBrush s_trackingRemoteBackgroundBrush = new SolidColorBrush(Color.Parse("#FF0B57D0"));
        private static readonly IBrush s_trackingPairBorderBrush = new SolidColorBrush(Color.Parse("#FFF8FAFC"));
        private static readonly IBrush s_trackingPairDividerBrush = new SolidColorBrush(Color.Parse("#CCFFFFFF"));

        private static bool IsMutedIncidentalBranch(Models.Decorator decorator)
        {
            if (decorator == null ||
                decorator.Color == 0 ||
                decorator.Type is not Models.DecoratorType.CurrentBranchHead and
                    not Models.DecoratorType.LocalBranchHead and
                    not Models.DecoratorType.RemoteBranchHead)
            {
                return false;
            }

            var color = Color.FromUInt32(decorator.Color);
            return color.A <= 0x40;
        }
    }
}
