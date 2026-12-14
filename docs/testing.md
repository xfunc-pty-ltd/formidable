# Testing

**You should already know:** how to wire up a form end to end ([Quickstart](quickstart.md)). This
page assumes you already have something worth testing, not how to build it.

Formidable's suite draws a line between two tiers. One is unconditional and fast enough to run on
every save. The other drives a real browser and runs only when asked, because a suite nobody can run
in ten seconds is a suite that stops getting run.

Neither tier judges colour, contrast or native control chrome. Those want a human's eyes, which is
what the checklist at the end of this page is for.

This page covers two audiences. [Testing your forms](#testing-your-forms) is the section for the
tests you write over a form you built. Everything else is this repo's own suite, the commands below
included: its two tiers, what each one covers, and the gate a release has to pass.

## Need to know

Two commands cover almost everything:

```bash
dotnet test                    # unconditional tier
FORMIDABLE_E2E=1 dotnet test   # adds the browser tier
```

The first is what CI and every PR run. The second is what a maintainer runs by hand before tagging a
release (see [The release gate](#the-release-gate) below). Both should report zero failures before
you trust a change.

A plain run also reports some tests as *skipped* rather than run, and that is expected. Skipped
there means the browser tier, gated behind `FORMIDABLE_E2E`. A handful of docs-capture utilities sit
further behind `FORMIDABLE_CAPTURE` (see [Browser tests](#browser-tests-env-gated)).

What is not expected is a run reporting fewer tests than usual. That is a signal an environment
variable or a build step didn't do what it was supposed to, not that the suite shrank on its own.

A PR is expected to pin new behaviour with a test at the tier that would actually exercise it: unit
or bUnit for engine and component logic, browser for anything only a real rendered page can show. A
PR should also leave the plain suite green and the Release build clean.

See the [contributing guide](../CONTRIBUTING.md) for dev setup and the full PR checklist, and
[Recipes](recipes.md) for a task-oriented index of *behaviour* rather than tests.

## Testing your forms

Two layers cover almost all of the tests you write over a form you built: the rules without a
renderer, and the rendered form under bUnit. The third thing worth knowing is how to wait for an
answer that arrives asynchronously.

### The rules, without Blazor

A validator is a plain FluentValidation class and a profile is a value you pass, so the rules answer
to a test with no renderer anywhere in it:

```csharp
var validator = new FluentValidationModelValidator<Brief>(new BriefValidator());
var blank = new Brief();

var draft = await validator.ValidateAsync(blank, ValidationProfile.Draft);
var submit = await validator.ValidateAsync(blank, ValidationProfile.Submit);

Assert.True(draft.IsValid);                             // a blank draft is fine
Assert.Contains(submit.Errors, i => i.Path == "Title"); // submitting it is not
```

`IModelValidator<T>` is the seam the engine validates through, so a test driving it directly runs
exactly what a form runs. One profile at a time is the pairing worth pinning: a presence rule stays
quiet under `Draft` and blocks under `Submit`.

[`ValidationReport`](engine-reference.md#validationreport) splits the answer by severity: `Errors`,
`Warnings`, `Infos`, and `Advisories`
for every non-error issue (warnings, infos, and any severity outside those two). `IsValid` counts
errors only, so a warning-only report is valid. `ValidationIssue.Path` is FluentValidation's own
property path, indexes included (`Lines[0].Sku`).

All of that lives in the core `Formidable` package, which has no Blazor dependency, so a plain xunit
project referencing it is enough. Resolve `IModelValidator<T>` from a container if the test already
has one; `new FluentValidationModelValidator<T>(...)` is the shortcut when it doesn't.

### The form, under bUnit

The kit renders under [bUnit](https://bunit.dev) like any other component set. Three of its services
talk to JavaScript, so a component test supplies its own stand-ins for them: register the doubles
*before* `AddFormidableBlazor()`, which respects registrations that are already there.

```csharp
public class SignupFormTests : BunitContext
{
    private readonly RecordingFocusService _focus = new();       // your recording doubles
    private readonly RecordingDomValueSync _domSync = new();
    private readonly RecordingFieldOrderService _order = new();

    public SignupFormTests()
    {
        Services.AddSingleton<IFormidableFocusService>(_focus);
        Services.AddSingleton<IFormidableDomValueSync>(_domSync);
        Services.AddSingleton<IFormidableFieldOrderService>(_order);
        Services.AddFormidableBlazor();
        Services.AddSingleton<IValidator<Signup>>(new SignupValidator());
    }

    [Fact]
    public async Task Blocked_submit_shows_the_message_where_the_field_renders()
    {
        var cut = Render<SignupPage>();

        await cut.InvokeAsync(() => cut.Find("form").Submit());

        cut.WaitForAssertion(() =>
            Assert.Contains("Name is required", cut.Find("ul.formidable-message-list").TextContent));
    }
}
```

Find a field's own element by the id the kit gives it, `FormidableFieldId.For(field)`, rather than
by an attribute it carries. The `<form>` carries `aria-describedby` too, pointing at the list
`FormidableModelMessage` renders, so a selector such as `[aria-describedby]` matches the form before
any input.

The three seams, and what a double over each one buys:

| Seam | What needs it | What a double makes assertable |
|---|---|---|
| `IFormidableFocusService` | `FormidableSummary` injects it outright, so a form rendering a summary needs *something* there. Register this one first. | Which field a focus move landed on — a blocked submit makes one under `FocusFirstErrorOnInvalidSubmit`, unless something says otherwise. |
| `IFormidableDomValueSync` | `FormidableInputNumber` and `FormidableInputDate` both inject it and call it on blur. | The blur-time write back to the element. |
| `IFormidableFieldOrderService` | `FormidableForm` asks it for the document order its summary lists issues in. | An order stated without a document, and with it both the issue order and the field a blocked submit focused. |

`FormidableForm` asks for a reading order after any render that changed its registered fields, and
again, with no render, whenever a browser-side observer reports that the existing elements moved.

The order seam speaks fields rather than element ids in both directions, so a double states its
answer in the same currency the assertions are written in:

```csharp
public ValueTask<IReadOnlyList<FieldIdentifier>?> OrderAsync(IReadOnlyList<FieldIdentifier> fields)
```

Three details make a double behave like the real thing:

- The request always carries the model-level field (a `FieldIdentifier` with an empty `FieldName`)
  alongside the registered ones. So a form with no fields at all still asks, and the list a double
  is handed can hold nothing else.
- A returned `null` means "no order could be resolved" and the form retries it on a later render. An
  empty list is the settled answer that none of these fields are on the page, so a double exercising
  the retry has to be able to say the first without saying the second.
- A field the double leaves out of its answer sorts after every field it names, which is the shape
  of an unrendered field.

Formidable's own tests use the three doubles below, and you can copy each one into your test
project whole where nullable reference types and implicit usings are on (a new `dotnet new xunit`
project has both).

`RecordingDomValueSync` is the smallest (twenty lines recording every call) and needs
`using Formidable.Blazor;`:

```csharp
/// <summary>
/// Stands in for the service that writes a field's value back to its element through
/// JavaScript. The kit's number and date inputs call it when they lose focus, and this double
/// records each call.
/// </summary>
public sealed class RecordingDomValueSync : IFormidableDomValueSync
{
    /// <summary>Each call's element id and value, one entry per call, in order.</summary>
    public List<(string ElementId, string? Value)> Calls { get; } = [];

    /// <summary>Runs inside each call, so a test can see its order among other handlers.</summary>
    public Action? OnSync { get; set; }

    public ValueTask SyncValueAsync(string elementId, string? value)
    {
        Calls.Add((elementId, value));
        OnSync?.Invoke();
        return ValueTask.CompletedTask;
    }
}
```

<!-- Excerpt from `tests/Formidable.Blazor.Tests/Fixtures/RecordingDomValueSync.cs` -->

`RecordingFieldOrderService` is the same shape with an answer to hand back, and needs
`using Formidable.Blazor;` and `using Microsoft.AspNetCore.Components.Forms;` (for
`FieldIdentifier`):

```csharp
/// <summary>
/// Stands in for the service that reads the fields' document order through JavaScript. It records
/// each request, and answers with <see cref="Result"/> when that is set, or otherwise with the
/// fields it was handed, reversed.
/// </summary>
public sealed class RecordingFieldOrderService : IFormidableFieldOrderService
{
    /// <summary>The field lists the form asked about, one entry per request, in order.</summary>
    public List<IReadOnlyList<FieldIdentifier>> Requests { get; } = [];

    /// <summary>The order to answer with, or null to answer with the request reversed.</summary>
    public IReadOnlyList<FieldIdentifier>? Result { get; set; }

    /// <summary>Thrown instead of an answer, to stand in for a browser call that failed.</summary>
    public Exception? Fault { get; set; }

    /// <summary>
    /// Clears <see cref="Fault"/> after it is thrown once, so the next request is answered.
    /// </summary>
    public bool FaultOnce { get; set; }

    /// <summary>
    /// Answers <see langword="null"/> (no order could be resolved) to the next request that
    /// <see cref="Fault"/> does not throw on, then answers as usual. An unset <see cref="Result"/>
    /// differs: it still answers with an order.
    /// </summary>
    public bool AnswerWithNothingOnce { get; set; }

    public ValueTask<IReadOnlyList<FieldIdentifier>?> OrderAsync(IReadOnlyList<FieldIdentifier> fields)
    {
        Requests.Add(fields);

        if (Fault is { } fault)
        {
            if (FaultOnce)
            {
                Fault = null;
            }

            throw fault;
        }

        if (AnswerWithNothingOnce)
        {
            AnswerWithNothingOnce = false;
            return ValueTask.FromResult<IReadOnlyList<FieldIdentifier>?>(null);
        }

        return ValueTask.FromResult<IReadOnlyList<FieldIdentifier>?>(Result ?? fields.Reverse().ToList());
    }
}
```

<!-- Excerpt from `tests/Formidable.Blazor.Tests/Fixtures/RecordingFieldOrderService.cs` -->

`RecordingFieldOrderService` also carries a fault it throws instead of answering (`Fault`), and a
one-call no-order answer (`AnswerWithNothingOnce`), so the retry after either is observable. Make
`Fault` one of the exceptions a failed browser call raises, such as `JSDisconnectedException`.
Those are the only ones the form catches when it asks for the order, and after one it keeps the
order it had.

`RecordingFocusService` is the same shape again over `FocusAsync`, and needs the same two `using`
lines as the order double:

```csharp
/// <summary>
/// Stands in for the focus service that calls JavaScript. It records every request, and answers
/// each one with <see cref="Lands"/>.
/// </summary>
public sealed class RecordingFocusService : IFormidableFocusService
{
    /// <summary>The fields focus was asked for, one entry per request, in order.</summary>
    public List<FieldIdentifier> Requests { get; } = [];

    /// <summary>
    /// What every request answers, where true means the field's element took focus. Set it to
    /// false to stand in for an element that is missing or will not take focus.
    /// </summary>
    public bool Lands { get; set; } = true;

    /// <summary>
    /// Runs inside each request, before it answers. A test that reads the page here sees it as it
    /// was when focus was asked for, not as it is once the call that started the request (a
    /// blocked submit, say) has returned.
    /// </summary>
    public Action<FieldIdentifier>? OnFocus { get; set; }

    public ValueTask<bool> FocusAsync(FieldIdentifier field)
    {
        Requests.Add(field);
        OnFocus?.Invoke(field);
        return ValueTask.FromResult(Lands);
    }
}
```

<!-- Excerpt from `tests/Formidable.Blazor.Tests/Fixtures/RecordingFocusService.cs` -->

A double written today also keeps compiling as Formidable grows. A member added after v1 to any
interface a consumer implements (these three seams and
[`IFormidableEngine`](engine-reference.md#iformidableengine) among them) carries a
default implementation. Until a double overrides it, it answers a conservative default: nothing took
focus, no order could be resolved, nothing was written, and for `IFormidableEngine` the answer an
engine without the feature would give.

#### Faking the clock

The clock is a fourth stand-in, beside the three seams above. It needs no Formidable interface,
because .NET already ships the seam. The engine creates its timers from the `TimeProvider`
registered in the container, falling back to `TimeProvider.System` when there is none. Each of
those timers waits out one of the two windows, [`RefreshDebounce`](options.md#refreshdebounce) or
[`LiveDebounce`](options.md#livedebounce).

Register `Microsoft.Extensions.Time.Testing.FakeTimeProvider` as `TimeProvider` and every debounced
check waits for the test: nothing a timer owes fires until `Advance(...)` crosses its window.
Registration order doesn't matter for this one, since Formidable never registers a `TimeProvider` of
its own and has nothing to get in ahead of.

#### Planning the JavaScript module

There is an alternative to doubling the interfaces: let the real services run and stand in for the
JavaScript instead, with bUnit's
`JSInterop.SetupModule("./_content/Formidable.Blazor/formidable.js")`. Plan the calls the form in
front of you reaches:

| Call | Reached when | Planned with |
|---|---|---|
| `orderFields` | the form asks for its reading order (the order resolve) | `Setup<IReadOnlyList<string>>` — it hands back the ordered ids |
| `focusField` | a blocked submit, a summary-entry click, `FormidableForm`'s own error-carrying `ApplyServerIssues`, or a page calling `FocusFirstErrorAsync()` moves focus | `Setup<bool>` — did the element take focus? Each call passes the field's element id (`FormidableFieldId.For(field)`) and the id of its message list (`FormidableFieldId.MessagesFor(field)`). When a `FocusFallback` answers `true`, the retry that follows adds a third argument, `true`. Every other call passes the two ids alone, so `call => call.Arguments.Count == 3` plans the retry apart. With it, the script answers `false` and leaves focus alone when the visitor has pressed a key or pointer button since the miss and focus sits on another control. |
| `registerClickRecovery` | the form establishes the displaced-click guard (the guard that re-delivers a button click a moving message displaced) | `Setup<bool>` — did the script find an element to scope the guard to? |
| `releaseClickRecovery` | that guard is released | `SetupVoid` |
| `observeLayout` | the form establishes the browser-side layout observer beside the resolve | `SetupVoid` |
| `disconnectLayoutObserver` | that observer is released | `SetupVoid` |
| `syncValue` | a `FormidableInputNumber` or `FormidableInputDate` blurs | `SetupVoid` |

Every call carries arguments, so plan each one with a matcher (`_ => true` accepts any) and give it
its result: `.SetResult(...)` on a typed plan, `.SetVoidResult()` on a void one. A plan with no
result faults the awaiting call with `JSRuntimeInvocationNotSetException`, and an identifier-only
plan matches nothing the kit calls.

Strict mode is bUnit's default, and an unplanned call throws
`JSRuntimeUnhandledInvocationException`. That type derives from `Exception` rather than
`JSException`, so the order resolve's own tolerance for a failed interop call never catches it.
Render a `FormidableForm` at all with no plan for `orderFields`, fields or no fields, and the render
itself throws.

Formidable's own `FocusServiceTests` take that route, because there the service *is* the thing under
test.

For a form test, the interface doubles are both less machinery and the sturdier bet. What separates
the two routes is what each one couples the test to.

The interfaces are what Formidable holds still for consumers. A double written against
`IFormidableFocusService`, `IFormidableFieldOrderService` or `IFormidableDomValueSync` states what
the library promises.

The module is how the library talks to the browser, and the names invoked on it move with the
features that need them. A strict-mode plan naming today's set meets tomorrow's addition as a thrown
`JSRuntimeUnhandledInvocationException`, in a test that was asserting something else entirely. Treat
the table above as the calls to expect rather than the calls there are.

What a plan can lean on is the module path. `./_content/Formidable.Blazor/formidable.js` carries no
version and no cache-busting query, by decision rather than by omission: cache policy over a static
web asset belongs to the host serving it (fingerprinting, `ETag`, `Cache-Control`) rather than to
the library shipping it.

A `SetupModule` on that literal, written exactly as the call above writes it, plans the import the
loader actually makes.

#### What is reached either way

Some of the module is reached whichever route you take. The displaced-click guard belongs to the
form outright, so a `FormidableForm` imports `formidable.js` on its first render and asks for
`registerClickRecovery`, order service or not. Only `ClickRecovery = None` leaves that call unmade.

The layout observer belongs to the form rather than to the order service. Registering an
`IFormidableFieldOrderService` at all (the interface double included) adds `observeLayout` to the
calls that form reaches.

The guard and the observer are both best-effort, which is the difference that matters here: a
strict-mode refusal is absorbed exactly as a JavaScript-less host is, where an unplanned
`orderFields` throws. So a test built on the doubles needs no module plan, and a test that does plan
the module gets a form that genuinely observes and genuinely guards.

What an absorbed refusal costs is the re-resolve a page would otherwise get when it moves its fields
around without registering or unregistering any, plus the recovery of a click the page moved out
from under the pointer.

#### Why does a test of Blazor's own form markup fail on .NET 11?

Because under bUnit on .NET 11, Blazor's own form components render more markup than on .NET 10.
Formidable's components render none of it, so only a test that looks at Blazor's
`ValidationMessage`, `ValidationSummary` or native inputs meets it.

For a field with no message, `ValidationMessage` renders a hidden, empty placeholder. A
`ValidationSummary` with nothing to list renders a hidden, empty list. Here are both, for a field
bound as `Model.Name`:

```html
<div class="validation-message" data-valmsg-for="Model.Name" data-valmsg-replace="true" hidden></div>
<ul class="validation-errors validation-summary-valid" data-valmsg-summary="true" hidden></ul>
```

On .NET 10 neither component renders anything there. An interactive page renders no message
placeholder for a clean field on either version.

A test that counts these elements, or lists their text, finds more of them on .NET 11. Exclude the
hidden ones in the selector, which works on both versions:

```csharp
var messages = cut.FindAll(".validation-message:not([hidden])");
var summaries = cut.FindAll("ul.validation-errors:not([hidden])");
```

Markup that shows changes too. A message that shows keeps its two `data-valmsg-` attributes. A
summary that lists errors carries `data-valmsg-summary` and the class `validation-summary-errors`. A
native input with no `id` of its own gains one, `id="Model_Name"` for the field above.

So a `MarkupMatches` written against .NET 10's markup fails on .NET 11. Compare the text instead, or
tell the comparison to ignore what .NET 11 adds. With the field's message showing, every line below
succeeds on both versions:

```csharp
Assert.Equal("Name is required", cut.Find("div.validation-message").TextContent);

cut.Find("div.validation-message").MarkupMatches(
    """<div class="validation-message" data-valmsg-for:ignore data-valmsg-replace:ignore>Name is required</div>""");
cut.Find("ul.validation-errors").MarkupMatches(
    """<ul diff:ignoreAttributes><li class="validation-message">Name is required</li></ul>""");
cut.Find("input[name='Model.Name']").MarkupMatches(
    """<input id:ignore name="Model.Name" class="invalid" aria-invalid="true">""");
```

### Waiting for the answer

A verdict lands a render or two after the event that asked for it, and an async rule lands later
still. Four habits cover it:

- **Assert through `WaitForAssertion`.** It retries until the assertion passes or the timeout ends,
  which is what makes a message that arrives one render later a pass rather than a race.
  `WaitForState` does the same for a predicate.
- **Call the form's own methods through `InvokeAsync`.** `SubmitAsync()`, `ResetAsync()` and
  `ApplyServerIssues(...)` all mutate validation state and trigger renders, so they belong on the
  renderer's synchronization context. Reach the component with `FindComponent`:
  `var form = cut.FindComponent<FormidableForm<Signup>>();` then
  `await form.InvokeAsync(() => form.Instance.SubmitAsync());`.
- **Fire events through `InvokeAsync` too.** Find the element and fire its event in one call:
  `await cut.InvokeAsync(() => cut.Find("input").Change("Ada"));`. Each time a kit input renders,
  its value handler is new. A verdict that lands while the test finds an input and fires its
  event can aim that event at the old handler, which fails the test with
  `UnknownEventHandlerIdException`. Inside `InvokeAsync`, a render from anything else waits until
  the lambda returns or awaits.
- **Engine calls that raise `StateChanged` go inside `InvokeAsync` too.** Any call that can raise
  it counts, among them `Engine.MarkTouched(...)`, `Engine.ApplyServerIssues(...)`,
  `Engine.Forget(...)`, `EditContext.NotifyFieldChanged(...)`, the form's `MarkServerRequest()`
  (before it marks, it catches up with any field that has started or stopped rendering), and the
  `FormidableFieldContext` helpers that reach them (`NotifyChanged()`, `MarkTouched()`, `AddItem`,
  `RemoveItem`, `Edit` and `TryEdit`). The engine raises `StateChanged` on the renderer's
  dispatcher, so a call from the test thread throws Blazor's dispatcher error.

Pinning a *pending* state needs one more thing, because "checking…" is by definition gone by the
time the rule answers. Hold the rule open with a `TaskCompletionSource` the test controls: assert
`IsValidating` (engine-wide) or `GetFieldState(field).IsValidating` (field-scoped) while the gate is
closed, then complete it and wait for the verdict.

Formidable's own engine tests use exactly that gate, and
[Async validation](async-validation.md#where-does-checking-show-and-where-doesnt-it) explains where
"checking" shows for each kind of check.

## Unit and component tests

Three projects, unconditional — no environment variable, no running server, no browser:

| Project | Covers |
|---|---|
| `tests/Formidable.Tests` | Core: `Formidable` — profiles (Draft/Submit, `ProfiledValidator<T>`), the `IModelValidator<T>` seam, the reflection-based introspector, path resolution, service registration. |
| `tests/Formidable.AspNetCore.Tests` | `Formidable.AspNetCore` — the minimal-API endpoint filter, the MVC `[Validate]` action filter, and the `ValidationProblemDetails`/advisories wire mapping. |
| `tests/Formidable.Blazor.Tests` | `Formidable.Blazor` — the engine (live checks, submits and the whole-form re-check after a submit, a newer check overtaking an older one and other races, server-issue apply/replace), the component kit (bUnit-rendered), the focus service, and the field registry. |

The focus service implements both `IDisposable` and `IAsyncDisposable`, so a bUnit container built
through `AddFormidableBlazor()` tears down on ordinary synchronous dispose (nothing extra to write).
Awaiting `Services.DisposeAsync()` instead still works and stays the more thorough choice.

Run the whole tier from the repo root:

```bash
dotnet test
```

A clean run also reports the browser tier below as skipped rather than failed (see
[Need to know](#need-to-know) for why that's expected). To run just one project (useful while
iterating), point `dotnet test` at its `.csproj` or use `--filter`:

```bash
dotnet test tests/Formidable.Blazor.Tests
```

Both `dotnet build` and `dotnet test` should be clean before opening a PR. The
[contributing guide](../CONTRIBUTING.md) has the warnings-as-errors and XML-doc requirements that
make a "clean" build stricter than it looks.

## Browser tests (env-gated)

`tests/Formidable.Sample.E2E` drives real apps through headless Chromium (Microsoft.Playwright):
real navigation, real form interaction, real focus and DOM assertions, nothing bUnit's simulated
renderer can stand in for. Most of it drives the sample app. A small group drives a Blazor Web App
host fixture instead, for hosting shapes a standalone WebAssembly app has none of.

Every test in the project self-skips unless the `FORMIDABLE_E2E` environment variable is set, so an
ordinary `dotnet test` never launches a browser or any of the servers. The project's
`SampleAppFixture` owns all three: it starts `Formidable.Sample.Api`, `Formidable.Sample` and
`Formidable.WebApp.Fixture` itself, waits for each to answer, and tears down the whole process tree
afterward. The fixture launches them with `--no-build`, so it needs a build already on disk.

Every context it opens asks for reduced motion, so the sample's own `prefers-reduced-motion` guard
turns its smooth scrolling off. Nothing here asserts motion. An animated scroll makes a gesture's
measurements and a test's timing depend on how fast the machine running it is.

The tests fall into a few groups:

- A navigation smoke test that walks the sidebar itself.
- A render smoke per sample page: the page loads, its heading renders, nothing throws.
- Journeys for each behavior-bearing page, in a file or two under `Journeys/`. Each pins that page's
  central lesson with at least one real-typed, real-blurred path: a blocked submit, a live check,
  a suppression reveal, whatever the page teaches.
  - `/workout`'s journeys go deepest. They pin a blocked submit and every summary-entry kind
    landing: native input, collection fieldset, wrapped input, the disclosure gate. They also cover
    attendee add/remove and per-item rules, async pending state and server-applied coupon
    apply/replace, and they carry a regression pin for a fixed engine race.
- Pins that hold for every page rather than for one page's lesson. Each sample page's teaching
  panel reads its steps, its rules, then a closed explanation, all before the form, and no in-app
  link leaves the app's base path.
- A contract pin for the focus service every page shares, driving its script directly rather than
  through a form.
- A handful of keystroke-level pins (`InputRegressions.cs`) for input mechanics no smoke or journey
  drives deep enough to see. They cover caret position mid-type, a date typed segment by segment,
  and a number field's blur-time value sync.
- A hosting group (`Journeys/HostingModelsJourney.cs`) against the Web App host fixture. It covers a
  form on a server circuit, and the prerender window's `inert` form crossing to a working one. It
  also covers a page with no render mode, where the form renders its own refusal and the response is
  still a 200.

`DocsCapture.cs` holds a further group: docs-capture utilities that regenerate the PNGs under
`docs/assets`. They sit behind their own `FORMIDABLE_CAPTURE=1` gate, on top of `FORMIDABLE_E2E`, so
an ordinary gated run never rewrites the shipped images as a side effect (see the note below).

Run it:

```bash
dotnet build
pwsh tests/Formidable.Sample.E2E/bin/Debug/net10.0/playwright.ps1 install chromium   # once per machine
FORMIDABLE_E2E=1 dotnet test
```

In PowerShell, set the variable first: `$env:FORMIDABLE_E2E = "1"; dotnet test`. Clear it afterward
with `Remove-Item Env:FORMIDABLE_E2E`, so it doesn't linger into a later plain run in the same
session. Stop any sample app you already have running first: the fixture owns ports 5180, 5181 and
5183. A port already in use fails the run with an actionable error rather than a hang.

> [!NOTE]
> A gated run skips only the docs-capture utilities (`DocsCapture.cs`) and the render-cost
> measurement (`RenderCostMeasurement.cs`), which sit out of it on purpose. The utilities render the
> PNGs under `docs/assets`, and the measurement writes timings to a file, so neither verifies
> anything. The measurement also needs `FORMIDABLE_MEASURE=1`, and `FORMIDABLE_MEASURE_OUT` naming
> the JSON file it writes. Any other skip here means `FORMIDABLE_E2E=1` never reached the tests, not
> that the suite is somehow smaller.

## The release gate

The checklist a maintainer runs before tagging a release lives in [Releasing](releasing.md)'s
**Pre-release verification** section. It combines the unconditional tier, the browser tier and a
manual pass: build, gated `dotnet test`, and the walkthrough below, in that order. Run it on the
commit you're about to tag, not just once at the start of a change.

## The manual checklist

Some things a browser driven by a test script can't judge: colour and contrast, spacing, and focus
outlines. Nor can it judge native control chrome (date pickers, `<select>` dropdowns) rendering
correctly in both light and dark OS colour schemes.

The [manual checklist](../samples/MANUAL-CHECKLIST.md) is the committed walkthrough for that eyes-on
pass. It has one section per sample-page group, matching the sidebar, plus a few others, navigation
among them. It is walked once, in either colour scheme, and each row that asks for both colour
schemes is checked again in the other. It's the pre-release human gate the two automated tiers
above can't replace, not a substitute for either of them.
