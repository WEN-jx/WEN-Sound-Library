using System.Text.Json.Nodes;

namespace WEN.Audio.Contracts;

/// <summary>
/// 本机工具类型。Platform 发现的对象统一用这个枚举分类，
/// 但不允许把"发现了一个软件"当成"发现了这个软件的能力"——能力在
/// <see cref="ToolCapability"/> 里单独表达，见 docs/Spec/tool-catalog.md。
/// </summary>
public enum ToolKind
{
    /// <summary>独立安装的软件（注册表 Uninstall 项可查）。</summary>
    Application = 0,

    /// <summary>VST3 插件（.vst3 bundle 或裸 DLL）。</summary>
    Vst3Plugin = 1,

    /// <summary>VST2 插件（.dll，兼容性受限，见 tool-catalog.md）。</summary>
    Vst2Plugin = 2,

    /// <summary>音源 / 采样库（带库描述文件，可被宿主识别为"库"）。</summary>
    SampleLibrary = 3,

    /// <summary>插件预设（.vstpreset / .fxp / .fxb 集合）。</summary>
    Preset = 4,

    /// <summary>本地 AI 模型文件（gguf / safetensors / ollama manifest）。</summary>
    LocalModel = 5,

    /// <summary>命令行工具（PATH 内可执行文件）。</summary>
    CliTool = 6,

    /// <summary>SDK / API（.NET 程序集、头文件、Python 包等）。</summary>
    Sdk = 7,

    /// <summary>自动化脚本（.ps1 / .py / .bat 等）。</summary>
    AutomationScript = 8,

    /// <summary>
    /// 素材目录：有成规模的音频内容，但没有库描述文件。
    /// 与 <see cref="SampleLibrary"/> 的区别不是"好坏"，而是"能不能被宿主当库加载"：
    /// 没有描述文件，宿主不认识它，只能当普通文件夹浏览。
    /// </summary>
    SampleDirectory = 9,

    /// <summary>无法归类但确实存在的对象。</summary>
    Unknown = 99,
}

/// <summary>
/// 工具条目状态。与 <see cref="VerificationLevel"/> 正交：
/// 状态说"东西还在不在"，验证等级说"我们确认到什么程度"。
/// </summary>
public enum ToolState
{
    /// <summary>在最近一次扫描中确认存在。</summary>
    Active = 0,

    /// <summary>上次见过，本次扫描所有已知位置都不存在（可能是卸载/移动/盘未插）。</summary>
    Missing = 1,

    /// <summary>位置变了，但身份（CID / 名称+厂商）匹配，已更新路径。</summary>
    Moved = 2,

    /// <summary>所在卷离线，不能判为卸载。</summary>
    OfflineVolume = 3,

    /// <summary>需要人工确认（同名多份、证据冲突）。</summary>
    NeedsReview = 4,
}

/// <summary>
/// 验证等级。整数有序：只有真正做过对应动作才能升到该等级。
/// 禁止把"文件存在"写成"可完整控制"。
/// </summary>
public enum VerificationLevel
{
    /// <summary>已发现：文件或注册表项存在，除此之外一无所知。</summary>
    Discovered = 0,

    /// <summary>已识别：能读出名称、版本、厂商等可用于说明书的信息。</summary>
    Identified = 1,

    /// <summary>已验证：至少两条独立证据互相印证（如文件元数据 + 注册表项一致）。</summary>
    Verified = 2,

    /// <summary>可自动调用：存在确定的、非 GUI 的调用入口（CLI / API / 协议）。</summary>
    Invocable = 3,

    /// <summary>可完整控制：能以参数化方式驱动并确认结果（本版本尚未对任何真实工具达成）。</summary>
    Controllable = 4,
}

/// <summary>
/// 风险等级。按"做了会怎样"排序，Agent 调用前必须看这一项。
/// </summary>
public enum RiskLevel
{
    /// <summary>只读查询：读文件信息、读参数，不改任何状态。</summary>
    ReadOnly = 0,

    /// <summary>普通操作：启动程序、加载插件、执行无副作用命令。</summary>
    Normal = 1,

    /// <summary>可逆修改：改设置、挪文件，但能还原。</summary>
    Reversible = 2,

    /// <summary>不可逆操作：删除、覆盖、写坏工程文件。</summary>
    Irreversible = 3,

    /// <summary>外部网络操作：联网下载、上传。</summary>
    Network = 4,

    /// <summary>可能产生费用：调用付费 API、购买、订阅。</summary>
    Costly = 5,
}

