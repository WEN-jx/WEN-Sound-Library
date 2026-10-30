using System.Text.Json;

namespace WEN.Audio.Contracts;

/// <summary>版本常量（ADR-010）。</summary>
public static class SchemaVersions
{
    /// <summary>事件 Payload Schema 版本。</summary>
    public const string EventSchema = "1.0";

    /// <summary>资产对象 Schema 版本。</summary>
    public const string Asset = "1.0";

    /// <summary>任务对象 Schema 版本。</summary>
    public const string Task = "1.0";

    /// <summary>v1.1 通用领域事件 Payload Schema 版本。</summary>
    public const string DomainEvent = "1.1";

    /// <summary>v1.1 通用领域任务 Schema 版本。</summary>
    public const string DomainTask = "1.1";
}

/// <summary>应用注册请求（RegisterApplication）。</summary>
public sealed record ApplicationRegistration
{
    /// <summary>稳定应用 ID，如 "wen.sound-cleaner"。</summary>
    public required string ApplicationId { get; init; }

    public required string DisplayName { get; init; }

    public required string Version { get; init; }

    public required ApplicationKind Kind { get; init; }

    public IReadOnlyList<Capability> Capabilities { get; init; } = [];

    /// <summary>客户端协议版本（v1.1 起随注册上报，便于 Host 发现与审计）。</summary>
    public string? ProtocolVersion { get; init; }

    /// <summary>应用声明的业务域；Platform 只用于发现，不接管域内数据。</summary>
    public IReadOnlyList<DomainDeclaration> Domains { get; init; } = [];

    /// <summary>可扩展能力声明（v1.1+）；与枚举 Capabilities 合并使用。</summary>
    public IReadOnlyList<CapabilityDeclaration> CapabilityDeclarations { get; init; } = [];
}

/// <summary>注册结果：令牌 + 平台信息。</summary>
public sealed record RegistrationResult
{
    public required string Token { get; init; }
    public required PlatformInfo Platform { get; init; }
}

/// <summary>平台信息（GetPlatformInfo）。</summary>
public sealed record PlatformInfo
{
    public const string ProductName = "WEN Audio Platform";

    /// <summary>协议版本 MAJOR.MINOR。</summary>
    public required string ProtocolVersion { get; init; }

    /// <summary>契约包版本。</summary>
    public required string ContractVersion { get; init; }

    /// <summary>Host 程序集版本。</summary>
    public required string HostVersion { get; init; }

    /// <summary>客户端要求的最低协议版本（兼容矩阵依据）。</summary>
    public required string MinClientProtocolVersion { get; init; }

    public DateTimeOffset ServerTime { get; init; } = DateTimeOffset.UtcNow;

    public int ConnectedApplications { get; init; }

    public IReadOnlyList<string> SupportedMethods { get; init; } = [];

    /// <summary>v1.1 协议特性，用于客户端能力探测（不影响 1.0 字段）。</summary>
    public IReadOnlyList<string> ProtocolFeatures { get; init; } = [];

    public string DataDirectory { get; init; } = string.Empty;
}

/// <summary>兼容性检查结果（CheckCompatibility）。</summary>
public sealed record CompatibilityResult
{
    public required bool Compatible { get; init; }
    public string? Reason { get; init; }
    public required string ProtocolVersion { get; init; }
    public required string MinClientProtocolVersion { get; init; }
}

/// <summary>能力声明（GetApplicationCapabilities）。</summary>
public sealed record ApplicationCapabilities
{
    public required string ApplicationId { get; init; }
    public string? DisplayName { get; init; }
    public required ApplicationKind Kind { get; init; }
    public required IReadOnlyList<Capability> Capabilities { get; init; }
    public required string Version { get; init; }

    /// <summary>应用最近一次注册时上报的协议版本。</summary>
    public string? ProtocolVersion { get; init; }

    /// <summary>应用声明的业务域。</summary>
    public IReadOnlyList<DomainDeclaration> Domains { get; init; } = [];

    /// <summary>可扩展能力声明。</summary>
    public IReadOnlyList<CapabilityDeclaration> CapabilityDeclarations { get; init; } = [];
}
