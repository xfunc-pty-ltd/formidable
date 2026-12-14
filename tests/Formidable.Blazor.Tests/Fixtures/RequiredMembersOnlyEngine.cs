using Microsoft.AspNetCore.Components.Forms;

namespace Formidable.Blazor.Tests.Fixtures;

/// <summary>
/// An engine written before any member with a default body existed: it forwards every member
/// the interface requires to a real engine and implements none of the defaulted ones
/// (<see cref="IFormidableEngine.IsSubmitting"/>, <see cref="IFormidableEngine.Forget"/>,
/// <see cref="IFormidableEngine.MarkServerRequest"/>, <see cref="IFormidableEngine.IsCurrent"/> and
/// the marked <c>ApplyServerIssues</c>). A test that pins a default body calls that member
/// through this type, so the type must never implement one: it would take the call in place of
/// the default and the pin would pass whatever the default did.
/// </summary>
/// <param name="inner">The real engine the required members forward to.</param>
internal sealed class RequiredMembersOnlyEngine(IFormidableEngine inner) : IFormidableEngine
{
    public EditContext EditContext => inner.EditContext;

    public FieldRegistry Registry => inner.Registry;

    public FormidableOptions Options => inner.Options;

    public bool IsValidating => inner.IsValidating;

    public bool HasSubmitted => inner.HasSubmitted;

    public bool IsFormValid => inner.IsFormValid;

    public event EventHandler<FormidableStateChangedEventArgs>? StateChanged
    {
        add => inner.StateChanged += value;
        remove => inner.StateChanged -= value;
    }

    public event EventHandler<FormidableValidationFaultedEventArgs>? ValidationFaulted
    {
        add => inner.ValidationFaulted += value;
        remove => inner.ValidationFaulted -= value;
    }

    public FieldState GetFieldState(FieldIdentifier field) => inner.GetFieldState(field);

    public FieldRequirement GetFieldRequirement(FieldIdentifier field) => inner.GetFieldRequirement(field);

    public IReadOnlyList<ValidationIssue> GetIssues(FieldIdentifier field) => inner.GetIssues(field);

    public IReadOnlyList<VisibleIssue> GetVisibleIssues() => inner.GetVisibleIssues();

    public void MarkTouched(FieldIdentifier field) => inner.MarkTouched(field);

    public Task<SubmitOutcome> ValidateForSubmitAsync(CancellationToken cancellationToken = default) =>
        inner.ValidateForSubmitAsync(cancellationToken);

    public Task DiscloseLoadedValuesAsync(CancellationToken cancellationToken = default) =>
        inner.DiscloseLoadedValuesAsync(cancellationToken);

    public void ApplyServerIssues(IEnumerable<ValidationIssue> issues) => inner.ApplyServerIssues(issues);
}
