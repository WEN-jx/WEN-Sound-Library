using System.Text.Json;
using System.Text.Json.Serialization;

namespace WEN.Audio.Contracts;

/// <summary>AssetId JSON 转换：线格式为裸 UUID 字符串。</summary>
public sealed class AssetIdConverter : JsonConverter<AssetId>
{
    public override AssetId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return text is null ? default : AssetId.Parse(text);
    }

    public override void Write(Utf8JsonWriter writer, AssetId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

/// <summary>ContentId JSON 转换：线格式为 sha256:&lt;hex&gt;。</summary>
public sealed class ContentIdConverter : JsonConverter<ContentId>
{
    public override ContentId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return text is null ? default : ContentId.Parse(text);
    }

    public override void Write(Utf8JsonWriter writer, ContentId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToPrefixedString());
}

/// <summary>
/// 强类型 ID 的通用字符串转换器工厂：OperationId/TaskId/EventId/ApplicationId 等
/// 字符串包装结构体统一以裸字符串传输。
/// </summary>
public sealed class StringIdConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert == typeof(OperationId) ||
        typeToConvert == typeof(TaskId) ||
        typeToConvert == typeof(EventId) ||
        typeToConvert == typeof(ApplicationId) ||
        typeToConvert == typeof(FileId) ||
        typeToConvert == typeof(LocationId);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var converterType = typeof(StringIdConverter<>).MakeGenericType(typeToConvert);
        return (JsonConverter?)Activator.CreateInstance(converterType);
    }

    private sealed class StringIdConverter<T> : JsonConverter<T> where T : struct
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString();
            if (string.IsNullOrEmpty(text))
            {
                return default;
            }

            var parse = typeToConvert.GetMethod("Parse", [typeof(string)]);
            return (T)parse!.Invoke(null, [text])!;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
