using System;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using WolvenKit.App.ViewModels.Documents;

namespace WolvenKit.Views.Documents
{
    /// <summary>
    /// The Animation Preview tab of an .anims file (see <see cref="RDTAnimationPreviewViewModel"/>).
    /// </summary>
    public partial class RDTAnimationPreviewView : UserControl
    {
        private RDTAnimationPreviewViewModel _viewModel;

        public RDTAnimationPreviewView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) => Attach(DataContext as RDTAnimationPreviewViewModel);
            PreviewKeyDown += OnPreviewKeyDown;

            // the keys work after a click in the viewport too
            hxViewport.PreviewMouseDown += (_, _) => hxViewport.Focus();

            // the tab gives the focus to its first text box, the filter: Space, A / D... would type there. The viewport
            // takes it instead, so the keys work at once; a click in the filter still types there
            Loaded += (_, _) => FocusViewportIfFilterFocused();
            IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is true)
                {
                    FocusViewportIfFilterFocused();
                }
            };
        }

        private void Attach(RDTAnimationPreviewViewModel viewModel)
        {
            if (_viewModel is not null)
            {
                _viewModel.FitRequested -= OnFitRequested;
            }

            _viewModel = viewModel;
            if (_viewModel is not null)
            {
                _viewModel.FitRequested += OnFitRequested;
            }
        }

        // as in Blender: Space plays / pauses, A / D step a frame (or go to the previous / next pose), Shift + A / D jump
        // to the first / last frame, W / S go to the previous / next animation; not while typing in the filter
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Enter applies a text box that updates when it is left (the body meshes)
            if (e.Key == Key.Enter && e.OriginalSource is TextBox { AcceptsReturn: false } box)
            {
                box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                e.Handled = true;
                return;
            }

            var modifiers = Keyboard.Modifiers;
            if (_viewModel is null || e.OriginalSource is TextBoxBase || (modifiers & ~ModifierKeys.Shift) != ModifierKeys.None)
            {
                return;
            }

            var shift = modifiers == ModifierKeys.Shift;
            switch (e.Key)
            {
                case Key.Space when !shift:
                    _viewModel.TogglePlayCommand.Execute(null);
                    break;
                case Key.A when shift:
                    _viewModel.JumpToEnd(-1);
                    break;
                case Key.D when shift:
                    _viewModel.JumpToEnd(1);
                    break;
                case Key.A:
                    _viewModel.Step(-1);
                    break;
                case Key.D:
                    _viewModel.Step(1);
                    break;
                case Key.W when !shift:
                    _viewModel.SwitchClip(-1);
                    break;
                case Key.S when !shift:
                    _viewModel.SwitchClip(1);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        // after the tab has given the focus to its first element
        private void FocusViewportIfFilterFocused() =>
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (filterBox.IsKeyboardFocusWithin && string.IsNullOrEmpty(filterBox.Text))
                {
                    hxViewport.Focus();
                }
            }, DispatcherPriority.Input);

        // after the new geometry is in the viewport
        private void OnFitRequested(object sender, EventArgs e) =>
            _ = Dispatcher.InvokeAsync(() => hxViewport.ZoomExtents(), DispatcherPriority.Background);
    }
}