/// <summary>调用方式：说明书里"怎么用它"的机器可读表达。</summary>
public enum InvocationKind
{
    /// <summary>没有已知的可编程入口（只能人点）。</summary>
    None = 0,

    /// <summary>命令行参数调用。</summary>
    CommandLine = 1,

    /// <summary>进程内 API / 程序集引用。</summary>
    Library = 2,

    /// <summary>本地 IPC（命名管道 / socket / 本地 JSON-RPC）。</summary>
    LocalProtocol = 3,

    /// <summary>HTTP / REST 本地或远端服务。</summary>
    HttpApi = 4,

    /// <summary>插件宿主接口（VST3 / VST2 宿主加载）。</summary>
    PluginHost = 5,

    /// <summary>GUI 自动化（窗口控件 / 模拟输入）。</summary>
    GuiAutomation = 6,

    /// <summary>文件接口（读目录、写文件、约定的交换格式）。</summary>
    FileInterface = 7,
}

/// <summary>
/// 自动化稳定性。下游据此决定"能不能进自动化流水线"。
/// 只写实测过的结论，没测过一律 Unknown。
/// </summary>
public enum AutomationStability
{
    /// <summary>没测过。</summary>
    Unknown = 0,

    /// <summary>实测可重复（多次调用结果一致、有稳定输出）。</summary>
    Stable = 1,

    /// <summary>能调但不稳（超时、输出格式飘、需要交互）。</summary>
    Unstable = 2,

    /// <summary>确认没有可自动化入口（纯 GUI）。</summary>
    Absent = 3,
}

/// <summary>工具位置：一个工具可以有多个安装位置（同版本重复安装、多盘副本）。</summary>
public sealed record ToolLocation
{
    /// <summary>绝对路径（文件或目录）。</summary>
    public required string Path { get; init; }

    /// <summary>该位置的形态：bundle / dll / exe / registry / directory / file。</summary>
    public required string Form { get; init; }

    /// <summary>本次扫描时是否真实存在。</summary>
    public bool Exists { get; init; }

    public long? SizeBytes { get; init; }

    /// <summary>发现该位置的证据来源，如 "vst3:standard-dir" / "registry:uninstall-hklm64"。</summary>
    public string? Source { get; init; }

    public DateTimeOffset? LastSeenAt { get; init; }
}

/// <summary>能力参数（"这个能力需要什么输入"）。</summary>
public sealed record ToolParameter
{
    public required string Name { get; init; }

    /// <summary>类型：string / int / float / bool / path / enum。</summary>
    public required string Type { get; init; }

    public bool Required { get; init; }

    public string? Description { get; init; }
}

/// <summary>
/// 一项能力。一个工具可以有多项能力，每项能力独立标注调用方式、验证等级和风险。
/// 这是"说明书"的核心单元：Agent 只依赖这里，不靠猜。
/// </summary>
public sealed record ToolCapability
{
    /// <summary>能力稳定标识，如 "scan" / "render" / "read-parameters"。</summary>
    public required string CapabilityId { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>能力类别：query / operation / automation。</summary>
    public required string Category { get; init; }

    public IReadOnlyList<ToolParameter> Inputs { get; init; } = [];

    /// <summary>输出类型描述，如 "audio/wav" / "json" / "selection"。</summary>
    public IReadOnlyList<string> Outputs { get; init; } = [];

    public InvocationKind Invocation { get; init; } = InvocationKind.None;

    /// <summary>具体调用串或入口（可为空：只描述"有入口"而不给具体命令）。</summary>
    public string? InvocationHint { get; init; }

    /// <summary>该能力当前验证到的等级。</summary>
    public VerificationLevel Level { get; init; } = VerificationLevel.Discovered;

    public RiskLevel Risk { get; init; } = RiskLevel.ReadOnly;

    /// <summary>已知限制：为什么现在还不能用、或者用起来有什么坑。</summary>
    public string? Limitation { get; init; }

    /// <summary>能做什么（结构化短句，供 Agent 直接匹配任务，不用去解析自然语言）。</summary>
    public IReadOnlyList<string> Supports { get; init; } = [];

    /// <summary>明确**不能**做什么。这一栏比 Supports 更重要——避免下游想当然。</summary>
    public IReadOnlyList<string> DoesNotSupport { get; init; } = [];

    /// <summary>调用前是否需要用户明确同意（不可逆/有费用/会启动窗口的一律 true）。</summary>
    public bool RequiresUserConfirmation { get; init; }

    /// <summary>是否需要人在场操作（例如必须先手动打开软件、手动点确认）。</summary>
    public bool RequiresHumanAction { get; init; }

    /// <summary>是否会联网或产生费用。</summary>
    public bool MayIncurCost { get; init; }

    /// <summary>外部依赖（运行时、宿主、驱动）。缺了就跑不起来的东西。</summary>
    public IReadOnlyList<string> ExternalDependencies { get; init; } = [];

    /// <summary>自动化稳定性：只写实测结论。</summary>
    public AutomationStability Stability { get; init; } = AutomationStability.Unknown;
}

/// <summary>
/// 统一能力说明书条目。既可给人读（Name/Description/Limitations），
/// 也可给 Agent 直接消费（Capabilities/Invocation/Risk/Level）。
/// </summary>
public sealed record ToolRecord
{
    /// <summary>
    /// 稳定身份。优先用与路径无关的证据（VST3 的 CID、注册表产品码），
    /// 其次才用规范化路径。移动/改名不换 ID，见 ADR-015。
    /// </summary>
    public required string ToolId { get; init; }

