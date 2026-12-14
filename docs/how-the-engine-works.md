# How the engine works

You do not need this page to use the library. Get your answers from the sample, the tutorial
and the other pages first.

Having to come here is a failure of the engine to "just work" without you thinking about its
internals, so please [raise an issue](https://github.com/xfunc-pty-ltd/formidable/issues) describing
what you are trying to do that you cannot get working. The page is still provided so that
contributors, and anyone who is simply a sucker for punishment, have some information on the
engine's internal workings.

What follows renders the class-level documentation on `FormidableEngine<TModel>` (the doctrine),
and the parts of it that live on `SetVerdictStore` and `SubmitCoverageTracker`, into prose. It is
the one page in this corpus that speaks in the engine's own vocabulary. The later sections do the
same for the mechanics the kit and the core hand here, each saying at its head which page sent you.

## Sources and views

Disclosure state has a sources-plus-views shape. The sources are the live channel's per-field
verdicts, the submit channel's last submit-profile answer, the two reveal ledgers, the held-back
set, the server-issue store, the gate arming, the fault issue and `HasSubmitted`. Nothing is
written to a channel except through its sources.

Every write lands on the renderer's dispatcher, and a pass writes a source only while it is still
the current pass. `ApplyServerIssues` and `Forget` write synchronously on the calling thread, and a
departure from the page that drops a field's live verdict drops it the same way.

What an issue read returns is computed from those sources at read time. The live view is the
live verdicts read through the engaged set, then through the submit hold and the disclosure policy
([the live view](#the-live-view)).

The submit view is the last submit-profile answer read through the reveal ledgers, less the client
part of a held-back field, merged with the server store, plus the gate issue the view synthesizes
while the gate predicate holds. The held-back set holds the fields a server apply revealed while
that answer was older than the latest edit ([what an apply writes](#what-an-apply-writes)).

The gate predicate also asks which revealed fields, which fields a standing server error names, and
which fields with a live error render now, so the rendered field set is one of its inputs
([the gate latch](#the-gate-latch)).

The `ValidationMessageStore` a native `ValidationMessage` renders from is a materialized
projection of the same views, rebuilt whenever a source moves. A derived answer therefore cannot
be deleted piecemeal or disagree with the state it derives from.

```mermaid
flowchart TD
    LV["Live verdicts: one entry per answered engaged field"] --> LIVE["Live view: the verdicts read through the engaged set"]
    SV["Last submit-profile answer: every error and advisory, disclosed or not"] --> SUB["Submit view: the answer read through the reveal ledgers, then the server store, then the gate"]
    RL["Reveal ledgers: error sites and advisory sites"] --> SUB
    HB["Held-back set: fields an apply revealed over an answer older than an edit"] --> SUB
    SS["Server issue store"] --> SUB
    GA["Gate arming"] --> SUB
    RF["Rendered field set: which revealed, server and live-error fields render now"] --> SUB
    LIVE --> READ["Every issue read computes from the views"]
    SUB --> READ
    FI["Fault issue"] --> READ
    READ --> STORE["ValidationMessageStore: a projection rebuilt whenever a source moves"]
```

### How a publish reaches the kit

Every `StateChanged` publish leaves the engine through one method, `NotifyStateChanged`. The sites
that move state call it. Under a root, a `FormidableForm` or a `FormidableValidator`, it hands the
event to a relay component (`StateChangedRelay`) that the root renders first in its cascade. An
engine with no root raises the event itself.

The relay renders nothing. It queues the event and calls its own `StateHasChanged`. With no render
batch in progress the renderer runs that render at once, inside the call, and the render raises
the event. Every subscriber's `StateHasChanged` then lands in the batch the relay opened, so one
publish is one batch.

With a render batch already in progress (an event dispatch, or a render in progress, this relay's
own included), the render cannot run yet. The relay then raises the event directly, as an engine
with no root does, and Blazor coalesces those renders into the running batch. Either way the
handlers run before the publish returns, in subscription order, once per publish.

A handler's throw during the relay's render is kept and rethrown from the publish, so a call that
raises the event (`ApplyServerIssues`, `MarkTouched`) still gets it. The engine's own work still
hands it to the form's boundary: a check ending on its own, a debounce firing, or the hold publish,
the notification a hold change posts past its batch ([the live view](#the-live-view)). A throw
raised inside an event handler reaches that event's caller.

Each kit component reads the event's change set and re-renders only for a publish that names its
field; the summary re-renders for any publish that names a field or a form-level value, and a
page's own handler reads whatever it is written to read.

Under `VerifyRowKeys` or `ReportStaleRegistrations`, some components re-render for more: those whose
render re-sets kit components (`RenderReSetsKitChildren`: a `FormidableField`, and a message with an
`ItemTemplate`). Each also answers a form-level change and a publish naming a field of its own field
name on another owner. A select's `ChildContent` is its `<option>` elements, where no kit component
belongs, so the select stays a leaf.

After a row moves or an owner is replaced, a publish can name one of three things:

- the field the wrapper registered (a kit input's own commit), which the field filter answers;
- the same name on the object the accessor now reaches (a page's notify built from the accessor,
  or the moved-in row's verdict), which the name test answers;
- no row field at all (a notify of the list), which reaches the wrappers as the form starts and
  stops checking around the check that notify starts, both form-level changes.

A leaf keeps the field filter: its own re-render reaches no parameter set, so it would feed the
check nothing. An accessor re-pointed at another member name is the one shape the name test misses;
only a form-level change or the page's own render reaches it.

## The pass kinds

Every pass runs one lifecycle (`RunPassAsync`): begin, taking a version and a cancellation token;
validate under its profile; dispatch the verdict only if the pass is still the current one and
its caller has not cancelled it; end exactly once however it left. The kinds differ in what they
hand in, not in how they run. Four kinds are passes; the
[`TrackFormValidity` probe](#the-trackformvalidity-probe) is the fifth thing the engine runs and
is not a pass.

**Live.** Started by a committed field change (the `EditContext`'s field-changed notification), by
a `Forget` call for the fields it names ([what `Forget` clears](#what-forget-clears)), and by the
load pass's tail for the fields it adopted. It runs [`LiveProfile`](options.md#liveprofile)
when set and the submit profile instance otherwise.

Its pending indicator covers the triggering fields, and the fields of a pass it supersedes when it
answers them in that pass's place. When it runs the submit profile, it also covers the fields of
an earlier refresh still waiting for that answer
([supersession and deferral](#supersession-and-deferral)).

The verdict answers the whole engaged set as snapshotted when the pass began (less any field that
left the page meanwhile, or that `Forget` named), so a cross-field error can clear, or appear, on a
field the triggering edit never named.

When the live profile is the submit profile instance, the same report also rebuilds the submit
channel's source. The server store is left standing: a live pass is an edit's own answer, not the
settling point a server snapshot yields to.

**Submit.** Started by `ValidateForSubmitAsync` (a root's `SubmitAsync` reaches it). It runs the
submit profile form-wide. On landing it sets `HasSubmitted`, clears every live verdict (the engaged
set stands, so the next live pass re-answers it), unions or resets the reveal ledgers, and arms or
disarms the gate. A submit reads no stored verdict: it executes its whole selection by fiat.

Its pending scope is the fields the submit profile declares (`GetDeclaredFieldPaths`), resolved as
the required indicator's map resolves them. Each collection template expands to the rows the model
holds as the scope is read (to none for a collection whose walk throws). A validator that cannot be
inspected (no `IRuleInspectingValidator<TModel>`, or `CanInspectRules` false), or whose selection
throws, leaves the scope null, which lights every field.

The scope is read as the submit begins, and again at each move in the rendered field set while the
submit is current, under the profile the submit runs. A row added or removed, or an owner replaced
and rendered again, moves it. A submit that checks again after an edit keeps the scope it holds.

A read at a move waits for the submit's begin to publish its scope, so a submit superseded inside a
newer pass's cancel keeps the scope it had.

A move that changes the scope publishes once: through the store rebuild the move makes, when it
makes one, and otherwise on its own, as a pass's begin does. The publish names each rendered field
whose pending state moved, and raises `FormChanged`, because the key set leaves a submit's scope out
([how a publish reaches the kit](#how-a-publish-reaches-the-kit)).

No declared path names the model-level field, so under an inspecting validator it is not pending
during a submit. The form-wide signal is `IsValidating`.

A submit clears the server store too when it began after the last apply
([what replaces the server's answer](#what-replaces-the-servers-answer)).

A submit whose answer an edit made while it ran has outdated does not land that answer. It
checks again, at most twice, as the same pass
([supersession and deferral](#supersession-and-deferral)), so what lands is the answer for the
values the model held as its last check began.

**Refresh.** Started by the refresh timer, which three things arm (and the end of a pass its fire
waited for arms again): a field change or a `Forget` call once `HasSubmitted` is true or a submit
is in flight
(`ApplyServerIssues` also sets `HasSubmitted`); any move in the rendered field set, the first
render included; and a server apply that held answers back
([what an apply writes](#what-an-apply-writes)). It runs the submit profile whole-model.

Its pending indicator is scoped to the fields edited within the window, and to any field an open
`LiveDebounce` window still holds, since this pass is answering that field's check. A window of
`Timeout.InfiniteTimeSpan` never fires, so it holds no field for this scope.

The indicator also covers the fields of a refresh this one answers in place of: one it supersedes,
and, once `HasSubmitted` is true, one a narrowed live pass superseded or a submit or load gave back.

Landing replaces the submit channel's source and reveals nothing. It clears the server store only
when the edit stamp or the departure count it read at begin had moved since the last apply: an
edit, a load or a departed field in between.

On a form no submit or server apply has answered, the ledgers are empty and the gate unarmed, so a
refresh armed by a field-set move discloses nothing: it answers for the submit-coverage vouch
and `IsFormValid` alone. Its pending scope names only a field an open `LiveDebounce` window still
holds, a field edited while a submit ran that did not land, and the fields of a refresh it
supersedes.

**Load.** Started by `DiscloseLoadedValuesAsync`. It moves the edit stamp first, because the
page is stating that the model changed without a notification, and abandons the held vouch. It
runs the submit profile with an empty pending scope and replaces the submit channel's source. It
clears the server store unless an apply arrived after the load began.

Abandoning the vouch takes the valid class off any field wearing it until the load, or a later
answer, lands: invisibly on a synchronous validator, and for as long as the slowest rule on one that
is not.

The load then adopts (touched and engaged both) each field whose value reads as non-empty, among
the error sites and the fields the validator declares a rule for. A live pass follows, while
anything is engaged, to file the verdicts that disclose what those fields earned.

A list or array element is read from the collection itself, because the introspector reads
members and an element is not one. A non-generic `IList` is read through its indexer.

A list known only by `IList<T>` or `IReadOnlyList<T>` is walked instead, because its indexer
cannot be called without naming the element type, and reading it through reflection would trip the
trimming analysers. FluentValidation numbers a collection's items in the order it enumerates them,
so the item the walk reaches at an index is the one FluentValidation reported there.

Reading the loaded values walks each such list once, at its first read, and takes the rest of its
rows from that walk. A list whose walk throws partway is walked again by the count. A walk that
throws there counts no rows, so the list's templates expand to nothing and the load lands for every
other field. A walk per row would make that reading grow with the square of the row count.

That walk stays open across the load's reads, so a getter read in between can change the list
under it, and a version-checked list then throws at the walk's next step. Each row from the throw
on is then read by a walk of its own, which reads the changed list as a read of that row alone
does. A list that refuses every walk refuses that one too.

Two kinds of list get no shared walk. A getter that returns a new object known only by
`IReadOnlyList<T>` on each read hands each read a new list, so each row read walks to that row.

A list whose every walk throws as it is closed refuses every read of a single row. The load then
reads again: that list a row at a time, claiming none of its rows, and every other list from a
walk of its own.

A list that throws only when a walk is closed before its end goes unnoticed when the load's walk of
it reaches the end, as its count's does, and the load claims the rows that walk read.

The element's declared type is the array's element type, or the type argument of the `List<T>` or
`Collection<T>` the list is or derives from. For a list known only by its generic interface it is
that interface's type argument, taken from the read [`IsIndexedList`](#the-walk) already made.

Any other list lends the value's own type instead. There an element declared as a `Nullable<T>`,
`object` or an interface and holding a value type's default reads as empty, and the field stays
silent.

Only an element that [`ToFieldIdentifier`](#the-walk) names by its index is read from its list. A
dictionary's entry is never read by position, an `OrderedDictionary<TKey, TValue>`'s included: the
load asks the introspector for it instead. The default introspector reads members only, so the load
claims nothing for an entry; an introspector that names an entry by its key and reads it by key has
the entry's own value judged.

The count that expands a declared collection into one field per row reads a row the same way when
the row is itself a list. So `Matrix[][]` (a list of lists) expands to one field per cell, for the
load and for the required mark alike. Each cell carries the mark the validator answers for it, and
a load confirms a filled cell that passes and leaves an empty one silent.

**The two debounces are the timers behind two kinds.** [`LiveDebounce`](options.md#livedebounce)
is `null` by default, which starts the live pass inside the notification itself. Set, it arms one
shared timer; a further change within the window re-arms it, and the fire snapshots and clears
the accumulated fields and runs one live pass for all of them.

A field-set move prunes from the window's accumulator every departed field the engaged set no
longer holds: one the move prunes from it, and one `Forget` took out of it. So a field
[the live view](#the-live-view) keeps engaged keeps its place in the window, and the fire checks
the value the field left with. A fire that finds the accumulator
empty starts no live pass; the validity probe still runs on that fire.

[`RefreshDebounce`](options.md#refreshdebounce) (300 ms) arms the refresh timer the same way from
every arm site but one: a server apply that held answers back arms it at zero, either at once or
as the probe it waits for exits ([what an apply writes](#what-an-apply-writes)).

`Timeout.InfiniteTimeSpan` leaves the timer unarmed, which is how the refresh is turned off;
`TimeSpan.Zero` is the narrowest window, not a switch. Under either timer `TimeSpan.Zero` still
fires from the timer's own callback, never inside the notification that armed it, and a fire still
defers as any fire does; on the live timer it is not a spelling of `null`.

Every arm, and every test of whether a wait can pass, reads a debounce through one helper,
`UsableWait`, so the timer and the vouch cannot disagree. A value past the timer's limit
(4294967294 ms) reads as `Timeout.InfiniteTimeSpan`: the arm leaves the timer unarmed, and the
vouch counts nothing behind it.

A negative value other than `Timeout.InfiniteTimeSpan` reads as zero. A value past the limit or
below zero (other than the infinite wait) is named once per option per engine, by the build's check
or the first arm that meets it.

A third timer, the validity timer, belongs to no kind. It starts the probe on `RefreshDebounce`:
after an edit under a live window that never closes, under any window after a landing an edit
outdated, and once more at the end of a submit or a load its fire waited for, as
[the `TrackFormValidity` probe](#the-trackformvalidity-probe) describes.

**A fault is form state on every kind.** A rule that throws under any pass becomes a form-level
issue carrying [`ValidationFaultMessage`](options.md#validationfaultmessage) while the pass is still
current. It raises `ValidationFaulted` either way, inside the same dispatch, so a handler runs on
the renderer's dispatcher. The next landing, or a server apply, clears that issue.

A submit and a load are awaited by a caller, so each also logs the exception as a warning before
the event (`ReportFaultedCheck`), and a submit's outcome carries it as `Fault` while the pass is
still current.

Of what the check itself throws, only the caller's own cancellation and one of
Formidable's own refusals of the app's setup still reach their caller. Core and the engine mark
those refusals in the exception's `Data` (`FormidableConfigurationError`, read by
`IsRuleFailure`).

The refusals are a profile that selects no rule, a ruleset name a `ProfiledValidator` never
registered, and a rule-level seam that cannot do what it claims. Each fails every time it is
reached. A live or refresh pass has no caller, so it reports even a refusal as a fault.

### How attach mode answers `EditForm`'s validation

The migration guide and the component kit send you here. On .NET 11, `EditForm` awaits
`EditContext.ValidateAsync()` before it picks `OnValidSubmit` or `OnInvalidSubmit`. That call
raises `OnValidationRequested`, awaits every delegate a handler registered through
`AddAsyncValidator`, and answers `true` only when the `ValidationMessageStore` holds nothing and no
delegate's task faulted.

In its `net11.0` build, `FormidableValidator` subscribes to that event as it builds its engine and
unsubscribes in `TearDownEngine`, which a replaced `EditContext` and disposal both reach. The
`net10.0` build has no subscription. `FormidableForm` needs none: its `EditForm` wires `OnSubmit`,
so it never validates.

For each request the handler registers one delegate, an `async` method that runs the submit
`ValidateForSubmitAsync()` runs (`RootSubmit.RunAsync`). It starts that submit's focus move but does
not await it (below). Being `async`, it throws nothing before `ValidateAsync` holds its task. A
delegate that threw there would escape `EditForm`'s submit handler and end the circuit.

A synchronous `Validate()` raises the same event, and its only public sign is that
`AddAsyncValidator` throws `InvalidOperationException` for it. The handler catches exactly that
type around that one call and registers nothing, so `Validate()` reads the message store as before.

Unless the caller cancels its wait, the delegate's task completes only for an outcome whose
`CanProceed` is true, which only a landed submit carries. For every other outcome it faults, so
`ValidateAsync` answers `false` and `EditForm` chooses `OnInvalidSubmit`, whatever the message store
holds when it is read. The store alone cannot carry a blocked answer, because `ValidateAsync` reads
it after the delegate ends:

- A landed block's errors can clear while another delegate on the same request still runs,
  through the live pass an edit starts.
- A submit superseded by a newer submit or a load writes no answer, and so does one outdated
  through all three checks whose last answer passed.
- A rule's fault files its message, and a `ValidationFaulted` handler that applies a server reply
  clears it.
- When the root lets go of the engine before the outcome is read (a replaced `EditContext`, a
  disposal), `RootSubmit.RunAsync` returns null, whatever that engine showed.

Blazor logs nothing for a faulted delegate and shows no error UI, but it records the fault.
`ValidateAsync` writes `EditContext.IsValidationFaulted()` as it ends, `true` when any delegate
faulted, so it reads `true` after any join that may not proceed, unless the caller cancelled the
call. The field-level
`IsValidationFaulted(field)` stays `false`, since the delegate is registered for the form, so no
field's state reads it.

A form a second press saved reads `true` too, because the first press's call ends after the
second's. `ValidateAsync` skips the write when the caller's token is cancelled
(`ThrowIfCancellationRequested` comes first), whatever the delegate did, so a cancelled call leaves
the flag as it was. The obsolete `Validate()` writes `false` after raising its request.

Blazor cancels nothing when a second press starts a second `ValidateAsync`, and each press gets its
own callback, in the order the two settle. So the overtaken submit's faulted task is what turns its
callback into `OnInvalidSubmit`.

The join's move waits for Blazor's form-level `IsValidationPending()` to read `false`
(`MoveFocusOnceValidatedAsync`). The flag stays up until every delegate on the request has ended,
and .NET 11 documents disabling inputs on it, so a move made inside the delegate aims at a disabled
control.

With one call running, the call that lowered the flag has read the message store and returned by the
time the move runs: `EditForm` has called its callback and rendered, or a page's own call has
resumed the page's code.

The move first leaves the work item that ends the delegate, because the flag goes up only after
every delegate has started: a look from inside that work item can find it down before it was ever
raised. While the flag reads `true` the move waits on `OnValidationStateChanged`, and resumes off
that notification's work item.

Blazor keeps one flag for every call on the `EditContext`, and each call's end lowers it, so with
two calls running the first to end lowers it while the second still runs. An older call's move then
stands down on the count read again as it starts (below).

A newer call's move can run before that call's callback, when another delegate still holds the call
open. A lock bound to the flag has lifted by then too, so the move still finds its field enabled.

Focus follows `ValidateForSubmitAsync()`. Neither makes a move once a newer submit's check has
begun (`SubmitChecksBegun` moved), as `FormidableForm` does. The join reads the count again as its
move starts, and checks that the root still holds the engine. A load does not move that count, so a
submit a load superseded moves focus to the first error then showing.

Nor does either make a move on a renderer that declares itself static (`RendererInfo.IsInteractive`
false), which is where a form posted on a static render, or in a prerender, runs the submit.

The join alone also catches a focus-service call that fails as a script call does
(`IsInteropFailure`). The catch holds that call and its retry only (`FirstErrorFocus`'s
`scriptFailureEndsMove`): the move ends with nothing moved, the blocked answer stands, and nothing
reaches the boundary. A throw from the page's `PrepareFocus` or `FocusFallback` is not caught
there, whatever its type. `ValidateForSubmitAsync()` throws a failed script call to its caller.

One answer is stricter than `CanProceed`. A server reply applied while a passing submit checks
stands (`SupersedesServerAnswer` keeps it for a submit begun before it). The outcome may proceed
while the message store holds the reply's errors, so `EditForm` chooses `OnInvalidSubmit`.

An exception from the submit (a profile Formidable refuses, say) goes to `DispatchPostedFault`
before the task faults, so it reaches the boundary as it would through `OnSubmit`. One from the
join's move goes there too, and no call of the page's throws it. A cancellation of the caller's
token ends the delegate's wait and nothing else: `ValidateAsync` throws the cancellation, and the
submit runs on.

## The verdict store

On a validator the engine can take rule by rule ([the next section](#rule-level-versus-whole-profile-execution)
says which), every pass plans against `SetVerdictStore` before it executes anything. The store
holds every rule's most recent verdict, one entry per executed set rather than one per rule, and
an index maps each rule to the set that answered it.

Granularity stops at the declared rule: a `RuleForEach` is one rule however many rows it covers,
so one verdict answers for every row, and whichever pass owes that rule an answer runs it whole.

A plan serves a stored set only where the pass's selection wholly contains it, because a set's
issues belong to the set as a whole and cannot be split per rule. The rules no served set answers
are the remainder. They execute in one validator call per selection class, and the report handed
downstream is assembled from the sets served and the sets just run: always a whole-profile
answer, however little ran.

A pass whose every selected rule is fresh executes nothing and still runs the whole lifecycle,
publishing its assembled verdict like any other.

Reuse is keyed by rule and stamp, never by which pass ran first. Of a post-submit edit's live
pass and the refresh behind it, whichever lands first executes the stale rules and the other
finds them answered, so on a rule-capable validator each selected rule runs at most once across
the pair. A deferred fire's arm keeps it: the end of the pass it waited for arms it once, never
beside a second start.

A `TrackFormValidity` probe, and a live pass narrowed by `LiveProfile`, are outside that promise.
So is the probe behind a landing an edit outdated, which runs only when nothing already on its
way answers that edit ([the probe's section](#the-trackformvalidity-probe)). On the default
profiles no probe starts beside an edit's live pass, so tracking leaves the promise standing for
the edit.

Filing a set drops every stored set answering for a different model state and every stored set
sharing a rule with it, so the store's size stays bounded by rule count. A submit sets
`executeAll`: it serves nothing, and its full run repopulates the store so a pass behind it at
the same stamp starts from answered rules.

**What "fresh" means.** A verdict is fresh for a pass when the two edit stamps agree. The engine
counts field-changed notifications in `_editStamp`; a pass reads the count as it begins and
stamps every verdict it writes with what it read. The count moves on a notification, never on a
mutation.

`DiscloseLoadedValuesAsync` moves it too, because a page calling it is saying outright that the
model now holds values nothing notified for. `Forget` moves it once per call that names a field,
for the same reason.

A profile-scoped verdict is additionally fresh only for the profile instance it ran under. A
verdict is profile-scoped when its execution consulted a child-scope decision the profile itself
filters: an `Include()`'s internals, a child validator's rules whose ruleset tags the parent rule's
own memberships do not guarantee, or a rule inside `DependentRules` whose ruleset membership does
not follow from the rule carrying it.

An untagged child scope or dependent rule under an untagged rule, and a `ChildRules` child (its
tags are its parent declaration's, propagated), never scope a verdict unless an `Include()` owns
the consultation or, before any owner is known, sits in the set.

A replaced `ValidatorOptions.Global.ValidatorSelectors.RulesetValidatorSelectorFactory` changes
both rules when its selector is of another type than FluentValidation's own
`RulesetValidatorSelector`. Such a selector may admit a rule by more than its rulesets, so every
child or dependent decision it makes scopes the verdict.

A `LiveProfile` swapped at runtime is read at the next pass's begin; the rules both profiles
select keep their verdicts, a profile-scoped verdict re-runs, and a rule the store has never
answered runs.

**The rendered field set moving** is the one silent change the engine can see unaided. A row
leaving, a section collapsing or a branch swapping can change the model behind the page with no
notification anywhere, so `OnRenderedFieldsChanged` empties the store outright and moves its
generation.

`OnRenderedFieldsChanged` also prunes departed fields from the engaged set and arms a refresh,
whatever the form's history. When the move turns the gate on or off, it republishes the message
store as well ([the gate latch](#the-gate-latch)). When a field has departed, engaged or not, it
moves the departure count once, which decides whether a server reply gives way to that refresh
([what replaces the server's answer](#what-replaces-the-servers-answer)).

While a submit is running, the call reads that submit's pending scope again first, so the rows it
lights follow the page ([the pass kinds](#the-pass-kinds), under **Submit**).

The engine does not hear the registry's `Changed` event, so the root makes that call.
`FormidableValidator` makes it from a continuation posted past the render batch that changed a
registration (`NotifyFieldSetChanged()` makes the same call at once). One post serves the whole
batch: the first change requests it, and every later change in the batch finds it already
waiting. `FormidableForm` makes the call from its `OnAfterRenderAsync` whenever the registry's
version moved.

A nested component re-rendering alone moves the registry without bringing the form there, so the
form posts the same continuation the validator does. While a render of the form has yet to reach
its `OnAfterRenderAsync`, a registry change posts nothing, because that method reconciles whatever
the registry then holds.

Either root's `MarkServerRequest()` makes the call at once too, whenever the version has moved since
the last reconcile, so a change that has rendered counts before the mark. Either root's marked
`ApplyServerIssues` makes it for any mark but the default one, so a change that has rendered since
the mark drops the reply ([what replaces the server's answer](#what-replaces-the-servers-answer)).
Either root's `IsCurrent` makes no call, answering `false` while the version has moved since the last reconcile.

On Blazor Server the form's `OnAfterRenderAsync` runs only once the client acknowledges the render
batch. A field the form's own render removed keeps its live message (in the summary and the
`EditContext`) until the acknowledgement arrives, or until the page calls `MarkServerRequest()` or a
marked `ApplyServerIssues` (any but the default mark), which reconcile first. A hold a waiting component left as it ended stands until then too
([the live view](#the-live-view)).

Each root's version tracker keeps one move from being reconciled twice. It records a move only
once the call has returned, so a consumer's `OnValidationStateChanged` or `StateChanged` handler
that throws during the call leaves the move, and the refresh it arms, to the form's next render,
the next post, a `NotifyFieldSetChanged()` call in attach mode, or a `MarkServerRequest()` or marked
`ApplyServerIssues` call (any but the default mark) on either root.

A posted reconcile has no caller to throw to. The root catches what it throws and hands it to
`DispatchExceptionAsync`, the path a throw from its own lifecycle takes: the nearest
`ErrorBoundary` above the root, or the renderer's unhandled path where there is none. A boundary
that shows it removes the root, so nothing reconciles again.

The work the engine starts without awaiting it has no caller either: each timer's fire, the live
pass a field change starts with no `LiveDebounce`, and every probe. A handler that throws inside
that work faults its task, and `ObserveBackground` hands the fault to the route the root passed to
the engine's constructor (`PostedFault`). That route ends in the same `DispatchExceptionAsync`.

The hand-off is posted past the call stack the task faulted on, as the hold notification is: to
the synchronization context current there, or to the thread pool where there is none.

The thread pool is the usual case on every host: a check whose rule awaited resumes off the
dispatcher, so on Blazor Server any async rule's check faults there. Each root's route therefore
dispatches to the renderer before it reads whether the root is still on the page, so work already
queued there (a render that removes the root, say) has run by then.

A task can fault inside the engine call that started it, before its first real await. A boundary
that took the throw at once would remove the root and dispose the engine while that call went on
to start more work. Posted, the hand-off lands once the call has returned.

The route is a constructor argument because the constructor's last act can start the first probe.
In attach mode with a synchronous validator that probe lands, and can call a page's handler,
before the constructor returns. An engine built through the public constructor has no route, so
the fault stays on the task, unobserved.

A root already disposed when the throw arrives hands on nothing: it writes the throw to Trace, and
as a warning to the host's logger, then drops it. A direct call (`OnAfterRenderAsync`,
`NotifyFieldSetChanged()`, either root's `MarkServerRequest()` or marked `ApplyServerIssues`) throws
to its own caller.

A pass in flight across that move still publishes its verdict, but its store write is refused:
`TryFile` checks the generation the pass captured at begin, so the clear cannot be undone by work
that predates it.

**A mutation nobody notified is outside the contract.** A handler patching a computed property,
or a late response writing into the model while a window is open, moves nothing the engine
reads. The stored verdicts go on comparing fresh, and the next pass at the same stamp serves them
as if nothing had changed. `NotifyChanged()` on the field, or `EditContext.NotifyFieldChanged`,
keeps the count honest.

[Collections and row identity](collections-and-row-identity.md) has the same rule from the row
side, and [Async validation](async-validation.md) has what a reader sees of the reuse.

## The submit-coverage vouch

The `formidable-valid` class means "would pass submit". `FormidableCss.Compute` grants it only
when the field has no error, is touched or modified, carries no warning or info, and
`FieldState.WouldPassSubmit` is true. That last conjunct is the vouch, held whole on
`SubmitCoverageTracker`. [CSS and accessibility](css-and-accessibility.md#what-puts-green-on-a-field)
has what a reader sees; this section has the read behind it.

**What the vouch reads.** `WouldPassSubmit` is true for a field when six things hold:

- the submit-selected coverage reads fresh (earned at the current edit stamp, or held as below);
- none of its answers carries an error for the field, disclosed or not;
- the field is not one edited past a held answer being served;
- the field's model is not a dictionary;
- a field named by digits alone has a list for its model, as `IsIndexedList` reads one;
- a field on a `KeyedCollection<TKey, TItem>` is named by digits alone, as a row bound by its
  position is, or names a property of the collection's type.

In the .NET 11 build `FieldState.WouldPassSubmit` also needs no async check Blazor runs on the
field to be still running or to have thrown
([the state classes](#the-state-classes-how-formidablecss-computes-them)); the vouch itself reads
only the six above.

A dictionary's entry is never vouched for. FluentValidation names a failing entry by its position
and Blazor names the input bound to it by its key, so no answer can be matched to the entry:
[the walk](#the-walk) files a failure at `Answers[1]` under `[1]` on the dictionary, brackets kept,
which never equals the field Blazor names by the key.

`SubmitCoverageTracker.IsDictionary` reads a non-generic `IDictionary`, empty or not, or any other
collection that is not a list and yields `KeyValuePair` items, remembering the answer per type. A
list here is any collection `IsIndexedList` accepts, so a list of pairs known only by its generic
interface is no dictionary.

A collection of a type it has not yet seen has no item to read while it is empty, so it reads as no
dictionary until it holds an entry; with no entry, none can fail.

For a collection that is neither a list nor a non-generic `IDictionary`, `IsDictionary` reads the
items rather than the type's interfaces, so the collection is judged by what it yields, whatever
interfaces it declares. The Blazor package's one walk over a type's interfaces, in
[`IsIndexedList`](#the-walk), sees the generic dictionary interfaces too, but only to keep a
dictionary out of the lists.

A dictionary that holds objects is beyond `IsDictionary`: the field bound to a member of one of
those objects belongs to the object, and can still wear green while its value fails.

Two more fields are never vouched for, for the same reason: no answer can reach them. An input bound
by an index to a collection `IsIndexedList` rejects, such as one whose int indexer reads by id, is
named by the digits it was bound with. [The walk](#the-walk) files a failure on that collection
under the bracketed position instead.

A `KeyedCollection<TKey, TItem>` row bound by a key that is not an index, such as the string `"b"`,
is named by the key's text, while every answer names the row by its position. The tracker finds a
keyed collection by walking its base types, which reads cleanly under trimming. It walks only for a
list field whose name is not an index.

A property the collection's type declares, such as `Title` on a subclass, is no row: its answers
name it as Blazor names the input bound to it, so it is vouched for as any property is. The tracker
reads the type's public properties for that, after the walk. A key whose text is also a property's
name reads as that property, since Blazor names both the same way.

A row bound by a key whose text is digits alone, such as the int key `1` or the string key `"1"`, is
named as the row at that position is. The vouch then reads that row's answer, and can put green on a
row whose own value fails. Binding a row by its key is not supported.

Freshness is judged form-level, deliberately. Which fields a passing rule speaks for is
unknowable, so one form-wide answer covers every field, while a failing answer names its fields
itself.

Coverage is a capability split. On a rule-capable validator, coverage is the verdict store: the
plan over the submit selection has no remainder, whichever pass or probe answered each rule, and
the error fields are resolved from the served sets' issues.

On any other validator, coverage is the last whole-model submit-profile evaluation a submit, a
refresh, a load or a probe completed, current while its begin stamp is still the current stamp.

A live pass counts only where it ran the submit profile and adopted `IsFormValid`, standing in for
the probe that would otherwise have run beside it; with tracking off, or under a narrowed
`LiveProfile`, it is excluded. That source needs no held cover of its own: a field-set move leaves
it as current as the stamp already found it.

**The held vouch.** Every fresh answer is held together with its stamp and profile, and the held
answer is served in place of a recomputed one on two grounds. First, a rendered-field-set move
emptied the store without moving the stamp, so an answer computed at that stamp is one nothing
has invalidated; the refresh the move arms replaces it with an earned one.

Second, an edit moved the stamp past the held answer while a re-answer is demonstrably on its
way. The held answer then serves every field the edit did not touch, the edited fields paint as
they would with nothing held, and the serve condition is re-checked on every read.

The profile match guards both grounds: an answer about one selection of rules never vouches for
another. A served answer describes the model as it stood when the answer was computed until the
pass behind it lands.

`IsFormValid` lags the same way. An answer an edit has outdated never writes it, whichever check
computed it (a submit, a refresh, a load, a submit-profile live pass or a probe). `IsFormValid`
keeps the answer it had until the check that answers the edit writes the current one.

"On its way" (`ReAnswerOnItsWay`) means one of six things. A pass is in flight whose landing
answers the submit selection: a submit, a refresh, a load, or a live pass whose channel resolves
to the submit profile instance. A narrowed live pass promises nothing itself and counts only for
a refresh or a validity check armed, or running, behind it.

With no such pass in flight, an open live-debounce window on a submit-running channel counts. So
does a refresh an edit armed, or one a server apply armed for answers it held back, until it
begins (one a field-set move alone armed does not count), and so does an armed validity timer
while `TrackFormValidity` is on. Each counts only under a debounce that can fire
(`Timeout.InfiniteTimeSpan` promises nothing).

The fifth is the probe a validity timer's fire started, from the fire until that probe lands,
faults or is cancelled, whatever tracking says by then. The fire numbers it and records when it
started, so only its own exits end it, and the bound below has a start to run from. No other
probe is consulted: those are fire-and-forget, with no start time to bound them by.

The sixth is the handler of a committed change, a `Forget` call or a server apply, from its start
until it returns, when the branch it is about to run will arm or start one of the five
(`_reAnswerArmsBeforeReturn`). The publishes that handler raises before the arm then serve a held
vouch, so a first touch does not drop every green sibling. A nested change keeps an outer handler's
promise through its own run.

One configuration therefore blinks on an edit as a form with nothing scheduled does: a narrowed
live channel with `TrackFormValidity` on and any `LiveDebounce` but one that never passes,
before any submit, re-answers only through the probe, and its vouch waits for that landing.

**The bound.** A pass in flight counts only while it is younger than `HeldVouchBound`, thirty
seconds. The bound is the current pass's age, never the held answer's, and past it nothing armed
behind the pass can stand in for it, the running handler's coming arm included. The running
validity probe counts under the same bound, measured from its fire.

A hold across an edit is therefore bounded: a form whose pass hangs loses those borders at the
next read rather than keeping them for ever, and a rule slower than the bound loses the held
green early, the conservative direction.

Each edit against a validator that hangs again starts a fresh pass with a bound of its own, so
the same held answer can be re-served for another bound per edit, the edited fields excluded
throughout.

**What drops the hold** is `Abandon`, reached from three places. A current pass ending without
landing calls it, whatever ended it. A fault of any kind, a caller's cancellation of a submit or a
load, and a throw as the pass began are among those ends. Only a submit and a load carry an external token.

The running validity probe calls it when it faults or is cancelled, and publishes a notification
round, as a pass ending without landing does. The opening of `DiscloseLoadedValuesAsync` calls it
too, declaring the model moved out from under everything the hold describes.

A superseded pass is not a drop. Its end sits behind the version gate, so it never abandons, and
the answer then stands or falls on whether its displacer, or an arm, still promises a re-answer.
An older validity probe ending while a newer fire's probe runs ends nothing, on the same terms.

Every pass that ends while still current, landed or not, also moves the coverage version, so the
next coverage read recomputes rather than standing on a cache that predates the end.

## Supersession and deferral

Only one pass is in flight at a time. Starting a new pass moves the engine's version, takes over
the descriptor that names the current pass, and then cancels the older pass's token. The order
matters because cancelling can run the older pass's end at once, and that end must find a newer
pass already in place.

The older pass's answer, if it arrives at all, is discarded: every write a pass makes is gated on
its version still being the engine's own. If the cancel throws (a callback a rule registered on
its token threw), the newer pass ends without landing. A submit's or a load's caller gets the
throw, and a pass the engine started itself hands it to the form's boundary.

A callback on that token can also start a pass of its own. With no `LiveDebounce`, one that edits
a field starts the edit's live pass, which supersedes the newer pass inside the cancel unless the
newer pass is a submit or a load. A pass superseded this way produces no pending scope, so the
scope on record stays the nested pass's.

A refresh superseded this way takes none of the fields edited within its window, and the next
refresh lights them. Once `HasSubmitted` is true, a narrowed live pass superseded this way still
hands a cancelled refresh's fields to the next refresh. The nested pass cannot do it in its place,
because it read those fields as the narrowed pass's own.

The engine calls this supersession, and the newer pass supersedes the older. On screen it is the
reason you only ever see the answer for what you last typed ([Async validation](async-validation.md)
has the reader's view). Deferral is the other relationship, a pass that stands down rather than
superseding, and which pass yields to which is written in kinds.

- A **live pass** never starts while a submit or a load is in flight: an immediate one returns
  without running, and a debounced fire records that it waited, so the end of the pass in flight
  arms its timer once more. Either kind supersedes an older live pass, and the winner's verdict
  answers every engaged field, the superseded pass's fields included.
- A **debounced live fire** also defers to a refresh in flight, because the edit that opened the
  window already happened and nothing else would re-arm that refresh if the live pass cancelled
  it.
- An **immediate live pass** supersedes a refresh in flight instead. After a submit the same edit
  re-arms it; before one, the cancelled refresh belonged to a field-set change and is not
  re-armed, so the submit-selected coverage waits for whatever next answers that profile. With
  the live channel narrowed and `TrackFormValidity` off, nothing refills it before a submit, a
  load or the next field-set move.
- A **refresh** fire defers to a submit, a live pass or a load in flight, or to a give-back a
  submit or load that just ended still owes (below). The end it waited for arms it again, so the
  edit is still revalidated. A refresh does not defer to a refresh: the newer displaces the older.
- An **open debounce window** is not a pass, so nothing defers to it. A refresh that comes due
  first executes the stale rules, and the window's own pass then finds them answered.
- A **submit** and a **load** defer to nothing. Each is started and awaited by a caller, so two of
  them overlapping resolve the way two submits do: the later one takes the descriptor. A submit
  superseded before its verdict landed reports blocked with an empty summary and writes nothing,
  leaving whatever preceded it on screen. Its report is empty when the validator honoured the
  cancellation and its own otherwise.

Disposing the engine supersedes the pass in flight: it moves the version, as a newer pass does, and
clears the descriptor and `IsValidating`, and with them `IsSubmitting`, raising no `StateChanged`.
A rule that ignores the token the disposal cancels still answers, but its pass lands nothing and
arms nothing, so a submit reports blocked and a load discloses nothing.

A load that landed just before the disposal starts no live pass after it: its tail stands down for
a disposed engine, as every timer fire does. A submit or a load called after the disposal throws
`ObjectDisposedException` and starts no pass.

A caller's cancellation of a submit or a load holds even under a rule that ignores the token. The
verdict dispatch reads the caller's token before anything lands, so the pass ends without landing,
as it does when the rule reads the token, and the call throws `OperationCanceledException`. A pass
both superseded and cancelled throws too.

A cancellation that neither the caller, a newer pass nor the disposal made is the rule's own (an
`HttpClient` timeout arrives this way), and it is a fault. Every pass reports it as it reports any
throw, and the validity probe raises `ValidationFaulted` for it.

A submit's outcome carries it as `Fault` while the pass is current. Handed on as a cancellation,
it would read as the caller's, and Blazor drops a cancelled event or lifecycle task without a word.

A timer fire that defers arms nothing. It records that it waited, and the end of the pass it
deferred to, landed or not, arms its timer once at its own debounce. A superseded pass's end arms
nothing, since the pass that superseded it ends later. So a `TimeSpan.Zero` debounce costs one
fire per pass in flight, never a loop.

That arm runs in a dispatch after the landing's. Under a clock that fires a zero wait inside the
arm (`FakeTimeProvider` does), a pass it starts would otherwise begin before the landing's store
rebuild.

A submit or a load that ends without an answer gives back what it displaced. It ends that way when
its caller cancels it or its validator throws, and a submit also when its restarts are spent on a
passing answer an edit outdated (below).

As a submit or a load begins, it records the refresh or live pass it supersedes, with that pass's
pending scope, and it records the fields of every immediate live pass that stands down for it while
it runs.

An end without an answer gives the record back in the dispatch that arms the deferred fires:

- the refresh is armed again, as a refresh fire that deferred is, and once `HasSubmitted` is true
  the fields it was answering wait for it, or for a live pass that runs the submit profile;
- the live pass runs again for those of its fields that are engaged, or not departed, through
  the debounce window when `LiveDebounce` is set and at once when it is not;
- with `TrackFormValidity` on, `IsFormValid` is owed the check a landing an edit outdated owes
  ([the probe's section](#the-trackformvalidity-probe)), but only where it can be stale: a load is
  in the record, a refresh was superseded, or an edit came after the record opened;
- with `TrackFormValidity` on, the same check is owed where a live pass was superseded and is not
  run again (every field the record holds has left the page, the window they wait in never
  closes, or the pass had no field of its own to give back).

A landing drops the record, because its answer stands in for the passes it superseded. A submit
whose answer an edit outdated does not land at first. When its verdict dispatch finds the edit
stamp moved since its check began, it checks again, at most twice, and writes nothing. It
normalizes the model first under `NormalizeOnSubmit`, reads the stamp and the generation again,
and runs its whole selection once more.

The pass stays current through each restart. Its version, token and record are kept, `IsValidating`
and `IsSubmitting` stay true with no notification in between, and every fire that defers to a
submit keeps waiting. A server reply applied during an earlier check still stands at the landing,
since the version has not moved.

`IsSubmitting` is read from the descriptor (a current pass of the submit kind, beside
`IsValidating`), so it adds no source. A second submit keeps it up, a load that takes the
descriptor lowers it, and every end of a submit lowers it as it clears the descriptor.

So the answer that lands, and the `CanProceed` it reports, is for the values the model held as the
last check began. That check also answers the fields whose live pass stood down for an earlier
check, so the landing drops the record whole. On a rule-capable validator the refresh those edits
armed then finds every rule answered.

Once the restarts are spent, an outdated passing answer ends the submit without landing, as a
cancelled submit ends: nothing is written, the record is given back whole, and the outcome is
blocked with an empty summary. An outdated blocking answer lands, because it lets nothing be saved.
That landing gives back the fields of every live pass that stood down for the submit, and drops the
rest of the record.

Those fields go back in the dispatch after the landing, the one that arms the deferred fires, by the
same live-pass route. So each edited field is checked as an edit made just after the landing would
be.

`IsFormValid` is owed only the check the outdated landing already owes. While `RefreshDebounce` can
pass, a rule-capable validator with no later edit runs each rule once for the edit: the given-back
pass runs it, and the refresh that edit armed waits for it and finds it answered.

Under a `RefreshDebounce` that never passes, no refresh runs. A given-back pass that runs the submit
profile answers `IsFormValid` itself, so the owed check stands down for it.

Beside a narrowed one, with `TrackFormValidity` on, the owed check starts the probe at once, and
neither can reuse what the other is still computing. So an async rule both of them run, and neither
has answered yet, runs once in each, as it does for an edit made just after the landing, whose
narrowed live pass and probe start together.

A submit or load can begin before the dispatch that gives the fields back. The given-back pass
then stands down for it, and the owed check waits for its end instead of starting the probe. If
that pass lands an answer for the latest edit, neither runs; otherwise both run at its end.

A submit that lands after checking again owes no such check, since its answer is for the latest
edit. A load never checks again. It gives back nothing at a landing, because the live pass that
follows it answers every engaged field.

A live pass can also stand down for a submit that began after its own edit: a live pass given back
when an earlier submit or load ended can meet a submit begun since that end. That submit read the
edit, so with no edit since it began, the stamp test drops the record whole.

A refresh fire that comes due between an end that detached a record and the dispatch that gives it
back waits for that dispatch, as it waits for a pass in flight. Only that dispatch releases the wait,
so a live pass, a submit or a load that begins and ends in between (the live pass a commit starts,
say) leaves it in place.

With no `LiveDebounce`, the live pass a give-back starts runs at once. A refresh begun after the
submit or load ended, and before its record was given back, would be superseded by that live pass
with nothing left to re-arm it. So the refresh waits, and the dispatch that gives the record back
arms it after the give-back, behind the given-back pass.

A submit or load that supersedes another takes over its record. Whichever ends as the current pass
settles the record, so it is given back at most once.

A field that has left the page and is no longer engaged is owed nothing. A field-set move drops
it from a record open at that move, so a field that leaves while the record is open is not given
back even if it returns before the end.

That prune reaches no field that left before the record opened, or after the end detached it.
Such a field, back on the page and no longer engaged, is given back. One that left before the
record opened came into it with the scope of the live pass the submit or load superseded: a field
of that pass's own, or one it lit for a superseded refresh.

A field `Forget` named is given back unless it has left the page. The verdict skips it, and the
pass is what answers the other engaged fields for the value the page changed.

Every other change already has its answer: its live pass where that runs the submit profile, the
probe an edit or its window started beside a narrowed one, a check or refresh it armed, or a landing
that adopted `IsFormValid`.

A superseded live pass is a case of its own only when nothing runs it again: one that runs again
answers in its own place, the probe that started beside a narrowed one answers, and so does a load
before it. A check where `IsFormValid` is current would only run an async rule a second time.

The owed check stands down when something already on its way answers the latest edit, the
restarted refresh among them. Under a `RefreshDebounce` that never passes, the timer never
fires, so the owed check starts the probe at once, and the probe has no answered-submit
stand-down.

The probe does stand down for a submit or load in flight, and one can begin between the dispatch
that ends a submit or load and the one after it, which owes the check. A handler of the end's
notification can start it, or a work item queued before that dispatch. The owe then passes to
that submit's or load's end, which asks again, and an answer it adopts settles the owe.

While `RefreshDebounce` can pass, the owed check goes through the validity timer, and every
stand-down its fire tests applies to it ([the probe's section](#the-trackformvalidity-probe)),
with one difference.

An answered submit stands the validity check down because each later edit arms the refresh. A
load's own change arms none, so the check owed for a record holding a load passes that test until
a refresh is armed, waiting or running, or a later submit or load lands. Any later landing that
adopts `IsFormValid` drops the check outright, since that answer is the one it was owed.

A superseded pass's pending scope goes to the pass that answers its fields in its place. A newer
live pass takes over a live pass's scope, and a refresh's when it runs the submit profile. A newer
refresh takes over a refresh's. A submit or a load keeps the scope in its record and gives it back
if it ends unanswered.

A narrowed live pass leaves part of the submit profile unanswered. So once `HasSubmitted` is true,
the fields of a refresh it supersedes wait for the next answer under the submit profile, as do the
fields of a refresh a submit or load gives back. Until an answer under the submit profile lands,
the next refresh covers them, and so does any live pass that runs the submit profile.

Before `HasSubmitted` is true nothing waits, because every field a refresh covers then has a live
pass of its own. A field an open `LiveDebounce` window holds has the window's, and a field edited
while a submit ran has the one that follows once that submit ends unanswered.

A field can still read unlit before its answer lands, at moments when no running pass covers it:

- after a narrowed live pass supersedes a refresh, or a submit or load gives one back, until the
  next refresh, or a live pass that runs the submit profile, begins;
- while a load that superseded the field's check runs, since a load covers no field;
- between a submit's or load's end and the live pass it gives back: for one dispatch on a renderer
  that queues its work when `LiveDebounce` is unset, and when it is set, until the window closes
  or a refresh that covers the window's fields begins.

Only a pass still running hands its scope on, so once a pass lands, no later pass lights a field
because that pass covered it. A later pass lights such a field only for a reason of its own, such
as an edit within a refresh's window.

The probe stands down for a submit or a load in flight on the same grounds as a live pass; nothing
cancels a probe short of disposal, and its own stamp decides which probe's answer sticks.

## Rule-level versus whole-profile execution

`IRuleLevelValidator<TModel>` is the optional seam behind everything the store does:
`SelectRules` lists the rules a profile selects, `ValidateRulesAsync` runs a chosen set in one
validator call, and `GroupBySelectionClass` partitions a set into groups no profile can split.
The engine's test is `validator is IRuleLevelValidator<TModel> ruleLevel && ruleLevel.CanValidateByRule`,
asked at each evaluation and never the type test alone, because `CanValidateByRule` is a live
read.

`FluentValidationModelValidator<TModel>` (what `AddFormidable()` registers) reports the
capability true exactly when the wrapped validator is an `AbstractValidator<TModel>` whose
`ClassLevelCascadeMode` is `CascadeMode.Continue` and whose class overrides neither `PreValidate`
nor `ValidateAsync`. A hand-rolled `IValidator<T>` cannot enumerate its rules, so it turns the
capability off.

A class-level cascade stop lets a failing rule suppress later rules within one whole-profile run,
and executing part of a profile can reproduce neither the stop nor its verdict, so the adapter
reports the capability absent. FluentValidation runs `PreValidate` once per validator call, and a
failure it adds belongs to no rule, so one call per selection class would report it once per
class. An override, declared or inherited, turns the capability off as well.

Every call passes through `ValidateAsync`, so an override of it (one that appends a failure, or
forwards to another validator) would also run once per class, and it turns the capability off in
the same way. The rule-level path is async alone, so an override of the synchronous `Validate`
never runs on it and leaves the capability on.

A rule declared inside `DependentRules` is not one of the validator's own rules. FluentValidation
asks the selector about it outside a child context, from inside the rule carrying it. So the set's
selector lists the dependent rules of the rules it holds, at any depth, and hands each to the
selector FluentValidation's global ruleset-selector factory builds for the profile.

A whole-profile run asks that same selector, so a replaced factory decides a dependent rule, and a
child validator's rule, on the rule-level path as it does there.

A dependent rule runs only when its carrying rule runs and adds no failure (a warning counts). A
condition on the carrying rule itself (a `When` block around it) can stop that rule running, and
so can a condition on every check of a `RuleForEach` rule. Conditions on a plain rule's checks
cannot, even on every one: the rule still runs, and its dependents with it.

A row filter on a `RuleForEach` rule (`Where`, `WhereAsync`) cannot stop the dependents either: it
skips rows, and FluentValidation runs the dependents after the rows, whatever the filter skipped.
The rule's own per-row checks stay conditional.

A dependent rule therefore runs in its carrying rule's call, and its failures file in that rule's
set verdict. The edit stamp strands that verdict on any edit, whichever field the edit names, so
the next check whose profile selects the carrying rule runs it again, with each dependent rule that
profile admits.

Where the edit starts a check of its own, that check runs the carrying rule again, unless a narrowed
`LiveProfile` leaves out that rule or a dependent rule. Under a `LiveDebounce` of
`Timeout.InfiniteTimeSpan` an edit starts none.

What the edit's check leaves out, or every such rule when the edit starts none, waits for the next
check by the submit profile. That is a refresh, the validity check while `TrackFormValidity` is on,
a load, or the submit itself. Three things arm the refresh: an edit once the form has submitted or
while a submit runs, a move in the rendered field set, and a server apply that held answers back.

A dependent rule whose ruleset membership does not follow from the validator's own rule above it
(it lacks a ruleset that rule sits in, or sits in one while that rule sits in none) marks the call
profile-scoped, as a child validator's rule does. Where `LiveProfile` differs from the submit
profile, such a set then runs once under each. `GroupBySelectionClass` gives a rule carrying
`DependentRules` a group of its own, sparing its siblings the mark.

The adapter reads the dependent rules at each call, so a `DependentRules` call made after the form
first listed the rules runs too. A dependent rule inside a child validator, a `ChildRules` block or
an `Include()` is asked about in a child context and answered as any child rule is. So is a rule
of a child validator or an `Include()` attached inside `DependentRules`: its membership is measured
against the validator's own rule above it.

Whichever path runs, the engine takes its `IModelValidator<TModel>` once, when it is built (the
root's `Validator` parameter, else the container), and keeps that instance until the root rebuilds
it (`FormidableForm` on a `Model` swap or `ResetAsync`, `FormidableValidator` on a new cascaded
`EditContext`), so a memo held as a field on the validator outlives every pass.

**The whole-profile path and its price.** A validator without the capability gets the whole profile
in one `ValidateAsync` call per pass: correct, unoptimised. Nothing is reused between passes, so a
post-submit edit validates the whole profile once in its live pass and once in its refresh.

The vouch reads the last whole-model answer instead of the store, which a live pass supplies only
where it ran the submit profile with `TrackFormValidity` on. Every probe is a whole submit-profile
validation of its own.

Rule-level `.Cascade(CascadeMode.Stop)` is unaffected: it stops inside its one rule's chain and
never flips the capability. A decorator that derives from `DelegatingModelValidator<TModel>`
forwards the capability; one implementing `IModelValidator<TModel>` alone presents none, and
loses the rule inspection seam behind the required indicator the same way.

The base withdraws the capability itself where the `ValidateAsync` a call reaches is declared in a
class with no `ValidateRulesAsync` override of its own or below it. The rule-level path never calls
`ValidateAsync`, so it would skip whatever that override adds. The base reads both as method groups
on the instance, which name the classes declaring them, and keeps the answer. An override of
`Validate` alone leaves the capability on.

The load's vouching half reads the inspection seam too: `DiscloseLoadedValuesAsync` confirms a
good loaded value only where the validator lists the fields its rules speak for, so a validator
that cannot be inspected discloses a non-empty loaded value its rules fail (the error names the
field) and confirms none of the good ones.

**Selection classes.** The FluentValidation adapter's class is a rule's ruleset membership: two
rules with the same memberships are admitted together by every profile. An `Include()` rule, any
rule reaching a child validator and any rule carrying `DependentRules` take a group of their own,
so the profile-scoped verdict such a rule can record never marks a sibling.

## Disclosure internals

[Disclosure](disclosure.md) has what a reader sees of all this; the parts are below.

### The reveal ledgers

The reveal ledgers are two sets of fields: error sites and advisory sites. A blocked submit
resolves every error to its field and reveals each field whose visibility answer is yes
([`DisclosureOverride`](options.md#disclosureoverride) first, rendered registration otherwise).
Reveal is field-granular: a revealed field's errors then disclose whole, an override's no on one
sibling notwithstanding. The advisory ledger takes the visible advisories' fields the same way.

The submit view's advisories for a field disclose where either ledger holds the field: an error
site keeps a warning it also picked up, and an advisory site keeps its own.

The ledgers merge by union. A field once revealed stays watched, so an error that returns after
being fixed rediscloses at the next pass to answer the submit profile, with no further submit. A
server apply is also a disclosure event: each issue it lands unions its field into the matching
ledger. Only a successful submit resets them, errors un-revealing wholesale and the advisory
ledger re-freezing to the fresh sites.

Only `Forget` takes a single field out, of both ledgers at once
([what `Forget` clears](#what-forget-clears)).

A refresh touches neither ledger. Its fresh answer is read through the standing ledgers, which is
why a fixed field clears (its rule stopped producing the issue) and a field revealed by nothing
stays quiet until a submit or a server apply reveals it.

### The live view

The live view is the filed verdicts read through the engaged set, and under the default
[`LiveDisclosure`](options.md#livedisclosure) engagement is the only predicate besides the submit
hold below. A field that has left the page (something registered it once and nothing renders it
now) leaves the engaged set and its verdict goes with it, unless `EngagedAndVisible` keeps it
(below). A field nothing ever registered has not left, which is the native-interop bridge
contract.

A field `Forget` names leaves the engaged set the same way, its verdict with it, under either
policy.

A field a keep-registered registration retains has not left either, which is what lets a
virtualized row scroll out of view and keep its messages.

`EngagedAndVisible` additionally filters each live issue on the same override-aware visibility
the reveal uses, uniformly across every surface, the store included.

Under `EngagedAndVisible` the departure prune keeps a departed field engaged while its live view
shows an issue whose path still resolves to it (`KeptByOverride`). Off the page, that view holds
only the issues `DisclosureOverride` answers `true` for, and nothing while a hold keeps the field
back, so the override's message outlasts the departure, the refresh it arms and the field's
return.

The answer is taken again at every field-set move, against the issue paths the last live pass
filed. A row deleted while on screen departs at that move, and its path then names the row that
moved into its place, or none, so its verdict goes at once.

After a list change moves a kept row to another index, the path it was kept by names its old index
until a live pass re-files its verdict. A field-set move reconciled before that re-file drops the
row: an open `LiveDebounce` window or an awaiting rule delays the pass, and a list edit with no
notification starts none.

A row deleted while already off the page moves no field set: it stays until a live pass answers it
empty, a submit lands, a later move finds its path naming another row (or none), or `Forget` names
it.

The submit hold sits ahead of either policy, in `LiveViewOf`. While `HasSubmitted` is false and
the registry holds the field, `LiveViewOf` answers `null`, so nothing from the field's live view
shows on any surface. The live pass still runs and files the verdict.

The registry holds a field for three reasons: a component registered with `WaitForSubmit` stands;
a holding registration ended and the root's reconcile has not yet settled the hold it left (a
released hold); or no component is registered for the field and the keep-registered retention it
kept holds.

The first answered submit, or `ApplyServerIssues`, sets `HasSubmitted`, and the store rebuild that
follows that write discloses the verdict with no pass of its own. A submit that ends without landing
never sets it, whatever ended it, so the hold stands. That includes a submit whose restarts were
spent on a passing answer an edit outdated.

The registry keeps one entry per field: how many registrations stand, how many of them hold, and
the retention the field's last visit left. A visit runs from a registration arriving on a field
with none standing to the last one ending.

Apart from the entries, the registry keeps the fields with a released hold, because that hold
outlives an entry a non-kept departure drops. It counts every field it holds, so a form that holds
nothing answers before any lookup.

A retention holds only while no component is registered for the field, and only if a registration
that ended during its visit was kept and held as it ended. Every such registration counts, not
only the last to end. A kept waiting `FormidableField` is disposed ahead of the kept plain input
it wraps, and the retention the two leave still holds.

A registration arriving on a field with none standing starts a new visit and forgets that count,
and a component registered for the field says what it wants now. So a hold left by a departed row
cannot keep its re-created, non-waiting successor quiet, and does not return when that successor
leaves.

A registration's hold changes in place (a change of hold, below). A component's `WaitForSubmit`
reaches its registration at the component's next render, and moves neither the registry's version
nor its `Changed` event, so no root reconciles for it.

A field starting or stopping being held is a flip. When a registration arrives, a registration
ends or a hold changes, and that flips the field, the registry raises `HeldStateChanged` at once,
from inside the render batch.

That covers a holding registration arriving, a plain one arriving over a holding retention, a plain
one ending last over a retention that holds, and a change of hold. A second holding registration of
an already held field raises nothing.

A holding registration that ends never flips its field there. Its released hold stands until the
root's reconcile calls `SettleReleasedHolds`, which raises `HeldStateChanged` for each field that
then stops being held.

Before `HasSubmitted`, the engine answers a flip only when the field is engaged and its filed live
verdict carries an issue of any severity. A flip moves no other field's view, so the engine patches
that field's store entries alone (`PatchStoreFor`), at once. A field with nothing filed, or whose
rules passed, reads the same held or not, so its flip costs nothing.

The patch then requests the batch's notification. `OnValidationStateChanged` and `StateChanged` go
out once per render batch, from a post past it (`BatchPost`), however many fields the batch flips.
Warnings and infos count because that `StateChanged` re-renders the kit's surfaces that show them,
though the store carries errors only.

The patch is synchronous, so a component rendering later in the same batch reads it: a native
`ValidationMessage` in a mounting waiting row shows nothing. A surface that rendered earlier in the
batch (a summary above those rows) catches up in the posted round. No consumer event handler runs
inside the registry, so one that throws cannot keep a registration's handle from its component.

A throw from a handler in the posted notification goes to the root, as a posted reconcile's does
([the verdict store](#the-verdict-store)).

One consumer delegate can run there. Under `EngagedAndVisible`, patching a field that stops being
held reads `DisclosureOverride` for each issue, through `LiveViewOf`. If it throws as a plain
registration arrives over a holding retention, the registry takes that registration back before the
throw reaches the arriving component, so nothing stays registered without a handle.

A change of hold that ends the field's hold reads `DisclosureOverride` too. If it throws there, the
registration's new hold stands, and the throw reaches the component whose `WaitForSubmit` changed,
which already holds its handle.

If `DisclosureOverride` throws during the settle, every other field still settles before the throw
reaches the reconcile, and the reconcile is left to the form's next render, the next post, a
`NotifyFieldSetChanged()` call in attach mode, or a `MarkServerRequest()` or marked
`ApplyServerIssues` call (any but the default mark) on either root, as for any handler that throws
during it ([the verdict
store](#the-verdict-store)).

A field whose last registration left with no retention has departed rather than stopped waiting.
The engaged set learns of a departure only when the root's rendered-field-set reconcile runs, so
until then a departed field is still engaged. Ending its hold before that would show the message
it was holding on every surface outside the departing subtree.

That is why an ended hold waits for the reconcile. A waiting `FormidableField` is disposed before
the plain kit input it wraps, so for the rest of that batch the field is still registered, and only
the standing hold keeps it quiet.

The reconcile's departure prune drops the verdict with the engagement and rebuilds the store, and
only then settles the released holds. A held field's live view shows nothing, so the prune never
keeps one engaged ([the live view](#the-live-view)). A field that left has nothing to show, and a
field still on the page shows its message from the settle on. Each root runs the reconcile once
the batch that removed the registration has rendered.

`FormidableForm` runs the reconcile
from its own `OnAfterRenderAsync` when the form rendered in that batch, and otherwise from a
continuation it posts past the batch. `FormidableValidator` always runs it from the continuation it
posts, since its own `OnAfterRenderAsync` does not reconcile
([the verdict store](#the-verdict-store) has both paths).

No flip ever reaches the engine for a field that has left while it is still engaged. A flip at
once concerns a registered field, and a flip at the settle comes after the prune, so
`OnHeldStateChanged` has no departure test of its own.

Every flip reaches the engine through `HeldStateChanged` as it happens, not through a root's
reconcile, so it reaches every surface under either root, a component a nested render mounts
included. The exception is the end of a released hold, which comes from the reconcile, through its
settle. A holding retention is not a released hold: a plain registration arriving ends it at once.

Nothing else reads the hold: `IsFieldValidating`, the submit-coverage vouch behind
`formidable-valid` and `IsFormValid` never consult it, so a held field that passes still turns
green, its running check still shows pending, and `IsFormValid` counts a held failure. The gate
never meets a hold, because only an answered submit or a server apply arms it, and each has
already set `HasSubmitted`.

### The gate latch

A blocked submit that disclosed no error on a visible field arms the gate. It disclosed either no
error at all, or only errors on fields that are off the page now, which an earlier submit or a
server apply revealed. A server apply arms it too, when it landed errors and none of them is on a
visible field.

Any submit that disclosed an error on a visible field, or passed, disarms it, and nothing else
does: an apply never disarms it. Visible is the reveal's own override-aware test
([`DisclosureOverride`](options.md#disclosureoverride) first, rendered registration otherwise),
asked as the arming runs.

Whether the gate shows is a predicate over the sources and the rendered field set, recomputed on
every read: armed; a submit or server error standing; no server error on a field the visible test
passes; no submit error on a revealed field that is not held back and that the visible test
passes; and the live view carrying no error that is on a rendered field or that the override
answers `true` for.

Rendered is `IsRendered`: the model-level field, or a registered field, kept registrations
included. The live clause does not ask the visible test, because that test asks the override
first. An override answering `false` for a registered field would keep the gate beside that
field's live message, which the default live policy shows whatever the override says.

On a field that is neither registered nor the model-level field, such as a native input with no
anchor, only an error the override answers `true` for counts: nothing tells the engine whether
such a field is on screen. A departed field the live view holds engaged is such a field too.

A revealed field stays revealed off the page, so the summary keeps listing it and its message is
back the moment it returns, but it explains the block only while it renders. A server error is
stored whatever renders its field, and it too explains the block only while the visible test passes
for it. A held-back field's client errors are not shown at all, so they explain nothing.

A field-set move can therefore change the answer while the gate is armed and a server error stands
or a revealed field shows its client errors (`GateTurnsOnVisibility`). There
`OnRenderedFieldsChanged` rebuilds the store, with no pass, when the move flips the gate: when
`GateActive` no longer matches the gate the store carries (`_storeShowsGate`, which `RebuildStore`
records). A field returning takes the gate down at once, and leaving again brings it back.

For a server error, the refresh a returning field arms leaves the reply standing when no field
departed with it ([what replaces the server's answer](#what-replaces-the-servers-answer)), so a
server-only error stays on the field that returned. An edit that came with the move still lets that refresh
replace the reply. The refresh a leaving field arms replaces the reply, and a server-only error goes
with it.

Outside the case `GateTurnsOnVisibility` names, a move changes the gate through the live view, or
through a field nothing registered that starts registering while it carries a live error. The live
view's own rebuilds (the departure prune's, and the `EngagedAndVisible` republish) cover the first.

For the second, `OnRenderedFieldsChanged` rebuilds when the store carries a gate the predicate no
longer holds. The rebuild rewrites the store and notifies, so Blazor's components, which read the
store, and the kit's, which re-render on the notification, drop the gate at the move with no pass.

The reverse needs no test of its own: at a move, the gate comes back through the live clause only
when a registered field carrying a live error leaves. The departure prune drops that verdict and
rebuilds, or, for a field it holds engaged, the `EngagedAndVisible` republish does: a field is
held engaged only under that policy, and only while a verdict stands.

While the gate is unarmed, a move pays it two flag tests; while it is armed, a
`GateTurnsOnVisibility` read, and a predicate read while that holds or the store carries a gate.

The arming half matters: an error that starts failing on a never-revealed field after a submit
that disclosed an error on a visible field raises no gate, because no blocked submit or apply was
ever short an explanation, and on the submit channel the field stays quiet until a submit or a
server apply reveals it.

`FirstErrorFocus` takes the first error in the visible list. Under `FormidableForm`, a reading order
resolved for the page as it stands holds the form itself and only the fields with an element on
the page, and `GetVisibleIssues` sorts every other field after them. So a submit, or
`FormidableForm.ApplyServerIssues`, that raises the gate beside a hidden field's entry moves focus
to the form.

Before an order has resolved, the engine's own order applies, as it always does in attach mode.
That order lists the gate before the fields it stands for, so the move aims at the form there too.

While the predicate holds, the views synthesize one model-level issue from
[`DefensiveGateMessage`](options.md#defensivegatemessage), built afresh from the option at each
read. There is no stored entry, so a refresh has nothing to delete.

Three kinds of error dissolve the gate: a submit error on a revealed field that is not held back
and that the visible test passes; a live error that is on a rendered field or that the override
answers `true` for; and a server error whose field the visible test passes.

A server error the override answers `false` for is never stored, so it never stands. A warning does
not dissolve the gate, because it does not say why a submit was refused.

A clean submit-profile answer dissolves it once no server error stands, and a passing submit
disarms it whatever stands. A clean answer that leaves the reply standing, such as the apply's own
re-check or a live pass, does not dissolve it while every standing server error fails the visible
test.

### What `Forget` clears

The recipe for [emptying a field in code](recipes.md#i-want-to-empty-a-field-in-code) sends you
here. `Forget` runs the path a field-changed notification runs (`HandleEdit`), with one difference.
Where a committed change touches and engages its field, a forget takes each named field out of every
record that shows something for it (`ForgetAnswers`).

Those records are the touched set; the engaged set, with the field's live verdict
(`LeaveLiveChannel`, the removal a departure shares); Blazor's modified flag
(`EditContext.MarkAsUnmodified`); both reveal ledgers; the server store's errors and advisories;
and the held-back set. When any of them held a named field, the store is rebuilt once, so the
removals reach the page in one publish however many fields the call names.

The call tests its argument for `null` first, then returns at once on a disposed engine. Past that
line it would clear the modified flag on an `EditContext` that, under `FormidableValidator`, belongs
to the page, and start a check, which a disposed engine refuses by throwing.

It copies the fields into a set before anything is published. The call publishes its removals and
then reads the fields again, for the window, the pass and the refresh it arms. So a `StateChanged`
handler that rewrites the caller's array inside that publish does not change which fields those
light. The set also makes a field named twice one field.

An empty set returns too: the stamp stays, nothing publishes, and a mark taken before the call is
still current.

As an edit, the call moves the edit stamp once, before anything can start a pass. So a pass begun
before it cannot claim to answer it, and a marked reply sent before it is dropped. Each field is
noted with the coverage tracker (`NoteEdit`), so a held vouch served across the call does not vouch
for it.

The promise a committed change makes before its first publish (`_reAnswerArmsBeforeReturn`, from
`ChangeArmsReAnswer`) is made before the removals publish, so another field's held valid class
survives that publish.

`HandleCommittedChange` then arms or starts what an edit does, on the same conditions: the live
pass at once (with the probe beside a narrowed live profile under `TrackFormValidity`) or the
`LiveDebounce` window; the refresh once `HasSubmitted` is true or a submit is in flight; and
otherwise, under `TrackFormValidity` with a window that never closes, the validity check. A submit
in flight checks again, as for any edit made while it runs.

The named fields join those checks' scopes as a committed field does, so each lights the pending
indicator while its check runs. The verdict that lands skips them, because they are no longer
engaged. A field that held nothing still counts: the call is an edit whether or not it removed
anything, and `ChangedFields` names only the fields whose view moved.

The stored submit answer loses the named fields' entries as well, errors and advisories. No view
shows them once the field is out of the ledgers, but the gate predicate counts a stored error
whoever shows it, and one left in place would speak for the value the page has just replaced.

The next check under the submit profile (by default the pass the call starts) files what the rules
say of the value the field holds. Where no such check follows, the stored answer says nothing of
the field until the next submit or load.

The call leaves one record alone on purpose, though a reader might expect it to clear it. The gate
latch stays as it was: a forget neither arms nor disarms it.

`GateActive` is read again once the removals are made, and the store is rebuilt when its answer
differs from the gate the store carries, whether or not any other record held a named field. So a
gate that stood only for errors on named fields, the server's or the stored answer's, goes in the
call's publish.

An armed gate can show again afterwards. Once the stored answer holds an error for a forgotten field
(a check under the submit profile found it failing), no revealed field and no live view shows that
error, so the predicate holds while nothing else on the page explains the block.

The registry is told of each named field (`NoteForgotten`), and a kit input registered for it drops
a commit it holds for a blur under `InputUpdateMode.OnBlur`. Reported after the call, that commit
would touch and engage the field for a value the page has replaced. A commit made after the call is
held and reported as ever.

Messages another validator wrote for the field stay in the `EditContext`, and on .NET 11 so does
Blazor's own pending flag for it. The call raises no `NotifyFieldChanged`, so those validators do
not check again.

### The message-store projection

`RebuildStore` clears the `ValidationMessageStore` and re-adds,
in order: the fault issue; every field the submit error view has entries for (the gate,
ledger-revealed client errors, server errors); then every engaged field's live errors whose
message the submit view is not already showing for that field. Advisories never enter the store,
so a native `ValidationMessage` sees errors only.

The rebuild runs at every round that moves what the store projects. Those rounds are a pass's
verdict apply, a server apply, a fault report, a `Forget` call that removed anything or moved the
gate, and a departure that dropped a filed verdict.

Three field-set changes count too: one that turns the gate on or off through a revealed field's or
a server error's visibility, one that took down a gate the store still carries
([the gate latch](#the-gate-latch)), and under `EngagedAndVisible` one with filed verdicts
standing.

A hold starting or stopping before `HasSubmitted`, on a field that is engaged, has an issue filed
and has not departed, rebuilds nothing. It patches that field's entries alone and requests one
notification for the render batch ([the live view](#the-live-view)).

The gate latch, though a source, adds no round of its own: a submit's verdict apply arms or
disarms it and a server apply arms it, rounds the list above already counts. The two field-set
rounds that turn on the gate, one when a revealed field's or a server error's visibility flips it
and one that took down a gate the store still carries, belong to the gate predicate, which reads
which fields render.

A round that moves only a pass's own state or the submit coverage publishes a notification and
rebuilds nothing.

### Read order

`GetIssues` lists a field's submit errors, then its advisories, then its live
issues, each later channel minus any message already showing for the field, and the fault last.
`GetVisibleIssues` collects channel by channel across the form (the fault first, then every
field's submit errors, advisories and live issues) and sorts by the page's field order when the
root resolved one.

`FormidableForm` asks `IFormidableFieldOrderService` for the reading order after a render only when
the registry's version moved. It asks again whenever the module's layout observer (`observeLayout`,
private to the library's script, outside the interface) reports a change under the form element: a
keyed reorder moves elements and registers nothing. A resolve that returns after a newer
one started is discarded, and an interop failure or a null answer is retried on the next render.

The observer's report runs that resolve on the renderer's dispatcher and renders nothing. The page
the report describes is already drawn, and a render of the form would run the consumer's markup
again for a change the consumer's components did not make.

Within the submit view the client's errors and advisories are merged first (`MergeServer`): a
server issue whose message and severity both match one the client already shows is dropped, the
client copy winning. `ExceptShadowed` is the separate, message-only filter on the issue reads
that drops any issue whose message is already showing for the field, whichever channel said it
first.

`FirstErrorFocus` is the one helper every focus move goes through. A blocked submit and a server
apply carrying errors take the first error from that visible list, or the first visible issue
when no error is on it; a summary click names its own field.

## The `TrackFormValidity` probe

[`TrackFormValidity`](options.md#trackformvalidity) keeps `IsFormValid` current with a standalone
submit-profile evaluation that is not a pass. It never calls `BeginPass`, discloses nothing,
writes no message, and never touches the pending indicator. One probe runs at construction, so a
pristine form answers truthfully.

After that the probe runs only where no live pass runs the submit profile. The exception is the
probe behind a load an edit outdated under a `RefreshDebounce` that never passes, which starts at
once and can run beside the live pass that follows the load.

On the default profiles the live pass itself is a submit-profile answer: it evaluates the whole
model under the submit profile and writes the submit projection, so its landing adopts `IsFormValid`
as a submit, a refresh or a load does, under the same stamp rule.

A probe beside it would run a still-unanswered async rule a second time, since neither could reuse
what the other was still computing.

So the probe starts at the live pass's own cadence only beside a narrowed live pass: inside every
field-changed notification, or once per window when `LiveDebounce` is set. A window's fire whose
every accumulated field has left the page starts no live pass, and runs the probe on any profiles.

On a validator that cannot be taken rule by rule, a live pass that adopted `IsFormValid` also
records its answer as the vouch's coverage source, as the probe would have. With tracking off it
records nothing.

`Timeout.InfiniteTimeSpan` is the exception, because its window does not close. There a field
change that arms no refresh (no `HasSubmitted`, no submit in flight) arms the validity timer at
`RefreshDebounce` instead, one sliding window, so a burst of changes is one probe. It arms none
while a refresh an edit armed has still to begin (below).

A fire whose check is no longer armed does nothing at all. On a dispatcher that queues work, the
timer can post its fire before a landing drops the check, and disarming the timer cannot recall
that post. Every arm sets the flag before the timer can fire, and a check waiting for a pass keeps
it, so a fire that still has a check to answer always finds it set.

Otherwise the fire tests for a stand-down: the engine is disposed, tracking is off, a submit has
answered, an edit or a server apply that held answers back has armed the refresh, or a probe or a
live pass that runs the submit profile has already begun at the current edit stamp. A server
reply that arms no refresh does not stand it down, since the reply answers nothing the probe
computes.

An answered submit does not stand down the check an unanswered load owes, because a load's own
change arms no refresh. The fire's other stand-downs apply to that check unchanged. The
answered-submit stand-down applies to it again while a refresh of any origin is armed, waiting or
running, and once a later submit or load has landed.

A probe or such a live pass already begun at the current stamp stands down the check armed behind
an outdated landing (below), once a later edit has started its own. Under a window that never
closes no edit starts either, but the live pass that follows a load does, so a check an edit armed
while the load ran stands down for it once it begins.

Otherwise, while a submit or a load is in flight, the fire records that it waited and keeps the
flag, as the live timer's fire does, and the end of that pass arms it once more. Otherwise it
clears the flag, marks the probe it starts as running, and starts it.

A refresh an edit or such an apply armed can wait for the same pass. Both are then armed at that
pass's end, at `RefreshDebounce`, so both come due at one instant, and a real timer gives no order
between them.
So the stand-down for that refresh is decided at the arm: the check is dropped and its flag
cleared, and a refresh that begins first cannot leave it nothing to stand down for.

An edit that arms the refresh decides the same way, at its own arm, and so does an apply that arms
it for answers it held back. Each drops a validity check still armed or waiting, whatever armed it
(the check an unanswered load owes included), disarming its timer and clearing its flag and its
record.

Without that drop the two could still come due together: a submit or load that ends unanswered
arms its waiting check again, and an edit in that millisecond arms the refresh.

The refresh an edit or such an apply arms adopts `IsFormValid` for the whole model and counts as
a re-answer on its way, so a probe beside it would only run a still-unanswered async rule a second
time. That refresh also waits out a submit in flight and runs whether the submit answers or is
cancelled, which is why the fire tests for it before it defers.

After `HasSubmitted` no change arms the validity timer at all. A probe due with the refresh the
same change armed could fire once that refresh had begun, with no armed refresh left to stand down
for.

Before `HasSubmitted`, a change arms none while a refresh an edit armed has still to begin, for the
same reason. Such a refresh outlives a first submit that ends without an answer, when an edit made
during that submit armed it. It begins after the change, so it answers that change.

Under a `RefreshDebounce` of `Timeout.InfiniteTimeSpan` the timer never fires, so
`IsFormValid` moves only on a submit, a load, the live pass that follows a load where it runs the
submit profile, or the probe that starts behind one of them when an edit made while it ran has
outdated its answer, or when it ended without an answer while `IsFormValid` could be stale.

The probe stands down for a submit or a load in flight, which computes the same quantity for the
model it read and adopts it, unless an edit after its begin has outdated it (below).

A pass that lands with its answer adopted drops a validity check armed or waiting for it,
disarming its timer and clearing its record. Every kind that adopts does so: a submit, a refresh,
a load, and a live pass that runs the submit profile. That answer is `IsFormValid`'s for the
latest edit, and a probe behind it would only run an async rule a second time.

Kept, the check would also stand in for the one a later load owes as it ends unanswered. Behind
an answered submit its fire stands down, so the load's own change would go unanswered. An edit
made while the pass ran outdates the answer, which then adopts nothing, so the check stays at its
own time as that edit's answer.

On a rule-capable validator the probe plans against the store exactly as a pass does, executes
the submit-selected rules with no fresh verdict at its begin stamp, and files what it ran. On any
other validator each probe is one whole submit-profile validation, recorded as the vouch's
coverage source.

A probe whose every selected rule is already answered executes nothing and files nothing; it
still writes `IsFormValid` from the served verdicts. A landing that moved a coverage source
publishes one notification round, engine and `EditContext` both, because the valid class reads
that coverage and no pass is there to publish for it.

A check that flips `IsFormValid` also raises `StateChanged` for the flip itself, ahead of that round
when the landing moved a coverage source.

The probe's store write is refused on a stale generation and additionally when an edit arrived
since the probe began: a probe has no version for a fresher landing to supersede it through.

A pass's own filing carries no stamp check. Behind a fresher pass, the engine's version gate
stops the stale filing; behind a fresher probe, which moves no version, the stale filing stands
and may displace the probe's newer entries. That displacement is conservative: a displaced rule
is left with no served answer and re-executes at the next plan.

Genuine overlap is never collapsed: an evaluation beginning while another still awaits an async
rule has no verdict to serve yet and runs that rule itself.

An all-synchronous plan runs to completion before the call that started it returns, so whichever
of the probe and the pass goes first has filed everything the other would have planned, and they
share in full.

`IsFormValid` is written only when the value flips, and only while tracking is on as the probe
lands. The probe also writes it only while its stamp is still the latest taken and no edit has
arrived since it began.

The stamp alone cannot refuse an answer an edit outdated: on the default profiles the edit's own
live pass takes no stamp as it begins, and inside a `LiveDebounce` window nothing has begun for the
edit yet.

With tracking on, a submit, a refresh, a load or a live pass that runs the submit profile, whose
begin stamp is still the engine's, adopts its own report's validity directly and bumps the same
stamp, so a probe that started earlier discards its answer rather than overwrite a fresher one.

A landing an edit outdated (`AdoptFormValidity` finds `_editStamp` moved past the pass's begin)
writes neither `IsFormValid` nor the stamp, so a probe begun after the edit still lands. The end
of that pass then checks for the edit unless something already on its way answers it, because a
check beside it would run a still-unanswered async rule a second time.

A submit lands such an answer only once it has checked again twice, and only a blocking one; until
then it checks again instead ([supersession and deferral](#supersession-and-deferral)).

Four things answer the edit's `IsFormValid` already: a probe or a submit-profile live pass begun at
the current stamp (`_lastProbeEditStamp`, `_lastSubmitLiveEditStamp`), an armed validity check, an
armed or waiting refresh of any origin, and an open live window (or its waiting fire), whose fire
starts a live pass that answers it, or the probe beside a narrowed one.

A submit or a load that cancels such a live pass as it begins drops its record, since that pass
will land nothing.

Such a live pass also drops its own record if it ends before it gets through its begin, since it
ran no rule: its cancel of the older pass threw, or a handler of its begin notification did. One
whose rule failed keeps the record, because a probe for the same edit would only run the failing
rule again.

A submit or a load that ends without an answer owes the same check at its end where `IsFormValid`
can be stale, under the same test ([supersession and deferral](#supersession-and-deferral)).

The check behind an outdated landing goes through the validity timer while `RefreshDebounce` can
pass, so a burst of edits behind a landing is one check, and starts the probe at once otherwise,
since a timer at a wait that never passes never fires. Like the deferred fires' arm, it runs after
the landing's dispatch.

A submit or load begun before the dispatch that owes this check would stand its probe down, so the
check waits for that pass's end instead ([supersession and deferral](#supersession-and-deferral)).

Probes are never cancelled short of disposal, so under a slow async rule, a narrowed live pass
and no `LiveDebounce` several can be in flight together, each answering for the model state it
started at. A probe that
throws raises `ValidationFaulted` and no form-level fault issue, which would disclose something an
invisible probe promises never to. It raises the event in a dispatch of its own, after the exit that
drops its hold.

The running validity probe also drops the hold when it throws, as the vouch's own section says. It
drops the hold before it raises the event (as a faulting pass publishes before it raises), so a
handler that throws cannot leave green held on a probe that has died.

## The state classes: how `FormidableCss` computes them

This section documents the kit's wiring the reader pages leave to this page, beside the engine's
passes: what a field's state class is computed from, on both surfaces that compute one.

`FormidableCss.Compute` takes a `FieldState` and the configured `FormidableCssClasses` and hands
six booleans to a private `Assemble`: `HasErrors`, `IsTouched || IsModified`, `HasWarnings`,
`HasInfos`, `WouldPassSubmit` and `IsValidating`. `Assemble` is one ternary chain: invalid wins
outright and ungated; a field neither touched nor modified gets the empty string whatever else it
carries; then warning beats info beats valid, and valid alone also requires `WouldPassSubmit`.
Pending appends to whatever that left, or stands alone.

That join happens in exactly one place for every caller. A kit input builds its `FieldState` from
`IFormidableEngine.GetFieldState` (`FormidableInputBase<TValue>.CssClass` through `ComputeCssClass`,
and `FormidableFieldContext.CssClass` on the renderless path), and `FormidableFieldCssClassProvider`
builds its own for a native input from the same engine reads. So the two surfaces disagree on a tier
only where the provider's error read (below) sees another validator's error.

A kit input then merges the result behind any consumer-splatted `class` through `FormidableCss.CombineClassNames`;
the renderless context hands over the pure class, and a native input's merge is `InputBase`'s own.

**The provider's reads.** `FormidableFieldCssClassProvider.GetFieldCssClass` reads `IsModified` and
`HasErrors` off the `EditContext` it is handed (`IsModified(field)`;
`GetValidationMessages(field).Any()`), and `IsTouched`, `IsValidating`, `HasWarnings`, `HasInfos`
and `WouldPassSubmit` from the engine. The engine-sourced reads go through the internal
`IValidatingFieldReader`, which `FormidableEngine<TModel>` implements explicitly.

The `EditContext`'s messages include any other validator's, so a `DataAnnotationsValidator`'s error
marks a native input invalid; a kit input's `HasErrors` reads Formidable's own issues.

**Blazor's own async state, in the .NET 11 build.** An async validator registered on the
`EditContext` (an async DataAnnotations attribute, say) reports to the `EditContext`, not to the
engine. `GetFieldState` and the reader share `FieldPending` and `FieldWouldPassSubmit`, which fold
it in: `IsValidationPending(field)` makes the field pending and keeps it from `WouldPassSubmit`,
and `IsValidationFaulted(field)` keeps it from `WouldPassSubmit` too.

Every surface reads that one answer, so a kit input, `FormidableField` and a native input agree
while Blazor's check runs, after it answers and after it throws.

The engine subscribes to `OnValidationStateChanged`, which Blazor raises as such a check starts,
ends, throws or is cancelled. `HandleValidationStateChanged` reads which of the engine's fields
(the publish's key set, `ViewKeys`) Blazor reports pending and which faulted, and publishes when
either set moved.

So the kit's surfaces redraw as the check starts and ends, as a native input redraws on the
notification itself. The `net10.0` build has none of this.

The engine's own notifications move no Blazor state, and most publish nothing more. One that comes
as the key set grows onto a field Blazor is checking (a reply's error on it, say) finds the pending
set moved and publishes, and of that publish and the engine's own, the later names nothing. Each
look also builds the key set afresh, as each publish's diff does.

The provider probes for that interface once, at construction, with a single `as` check. Where the
engine is any other `IFormidableEngine` (a test double), every engine-sourced read falls back to
`GetFieldState(fieldIdentifier)` at once; no in-between case exists. `Options.CssClasses` is read
at each computation rather than held from construction, so a renamed class reaches a native input
at its next computation exactly as it reaches a kit input.

`FieldState.WouldPassSubmit` is initialized to `true`, so a state built with `new FieldState { … }`
and no engine behind it (a hand-rolled provider, a test double) keeps the `Valid` tier reachable.
`default(FieldState)` bypasses the initializer and zeroes the member with the rest, so a defaulted
state cannot vouch. [The submit-coverage vouch](#the-submit-coverage-vouch) has what the engine's
own answer reads.

**What else a kit input reads per render.** `AddCommonAttributes` reads the field's state and its
issues once each and answers `class`, `aria-invalid` and `aria-describedby` from that one read.
`aria-required` is asked separately, of `GetFieldRequirement`.

The submit profile's presence demands are resolved to fields on the first ask and kept until the
submit profile instance changes or the rendered field set moves, so the per-field, per-render ask
is a dictionary lookup. `RequiredOverride` is invoked ahead of that map on every ask, because it is
the one part of the answer that can change without the validator or the profile changing.

## Ids, focus and the live region

This section documents the kit's wiring the reader pages leave to this page, beside the engine's
passes: how a field's DOM id is derived, what a focus move does on the JS side, and how
`FormidableSummary` keeps its live regions and their entries stable across renders.

### How an id is derived

`FormidableFieldId.For(FieldIdentifier)` produces `formidable-{owner-hash}-{name-hash}-{sanitized-name}`.
The owner hash is `RuntimeHelpers.GetHashCode(field.Model)`, the runtime's identity hash for the
owning instance, printed as eight hex digits. The name enters twice because each copy does a
different job.

The sanitized copy lowercases letters and digits and replaces every other character with `-` (the
model-level field's empty name becomes `form`). It is what makes the id legible and selectable by
suffix, and it collapses names that differ only in case or punctuation (`Url` and `URL`;
`Address.City` and `Address_City`).

The hash of the original name, case and punctuation intact, is what separates those names again.
It is FNV-1a over the name's UTF-16 code units, spelled out in `NameHash` rather than taken from
`string.GetHashCode()`, which is randomized per process and would hand a test computing the
expected id a different answer on every run.

Thirty-two bits over the field names one object owns makes two ids overwhelmingly likely to differ
rather than certain to; the sanitizer collision it replaces is structural and happens every time.
The hash sits before the sanitized name so the name stays the id's suffix.

`MessagesFor` appends `-messages` to that id and owns the suffix: the three message components
render it on their lists, a kit input points `aria-describedby` at it while the field has issues,
and `FormidableFieldContext.AriaDescribedBy` hands it to a hand-rolled control, so a control wired
by hand and the list it describes cannot drift apart.

### When two owners hash alike

The owner segment is narrower than its eight digits. The runtime keeps an object's identity hash
in part of the object header rather than in a full `int`: twenty-six bits of it on CoreCLR, the
runtime under Blazor Server and every server-side render. Among enough owner objects rendered at
once two can draw the same value, and their same-named fields then render the same id.

The odds climb with the square of the count: negligible for the hundreds of rows a form usually
shows, under one percent at a thousand rendered at once, about one in six at five thousand.

The value is drawn from a sequence the runtime advances on each first identity-hash request, so
anything the app asks about earlier moves it along, and nothing a consumer writes can name it. The
engine tells fields apart by `FieldIdentifier` equality (the owner reference and the name), never
by the hash, so validation is untouched.

What a duplicate disturbs is every site keyed by the id. `focusField`, `syncValue` and
`orderFields` each reach an element through `document.getElementById`, which answers the first in
document order, and `FormidableFieldOrderService` keys its resolved order by id, so a shared id
names one field there.

### Focus: what the JS side does

`FormidableFocusService.FocusAsync` is a thin wrapper over the module's `focusField(id, scrollId)`.
It hands the JS side `FormidableFieldId.For(field)` as the focus target and
`FormidableFieldId.MessagesFor(field)` as the scroll target, and returns whatever `focusField`
reports. `document.getElementById` locates both. A miss on the focus id returns `false` at once; a
miss on the scroll id alone is not a miss, because the scroll target falls back to the focus
element itself.

The scroll is `scrollIntoView({ behavior: "auto", block })`, with `block` `"start"` when the
target's bounding height exceeds 60% of `window.innerHeight` and `"center"` otherwise, followed by
`element.focus({ preventScroll: true })`. The answer is read back as
`document.activeElement === element` rather than assumed from the call. That is why an element
that is found and refuses focus reports `false` exactly as a missing one does, and why the two
routes reach the caller as one answer.

Which field a move aims at is chosen above this layer: [Read order](#read-order) has
`FirstErrorFocus`. `TryFocusAsync` then awaits `PrepareFocus` once, tries the element, consults
`FocusFallback` once after a miss, and retries once when the fallback answers `true`.

A newer move cancels that retry. Every move bumps a counter kept per focus service instance in a
`ConditionalWeakTable`. The shipped service is scoped, so there is one counter per circuit or
WebAssembly app, shared by every root and summary on the page.

A move that finds the counter moved on stands down. It looks after `PrepareFocus`, after a first
attempt that missed, and after the fallback answers, so a move overtaken while its first attempt
was out never calls the fallback. Its result is `StoodDown` rather than `Missed`, so `MoveAsync`
writes no miss diagnostic for it.

A caller can ask for one more result. Under `scriptFailureEndsMove`, a focus-service call that fails
as a script call does (`IsInteropFailure`), the first attempt's or the retry's, ends the move as
`ScriptFailed`, with no diagnostic. Only the join asks for it
([How attach mode answers `EditForm`'s validation](#how-attach-mode-answers-editforms-validation)).

The visitor can cancel it too. The shipped `FormidableFocusService` has a retry of its own,
`RetryFocusAsync`, which calls `focusField(id, scrollId, true)`; the move finds it by testing for that
class. A consumer's own focus service, or one wrapping the shipped one, gets a plain second
`FocusAsync` instead.

In the script, a first attempt that misses records the field's id, the element holding focus, and
whether a trusted `keydown` or `pointerdown` has happened since. Two capture-phase document
listeners watch for that press: they are attached at the miss and removed at the first press, or
when a retry spends the record. One record is kept, the latest miss, because only the newest move
retries and every retry follows its own first attempt.

A retry for the recorded id answers `false` without touching focus when a press happened and focus
sits on a control other than the recorded element. A control here is an element in the tab order
(`tabIndex` 0 or more) or a `contenteditable` one.

The miss and the retry both read the focused element down through open shadow roots, because the
document reports a web component's host, outside the tab order, rather than the input inside it. A
closed shadow root hides that input, so focus there reads as the host, which counts only if it is
itself a control.

The body is not a control, and neither is the `tabindex="-1"` `<form>` that a click on text inside a
`FormidableForm` focuses, so that click leaves the retry to land. A fallback that moves focus itself
presses nothing, so its retry still lands.

### The summary's regions and entries

`FormidableSummary` builds each fixed-role region inside its own sequence-number region
(`OpenRegion(3)` for the errors region, `OpenRegion(4)` for the advisories region). Blazor's diff
matches sibling frames by sequence number, so numbering the advisories region after the errors
region's variable-length bands would make its number depend on that content, and a changed number
diffs as remove-plus-insert, replacing the element whose stable identity is the contract.

Isolated spaces pin every region frame to the same numbers on every render, so the element carrying
the role is the same DOM node across renders.

`status` and `alert` each carry an implicit `aria-atomic` of `true`, under which every change
inside a region re-announces the whole of it, so each region spells out `aria-atomic="false"` and
an announcement is the entries that changed. The entries come and go inside a region that stays,
which is what gives `aria-atomic` a region and parts to distinguish.

A bare `aria-live`, which is all [`InlineMessageLive`](options.md#inlinemessagelive) puts on a
message list, carries no such implication, so the message lists spell out nothing.

Entries are keyed. Without a key, sibling `<li>` elements match by position, so correcting the
field the first entry names rewrites the text of every entry below it and drops the last one: a
whole band's worth of churn where one node should have left.

The key is `(IssueKey.Of(entry.Field, entry.Issue), occurrence)`: the entry's field and every
member of its issue but `State`, paired with its ordinal among the entries carrying an equal key.
The entry's `DisplayName` stays out of the key, so re-voicing `ModelLevelDisplayName` renames a
model-level entry in place rather than replacing it.

`State` stays out because it compares through `object.Equals`. A `WithState` payload of a plain
class is a new instance each time its rule runs, so a key holding it would change after every
re-check, and the entry would be replaced for saying the same thing.

Two issues that differ only in their state get the same key, and so do two equal issues (a
validator declaring one rule twice reaches either shape). Blazor does not reject duplicate sibling
keys at every render, so keying without the ordinal would paint such a pair on a blocked submit and
then throw on the next one.

The key's occurrence ordinal is counted per key, not per issue record. Counted on the record, two
issues differing only in state would each take ordinal 0 under one key, and their keys would
collide.

Every entry also restarts its own sequence numbering from zero inside the band's region, so a
matched entry keeps its subtree rather than rebuilding it under a surviving `<li>`.

The message lists key their items the same way, each item numbering its frames from zero inside a
region of its list's own, so a message keeps its item (and any `ItemTemplate` component inside it)
when one above it clears.

## Row identity: how a path resolves to an object

This section documents the resolution the reader pages leave to this page, beside the engine's
passes: how a reported path becomes a field, what a component registers and re-reads, why a keyed
list never trips the row-key checks, and what a field-changed notification publishes before it
returns.

### The walk

Every path the engine turns into a field, a validator's reported `PropertyName` and a server
reply's issue path alike, goes through the registered `IModelIntrospector`
(`FormidableEngine<TModel>.ResolveAll` makes the call, and `ToFieldIdentifier` turns each answer
into an identifier). The engine hands it a whole read at once, such as every issue of a report or
every path a profile declares, in one `ResolveAll` call.

`ResolveAll`'s default calls `Resolve` once per path, so an introspector written against `Resolve`
alone answers as before. The seam is swappable: `AddFormidable()` registers
`ReflectionModelIntrospector` only when nothing else is, and that default is what this section
describes. `PropertyPath.TryParse` cuts the path into segments, property names and indexer tokens
(`Teams[0].Members[1].Alias` is five: `Teams`, `[0]`, `Members`, `[1]`, `Alias`).

A path the grammar rejects resolves to the root model with the whole path as the member name, and
an empty path is the model-level field: the root model with an empty member name.

The walk navigates every segment but the last across the live object graph. A property segment
reads that member on the object reached so far.

An indexer segment reads the item its token names: an `IList` directly under an int token, any
other case through the indexer its token fits (an int token picks the int indexer, any other the
string one, and a type with a single indexer answers with it whatever its key type), and an int
token no indexer fits walks the collection to that position.

On a collection that is no `IList`, an int indexer that reads by id rather than by position reaches
the item with that id. A row object's failure is then filed on the row with that id, or on the
collection where the indexer throws or answers null.

An int token on a collection that is no `IList` and has no indexer that token picks (a `HashSet<T>`,
a `LinkedList<T>`, a type known only by `IEnumerable<T>`) walks the collection to that position.
FluentValidation numbers a collection's rows in the order it enumerates them, so the walk reaches
the row a failure at that index describes. A position past the end, or a walk that throws partway,
stops at the collection.

A single `Resolve` walks from the start to the row and closes the walk. `ResolveAll` shares one walk
among the paths that reach the same collection instance, taken only as far as the furthest row
asked, so a report naming every row costs one walk, not one per row. Either way a walk that throws
partway reaches the rows before the refusal.

A member that builds a new collection on each read (a getter returning `_rows.Where(...)`) hands
each path a collection of its own, so `ResolveAll` walks each to its row, as `Resolve` does, at the
steps one path at a time takes.

A collection's place is the path that reached it (`Rows`, `Teams[3].Members`). A place's first
collection keeps its walk open until the walk ends, the place hands back another, or the call ends.
So a getter read from one place holds one walk at a time, while a member built afresh per row
(`Teams[i].Members`) and read once per row holds one per row.

A collection whose every walk throws as it is closed refuses every row under `Resolve`, so
`ResolveAll` answers again, one at a time, the paths that read it (each walking the collections
above it afresh), and every other path keeps its answer.

A walk refused partway has the paths it refused answered again the same way: those that asked for
a row at or after the refusal. The shared walk stays open across paths, so a getter read in between
can change the collection under it. A `HashSet<T>` then throws at the walk's next step, where
`Resolve` walks the changed set afresh.

The rows a refused walk read before the refusal keep their answers, which a collection that refuses
every later walk would lose if they were read again.

A collection that throws only when a walk is closed before its end goes unnoticed when the call
walks it to the end (a path past its last row does), so those paths keep rows `Resolve` would
refuse.

An iterator whose `finally` block throws goes unnoticed the same way. The shared walk meets the
throw inside its last step, after the last row, so only the paths past it are answered again.

A getter that changes a walked collection without making the walk throw (a `SortedSet<T>` gaining a
row ahead of those read) goes unnoticed as well: the paths after it keep the rows the walk read,
where `Resolve` reads the changed collection.

A sequence of characters is never walked: a string is read through its own indexer, and a
character owns no member a path could name.

Expanding a profile's declared paths follows the same rule. A template expands a level at a time:
each collection the paths open at that level is resolved in one call and counted once, and the
expanded paths are then resolved together.

The required marks, a submit's pending scope and a load each walk such a collection a fixed number
of times, whatever its row count, unless its member builds it afresh on each read, or it, or a
collection reached through its rows, throws as its walk is closed.

The terminal segment never navigates: it names the field on whatever object the walk reached.
Nested and indexed segments mix freely: every non-terminal segment is one `Navigate` call,
whichever kind it is, and nothing orders the kinds.

A segment that cannot be navigated (such as a null value, an unknown member, an out-of-range
index, a missing key or a throwing getter) ends the walk there, at the deepest non-null owner, with the rest of
the path rejoined as the member name. The result is the public record:

```csharp
public readonly record struct ResolvedField(object Owner, string PropertyName);
```

<!-- Source: `src/Formidable/Introspection/ResolvedField.cs` -->

`Owner` is the deepest non-null object the walk reached. For `Teams[0].Members[1].Alias` it is the
`Member` instance at that position when the walk ran. The engine turns the result into a Blazor
`FieldIdentifier` built from the instance, not the path string:

```csharp
public static FieldIdentifier ToFieldIdentifier(this ResolvedField field, object rootModel, string originalPath)
{
    ArgumentNullException.ThrowIfNull(rootModel);

    if (field.Owner.GetType().IsValueType)
    {
        return new FieldIdentifier(rootModel, originalPath);
    }

    // A list or array element is the field Blazor names by the collection and the index, so
    // the brackets go. A list is any collection IsIndexedList accepts: a non-generic IList, or
    // one implementing only IList<T> or IReadOnlyList<T>. FluentValidation numbers a
    // dictionary's entries by position, while Blazor names an entry by its key, so an entry
    // keeps its brackets rather than meet another entry's input; an OrderedDictionary is a
    // list as well, and keeps them too.
    if (IsIndexedList(field.Owner)
        && field.PropertyName is ['[', .., ']'] name
        && TryParseIndex(name.AsSpan(1, name.Length - 2), out var index))
    {
        return new FieldIdentifier(field.Owner, index.ToString(CultureInfo.InvariantCulture));
    }

    return new FieldIdentifier(field.Owner, field.PropertyName);
}
```

<!-- Source: `src/Formidable.Blazor/ResolvedFieldExtensions.cs` -->

The value-type branch is a fallback for an owner `FieldIdentifier` cannot hold, the walk having
ended on a struct just before the member: it keys on the root model and the path string, which
trades row stability away. A row with no members trades it too, by design (below). Only the owner
is tested: a struct earlier on the path, with a class after it, keys on that class like any other
owner.

The list branch names an element the way Blazor does. The walk rejoins a terminal indexer segment
as `"[0]"`, while `FieldIdentifier.Create(() => model.Tags[i])` gives the list and the index as
`"0"`. Dropping the brackets is what lets a row with no members (a string, a number) meet the input
bound to it.

Only an owner `IsIndexedList` accepts takes the branch: a list that is no dictionary. A non-generic
`IList` that is no `IDictionary` passes on a type test (an array, a `List<T>`, a `Collection<T>`).
Any other collection passes when its type implements `IList<T>` or `IReadOnlyList<T>` and neither
generic dictionary interface, as an `ImmutableArray<T>.Builder` or a `JsonArray` does. The token
between the brackets must be a whole index too, digits alone, which is what `TryParseIndex` reads.

That interface read happens once per type, cached in a `ConditionalWeakTable`. It is the Blazor
package's one walk over a type's interfaces, behind a justified trimming suppression: the type is a
live instance's, and the trimmer keeps an interface implementation the `typeof` tests name. An
implementation removed anyway would read as no list, so the element keeps its brackets and nothing
throws.

A dictionary entry keeps its brackets, because FluentValidation numbers entries by position and
Blazor names one by its key. An `OrderedDictionary<TKey, TValue>` is a list as well as a dictionary,
and its entries keep them too; otherwise a failure reported at position 1 would land on the input
bound to key 1.

With its brackets kept, an entry's failure reaches no input. Where it is the form's only failure, a
submit discloses nothing and [the gate](#the-gate-latch) shows, as for a `Dictionary<TKey, TValue>`
entry.

An element of a collection `IsIndexedList` rejects keeps its brackets as well: a `HashSet<T>`'s, or
one read by id through an int indexer. Its message never reaches an input bound by index, and
[the vouch](#the-submit-coverage-vouch) never puts green on that input. A member of an object row
in a `HashSet<T>` is not such an element: [the walk](#the-walk) reaches the row, so the member's
identifier is the row's own.

A `List<KeyValuePair<TKey, TValue>>` is a list and not a dictionary, so its elements are named by
index like any other list's, and so are those of a list of pairs known only by its generic
interface.

`FieldIdentifier` compares by the owner reference and the field name. For a row that is an object,
one built this way equals one built from the same instance and name wherever that object sits in
its list. That equality is what keeps a stored error attached to an object row through add, remove
and reorder.

An element's identifier is its list and its index, so a row with no members keeps its position, not
its value. After a remove or a reorder, what the engine holds for that position (touched, engaged,
revealed) stays there and applies to whatever value now sits in it. A filed verdict still describes
the value that left until the next pass files the new value's own.

The reveal ledger is the visible case. After a blocked submit, a failing value moved onto an index
the reveal ledger does not hold stays silent until a submit or a server apply reveals it, or until
an edit engages that index.

### What a component registers and re-reads

The component side reaches the same instance with no coordination. `FieldIdentifier.Create(For)`
over a loop-captured closure (`() => member.Alias`) evaluates the accessor's object part, the
`Member` the iteration captured; the walk above reaches that `Member` by index at the moment it
runs. Both name the row object, so the two identifiers compare equal. For a row with no members,
`() => model.Tags[index]` names the list and the index, and the list branch above names the same.

A component resolves its field as it binds: `Register` calls `ResolveField()` and keeps the
identifier it registers, and with either check on `OnParametersSet` calls it once more and keeps
that answer as the copy the check compares against. The engine resolves every path afresh at every
pass.

So a row bound by its index keeps the list it bound to. When the page replaces the list, every pass
names the new list, while an unkeyed row's components go on speaking for the old one: their
registration, ids and reads all name a list no pass reports on. Nothing in the component notices
unless a check is on.

A loop whose surrounding element is keyed by the list avoids that: the new key disposes every row,
and the rows built in their place bind to the new list.

Under [`VerifyRowKeys`](options.md#verifyrowkeys) or
[`ReportStaleRegistrations`](options.md#reportstaleregistrations) the bound component re-runs
`ResolveField()` on every later parameter set and compares the answer with that copy: the same
expression evaluated at two times, which is the only thing the comparison assumes.

Both checks resolve at the parameter set and judge at the component's `OnAfterRender`, once the
render batch that found the difference has settled. The throwing check (`VerifyRowKeys`) calls
`ResolveField()` outside any `try` and raises an `InvalidOperationException` through the renderer
on a difference. The reporting check (`ReportStaleRegistrations`) resolves inside a `try`,
skips an accessor that throws, and hands a difference to `IStaleRegistrationReporter` once, until
the accessor names the registered field again or the component rebinds.

The engine's `Report` writes the Trace line itself, and a logger warning when the host resolved an
`ILoggerFactory`, then invokes `StaleRegistrationDiagnostic` bare, so a throwing callback surfaces
from the component's own after-render step.

### Why a keyed list never trips the checks

Correctly keyed rows pass the comparison whatever the edit, because the three shapes a keyed diff
takes all leave it passing. Replacing a row keyed by the row object retires that row's key and
introduces a different one, so its components are disposed and new ones built for the replacement.
Removing a row disposes its components and builds nothing. Adding or reordering disposes nothing at
all: a keyed diff permutes the components it already has.

In all three, anything newly built registers the row it was handed, and every retained component
keeps resolving its accessor to the row it already spoke for.

Rows bound by index pass for a related reason when the element around their loop is keyed by the
list. Replacing the list retires that key, so every row is disposed and rebuilt against the new
list. Editing it in place keeps the key, and each retained row keeps its index, so its accessor
names the field it registered.

A row keyed by its own value is the shape that fails: a remove or a reorder moves its components to
another index of the same list. `DescribeIndexedRowFix` words the advice for both divergences. The
same index on another list names the key on the element around the loop, and another index tells
the reader to drop the row's own key. Every other divergence gets the object-row advice.

### A notification publishes before it returns

`EditContext.NotifyFieldChanged` reaches `HandleFieldChanged` on the calling thread. It moves the
edit stamp, and `MarkTouched` raises `StateChanged` inline whenever the field was not already touched
(a fresh owner is a fresh `FieldIdentifier`, so a replaced owner's field always publishes here).

With no `LiveDebounce` the live pass starts inside the same call, and its pending publish rides the
render dispatch (`InvokeAsync`), which runs inline when the caller is already on the renderer's
context, as an event handler is.

Every component observing the engine answers a publish that names its field with
`InvokeAsync(StateHasChanged)`. Under either row-key check a wrapper also answers a form-level change
and its own field name on another owner, which a replaced owner's field always is. With no
render batch in progress it re-renders before the notify returns: the relay raises from its own
render, which runs inside the publish ([How a publish reaches the kit](#how-a-publish-reaches-the-kit)).

With a batch in progress (an event dispatch, or a render in progress) the relay raises directly, and
the renders run later in that batch: after the handler returns, inside an event dispatch.

That is why replacing an owner and notifying before rendering trips the checks: inside the notify
with no batch in progress, and in the batch that follows the handler inside an event dispatch. The
re-render re-supplies the parameters of the bound components inside the wrapper, each re-runs
`ResolveField()` against an accessor that now names the replacement, and its kept identifier still
names the instance that left.

The throw does not climb the notify's frames: the component raises it through the renderer from its
`OnAfterRender`, so the notify call returns normally while the app's error boundary or
unhandled-exception handling fires. Rendered first, the keyed diff disposes those components and
builds fresh ones that register the replacement, and the notify that follows finds every comparison
passing.

A page that replaces the owner from an `EditContext.OnFieldChanged` handler cannot render first.
The engine publishes inside that notify, ahead of the handler, so the wrappers re-render first. The
page's own render, queued behind those re-renders, retires the wrappers through their keys only
afterwards.

Judging at `OnAfterRender` is what lets that shape pass. The renderer never calls it on a component
the batch disposed, so a divergence the same batch repairs raises nothing, and one that survives
the batch is the misfiled row the checks exist for. On Blazor Server that call waits for the client
to acknowledge the batch, so a divergence a later batch repairs before then is not judged either.

## Server issues: how an apply lands

This section documents the server-issue source the reader pages leave to this page, beside the
engine's passes: what `ApplyServerIssues` writes, which issues it lands, and which pass replaces
what it left. [Server integration](server-integration.md) has what a reader sees.

### What an apply writes

The server-issue store is a source of its own: two dictionaries keyed by field, one holding the
server's errors and one its advisories, apart from the live verdicts and the submit channel's
client answer ([Sources and views](#sources-and-views)). `ApplyServerIssues` writes it
synchronously on the calling thread.

It first reads the payload whole and resolves every issue to a field through the introspector
([the walk](#the-walk)). Each issue that lands is then added, on its field, to a new dictionary for
its severity. Within one payload a second copy of a sentence for one field at the same severity
folds into the first (`SameMessageAndSeverity`, the same test the views apply when they fold a
server copy into a client one).

Every consumer callback the apply raises is asked during that sort: `DisclosureOverride` for each
error, and the visible test for each advisory, with `ReportSuppressed`'s diagnostics for one that
does not show. The gate's visible test below is asked then too. All of it comes before the apply
writes anything, so a payload that throws as it is read, a path the introspector throws on, or a
callback that throws leaves every source as it was.

It then sets `HasSubmitted`, which is one of the two conditions under which a field change arms
the refresh timer ([the pass kinds](#the-pass-kinds)). It clears the fault issue
unconditionally, one of the two places that issue is cleared (a pass landing is the other). It then
replaces both dictionaries' contents with the new ones, so a replace is a wholesale swap of that
one source and the client's own verdict sources are untouched.

Beside the swap it records the version, the edit stamp and the departure count, which decide
which later landing replaces it ([what replaces the server's answer](#what-replaces-the-servers-answer)).

The field of every landed issue is unioned into the matching reveal ledger, error sites or advisory
sites ([the reveal ledgers](#the-reveal-ledgers)), which is what makes an apply a disclosure event.

When the apply landed errors and none of them is on a field the visible test passes, it arms the
gate, as a blocked submit with nothing on screen does; it never disarms it
([the gate latch](#the-gate-latch)). The store is rebuilt once, after that
([the message-store projection](#the-message-store-projection)).

The apply also asks whether the submit channel's stored answer is older than the latest edit. Each
replacement of that answer records the edit stamp its check read as it began.

When the stamp is behind, a field the apply reveals joins the held-back set. The exception is a
field that a reveal ledger already held for the issue's severity (the error ledger for an error,
either ledger for a warning or a note) and that was not held back already.

The submit views, the gate predicate's revealed test and `GateTurnsOnVisibility` skip a held-back
field's client part, so its submit view shows the server's answer alone; its live view is untouched.

The test is per issue and the hold is the whole field's, so a field revealed as an advisory site but
not as an error site loses its client warning when the reply brings it an error.

After the store rebuild, a non-empty held-back set arms the refresh timer at zero
(`RecheckHeldBackAnswers`). Nothing is armed when the apply landed nothing, the client had faulted,
a refresh is armed or waiting, `RefreshDebounce` never passes or the engine is disposed.

Whether the client had faulted is its own record (`_lastCheckFaulted`), not the fault issue. A
pass's filed fault and the latest probe's fault set it, and a pass or the latest probe landing an
answer clears it. An apply clears the fault issue and leaves the record, so a second reply still
knows the client was throwing, and a probe's fault counts though it files no issue.

Nothing is armed either while a pass in flight is expected to land an answer that saw the latest
edit. Any submit counts, since one an edit outdates checks again, and so does a refresh, a load or
a submit-profile live pass that began at the current stamp.

A live pass is judged by the profile it captured as it began, as its landing judges it, so a page
that widens `LiveProfile` or swaps `SubmitProfile` while it runs does not make it count.

A submit or load counted this way can still end without that answer: cancelled, faulted, or a
submit an edit outdated after its restarts were spent. Each such end but one gives back what the
pass displaced in the dispatch after it, and that dispatch asks for the re-check again under the
same guards.

The one exception is a blocking submit whose outdated answer lands. Its end gives back and asks
only when a live check stood down for it; otherwise the edit that outdated it has armed the refresh
already, as every edit made while a submit runs does.

A rule that failed under the pass counts as the client's fault, as does the record above, so after
a faulted pass, or a pass that ended unanswered after a faulted check, the ask arms nothing. Both
are read apart from the fault issue, which a reply clears: one applied from a handler as the
failure is reported, or any reply before that dispatch.

The ask comes last in that dispatch, after its `IsFormValid` question, and its arm stands down any
validity check the question armed. A zero wait can start the re-check inside its arm, and a
question asked after that would find nothing armed and arm a check beside it.

A `TrackFormValidity` probe is not a pass, but one begun at the current stamp and still out is
running the same rules, and a re-check beside it would run an async rule a second time. So the arm
waits for that probe instead (`_heldBackRecheckOwed`).

The probe's exit then arms the re-check (`EndProbe`) under the same guards, with the probe's own
fault standing in for the client's. A re-check it arms after a landing reuses what the probe
filed. After that fault the set waits for the next whole-form check. A submit or load in flight at
the exit arms nothing there, and its own end asks again as above.

The arm stands an armed or waiting validity check down, as an edit that arms the refresh does.
`RefreshArmedByEdit` counts the apply's re-check until it begins, so the held vouch keeps serving
across the gap and the validity fire stands down for it too.

A landing that replaces the stored answer empties the set only when the check that produced it
read the current edit stamp (`RecordSubmitAnswer`); a submit that checks again reads it again for
each check. A check that read an earlier stamp answers for values the model no longer holds, so its
landing keeps the set, whether the edit came before the reply or after.

When nothing moves before it begins, the re-check the apply arms leaves the reply standing. An edit
or a field-set move before then re-arms it at `RefreshDebounce`. Its landing replaces the reply
after an edit or a departed field, and leaves it standing after a move that only brought fields in
([what replaces the server's answer](#what-replaces-the-servers-answer)).

### Which issues an apply lands

The apply branches per issue on severity. An error is skipped only when
[`DisclosureOverride`](options.md#disclosureoverride) answers `false` for it; the registry is not
consulted for that, so an error lands whether or not anything renders its field (the gate's arming,
after the landing, does consult it). A skipped server error
reaches no diagnostic: the override's no is decided before `ReportSuppressed` and never reaches it.

A non-error issue is dropped when the override-aware visibility answer is no: `IsVisible` asks the
override first and, where it says nothing, `IsRendered` (the model-level field, or a field the
registry holds).

A dropped advisory goes through `ReportSuppressed` once per apply: a Trace line, a logged warning
when the host resolved an `ILoggerFactory`, the `SuppressedIssueDiagnostic` callback, and
`NeverRegisteredFieldDiagnostic` where one is set and nothing ever registered the field. It is
never stored, so no later read reports it again, and the gate never stands in for it: the gate
exists because a hidden error would otherwise fail a submit silently, and an advisory fails nothing.

### What replaces the server's answer

A live pass leaves the server store standing, whatever profile it ran: it is an edit's own answer,
not the settling point the server's snapshot yields to.

A refresh, a submit and a load clear both
dictionaries as they land ([the pass kinds](#the-pass-kinds)), but only when their
answer is newer than the server's (`SupersedesServerAnswer`). A server-only issue goes with the
first landing that is, and one a client rule agrees with continues through the client's own answer.

Between those landings, `Forget` removes the entries of the fields it names from both dictionaries
at once and leaves the rest of the reply standing. The call moves the edit stamp, so the refresh it
arms after an apply replaces the rest ([what `Forget` clears](#what-forget-clears)).

Newer is decided by what each answer knew, not by which the scheduler finished last. An apply
records three readings beside its swap: the version, the edit stamp and the departure count. A
landing compares the readings it took at begin against them.

A submit supersedes the server's answer when it began after the apply, changed or not, because a
submit is the visitor asking again. A refresh or a load supersedes it only when the edit stamp or
the departure count moved after the apply; a load moves the stamp itself as it begins.

The departure count moves at a rendered-field-set reconcile that finds a field gone: one whose
registration ended since the last reconcile and that `HasDeparted` answers true for, engaged or
not. It moves once per reconcile, however many fields left and whatever arrived beside them, so a
step or a tab that swaps one section for another moves it.

A field that left and registered again within one reconcile has not departed, and a kept
registration never departs.

A departure is the one route by which a removed row's silent change to the model reaches the
engine, so the refresh after it answers for a model the reply may not describe. A field arriving
moves the generation and not the count. Nothing the reply named has gone, so the refresh leaves the
reply standing, and a server-only message on a field just opened stays. An added row arrives the
same way.

So neither a pass already in flight at the apply, nor a refresh armed before it that fires after
it, can erase it. Supersession never cancels a pass here: each still lands its own verdict and
ends as usual.

An unmarked apply cannot see when the page sent the request. A reply to a request sent before an
edit or a forget, arriving after it, stands until the next edit, forget, departure, submit or load.

A marked apply can. `MarkServerRequest` returns a `ServerRequestMark` holding a token that stands
for the engine, the edit stamp and the verdict store's generation, read as the page sends. The
marked `ApplyServerIssues` drops the reply when either reading has moved, when the mark is another
engine's (a reset builds a new engine, whose readings start again from zero), or when the engine is
disposed.

The token is an object of the engine's own that holds nothing, so a mark a page keeps after its form
is gone keeps nothing of the form alive.

The mark reads the generation, not the departure count, so a field arriving after the mark drops
the reply, though a refresh would leave an applied reply standing. The two answer different
questions. The mark asks whether the reply was computed for the form as it stands, and a reply to a
request sent before fields arrived was not. The refresh rule asks whether a re-check knows more than
a reply already applied.

An edit, a forget and a load move the edit stamp, and every rendered-field-set move advances the
generation, so the mark needs no state of its own. The edit
stamp moves when the form hears of an edit, so a value an input holds until a blur counts at the
blur.

The kit's number and date inputs tell the form as the blur arrives. Their script write of the box's
value starts first, but the notification does not wait for it to return, so a Submit pressed
straight from the box marks after the change.

A handler of the page's that a kit input awaits first still delays the notification: a splatted
`onblur` under `UpdateOn="OnBlur"`, or, in the other modes, the `ValueChanged` handler
`@bind-Value:after` builds. A mark taken while it awaits drops the reply.

The generation moves at the reconcile, not at the render, and the reconcile can trail the render.
`FormidableValidator` runs it from a post past the render batch. `FormidableForm` runs it from its
`OnAfterRenderAsync`, which on Blazor Server waits for the browser to acknowledge the batch, or from
a post when no render of its own is waiting for that method.

Both roots' `MarkServerRequest` therefore run the reconcile first whenever the registry has moved
since the last one, as `NotifyFieldSetChanged` does, so a change that has rendered counts before the
mark. Their marked `ApplyServerIssues` run it first too, for any mark but the default one, so a
change that has rendered since the mark drops the reply before the root's own reconcile comes
round.

The engine's own `MarkServerRequest`, `IsCurrent` and marked `ApplyServerIssues` read the
generation as it stands. A reconcile at a root's mark or marked apply can rebuild the message
store, so those calls can raise both events.

The drop itself returns `false` before the engine reads the reply or writes anything: no source
moves, the message store is not rebuilt, neither event is raised, and `FormidableForm` moves no
focus. A mark that is still current runs the unmarked apply unchanged and returns `true`. The
default mark holds no token and applies every reply.

`IsCurrent` is that test with nothing applied: the engine's token, both readings where the mark
found them, and an engine not yet disposed. The marked apply calls it, so the two cannot drift
apart. The default mark holds no token, so it is never current, although the marked apply applies
every reply given it.

Each root's `IsCurrent` runs no reconcile. While the registry has moved since the root's last one,
it answers `false`: every reconcile that returns empties the verdict store and moves the
generation, so the mark could not be current once the change was taken in. A reconcile a throw cut
short records no version, so the change still reads as waiting.

For any mark but the default one, the root's answer therefore agrees with what a marked apply at
that moment would decide, and the call raises neither event.

At read time the submit view merges client-first: `MergeServer` drops a server issue whose message
and severity both match one the client already shows, and `ExceptShadowed` is the separate,
message-only filter on the reads ([Read order](#read-order)). While a server error stands on a
field the visible test passes, the gate predicate is false, so the gate never shows beside a server
error on screen; one off the page counts for nothing there ([the gate latch](#the-gate-latch)).
