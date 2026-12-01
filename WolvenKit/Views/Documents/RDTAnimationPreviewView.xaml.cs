using System;
using System.Windows.Controls;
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