    public required string Name { get; init; }

    public required ToolKind Kind { get; init; }

    public string? Version { get; init; }

    public string? Vendor { get; init; }

    /// <summary>安装根目录（软件）或插件所在目录。</summary>
    public string? InstallPath { get; init; }

    /// <summary>可执行文件路径（软件 / CLI）或插件二进制路径。</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>一句话功能描述（面向普通用户）。</summary>
    public string? Description { get; init; }

    public IReadOnlyList<ToolLocation> Locations { get; init; } = [];

    public IReadOnlyList<ToolCapability> Capabilities { get; init; } = [];

    /// <summary>依赖项（运行时、宿主、驱动等）。</summary>
    public IReadOnlyList<string> Dependencies { get; init; } = [];

    /// <summary>兼容性标注，如 "platform:windows-x64" / "format:vst3-3.7"。仅写有证据的项。</summary>
    public IReadOnlyList<string> Compatibility { get; init; } = [];

    public ToolState State { get; init; } = ToolState.Active;

    /// <summary>整体验证等级 = 已确认能力中的最高等级。</summary>
    public VerificationLevel Level { get; init; } = VerificationLevel.Discovered;

    /// <summary>整体风险 = 各项能力中的最高风险。</summary>
    public RiskLevel Risk { get; init; } = RiskLevel.ReadOnly;

    /// <summary>已知限制（为什么不能自动控制、缺什么）。</summary>
    public IReadOnlyList<string> Limitations { get; init; } = [];

    public IReadOnlyList<string> Tags { get; init; } = [];

    public DateTimeOffset? FirstSeenAt { get; init; }

    public DateTimeOffset? LastSeenAt { get; init; }

    public DateTimeOffset? LastVerifiedAt { get; init; }

    /// <summary>最近一次验证的说明（做了什么、得到什么结论）。</summary>
    public string? LastVerificationNote { get; init; }

    /// <summary>机器可读证据：从哪发现的、原始元数据。</summary>
    public JsonObject? Evidence { get; init; }

    /// <summary>内容签名（插件二进制 SHA-256，前 16 字节十六进制）。用于识别同款插件的不同副本。</summary>
    public string? ContentSignature { get; init; }
}

/// <summary>发现请求。</summary>
public sealed record DiscoveryRequest
{
    /// <summary>只扫这些类型；为空表示扫全部。</summary>
    public IReadOnlyList<ToolKind> Kinds { get; init; } = [];

    /// <summary>是否做深度扫描（含预设/音源库/模型目录遍历，耗时更长）。</summary>
    public bool Deep { get; init; }

    /// <summary>
    /// 是否允许执行探测命令（如 `tool --version`）。
    /// 默认 false：Platform 不擅自运行本机程序。
    /// </summary>
    public bool AllowProcessProbe { get; init; }

    /// <summary>额外的扫描根目录（用于测试夹具与非常规安装位置）。</summary>
    public IReadOnlyList<string> ExtraRoots { get; init; } = [];

    /// <summary>
    /// 只扫 ExtraRoots，忽略本机标准安装位置与注册表。
    /// 用途：用户把音源库/插件放在自定义盘符时做定向扫描，
    /// 以及验收测试要求"不依赖本机已装了什么"的可复现场景。
    /// </summary>
    public bool RootsOnly { get; init; }

    /// <summary>
    /// 增量扫描（默认 true）：目录自上次扫描后没有变化就跳过，直接复用库里的记录。
    /// 设为 false 强制全量——排查"为什么没发现"时用。
    /// </summary>
    public bool Incremental { get; init; } = true;

