# Server integration

**You should already know:** why the server needs to run the same validator at all, and roughly what
`ApplyServerIssues` does with what comes back ([The server round trip](tutorial/6-server.md)), plus
the draft/submit split that decides which profile a request runs under ([Profiles](profiles.md)).

A save comes back 400 and the page has nowhere to put it but a dialog. The server and the client
disagree about one field and both messages show. A reverse proxy answers a rejected request with
its own HTML page, and the parse throws inside a click handler.

The same FluentValidation rules and profile definitions that drive the client run again on the
server. A request can skip the browser, replay old values, or arrive from a client that never ran a
single rule. A rejected request comes back in the shape the client already knows how to apply.

Here is one request, from the endpoint it reaches to what its reply does on the form:

```mermaid
flowchart TD
    REQ["A request reaches the endpoint"] --> AD["The endpoint filter or the action filter normalizes, then runs the profile"]
    AD -- "any error" --> R400["400: errors keyed by path, advisories beside them"]
    AD -- "no error" --> R200["The handler runs, and the report stays readable behind it"]
    R400 --> GUARD{"Does the body deserialize into FormidableValidationProblem?"}
    GUARD -- "no" --> KEEP["The last verdict stays on screen, and the page says so in its own words"]
    GUARD -- "yes" --> APPLY["ApplyServerIssues: each issue lands on its field at its severity, and the reply counts as a submit"]
    APPLY --> SHOW["Errors mark the field invalid; warnings and infos block nothing"]
    SHOW --> CLEAR["It stands until the whole-form re-check after your next edit or after a field leaves the form, the next submit, or a load of values replaces it; Forget takes it off the fields it names at once"]
```

The questions below take that picture one step at a time, from the reply on the form to the
endpoint behind it, each starting with what you see. After them, a reference tail holds the wire
contract, `Validate<TModel>()`, `[Validate]` and the samples.

## Need to know

One call wires an endpoint into the same validator the form runs, and on the sample's minimal API it
looks like this:

```csharp
// Group-level validation: every endpoint in the group runs the submit profile.
var orders = app.MapGroup("/api/orders").Validate<RoundTripOrder>();
orders.MapPost("/", (RoundTripOrder order) => Results.Ok(new { accepted = true, lines = order.Lines.Count }));
```

<!-- Source: `samples/Formidable.Sample.Api/Program.cs` -->

MVC gets the same thing from `[Validate]`, an action filter instead of an endpoint filter. The two
differ in where you write them and in what the framework builds around their answer. The answer
itself is one wire format, defined once in the core package, and reading it needs no ASP.NET Core or
Blazor dependency.

| | Minimal APIs | MVC |
|---|---|---|
| Where it goes | `Validate<TModel>(profile?)` on a route handler or a route group | `[Validate]` on an action method or on a controller class |
| The profile | a `ValidationProfile` value, fixed at the call site | a `Profile` string, resolved once per request |
| What it validates | the endpoint's first non-null `TModel` argument | every action argument whose type has a registered validator, or exactly the types you name |
| `errors` and `advisories` | one shared mapper: the same paths in the report's own order, the same messages, an empty message kept empty | the same dictionary, from the same mapper |
| The envelope around them | `TypedResults.ValidationProblem` | the app's own `ProblemDetailsFactory` |
| `traceId` | written only under `AddProblemDetails()` | written whatever the host configured |
| A declared body that bound to `null` | left to the platform, and a refusal is enriched only where ASP.NET Core's [request delegate generator](#a-body-bound-to-null) is off | where MVC binds `null` and runs the action (a nullable parameter under `[ApiController]`, any body parameter on a plain `Controller`), that argument is skipped |

