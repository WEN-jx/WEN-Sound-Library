using WEN.Audio.Contracts;

namespace WEN.Audio.SDK;

/// <summary>SDK 配置。</summary>
public sealed record SdkOptions
{
    /// <summary>管道名（默认协议 v1 管道）。</summary>
    public string PipeName { get; init; } = @"WEN.Audio.Platform.v1";

    public required string ApplicationId { get; init; }

    public required string DisplayName { get; init; }

    public required string Version { get; init; }

    public required ApplicationKind Kind { get; init; }

    public IReadOnlyList<Capability> Capabilities { get; init; } = [];

    /// <summary>v1.1 可扩展能力声明（新域优先使用，不修改公共枚举）。</summary>
    public IReadOnlyList<CapabilityDeclaration> CapabilityDeclarations { get; init; } = [];

    /// <summary>v1.1 应用声明的业务域。</summary>
    public IReadOnlyList<DomainDeclaration> Domains { get; init; } = [];

    /// <summary>Host 可执行文件路径（连接失败时可选自动拉起）。</summary>
    public string? HostExecutablePath { get; init; }

    public bool AutoStartHost { get; init; }

    /// <summary>客户端协议版本（CheckCompatibility 用）。</summary>
    public string ClientProtocolVersion { get; init; } = ProtocolVersions.Current;

    /// <summary>连接超时（毫秒）。</summary>
    public int ConnectTimeoutMs { get; init; } = 3000;
}