    /// <summary>额外指定的音源库根目录（一次性，不落库）。</summary>
    public IReadOnlyList<string> LibraryRoots { get; init; } = [];
}

/// <summary>发现结果汇总（一次扫描的账）。</summary>
public sealed record DiscoverySummary
{
    public required string RunId { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset CompletedAt { get; init; }

    public int TotalFound { get; init; }

    public int Added { get; init; }

    public int Updated { get; init; }

    public int Unchanged { get; init; }

    /// <summary>本次扫描确认已消失的条目数（状态置 Missing，不物理删除）。</summary>
    public int Missing { get; init; }

    /// <summary>身份没变、位置变了的条目数。</summary>
    public int Moved { get; init; }

    /// <summary>此前标为 Missing、本轮又出现的条目数（不算新增）。</summary>
    public int Restored { get; init; }

    /// <summary>本轮是否走了增量路径。</summary>
    public bool Incremental { get; init; }

    /// <summary>因目录签名未变化而跳过的扫描作用域（如 "vst3@C:\...\VST3"）。</summary>
    public IReadOnlyList<string> SkippedScopes { get; init; } = [];

    /// <summary>按类型统计。</summary>
    public IReadOnlyDictionary<string, int> ByKind { get; init; } = new Dictionary<string, int>();

    /// <summary>扫描过程中的非致命错误（某个目录无权限等），必须如实返回。</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public long ElapsedMilliseconds { get; init; }
}

/// <summary>工具查询条件（ListTools）。</summary>
public sealed record ToolQuery
{
    public IReadOnlyList<ToolKind> Kinds { get; init; } = [];

    public IReadOnlyList<ToolState> States { get; init; } = [];

    /// <summary>最低验证等级（含）。</summary>
    public VerificationLevel? MinLevel { get; init; }

    /// <summary>只返回风险不高于该等级的条目。</summary>
    public RiskLevel? MaxRisk { get; init; }

    /// <summary>名称/厂商/路径模糊匹配（不区分大小写）。</summary>
    public string? Text { get; init; }

    public int Limit { get; init; } = 200;

    public int Offset { get; init; }
}

/// <summary>单个工具的验证结果。</summary>
public sealed record ToolVerificationResult
{
    public required string ToolId { get; init; }

    public required string Name { get; init; }

    public VerificationLevel PreviousLevel { get; init; }

    public VerificationLevel Level { get; init; }

    public ToolState State { get; init; }

    /// <summary>本次验证做了什么、得到什么结论。</summary>
    public required string Note { get; init; }

    /// <summary>等级或状态是否发生变化。</summary>
    public bool Changed { get; init; }
}

/// <summary>
/// 能力说明书整体导出（GetToolCatalog）。这是给 Library / Sound Designer
/// 一次性拉走用的文档，带 schema 版本，可以被缓存。
/// </summary>
public sealed record ToolCatalogDocument
{
    public required string SchemaVersion { get; init; }

    public required DateTimeOffset GeneratedAt { get; init; }

    public required string HostVersion { get; init; }

    public required string ProtocolVersion { get; init; }

    public required string MachineName { get; init; }

    /// <summary>本次导出包含的工具数。</summary>
    public required int ToolCount { get; init; }

    public IReadOnlyList<ToolRecord> Tools { get; init; } = [];

    /// <summary>导出时的能力统计（按类型 / 按验证等级）。</summary>
    public IReadOnlyDictionary<string, int> Statistics { get; init; } = new Dictionary<string, int>();

    /// <summary>本次导出已知的缺口说明（不掩盖未验证项）。</summary>
    public IReadOnlyList<string> Caveats { get; init; } = [];
}

// ---------------- 音源库根目录 ----------------

/// <summary>
/// 音源库根目录。用户加的、或自动探测出来的。
/// 一个根下面是若干库（或素材目录）；Platform 只认库，不索引里面的每一条声音。
/// </summary>
public sealed record LibraryRoot
{
    /// <summary>规范化绝对路径。</summary>
    public required string Path { get; init; }

    public string? Label { get; init; }

    /// <summary>来源：user（用户添加）/ auto（自动探测）。</summary>
    public required string Source { get; init; }

    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>最近一次扫描时是否可访问（外接盘没插时为 false，不删记录）。</summary>
    public bool IsAvailable { get; init; } = true;

