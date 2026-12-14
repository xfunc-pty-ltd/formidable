namespace Formidable.Blazor;

/// <summary>Which engaged fields' live messages show: every engaged field, or only those on screen. The policy behind <see cref="FormidableOptions.LiveDisclosure"/>.</summary>
/// <remarks>
/// Under either policy, a field a component renders with <c>WaitForSubmit</c> shows no live
/// message until a submit or server reply answers.
/// </remarks>
public enum LiveIssueDisclosure
{
    /// <summary>An engaged field's live messages show on every surface, rendered or not, until the field leaves the page or <see cref="IFormidableEngine.Forget"/> names it, unless a component renders it with <c>WaitForSubmit</c>. The default.</summary>
    Engaged,

    /// <summary>An engaged field's live messages show only where the field is rendered or <see cref="FormidableOptions.DisclosureOverride"/> answers yes, on every surface alike.</summary>
    /// <remarks>
    /// A field that leaves the page stops being engaged, so rendering it again shows nothing
    /// until a committed change or a load engages it again. The exception is a field showing an
    /// issue <see cref="FormidableOptions.DisclosureOverride"/> answers yes for, which keeps that
    /// message while the issue's path still names the field. For a summary that lists less
    /// without hiding anything, use <c>FormidableSummary</c>'s <c>Show</c> filter instead.
    /// </remarks>
    EngagedAndVisible,
}
