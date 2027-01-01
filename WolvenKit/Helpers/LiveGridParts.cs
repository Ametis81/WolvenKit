using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Syncfusion.UI.Xaml.TreeGrid;
using WolvenKit.Views.Tools;
using TreeItem = Syncfusion.UI.Xaml.TreeView.TreeViewItem;

namespace WolvenKit.Helpers;

internal static class LiveGridParts
{
    public static void Register()
    {
        // Template parts can be realized after a palette switch or recycled while scrolling.
        foreach (var type in new[] { typeof(TreeGridRowControl), typeof(ScrollBar), typeof(GridSplitter), typeof(CheckBox), typeof(TreeItem) })
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));

        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnTipOpened));
    }

    private static void OnTipOpened(object sender, RoutedEventArgs args)
    {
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

    private static bool InsideBrowser(Visual target)
    {
        for (DependencyObject node = target; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is PropertiesView)
                return target is ScrollBar or GridSplitter;
            if (node is AssetBrowserView or ProjectExplorerView or RedTreeView or TweakBrowserView)
                return true;
        }

        return false;
    }

    private static bool IsAssetCheckBox(CheckBox box)
    {
        for (DependencyObject node = box; node != null; node = VisualTreeHelper.GetParent(node))
            if (node is Syncfusion.UI.Xaml.Grid.SfDataGrid)
                return true;

        return false;
    }

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Control control || !InsideBrowser(control))
            return;

        switch (control)
        {
            case TreeItem item:
                RedTreeView.LiveTreeItem(item);
                break;
            case GridSplitter splitter when splitter.TemplatedParent is Syncfusion.Windows.PropertyGrid.PropertyViewItem:
                splitter.SetResourceReference(Control.TemplateProperty, "WolvenKitPropertyDivider");
                break;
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
                bar.SetResourceReference(Control.ForegroundProperty, "ContentBackgroundAlt5");
                break;
            case CheckBox box when IsAssetCheckBox(box):
                // The selector header can receive a new skin style after loading.
                box.SetResourceReference(Control.TemplateProperty, "WolvenKitLiveCheckBoxTemplate");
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