    /// <summary>最近一次扫描发现的库/素材目录数量。</summary>
    public int DiscoveredCount { get; init; }
}

// ---------------- 扫描历史 ----------------

/// <summary>一次扫描里发生了什么变化。</summary>
public enum ScanChangeKind
{
    /// <summary>发现新工具。</summary>
    Added = 0,

    /// <summary>已知工具的版本/厂商/能力发生变化。</summary>
    Updated = 1,

    /// <summary>工具还在，但位置变了。</summary>
    Moved = 2,

    /// <summary>此前见过，本轮所有位置都不在。</summary>
    Missing = 3,

    /// <summary>此前标为 Missing，本轮又出现了。</summary>
    Restored = 4,
}

/// <summary>单条变化记录。</summary>
public sealed record ScanChange
{
    public required string RunId { get; init; }

    public required string ToolId { get; init; }

    public required string ToolName { get; init; }

    public required ScanChangeKind Kind { get; init; }

    public required DateTimeOffset At { get; init; }

    /// <summary>变化细节（旧版本→新版本、旧路径→新路径）。</summary>
    public string? Detail { get; init; }
}

/// <summary>一次扫描的概要（用于"最近几次扫描发生了什么"）。</summary>
public sealed record ScanRunInfo
{
    public required string RunId { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset CompletedAt { get; init; }

    public int TotalFound { get; init; }

    public int Added { get; init; }

    public int Updated { get; init; }

    public int Unchanged { get; init; }

    public int Missing { get; init; }

    public int Moved { get; init; }

    public bool Incremental { get; init; }

    /// <summary>因目录未变化而跳过的扫描作用域（scanner@root）。</summary>
    public IReadOnlyList<string> SkippedScopes { get; init; } = [];

    public long ElapsedMilliseconds { get; init; }

    public IReadOnlyList<ScanChange> Changes { get; init; } = [];
}

// ---------------- 插件探测上报（Audio Bus 协作） ----------------

/// <summary>插件加载结果。</summary>
public enum PluginLoadOutcome
{
    /// <summary>没试过。</summary>
    NotAttempted = 0,

    /// <summary>宿主成功实例化。</summary>
    Loaded = 1,

    /// <summary>宿主拒绝或加载失败。</summary>
    Failed = 2,

    /// <summary>加载时把宿主带崩了（这一类必须记住，别再试）。</summary>
    CrashedHost = 3,
}

/// <summary>
/// 插件探测结果上报。
///
/// 为什么由 Audio Bus 报、而不是 Platform 自己测：
/// Audio Bus 已经有隔离的插件子进程（插件崩了只死子进程）。
/// Platform 若在自己进程里 LoadLibrary + GetPluginFactory，一个坏插件就能把 Host 带走，
/// 而且 Platform 不该承载实时音频线程。所以：谁有能力安全测，谁来测，Platform 只记账。
/// </summary>
public sealed record PluginProbeReport
{
    /// <summary>上报方应用 ID，如 "wen.audio-bus"。</summary>
    public required string ReportedBy { get; init; }

    /// <summary>对应说明书里的 toolId（优先）；没有则用 Cid 匹配。</summary>
    public string? ToolId { get; init; }

    /// <summary>VST3 类 ID（没有 toolId 时用它匹配）。</summary>
    public string? Cid { get; init; }

    /// <summary>插件名（仅用于日志与人工核对）。</summary>
    public string? Name { get; init; }

    public required PluginLoadOutcome Load { get; init; }

    /// <summary>参数是否可枚举；null = 未测。</summary>
    public bool? ParametersReadable { get; init; }

    /// <summary>参数是否可写回；null = 未测。</summary>
    public bool? ParametersWritable { get; init; }

    /// <summary>是否能接收音频并输出处理结果；null = 未测。</summary>
    public bool? AudioProcessed { get; init; }

    /// <summary>是否能被自动化驱动（参数化控制并确认结果）；null = 未测。</summary>
    public bool? AutomationVerified { get; init; }

    /// <summary>实测备注（崩溃原因、失败码、耗时）。</summary>
    public string? Notes { get; init; }

    /// <summary>上报时间。</summary>
    public DateTimeOffset ReportedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>一次探测上报的处理结果。</summary>
public sealed record PluginProbeApplyResult
{
    public required bool Matched { get; init; }

    public string? ToolId { get; init; }

    public VerificationLevel PreviousLevel { get; init; }

    public VerificationLevel Level { get; init; }

    /// <summary>被提升的能力 ID 列表。</summary>
    public IReadOnlyList<string> RaisedCapabilities { get; init; } = [];

    public required string Note { get; init; }
}
