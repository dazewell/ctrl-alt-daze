using CtrlAltDaze.Core.Backup;
using CtrlAltDaze.Core.Updates;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-170: a higher first number is a breaking release, and it installs only with the user's yes. Through the real UpdateManager over a fake feed.</summary>
public sealed class MajorUpdatesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cad-major").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Feed : IUpdateSource
    {
        public Action? OnRead { get; set; }
        public string[] Versions { get; set; } = [];
        public bool Offline { get; set; }

        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalFullRelease = null)
        {
            OnRead?.Invoke();
            return Offline ? Task.FromException<VelopackAssetFeed>(new HttpRequestException("offline")) : Task.FromResult(new VelopackAssetFeed
            {
                Assets = [.. Versions.Select(v => new VelopackAsset
                {
                    PackageId = "CtrlAltDaze", Version = SemanticVersion.Parse(v), Type = VelopackAssetType.Full,
                    FileName = $"CtrlAltDaze-{v}-full.nupkg", SHA1 = "5BA93C9DB0CFF93F52B521D7420E43F6EDA2784F", Size = 1,
                })],
            });
        }

        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken)
        {
            File.WriteAllBytes(localFile, [0]);
            return Task.CompletedTask;
        }
    }

    /// <summary>What is on disk is told by the test: a one-byte package has no manifest for the real locator to read.</summary>
    private sealed class Locator(string current, string dir) : TestVelopackLocator("CtrlAltDaze", current, dir, logger: null)
    {
        public string? OnDisk { get; set; }

        public override VelopackAsset? GetLatestLocalFullPackage() => OnDisk is null ? null
            : new VelopackAsset { PackageId = "CtrlAltDaze", Version = SemanticVersion.Parse(OnDisk), Type = VelopackAssetType.Full, FileName = $"CtrlAltDaze-{OnDisk}-full.nupkg" };
    }

    private (VelopackUpdateClient Client, Feed Feed, Locator Disk) Client(string current, MajorUpdates major, params string[] versions)
    {
        var feed = new Feed { Versions = versions };
        var disk = new Locator(current, _dir);
        return (new VelopackUpdateClient(UpdateChannel.Stable, (_, gate) => new UpdateManager(gate.Wrap(feed), new UpdateOptions(), disk), major), feed, disk);
    }

    private static Task<string?> Find(VelopackUpdateClient client) => client.FindAsync(CancellationToken.None);

    [Theory]
    [InlineData(MajorUpdates.Ask, "1.12.0", "2.0.0")]
    [InlineData(MajorUpdates.Skip, "1.12.0", null)]
    [InlineData(MajorUpdates.Install, "2.0.0", null)]
    public async Task TheChoiceDecidesWhatHappensToABreakingRelease(MajorUpdates major, string found, string? offer)
    {
        var (client, _, _) = Client("1.11.0", major, "1.11.0", "1.12.0", "2.0.0");
        Assert.Equal(found, await Find(client));
        Assert.Equal(offer, client.MajorOffer);
    }

    [Fact]
    public async Task ALaterReleaseOfAHeldMajorVersionIsHeldToo()
    {
        // 2.0.0 has left the feed (GitHub's source lists the ten newest): 2.3.0 is as breaking for a 1.x copy.
        var (client, _, _) = Client("1.11.0", MajorUpdates.Ask, "2.2.0", "2.3.0");
        Assert.Null(await Find(client));
        Assert.Equal("2.3.0", client.MajorOffer);
    }

    [Theory]
    [InlineData("2.0.0-rc.1", "2.0.0")] // its own release candidate already crossed over
    [InlineData("2.0.0", "2.1.0")]
    public async Task WithinAMajorVersionUpdatesFlowAsBefore(string current, string newest)
    {
        var (client, _, _) = Client(current, MajorUpdates.Ask, "1.12.0", newest);
        Assert.Equal(newest, await Find(client));
        Assert.Null(client.MajorOffer);
    }

    [Fact]
    public async Task ACandidateOfAMajorVersionIsHeldLikeTheRelease()
    {
        var (client, _, _) = Client("1.11.0", MajorUpdates.Ask, "1.11.0", "2.0.0-rc.1");
        Assert.Null(await Find(client));
        Assert.Equal("2.0.0-rc.1", client.MajorOffer);
    }

    [Fact]
    public async Task AYesInstallsTheBreakingReleaseWithoutChangingTheChoice()
    {
        var (client, _, _) = Client("1.11.0", MajorUpdates.Ask, "1.12.0", "2.0.0");
        Assert.Equal("2.0.0", await client.FindMajorAsync(CancellationToken.None));
        await client.DownloadAsync(null, CancellationToken.None);
        Assert.Equal("2.0.0", client.ToApply?.Version.ToString());
        Assert.Equal(MajorUpdates.Ask, client.Major);

        // An ordinary check afterwards forgets the yes: only 1.12.0 can be applied from here.
        Assert.Equal("1.12.0", await Find(client));
        Assert.Null(client.ToApply);
        await client.DownloadAsync(null, CancellationToken.None);
        Assert.Equal("1.12.0", client.ToApply?.Version.ToString());
    }

    [Fact]
    public async Task AChoiceMadeWhileTheFeedLoadsCountsForThatCheck()
    {
        var (client, feed, _) = Client("1.11.0", MajorUpdates.Install, "1.12.0", "2.0.0");
        feed.OnRead = () => client.Major = MajorUpdates.Ask;
        Assert.Null(await Find(client));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.DownloadAsync(null, CancellationToken.None));
        Assert.Equal("1.12.0", await Find(client));
    }

    [Fact]
    public async Task FindMajorIsNullWhenOnlyOrdinaryUpdatesAreOut()
    {
        var (client, _, _) = Client("1.11.0", MajorUpdates.Ask, "1.12.0");
        Assert.Null(await client.FindMajorAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.DownloadAsync(null, CancellationToken.None));
    }

    [Fact]
    public async Task ABreakingReleaseAlreadyDownloadedWaitsForTheUserAndDoesNotHideOrdinaryUpdates()
    {
        var (client, feed, disk) = Client("1.11.0", MajorUpdates.Install, "1.12.0", "2.0.0");
        disk.OnDisk = "2.0.0";
        Assert.Equal("2.0.0", client.PendingVersion);

        client.Major = MajorUpdates.Ask;
        Assert.Null(client.PendingVersion);
        Assert.Null(client.ToApply);
        Assert.Throws<InvalidOperationException>(client.ApplyAfterExit);
        Assert.Equal("1.12.0", await Find(client));

        feed.Offline = true;
        Assert.Null(await client.RefreshBeforeApplyAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(null, MajorUpdates.Ask)]
    [InlineData("channel=rc\n", MajorUpdates.Ask)] // written before D-170
    [InlineData("channel=rc\nmajor=auto\n", MajorUpdates.Install)]
    [InlineData(" MAJOR = Off \r\n", MajorUpdates.Skip)]
    [InlineData("major=yes\n", MajorUpdates.Ask)]
    public void AnythingUnclearAsks(string? text, MajorUpdates expected) => Assert.Equal(expected, UpdateChannelStore.ParseMajor(text));

    [Fact]
    public void ChannelAndMajorChoiceShareAFileWithoutLosingEachOther()
    {
        var path = Path.Combine(_dir, "update-channel.txt");
        var store = new UpdateChannelStore(path, new PhysicalBackupFiles());
        store.Save(UpdateChannel.ReleaseCandidates);
        store.SaveMajor(MajorUpdates.Skip);
        Assert.Equal("channel=rc\nmajor=off\n", File.ReadAllText(path));
        store.Save(UpdateChannel.Stable);
        Assert.Equal((UpdateChannel.Stable, MajorUpdates.Skip), (store.Load(), store.LoadMajor()));
    }

    [Theory]
    [InlineData("channel=stable\nmajor=ask\n", "2.0.0", true)]
    [InlineData("channel=stable\nmajor=ask\n", "2.0.0-rc.1", false)]
    [InlineData("channel=rc\nmajor=ask\n", "2.0.0-rc.1", true)]
    [InlineData("channel=stable\nmajor=off\n", "2.0.0", false)]
    [InlineData("channel=stable\nmajor=auto\n", "2.0.0", false)]
    public void AnOfferFoundEarlierIsShownOnlyWhileTheChoicesStillMeanIt(string text, string version, bool offers)
    {
        var path = Path.Combine(_dir, "update-channel.txt");
        File.WriteAllText(path, text);
        Assert.Equal(offers, new UpdateChannelStore(path).StillOffers(version));
    }

    [Fact]
    public void WordsRoundTrip()
    {
        foreach (var choice in Enum.GetValues<MajorUpdates>())
            Assert.Equal(choice, MajorUpdatesWords.FromWord(choice.Word()));
        Assert.Null(MajorUpdatesWords.FromWord("yes"));
    }
}
