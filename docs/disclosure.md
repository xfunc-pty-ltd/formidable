# Progressive disclosure

**You should already know:** that a submit runs both buckets of rules (draft and submit), and that
a field nobody has changed stays quiet until you submit
([Draft and submit rules](tutorial/2-draft-and-submit.md)). [Profiles](profiles.md) has how a
`ValidationProfile` picks which rules run at which moment.

Hiding a field looks simple until its validation rule keeps running. Gate a shipping address behind
"ship to a different address," gate step two behind step one passing, and the rule underneath never
blinks. It still runs, still fails, against a field that isn't on screen. Show that failure anyway
and the user hits a dead end with no field to fix. Suppress it by hand, per form, and you're one
missed `@if` away from a submit button that quietly does nothing.

Formidable exists because that failure needs an audience-aware home, not a per-form workaround. Two
channels carry a message to the screen, and they play by different rules. As you edit, a message
shows at a field you have changed (an engaged field), and a field nobody has changed stays quiet.

At submit, an issue surfaces when something says it has an audience. That is markup that renders its
field, an earlier submit or server reply that showed the field (the form then watches it, unless
your page forgets it), or an explicit override. A submit that can show nothing says so out loud,
with a message of the form's own called the defensive gate.

Here is one failing rule, from the moment it fails to the moment the user reads it:

```mermaid
flowchart TD
    A["A rule fails"] --> B{"What carried it?"}
    B -- "a committed edit" --> L["The live channel"]
    B -- "a pressed Submit" --> S["The submit channel"]
    B -- "a server reply" --> V["Server issues"]
    L --> E{"Is the field engaged?"}
    E -- "no" --> QUIET["Nothing shows yet"]
    E -- "yes" --> SHOW["The message shows at the field"]
    S --> R{"Is the field on screen?"}
    R -- "yes" --> SHOW
    R -- "nothing on screen could show it" --> G["The defensive gate explains the block"]
    V --> R
    %% An invisible link holds the live branch left of the submit branch, which keeps the
    %% columns in the order the prose introduces them.
    L ~~~ R
```

The questions below take that picture one branch at a time, each starting with what you see; the
sections after them are the page's own components.

## Why isn't my message showing yet?

Because nothing has changed the field yet. Short of a submit or a server reply, a message shows
only at a field you have engaged, and engagement is a committed value change: typing something, or
clearing something that was there. Focusing a field and tabbing back out is not a change, so a
field you only visited says nothing, however loudly its rule fails underneath. A message for a
field the visitor was only passing through is how people learn to stop reading a form's messages
at all.

