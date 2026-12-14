# Async validation rules

**You should already know:** the two profiles and the live-versus-submit split
([Profiles](profiles.md)), and what an async rule looks like from the outside: `MustAsync`, plus
the `IsValidating` pending flag a field carries while its check runs
([Async rules](tutorial/5-async.md)).

Async validation is hard. Not hard to write, since `MustAsync` is one method, but hard to order:
the moment a rule takes real time to answer, its answer stops being about the value on screen. A
uniqueness check finishes half a second after the visitor has moved on. Two keystrokes race, and
the older one's answer arrives last.

Formidable's answer is that you only ever see the answer for what you last typed. An async rule is
a rule that awaits. While it does, the field shows "checking"; a newer keystroke cancels the older
check, so a burst of typing settles into one answer. The check is debounced only when you ask
([`LiveDebounce`](options.md#livedebounce)) and can be memoized so the same value is not checked
twice (`MustAsyncMemoized`).

After a submit, every edit also starts a whole-form re-check, so the summary stays honest. The
re-check waits behind a short timer of its own ([`RefreshDebounce`](options.md#refreshdebounce)).

Three things are yours: write the rule, honour its cancellation token, and render the field's
pending flag. The sequencing is the library's. Here is one field's async rule, from a keystroke
to its answer:

```mermaid
flowchart TD
    A["You commit an edit"] --> B{"Is a Submit, or a load of values, still running?"}
    B -- "no" --> C["The check starts and the field shows checking"]
    B -- "yes" --> W["Nothing starts yet: your edit is checked once that finishes"]
    C --> E{"Did you type again before it answered?"}
    E -- "no" --> G["The answer lands: a message shows, or the field goes quiet"]
    E -- "yes" --> F["That check is cancelled; the newer keystroke's check answers instead"]
```

The diagram traces the default cadence, where the check starts on the edit itself; `LiveDebounce`
puts a timer in front of the first step. A load of values, here and below, is your page calling
`DiscloseLoadedValuesAsync` after it fills the model itself (from a saved draft, say).

## How do I write an async rule?

Nothing about writing the rule changes: `MustAsync` and its siblings work in Formidable exactly
as they do in plain FluentValidation. What decides *when* it runs is
[`LiveProfile`](options.md#liveprofile), `null` by default, meaning the submit profile: a rule in
either bucket runs as you edit, with nothing to configure. `ConfigureDraftRules()` is still where
a uniqueness check belongs, since a lenient draft save should answer it too
([Profiles](profiles.md)); narrowing `LiveProfile` is the lever for a rule too expensive to run
per change.

```csharp
using FluentValidation;

namespace Formidable.Sample.Shared;

public class Handle
{
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    // Shared by both handle validators, plain and memoized, so their taken-name checks agree
    // without either one holding its own copy of the lists.
    internal static readonly string[] Taken = ["admin", "root", "formidable"];
    internal static readonly string[] TakenDisplayNames = ["Administrator", "Root User", "Formidable"];
}

public class HandleValidator : DraftSubmitValidator<Handle>
{
    // Mutable so the sample page can slow the simulated call down and make cancellation
    // visible; a real validator would inject a clock/service rather than hold mutable state.
    // Shared with MemoizedHandleValidator, which reads the same property rather than holding
    // its own copy.
    public static int SimulatedDelayMs { get; set; } = 600;

    protected override void ConfigureDraftRules()
    {
        // Async uniqueness sits in the always-on (Draft) bucket so a lenient draft save answers
        // it too; what runs it on each committed change is the live channel, which evaluates
        // whatever would block a submit. The delay stands in for a server call and honours
        // cancellation: a newer keystroke cancels the older check before it can answer.
        RuleFor(h => h.Username)
            .MustAsync(async (username, cancellationToken) =>
            {
                await Task.Delay(SimulatedDelayMs, cancellationToken);
                return !Handle.Taken.Contains(username, StringComparer.OrdinalIgnoreCase);
            })
            .WithMessage("That username is taken")
            .When(h => !string.IsNullOrEmpty(h.Username));

        // A second, independent async field — demonstrates that the pending flag is scoped to
        // each field whose own check is running, not the whole form.
        RuleFor(h => h.DisplayName)
            .MustAsync(async (displayName, cancellationToken) =>
            {
                await Task.Delay(SimulatedDelayMs, cancellationToken);
                return !Handle.TakenDisplayNames.Contains(displayName, StringComparer.OrdinalIgnoreCase);
            })
            .WithMessage("That display name is taken")
            .When(h => !string.IsNullOrEmpty(h.DisplayName));
    }

    protected override void ConfigureSubmitRules()
    {
        RuleFor(h => h.Username).NotEmpty().WithMessage("Username is required");
    }
}
```

<!-- Source: `samples/Formidable.Sample.Shared/Handle.cs` -->

Honour the token. A newer keystroke cancels the older check, and a rule that ignores its token
wastes the request, never the answer: you still only see the answer for what you last typed.

A rule that cancels its own work instead, as an `HttpClient` timeout does, has failed rather than
been cancelled. The form treats it as any rule that throws. If the check it ran in is still the
form's latest (a check as you type, a submit or a load of values), the form shows its
[fault message](options.md#validationfaultmessage). A submit that shows it is blocked, and its
outcome's `Fault` carries what the rule threw.

Then render the pending flag, which `FormidableField`'s cascaded context exposes as
`field.State.IsValidating`:

```razor
<FormidableField For="() => _handle.Username" Context="field">
    <div class="field">
        <label>Username <FormidableRequiredIndicator For="() => _handle.Username" /> <FormidableInputText @bind-Value="_handle.Username" UpdateOn="InputUpdateMode.OnInput" /></label>
        <em role="status">@(field.State.IsValidating ? "checking…" : null)</em>
    </div>
    <FormidableFieldMessage For="() => _handle.Username" />
</FormidableField>

<FormidableField For="() => _handle.DisplayName" Context="field">
    <div class="field">
        <label>Display name <FormidableInputText @bind-Value="_handle.DisplayName" UpdateOn="InputUpdateMode.OnInput" /></label>
        <em role="status">@(field.State.IsValidating ? "checking…" : null)</em>
    </div>
    <FormidableFieldMessage For="() => _handle.DisplayName" />
</FormidableField>
```

<!-- Excerpt from `samples/Formidable.Sample/Pages/AsyncRules.razor` -->

Both fields use `UpdateOn="InputUpdateMode.OnInput"` so a check starts on every keystroke, not
just on blur; otherwise there is nothing to cancel until the visitor tabs away. That is the whole
authoring surface an async rule requires.

## How do I stop the check firing on every keystroke?

Two ways. Commit on change instead of on every keystroke (the kit's `UpdateOn` default; the
sample above opts into `OnInput`), and the check runs when the visitor leaves the field. Or keep
per-keystroke commits and set [`LiveDebounce`](options.md#livedebounce) (`null` by default).

An edit then starts one shared timer instead of a check; another edit inside the window restarts
it, and when it elapses quietly one check runs for every field the window collected. It earns
its keep for an availability check, since each keystroke otherwise costs a started-and-cancelled
request, and it leaves the whole-form re-check's timer untouched.

By default the check starts on the edit itself, not on a timer. What the edit starts depends on
whether the form has been submitted. Before the first submit an edit starts one check, which
answers every engaged field: each field you have changed, and each a load of values engaged. After
a submit the edit also re-checks the whole form
([below](#why-did-the-summary-change-a-moment-after-i-fixed-a-field)).

Why: [how the engine works: what starts each check](how-the-engine-works.md#the-pass-kinds).

## What happens if I keep typing while a check is running?

Type fast into a field whose check takes half a second and the answer left on screen is the one
for the value you last typed. A newer check cancels the one before it, and "checking" stays on
the field until the answer for the latest value lands. A committed change always gets a fresh
answer: the answer for an earlier value is never reused as the answer for a later one. Two
unrelated async fields each show their own "checking", and neither lights the other.

Why: [how the engine works: which check yields to which](how-the-engine-works.md#supersession-and-deferral).

## What happens if I press Submit while a check is running?

Press Submit and every field is answered at once, whatever partial work a half-typed field had
running. Every submit rule runs, whatever the live check (the check an edit starts) answered a
moment before. Keep typing while the submit spinner turns and nothing you type cancels it.

A change you commit while the submit is checking makes it check again before it reports. So the
answer `OnValidSubmit` receives is for the values the form held as the last check ended: a field you
clear blocks the submit and shows its message, and a field you fix lets it through.

A change made after that last check, before or while your handler saves, is not checked first. To
stop such a change, [lock the
inputs](recipes.md#i-want-to-lock-the-submit-button-while-the-form-submits) while the form submits.
On Blazor Server the lock takes hold one round trip after the press.

Checking again costs time: one more check of the whole form, async rules included. The rules run no
more often than they would for the same change made just after the submit. A memoized rule answers a
repeat ask about an unchanged value from its memo, as long as the memo still holds that answer
([below](#why-did-the-same-value-get-checked-twice-and-how-do-i-stop-it)).

The submit checks at most three times: once, then again up to twice. If you keep changing values
through all three checks, the last check decides. If it found an error, the submit reports it. If it
found none, the submit still ends blocked, with no message. Each field you changed is then checked
as if you had changed it just after the submit. Press Submit again.

A load of values (`DiscloseLoadedValuesAsync`) never checks again: nothing you type cancels it, and
your change is answered by the check that follows the load. With `TrackFormValidity` on,
`IsFormValid` does not take the load's answer, which is for the values before your change. It waits
for the check that answers your change.

Only a second Submit, or a load of values, can overtake a submit (start while it is still checking);
the overtaken submit blocks without writing an error of its own, leaving what was already showing.

A blocked submit focuses the first error, or the first visible issue when no error is on screen. A
rule that throws blocks the submit too: the form shows its fault message, and focus moves to the
form. On `FormidableForm`, a blocked submit moves no focus once a second Submit's check has
begun. The second Submit moves focus itself if it blocks.

Why: [how the engine works: which check yields to which](how-the-engine-works.md#supersession-and-deferral).

## Why did the summary change a moment after I fixed a field?

Because a failed submit's messages follow your fixes without a second submit. After a submit,
every edit re-checks the whole form once you pause, so what the submit showed stays honest. Doing
that on every keystroke would be too much work, which is why the re-check has a timer of its own,
and a burst of edits inside its window is one re-check.

The knob is [`RefreshDebounce`](options.md#refreshdebounce), 300 ms by default: the re-check
comes due after that much quiet, the one timer-based debounce a form gets without asking. A
change to which fields are on screen (a row leaving, a section collapsing) re-checks the whole
form after the same wait at any point, against the page as it stands. `Timeout.InfiniteTimeSpan`
turns every whole-form re-check off, after an edit and after such a change alike; live checks,
submits and loads of values still run.

The re-check never throws away an answer you are waiting on. It waits its turn behind three
things and only three: a submit still running, the check your own edit started while it is still
running, and a load of values still being checked. It never waits for an open `LiveDebounce`
window, and it never cancels what it waits for.

A server reply is the answer your page hands to `ApplyServerIssues`. Its messages stay on screen
until something newer replaces them: the whole-form re-check after a later edit or after a field
leaves the form, the next submit, or a load of values. A live check for one field does not, and
nor does the re-check after a field joins the form with no edit behind it and no field leaving.
`Forget` takes them off the fields it names at once.

Set `LiveDebounce` wider than `RefreshDebounce` and the re-check lands before the live check, at no
extra cost. What the submit showed then updates a beat before the field's own message; the
settled state, and the cost, are the same whichever lands first.

Why: [how the engine works: what starts each check](how-the-engine-works.md#the-pass-kinds).

## Does the library ever run my rule twice for one edit?

Not on a validator the library can take rule by rule, running its rules separately so that one
check can reuse what another found for the same values. FluentValidation's `AbstractValidator` is
one, unless you set `ClassLevelCascadeMode.Stop` or override `PreValidate` or `ValidateAsync`.

Submit, then edit a field, and no rule runs twice. One edit runs a rule declared once exactly once,
however many of the form's profiles select it. Whichever of the live check and the whole-form
re-check lands first, you see the same messages and each rule ran once. On the default profiles
(`LiveProfile` unset, so the live check runs the submit profile), the re-check runs no rule the
live check already answered. Its answer still covers every rule.

The sample's [`/async`](../samples/Formidable.Sample/Pages/AsyncRules.razor) page makes the saving
visible: submit, then type, and one "checking" cycle runs, not two. The exceptions you can count:

- Narrow `LiveProfile` and the re-check runs the rules the live check skipped. Swap `LiveProfile`
  at runtime and the new profile takes effect at the next check, which re-runs no rule both
  profiles select.
- When the live and submit profiles differ, a rule inside an `Include()` may run again. So may a
  child validator attached with `SetValidator` when one of its rules lacks a ruleset the attaching
  rule sits in. The same holds when one of its rules sits in a ruleset while the attaching rule
  sits in none. Rulesets named on the `SetValidator` call itself keep the child to one run. Plain
  rules, ruleset rules and `ChildRules` run once.
- When the live and submit profiles differ, a rule of the validator's own that carries
  `DependentRules` may run again too, with the rules inside them. That needs one of those rules (at
  any depth, the rules of a child validator or `Include()` there included) to lack a ruleset the
  carrying rule sits in, or to sit in a ruleset while the carrying rule sits in none.
- A rule written with `RuleForEach` is checked for every row at once, so an expensive per-row
  check costs the whole collection on each edit that reaches it.
- A validator with a class-level cascade stop, a `PreValidate` or `ValidateAsync` override, or one
  that is not FluentValidation's `AbstractValidator`, has every rule re-run on every check, so
  after a submit a rule can run twice for one edit. A per-rule `.Cascade(CascadeMode.Stop)` changes
  nothing, and neither does `DependentRules`.
- Pressing Submit right after a live check asks the async rule again. So can
  [`TrackFormValidity`](#what-does-trackformvalidity-cost-with-async-rules) where `LiveProfile` is
  narrowed, and after a load you edited during where `RefreshDebounce` never passes
  (`Timeout.InfiniteTimeSpan`). A memo answers each repeat
  ([next question](#why-did-the-same-value-get-checked-twice-and-how-do-i-stop-it)).
- A page that calls `Forget` from a control's change handler makes that change two edits, its own
  call and the control's report. With `LiveDebounce` unset each starts a check, so an async rule can
  start twice for that one change; a `LiveDebounce` window takes both edits into one check.

Why: [how the engine works: how answers are reused](how-the-engine-works.md#the-verdict-store).

## Why did the same value get checked twice, and how do I stop it?

Type `admin`, clear it, type `admin` again, and the check runs twice for the same value, because
every edit gets a fresh answer however familiar the value looks. Pressing Submit shortly after a
live check asks the rule again too. A memo answers both from what it already knows:
`AsyncRuleMemo<TKey, TResult>` holds answers for a window you size, and `MustAsyncMemoized` puts
one on a rule, keyed by the value alone.

How: [remember a slow check's answer](recipes.md#i-want-a-slow-async-check-to-remember-its-answer).

## Why did a value my code changed keep its old message?

Because the form was never told. A value your code changes without telling the form is judged as
it was until something makes the form check afresh: your next edit, a submit, a load of values, or
a change to which fields are on screen. Mutating a bound model without notifying is outside the
contract everywhere in Formidable, and here the price is a wrong answer rather than a stale
message. Call `field.NotifyChanged()` (or `EditContext.NotifyFieldChanged`) for it.
[Collections and row identity](collections-and-row-identity.md) has the same rule from the row
side.

Why: [how the engine works: how answers are reused](how-the-engine-works.md#the-verdict-store).

## Where does "checking" show, and where doesn't it?

As you type, on each field you changed and on no other, while a check for that change runs. If a
check for a second field's change starts before the first field's answer lands, that newer check
answers both fields. "Checking" then stays on both until an answer for both lands. `Username` and
`DisplayName` in [the example above](#how-do-i-write-an-async-rule) each show their own "checking",
and neither lights the other.

A field your page names in `Forget` shows it too, though nobody typed in it, while the check that
call starts runs ([emptying a field in code](recipes.md#i-want-to-empty-a-field-in-code)).

The whole-form re-check shows "checking" on a field whose change is still waiting out `LiveDebounce`
(the wait the form can put between an edit and its check). After a submit, it also shows it on each
field you edited since.

Pressing Submit shows "checking" on each field whose submit rules the library can read, because all
of those are being checked at once. The library reads a rule inside `DependentRules` like any other,
so its field shows "checking" too. A field whose only rules the library cannot read ahead of a run
(such as one in a child validator built from the model) shows none. Where your validator cannot
report its rules to the library, a submit shows it on every field.

While a submit runs, the fields showing "checking" change with the page. A row you add shows
"checking" on each field whose submit rules the library can read, until the submit's answer lands.
The fields of an object your code replaces show it too, once the page renders the replacement.

Whether that submit checks the new row depends on how you add it. A row added through the kit's
`AddItem` is a change, and the submit treats it as any change made while it checks: it
[checks again](#what-happens-if-i-press-submit-while-a-check-is-running) with the row in place. A
required field left empty in the new row blocks the submit.

A row your code adds to the list without telling the form can arrive after the submit has read the
list. The submit then answers without it and can let the form through. The row's messages stay
hidden until something checks it and shows them: your next change to it, say, or the next Submit.
Add rows through `AddItem`, and no row added while the submit is checking gets past it unchecked.

Loading values shows "checking" on fewer fields than a submit, and can keep it off a field you
changed: the paragraphs on loading below say when.

Two flags answer "is something still checking?".
[`IFormidableEngine.IsValidating`](engine-reference.md#iformidableengine) is true while any check
but `TrackFormValidity`'s is running, whichever field started it, so it is the one for a form-wide
spinner. `GetFieldState(field).IsValidating` (`field.State.IsValidating` inside a `FormidableField`)
follows the per-field rules above. The per-field flag drives the `Pending` class
([`CssClasses`](options.md#cssclasses)) that `FormidableInput*` components apply, and that native
`InputBase` components pick up through the class provider every engine installs on its
`EditContext`.

Loading values (`DiscloseLoadedValuesAsync`) runs every rule once, async ones included. While it
does, it shows "checking" on no field (the form-wide flag is true, so a page spinner works). A load
moves no focus, and a form that never calls `DiscloseLoadedValuesAsync` is unaffected.

The load then engages each field that holds a value and has a rule. Engaging a field is what your
own change to it does: from then on its messages show as you edit. A field the load finds empty is
not engaged by it, so it stays silent unless a committed change of yours engaged it earlier. Where
your validator cannot report its rules to the library (an `IModelValidator<T>` you wrote yourself,
say), a load engages only the fields whose values fail ([what a load does with each
value](component-kit.md#saying-what-loaded-values-have-earned)).

A check of the fields the load engaged follows it, and shows "checking" on them while it runs. It
usually ends at once, because it reuses the load's answers. Taking a validator rule by rule means
running its rules separately, so one check can reuse what another found for the same values
([which validators allow it](#does-the-library-ever-run-my-rule-twice-for-one-edit)).

That check runs rules again when the library cannot take your validator rule by rule, or when a
value changed while the load ran. It runs all of its rules again when a field appeared on the page
or left it while the load ran. The form seeing its fields for the first time counts as fields
appearing. So when your page starts a load from its own first `OnAfterRenderAsync`, the check after
the load runs all of its rules again.

Where `LiveProfile` differs from the submit profile, some rules may run again too, as after an
edit: one inside an `Include()`, in some child validators, or carrying some `DependentRules`
([the exceptions](#does-the-library-ever-run-my-rule-twice-for-one-edit)).

A field you change while the load runs shows no "checking" until the load ends, because the check of
your change waits for it. With `LiveDebounce` unset, the check after the load is the one that
answers your change. It shows "checking" on your field only if the load engaged it. So a field you
emptied shows no "checking", and its message appears when that check ends.

With `LiveDebounce` set, your field's own check also runs once the load has ended and the wait has
passed. The wait runs from your last change, or starts afresh at the load's end if your wait ran
out during the load. That check shows "checking" on your field while it runs. If the check after
the load has already finished, your field's check reuses its answers and ends at once, unless the
library cannot take your validator rule by rule.

Why: [how the engine works: what starts each check](how-the-engine-works.md#the-pass-kinds).

## Why isn't my field green even though the check passed?

Because green means "would pass submit", not "this check passed". A field wears `Valid` only once
it is touched or modified, shows no issue of any severity, and every rule the submit profile
selects has answered for the value as it stands. A narrowed `LiveProfile` leaves some of those
rules unanswered, so no field goes green on the strength of a narrowed live check alone.

Where `LiveProfile` narrows, `TrackFormValidity` runs a validity check beside each live check: a
whole-form check by the submit profile, which keeps `IsFormValid` current. With tracking on, that
check answers the rest, so tracking can put green on a field a narrowed live check could not.

Two more setups keep a passing check short of green. A validator the engine cannot take rule by
rule (an `AbstractValidator` that sets `ClassLevelCascadeMode.Stop` or overrides `PreValidate` or
`ValidateAsync`, or a validator of your own) earns green only from a check that answers the whole
model: a submit, the whole-form re-check or a load of values. With `TrackFormValidity` on, the
validity check earns it too, and on the default profiles so does the live check each edit starts.

And under a `LiveDebounce` of `Timeout.InfiniteTimeSpan` with tracking off, an edit before the
first submit or server reply starts no check. Green after it comes from a submit, the whole-form
re-check or a load of values.
[CSS and accessibility](css-and-accessibility.md#what-puts-green-on-a-field) has the whole
condition.

An edit takes green off the field it changes until a check that answers the submit rules lands. On
a validator the engine can take rule by rule, one using `DependentRules` included, every field the
edit did not touch keeps its green while that check is on its way
([why green survives an edit elsewhere](css-and-accessibility.md#why-does-green-survive-a-row-arriving-or-an-edit-elsewhere)).

Why: [how the engine works: what green reads](how-the-engine-works.md#the-submit-coverage-vouch).

## What does `TrackFormValidity` cost with async rules?

[`TrackFormValidity`](options.md#trackformvalidity) (`false` by default) keeps `IsFormValid`
current on every field change, or once per window when `LiveDebounce` is set, judging the whole
model by the submit profile. It shows no message and no "checking". `IsFormValid` answers for the
untouched form as soon as the check started at construction lands, before anything is typed. That
first check runs as the page opens, so an async rule runs then too, unless its own condition skips
it (a `When` on an empty value, say).

After that, tracking costs only the validity checks it runs of its own. On the default profiles it
adds none to an edit that starts a live check, async rules included: that check runs the submit
profile over the whole form, so its own answer moves `IsFormValid`. Tracking costs extra in four
places:

- beside each live check, where `LiveProfile` narrows;
- for each burst of edits before the first submit or server reply, where `LiveDebounce` is
  `Timeout.InfiniteTimeSpan` and `RefreshDebounce` can pass;
- one validity check after a load of values you edited during, where `LiveProfile` narrows or `RefreshDebounce` never
  passes (`Timeout.InfiniteTimeSpan`);
- one as a submit ends, where you edited through all three of its checks, `RefreshDebounce` never
  passes, and `LiveProfile` narrows or `LiveDebounce` never closes.

The last two are skipped when a check already on its way answers `IsFormValid`: a check begun after
your last edit that answers it, a validity check or whole-form re-check already due, or a
`LiveDebounce` window that will still close.

Narrowing `LiveProfile` does not save the work: the rules the live check skipped still run on every
edit to keep `IsFormValid` honest. An async rule both checks run is paid twice, since neither can
reuse what the other is still computing. A memo folds that pair into one round trip, because the
second call joins the first.

With no `LiveDebounce` and a narrowed `LiveProfile`, ten quick edits can mean ten validity checks
running at once. Each answers for the form as it stood when it started, and the latest one wins, so
the cost is time, never correctness. Set `LiveDebounce` and each burst of edits starts one live
check and one validity check instead.

A `LiveDebounce` of `Timeout.InfiniteTimeSpan` never closes its window, so no edit starts a live
check, and each validity check there is rule work the edits would not otherwise cost, async rules
included. Before the first submit or server reply, each burst's check runs `RefreshDebounce`
(300 ms) after the burst's last edit. After a submit or server reply, the whole-form re-check that
follows each edit answers instead. No validity check runs beside it, so an async rule is not paid
twice.

With `RefreshDebounce` also `Timeout.InfiniteTimeSpan`, `IsFormValid` moves only on a submit or a
load of values. It also moves on the check that follows a submit or load you edited during.

An edit made while a load of values runs is answered, on the default profiles, by the check that
follows the load. An edit made while a submit runs adds nothing, because the submit checks again and
that check answers `IsFormValid`.

Keep editing through all three of a submit's checks and the submit leaves `IsFormValid` where it
was. On the default profiles your last edit's own live check then answers `IsFormValid` once the
submit ends, unless a window that never closes holds that check. With a narrowed `LiveProfile`, or
a window that never closes, a check your edits already bring answers it instead. That is the
whole-form re-check, or the validity check a `LiveDebounce` window runs. Only where
`RefreshDebounce` never passes can they bring none (the fourth place above).

On a validator the library cannot take rule by rule, each validity check beside a narrowed live check is one whole
submit-profile validation on top of it ([Options](options.md#trackformvalidity) has the rest).

Why: [how the engine works: what `TrackFormValidity` runs](how-the-engine-works.md#the-trackformvalidity-probe).

**Sample:** [`/async`](../samples/Formidable.Sample/Pages/AsyncRules.razor)
