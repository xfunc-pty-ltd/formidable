using Microsoft.Playwright;
using static Formidable.Sample.E2E.SamplePage;
using static Microsoft.Playwright.Assertions;

namespace Formidable.Sample.E2E;

/// <summary>
/// The page's two disclosure mechanisms and the defensive gate in one pass: a UI-collapsed
/// section's unconditional rule is suppressed until the section renders, the accommodation
/// cascade's own <c>When</c> keeps its rules from ever producing a suppressed issue in the first
/// place, and a submit whose ONLY failure sits in the collapsed section — disclosed nowhere —
/// blocks with the model-level gate that focuses the form itself. Revealing the section is
/// registration, not disclosure: the next submit is what shows the error, and the field stays
/// watched from there until the form passes or resets — its summary entry outlives even the
/// section collapsing again.
/// </summary>
[Collection("e2e")]
public sealed class DisclosureJourney(SampleAppFixture app)
{
    private const string DestinationRequired = "Destination is required";
    private const string TravelerNameRequired = "Traveler name is required";
    private const string HiddenIssueGate =
        "The form cannot be submitted because information that is not currently displayed is invalid.";
    private const string CityRequired = "Choose a city";
    private const string SuburbRequired = "Choose a suburb";

    [E2EFact]
    public async Task Suppression_reveal_and_the_defensive_gate()
    {
        await using var session = await app.NewPageAsync("/disclosure");
        var page = session.Page;

        // Rendered fields disclose; the collapsed traveler section's issue is suppressed.
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit", Exact = true }).ClickAsync();
        await Expect(Summary(page)).ToContainTextAsync("Destination is required");
        await Expect(Summary(page)).ToContainTextAsync("Answer the accommodation question");
        await Expect(Summary(page)).Not.ToContainTextAsync(TravelerNameRequired);

        // The NotifyChanged-wired controls run passes without a submit: answering the
        // accommodation question updates its message in place. The "Yes" radio is the one
        // element the fieldset gives an id, so it is addressed the same way a wrapped input is.
        await Field(page, "needsaccommodation").CheckAsync();
        await Expect(MessagesFor(page, "needsaccommodation")).ToHaveCountAsync(0);

        // Real-typed path: fill the other visible fields validly while the traveler section
        // stays collapsed, so its (still-empty) rule is the only failure left — suppressed, and
        // revealed by no submit so far, which leaves the blocked submit with nothing on screen
        // to explain itself. That is what the defensive gate stands in for: not an error never
        // shown in the form's life, but one no field on screen shows. An error a submit has
        // disclosed holds its own entry until the answer comes clean, and a submit that goes
        // through clears what earlier submits revealed, so either route can stage the gate
        // again.
        await TypeAsync(Field(page, "destination"), "Paris");
        await TabAsync(page);
        await Field(page, "accommodationtype").SelectOptionAsync("Hotel");
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit", Exact = true }).ClickAsync();
        await SummaryEntry(page, HiddenIssueGate).ClickAsync();
        // The page holds three forms, and each carries the model-level id shape, so the bare
        // tail-match is ambiguous under strict mode. The gate entry that was clicked belongs to
        // the form that renders the summary, so that is the form whose focus is asserted.
        await Expect(page.Locator("form[id$='-form']")
            .Filter(new() { Has = page.Locator(".formidable-summary") })).ToBeFocusedAsync();

        // Revealing the section is registration, not disclosure: the field renders with no
        // message, and the gate still stands. Rendering engages nothing, so the live channel has
        // no verdict of its own to put on the field, and the submit channel waits for the next
        // submit. The field's own visibility is awaited first, because a message list counts zero
        // for a field that has not rendered at all: without that anchor the count below would
        // pass against the DOM as it stood before the click, and a regression that disclosed on
        // registration would leave it green.
        await page.GetByRole(AriaRole.Button, new() { Name = "Show traveler details", Exact = true }).ClickAsync();
        await Expect(Field(page, "travelername")).ToBeVisibleAsync();
        await Expect(MessagesFor(page, "travelername")).ToHaveCountAsync(0);
        await Expect(SummaryEntry(page, HiddenIssueGate)).ToBeVisibleAsync();

        // That submit: the error lands inline and in the summary, and the gate gives way to
        // it — there is a disclosed error to explain the block now.
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit", Exact = true }).ClickAsync();
        await Expect(MessagesFor(page, "travelername")).ToHaveTextAsync([TravelerNameRequired]);
        await Expect(SummaryEntry(page, TravelerNameRequired)).ToBeVisibleAsync();
        await Expect(SummaryEntry(page, HiddenIssueGate)).ToHaveCountAsync(0);

        // Once shown, watched: collapsing the section takes the inline message with the
        // markup, but the summary keeps the entry, and another submit keeps it listed. A field a
        // submit has disclosed stays watched until the form passes or resets. Same property
        // FormidableEngineViewTests.A_field_revealed_at_an_earlier_submit_still_counts_disclosed_after_leaving_the_page
        // pins at the engine level. On their own the two persistence asserts would hold
        // against the pre-submit DOM just as well, so the submit is given a flip only its own
        // landing can produce: switching the accommodation type to Accessible first renders
        // the special-requirements field, empty and quiet (nothing has engaged it), and that
        // submit is what discloses its error. The asserts wait behind it and therefore read
        // the pass's own answer. The gate stays away because that error is on screen: the
        // traveler name's error alone, off screen, would bring the gate's entry in beside its own.
        await page.GetByRole(AriaRole.Button, new() { Name = "Hide traveler details", Exact = true }).ClickAsync();
        await Expect(MessagesFor(page, "travelername")).ToHaveCountAsync(0);
        await Expect(SummaryEntry(page, TravelerNameRequired)).ToBeVisibleAsync();
        await Field(page, "accommodationtype").SelectOptionAsync("Accessible");
        await Expect(MessagesFor(page, "specialrequirements")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit", Exact = true }).ClickAsync();
        await Expect(MessagesFor(page, "specialrequirements"))
            .ToHaveTextAsync(["Describe the special requirements"]);
        await Expect(SummaryEntry(page, TravelerNameRequired)).ToBeVisibleAsync();
        await Expect(SummaryEntry(page, HiddenIssueGate)).ToHaveCountAsync(0);
    }

    /// <summary>
    /// The page's required marks, and the one placement the rest of the corpus never shows: the
    /// accommodation question's mark renders in the group's <c>&lt;legend&gt;</c> rather than in
    /// either option's <c>&lt;label&gt;</c>, with the accessible half on the radios instead of on
    /// the glyph. The cascade's own fields are demanded only under a condition, which inspection
    /// cannot judge without a model, so revealing them adds no mark at all.
    /// </summary>
    [E2EFact]
    public async Task The_required_mark_sits_in_the_radio_groups_legend()
    {
        await using var session = await app.NewPageAsync("/disclosure");
        var page = session.Page;

        // The marks counted are the first form's, the one that renders the summary: the
        // summary-less variant renders no fields on load, and the third form's City and Suburb
        // each carry a mark of their own.
        var form = page.Locator("form").Filter(new() { Has = page.Locator(".formidable-summary") });
        var marks = form.Locator("span.formidable-required");
        var legendMark = form.Locator("legend span.formidable-required");

        // Destination's mark, inside its label, and the accommodation question's, which is the
        // one in a legend.
        await Expect(marks).ToHaveCountAsync(2);
        await Expect(legendMark).ToHaveTextAsync("*");
        await Expect(legendMark).ToHaveAttributeAsync("aria-hidden", "true");

        // The glyph announces nothing, so the fact rides the radios the way the kit's own inputs
        // carry it. "Yes" is the radio the fieldset gives the field's id to.
        await Expect(Field(page, "needsaccommodation")).ToHaveAttributeAsync("aria-required", "true");

        // A UI-gated field's mark arrives with the field: the rule behind it is unconditional.
        await page.GetByRole(AriaRole.Button, new() { Name = "Show traveler details", Exact = true }).ClickAsync();
        await Expect(Field(page, "travelername")).ToBeVisibleAsync();
        await Expect(marks).ToHaveCountAsync(3);

        // The two cascade fields carry conditional presence rules, so neither earns one however
        // plainly the condition holds on screen.
        await Field(page, "needsaccommodation").CheckAsync();
        await Expect(Field(page, "accommodationtype")).ToBeVisibleAsync();
        await Field(page, "accommodationtype").SelectOptionAsync("Accessible");
        await Expect(Field(page, "specialrequirements")).ToBeVisibleAsync();
        await Expect(marks).ToHaveCountAsync(3);
    }

    /// <summary>
    /// The page's summary-less variant: the gate's model-level explanation reaches the screen
    /// through <c>FormidableModelMessage</c>'s persistent list, and gives way once an inline
    /// error is on screen to explain the block instead. A later submit with those fields hidden
    /// brings it back, and showing them again takes it away. The list is addressed by the model-level
    /// id convention (the form id plus <c>-messages</c>); only the variant renders one, so the
    /// tail-match is unambiguous even though the page holds three forms. The variant's own
    /// options set <c>InlineMessageLive</c>, since the list is the only surface the gate has on a
    /// form with no summary — the persistent element itself must announce, not merely display.
    /// </summary>
    [E2EFact]
    public async Task The_gate_shows_through_the_model_message_on_the_summaryless_form()
    {
        await using var session = await app.NewPageAsync("/disclosure");
        var page = session.Page;
        var variant = page.Locator("#inline-only-variant");
        var modelMessageList = variant.Locator("ul[id$='-form-messages']");
        var modelMessages = modelMessageList.Locator(".formidable-message");

        // The persistent list carries its live region from first render, whether or not it has
        // anything to say yet — the shape a live region needs, per InlineMessageLive's contract.
        await Expect(modelMessageList).ToHaveAttributeAsync("aria-live", "polite");

        // Trip details collapsed: every failing field is hidden, so a blocked submit has nothing
        // inline to disclose and the gate's explanation lands in the form-level list.
        await Expect(modelMessages).ToHaveCountAsync(0);
        await variant.GetByRole(AriaRole.Button, new() { Name = "Request trip", Exact = true }).ClickAsync();
        await Expect(modelMessages).ToHaveTextAsync([HiddenIssueGate]);

        // Reveal the section and submit again: the inline errors take over, and the derived gate
        // dissolves — an error the visitor can see now explains the block.
        await variant.GetByRole(AriaRole.Button, new() { Name = "Show trip details", Exact = true }).ClickAsync();
        await Expect(Field(variant, "travelername")).ToBeVisibleAsync();
        await variant.GetByRole(AriaRole.Button, new() { Name = "Request trip", Exact = true }).ClickAsync();
        await Expect(MessagesFor(variant, "travelername")).ToHaveTextAsync([TravelerNameRequired]);
        await Expect(modelMessages).ToHaveCountAsync(0);

        // Hide the section and submit once more. The fields whose errors that submit showed are
        // off screen, and this form has no summary to keep listing them, so the gate's
        // explanation is back in the form-level list. The list is still empty after the hide,
        // because the last submit showed an error on a visible field and so raised no gate for
        // the hide to bring back; the assert after the click reads the submit's own answer.
        // Mutation that must break the empty-list assert: force the arming to
        // `_gateArmed = true`, and the hide alone brings the gate into the list.
        await variant.GetByRole(AriaRole.Button, new() { Name = "Hide trip details", Exact = true }).ClickAsync();
        await Expect(Field(variant, "travelername")).ToHaveCountAsync(0);
        await Expect(modelMessages).ToHaveCountAsync(0);
        await variant.GetByRole(AriaRole.Button, new() { Name = "Request trip", Exact = true }).ClickAsync();
        await Expect(modelMessages).ToHaveTextAsync([HiddenIssueGate]);

        // Show the section with no submit: the fields bring their messages back, and the gate
        // gives way to them.
        await variant.GetByRole(AriaRole.Button, new() { Name = "Show trip details", Exact = true }).ClickAsync();
        await Expect(MessagesFor(variant, "travelername")).ToHaveTextAsync([TravelerNameRequired]);
        await Expect(modelMessages).ToHaveCountAsync(0);
    }

    /// <summary>
    /// The note under the first form ("Use the Submit button rather than pressing Enter") is
    /// true because of the form's shape: no submit button and, on load, exactly one text box
    /// (Destination), which is the one case where a browser submits a buttonless form on Enter.
    /// The submit runs the client's own pipeline, so the empty destination is disclosed. The
    /// /server page is the other half of the rule: two text boxes, and Enter does nothing.
    /// </summary>
    [E2EFact]
    public async Task Enter_in_the_only_text_box_submits_the_form_implicitly()
    {
        await using var session = await app.NewPageAsync("/disclosure");
        var page = session.Page;

        await Field(page, "destination").First.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await Expect(MessagesFor(page, "destination")).ToHaveTextAsync([DestinationRequired]);
    }

    /// <summary>
    /// The page's third form: a field the page empties in code because the field it depends on
    /// changed. A suburb belongs to one city, so every change of city empties Suburb and the page
    /// calls the form's <c>Forget</c> for it. Suburb then reads as a field nobody has answered:
    /// empty, no message and no state class, both when a blocked submit had shown its message and
    /// when the person had picked a suburb since. The next submit checks it as it stands, is
    /// blocked by it and shows its message again. Mutation that must break it: the page empties
    /// Suburb and leaves out the <c>Forget</c> call, so the submit's "Choose a suburb" stays
    /// through the first pick of a city.
    /// </summary>
    [E2EFact]
    public async Task A_field_the_page_empties_stays_silent_until_the_next_submit()
    {
        await using var session = await app.NewPageAsync("/disclosure");
        var page = session.Page;
        var variant = page.Locator("#emptied-field-variant");
        var city = Field(variant, "city");
        var suburb = Field(variant, "suburb");
        var bookStay = variant.GetByRole(AriaRole.Button, new() { Name = "Book stay", Exact = true });
        var status = variant.Locator("p[role='status']");

        // A blocked submit shows both messages, so Suburb is a field a submit has shown: one this
        // page otherwise keeps showing until a submit goes through.
        await bookStay.ClickAsync();
        await Expect(MessagesFor(variant, "city")).ToHaveTextAsync([CityRequired]);
        await Expect(MessagesFor(variant, "suburb")).ToHaveTextAsync([SuburbRequired]);
        await Expect(suburb).ToHaveClassAsync(StateClass("invalid"));

        // The first city forgets Suburb: the message that submit showed goes, though the box is
        // as empty as it was.
        await city.SelectOptionAsync("Adelaide");
        await Expect(MessagesFor(variant, "city")).ToHaveCountAsync(0);
        await Expect(MessagesFor(variant, "suburb")).ToHaveCountAsync(0);
        await Expect(suburb).Not.ToHaveClassAsync(StateClass("invalid"));
        await Expect(suburb).ToHaveValueAsync(string.Empty);

        // The person picks a suburb, which answers it again.
        await suburb.SelectOptionAsync("Glenelg");
        await Expect(suburb).ToHaveClassAsync(StateClass("valid"));

        // A new city empties Suburb in code. The valid class going is the anchor the asserts after
        // it wait behind: without the forget, Suburb keeps that class until the check the city's
        // change starts has answered, and that answer brings the invalid class and the message
        // with it, so the asserts below read it.
        await city.SelectOptionAsync("Melbourne");
        await Expect(suburb).Not.ToHaveClassAsync(StateClass("valid"));
        await Expect(suburb).ToHaveValueAsync(string.Empty);

        // A submit has answered on this form, so the city's change is also followed by a re-check
        // of the whole form, RefreshDebounce (300 ms, which the page leaves unset) after it. The
        // absences below pass on their first evaluation, so the wait is what puts them behind
        // that re-check: a message it brought back for Suburb would be read here, where without
        // the wait the next click, a submit, would cover it. The same settle the server journey
        // takes for its own absences, sized at twice the re-check's wait.
        await page.WaitForTimeoutAsync(600);
        await Expect(MessagesFor(variant, "suburb")).ToHaveCountAsync(0);
        await Expect(suburb).Not.ToHaveClassAsync(AnyStateClass);

        // Suburb is silent but still required: the mark and aria-required come from the rule,
        // which still demands a suburb.
        await Expect(variant.Locator("span.formidable-required")).ToHaveCountAsync(2);
        await Expect(suburb).ToHaveAttributeAsync("aria-required", "true");
        await Expect(city).ToHaveClassAsync(StateClass("valid"));

        // The next submit checks Suburb as it stands: blocked by it, its message back.
        await bookStay.ClickAsync();
        await Expect(MessagesFor(variant, "suburb")).ToHaveTextAsync([SuburbRequired]);
        await Expect(suburb).ToHaveClassAsync(StateClass("invalid"));

        // A suburb of the new city answers it, and the stay goes through.
        await suburb.SelectOptionAsync("Fitzroy");
        await Expect(MessagesFor(variant, "suburb")).ToHaveCountAsync(0);
        await bookStay.ClickAsync();
        await Expect(status).ToHaveTextAsync("Submitted: the stay checks out.");

        // Another city empties Suburb again, and the submit that follows is refused, so the line
        // that said the stay went through goes.
        await city.SelectOptionAsync("Adelaide");
        await bookStay.ClickAsync();
        await Expect(MessagesFor(variant, "suburb")).ToHaveTextAsync([SuburbRequired]);
        await Expect(status).ToHaveTextAsync(string.Empty);
    }
}
