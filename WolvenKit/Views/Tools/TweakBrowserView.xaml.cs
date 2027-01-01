using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ReactiveUI;
using WolvenKit.App.ViewModels.Tools;

namespace WolvenKit.Views.Tools
{
    /// <summary>
    /// Interaction logic for TweakBrowserView.xaml
    /// </summary>
    public partial class TweakBrowserView : ReactiveUserControl<TweakBrowserViewModel>
    {
        public TweakBrowserViewModel Context => (TweakBrowserViewModel)DataContext;

        private void OnFilterLoaded(object sender, System.Windows.RoutedEventArgs e)
        {
            if (sender is not ComboBox combo)
                return;

            combo.DropDownOpened -= OnFilterOpened;
            combo.DropDownOpened += OnFilterOpened;
        }

        private void OnFilterOpened(object sender, System.EventArgs e)
        {
            if (sender is not ComboBox combo ||
                combo.Template?.FindName("PART_Popup", combo) is not System.Windows.Controls.Primitives.Popup popup)
                return;

            // The drop-down has its own visual tree. Stop at the viewport to leave item templates intact.
            if (popup.Child is System.Windows.FrameworkElement root)
                BindPopupSurface(root);
        }

        private static void BindPopupSurface(System.Windows.FrameworkElement part)
        {
            if (part is ScrollViewer viewer)
            {
                viewer.SetResourceReference(Control.BackgroundProperty, "ContentBackground");
                return;
            }

            if (part is ItemsPresenter || part is Panel { IsItemsHost: true })
                return;

            if (part is Border border)
            {
                border.SetResourceReference(Border.BackgroundProperty, "ContentBackground");
                border.SetResourceReference(Border.BorderBrushProperty, "WolvenKitAccent");
            }
            else if (part is Panel panel && panel.Background != null)
                panel.SetResourceReference(Panel.BackgroundProperty, "ContentBackground");

            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(part); i++)
                if (System.Windows.Media.VisualTreeHelper.GetChild(part, i) is System.Windows.FrameworkElement child)
                    BindPopupSurface(child);
        }

        public TweakBrowserView()
        {
            InitializeComponent();

            this.WhenActivated(disposables =>
            {
                Context.LoadTweakDB();
            });
        }

        private void TextBox_KeyEnterUpdate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                var tBox = (TextBox)sender;
                var prop = TextBox.TextProperty;

                BindingOperations.GetBindingExpression(tBox, prop)?.UpdateSource();
            }
        }
    }
}
