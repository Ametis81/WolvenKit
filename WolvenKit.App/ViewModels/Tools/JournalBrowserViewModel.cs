using System.IO;
using System.Threading.Tasks;
using WolvenKit.App.Helpers;
using WolvenKit.App.Services;

namespace WolvenKit.App.ViewModels.Tools;

public class JournalBrowserViewModel : ToolViewModel
{
    public JournalBrowserViewModel() : base("Journal Browser") { }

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
