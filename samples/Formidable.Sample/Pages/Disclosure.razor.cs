using Formidable.Blazor;
using Formidable.Sample.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace Formidable.Sample.Pages;

public partial class Disclosure
{
    // Each city's suburbs, in the order the two lists show them.
    private static readonly OrderedDictionary<string, string[]> SuburbsByCity = new()
    {
        ["Adelaide"] = ["Glenelg", "North Adelaide", "Norwood"],
        ["Melbourne"] = ["Fitzroy", "Southbank", "St Kilda"],
        ["Sydney"] = ["Bondi", "Newtown", "Surry Hills"],
    };

    private readonly TravelRequest _request = new();
    private readonly TravelRequest _inlineRequest = new();
    private readonly TripStay _stay = new();
    private FormidableForm<TripStay>? _stayForm;
    private string _stayStatus = string.Empty;
    private readonly List<string> _suppressed = [];
    // The inline-only form's own options: it has no summary, and it demonstrates InlineMessageLive
    // there. A separate instance from _options, built here rather than in OnInitialized, so it
    // neither shares the first form's SuppressedIssueDiagnostic (which would mix the two forms'
    // suppressed issues into one list) nor forces a re-splice of OnInitialized's own body for a
    // setting that has nothing to do with it.
    private readonly FormidableOptions _inlineOptions = new() { InlineMessageLive = "polite" };
    private FormidableOptions? _options;
    private FormidableForm<TravelRequest>? _form;
    private bool _showDetails;
    private bool _showInlineSection;
    private string _status = string.Empty;
    private string _inlineStatus = string.Empty;

    protected override void OnInitialized()
    {
        _options = new FormidableOptions
        {
            SuppressedIssueDiagnostic = issue =>
            {
                _suppressed.Add($"{issue.Path}: {issue.Message}");
                _ = InvokeAsync(StateHasChanged);
            }
        };
    }

    private void SetNeeds(bool value, FormidableFieldContext field)
    {
        _request.NeedsAccommodation = value;
        field.NotifyChanged();
    }

    private void SetInlineNeeds(bool value, FormidableFieldContext field)
    {
        _inlineRequest.NeedsAccommodation = value;
        field.NotifyChanged();
    }

    private void OnTypeChanged(ChangeEventArgs args, FormidableFieldContext field)
    {
        _request.AccommodationType = args.Value?.ToString() ?? string.Empty;
        field.NotifyChanged();
    }

    private async Task Submit()
    {
        _suppressed.Clear();
        _status = string.Empty;
        await _form!.SubmitAsync();
    }

    private void HandleValid() => _status = "Submitted — every disclosed rule passed.";

    private void HandleInlineValid() => _inlineStatus = "Submitted — the trip details check out.";

    // A label that wraps a select takes every option's text into its own, so each label here
    // names its select by the id the select renders for itself.
    private string CityId => FormidableFieldId.For(_stay, s => s.City);

    private string SuburbId => FormidableFieldId.For(_stay, s => s.Suburb);

    private string[] SuburbsOfCity => SuburbsByCity.TryGetValue(_stay.City, out var suburbs) ? suburbs : [];

    // City's select runs this once the model holds the new city. A suburb belongs to one city, so
    // the one picked for the old city is emptied. Writing a value tells the form nothing, and
    // Forget writes none, so the page does both. Forget makes the form treat Suburb as a field
    // nobody has answered: no message and no colour until the person picks a suburb, or a submit
    // checks it. A submit is still blocked while it is empty.
    private void ForgetSuburb()
    {
        _stay.Suburb = string.Empty;
        _stayForm!.Forget(FieldIdentifier.Create(() => _stay.Suburb));
    }

    private void HandleStayValid() => _stayStatus = "Submitted: the stay checks out.";

    // A refused submit takes the line down, so it does not stand beside that submit's messages.
    private void ClearStayStatus() => _stayStatus = string.Empty;
}
