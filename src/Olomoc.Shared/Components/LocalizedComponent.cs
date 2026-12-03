using Microsoft.AspNetCore.Components;

namespace Olomoc.Components;

/// <summary>
/// A component shown again when the language changes, without a subscription of its own: the site's
/// layout cascades the current language (MainLayout), a change reaches every component built on this.
/// </summary>
public abstract class LocalizedComponent : ComponentBase
{
    [CascadingParameter(Name = CascadeName)] protected string? Language { get; set; }

    /// <summary>Name of the cascading value (the current language's code).</summary>
    public const string CascadeName = "Language";
}
