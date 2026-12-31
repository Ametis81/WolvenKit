using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using WolvenKit.App.Helpers;
using Xunit;

namespace WolvenKit.UnitTests.App.Helpers;

public sealed class SystemResourceUpdaterTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly List<int> _warnings = new();

    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request.RequestUri!.Segments[^1]));
    }

    private static byte[] Archive(bool empty = false)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            if (!empty)
            {
                using var writer = new StreamWriter(zip.CreateEntry("new.txt").Open());
                writer.Write("new");
            }
        }
        return stream.ToArray();
    }

    private void Warn(int code, string message) => _warnings.Add(code);

    [Theory]
    [InlineData("offline")]
    [InlineData("timeout")]
    [InlineData("http")]
    [InlineData("bad hash")]
    [InlineData("bad zip")]
    [InlineData("empty")]
    [InlineData("marker locked")]
    public async Task FailedUpdatePreservesLocalFiles(string failure)
    {
        var target = _root.CreateSubdirectory("Scripts").FullName;
        var old = Path.Combine(target, "old.txt");
        var marker = Path.Combine(_root.FullName, "scripthash.txt");
        File.WriteAllText(old, "original");
        if (failure == "marker locked") Directory.CreateDirectory(marker);
        else File.WriteAllText(marker, "old hash");
        byte[] payload = failure == "bad zip" ? [1, 2, 3] : Archive(failure == "empty");
        var hash = Convert.ToHexString(SHA256.HashData(payload));
        using var client = new HttpClient(new Handler(file => file switch
        {
            "hash.txt" when failure == "offline" => throw new HttpRequestException(),
            "hash.txt" => new() { Content = new StringContent(failure == "bad hash" ? new string('0', 64) : hash) },
            "scripts.zip" when failure == "timeout" => throw new TaskCanceledException(),
            "scripts.zip" when failure == "http" => new(HttpStatusCode.NotFound),
            "scripts.zip" => new() { Content = new ByteArrayContent(payload) },
            _ => throw new InvalidOperationException()
        }));
        var updater = new SystemResourceUpdater(client, _root.FullName);
        Assert.Equal(ResourceUpdateResult.Failed, await updater.UpdateAsync(false, Warn));
        Assert.Equal(0x5003, Assert.Single(_warnings));
        Assert.Equal("original", File.ReadAllText(old));
        Assert.False(File.Exists(Path.Combine(target, "new.txt")));
        if (failure != "marker locked") Assert.Equal("old hash", File.ReadAllText(marker));
        Assert.Empty(_root.GetDirectories("*.update-*"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstallsVerifiedArchiveAndSkipsRepeatDownload(bool templates)
    {
        var payload = Archive();
        var hash = Convert.ToHexString(SHA256.HashData(payload));
        var downloads = 0;
        using var client = new HttpClient(new Handler(file =>
        {
            if (file == (templates ? "templatehash.txt" : "hash.txt"))
                return new() { Content = new StringContent(hash + "\r\n") };
            Assert.Equal(templates ? "templates.zip" : "scripts.zip", file);
            downloads++;
            return new() { Content = new ByteArrayContent(payload) };
        }));
        var updater = new SystemResourceUpdater(client, _root.FullName);
        Assert.Equal(ResourceUpdateResult.Updated, await updater.UpdateAsync(templates, Warn));
        Assert.Equal(ResourceUpdateResult.Current, await updater.UpdateAsync(templates, Warn));
        Assert.Equal(1, downloads);
        Assert.Empty(_warnings);
        Assert.Equal("new", File.ReadAllText(Path.Combine(_root.FullName, templates ? "Templates" : "Scripts", "new.txt")));
        Assert.Equal(hash, File.ReadAllText(Path.Combine(_root.FullName, templates ? "templatehash.txt" : "scripthash.txt")));
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("missing")]
    [InlineData("invalid")]
    [InlineData("empty")]
    [InlineData("offline")]
    public async Task JournalUsesValidatedCache(string scenario)
    {
        var target = Directory.CreateDirectory(Path.Combine(_root.FullName, "Journal"));
        var previous = Path.Combine(target.FullName, "quests.json");
        File.WriteAllText(previous, "original");
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            foreach (var name in new[] { "quests", "contacts", "onscreens" })
            {
                if (name == "contacts" && scenario == "missing") continue;
                using var writer = new StreamWriter(archive.CreateEntry(name + ".json").Open());
                writer.Write(scenario switch
                {
                    "invalid" => "{",
                    "empty" => "[]",
                    _ => $$"""[{"id":"{{name}}","path":"{{name}}","className":"folder","hash":1}]"""
                });
            }
        }
        var bytes = buffer.ToArray();
        var downloads = 0;
        using var client = new HttpClient(new Handler(file =>
        {
            if (scenario == "offline") throw new HttpRequestException();
            if (file == "journalhash.txt") return new() { Content = new StringContent(Convert.ToHexString(SHA256.HashData(bytes))) };
            Assert.Equal("journal.zip", file);
            downloads++;
            return new() { Content = new ByteArrayContent(bytes) };
        }));
        var updater = new SystemResourceUpdater(client, _root.FullName);
        var result = await updater.UpdateJournalAsync(Warn);
        if (scenario != "valid")
        {
            Assert.Equal(ResourceUpdateResult.Failed, result);
            Assert.Equal("original", File.ReadAllText(previous));
            Assert.False(File.Exists(Path.Combine(_root.FullName, "journalhash.txt")));
            Assert.Equal(0x5003, Assert.Single(_warnings));
            return;
        }
        Assert.Equal(ResourceUpdateResult.Updated, result);
        Assert.Equal(3, JournalCatalog.Load(target.FullName).Roots.Count);
        Assert.Equal(ResourceUpdateResult.Current, await updater.UpdateJournalAsync(Warn));
        Assert.Equal(1, downloads);
        File.Delete(previous);
        Assert.Equal(ResourceUpdateResult.Updated, await updater.UpdateJournalAsync(Warn));
        Assert.Equal(ResourceUpdateResult.Updated, await updater.UpdateJournalAsync(Warn, force: true));
        Assert.Equal(3, downloads);
        Assert.Empty(_warnings);
    }

    public void Dispose() => _root.Delete(true);
}