Both of the last two rows are the framework's doing rather than Formidable's. A client keying on
paths and reading messages never sees a `traceId` either way. The null-bound body is the one place
the two adapters part company on more than presentation:
[A body bound to null](#a-body-bound-to-null) below.

On the client side, closing the loop is two calls: deserialize the 400 body into
`FormidableValidationProblem` through `FormidableValidationProblemJsonContext`, and hand it to
`FormidableForm.ApplyServerIssues`. That is the whole authoring surface: pick an adapter, apply what
it sends back. Marking the request as it leaves, with `MarkServerRequest()`, lets the form drop a
reply the visitor has since edited past
([How do I stop a late reply showing over newer values?](#how-do-i-stop-a-late-reply-showing-over-newer-values)).

## What happens to a server error when I edit the field?

It stays, until the whole form is re-checked. Your edit's own live check (the check each edit
starts for the fields you have changed) leaves a message the server put there standing, whatever
the edit did to the value. The re-check runs the form's own validator and does not send the form
back to the endpoint that raised the error, so the error clearing does not mean that server accepts
the new value.

The server's verdict stands until a later reply replaces it, or one of three checks of the whole
form does:

- the whole-form re-check, which follows your next committed edit (a change the form has heard
  of), a `Forget` call, or a field leaving the form;
- the next submit;
- a page saying what its freshly loaded values have earned.

At that point a server-only issue with no matching client rule goes. An issue the client agrees
with carries on through the client's own answer, so a client rule failing on the same field keeps
its own message throughout.

`RefreshDebounce` (300 ms by default) is how long the re-check waits after your edit.
`Timeout.InfiniteTimeSpan` turns the re-check off, after an edit, a `Forget` call and a field
leaving the form alike. The server's answer then stands until the next submit or load of values,
except where a later reply, a `Forget` call or a reset takes it away first. Live checks still run,
and leave it standing.

`Forget` does not wait for any re-check. A page calls it after emptying a field in code
([the recipe](recipes.md#i-want-to-empty-a-field-in-code)). The reply's messages for each field the
call names go at once, its warnings and infos with its errors.

The reply's messages on the other fields stay until the whole-form re-check, which the call starts
just as your own edit would. That re-check runs after the `RefreshDebounce` wait (300 ms by default)
and replaces the reply, so a message only the server raised on another field goes then. With the
re-check turned off, those messages stay until the next submit, a load of values, a later reply the
form applies, a `Forget` naming their fields, or a reset.

The whole-form re-check replaces the reply only when an edit, a `Forget` call or a field leaving the
form came after the reply arrived. Two checks leave the reply standing because they know nothing the
reply does not: a re-check already waiting out `RefreshDebounce` when the reply lands, and any check
already running.

A field joining the form leaves the reply standing too, when no value was edited and no other field
left. A section the page opens after a reply, editing nothing and removing nothing, shows a message
only the server raised for a field in it, and the message stays. A checkbox input of the form's own
that opens the section (an `InputCheckbox`, say) is an edit. A step or a tab that replaces one
section with another removes fields. The re-check after either replaces the reply.

The form cannot see when your page sent the request unless the page marks it as it leaves, with
`MarkServerRequest()` ([the next section](#how-do-i-stop-a-late-reply-showing-over-newer-values)).
With the mark, the form drops a reply if, after the mark, it heard of a change, the page called
`Forget` for a field, the page loaded values, a component that renders a field arrived or left, or
the form was reset.

Without that mark, a reply stands until the next change, submit or load of values, even if the
visitor edited the field while it was on its way. An older save's reply arriving late stands in
place of a newer one, too. An unmarked reply sent before your page called `Forget` lands as well,
on the forgotten field as on any other.

Each apply replaces what the last one applied rather than piling onto it. The server's issues are
kept apart from the client's own answer. Applying a reply swaps the server's set outright and
changes nothing in that answer, so resubmitting the same or a corrected payload never leaves a stale
duplicate behind.

Why: [how the engine works: what replaces the server's answer](how-the-engine-works.md#what-replaces-the-servers-answer).

## How do I stop a late reply showing over newer values?

Mark the request as it leaves, and apply its reply with the mark. `MarkServerRequest()` on the form
returns a `ServerRequestMark`, which the sample takes just before it posts:

```csharp
var sentAt = _form!.MarkServerRequest();
var response = await Http.PostAsJsonAsync(_endpoint, _order);
```

<!-- Excerpt from `samples/Formidable.Sample/Pages/ServerRoundTrip.razor.cs` -->

The marked `ApplyServerIssues` overloads take the mark back with the reply. The form drops the reply
if, since the mark, the visitor changed a value, the page called `Forget` for a field, the page
loaded values, a component that renders a field arrived or left, or the form was reset. Any change counts, not only one to a field the reply
names, and a second component arriving for a field already on screen counts too.

A change counts once the form hears of it. An input that holds a change until focus leaves tells
the form only then. A text box does that, unless `UpdateOn="OnInput"` makes each keystroke count.
So a reply that lands while the visitor is still typing in such an input is not dropped.

On Blazor Server, the form hears of a change only once the browser's message about it reaches the
server. A reply that lands while that message is on its way is not dropped either.

Either way the reply applies, and its message shows beside the new text. The change then counts as
an edit made after the reply. So the reply's message stays until the whole form is re-checked,
[`RefreshDebounce`](options.md#refreshdebounce) after the change (300 ms by default), as with
[any edit](#what-happens-to-a-server-error-when-i-edit-the-field).

The kit's inputs (`FormidableInputText`, `FormidableInputDate` and the other `FormidableInput...`
components) wait for a handler of yours before they tell the form of a change. Which handler depends
on the input's [`UpdateOn`](options.md#updateon-per-input-not-a-formidableoptions-property) mode, which says when it tells the form:

- `OnChange`, the default for every kit input, the date input included: as the box's `change`
  event fires, after your `@bind-Value:after` handler.
- `OnInput`: on every `input` event (each keystroke in a text box), after your `@bind-Value:after`
  handler. A select has no separate `input` event, so under `OnInput` it behaves as `OnChange`.
- `OnBlur`: the value commits on `change`, and the form hears of it at the next blur, after your
  `@onblur` handler.

If the visitor presses Submit while your input's handler is still awaiting (a lookup, say), the
mark your send handler takes comes before the change counts. The reply is then dropped, although
the request carried the change.

To keep that reply, let the handler start its lookup and return without awaiting it, so the form
hears of the change at once. Or apply that form's replies through an unmarked overload, which
applies every reply, a late one included. Blazor's own inputs (`InputText`, `InputDate` and the
rest) tell the form at once, whatever your handler awaits.

A dropped reply changes nothing: no message, no focus move, and the form does not count it as a
submit. The call then returns `false`, so the page can leave its own status line alone:

```csharp
if (_form!.ApplyServerIssues(problem, sentAt))
{
    _status = "Server rejected the order — its verdict is now inline.";
}
```

<!-- Excerpt from `samples/Formidable.Sample/Pages/ServerRoundTrip.razor.cs` -->

A reply the form does not drop applies exactly as an unmarked reply does, and the call returns
`true`. So overlapping saves sort themselves out: when the visitor changed something between
two sends, the older send's reply is dropped whichever arrives first. With no change between them,
both replies describe the same values.

An accepted request brings back nothing to apply, so the form has nothing to drop. To tell whether
the form has moved since the request the server accepted left, pass its mark to
`IsCurrent(sentAt)`. It answers `false` once anything that drops a marked reply has happened since
the mark, and it changes nothing itself. The default mark marks nothing, so it is never current.
The sample's status line asks as the accepted reply lands:

```csharp
_status = _form!.IsCurrent(sentAt)
    ? "Server accepted the order."
    : "An older send was accepted; the form has moved since.";
```

<!-- Excerpt from `samples/Formidable.Sample/Pages/ServerRoundTrip.razor.cs` -->

The sample also numbers its sends, so an accepted reply to a send that a later one has overtaken
leaves the status line alone.

Your send handler may add or remove rows before it posts, as the sample's `Normalize()` drops blank
lines. Let that change render before you take the mark, because a row arriving or leaving after the
mark drops the reply. `MarkServerRequest()` on `FormidableForm` or `FormidableValidator` first takes
in any row change that has already rendered, so that change counts as made before the mark. The
unmarked overloads apply every reply, whenever it arrives.

Blazor renders the page when the send handler first awaits, so a row change made before that
`await` has rendered by the time the handler goes on. One `await Task.Yield()` before the mark is
then enough, and the sample drops blank lines and yields once before it marks. A row change made
after an earlier `await` renders only once something asks for a render, so call
`StateHasChanged()` before that yield.

A row change that renders after the mark drops the reply, even one that rendered only a moment
before the reply landed. The marked `ApplyServerIssues` overloads on `FormidableForm` and
`FormidableValidator` take such a change in before they decide. Their `IsCurrent` answers `false`
while such a change waits, and takes nothing in itself.

`FormidableValidator` has the same `MarkServerRequest()`, `IsCurrent` and `ApplyServerIssues`
members as `FormidableForm`. The engine behind either component's `Engine` property has
`MarkServerRequest()` and `IsCurrent` too. Its marked `ApplyServerIssues` takes issues rather than
the problem, so hand it `problem.ToIssues()`. Neither `FormidableValidator` nor the engine moves
focus when it applies. The engine's own `MarkServerRequest()` and marked `ApplyServerIssues` take
no row change in first, and the engine's `IsCurrent` counts a row change only once the component
has taken it in. So mark, ask and apply through the component when your send adds or removes rows.

Why: [how the engine works: what replaces the server's answer](how-the-engine-works.md#what-replaces-the-servers-answer).

## Does applying a reply count as a submit?

Yes. An apply is treated as a submit's verdict arriving late, so it sets `HasSubmitted`, and a
page whose only validation is server-side reaches the submitted state through this call alone.
From then on every committed edit re-checks the whole form after `RefreshDebounce`, which is what
keeps the summary truthful for fields the edit never named. A field that was waiting for submit
(`WaitForSubmit`) answers live from then on too.

An apply is also a disclosure event for the fields it shows: a client error the form has already
found for those fields surfaces alongside the server's, and those fields go under the same watch a
blocked submit puts its fields under: their answer keeps showing, rendered or not, until a submit
passes, the form is reset or the page calls `Forget` for the field
([Disclosure](disclosure.md#why-is-it-still-showing-and-when-does-it-clear)).

The form's last check of every field can be older than the visitor's latest change. A field the
reply reveals then shows only the server's answer, and any message from its own live check, until
the form has checked the values it now holds.

The exception is a field the form already watches for the reply's kind of message
([Disclosure](disclosure.md#why-is-it-still-showing-and-when-does-it-clear)). For a reply that
brings it an error, that is a field a blocked submit or an earlier reply showed an error on. For a
reply that brings only a warning or an info, it is a field a submit or an earlier reply showed any
message on.

Such a field keeps the form's own answer beside the reply's. Any other field holds back the form's
whole answer, its warnings included, so a warning the form showed there leaves while the reply's
error shows.

To check the values those fields now hold, the reply asks for a whole-form re-check, due at once
rather than after `RefreshDebounce`. It asks for none when a check already on its way will answer
for those fields (a submit that is running, say), or when the form's last check could not finish.
The re-check leaves the reply standing unless an edit, or a field leaving the form, comes after the
reply and before the re-check starts.

A live check or a load of values still running when the reply's re-check comes due is never
cancelled for it: the re-check waits for that check to end, and then for
[`RefreshDebounce`](options.md#refreshdebounce). Behind `TrackFormValidity`'s validity check of the
same values, it waits for that check and then comes due at once, unless that check throws.

A `RefreshDebounce` of `Timeout.InfiniteTimeSpan` turns the reply's re-check off as well. The fields
showing the reply's answer alone then wait for the next submit or load of values, or for a live
check that runs the same rules as a submit.

An apply also takes down the form's [fault message](options.md#validationfaultmessage) (the message
a check that threw leaves standing), whatever the client is doing. A verdict has arrived to stand in
for the one that check could not finish.

Why: [how the engine works: what an apply writes](how-the-engine-works.md#what-an-apply-writes).

## Why did focus move when I applied the reply?

Because `FormidableForm.ApplyServerIssues` treats a rejection the way a blocked submit is treated.
A payload carrying an error lands the visitor on the first error on the page, not necessarily the
one just applied, under the same `FocusFirstErrorOnInvalidSubmit` switch (`true` by default) a
blocked client submit uses ([Component kit](component-kit.md#formidableformtmodel)). When the
form's own message explains the block, that message is the first error, and focus lands on the
form. A payload with no error in it moves nothing, since nothing about it was rejected.

[`Engine.ApplyServerIssues(...)`](engine-reference.md#iformidableengine) is the quiet path for an
apply nobody just asked for, and
`FormidableValidator`'s two overloads are quiet too. Attach mode does focus a blocked submit's first
error, through its own `ValidateForSubmitAsync()`, but the round trip is the page's own, so what
happens after a rejection is the page's to choose. `FocusFirstErrorAsync()` on the validator is how
it chooses the same move, once the applied verdict is on screen. The call can follow the apply
directly, with nothing awaited in between.

Why: [how the engine works: read order](how-the-engine-works.md#read-order).

## How does a 400 reach the client, and what shape must it have?

As a 400 `ValidationProblemDetails` whose `errors` dictionary is keyed by the property-path format
the client uses (`Items[0].Sku`) and whose `advisories` extension carries every non-error issue from
the same report. Two of its members are Formidable's to decide; the envelope around them belongs to
whichever half of the framework built it.

On the client, closing the loop is two calls. Deserialize the 400 body into
`FormidableValidationProblem`, one type in the core package, through
`FormidableValidationProblemJsonContext.Default.FormidableValidationProblem`; then hand the
result to `FormidableForm.ApplyServerIssues`. That method takes either payload, on `FormidableForm`
and on `FormidableValidator` alike: a deserialized `FormidableValidationProblem`, or a sequence of
`ValidationIssue`, which `ToIssues()` produces by flattening the payload, every error entry first and
then the advisories.

Each payload has an unmarked overload and one that also takes a
[mark](#how-do-i-stop-a-late-reply-showing-over-newer-values). The engine's own methods take the
sequence. The unmarked apply enumerates it exactly once, and a marked apply at most once.

A reply that arrives after the form or the validator has been disposed is dropped: on either root
the call does nothing and throws nothing (a marked apply returns `false`), so the handler that
awaited the request needs no check that the form is still there. A `null` reply still throws
`ArgumentNullException`, disposed or not.

That first call names generated JSON metadata rather than the plain generic `ReadFromJsonAsync<T>()`
because a WebAssembly Release publish runs the trimmer, and trimmed output cannot deserialize the
type by reflection: it throws `NotSupportedException` when it tries. The metadata takes its options
from `JsonSerializerDefaults.Web`, which is what the generic call applies, so the body reads the
same way either side of a trim.

The severity is the server's to set. An error lands on its field as an error, the one severity that
blocks a submit: it marks the field `formidable-invalid` and reaches the `EditContext`'s message
store. A warning or an info lands on the same field as an advisory: visible in Formidable's own
message components and in the summary, painting `formidable-warning` or `formidable-info` once the
field has been touched or modified, blocking nothing and never reaching that store.

An error arrives carrying a path and a message and nothing else, because the `errors` dictionary has
nowhere to put more. An advisory (a `ValidationProblemAdvisory`) carries its path, its message and
its severity name, and optionally a code and a display name.
[The wire contract](#the-wire-contract) below has the JSON, the members and the tolerance rules.

## What if the 400 is not Formidable's?

Then the parse is where the page finds out, and a guard around it is what keeps the visitor from
meeting an exception. A 400 says the request was rejected, not who rejected it: a reverse proxy, an
API gateway or a WAF in front of the endpoint answers with its own HTML page or its own JSON.
`Content-Type` will not tell the page first, because `ReadFromJsonAsync` reads the body whatever
media type the header names, so an HTML page labelled `application/json` throws exactly as an
unlabelled one does.

| What comes back | What the parse does |
|---|---|
| a body that will not deserialize into the type at all (an HTML page, a line of plain text, an empty body, or JSON whose members conflict with it) | throws `JsonException` |
| a header naming a character set the runtime does not have (`windows-1252` and `Shift_JIS` both throw, where `utf-8` and `iso-8859-1` are read) | throws `InvalidOperationException` |
| the JSON literal `null` | throws nothing: it deserializes to `null`, which `ApplyServerIssues` rejects with `ArgumentNullException` |

Inside a Blazor event handler each of those is an unhandled exception: the page's error UI on
WebAssembly, a faulted circuit on Server. So the parse belongs inside a `try`, a `null` result
counts as no verdict, and the page says so in its own words rather than through the framework's.

Catch what the parse can throw, not only what a foreign body causes. The sample below adds
`NotSupportedException`, which a read that does not name the generated metadata raises under
trimming, so no way of failing reaches the visitor as a crash.

Deserializing is a shape check, not a verdict check. A gateway's own JSON deserializes happily into
a problem carrying no errors and no advisories, and applying that replaces whatever the last
response left on screen with nothing, which reads as a rejection with no reason given. The sample
below posts to its own API, so it stops at the shape; a page in front of infrastructure it does not
control has the emptier case to weigh too.

Not applying does not clear the last verdict, and that cuts both ways. An unreadable response is no
evidence the previous one stopped being true, so wiping the messages a visitor is working through
would cost them their only reasons. A corrected resubmission that comes back unreadable leaves those
same reasons standing under a status line that reads as current. A page that would rather show
nothing than risk showing something stale hands `ApplyServerIssues` an empty sequence, which swaps
the server's answer for nothing.

The sample deliberately skips client-side submit validation so the round trip is visible end to end:
press Send and the server's 400 lands on the exact fields.

```csharp
private async Task Send()
{
    // Normalizing before the POST keeps the client's line list identical to what the
    // server validates (its filter normalizes too) - so issue paths always match rows.
    var lines = _order.Lines.Count;
    _order.Normalize();
    if (_order.Lines.Count != lines)
    {
        // A dropped line leaves the form at the next render, and a field that leaves after
        // the mark below drops this send's reply. Yielding once lets that render happen
        // first, so the mark describes the rows the server's paths will name.
        await Task.Yield();
    }

    var send = ++_latestSend;

    // The mark records where the form stands as the order leaves. If the visitor changes a
    // field, or a line comes or goes, before the reply arrives, the form drops the reply
    // instead of showing it over values it was never about.
    var sentAt = _form!.MarkServerRequest();
    var response = await Http.PostAsJsonAsync(_endpoint, _order);

    if (response.IsSuccessStatusCode)
    {
        // An accepted order brings back nothing for the form to show or drop, so the page
        // asks the form whether anything has changed since this send left. When the visitor
        // has changed a field, or a line has come or gone, the order the server accepted may
        // not be the one on screen, and the status line says so. A reply to a send that a
        // later send has overtaken writes nothing: the status line describes the latest send.
        if (send != _latestSend)
        {
            return;
        }

        _status = _form!.IsCurrent(sentAt)
            ? "Server accepted the order."
            : "An older send was accepted; the form has moved since.";
        return;
    }

    // A 400 says the request was rejected, not that the endpoint is what rejected it. A
    // reverse proxy, a gateway or a WAF in front of it answers with its own HTML page or its
    // own JSON, and the parse reads the Content-Type header's character set as well as the
    // body, so either can be something it cannot make sense of. The JSON literal null throws
    // nothing and deserializes to nothing at all. A rejection the page cannot read is still a
    // rejection, and none of these is an exception the visitor should meet.
    FormidableValidationProblem? problem;
    try
    {
        // The generated metadata, not the plain generic overload: publishing a WebAssembly
        // app in Release runs the trimmer, and trimmed output cannot deserialize the type by
        // reflection. The guard below catches that refusal too rather than let it reach the
        // visitor.
        problem = await response.Content.ReadFromJsonAsync(
            FormidableValidationProblemJsonContext.Default.FormidableValidationProblem);
    }
    catch (Exception ex)
        when (ex is JsonException or InvalidOperationException or NotSupportedException)
    {
        problem = null;
    }

    if (problem is null)
    {
        // The last verdict stays on screen. An unreadable response is no evidence that it
        // stopped being true, and the reverse case is real too: a corrected resubmission that
        // comes back unreadable leaves the old reasons standing under the new status line. A
        // page that would rather show nothing hands ApplyServerIssues an empty sequence here.
        _status = "Rejected — but the response is not a verdict this page can read.";
        return;
    }

    // One call for the whole verdict: every issue lands on the field it names, at the
    // severity it carries, so the page needs no advisory plumbing of its own. Each call
    // replaces the previous server verdict, and a reply to an order the visitor has since
    // changed is dropped, so a corrected resubmission cannot leave a stale one behind, even
    // when the older reply arrives last. A dropped reply leaves the status line as it was.
    if (_form!.ApplyServerIssues(problem, sentAt))
    {
        _status = "Server rejected the order — its verdict is now inline.";
    }
}
```

<!-- Source: `samples/Formidable.Sample/Pages/ServerRoundTrip.razor.cs` -->

## Why did a server error show on a field that is not on screen, while its warning did not?

Because the server judged what was actually submitted, and an error that blocks the save has to
reach the user whether or not the client rendered its field. Errors reach the form's fields the
moment `ApplyServerIssues` runs, with no check that anything renders the field. Only a
`DisclosureOverride` returning `false` hides one.

On a form with no summary, an off-screen field's server error shows nowhere, unless a message
component for that field is still on screen. So when no field the reply names is on screen, and no
other error shows there, the form's own message explains the block, as it does for a blocked submit
([Disclosure](disclosure.md#why-is-the-submit-blocked-with-no-message-in-sight)).

Advisories in the same payload (its warnings and infos) are shown or hidden by the test the
client's own advisories take. A `DisclosureOverride` settles it in either direction. Where none
speaks, an advisory whose field is on screen shows there, and one whose field is not is dropped. An
advisory blocks nothing, so hiding one strands no verdict.

Reporting is where the two part company. A dropped advisory here is named by the suppressed-issue
diagnostic, where one a submit drops reaches nothing at all (no Trace line, no logged warning, no
`SuppressedIssueDiagnostic` callback).
[Disclosure](disclosure.md#why-did-a-server-error-show-on-a-hidden-field) has the same answer from
the disclosure side.

Why: [how the engine works: which issues an apply lands](how-the-engine-works.md#which-issues-an-apply-lands).

## Why did the same warning show once when both sides sent it?

Because it is one warning said twice, and the client's copy is the one that shows. Both sides
usually run the same validator, so the same advisory often arrives twice: once from the client's own
submit and once from the response. It shows once, as the client's copy.

The two count as one only on identical message text at the same severity, so a client and a server
phrasing the same advisory differently show both. Keeping the two sides' message resources in step
is the consumer's job, the same way keeping their rules in step is. A payload carrying the same
message twice for one field at one severity lands it once, for the same reason: a reader has no use
for it twice.

Why: [how the engine works: how a server copy folds into the client's](how-the-engine-works.md#read-order).

## Why does a native `ValidationMessage` show a server error but not its warning?

Because the `EditContext`'s message store carries errors only, at no severity it can express, and
collapses repeats by its own rule rather than the one the engine's issue reads (`GetIssues` and
`GetVisibleIssues`) use. A server error reaches it. An advisory never does, and the page writes no
advisory plumbing of its own: a warning or an info shows in Formidable's own message components and
in the summary instead.

The message store exists so a page that already renders a native `ValidationSummary` or
`ValidationMessage`, or calls `GetValidationMessages` directly, keeps working without swapping in
Formidable's own summary and message components. It is rebuilt from the same answers the engine's
own reads give, whenever one of them changes, so a native component reads the same answer
`FormidableFieldMessage` does, as far as the message store is able to carry it.

What the message store does not carry is the curated reading experience. Severities, disclosure,
document order and focus are what Formidable's own summary and message components provide, by
reading the engine directly rather than the message store.

Why: [how the engine works: what the message store carries](how-the-engine-works.md#the-message-store-projection).

### Why does a form with no Formidable components still see its errors?

Because the message store takes the errors each channel shows and asks nothing further about
registration (whether a component has told the form its field is on screen). A field the submit
channel is watching keeps its entry there after it leaves the page, until a later check answers for
it again.

By default the live channel shows an engaged field's error (a field changed by the visitor or engaged by a load of values) whether or
not anything renders it. The exception is a field a component renders with `WaitForSubmit`, which
holds it until a submit or server reply has answered.

That live default matters most to a form with no Formidable components at all: nothing registers
its fields, so a registration-gated live channel would leave that page's own errors out of the only
surface it reads. A page that wants the narrower behaviour opts into it with
[`FormidableOptions.LiveDisclosure`](options.md#livedisclosure), which moves every surface together
rather than splitting them.

## What can a body I did not write do when I apply it?

Less than a hostile shape might suggest, and one thing worth knowing about. `ToIssues()` reads a
null or unknown value as something harmless rather than throwing: a null collection as empty, a null
path as the model-level path, a null message as empty, a severity no `ValidationSeverity` member
defines as `Warning` ([Tolerance for a foreign payload](#tolerance-for-a-foreign-payload) below has
the table). Tolerance covers the shapes that survive the parse, never the ones that fail it
([above](#what-if-the-400-is-not-formidables)).

A response's paths are read against the live model. Formidable's own adapters send the validator's
own paths, but the apply assumes nothing about where a body came from: an invented path is read
segment by segment for as long as the model has members to match.

Those reads happen wherever the component runs: the visitor's own machine in a WebAssembly app,
the server in a Blazor Server circuit. On a circuit, a segment landing on a getter with a side
effect (an EF navigation property that lazy-loads) is a database query.

Why: [how the engine works: how a path resolves to an object](how-the-engine-works.md#the-walk).

## What do `Validate<TModel>()` and `[Validate]` enforce, and when do they short-circuit?

Both run the same validator under a profile (`Submit` by default), normalize first where the model
implements `INormalizableModel`, and decide on the report. An error-severity issue short-circuits to
the 400 and the handler never runs. Warnings and infos never block on their own, because
`report.IsValid` is `true` whenever the report has no error-severity issues
([Severity](severity.md)): an all-warnings report falls straight through to the handler's own return
value, unmodified, and the report itself is not lost
([below](#what-is-the-report-in-httpcontextitems-for)).

`Validate<TModel>()` validates the endpoint's first non-null `TModel` argument. `[Validate]` validates
every action argument whose type has a registered validator, or exactly the types you name, and
aggregates every issue into one report before deciding: one 400 for the whole action, not one per
argument.

### What stops them from validating at all?

A wiring bug, or a body that never bound. What either refuses as wiring, it refuses on grounds no
request can influence. A handler that `Validate<TModel>()` finds no `TModel`-typed argument on
throws `InvalidOperationException` when the endpoint's request pipeline is built, and routing
materializes every endpoint before it can match a request, so the one mis-wired endpoint fails every
request to the application until it is fixed.

`[Validate]`'s `RequireValidator` (off by default) throws for an action that could never hand it
anything to validate, decided from the action's declared parameters: at model build for named
types, at model build and then the action's first request for discovery.

A declared body that bound to `null` is a different case, and the two adapters part company on it.
The minimal-API filter leaves the decision to the platform and enriches only a refusal it sees (by
default it sees none in a Native AOT app). Where MVC binds `null` and runs the action (a nullable
parameter under `[ApiController]`, any body parameter on a plain `Controller`), `[Validate]` skips
the argument. The tail has the rest:
[`Validate<TModel>()` on minimal APIs](#validatetmodel-on-minimal-apis) and
[the attribute on MVC](#validate-on-mvc).

## What is the report in `HttpContext.Items` for?

For reading the verdict after the decision has been made. Both adapters stash the report the moment
validation computes it, before the 400/pass-through decision, and `GetFormidableValidationReport`
reads it back anywhere the `HttpContext` is in reach: inside the handler a passing request went on to
run, or in middleware reading a rejection's severity detail without parsing the response body.

A report with no errors never blocks, so the wire contract has nothing to say about its warnings and
infos. The `advisories` extension exists on a 400 body only; when the report has no errors, both
adapters take the framework's ordinary success path and the handler's or action's own return value
passes through untouched. A handler that wants its 200 to say "saved, but note…" builds that
response itself, from the report the adapter already computed:

```csharp
var orders = app.MapGroup("/api/orders").Validate<RoundTripOrder>();
orders.MapPost("/", (RoundTripOrder order, HttpContext http) =>
{
    // Behind Validate<RoundTripOrder>() the report is always present here: the filter
    // validated before the handler could run.
    var report = http.GetFormidableValidationReport()!;
    return Results.Ok(new
    {
        accepted = true,
        lines = order.Lines.Count,
        // The same advisory shape the 400 path puts on its `advisories` extension, so the
        // client parses a "saved, but note…" 200 with the type it already has.
        advisories = ValidationReportProblemMapper.ToAdvisories(report)
    });
});
```

That `ToAdvisories` call is the same public mapping the 400 path uses, so a "saved, but note…"
response carries its warnings in the exact wire shape the client already parses into
`FormidableValidationProblem.Advisories`.

An MVC action does the same through its own `HttpContext` property; for `[Validate]` the report is
the aggregate across every validated argument. On a request no Formidable adapter validated the
accessor returns `null` (an endpoint outside the filter, say, or an action whose arguments resolved
no validator), so code shared across both kinds of route checks before reading.

## Does the server normalize before it validates?

Yes, where the model has a cleanup hook. Both adapters call `Normalize()` in place, on the exact
instance the framework already deserialized and bound, before handing that instance to
`ValidateAsync`. `Normalize()` mutates the object rather than returning a copy, so the instance the
validator checks is the instance the route handler or action runs against, normalized rather than
wire-deserialized. The hook is one interface a consumer model implements:

```csharp
public interface INormalizableModel
{
    /// <summary>Clears fields not applicable to the current selection state and strips empty collection rows.</summary>
    void Normalize();
}
```

<!-- Source: `src/Formidable/INormalizableModel.cs` -->

The sample's order model implements it to drop rows filled with only whitespace, keeping truly-empty
rows alone:

```csharp
public class RoundTripOrder : INormalizableModel
{
    public string Description { get; set; } = string.Empty;
    public List<OrderLine> Lines { get; set; } = [];

    public void Normalize()
    {
        // Whitespace-only SKUs are noise - drop those lines entirely. A genuinely empty
        // SKU ("") survives on purpose so NotEmpty can point at the row.
        Lines.RemoveAll(line => line.Sku.Length > 0 && string.IsNullOrWhiteSpace(line.Sku));
    }
}
```

<!-- Excerpt from `samples/Formidable.Sample.Shared/RoundTripOrder.cs` -->

Normalize on the client before the POST too, so the line list the client shows is the one the server
validates and every path in the reply matches a row on screen. Call `model.Normalize()` yourself, as
the sample's `Send()` does, or set [`NormalizeOnSubmit`](options.md#normalizeonsubmit) and the submit
normalizes before it validates
([Recipes](recipes.md#i-want-to-validate-on-the-server-and-show-its-verdict)).

## Do the filters cap how much a client can send?

No. Collection sizes are the host's job, not the validator's: both sample endpoints validate
whatever collection a client sends without capping how large it can get. The request body's size
limit is the only ceiling on `RoundTripOrder.Lines` or
[`/workout`](../samples/Formidable.Sample/Pages/Workout.razor)'s `EventRegistration.Attendees`, and
that page's own attendee-count rule is `Warning` severity ([Severity](severity.md)), so it never
blocks a submit by itself.

A real API should add an error-severity cap alongside the format rules already in place:

```csharp
RuleFor(x => x.Attendees).Must(a => a.Count <= 100).WithMessage("Too many attendees in one request");
```

Pair it with a request-size limit at the transport level too, such as Kestrel's `MaxRequestBodySize`
or the equivalent on a reverse proxy in front of it, because the rule above only runs once the body
has already been deserialized. Nesting depth is a different limit: MVC's own two caps stop a deep
request before `[Validate]` runs, and `[Validate]` adds none of its own
([The 400's envelope on MVC](#the-400s-envelope-on-mvc)).

## The wire contract

A rejected request returns a 400 `ValidationProblemDetails`. Two of its members are Formidable's to
decide, and the envelope around them belongs to whichever half of the framework built it.

`errors` is the standard dictionary, keyed by the same property-path format the client uses
internally (`Items[0].Sku`, and so on;
[Collections and row identity](collections-and-row-identity.md) has the format). `advisories` is an
extension beside it, carrying every non-error issue from the same report.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "Items[0].Sku": ["Required"] },
  "advisories": [
    { "path": "Description", "message": "Avoid hyphens", "severity": "Warning", "code": null, "displayName": "Description" }
  ]
}
```

The client-side shape of that body is one type in the core `Formidable` package,
`FormidableValidationProblem`. Deserialize an HTTP 400 into it through
`FormidableValidationProblemJsonContext.Default.FormidableValidationProblem`, then hand the result
to the form. That metadata takes its options from `JsonSerializerDefaults.Web` and needs no
reflection, so a trimmed publish reads the body too.

| Member | Type | What it holds |
|---|---|---|
| `Errors` | `Dictionary<string, string[]>` | the `errors` dictionary, paths to messages |
| `Advisories` | `List<ValidationProblemAdvisory>` | the `advisories` extension |
| `ToIssues()` | `IReadOnlyList<ValidationIssue>` | the payload flattened for the engine: every error entry first, one issue per message, then the advisories |

An error arrives carrying a path and a message and nothing else, because the `errors` dictionary has
nowhere to put anything more. An advisory is a record with room for four things beside its path:

| Field | Type | What it is |
|---|---|---|
| `Path` | `string` | property path in the client's format, e.g. `Items[0].Sku` |
| `Message` | `string` | the message to show |
| `Severity` | `string` | the `ValidationSeverity` member name, `"Warning"` or `"Info"` |
| `Code` | `string?` | optional machine-readable code |
| `DisplayName` | `string?` | optional user-facing field name |

### Tolerance for a foreign payload

`FormidableValidationProblem.ToIssues()` deliberately tolerates a null or hostile payload shape
rather than throwing. A foreign 400 body (a proxy, a gateway, a handwritten test double) can carry
explicit JSON nulls anywhere its shape admits one. The deserializer does not enforce
nullable-reference annotations, so the type's own property initializers guarantee nothing.

| What the body carries | What `ToIssues()` makes of it |
|---|---|
| a null `errors` or `advisories` collection | an empty one |
| a null message array under a key | no issues for that key |
| a null message inside such an array | an empty message |
| a null advisory entry | skipped, since it carries nothing to show |
| a null advisory path | `""`, the model-level path |
| a null advisory message | an empty message |
| a severity no `ValidationSeverity` member defines | `Warning` |
| `"Error"` as an advisory severity | `Warning`, because the `errors` dictionary is the only error channel |

Severity is parsed case-insensitively and then checked with `Enum.IsDefined`. A numeric string such
as `"99"` and a comma-joined list such as `"Info, Warning"` are undefined severities, so both land
as `Warning`.

Tolerance covers the shapes that survive the parse, never the ones that fail it. What to do about
those is [the guard around the parse](#what-if-the-400-is-not-formidables) above.

### The server-side mapper

`ValidationReportProblemMapper` in `Formidable.AspNetCore` turns a
[`ValidationReport`](engine-reference.md#validationreport) into the
`errors` dictionary and the `advisories` payload, and both adapters call it.

| Member | What it gives back |
|---|---|
| `ToErrorDictionary(report)` | the report's errors grouped by path, preserving issue order within each path |
| `ToAdvisories(report)` | the report's non-error issues, in issue order |
| `AdvisoriesExtensionKey` | `"advisories"`, the extension key `ToAdvisories`' result is attached under |

The mapper tolerates a null path and a null message exactly as the client does: a hand-rolled
`IModelValidator<TModel>` can hand back either, whatever the type's annotations say.

One shape it refuses. An issue carrying a `ValidationSeverity` value no member defines makes
`ToAdvisories` throw `ArgumentException` rather than write a number.

Both adapters reach that mapping only while building a rejection, so such an issue fails the 400 it
would have ridden. A report with no errors passes both of them unmapped, and the refusal then lands
wherever the report's advisories are next asked for (a handler building its own 200 from
`ToAdvisories`, say).

Nothing shipped can produce such a value, so it comes from a cast in a hand-rolled validator, and
the refusal is what tells its author.

**Messages can echo user input.** A FluentValidation message built with `{PropertyValue}` embeds the
field's own value into the response body verbatim.

`FormidableFieldMessage`, `FormidableCollectionMessage`, `FormidableModelMessage` and
`FormidableSummary` render every message as text, so nothing in the kit turns one into markup. A
consumer reading the same `errors`/`advisories` payload outside those components needs to do the
same: render each message as text, never interpolate it into HTML.

**Codes name the validator that failed.** Each advisory carries its issue's `Code`, which behind the
FluentValidation adapter is that failure's `ErrorCode`. The code FluentValidation supplies by
default is the name of the validator underneath: `EmailValidator`, `MaximumLengthValidator`,
`PredicateValidator` for a `Must`, and whatever a `PropertyValidator<T, TProperty>` of your own
returns from its required `Name`.

Those describe the implementation rather than the problem, and this body carries one to whoever
holds the response. The `errors` dictionary is paths to messages and nothing else, so a code rides
on an advisory or not at all. `WithErrorCode("...")` replaces one, and it attaches to the validator
it follows rather than to the rule: on a chain, each component needs its own, and the ones nothing
names keep the default.

## `Validate<TModel>()` on minimal APIs

`Validate<TModel>(profile?)` is an endpoint-filter extension with two overloads: one route handler
at a time, or every handler in a route group at once.

Both overloads default to `ValidationProfile.Submit` and install the same filter. The group overload
just attaches it to every endpoint the group defines, checking each handler's own signature for a
`TModel` parameter rather than sharing one answer across the whole group. Where a handler declares
more than one parameter of that type, only the first one that bound non-null is validated.

The filter normalizes, validates, then decides. Normalize runs only where `TModel` implements
`INormalizableModel`. An error-severity issue short-circuits to the 400 above; warnings and infos
never block on their own.

`report.IsValid` is `true` whenever the report has no error-severity issues, and warnings and infos
don't affect it (see [Severity](severity.md)). That is why an all-warnings report falls straight
through to the handler's own return value, unmodified. The report itself is not lost:
[the report in `HttpContext.Items`](#what-is-the-report-in-httpcontextitems-for) above shows the
handler reading it back.

Derived instances get the base-type guarantee for free here: the filter retrieves the argument by
`TModel`, fixed at the call site, so there is no runtime type to steer
([Which type an argument is validated as](#which-type-an-argument-is-validated-as) has MVC's rule).

### An endpoint with nothing to validate

A handler that `Validate<TModel>()` finds no `TModel`-typed argument on is a wiring bug, not
something a request can influence. The filter factory refuses it with an `InvalidOperationException`
when the endpoint's request pipeline is built, so no filter is ever installed for it.

Routing materializes every mapped endpoint before it can match any request. So one mis-wired
endpoint fails every request to the application until it is fixed, rather than hiding as a 500 on
the one broken route. A group carrying one fails route materialization as a whole, rather than
leaving that endpoint to 500 among working siblings.

There is no discovery mode here to silently skip a resolvable-but-unregistered validator either.
`GetRequiredService<IModelValidator<TModel>>()` throws on its own if `AddFormidable()` was never
called, so this side needs no equivalent to `[Validate]`'s
[`RequireValidator`](#strict-validator-resolution).

### A body bound to null

A declared `TModel` argument that bound to `null` is not a wiring bug, and the filter does not treat
it as one. Whether a missing body is acceptable is something the endpoint's own signature already
answers, and the platform reads that answer (nullability, a default value, an `[FromBody]`
`EmptyBodyBehavior`) before the filter is reached.

So the filter hands the decision back by calling `next`, exactly as if it were not installed.
Declare the parameter nullable and the handler runs with `null`, as it would with no filter in front
of it. Declare it non-nullable and the platform refuses the request itself.

The platform's own refusal is a bare 400 with `Content-Length: 0`, cause-blind even with
`AddProblemDetails()` and `UseStatusCodePages()` configured. Where the filter sees that refusal,
it replaces the empty body with a model-level error, through the same mapping every other rejection
in this document uses.

That message is `"A request body is required."` unless the call site named another one:
`Validate<TModel>(missingBodyMessage: ...)`. Passing null keeps the default; any other string is
used as given, which is where a localized application replaces it.

The filter replaces the body only where the platform is visibly the one refusing: an empty result
came back, a 400 stands on the response, and nothing has been written yet. Anything else (a
downstream filter's own 400, a response already on the wire) passes through untouched.

The filter never sees the refusal where ASP.NET Core's request delegate generator produced the
endpoint's request handling. That code answers a required body that failed to bind with the empty
400 before any filter runs, so `missingBodyMessage` goes unused. The generator is on by default in
an app that publishes with Native AOT or trimming, and in any app that sets
`EnableRequestDelegateGenerator` to `true`. A nullable parameter behaves the same either way: the
handler runs with `null`.

So to send a message for a missing body whether or not the generator is on, declare the parameter
nullable and answer `null` in the handler:

```csharp
using Microsoft.AspNetCore.Http.HttpResults;

app.MapPost("/orders", Results<Ok, ValidationProblem> (Order? order) =>
{
    if (order is null)
    {
        return TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            [""] = ["A request body is required."]
        });
    }

    return TypedResults.Ok();
})
.Validate<Order>();
```

The filter calls `next` for the `null`, so the handler's 400 goes out as written. It is the shape the
filter itself sends for a refusal it sees: one model-level error under the `""` path.

MVC lands somewhere else. For a nullable parameter under `[ApiController]`, and for any body
parameter on a plain `Controller`, it binds `null` and runs the action, so `[Validate]` has nothing
to validate and says nothing. `ModelState` stays valid for the nullable parameter and, on a plain
`Controller`, carries the platform's own required-body errors for a non-nullable one. Minimal APIs
decide more strictly than MVC does for a non-nullable parameter, and that difference is the
platform's rather than either adapter's.

## `[Validate]` on MVC

`[Validate]` is an `ActionFilterAttribute` usable on a method or a class. Without constructor
arguments it discovers which action arguments to validate by probing DI for a registered
FluentValidation `IValidator<T>`. Passed explicit types (`[Validate(typeof(Order))]`) it validates
exactly those argument types, regardless of how their `IModelValidator<T>` adapter is registered.

Placed on a class, `[Validate]` applies to every action on it. The sample uses exactly this shape,
with no explicit model types, relying on discovery:

```csharp
[ApiController]
[Route("api/agreements")]
[Validate] // class-level: every action's validatable arguments run the Submit profile
public class AgreementsController : ControllerBase
{
    [HttpPost]
    public IActionResult Create([FromBody] RoundTripOrder order) =>
        Ok(new { accepted = true, lines = order.Lines.Count });
}
```

<!-- Source: `samples/Formidable.Sample.Api/Controllers/AgreementsController.cs` -->

An action can bind more than one validatable argument. `[Validate]` runs normalize-then-validate on
every one of them and aggregates every issue from every argument into a single `ValidationReport`
before deciding whether to short-circuit. That is one 400 for the whole action, not one per
argument.

The merge is flat: the 400's `errors` dictionary keys each issue by its own property path with no
per-argument prefix, so two validated models sharing a property name land under one key.

`null` arguments are skipped entirely (neither normalized nor validated) and the aggregate's
`IsValid` gate runs once, after every argument has been through. The report is stashed before that
gate, so `GetFormidableValidationReport` reads back the aggregate whether the request went on to a
400 or to the action ([the report in `HttpContext.Items`](#what-is-the-report-in-httpcontextitems-for)).

None of the filter's own per-argument checks can throw over what a request bound or failed to bind.
The one strictness check that runs per request happens before any argument is looked at, and it
reads the action's declared parameters rather than its arguments.
[Strict validator resolution](#strict-validator-resolution) has both halves.

What can still throw is the consumer's own code. Each bound model's `Normalize()` runs, and then the
model is handed to the validator, dispatched without exception wrapping. So either hop's
data-dependent throw surfaces its own exception type, exactly as it would through the endpoint
filter's direct calls.

### Which type an argument is validated as

Every non-null action argument's type is resolved before it is validated, and the order matters:

| Tried | What happens |
|---|---|
| the parameter's DECLARED type, looked up on `ActionDescriptor.Parameters` by argument name | when it has a registered validator, it wins outright |
| the argument's own runtime type | tried only where the declared type resolves nothing, so a validator registered only for a derived type still runs |
| neither resolves one | the argument is skipped |

Where the action descriptor carries no matching declared parameter at all (a hand-built
`ActionDescriptor` outside MVC's own pipeline, say) the runtime type is used directly, with no
declared type to prefer.

A declared type that has a registered validator wins outright, which is what stops a request
choosing its own. `[FromBody] Order order` paired with a `[JsonPolymorphic]`/`[JsonDerivedType]`
hierarchy binds a *derived* instance to `order`, chosen by the body's own `$type` discriminator,
while the parameter stays declared as the base `Order`. Whatever `$type` picked, the base type's
registered validator is what runs.

One residual the order leaves: where nothing registered validates the declared type, the body's own
`$type` decides. The derived type's validator runs where one is registered, and the argument is
skipped silently where none is. Name the base type on the attribute (`[Validate(typeof(Order))]`)
to close it.

That is the recommended shape for any action that accepts polymorphic model binding. An explicit
type is validated as the declared type whatever the runtime type turns out to be, and a missing
`IValidator<Order>` for it throws rather than being skipped.

### Strict validator resolution

`RequireValidator` (default `false`) makes `[Validate]` throw `InvalidOperationException` when the
action could never hand the filter anything to validate. Two shapes reach it: an explicit
constructor type (`[Validate(typeof(Order), RequireValidator = true)]`) that matches no declared
parameter, and a parameter list nothing registered validates.

It is decided from the action's DECLARED parameters, which is what keeps it out of a client's reach:
an action's parameter list is fixed, where what a request happens to bind is not.

Where it is decided depends on whether you name the types:

| Mode | Decided | What it checks |
|---|---|---|
| explicit types | while MVC builds its application model, before the host serves anything | that some declared parameter could carry one of the named types; the message names the model type the attribute asked for |
| discovery | in two places (the model build, then the action's first request) | that the action declares parameters at all, then that some declared parameter type has a registered `IValidator<T>` |

The model build needs no startup hook. `[Validate]` carries its own convention, on a method and on a
class alike, so it needs no `AddControllers(options => …)` registration. A class-level
`[Validate(RequireValidator = true)]` is judged action by action.

Discovery mode needs a second place, because a registration is what makes a parameter validatable
and the model build has no container to ask. The first request to the action probes each declared
parameter type for a registered `IValidator<T>`.

Declared, not bound: the answer is the same on every request, so it is computed once per action, and
a dropped `AddValidatorsFromAssembly()` then fails every request to that action rather than quietly
validating nothing.

One shape is refused that the filter would otherwise have validated: a base-typed parameter whose
only registered validator is for a *derived* type. The filter reaches that at run time by falling
back to the bound argument's own type, which strict mode will not read.

**Naming the model types is the stronger mode.** It is answered entirely at model build, it admits a
base-typed parameter for a named derived model, and it is the same move that closes the polymorphic
residual above. A named type with no `IValidator<T>` throws pointing at `AddValidatorsFromAssembly`,
and an unwired adapter throws pointing at `AddFormidable()`.

Off by default: an action mixing validatable models with ordinary parameters (route values, query
strings, injected services) is free to declare no model at all, and that is not a misconfiguration.

### Profile string mapping

`[Validate]`'s `Profile` property is a string (`"Submit"` by default), resolved once per request
through `ValidationProfile.FromName`.

| The name | What it resolves to |
|---|---|
| `"Draft"` or `"Submit"`, matched case-insensitively | the built-in profile of that name, the same two the client uses (see [Profiles](profiles.md)) |
| any other single name | a custom profile shaped the same way `Submit` itself is built: default rules plus one ruleset with the same name |
| a blank name, or one joining several with `,` or `;` | refused loudly, throwing on every request to the action |

FluentValidation splits a joined name where a rule is *declared*, never where one is selected, so a
profile naming one would silently select nothing
([Profiles](profiles.md#how-do-i-pick-a-profile-on-the-server)).

The minimal-API filter takes a `ValidationProfile` value directly instead of a name string, because
an attribute argument has to be a compile-time constant and a `ValidationProfile` is built at
runtime.

So `[Validate(Profile = "Submit")]` and `Validate<Order>(ValidationProfile.Submit)` select exactly
the same rules. Read the string as the name of the profile the value names directly, and the same
pairing holds for `"Draft"` and for any custom profile name.

### The 400's envelope on MVC

Both adapters' `errors` come from the report, never through `ModelStateDictionary`. The MVC filter
asks the app's own `ProblemDetailsFactory` (which is what `ControllerBase.ValidationProblem()` uses)
for the envelope with an empty `ModelStateDictionary`, then puts the mapper's dictionary into
`Errors` directly.

That is where this filter's 400 picks up the trace identifier, the
`ApiBehaviorOptions.ClientErrorMapping` type link and any consumer factory's own additions.

No error passes through the `ModelStateDictionary`, so `[Validate]` caps neither how deep a model
nests nor how many issues it produces. MVC's own two caps stop a deep request first, both before any
action filter runs: its JSON formatter at `JsonOptions.MaxDepth` (32 on MVC, where minimal APIs read
System.Text.Json's own 64), its validation visitor at `MvcOptions.MaxValidationDepth` (32). Raise
both, and `[Validate]` adds no cap of its own.

Setting `Errors` directly is what keeps both adapters serving one dictionary.

**Two consumer seams see an empty `Errors` on this path.** The errors are out of the factory's
reach. An app's own `ProblemDetailsFactory` override receives the empty `ModelStateDictionary`, and
`ProblemDetailsOptions.CustomizeProblemDetails` runs inside the factory before the dictionary is
set.

Either sees that empty `Errors` where `TypedResults.ValidationProblem` shows the hook the full set
and asks no `ProblemDetailsFactory` for anything. So anything either derives from the errors (a
count, a log line) is derived from nothing, and an `Errors` entry either writes is replaced by the
mapper's dictionary.

Everything else either does, such as reading the request or adding an extension, lands on the
response as it does for the app's other 400s.

## Samples

[`/server`](../samples/Formidable.Sample/Pages/ServerRoundTrip.razor) and
[`samples/Formidable.Sample.Api/Program.cs`](../samples/Formidable.Sample.Api/Program.cs) for the
Minimal API endpoint, with its MVC twin at
[`samples/Formidable.Sample.Api/Controllers/OrdersController.cs`](../samples/Formidable.Sample.Api/Controllers/OrdersController.cs).
The page's endpoint picker posts to either one, with a caption under the radios naming the live URL,
so the two 400s are traceable to their source.

[`samples/Formidable.Sample.Api/requests.http`](../samples/Formidable.Sample.Api/requests.http) has
ready-made requests against both endpoints for use outside the browser.

Run the API first (`dotnet run --project samples/Formidable.Sample.Api`), then open `/server` in the
Blazor sample and press "Send to server". Pressing Enter does nothing while the form shows more than
one text box, as it does when it opens: it has no submit button, so the browser never submits it. A
send that drops every line leaves one text box, and Enter in it then runs the client-side submit the
page otherwise skips.