The knob is `LiveProfile` (`null` by default, meaning the submit profile). Engagement is why a
submit rule can run as you type without a fresh page nagging about fields nobody has reached, and
why a new collection row stays silent while its rule already fails it. Narrowing `LiveProfile` is
the blunter lever, for rules too expensive to run per change rather than for rules merely strict
([the narrowing recipe](recipes.md#i-want-to-narrow-what-the-live-channel-validates)).

A field is engaged the moment a field-changed notification names it: a kit input committing a
value (in every `UpdateOn` mode, `OnBlur` included, since only a commit ever notifies), a native
input's own change, or an explicit `FormidableFieldContext.NotifyChanged()`. A page that fills the
model itself, from a saved draft or a record opened for editing, engages those fields with
[`IFormidableEngine.DiscloseLoadedValuesAsync()`](engine-reference.md#iformidableengine), since
writing model properties notifies nothing.

Loaded values are engaged rather than merely marked touched so that a bad saved value can speak.
Touched alone would paint the good ones green and leave the wrong one silent among them, and
silence in a row of green reads as "not filled in yet".

An engaged field's message shows on every surface, its own message component and
`FormidableSummary` alike, and its errors reach what a native `ValidationMessage` renders, whether
or not anything renders the field. That is deliberate. A form of plain `InputBase` inputs has no
component that registers its fields (tells the form they are on screen), and its live errors still
have to reach Blazor's own components.

To narrow live messages for the whole form, set [`LiveDisclosure`](options.md#livedisclosure)
(`Engaged` by default) to `EngagedAndVisible`. A live message then shows, on every surface at once,
only where something renders its field or `DisclosureOverride` answers `true` for it.

One field can be held back instead: with `WaitForSubmit="true"` on a component that renders it,
that field's messages stay off every surface until a submit or server reply has answered, while its
rules still run. Every other field keeps answering live.
[The timing recipe](recipes.md#i-want-to-validate-while-typing-on-blur-or-only-at-submit) has what
a held field still shows and what ends the hold.

An edit anywhere answers every engaged field, so a message can clear, or appear, because of an
edit to a *different* field, which keeps a cross-field rule current between submits.

Engagement ends when the field leaves the page. Its message goes with the next change to which
fields are on screen, and one committed change to the field brings it back. A field nothing has
ever rendered has not left, so churn elsewhere on the page never takes its message away. Under the
default `LiveDisclosure`, a field leaving is all that rendering decides on this channel, apart from
the hold `WaitForSubmit` puts on a field.

`EngagedAndVisible` adds one exception: a live message
[the override](#disclosureoverride-the-escape-hatch) answers `true` for can stay after its field
leaves the page ([how long it stays](#how-long-does-the-override-keep-a-live-message)).

Engagement also ends when your page calls `Forget` for the field, and its message goes at once,
under either policy ([below](#why-is-it-still-showing-and-when-does-it-clear)).

Why: [how the engine works: the live view](how-the-engine-works.md#the-live-view).

## Why did it appear when I pressed Submit?

Because Submit is the disclosure event. At submit, which errors show is decided by what is on
screen at that moment: a field's error reaches the screen if something is rendering that field,
and goes on showing until the answer comes clean. A clean answer is one with no error in it.

A field behind an unsatisfied `@if`, one no earlier submit or server reply has shown, has nothing
rendering it, so its error reaches no message component, no summary and no native
`ValidationMessage`. It still blocks the submit; it is suppressed instead, and
[`SuppressedIssueDiagnostic`](options.md#suppressedissuediagnostic) is invoked once per suppressed
*error* so you can observe it outside the UI.

The components that count as rendering a field are `FormidableInputText` and the other
`FormidableInputBase<TValue>` descendants, the renderless `FormidableField`, the registration-only
`FormidableFieldAnchor`, and `FormidableCollectionMessage` for its collection-level path, each for
as long as it stays mounted (`KeepRegistered`, below, extends that).

`FormidableFieldMessage` alone registers nothing, so a submit's error needs one of those beside
it. Under the default `LiveDisclosure`, a live message reaches `FormidableFieldMessage` anyway.
While nothing registers the field, though, that live message does not take down
[the gate](#why-is-the-submit-blocked-with-no-message-in-sight). A
`FormidableFieldAnchor` beside the message registers the field: a submit's error then shows
there, and a live error there takes the gate down.

A warning or an info at submit shows only where something renders its field too; a hidden one is
dropped in silence, since it blocks nothing.

The decision is taken as you press Submit, not continuously, and it decides which fields the form
watches. That set grows: a later blocked submit adds to it, and so does a server reply. Only a
passing submit, a reset or a `Forget` call takes a field out
([below](#why-is-it-still-showing-and-when-does-it-clear)).

A watch also outlives the markup. Until the form passes or is reset, or your page forgets the field,
its answer keeps surfacing whether or not anything still renders it. So a field one submit showed
and you hid again still shows at the next submit, in a summary. The field's own message left with
the field, so a submit with every failing field hidden also shows
[the gate](#why-is-the-submit-blocked-with-no-message-in-sight).

Pressing Submit also replaces every live message with the submit's own answer; on a rendered field
you see no change, because the submit shows the same message.

Why: [how the engine works: what a submit reveals](how-the-engine-works.md#the-reveal-ledgers).

## Why did a server error show on a hidden field?

Because the server already judged what was actually submitted, and an error that blocks the save
has to reach the user whether or not the client happened to render its field. A server error
(`Engine.ApplyServerIssues`, see [Server integration](server-integration.md)) shows regardless of
what is on screen, and only a `DisclosureOverride` that returns `false` for it hides one. Applying
a reply also puts the fields it shows under the same watch a blocked submit does.

On a form with no summary, though, an off-screen field's server error shows nowhere, unless a
message component for that field is still on screen. When no field the reply names is on screen, and
no other error shows on screen, the form's own message explains the block, as it does for [a blocked
submit](#why-is-the-submit-blocked-with-no-message-in-sight). That message shows on a form with a
summary too.

Bring one of those fields back and its message shows at the field, and the form's message gives way.
Bringing it back changes which fields are on screen, and that change re-checks the whole form after
`RefreshDebounce` (the whole-form re-check, which `Timeout.InfiniteTimeSpan` turns off). When the
change removed no other field and edited no value, that re-check leaves the server's answer
standing. The message stays, even a message no client rule repeats, until it goes as any server
message does ([below](#why-is-it-still-showing-and-when-does-it-clear)).

Otherwise that re-check replaces the reply, and a message only the server raised goes with it. A
change that shows the field by removing another (a step or a tab that replaces one section with
another) is a field leaving the form, so the re-check after it replaces the reply. A checkbox input
of the form's own that brings the field back (an `InputCheckbox`, say) is an edit.

If the re-check that replaces the reply comes back clean, the form's message stays down. If that
re-check finds an error that nothing on screen shows, the form's message comes back.

Advisories (the warnings and infos) in a server reply follow the client's own rule instead: they
show only where something renders the field. A hidden one reports `SuppressedIssueDiagnostic`,
which a submit's own hidden advisories do not. Nothing is stranded by that: an advisory blocks no
submit, so hiding one leaves the user nothing to fix.

Why: [how the engine works: what a server reply reveals](how-the-engine-works.md#the-reveal-ledgers).

## Why is the submit blocked with no message in sight?

Because every field that is failing is off screen. With no field on screen to point at, a
defensive gate blocks the submit with a model-level explanation of its own rather than letting the
button quietly do nothing:

```csharp
public string DefensiveGateMessage { get; set; } =
    "The form cannot be submitted because information that is not currently displayed is invalid.";
```

<!-- Source: `src/Formidable.Blazor/FormidableOptions.cs` -->

That sentence is a default rather than a fixture. It is English, so a form that addresses its users
in another language, or in a wording of its own, replaces it through
[`DefensiveGateMessage`](options.md#defensivegatemessage); a replacement reaches the next surface
that asks.

The explanation is a model-level issue, belonging to the form rather than to a field, so every
surface that reads model-level issues shows it. `FormidableSummary` lists it, and clicking that
entry focuses the form. `FormidableForm` puts the id the click targets, plus `tabindex="-1"`, on its
own `<form>`. A `FormidableValidator` page renders no `<form>`, so it adds the id by hand
([Component kit](component-kit.md#formidablevalidatortmodel-attaching-to-an-existing-form) has
the pattern). Blazor's own `<ValidationSummary />` shows it too, and on a form with inline messages
only, [`FormidableModelMessage`](component-kit.md#formidablemodelmessage) is the surface built for
it.

A page that renders none of those can read it itself, through
`Engine.GetIssues(new FieldIdentifier(model, string.Empty))` or `GetVisibleIssues()`. Render the
container always and let items come and go, as the shipped components do; otherwise the
announcement the gate exists to make is the one most likely to be dropped
([CSS and accessibility](css-and-accessibility.md#why-does-the-summary-render-empty-regions-before-anything-is-wrong) has why).

The gate gives way the moment there is a real message to give way to: an error on a field something
renders, a server error on a field on screen, or an answer that comes back clean. A clean answer,
one with no error in it, does not take the gate down while a server error still stands off screen.
A submit that passes takes it down whatever stands.

Short of one of those, only a reset takes it down, or a `Forget` call naming the fields that hold
the only errors left. If a field the call names fails a rule once emptied, then
with the defaults the check the call starts finds that failure, and the gate appears again once
that check has run, unless that check also shows an error on a field on screen (the end of this
section explains why).

Where your options leave no check that would find the failure (a `LiveDebounce` and a
`RefreshDebounce` that both never pass, say), the gate stays down until a submit or a load of
values checks the form.

Forgetting a field can also make the gate appear again, as the end of this section shows.

A control Formidable does not wrap counts as rendering its field only with [an
anchor](#formidablefieldanchor-for-raw-and-foreign-controls) beside it.

An edit leaves the gate standing while nothing on screen explains the block. So does the
whole-form re-check that follows each edit after a submit. Every submit decides the gate again from
scratch, so it can stand at one submit, give way at the next, and come back at the one after that. A
server reply can raise it between submits too.

A failure the form is still watching explains the block only while its field is on screen. Hide
the field and its own message goes with it, so a submit that finds every failing field off screen
raises the gate even where an earlier submit showed those fields. A `FormidableSummary` on that
form lists their errors, with the gate's line beside them.

Bring such a field back and its message returns at once, and the gate gives way with no submit.
Hide it again and the gate comes back, until the next submit decides it afresh.

So two things raise the gate. One is a blocked submit with no failing field on screen, by one of
three routes. The first is a field nothing has ever shown, its section still collapsed at the
submit where everything visible finally passes. The second is a field an earlier submit did show:
a successful submit has since ended every watch, and a later submit finds the field hidden again.
The third is a field the form is still watching, hidden again before the next submit.

The other is a server reply whose errors all name fields that are off screen. A summary lists those
errors, but on a form without one, nothing else would say why the save was refused.

Forgetting a field can make the gate appear again, for example in this order of events. First, a
blocked submit or a server reply has errors that nothing on screen can show, so the gate appears.
Later the gate gives way, say because the visitor brings the failing field back and fixes it. Then
your page empties a field in code and calls `Forget` for it.

The forgotten field shows nothing, but if it fails, its error still blocks a submit. With nothing
else on screen to explain the block, the gate appears again, and the next submit decides it afresh.
A submit that showed an error on screen, or passed, leaves nothing for a forget to bring back.
After a server reply whose errors all name fields off screen, an error on a field on screen can
keep the gate from showing; forgetting that field can make the gate appear for the first time.

Why: [how the engine works: the gate](how-the-engine-works.md#the-gate-latch).

## Why is it still showing, and when does it clear?

Because a message a submit revealed keeps answering for its field as you edit, and neither its
going nor its coming back waits for a second submit. Fix the value and the message clears, because
the rule stopped producing it; break the value again and the message returns. What ends the watch
itself is a successful submit or a reset of the form (`ResetAsync`, or a model swap, either of
which rebuilds it), each clearing every watch at once.

With the defaults (`LiveProfile` and `LiveDebounce` both `null`) the clearing and the return both
happen on the edit itself rather than after `RefreshDebounce`. Otherwise the clearing waits for
whichever of two checks lands first. One is the whole-form re-check that follows every edit after a
submit (`RefreshDebounce`, 300 ms by default). The other is your own live check, where
`LiveProfile` leaves it running the submit profile. A return can be quicker: your live check shows
the error again as soon as it runs the rule.

Your page can also end one field's watch early, with `Forget`. It calls `Forget` after emptying a
field in code, because another answer made the old value meaningless
([the recipe](recipes.md#i-want-to-empty-a-field-in-code)). A passing submit, a reset and `Forget`
are the only things that end a field's watch.

A forgotten field shows none of Formidable's messages on any surface and no state class from its
checks, as if nobody had filled it in, and tabbing through it shows nothing.

Calling `Forget` starts the same checks your own edit would, such as your live check and, after a
submit or a server reply, the whole-form re-check. With the defaults, those checks bring the other
fields up to date. No message for the forgotten field comes
from them, though on a form with async rules it can show "checking" while they run.

The forgotten field speaks again in the same ways as a field nobody has filled in. A change you
commit to it makes its messages show as you edit again. The next submit checks it like any other
field: it blocks the submit while it fails, and its message shows if the field is on screen. A
server reply that names it shows on it too, and a load of values treats it as any other field.

A message a server reply put on screen follows a different rule. A live check for its field leaves
it standing. It goes at the whole-form re-check after your next committed edit (or after a field
leaves the form), at the next submit, or at a load of values (`DiscloseLoadedValuesAsync`). A field
joining the form leaves it standing, unless an edit brought it in or another field left with it.
With `RefreshDebounce` at `Timeout.InfiniteTimeSpan` no whole-form re-check runs, so the message
stands until the next submit or load of values.

`Forget` does not wait for any of those. It takes the reply's messages off the fields it names at
once.

The reply's messages on other fields stay until the whole-form re-check, which the call starts as
your own edit would after a submit or a server reply. When that re-check runs, a message only the
server raised goes. With `RefreshDebounce` at `Timeout.InfiniteTimeSpan` no re-check runs, so the
other fields' server messages stay until the next submit, a load of values, a later reply the form
applies, a `Forget` naming their fields, or a reset.

Where a client rule fails the same way as a server message, that rule's message stays through the
re-check, because the client's own answer still holds it
([Server integration](server-integration.md#what-happens-to-a-server-error-when-i-edit-the-field)).

A field no submit or server reply has shown an error on stays quiet on the submit side even while
it is failing, and rendering it later does not change that: it surfaces at the *next* submit.
Whether anything speaks for it meanwhile is the live channel's business, on its own rule
([above](#why-isnt-my-message-showing-yet)).

Why: [how the engine works: what a re-check leaves standing](how-the-engine-works.md#the-reveal-ledgers).

## Why does a field show a message but no state class?

Because whether a field has been touched or modified gates its CSS class only, never a message.
`formidable-invalid` paints the moment there is an error, ungated. The warning, info and valid
tiers wait for the field to be touched or modified, and `formidable-valid` waits for one thing
more: that a submit would not fail the field.

So an error-free field the visitor hasn't touched earns no state class for what it carries, while
every message surface reads whatever the form currently holds for the field, live messages
included. [CSS and accessibility](css-and-accessibility.md#what-puts-green-on-a-field) has the
whole rule.

Why: [how the engine works: what green reads](how-the-engine-works.md#the-submit-coverage-vouch).

## The two patterns

The disclosure sample teaches two different shapes of conditional section, and they are not
interchangeable. The wrong one
either nags the user for fields they haven't reached, or makes a valid answer unsubmittable.

### Pattern 1 — UI-gated sections

A section is collapsed by pure UI state that has nothing to do with the model. The rule behind it is
unconditional, so it always runs; whether it is *visible* depends entirely on whether the user has
opened the section:

```razor
<p>
    <button type="button"
            @onclick="() => _showDetails = !_showDetails">
        @(_showDetails ? "Hide" : "Show") traveler details
    </button>
</p>
@if (_showDetails)
{
    <div class="field">
        <label>Traveler name <FormidableRequiredIndicator For="() => _request.TravelerName" />
            <FormidableInputText @bind-Value="_request.TravelerName" /></label>
        <FormidableFieldMessage For="() => _request.TravelerName" />
    </div>
}
```

<!-- Source: `samples/Formidable.Sample/Pages/Disclosure.razor` -->

The corresponding rule has no `.When(...)` at all:

```csharp
RuleFor(t => t.TravelerName).NotEmpty().WithMessage("Traveler name is required");
```

<!-- Source: `samples/Formidable.Sample.Shared/TravelRequest.cs` -->

Submit while collapsed and the missing-name error is genuinely suppressed: logged to the diagnostic,
not shown inline. Expanding the section renders the field, but the earlier suppressed error does
not retroactively appear, because which fields a submit shows was decided at that submit and no
edit's re-check decides it again. Submitting again is what lets the now-rendered field pick it up.

Use this pattern for disclosure that is a pure UI convenience: an expandable "more details" panel, a
collapsed advanced section. It fits whenever the rule should count toward validity regardless of
whether the user chose to look.

### Pattern 2 — data-gated cascades

A field's relevance is driven by another field's value, and the rule's `.When(...)` condition
mirrors the same condition the `@if` uses to render it. The accommodation type is a native
`<select>`, nothing Formidable would otherwise wrap, so it renders inside `FormidableField`, whose
context supplies the plumbing the control needs: `ElementId`, `AriaInvalid`, `AriaDescribedBy`,
`CssClass` (spelled out one at a time here; `@attributes="field.InputAttributes"` splats them in
one go).

The context also exposes the `NotifyChanged()` the `@onchange` handler calls, so every change is
checked live the same way it would be for a Formidable-wrapped input:

```razor
@if (_request.NeedsAccommodation == true)
{
    <fieldset>
        <legend>Accommodation</legend>
        <FormidableField For="() => _request.AccommodationType" Context="field">
            <label>Type <FormidableRequiredIndicator For="() => _request.AccommodationType" />
                <select id="@field.ElementId" class="@field.CssClass"
                        aria-invalid="@(field.AriaInvalid ? "true" : null)"
                        aria-describedby="@field.AriaDescribedBy"
                        value="@_request.AccommodationType"
                        @onchange="args => OnTypeChanged(args, field)">
                    <option value="">Choose…</option>
                    <option>Hotel</option>
                    <option>Serviced apartment</option>
                    <option>Accessible</option>
                </select>
            </label>
        </FormidableField>
        <FormidableFieldMessage For="() => _request.AccommodationType" />

        @if (_request.AccommodationType == "Accessible")
        {
            <div class="field">
                <label>Special requirements <FormidableRequiredIndicator For="() => _request.SpecialRequirements" />
                    <FormidableInputText @bind-Value="_request.SpecialRequirements" /></label>
                <FormidableFieldMessage For="() => _request.SpecialRequirements" />
            </div>
        }
    </fieldset>
}
```

<!-- Source: `samples/Formidable.Sample/Pages/Disclosure.razor` -->

The `FormidableRequiredIndicator` inside each label draws nothing here: both presence rules are
conditional, and a demand the rules cannot settle without a model gets no mark
([Component kit](component-kit.md#formidablerequiredindicatortvalue)).

```csharp
RuleFor(t => t.AccommodationType).NotEmpty().WithMessage("Choose an accommodation type")
    .When(t => t.NeedsAccommodation == true);
RuleFor(t => t.SpecialRequirements).NotEmpty().WithMessage("Describe the special requirements")
    .When(t => t.NeedsAccommodation == true && t.AccommodationType == "Accessible");
```

<!-- Source: `samples/Formidable.Sample.Shared/TravelRequest.cs` -->

Because the rule simply does not run unless `NeedsAccommodation == true`, there is never a hidden
failing issue to suppress in the first place: the model's own state keeps the rule and the UI in
lockstep. Without the matching `.When`, answering "No" would leave `AccommodationType`'s
unconditional rule permanently failing and permanently hidden, exactly the all-suppressed case the
defensive gate exists for, and the "No" data path could never submit. Use this pattern whenever a
field's relevance is determined by data, not by a UI-only toggle.

## FormidableFieldAnchor for raw and foreign controls

Anything Formidable doesn't wrap (a plain `<input>`, a native `<select>`, a third-party component)
never registers on its own. `FormidableFieldAnchor` is a registration-only marker that renders
nothing, and placing it next to a raw control keeps automatic disclosure truthful for it.

The anchor suits controls that already notify the `EditContext` of changes through the ordinary
Blazor forms pipeline: a native `InputText` is itself an `InputBase<TValue>` descendant, so it
calls `EditContext.NotifyFieldChanged` on its own. The vanilla-interop sample's nickname field is
one shipped example (`/workout`'s venue region and `/attach`'s submitter name are the same wiring):

```razor
<div class="field">
    <label>Nickname (native InputText) <FormidableRequiredIndicator For="() => _order.Nickname" />
        <InputText @bind-Value="_order.Nickname"
                   id="@NicknameId"
                   aria-invalid="@NicknameAriaInvalid"
                   aria-describedby="@NicknameAriaDescribedBy"
                   aria-required="@NicknameAriaRequired" /></label>
    <ValidationMessage For="() => _order.Nickname" id="@NicknameMessagesId" />
    <FormidableFieldAnchor For="() => _order.Nickname" />
</div>
```

<!-- Source: `samples/Formidable.Sample/Pages/VanillaInterop.razor` -->

The `id`, `aria-describedby`, `aria-invalid` and `aria-required` alongside it serve click-to-focus
and assistive technology ([CSS and accessibility](css-and-accessibility.md)); registration is the
anchor's job alone.

Without the anchor, no submit would ever reveal `Nickname`: nothing registers the field, so its
submit errors are suppressed as unrevealed. Where a summary lists
issues in the order their fields appear on the page (under `FormidableForm`), its issues come last. A blocked submit also takes the field's
on-screen live message with it, since the submit's answer replaces every live message and cannot
show this one; the message returns at the next edit anywhere on the form.

Without the anchor, the returning live message does not take down a
[gate](#why-is-the-submit-blocked-with-no-message-in-sight) the blocked submit raised. The gate's
message stays beside the live one. Give every native input an anchor, whether or not it can hide.

What the anchor is not needed for is the live channel. Blazor's own binding notifies the form on
every change, which engages the field, and an engaged field's live message shows on every surface
with or without the anchor. The anchor is how the *submit* channel, and the gate, learn the field is
on the page.

Reach for `FormidableFieldAnchor` when a raw or foreign control already notifies its changes by
some other means and only needs registering. Reach for `FormidableField` when a hand-wired control
needs to notify them itself: a hand-wired `@onchange` on a raw element doesn't call
`EditContext.NotifyFieldChanged` the way `InputBase` does, and the `FormidableField` context
exposes the `NotifyChanged()` its handler calls, as the accommodation `<select>` above does.

## KeepRegistered and virtualization

Every registering component (`FormidableInputBase<TValue>` descendants, `FormidableFieldAnchor`,
`FormidableField`, and `FormidableCollectionMessage`) exposes a `KeepRegistered` parameter. A
container such as `Virtualize` disposes rows that scroll out of view, even though they remain part
of the form.

Without `KeepRegistered`, a scrolled-away row's field unregisters, and its live messages go quiet
with it while the row still sits in the model, still failing. Setting `KeepRegistered` on the row's
fields keeps them registered after disposal, so scrolling takes no message away, and a submit can
still disclose a row the visitor scrolled past.
[Component kit](component-kit.md#virtualize-and-keepregistered) has the full pattern.

Under `EngagedAndVisible`, a live message [the override](#disclosureoverride-the-escape-hatch)
answers `true` for stays when its row scrolls away, with or without `KeepRegistered`. Without
`KeepRegistered`, the message can go if a list change moves the row to another place in the list
([how long the override keeps a message](#how-long-does-the-override-keep-a-live-message) says
when).

## DisclosureOverride: the escape hatch

`FormidableOptions.DisclosureOverride` is the escape hatch for an issue whose field nothing renders.
Where a channel consults it at all, it is asked per issue and *before* the registration check.
Return `true` to answer yes, `false` to answer no, or `null` to defer to the registry as described
above.

An answer is an input to the asking channel's own disclosure rule rather than a switch over what is
on screen, and the channels differ in what they make of it. The override is the way out for issues
that don't fit the render-registration model: reaching a rule's failure without wrapping its field,
or keeping a known-noisy one from being the reason a field is watched.

At submit an answer decides whether that issue puts its field under watch. The watch is per field
rather than per issue, and kept per kind: a field shown an error is watched for all its messages, and a
field shown only a warning or an info is watched for its warnings and infos.

Say two issues fail on the same field and the override answers `false` for one of them. That issue
cannot be the reason the field is watched, and that is all the `false` does. Once the other issue
starts the watch, the field's answer shows whole, and the suppressed-issue diagnostic reports
neither of them, since neither is in fact hidden.

The live channel is a separate question again. Under its default policy this override filters
nothing; the [`LiveDisclosure`](options.md#livedisclosure) opt-in is what applies it there, issue
by issue. Under the opt-in, a `true` also keeps a field's live message after the field leaves
the page, while the message's path still leads to that field
([below](#how-long-does-the-override-keep-a-live-message)).

Under either policy, a `true` also counts at [the form's message about hidden
fields](#why-is-the-submit-blocked-with-no-message-in-sight). A live error the override answers
`true` for takes that message down, as an error on screen would, even on a field nothing renders.
Server-applied issues are the third case, and [the section
above](#why-did-a-server-error-show-on-a-hidden-field) has it: only a `false` hides an error, while
an advisory follows the client's own rule.

Two places report what they hide. A submit reports each of its own errors on a field it leaves
unwatched, and a server reply reports each advisory it does not show. Everything else that is
hidden is dropped in silence: a submit's own advisories, every live issue
`LiveIssueDisclosure.EngagedAndVisible` hides, and a server-declared *error* an override answered
`false` for.

Both reporting sites write a `Trace`-output warning whether or not
[`SuppressedIssueDiagnostic`](options.md#suppressedissuediagnostic) is set, and log a warning too
where the host resolved an `ILoggerFactory`; on WebAssembly that is the browser console, needing
no wiring to be seen.

### How long does the override keep a live message?

Under `EngagedAndVisible`, a field showing a live message the override answers `true` for keeps it
after the field leaves the page and through the whole-form re-check that follows. The message still
shows when the field returns. The field keeps it while the message's path still leads to the field.
A path such as `Lines[2].Sku` leads to whichever row is third in the list, so a row keeps its
message while it is where the last check found it.

A row deleted while on screen loses its message at once. A row removed with `RemoveItem` while off
the page loses its message once the check that `RemoveItem` starts has finished. A field your page
forgets loses its message at once, on the page or off it.

A row off the page can also lose its message after a list change moves it to another place in the
list: a reorder, say, or an earlier row added or removed. A check that finishes after the move finds
the row in its new place, and the message stays.

A row off the page that a list change moved loses its message if a component that renders a field
arrives or leaves anywhere on the form before the check after the move finishes. Deleting a row that
is on the page is one such change, because that row's components leave.

A check after the move can come too late in three cases. `LiveDebounce` delays it, a rule that
awaits keeps it running, and a list change the form is not told about starts no check of its own.
`KeepRegistered` on the row's inputs keeps the message in all three.

Why: [how the engine works: the live view](how-the-engine-works.md#the-live-view).

**Samples:** [`/disclosure`](../samples/Formidable.Sample/Pages/Disclosure.razor). Its
suppressed-issue list reflects only the most recent submit (cleared as each submit starts, so a
fully disclosed submit leaves it empty), and its summary-less form shows the defensive gate arriving
through `FormidableModelMessage` instead of a summary entry. Its third form empties `Suburb` in code
whenever `City` changes, and calls `Forget` for it.
[`/workout`](../samples/Formidable.Sample/Pages/Workout.razor) shows the same UI-gating pattern
(catering toggled off over an unconditional `DietaryNotes` rule) and the defensive gate inside a
composite form.
