namespace DocPro.Publishing;

/// <summary>
/// One item set the publishing target already has, offered to the admin as a Category or
/// SubCategory to link against (PLAN.md §6.5). Discovery only — DocPro reads these, it does not
/// create them, so <see cref="ExternalId"/> always refers to something that exists in the target.
/// </summary>
/// <remarks>
/// There is deliberately no parent here. Omeka's item sets are flat — the representation exposes
/// only the items it contains, with no set-to-set relationship — so the Category → SubCategory
/// hierarchy lives in DocPro and both levels link to an ordinary item set.
/// </remarks>
public sealed record PublishingItemSetOption(string ExternalId, string Name);
