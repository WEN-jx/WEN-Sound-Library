namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// app_settings 里与 AI 相关的键（V10）。集中定义，避免字符串散落在各处的拼写错误。
/// </summary>
public static class AiSettingKeys
{
    /// <summary>当前使用的分类模型 id（见 <c>AiModelCatalog</c>）。</summary>
    public const string Model = "ai.model";
}
