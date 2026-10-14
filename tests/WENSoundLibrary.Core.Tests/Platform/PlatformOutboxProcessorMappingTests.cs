using WEN.Audio.Contracts;
using WENSoundLibrary.Core.Platform;

namespace WENSoundLibrary.Core.Tests.Platform;

/// <summary>PlatformOutboxProcessor 的纯映射函数（SearchAssets 反查/AssetDraft 构造/UserMetadata 视图）。</summary>
[Trait("Data", "Synthetic")]
public sealed class PlatformOutboxProcessorMappingTests
{
    private static Asset MakeAsset(string path, string assetId) => new()
    {
        AssetId = AssetId.Parse(assetId),
        Locations = [new AssetLocation { Path = path, IsPrimary = true }],
    };

    private static PagedResult<Asset> Page(params Asset[] assets) => new()
    {
        Items = assets,
        TotalCount = assets.Length,
        Page = 1,
        PageSize = 50,
    };

    [Fact]
    public void MatchAdopted_WhenLocationPathMatches_ReturnsAsset()
    {
        var asset = MakeAsset("D:\\SynthLibs\\Main\\foo.wav", Guid.CreateVersion7().ToString("D"));
        var page = Page(MakeAsset("D:\\SynthLibs\\Main\\bar.wav", Guid.CreateVersion7().ToString("D")), asset);

        var matched = PlatformOutboxProcessor.MatchAdopted(page, "d:\\synthlibs\\main\\FOO.wav");

        Assert.NotNull(matched);
        Assert.Equal(asset.AssetId, matched!.AssetId);
    }

    [Fact]
    public void MatchAdopted_WhenNoPathMatch_ReturnsNull()
    {
        var page = Page(MakeAsset("D:\\SynthLibs\\Main\\bar.wav", Guid.CreateVersion7().ToString("D")));

        Assert.Null(PlatformOutboxProcessor.MatchAdopted(page, "D:\\SynthLibs\\Main\\foo.wav"));
    }

    [Fact]
    public void ToUserMetadata_MarksAllFieldsAsUserSource()
    {
        var snapshot = new UserMetadataSnapshot(
            Tags: ["Explosion", " Boom "],
            CategoryId: "cat-impacts",
            CategoryName: "Impacts",
            Favorite: true,
            Notes: "备注",
            DisplayName: "展示名");

        var user = PlatformPayloadCodec.ToUserMetadata(snapshot);

        Assert.Equal(2, user.Tags.Count);
        Assert.All(user.Tags, t => Assert.Equal(MetadataSource.User, t.Source));
        Assert.Equal("Boom", user.Tags[1].Name);
        Assert.NotNull(user.Category);
        Assert.Equal("cat-impacts", user.Category!.CategoryId);
        Assert.Equal(MetadataSource.User, user.Category.Source);
        Assert.True(user.Favorite);
        Assert.Equal("备注", user.Notes);
    }

    [Fact]
    public void PayloadCodec_RoundTripsThroughJson()
    {
        var payload = new RegisterAssetPayload(
            AudioFileId: "file-1",
            FileName: "a.wav",
            Path: "D:\\SynthLibs\\Main\\a.wav",
            ContentHash: new string('c', 64),
            LibraryId: "lib-1",
            LibraryName: "主库",
            User: new UserMetadataSnapshot(["tag"], "cat-ui", "UI", false, null, null));

        var json = PlatformPayloadCodec.Serialize(payload);
        var restored = PlatformPayloadCodec.Deserialize<RegisterAssetPayload>(json)!;

        Assert.Equal(payload.AudioFileId, restored.AudioFileId);
        Assert.Equal(payload.ContentHash, restored.ContentHash);
        Assert.Equal("tag", Assert.Single(restored.User.Tags));
        Assert.True(json.Contains("audioFileId", StringComparison.Ordinal));
    }
}
