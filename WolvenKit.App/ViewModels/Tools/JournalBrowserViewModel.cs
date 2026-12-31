using System.IO;
using System.Threading.Tasks;
using WolvenKit.App.Helpers;
using WolvenKit.App.Services;
using WolvenKit.App.ViewModels.Shell;

namespace WolvenKit.App.ViewModels.Tools;

public class JournalBrowserViewModel : ToolViewModel
{
    private readonly AppViewModel _app;

    public JournalBrowserViewModel(AppViewModel app) : base("Journal Browser") => _app = app;

    public TweakBrowserViewModel SearchTweaks(string id)
    {
        var browser = _app.GetToolViewModel<TweakBrowserViewModel>();
        browser.SelectedTabIndex = 0;
        browser.RecordFilter = string.Empty;
        browser.SearchText = id;
        if (!browser.IsVisible) browser.IsVisible = true;
        return browser;
    }

    private static string CacheRoot => Path.Combine(ISettingsManager.GetAppData(), "Resources");
    public static string JournalPath => Path.Combine(CacheRoot, "Journal");

    public static Task<(bool Updated, string Message)> UpdateJournalAsync(bool force) => Task.Run(async () =>
    {
        var warning = string.Empty;
        var result = await SystemResourceUpdater.ForJournal(CacheRoot)
            .UpdateJournalAsync((_, message) => warning = message, force);
        return (result == ResourceUpdateResult.Updated, result switch
        {
            ResourceUpdateResult.Current => "Journal is up to date.",
            ResourceUpdateResult.Updated => "Journal updated.",
            ResourceUpdateResult.Failed => warning,
            _ => throw new System.InvalidOperationException()
        });
    });

    public JournalCatalog? Catalog { get; set; }
    public string? DirectoryPath { get; set; }
}
