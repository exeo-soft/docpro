namespace DocPro.Publishing.OmekaS;

/// <summary>Read fresh from <c>InstanceSetting</c> on every call rather than cached — this is diagnostic/low-frequency code, not a hot path.</summary>
/// <param name="PublishAsPublic">
/// <c>o:is_public</c> on every published item. Only the real publish/update paths honour it — the
/// connection probe and the dry-run test push stay private, since they are deleted a moment later
/// and should never be visible on the public site in between.
/// </param>
public sealed record OmekaConnectionSettings(string BaseUrl, string KeyIdentity, string KeyCredential, bool PublishAsPublic = true);
