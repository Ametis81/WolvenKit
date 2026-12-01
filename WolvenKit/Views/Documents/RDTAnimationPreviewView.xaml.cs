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
        }

        // as in Blender: Space plays / pauses, A / D step back / forward (a frame, or the previous / next pose),
        // Shift + A / D go to the previous / next animation; not while typing in the filter
        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            if (_viewModel is null || e.OriginalSource is TextBoxBase || (modifiers & ~ModifierKeys.Shift) != ModifierKeys.None)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.Space when modifiers == ModifierKeys.None:
                    _viewModel.TogglePlayCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.A:
                    _viewModel.Step(-1, modifiers == ModifierKeys.Shift);
                    e.Handled = true;
                    break;
                case Key.D:
                    _viewModel.Step(1, modifiers == ModifierKeys.Shift);
                    e.Handled = true;
                    break;
            }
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

        // after the new geometry is in the viewport
        private void OnFitRequested(object sender, EventArgs e) =>
            _ = Dispatcher.InvokeAsync(() => hxViewport.ZoomExtents(), DispatcherPriority.Background);
    }
}
