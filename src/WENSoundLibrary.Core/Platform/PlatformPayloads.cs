using System.Text.Json.Serialization;
using System.Text.Json;
using WEN.Audio.Contracts;

namespace WENSoundLibrary.Core.Platform;

/// <summary>
/// 发件箱 payload（outbox_messages.payload_json 的领域格式，JSON 键名即下列属性名）。
/// 本地格式与平台线格式（JsonDefaults.Wire）解耦：payload 只在本进程内流转。
/// </summary>
public sealed record RegisterAssetPayload(
    string AudioFileId,
    string FileName,
    string Path,
    string? ContentHash,
    string LibraryId,
    string? LibraryName,
    UserMetadataSnapshot User);

/// <summary>UpdateMetadata payload：用户元数据投影（权威在 Library，Step5 §3.2）。</summary>
public sealed record UpdateMetadataPayload(
    string AudioFileId,
    string PlatformAssetId,
    UserMetadataSnapshot User);

/// <summary>用户确认元数据快照（Library 权威字段的传输视图）。</summary>
public sealed record UserMetadataSnapshot(
    IReadOnlyList<string> Tags,
    string? CategoryId,
    string? CategoryName,
    bool Favorite,
    string? Notes,
    string? DisplayName);

/// <summary>payload 序列化选项（本进程内格式；与协议线格式无关）。</summary>
public static class PlatformPayloadCodec
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize<T>(T payload) => JsonSerializer.Serialize(payload, Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    /// <summary>
    /// 用户元数据快照 → 平台 UserMetadata（Step5 §3.2：MetadataSource.User 是用户确认的唯一合法来源）。
    /// </summary>
    public static UserMetadata ToUserMetadata(UserMetadataSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var tags = snapshot.Tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => new Tag { Name = t.Trim(), Source = MetadataSource.User })
            .ToList();
        Category? category = snapshot.CategoryId is null && snapshot.CategoryName is null
            ? null
            : new Category
            {
                CategoryId = snapshot.CategoryId,
                Name = snapshot.CategoryName,
                Source = MetadataSource.User,
            };
        return new UserMetadata
        {
            Tags = tags,
            Category = category,
            Favorite = snapshot.Favorite,
            Notes = snapshot.Notes,
            DisplayName = snapshot.DisplayName,
        };
    }
}
