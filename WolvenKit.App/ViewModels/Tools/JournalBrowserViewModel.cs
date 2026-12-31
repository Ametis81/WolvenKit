using WolvenKit.App.Helpers;

namespace WolvenKit.App.ViewModels.Tools;

public class JournalBrowserViewModel : ToolViewModel
{
    public JournalBrowserViewModel() : base("Journal Browser") { }

    public JournalCatalog? Catalog { get; set; }
    public string? DirectoryPath { get; set; }
}
