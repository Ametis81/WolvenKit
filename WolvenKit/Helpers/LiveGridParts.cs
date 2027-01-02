using Splat;
using WolvenKit.Core.Interfaces;
using System.Windows;
using System.Windows.Threading;
using Syncfusion.UI.Xaml.Grid;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Syncfusion.UI.Xaml.TreeGrid;
using Syncfusion.UI.Xaml.TreeGrid.Filtering;
using WolvenKit.Views.Tools;
using NewFileView = WolvenKit.Views.Dialogs.NewFileView;
using PropertyViewItem = Syncfusion.Windows.PropertyGrid.PropertyViewItem;
using TreeItem = Syncfusion.UI.Xaml.TreeView.TreeViewItem;

namespace WolvenKit.Helpers;

internal static class LiveGridParts
{
    public static void Register()
    {
        // Template parts can be realized after a palette switch or recycled while scrolling.
        foreach (var type in new[] { typeof(GridHeaderCellControl), typeof(TreeGridHeaderCell), typeof(TreeGridRowControl), typeof(TreeGridExpander), typeof(ScrollBar), typeof(CheckBox), typeof(TreeItem), typeof(PropertyViewItem) })
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));

        // Filter popups have their own visual tree, outside the browser.
        foreach (var type in new[] { typeof(AssetBrowserView), typeof(ProjectExplorerView), typeof(NewFileView), typeof(CheckboxFilterControl), typeof(TreeGridCheckBoxFilterControl) })
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => QueueRefresh((FrameworkElement)sender)), true);

        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler(OnScrollMenuOpened), true);
        EventManager.RegisterClassHandler(typeof(HandyControl.Controls.SearchBar), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnSearchLoaded), true);
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnTipOpened));
    }

    private static void OnScrollMenuOpened(object sender, RoutedEventArgs args)
    {
        // Keep WPF's own commands, placement and right-click position for Scroll Here.
        if (sender is not ContextMenu { PlacementTarget: ScrollBar } menu)
            return;

        menu.SetResourceReference(FrameworkElement.StyleProperty, "WolvenKitTextEditContextMenuStyle");
        foreach (var item in menu.Items)
            if (item is MenuItem command)
                command.SetResourceReference(FrameworkElement.StyleProperty, "WolvenKitTabListMenuItemStyle");
    }

    private static void OnSearchLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not HandyControl.Controls.SearchBar bar)
            return;

        bar.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
        var hint = HandyControl.Controls.InfoElement.GetPlaceholder(bar);
        if (hint is not null)
            UpdateHint(bar);

        void UpdateHint(DependencyObject node)
        {
            if (node is TextBlock label && Equals(label.Text, hint))
            {
                label.SetResourceReference(TextBlock.ForegroundProperty, "WolvenKitPlaceholderForeground");
                label.Opacity = 1;
                return;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                UpdateHint(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static void OnTipOpened(object sender, RoutedEventArgs args)
    {
        // Text hints in popup menus and controls can retain the skin’s original black foreground.
        if (sender is ToolTip { Content: string } textTip &&
            (textTip.PlacementTarget is HandyControl.Controls.SearchBar or MenuItem or ButtonBase or ComboBox or TextBox ||
             textTip.PlacementTarget is null && textTip.ReadLocalValue(Control.ForegroundProperty) == DependencyProperty.UnsetValue))
        {
            textTip.SetResourceReference(Control.TemplateProperty, "WolvenKitTextTipTemplate");
            textTip.SetResourceReference(Control.BackgroundProperty, "ContentBackground");
            textTip.SetResourceReference(Control.BorderBrushProperty, "BorderAlt");
            textTip.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
            textTip.SetResourceReference(ContentControl.ContentTemplateProperty, "WolvenKitTextTipContent");
            return;
        }

        // WPF can open an implicit tooltip without a PlacementTarget. MaterialDark's
        // WPFToolTipStyle uses static TooltipBackground and Black even in that case.
        if (sender is not ToolTip tip || tip.ReadLocalValue(FrameworkElement.StyleProperty) != DependencyProperty.UnsetValue)
            return;

        SetDefault(Control.BackgroundProperty, "ContentBackgroundAlt2");
        SetDefault(Control.ForegroundProperty, "ContentForeground");
        SetDefault(Control.BorderBrushProperty, "BorderAlt");

        void SetDefault(DependencyProperty property, string key)
        {
            if (tip.ReadLocalValue(property) == DependencyProperty.UnsetValue)
                tip.SetResourceReference(property, key);
        }
    }

    // Loaded, visibility and palette events can all request the same post-layout pass.
    // Keep the flag on the view so the queue needs no static collection of views.
    private static readonly DependencyProperty RefreshPendingProperty = DependencyProperty.RegisterAttached(
        "RefreshPending", typeof(bool), typeof(LiveGridParts), new PropertyMetadata(false));

    internal static void QueueRefresh(FrameworkElement root)
    {
        if ((bool)root.GetValue(RefreshPendingProperty))
            return;
        root.SetCurrentValue(RefreshPendingProperty, true);

        // Syncfusion can replace local templates after Loaded and after a palette change.
        root.Dispatcher.InvokeAsync(() =>
        {
            root.ClearValue(RefreshPendingProperty);
            if (!root.IsLoaded)
                return;

            int bars = 0, boxes = 0;
            // Both filter templates bind the localized empty-state label to their own Foreground.
            bool filter = root is CheckboxFilterControl or TreeGridCheckBoxFilterControl;
            if (filter)
                root.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
            RefreshParts(root, filter, ref bars, ref boxes, root is NewFileView or RedTreeView);
            Locator.Current.GetService<ILoggerService>()?.Debug(
                $"Themes: {root.GetType().Name} found {bars} scrollbars, {boxes} checkboxes after layout.");
        }, DispatcherPriority.ContextIdle);
    }

    private static void RefreshParts(DependencyObject node, bool filter, ref int bars, ref int boxes, bool scrollOnly)
    {
        // Tab activation may recreate the row template after the item's Loaded event.
        // Revisit realized rows in the same deferred pass as their scrollbars.
        if (scrollOnly && node is TreeItem item && HasParent<RedTreeView>(item))
            RedTreeView.LiveTreeItem(item);

        if (scrollOnly && node is not ScrollBar)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                RefreshParts(VisualTreeHelper.GetChild(node, i), filter, ref bars, ref boxes, true);
            return;
        }
        if (node is ScrollBar or CheckBox)
        {
            if (node is ScrollBar) bars++;
            else boxes++;
            ApplyPart((Control)node, filter);
            return;
        }
        if (node is GridHeaderCellControl or TreeGridHeaderCell)
            ApplyHeader((Control)node);
        else if (filter && node is TextBlock label)
        {
            // No Matches lives in the nested ItemsControl template and uses a static brush.
            // Match its template owner rather than the localized text.
            if (label.TemplatedParent is ItemsControl { Name: "PART_ItemsControl" })
                label.SetResourceReference(TextBlock.ForegroundProperty, "ContentForeground");
        }
        else if (filter && node is TextBox { Name: "PART_SearchTextBox" } search)
        {
            search.SetResourceReference(Control.BorderBrushProperty, "BorderAlt");
            search.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
            search.SetResourceReference(TextBox.CaretBrushProperty, "ContentForeground");
        }
        else if (node is TreeGridExpander expander)
            expander.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
        else if (node is Control { Name: "PART_FilterToggleButton" } button)
            button.SetResourceReference(Control.TemplateProperty, "BrowserFilterButtonTemplate");

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            RefreshParts(VisualTreeHelper.GetChild(node, i), filter, ref bars, ref boxes, false);
    }

    private static bool InsideBrowser(Visual target)
    {
        for (DependencyObject node = target; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is NewFileView)
                return target is ScrollBar;
            if (node is PropertiesView)
                return target is ScrollBar ||
                    target is CheckBox box && HasParent<Syncfusion.Windows.PropertyGrid.PropertyGrid>(box);
            if (node is AssetBrowserView or ProjectExplorerView or RedTreeView or TweakBrowserView)
                return true;
        }

        return false;
    }

    private static bool HasParent<T>(Control box)
    {
        for (DependencyObject node = box; node != null; node = VisualTreeHelper.GetParent(node))
            if (node is T)
                return true;

        return false;
    }

    // Syncfusion's selection trigger holds the skin brush from template creation.
    // Observe keyboard and mouse selection without subscribing to recycled rows.
    private static readonly DependencyProperty LabelSelectedProperty = DependencyProperty.RegisterAttached(
        "LabelSelected", typeof(bool), typeof(LiveGridParts),
        new PropertyMetadata(false, (target, _) => UpdateLabel((Border)target)));

    private static void OnLabelHover(object sender, System.Windows.Input.MouseEventArgs args) =>
        UpdateLabel((Border)sender);

    private static void UpdateLabel(Border label)
    {
        if (label.IsEnabled && (bool)label.GetValue(LabelSelectedProperty))
            label.SetResourceReference(Border.BackgroundProperty, "WolvenKitListSelection");
        else if (label.IsEnabled && label.IsMouseOver)
            label.SetResourceReference(Border.BackgroundProperty, "ContentBackgroundAlt4");
        else
            label.ClearValue(Border.BackgroundProperty);
    }

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Control control)
            return;

        // MaterialDark captures BorderAlt in both the row setter and its triggers.
        // A local resource reference also follows later dark-to-dark switches.
        if (control is PropertyViewItem propertyRow)
        {
            propertyRow.SetResourceReference(Control.BorderBrushProperty, "BorderAlt");
            // The splitter is an unnamed child of ViewGrid. Resolve it from the
            // row even when the docking host is outside the PropertiesView tree.
            if (propertyRow.Template?.FindName("ViewGrid", propertyRow) is Grid columns)
            {
                foreach (UIElement child in columns.Children)
                {
                    if (child is GridSplitter divider)
                    {
                        // The skin already binds BorderBrush to the owning row.
                        divider.SetResourceReference(Control.TemplateProperty, "WolvenKitPropertyDivider");
                    }
                }
            }
            if (propertyRow.Template?.FindName("Border", propertyRow) is Border label)
            {
                label.SetBinding(LabelSelectedProperty, new System.Windows.Data.Binding(nameof(PropertyViewItem.IsSelected))
                {
                    Source = propertyRow,
                    Mode = System.Windows.Data.BindingMode.OneWay
                });
                if (HasParent<PropertiesView>(propertyRow))
                    label.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "ContentForeground");
                label.MouseEnter -= OnLabelHover;
                label.MouseLeave -= OnLabelHover;
                label.MouseEnter += OnLabelHover;
                label.MouseLeave += OnLabelHover;
                UpdateLabel(label);
            }
            return;
        }

        bool filter = (control is ScrollBar or CheckBox) &&
            (HasParent<CheckboxFilterControl>(control) || HasParent<TreeGridCheckBoxFilterControl>(control));
        if (!filter && !InsideBrowser(control))
            return;

        if (control is ScrollBar or CheckBox)
        {
            if (control is ScrollBar || filter || HasParent<SfDataGrid>(control) || HasParent<PropertiesView>(control))
                control.Dispatcher.InvokeAsync(() =>
                {
                    if (control.IsLoaded)
                        ApplyPart(control, filter);
                }, DispatcherPriority.ContextIdle);
            return;
        }

        switch (control)
        {
            case GridHeaderCellControl or TreeGridHeaderCell:
                ApplyHeader(control);
                break;
            case TreeItem item:
                RedTreeView.LiveTreeItem(item);
                break;
            case TreeGridExpander expander when HasParent<AssetBrowserView>(expander):
                // Both collapsed and expanded paths use the expander's Foreground.
                expander.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
                break;
            case TreeGridRowControl row:
                row.MouseEnter -= UpdateRow;
                row.MouseLeave -= UpdateRow;
                row.MouseEnter += UpdateRow;
                row.MouseLeave += UpdateRow;
                UpdateRow(row, args);
                break;
        }
    }

    private static void ApplyPart(Control control, bool filter)
    {
        switch (control)
        {
            case ScrollBar bar:
                if (bar.Orientation == Orientation.Vertical && bar.TemplatedParent is Control viewer &&
                    viewer.Template?.FindName("PART_ScrollBarSeparator", viewer) is Border corner)
                {
                    corner.SetResourceReference(Border.BackgroundProperty, "ContentBackground");
                    corner.SetResourceReference(Border.BorderBrushProperty, "BorderAlt");
                }

                // Grid skins can reassign Style when a column or a row is realized.
                bar.SetResourceReference(Control.TemplateProperty, "WolvenKitBrowserScrollTemplate");
                bar.SetResourceReference(FrameworkElement.StyleProperty, "WolvenKitScrollBar");
                bar.SetResourceReference(Control.BackgroundProperty, "ContentBackground");
                bar.SetResourceReference(Control.ForegroundProperty, "WolvenKitScrollThumb");
                break;
            case CheckBox box when filter || HasParent<SfDataGrid>(box) || HasParent<PropertiesView>(box):
                box.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
                if (filter)
                {
                    box.Padding = new Thickness(5, 0, 0, 0);
                    if (box.Content is TextBlock text)
                        text.SetResourceReference(TextBlock.ForegroundProperty, "ContentForeground");
                }
                // The selector header can receive a new skin style after loading.
                box.SetResourceReference(Control.TemplateProperty, "WolvenKitLiveCheckBoxTemplate");
                break;
        }
    }

    private static void ApplyHeader(Control cell)
    {
        UpdateSortArrows(cell);
        cell.MouseEnter -= OnSortStateChanged;
        cell.MouseEnter += OnSortStateChanged;
        cell.PreviewMouseLeftButtonDown -= OnSortStateChanged;
        cell.PreviewMouseLeftButtonDown += OnSortStateChanged;
        cell.PreviewMouseLeftButtonUp -= OnSortStateChanged;
        cell.PreviewMouseLeftButtonUp += OnSortStateChanged;

        if (cell.Template?.FindName("PART_FilterToggleButton", cell) is Control filter)
        {
            filter.SetResourceReference(Control.TemplateProperty, "BrowserFilterButtonTemplate");
            filter.SetResourceReference(Control.ForegroundProperty, "ContentForeground");
            filter.SetResourceReference(Control.BackgroundProperty, "ContentBackgroundAlt2");
            filter.SetResourceReference(Control.BorderBrushProperty, "BorderAlt");
        }
    }

    private static void OnSortStateChanged(object sender, System.Windows.Input.MouseEventArgs args)
    {
        // MaterialDark animates Fill to a static IconColor on hover and press.
        if (sender is Control cell)
            cell.Dispatcher.InvokeAsync(() => UpdateSortArrows(cell), System.Windows.Threading.DispatcherPriority.Render);
    }

    private static void UpdateSortArrows(Control cell)
    {
        foreach (var name in new[] { "AscendingSortDirection", "DescendingSortDirection" })
        {
            if (cell.Template?.FindName(name, cell) is not System.Windows.Shapes.Path arrow)
                continue;

            arrow.BeginAnimation(System.Windows.Shapes.Shape.FillProperty, null);
            arrow.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WolvenKitAccent");
        }
    }

    private static void UpdateRow(object sender, RoutedEventArgs args)
    {
        if (sender is not TreeGridRowControl row || row.Template is not { } template)
            return;

        // Syncfusion's hover trigger paints the whole row behind the indented cell.
        if (template.FindName("PART_BackgroundBorder", row) is Border background)
        {
            if (row.IsMouseOver)
                background.SetResourceReference(Border.BackgroundProperty, "ContentBackgroundAlt4");
            else
                background.ClearValue(Border.BackgroundProperty);
        }
        if (template.FindName("PART_SelectionBorder", row) is Border selection)
            selection.SetResourceReference(Border.BackgroundProperty, "WolvenKitListSelection");
    }
}
