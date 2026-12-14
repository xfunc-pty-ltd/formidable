using System.Globalization;
using System.Runtime.CompilerServices;
using Formidable.Introspection;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;

namespace Formidable.Blazor;

/// <summary>The validation engine behind one form: it runs the passes, answers every field and issue read from its sources, and keeps the <see cref="EditContext"/>'s message store current.</summary>
/// <typeparam name="TModel">The form's model type.</typeparam>
/// <remarks>
/// <para>
/// The sources: the live channel's per-field verdicts, the engaged set, the registry's submit
/// holds and registrations, the last submit-profile answer, both reveal ledgers, the held-back
/// set, the server-issue store, the gate latch, the fault issue and <see cref="HasSubmitted"/>,
/// beside the verdict store and coverage vouch. Every issue read computes from them;
/// the message store is a projection rebuilt when a source moves.
/// </para>
/// <para>
/// The passes: live, submit, refresh and load; the <see cref="FormidableOptions.TrackFormValidity"/>
/// probe is not one. <c>docs/how-the-engine-works.md</c> covers their order, supersession and
/// deferral.
/// </para>
/// </remarks>
public sealed class FormidableEngine<TModel> : IFormidableEngine, IValidatingFieldReader, IStaleRegistrationReporter, IStateChangedPublisher, IDisposable
    where TModel : class
{
    // Thread discipline, in one place. Every source above mutates on the renderer's dispatcher
    // and only from the still-current pass, except that ApplyServerIssues and Forget write
    // synchronously on the calling thread (ForgetAnswers lists what Forget removes), which is why
    // they and ValidateForSubmitAsync ask to be called from the renderer's synchronization context,
    // as MarkServerRequest and IsCurrent do for the two readings they take and compare. The two
    // stamps that date the submit channel's client answer and the server's answer keep the same
    // rule: _submitAnswerEditStamp moves only beside the stored answer it dates, in a landing's
    // version-gated dispatch, and _serverAnswerEditStamp only in ApplyServerIssues. Pass
    // bookkeeping (_version, _passCts, _currentPass, _touched, _engagedFields,
    // _pendingRefreshFields, _refreshArmedByApply, _returnedRefreshFields,
    // _pendingDebouncedLiveFields, _validityCheckArmed) mutates synchronously on the caller's
    // context, with these exceptions on the dispatcher: _pendingRefreshFields when a refresh
    // snapshots and clears it at begin, and _refreshArmedByApply as that begin clears it, as a
    // probe's exit arms a re-check an apply left waiting (EndProbe), and in the dispatch after a
    // submit's or load's end, which arms the re-check that pass was to answer;
    // _returnedRefreshFields when a refresh takes it at begin, when a landing empties it, and when
    // a re-check a submit or load cancelled is given back; _engagedFields when a rendered-field-set
    // change prunes departed fields (a live pass snapshots the set at begin and intersects at
    // apply, but no pass removes an entry, and a submit leaves the set standing); _touched and
    // _engagedFields when the load's apply adopts fields; _pendingDebouncedLiveFields when the live
    // timer fires, when a field-set change prunes it, and in the dispatch after a pass ends, where
    // a check given back joins it or a cleared LiveDebounce empties it; _validityCheckArmed when
    // the validity timer fires, when a landing's adopted answer or a probe's exit that arms an
    // apply's re-check drops the check (StandDownValidityCheck), and in the dispatch after a pass
    // ends, where ArmDeferredFires arms or drops the check, RecheckFormValidity arms it, and the
    // held-back re-check's arm drops it; and
    // _currentPass with
    // _currentPassScope, which the pass that recorded them clears beside
    // IsValidating, the scope also as a rendered-field-set change reads a running submit's
    // again (RereadSubmitScope). _displaced is opened or taken over on the caller's context as a
    // submit or load begins, and extended as a live check stands down for one (on the dispatcher
    // for the load's own follow-up check and a check given back), pruned on the dispatcher as a
    // rendered-field-set change finds a field of its gone, and is dropped or detached on the
    // dispatcher as that submit or load ends.
    // The running validity check's marker (_validityCheckRunning, _validityCheckStartedAt),
    // _submitAnswered, _validityCheckOwedByLoad and _giveBacksPending move on the dispatcher, with
    // the one exception the end of this paragraph names: the marker as the timer fires and in the
    // probe's own exits, each dispatched, _submitAnswered in the submit's apply,
    // _validityCheckOwedByLoad in the dispatch after a pass ends, as a submit or load lands or any
    // landing adopts IsFormValid, as the timer fires or its deferred check is dropped, and as a
    // probe's exit that arms an apply's re-check drops its check, and _giveBacksPending in the
    // dispatch that ends a submit or load and the one after it. So do the three deferral records
    // (_refreshFireDeferred, _liveFireDeferred, _validityFireDeferred): set as a fire defers, or as
    // a submit or load gives back a check it displaced, and cleared in a dispatch of their own
    // after the end of that pass, the validity check's record also as its fire stands down, as a
    // landing drops its check, and as a probe's exit that arms an apply's re-check drops it. The
    // exception: an edit that arms the refresh, or an apply that arms the re-check, drops the
    // validity check (StandDownValidityCheck) on the caller's context, clearing
    // _validityCheckOwedByLoad and _validityFireDeferred there. A submit that checks again because
    // an edit outdated its answer reads the edit stamp and the generation again in its verdict
    // dispatch, and normalizes the model there, so the begin-time readings of every check it
    // makes are taken on the caller's context or on the dispatcher.
    //
    // IsFormValid has its own gate: _formValidityStamp moves synchronously on the caller's
    // context as a probe starts, and a probe writes IsFormValid on the dispatcher only while that
    // stamp is still current, the last-write-wins shape _version gives the sources, and no edit
    // has arrived since it began. A landing moves the stamp and writes IsFormValid on the
    // dispatcher only while no edit has arrived since its pass began (AdoptFormValidity).
    // _lastProbeEditStamp and _probeOut move beside the probe's own stamp, _probeOut also on the
    // dispatcher as that probe exits (EndProbe);
    // _lastSubmitLiveEditStamp as a live check that runs the submit profile begins, and as a
    // submit's or a load's begin cancels one (RecordDisplaced), on whichever context that begin
    // runs, and on the dispatcher as a live check ends before it gets through its begin;
    // _heldBackRecheckOwed on the caller's context in ApplyServerIssues, and on the dispatcher as
    // the probe it waits for exits and in the dispatch after a submit's or load's end;
    // _refreshArmed where the refresh timer is armed and where it
    // fires; and _validityRecheckOwed on the dispatcher alone. The probe is not a pass and never
    // touches the pass bookkeeping. _editStamp moves synchronously on the caller's context as
    // each field change arrives, as a Forget call that names a field is made and as
    // DiscloseLoadedValuesAsync begins, and reaches the verdict store only as an argument; the
    // store is planned against, filed into and cleared only on the dispatcher, its writes
    // generation-gated inside TryFile with the version gate staying in the pass's dispatch here. On
    // the coverage tracker, reading is the mutation (a render-path GetFieldState ask recomputes its
    // cached answer in place) and it carries no locking or dispatch of its own; its two edit-shaped
    // writes (NoteEdit on a field change or a forget, Abandon at the load's opening) ride the
    // caller's context beside the stamp moves they belong to, and every other write happens on the
    // dispatcher. _reAnswerArmsBeforeReturn is set and restored synchronously on the caller's
    // context, in HandleEdit around a field change's touch or a forget's removals and the
    // HandleCommittedChange that follows, and around the held-back re-check's arm in
    // ApplyServerIssues, and is read by ReAnswerOnItsWay on whichever context reads field state
    // inside those runs.
    //
    // An await calls ConfigureAwait(false) exactly when its continuation is off the dispatcher
    // and needs neither the renderer's context nor the state above. Every await in this file and
    // both of core's satisfies that, re-entering the dispatcher through _renderDispatch wherever
    // the continuation goes on to touch that state, except the one at the tail of
    // DiscloseLoadedValuesAsync, which already sits inside a _renderDispatch delegate and stays
    // on the context that delegate re-entered. The kit components and the JS-backed services keep
    // the renderer's context through their own awaits, because those continuations run in or
    // beside component code that reads it.
    private readonly TModel _model;
    private readonly IModelValidator<TModel> _validator;
    private readonly IModelIntrospector _introspector;
    private readonly FormidableOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Func<Func<Task>, Task> _renderDispatch;
    private readonly ILogger? _logger;
    private readonly ValidationMessageStore _store;

    // The live channel's verdict source: each engaged field's answer from the live pass that
    // most recently filed one — an empty list is a real answer (the field's rules passed), a
    // missing entry means no pass has answered the field yet. The live VIEW is this dictionary
    // read through the engaged set, then through LiveViewOf (the submit hold a WaitForSubmit
    // registration asks for, and the disclosure policy); nothing else filters it (see
    // LiveIssuesFor).
    private readonly Dictionary<FieldIdentifier, List<ValidationIssue>> _liveVerdicts = [];

    private readonly HashSet<FieldIdentifier> _touched = [];

    // The fields the live channel answers for, and that are still on the page — fed by
    // HandleFieldChanged for a committed change and by AdoptLoadedValues for a value a load
    // decided for, pruned by OnRenderedFieldsChanged and by Forget, never cleared by any pass. A live
    // pass's verdict answers exactly this set (snapshotted as the pass begins), which is what
    // lets a cross-field verdict clear, or appear, on a field the triggering edit never named.
    // Distinct from _touched: touched gates CSS state classes, engagement gates the live
    // channel — verdict application at a pass's apply, and disclosure at every read, since the
    // live view answers only for engaged fields.
    private readonly HashSet<FieldIdentifier> _engagedFields = [];

    private readonly HashSet<FieldIdentifier> _pendingRefreshFields = [];
    private readonly HashSet<FieldIdentifier> _pendingDebouncedLiveFields = [];

    // The fields a re-check was answering when it was cancelled before its answer, held until an
    // answer under the submit profile lands (HoldForNextRefresh): a narrowed live check that
    // cancels one leaves part of the submit profile unanswered, and a submit or load that cancels
    // one and ends unanswered restarts it (GiveBack). Apart from _pendingRefreshFields, which
    // RefreshArmedByEdit reads as a re-check an edit armed: these fields arm nothing and widen
    // only the pending indicator. The next re-check takes them into its scope, and a live check
    // that runs the submit profile lights them while it runs. Emptied by that re-check, and by any
    // landing that answers the submit profile, since that answer is theirs too.
    private readonly HashSet<FieldIdentifier> _returnedRefreshFields = [];

    // The submit channel's client verdict source: the last whole-model answer a submit, a refresh,
    // a load, or a live pass that ran the submit profile itself produced, resolved to fields —
    // every error and every advisory, undisclosed ones included.
    // What the channel SHOWS is this source read through the reveal ledgers below; keeping the
    // full answer is what lets a ledger that grows mid-standing (a server apply reveals fields)
    // disclose an already-computed error without another pass, unless an edit has come since the
    // answer was computed: a field the apply reveals then waits for an answer to the values as
    // they stand (_heldBackFields). On a rule-capable validator the
    // published report is assembled from the per-rule verdict store, so this is the
    // submit-profile-selected verdicts resolved once per publish; a whole-profile fallback
    // validator publishes its last report here the same way, and every view reads identically.
    // Between two answers only Forget writes here: it takes out the entries of the fields it
    // names.
    private Dictionary<FieldIdentifier, List<ValidationIssue>> _submitVerdictErrors = [];
    private Dictionary<FieldIdentifier, List<ValidationIssue>> _submitVerdictAdvisories = [];

    // The edit stamp the stored submit answer above was computed at: the stamp the check that
    // wrote it read as it began, recorded at each of the five places the answer is replaced (a
    // live pass that ran the submit profile, either branch of a submit, a refresh, a load).
    // Behind _editStamp means the model has changed since that check read it.
    private int _submitAnswerEditStamp;

    // The held-back set: the fields a server apply revealed while the stored submit answer was
    // older than the latest edit. The submit views, GateActive's revealed test and
    // GateTurnsOnVisibility skip the client part of a held-back field's answer, so the field's
    // submit view shows the server's answer alone rather than a client message about a value it
    // may no longer hold; its live view is untouched.
    // A field whose client answer was already showing at the issue's severity is never added. The
    // set empties when the stored answer is replaced by a check that began at the current edit
    // stamp (RecordSubmitAnswer): a check that began before any later edit answers for values the
    // model no longer holds, and would bring back exactly what the set holds back. Forget takes
    // out the fields it names, which it also takes out of the ledgers. A refresh the
    // apply arms at zero brings that answer (RecheckHeldBackAnswers). An apply made while a submit
    // runs, or a load begun at the latest edit, arms none, since that pass is on its way to the
    // answer; if the pass ends without one, the re-check is asked for again at its end, under the
    // same guards (RunPassAsync).
    private readonly HashSet<FieldIdentifier> _heldBackFields = [];

    // Whether the re-check an apply armed for the held-back set has still to begin: set as
    // RecheckHeldBackAnswers arms it, after the apply itself, a probe's exit, or the end of a
    // submit or load the apply counted on, and cleared as a refresh begins, beside
    // _pendingRefreshFields.
    // RefreshArmedByEdit reads it as it reads that list, because the re-check answers edits the
    // stored answer predates, which no re-check had answered.
    private bool _refreshArmedByApply;

    // The number (the _formValidityStamp it took) of the latest TrackFormValidity probe begun,
    // until that probe reaches an exit; zero once it has. Only the latest probe can answer the
    // latest edit, so an older one still out is not tracked. Read with _lastProbeEditStamp, set
    // beside it: a probe begun at the current edit stamp and still out is computing the rules the
    // apply's re-check would run, and neither could reuse what the other was still computing.
    private int _probeOut;

    // Whether the apply's re-check waits for that probe (RecheckHeldBackAnswers): set in place of
    // the arm, and taken as the probe exits (EndProbe), which then arms the re-check under the
    // same guards, so it reuses what the probe filed. Arms nothing for the vouch while it waits.
    private bool _heldBackRecheckOwed;

    // Whether the client's last check to end faulted: set as a pass files its fault and as the
    // latest TrackFormValidity probe ends on one, cleared as a pass or the latest probe lands an
    // answer. A server apply clears the fault issue and leaves this alone, so a second reply, or
    // the end of a submit or load a reply waited for, still knows the client was throwing, and a
    // probe's fault counts though it files no issue. Read where the held-back set's re-check is
    // asked for, which would only run the throwing rule again.
    private bool _lastCheckFaulted;

#if NET11_0_OR_GREATER
    // The fields Blazor reported pending, and faulted, at the last validation-state notification:
    // what HandleValidationStateChanged compares the next one against. Null while Blazor reports
    // none.
    private HashSet<FieldIdentifier>? _blazorPendingFields;
    private HashSet<FieldIdentifier>? _blazorFaultedFields;
#endif

    /// <summary>Whether the submit-error view shows the client's errors for <paramref name="field"/>: the error ledger holds it and the apply that revealed it held nothing back.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> when the field is revealed as an error site and not in the held-back set.</returns>
    private bool ClientErrorsShown(FieldIdentifier field) =>
        _revealedErrorFields.Contains(field) && !_heldBackFields.Contains(field);

    /// <summary>Whether the submit-advisory view shows the client's advisories for <paramref name="field"/>: either reveal ledger holds it and the apply that revealed it held nothing back.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> when the field is revealed as an error or advisory site and not in the held-back set.</returns>
    private bool ClientAdvisoriesShown(FieldIdentifier field) =>
        (_revealedErrorFields.Contains(field) || _revealedAdvisoryFields.Contains(field))
        && !_heldBackFields.Contains(field);

    // The reveal ledgers: which fields a blocked submit (or a server apply) has disclosed as
    // error sites, and which as advisory sites. Reveal is FIELD-granular — one issue's yes
    // reveals its field, and a revealed field's answer discloses whole, per-issue answers
    // notwithstanding — and merges by UNION: once revealed, a field stays watched, so an error
    // that returns after being fixed rediscloses at the next pass to answer the submit profile,
    // with no further submit. Only a successful submit resets them (errors un-reveal wholesale;
    // advisories re-freeze to the fresh sites), and only Forget takes a single field out, from
    // both at once. Two sets because the two channels reveal independently: a field can be an
    // advisory site without ever having been an error site.
    private readonly HashSet<FieldIdentifier> _revealedErrorFields = [];
    private readonly HashSet<FieldIdentifier> _revealedAdvisoryFields = [];

    // The server verdict source: what the most recent ApplyServerIssues call put on screen, per
    // field, per severity channel. An apply replaces it wholesale — the payload is the server's
    // CURRENT verdict, not an addition to its last one — and a submit, refresh or load landing
    // with a newer answer clears it (see SupersedesServerAnswer):
    // the server's answer is a snapshot of one round trip, and a newer whole-model answer
    // supersedes it (a matching client issue continues through the client view by construction).
    // Between those, Forget removes the entries of the fields it names and leaves the rest of
    // the reply standing. Never mixed into the client sources above; the views merge the two at
    // read time, client copy first, which is what makes the client's copy the one that shows on
    // identical text.
    private readonly Dictionary<FieldIdentifier, List<ValidationIssue>> _serverErrors = [];
    private readonly Dictionary<FieldIdentifier, List<ValidationIssue>> _serverAdvisories = [];

    // Where the server's answer stands in the engine's own clocks: the pass version, the edit
    // stamp and the departure count, each read as the answer was applied. A landing compares its
    // own begin-time readings against these, so which answer is newer is decided by what each one
    // knew rather than by which the scheduler happened to finish last.
    private int _serverAnswerVersion;
    private int _serverAnswerEditStamp;
    private int _serverAnswerDepartures;

    // How many rendered-field-set reconciles found a field gone from the page (HasDeparted): a field
    // something rendered that, as the reconcile ran, nothing renders or keeps registered. Moved only
    // in OnRenderedFieldsChanged, on the dispatcher, and read beside the generation as a pass begins.
    // A field joining moves the generation and not this count. The count is what tells a re-check
    // that the model behind the page may have changed with no edit the engine heard of (a removed
    // row), so a server answer it describes no longer stands (see SupersedesServerAnswer).
    private int _departures;

    // Armed by a blocked submit that disclosed no error on a field on screen (the all-suppressed
    // case the defensive gate exists for, and the case where every field an earlier submit
    // revealed has left the page), and by a server reply that landed errors, none of them on a
    // field on screen. Disarmed by any submit that disclosed an error on a field on screen, or
    // passed, and by nothing else: a reply's error on a field on screen keeps the gate down only
    // while it stands and its field stays on screen (GateActive).
    // Whether the gate actually SHOWS is the GateActive predicate over this and the sources
    // above; no refresh touches this flag, which is half of what makes the gate un-erasable.
    private bool _gateArmed;

    // Whether the last RebuildStore, the only writer that adds the gate issue to the store, added
    // it. OnRenderedFieldsChanged compares it with GateActive to republish when a move changes
    // whether the gate shows: a gate the store still carries that a move took down, or one a
    // move brings back that the store lacks.
    private bool _storeShowsGate;

    private ValidationIssue? _faultIssue;
    private IReadOnlyDictionary<FieldIdentifier, int>? _fieldOrder;

    // The view of each field as of the last publish, keyed by field: what the kit draws for it
    // (its FieldState) and its messages (severity and text, in order). The next publish diffs the
    // current views against it and names the fields that differ. A field stays while the engine
    // holds something for it; one nothing holds any more is compared once more as it leaves, so a
    // view reverting to the default still counts as a change the one time it reverts
    // (DescribeChange).
    private Dictionary<FieldIdentifier, FieldView> _publishedViews = [];
    private IReadOnlyDictionary<FieldIdentifier, int>? _publishedOrder;
    private bool _publishedIsFormValid;
    private bool _publishedIsValidating;
    private bool _publishedIsSubmitting;
    private bool _publishedHasSubmitted;

    // Whether the fields a running submit covers have moved since the last publish
    // (RereadSubmitScope), which the next publish clears. The key set leaves a submit's scope out,
    // so a move in it is a form-level change, as the submit's start and end are.
    private bool _submitScopeMovedSincePublish;

    /// <summary>A field's rendered view: its state and its messages as severity and text, compared by value.</summary>
    /// <param name="State">What <see cref="GetFieldState"/> answers for the field.</param>
    /// <param name="Issues">The field's messages as <see cref="IssueText"/> writes them.</param>
    private readonly record struct FieldView(FieldState State, string Issues);

    // The view every field reads before any answer exists: no flag set, no message, and no vouch.
    // A field the baseline lacks is compared against this rather than named outright, so a field
    // that enters the key set (a sibling registered beside the first edited field, say) is named
    // only once its view has moved from that starting point; one that already wears green as it
    // enters is named once, which errs toward naming. default(FieldState) is deliberate:
    // new FieldState() runs the initialiser that starts WouldPassSubmit true.
    private static readonly FieldView DefaultView = new(default, string.Empty);

    /// <summary>The empty list every issue read returns for a field with nothing to say.</summary>
    private static readonly IReadOnlyList<ValidationIssue> NoIssues = [];

    private ITimer? _refreshTimer;
    private ITimer? _liveTimer;

    // One record per timer whose fire found a pass in flight that it defers to: set by the fire,
    // which arms nothing, and cleared as ArmDeferredFires arms the timer once at the end of that
    // pass. A submit or load that ends without an answer sets the refresh's and the live timer's
    // records too, for a check it displaced (GiveBack), so that check is armed the same way. The
    // validity check's record is also cleared when its check is dropped (StandDownValidityCheck).
    private bool _refreshFireDeferred;
    private bool _liveFireDeferred;
    private bool _validityFireDeferred;

    // The longest due time the system timer takes, in whole milliseconds; UsableWait reads a
    // debounce past it as a wait that never ends, and ReportUnusableDebounce names it.
    private const long MaxTimerMilliseconds = uint.MaxValue - 1;

    // The debounce options already named as unusable, one bit each, so each is named once per
    // engine whether the build or a timer's arm met the value first.
    private const int RefreshDebounceNamed = 1;
    private const int LiveDebounceNamed = 2;
    private int _unusableDebouncesNamed;

    // The validity check and whether it is armed. A committed change arms it under a LiveDebounce
    // that never closes, before the first submit or server reply, unless a refresh an edit armed
    // has still to begin; the end of a pass its fire waited for arms it again, and a landing an
    // edit outdated arms it under any LiveDebounce (RecheckFormValidity), as does an unanswered
    // submit or load where IsFormValid can be stale. The flag is set as it is armed and cleared
    // as it fires or stands down, or as a landing's adopted answer, an edit that arms the refresh
    // or an apply that arms it for answers it held back drops it (StandDownValidityCheck).
    // ReAnswerOnItsWay counts it while armed, and then counts the probe the fire starts through
    // the marker below.
    private ITimer? _validityTimer;
    private bool _validityCheckArmed;

    // The probe the validity timer's fire last started, until that probe reaches one of its
    // exits: which fire started it (zero while none is out) and when, the instant the held
    // vouch's bound runs from. Fires are numbered so only the probe a fire started can end it;
    // an older probe still out when a newer fire starts one ends nothing.
    private int _validityChecksStarted;
    private int _validityCheckRunning;
    private long _validityCheckStartedAt;

    // Whether a submit has answered: HasSubmitted less the server reply, which answers nothing
    // IsFormValid or the vouch reads, so a check armed before a reply still has work to do until
    // an edit arms the refresh. Read only by the validity timer's fire.
    private bool _submitAnswered;

    // Whether the armed validity check is one an unanswered submit or load owes IsFormValid for a
    // load's own change (GiveBack). The fire stands down for an answered submit because every
    // later edit arms the refresh, and a load's change arms none. So this check passes that
    // stand-down until a refresh is armed, waiting or running, or a later submit or load lands
    // and clears this flag; the fire's other stand-downs apply to it unchanged. Set as the check
    // is armed; cleared as the fire runs or stands down, as a deferred check is dropped, as an
    // edit that arms the refresh drops the check (that refresh answers the whole model, the
    // load's change included), and as a submit or load lands or any landing adopts IsFormValid,
    // since that answer is the one this check was owed.
    private bool _validityCheckOwedByLoad;

    private CancellationTokenSource? _passCts;

    // One token for the probe's whole fire-and-forget lifetime, not per-probe like _passCts:
    // probes are never superseded by cancellation (the stamp handles that), so the only thing
    // this token ever needs to mean is "the engine is disposed" - cancelled once, in Dispose.
    private readonly CancellationTokenSource _probeCts = new();

    private bool _disposed;
    private HashSet<FieldIdentifier>? _validatingScope;

    // The root's relay, which delivers each publish as one render batch; null with no root, or
    // after the relay is disposed. See StateChangedRelay for the delivery rules.
    private StateChangedRelay? _relay;

    // Raises the two notifications a flip of a field's hold owes, once per render batch however
    // many fields the batch flips (see OnHeldStateChanged). Its callback does nothing once the
    // engine is disposed, so a post made before Dispose reaches no handler after it.
    private readonly BatchPost _heldStatePublish;

    private int _version;
    private int _formValidityStamp;

    // The edit stamp the latest probe read as it passed its stand-down test; -1 before any has.
    // A probe begun at the current stamp is on its way to answering IsFormValid for the latest
    // edit, so a landing whose answer predates that edit leaves IsFormValid to it.
    private int _lastProbeEditStamp = -1;

    // The edit stamp the latest live check that runs the submit profile read as it began; -1
    // before any has. Its landing adopts IsFormValid, so one begun at the current stamp answers
    // the latest edit as a probe begun there does. A submit or a load that cancels it drops this
    // record as it begins (RecordDisplaced), then answers in its place or gives the check back to
    // run again. A live check that ends before it gets through its begin drops it too, because it
    // ran no rule: its cancel of the check before it threw, or a handler of its begin notification
    // did.
    private int _lastSubmitLiveEditStamp = -1;

    // Whether the handler running, a committed change's, a forget's or a server apply's, arms or
    // starts a re-answer of the submit rules before it returns. Each publishes before it arms: the
    // change publishes its touch, and the forget its removals, ahead of the live start, the
    // debounce add, the refresh arm and the validity arm, and the apply publishes its rebuilt
    // store ahead of the re-check it arms for the answers it held back. A vouch read inside that
    // publish (the change set's diff, or a page reading field state in its StateChanged handler)
    // would otherwise find nothing on its way and decline the held answer, taking green off every
    // other field for one publish and putting it back at the next. So the handler decides, from the
    // same conditions its arms use, whether an arm follows, and ReAnswerOnItsWay counts it while
    // the handler runs, behind the bound as every other arm is (a pass hung past HeldVouchBound
    // outranks it). Decided per configuration, never assumed: under a window that never closes with
    // tracking off and no submit yet nothing follows, and the vouch is withheld as documented.
    private bool _reAnswerArmsBeforeReturn;

    // Whether a refresh is armed at a wait that passes and has not yet fired, whichever arm site
    // armed it (an edit, a rendered-field-set move, or an apply that held answers back); set as
    // ScheduleRefresh or RecheckHeldBackAnswers arms, cleared as the refresh timer fires.
    private bool _refreshArmed;

    // Set by a landing whose answer predates an edit (see AdoptFormValidity), or by a submit or
    // load that gives back what it displaced where IsFormValid can be stale (GiveBack), so the end
    // of its pass asks whether anything still answers the latest edit's IsFormValid, and checks if
    // nothing does. Kept past that end when a submit or load begun since would stand the check
    // down (RecheckFormValidity), so that pass's end asks again; a landing that adopts IsFormValid
    // clears it, since that answer settles it.
    private bool _validityRecheckOwed;

    // IsFormValid's value. The public getter carries the untracked-read note, so every read the
    // engine makes itself goes through this field and can never write the note.
    private bool _isFormValid;

    // Set by the first read of IsFormValid while TrackFormValidity is off, so the note is written
    // once per engine. An int for Interlocked, because a page may read the property off the
    // dispatcher.
    private int _untrackedReadNoted;

    // Counts field changes, so a stored rule verdict can be asked whether it still answers for
    // the model. A pass stamps every verdict it writes with the count it read as it began, and a
    // later pass reuses one only while the two stamps agree. What moves this is a notification,
    // not a mutation: a model changed without one moves the counter no more than an untouched
    // model does, so the agreement it reports is only ever as good as the notifications it is
    // given. The store clear in OnRenderedFieldsChanged covers the one silent change the engine
    // can see unaided — the rendered field set moving — and DiscloseLoadedValuesAsync and a
    // Forget call that names a field move this counter themselves, because a page making either
    // call is saying outright that the model now holds values nothing notified for. Nothing
    // covers the rest.
    private int _editStamp;

    // What a ServerRequestMark holds in this engine's place: compared by reference by the marked
    // apply, and holding nothing itself, so a mark kept after the form is gone keeps nothing of it
    // alive.
    private readonly object _markToken = new();

    // The per-rule verdict store — every rule's most recent answer, held per executed set. The
    // store doctrine lives on the type itself; the engine keeps the caller-side halves: every
    // touch rides the renderer's dispatcher, and a pass's apply gates on _version before
    // filing. Not _store: that name is the ValidationMessageStore's.
    private readonly SetVerdictStore _verdictStore = new();

    // The submit-coverage vouch behind the Valid state class, held whole on one type: the derived
    // answer, its cache, the held answer and the capability-less source live on the tracker,
    // whose own doc carries the doctrine. The engine keeps the seams the tracker deliberately
    // never holds — the scheduler's on-its-way answer (ReAnswerOnItsWay) and issue
    // resolution — and hands the per-ask coordinates in at WouldPassSubmit.
    private readonly SubmitCoverageTracker _submitCoverage;

    // The rule-selection half of the submit-coverage read, built once from the validator the
    // engine holds: the method group cannot change, where a lambda at the ask site would
    // allocate per read — and the read runs per rendered field per render. Whether the
    // selection is OFFERED to the tracker stays a per-ask capability test in WouldPassSubmit,
    // so this field spares an allocation without freezing an answer.
    private readonly Func<ValidationProfile, IReadOnlyList<RuleIdentity>>? _selectSubmitRules;

    // The submit profile's presence demands, resolved to fields (see Requirements). Null until
    // first asked, and dropped whenever the profile instance or the rendered field set moves.
    private Dictionary<FieldIdentifier, FieldRequirement>? _requirements;
    private ValidationProfile? _requirementsProfile;

    // The pass in flight, or null when none is. One descriptor rather than a flag per kind so it
    // cannot go stale: every pass records itself here as it begins, a newer pass overwrites that
    // record outright, and only a pass that is still the current one ever clears it. A pass that
    // was superseded and therefore declined to write state — it is no longer current, so it must
    // not — cannot leave the engine deferring to a pass that ended long ago.
    private PassScope? _currentPass;

    // The pending scope of _currentPass, recorded beside it as the pass begins and cleared with
    // it. A pass that a check started inside its own begin has already superseded records none
    // (see RunPassAsync). _validatingScope publishes the same set, but on the dispatcher, and a
    // move in the rendered field set reads a submit's again into both (RereadSubmitScope). A pass
    // that begins reads this one at once, to know which fields the check it cancels was answering:
    // a submit or a load records them (RecordDisplaced), a live check or re-check that answers
    // them in its place takes them over, and a narrowed live check that cancels a re-check hands
    // them to HoldForNextRefresh (CarryCancelledFields).
    private HashSet<FieldIdentifier>? _currentPassScope;

    // The submit whose scope _validatingScope and _currentPassScope hold, by version: recorded as
    // its begin publishes that scope, and cleared as another pass's begin or any pass's end
    // replaces it. A newer pass takes a newer version, so a submit it has superseded never
    // matches, and its scope is never read again (RereadSubmitScope).
    private int? _scopedSubmitVersion;

    // What the submit or load in flight displaced: the re-check or live check it cancelled as it
    // began, and the fields whose live check stood down for it while it ran. Opened by the first
    // submit or load to begin, taken over whole by one that supersedes it, kept whole while a
    // submit checks again, and detached as the current one ends: given back when it ends without
    // an answer (GiveBack), and dropped when it lands, since its answer stands in for the checks it
    // cancelled. One exception: a submit whose restarts are spent can land an answer that an edit
    // made while it ran has outdated. Its stood-down fields are then detached and given back in
    // the dispatch after the landing, because that answer is for the value before the edit. Null
    // while no submit or load is in flight.
    private DisplacedChecks? _displaced;

    // How many times one submit checks again when an edit made while it ran has outdated its
    // answer, so three checks at most. A bound, because a visitor who keeps committing edits
    // through every check would otherwise hold the submit open for as long as they type.
    private const int SubmitRestarts = 2;

    // How many ended submits or loads have detached a record whose give-back has not run yet:
    // raised in the dispatch that ends one, as it detaches the record, and lowered in the dispatch
    // after that end, the one that carries the record to GiveBack. A refresh fire while it is
    // above zero waits for the give-back, as it waits for a pass in flight. With no LiveDebounce
    // the live check given back starts at once, and it would cancel a refresh begun in between
    // with nothing left to start it again. A count rather than a flag, and lowered only by a
    // dispatch that carries a record, because a live check, a submit or a load can begin and end
    // between those two dispatches (a live check of synchronous rules a commit starts, say), and
    // its own end must not release a wait it never raised. A refresh cannot, since its fire
    // waits. Every raise sits beside ended = true, so the dispatch that lowers it always runs, a
    // handler that throws as the pass ends included.
    private int _giveBacksPending;

    /// <summary>Creates the engine for one model and edit context, with the system clock, inline dispatch and no logger for whichever of those is omitted.</summary>
    /// <param name="model">The model the form edits.</param>
    /// <param name="editContext">The edit context whose field-changed notifications drive the live channel and whose message store the engine writes.</param>
    /// <param name="validator">The validator every pass runs; its optional seams are probed at each use.</param>
    /// <param name="introspector">Resolves an issue's or a rule's path to the object and member it names.</param>
    /// <param name="options">The options, read at each use rather than copied.</param>
    /// <param name="timeProvider">The clock behind the engine's timers and the held-vouch bound; <see cref="TimeProvider.System"/> when omitted.</param>
    /// <param name="renderDispatch">Runs a delegate on the renderer's dispatcher; the delegate runs inline when omitted.</param>
    /// <param name="logger">Receives the diagnostics the engine also writes to Trace; none when omitted, and the Trace lines and option callbacks still fire.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/>, <paramref name="editContext"/>, <paramref name="validator"/>, <paramref name="introspector"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <see cref="FormidableForm{TModel}"/> and <see cref="FormidableValidator{TModel}"/> are the
    /// only supported hosts. An engine built directly, as a test does, never hears of a move in
    /// the rendered field set, because only a root calls <see cref="OnRenderedFieldsChanged"/>
    /// and <see cref="SetFieldOrder"/>: a departed field keeps its live verdict, a holding
    /// registration that ended keeps its field held, the stored verdicts are never dropped, and
    /// issues list in the engine's own order. With
    /// <see cref="FormidableOptions.TrackFormValidity"/> on, construction runs the first probe.
    /// </remarks>
    public FormidableEngine(
        TModel model,
        EditContext editContext,
        IModelValidator<TModel> validator,
        IModelIntrospector introspector,
        FormidableOptions options,
        TimeProvider? timeProvider = null,
        Func<Func<Task>, Task>? renderDispatch = null,
        ILogger? logger = null)
        : this(model, editContext, validator, introspector, options, timeProvider, renderDispatch, logger,
            postedFault: null)
    {
    }

    // The roots' constructor: the public one's parameters, plus the route for what a handler
    // throws in work no caller awaits (PostedFault). A parameter rather than a property the root
    // sets afterwards, because this constructor's last act can start the first validity check,
    // and in attach mode that check can land, and call a page's handler, before it returns.
    internal FormidableEngine(
        TModel model,
        EditContext editContext,
        IModelValidator<TModel> validator,
        IModelIntrospector introspector,
        FormidableOptions options,
        TimeProvider? timeProvider,
        Func<Func<Task>, Task>? renderDispatch,
        ILogger? logger,
        Action<Exception>? postedFault)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(editContext);
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(introspector);
        ArgumentNullException.ThrowIfNull(options);

        _model = model;
        EditContext = editContext;
        _validator = validator;
        _introspector = introspector;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _renderDispatch = renderDispatch ?? (work => work());
        _logger = logger;
        PostedFault = postedFault;

        // Asked before the edit context is subscribed to or given a class provider, so a
        // consumer capability tester that throws cannot leave this context wired to a
        // half-built engine. The report reads nothing but the validator and the logger.
        if (_validator is not IRuleInspectingValidator<TModel> { CanInspectRules: true })
        {
            ReportInspectionUnavailable();
        }

        // As the engine is built, so a form configured with such a value hears about it before any
        // wait starts. The options are read at each use, so ArmTimer asks again of a value set
        // later; both share one latch per option.
        ReportUnusableDebounce(nameof(FormidableOptions.RefreshDebounce), options.RefreshDebounce);
        if (options.LiveDebounce is { } liveDebounce)
        {
            ReportUnusableDebounce(nameof(FormidableOptions.LiveDebounce), liveDebounce);
        }

        _selectSubmitRules = validator is IRuleLevelValidator<TModel> ruleLevel
            ? ruleLevel.SelectRules
            : null;
        _submitCoverage = new SubmitCoverageTracker(_verdictStore, ReAnswerOnItsWay, ResolveIssues);

        _store = new ValidationMessageStore(editContext);
        editContext.OnFieldChanged += HandleFieldChanged;
#if NET11_0_OR_GREATER
        editContext.OnValidationStateChanged += HandleValidationStateChanged;
#endif
        editContext.SetFieldCssClassProvider(new FormidableFieldCssClassProvider(this));
        Registry = new FieldRegistry();
        _heldStatePublish = new BatchPost(RunHeldStatePublish);
        Registry.HeldStateChanged += OnHeldStateChanged;

        if (options.TrackFormValidity)
        {
            // A pristine, never-touched form still needs a truthful answer, so tracking gets its
            // first probe here rather than waiting for a first edit that may never come.
            ObserveBackground(ProbeFormValidityAsync());
        }
    }

    /// <inheritdoc />
    public EditContext EditContext { get; }

    /// <inheritdoc />
    public FieldRegistry Registry { get; }

    /// <inheritdoc />
    public FormidableOptions Options => _options;

    /// <inheritdoc />
    public bool IsValidating { get; private set; }

    /// <inheritdoc />
    // Read from the pass descriptor, which adds no source of its own: a submit records itself as
    // the current pass as it begins, on the caller's context, and stays current through every
    // check an edit makes it run again. Its end clears the descriptor beside IsValidating, however
    // it ends (an answer, a throw, a cancellation, the restarts spent), and both notifications
    // follow that clear in the same dispatch. Disposal clears it too and raises no StateChanged;
    // the OnValidationStateChanged it raises is for the messages it clears. A newer
    // submit keeps the kind, and a load that takes over replaces it, its own begin raising the
    // notifications. Read beside IsValidating so it can never claim a submit that no check is
    // running for.
    public bool IsSubmitting => IsValidating && _currentPass?.Kind == PassKind.Submit;

    /// <inheritdoc />
    public bool HasSubmitted { get; private set; }

    /// <inheritdoc />
    public bool IsFormValid
    {
        get
        {
            // The option is read at each use, like every other option, so a page that turns
            // tracking off mid-form is told on its next read.
            if (!_options.TrackFormValidity && _untrackedReadNoted == 0)
            {
                ReportUntrackedFormValidityRead();
            }

            return _isFormValid;
        }
    }

    /// <inheritdoc />
    public event EventHandler<FormidableStateChangedEventArgs>? StateChanged;

    /// <inheritdoc />
    public event EventHandler<FormidableValidationFaultedEventArgs>? ValidationFaulted;

    /// <inheritdoc />
    /// <param name="field">The field.</param>
    /// <returns>The field's state, its would-pass-submit flag read from the coverage vouch through <see cref="WouldPassSubmit"/>.</returns>
    public FieldState GetFieldState(FieldIdentifier field)
    {
        var (hasErrors, hasWarnings, hasInfos) = ScanFieldSeverities(field);
        var isTouched = _touched.Contains(field);
        var isModified = EditContext.IsModified(field);
        var isValidating = FieldPending(field, out var blazorPending);

        return new FieldState
        {
            IsTouched = isTouched,
            IsModified = isModified,
            IsValidating = isValidating,
            HasErrors = hasErrors,
            HasWarnings = hasWarnings,
            HasInfos = hasInfos,
            WouldPassSubmit = FieldWouldPassSubmit(field, blazorPending)
        };
    }

    /// <summary>Whether a running check marks <paramref name="field"/> as checking: one of the engine's own, or in the .NET 11 build an async check Blazor runs on the field.</summary>
    /// <param name="field">The field.</param>
    /// <param name="blazorPending">Blazor's pending flag for the field as this read it, which it does only where no check of the engine's own covers the field; <see langword="null"/> where it did not read it, and always in the .NET 10 build.</param>
    /// <returns>What <see cref="FieldState.IsValidating"/> answers for the field.</returns>
    // The read GetFieldState and IValidatingFieldReader share, so a kit input, FormidableField and
    // the native-input provider all show Blazor's own check. An async validator registered on the
    // EditContext (an async DataAnnotations attribute, say) reports there and not to the engine;
    // HandleValidationStateChanged publishes as it starts and ends.
    private bool FieldPending(FieldIdentifier field, out bool? blazorPending)
    {
#if NET11_0_OR_GREATER
        if (IsFieldValidating(field))
        {
            blazorPending = null;
            return true;
        }

        blazorPending = EditContext.IsValidationPending(field);
        return blazorPending.Value;
#else
        blazorPending = null;
        return IsFieldValidating(field);
#endif
    }

    /// <summary>Whether a submit would pass <paramref name="field"/>: the engine's vouch (<see cref="WouldPassSubmit"/>), and in the .NET 11 build no async check Blazor runs on the field is still running or has thrown.</summary>
    /// <param name="field">The field.</param>
    /// <param name="blazorPending">Blazor's pending flag for the field as <see cref="FieldPending"/> read it for the same field-state read, or <see langword="null"/> to read it here; unread in the .NET 10 build.</param>
    /// <returns>What <see cref="FieldState.WouldPassSubmit"/> answers for the field.</returns>
    // Shared as FieldPending is. A field Blazor is still checking has no answer the engine could
    // vouch for, and one whose check threw has none either, so neither earns the valid class. The
    // vouch is read first so its own reads run whatever Blazor reports. GetFieldState hands on the
    // flag FieldPending read, so one field-state read asks Blazor at most once whether the field is
    // pending.
    private bool FieldWouldPassSubmit(FieldIdentifier field, bool? blazorPending)
    {
#if NET11_0_OR_GREATER
        return WouldPassSubmit(field)
            && !(blazorPending ?? EditContext.IsValidationPending(field))
            && !EditContext.IsValidationFaulted(field);
#else
        return WouldPassSubmit(field);
#endif
    }

    /// <inheritdoc />
    /// <param name="field">The field.</param>
    /// <returns><see cref="FormidableOptions.RequiredOverride"/>'s answer when it gives one, else the field's entry in <see cref="Requirements"/>, else <see cref="FieldRequirement.NotRequired"/>.</returns>
    public FieldRequirement GetFieldRequirement(FieldIdentifier field)
    {
        // The override is asked first and on every read: it is a declaration a consumer makes
        // about their own form, so it outranks whatever the rules can be read to say, and it is
        // the only part of this answer that can change without the validator or the profile
        // changing — caching it would freeze whatever it happened to say on the first render.
        if (_options.RequiredOverride?.Invoke(field) is { } declared)
        {
            return declared;
        }

        return Requirements().TryGetValue(field, out var requirement)
            ? requirement
            : FieldRequirement.NotRequired;
    }

    /// <summary>The submit profile's presence demands resolved to fields, built on first ask and kept until the profile instance changes or the rendered field set moves.</summary>
    /// <returns>Each demanding field and its requirement; a lookup miss means <see cref="FieldRequirement.NotRequired"/>, and a validator that cannot be inspected or a selection that throws yields an empty map.</returns>
    // Built once for the form rather than once per field per render: every bound component asks
    // on every render, and each ask of the validator walks its declared rules. Keys resolve
    // through the introspector that puts an issue on a field, so a demand lands on exactly the
    // field the failure it describes lands on, which is the point of resolving rather than
    // comparing names. The map reads the model graph, so a rendered-field-set move drops it for
    // the reason the verdict store empties: what is on the page can change the objects behind
    // it with no field-changed notification anywhere. Only the map is kept current by that: a
    // component asks with the identifier it resolved at bind, so a nested member re-filed under
    // a replaced owner leaves an unmoved component asking under the old one, the limit
    // IFormidableEngine.GetFieldRequirement states, erring towards claiming nothing. A selection
    // that throws (a mistyped ruleset name) answers "nothing found" rather than taking the render
    // down, the choice SubmitCoverageTracker makes at its own walk: the next pass surfaces the
    // exception through its fault policy, where a configuration error belongs.
    private Dictionary<FieldIdentifier, FieldRequirement> Requirements()
    {
        var profile = _options.SubmitProfile;
        if (_requirements is not null && ReferenceEquals(_requirementsProfile, profile))
        {
            return _requirements;
        }

        var map = new Dictionary<FieldIdentifier, FieldRequirement>();
        if (_validator is IRuleInspectingValidator<TModel> inspector && inspector.CanInspectRules)
        {
            try
            {
                var demanding = new List<string>();
                var requirements = new List<FieldRequirement>();
                foreach (var path in inspector.GetDeclaredFieldPaths(profile))
                {
                    var requirement = inspector.GetFieldRequirement(path, profile);
                    if (requirement != FieldRequirement.NotRequired)
                    {
                        demanding.Add(path);
                        requirements.Add(requirement);
                    }
                }

                // A templated path (Attendees[].Name) names a shape, and the fields that shape
                // demands are the rows the model holds when this map is derived — so it is
                // expanded against the model, one entry per row, through the expansion the
                // load's green enumeration uses; a scalar path passes through it unchanged. The
                // inspector is asked once per DECLARED path, above, because a requirement is a
                // property of the template — a condition attaches to the declaration, so no row
                // can carry a different answer — and per-row work stays expansion plus
                // resolution, on a map that rebuilds on every rendered-field-set move, which a
                // virtualized panel delivers in scroll bursts. Row churn keeps the entries
                // current by the same signal that drops them: a row's fields registering or
                // unregistering is exactly such a move. The entries are written in declared
                // order and then row order, as one path at a time would write them.
                var (resolved, paths, ends) = ReadWithWalks(walked => FieldsNamedBy(demanding, walked, withEnds: true));
                map.EnsureCapacity(paths.Count);
                var origin = 0;
                for (var i = 0; i < paths.Count; i++)
                {
                    while (i >= ends![origin])
                    {
                        origin++;
                    }

                    map[resolved[i].ToFieldIdentifier(_model, paths[i])] = requirements[origin];
                }
            }
            catch (Exception)
            {
                map.Clear(); // selection failed: nothing can be read, so nothing is claimed
            }
        }

        _requirementsProfile = profile;
        return _requirements = map;
    }

    /// <summary>The fields a submit's checking indicator covers: those <paramref name="profile"/> declares a rule for, resolved as <see cref="Requirements"/> resolves them, with each collection template expanded to the rows the model holds as the set is read.</summary>
    /// <param name="profile">The submit profile.</param>
    /// <returns>The declared fields; <see langword="null"/>, which covers every field, when the validator cannot report its rules or its selection throws.</returns>
    // The submit answers for the whole model, but a field with no rule in the profile has nothing
    // being checked, so it shows no "checking". The fields come from the seam the required
    // indicator reads and resolve through the introspector an issue lands through, so each field
    // that lights is one a declared rule's failure would land on. Not every field a failure can
    // land on lights. The seam declares no path for a rule in a child validator a lambda cannot
    // build without a model, and none for the field a rule's code adds its failure under when
    // that is not the field the rule names (a model-level Custom, say). A
    // DelegatingModelValidator subclass that runs a check of its own declares only the wrapped
    // validator's paths unless it overrides GetDeclaredFieldPaths. A field only those check shows
    // no "checking" while they run, though the submit still waits for them. The rows of a
    // collection that refuses the walk show none either, since such a collection names no rows
    // (CollectionCount), though the submit still checks them. A validator that cannot say which
    // fields it checks keeps every field lit, as does a selection that throws, which the pass
    // then reports through its fault policy. The set is read as the submit begins and again at
    // each move in the rendered field set while it runs (RereadSubmitScope), so a row added or
    // removed, or an owner replaced, while it runs moves the set with it. A submit that checks
    // again after an edit keeps the set it holds: a row the edit leads the page to render
    // reaches the set through the move that rendering it makes.
    private HashSet<FieldIdentifier>? SubmitPendingScope(ValidationProfile profile)
    {
        if (_validator is not IRuleInspectingValidator<TModel> { CanInspectRules: true } inspector)
        {
            return null;
        }

        try
        {
            List<string> declared = [.. inspector.GetDeclaredFieldPaths(profile)];
            var (resolved, paths, _) = ReadWithWalks(walked => FieldsNamedBy(declared, walked, withEnds: false));
            var scope = new HashSet<FieldIdentifier>(paths.Count);
            for (var i = 0; i < paths.Count; i++)
            {
                scope.Add(resolved[i].ToFieldIdentifier(_model, paths[i]));
            }

            return scope;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Reads the pending scope of the running submit again, against the model as it stands, once that submit's begin has published its own scope.</summary>
    /// <returns><see langword="true"/> when the scope moved, which owes a publish; <see langword="false"/> when no submit's scope is on record or the set read again holds the same fields.</returns>
    // Called as the rendered field set moves, the one signal the engine has that the rows a
    // collection template expands to, or the owner a nested path resolves through, may have
    // moved. Only the current submit's scope is read again: a newer pass's version never
    // matches the record, and a submit superseded inside its own begin records none, so a
    // superseded pass's scope is never written. Both fields take the one new set, as the
    // begin gives them one, and the set stays unchanged when the fields are the same, so a move
    // that changes none of them publishes nothing for it. A submit's own scope has no other
    // reader that acts on it: the record of a displaced check and the hand-on of cancelled
    // fields act only on a live check's or a re-check's.
    private bool RereadSubmitScope()
    {
        if (_scopedSubmitVersion is not { } version || _currentPass is not { } submit || submit.Version != version)
        {
            return false;
        }

        var scope = SubmitPendingScope(submit.Profile);
        if (scope is null
            ? _validatingScope is null
            : _validatingScope is not null && scope.SetEquals(_validatingScope))
        {
            return false;
        }

        _validatingScope = scope;
        _currentPassScope = scope;
        _submitScopeMovedSincePublish = true;
        return true;
    }

    /// <summary>The paths <paramref name="declaredPaths"/> name on the model as it stands, resolved: one for a scalar path, one per row for a collection template (<c>Lines[].Sku</c>), and none for an empty collection.</summary>
    /// <param name="declaredPaths">Paths the validator declares.</param>
    /// <param name="walked">This read's record of the lists it walks, which the rows of a list read only by walking are counted and read from; <see langword="null"/> walks such a list afresh for each read.</param>
    /// <param name="withEnds">Whether to say, for each declared path, where the paths it expands to end.</param>
    /// <returns>The introspector's answers in the order of <paramref name="declaredPaths"/> and then row order, each resolved through <see cref="ResolveAll"/>; the path each was resolved from; and, under <paramref name="withEnds"/>, for each declared path the index its paths end before, otherwise <see langword="null"/>.</returns>
    // The one route from declared paths to fields, shared by the required indicator's map, a
    // submit's checking indicator and a load, so none of them can disagree about which field a
    // rule names. A template expands a level at a time, leftmost open index first: the
    // collections every path opens at that level are found by one resolve of their distinct paths
    // and each counted once, and every row path then takes its place, so the order is the one a
    // depth-first expansion gives. A declared path's rows therefore stay together at every
    // level, which is what lets one end index per declared path say which rows came from it. The
    // expanded paths are resolved together at the end. A collection read only by walking it (a
    // HashSet<T>) and met again as the same instance is therefore walked a fixed number of times
    // for the whole read, where one resolve per row walked it once per row; a member that builds
    // a new collection on each read, or a collection that throws as a walk of it is closed, is
    // walked to each row afresh, as one resolve per row walked it (WalkedCollections).
    private (IReadOnlyList<ResolvedField> Resolved, List<string> Paths, int[]? Ends) FieldsNamedBy(
        IReadOnlyList<string> declaredPaths, WalkedCollections? walked, bool withEnds)
    {
        IReadOnlyList<string> paths = declaredPaths;
        int[]? ends = null;
        if (withEnds)
        {
            ends = new int[declaredPaths.Count];
            for (var i = 0; i < ends.Length; i++)
            {
                ends[i] = i + 1;
            }
        }

        while (true)
        {
            // Each path's head (the path up to its first open index) by number, each head's text
            // made once however many paths open it.
            List<string>? heads = null;
            Dictionary<string, int>? headIndex = null;
            var headOf = new int[paths.Count];
            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                var open = path.IndexOf("[]", StringComparison.Ordinal);
                if (open < 0)
                {
                    headOf[i] = -1;
                    continue;
                }

                headIndex ??= new Dictionary<string, int>(StringComparer.Ordinal);
                if (!headIndex.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(path.AsSpan(0, open), out var head))
                {
                    heads ??= [];
                    head = heads.Count;
                    var text = path[..open];
                    headIndex.Add(text, head);
                    heads.Add(text);
                }

                headOf[i] = head;
            }

            if (heads is null)
            {
                var resolvedPaths = paths as List<string> ?? [.. paths];
                return (ResolveAll(resolvedPaths), resolvedPaths, ends);
            }

            var counts = CollectionCounts(heads, walked);
            var total = 0;
            for (var i = 0; i < paths.Count; i++)
            {
                total += headOf[i] < 0 ? 1 : counts[headOf[i]];
            }

            var expanded = new List<string>(total);
            var nextEnds = ends is null ? null : new int[ends.Length];
            var origin = 0;
            for (var i = 0; i < paths.Count; i++)
            {
                if (ends is not null)
                {
                    // Every declared path whose paths end before this one has all its rows now.
                    while (i >= ends[origin])
                    {
                        nextEnds![origin++] = expanded.Count;
                    }
                }

                var path = paths[i];
                var head = headOf[i];
                if (head < 0)
                {
                    expanded.Add(path);
                    continue;
                }

                var headText = heads[head];
                var rows = counts[head];
                for (var index = 0; index < rows; index++)
                {
                    expanded.Add($"{headText}[{index}]{path.AsSpan(headText.Length + 2)}");
                }
            }

            if (nextEnds is not null)
            {
                for (; origin < nextEnds.Length; origin++)
                {
                    nextEnds[origin] = expanded.Count;
                }
            }

            paths = expanded;
            ends = nextEnds;
        }
    }

    /// <summary>Runs <paramref name="read"/> with one record of the lists it walks, closed as the read ends, and runs it again when closing a walk threw, reading the lists that threw one element at a time.</summary>
    /// <typeparam name="T">What the read answers.</typeparam>
    /// <param name="read">The read, which takes the record, or <see langword="null"/> for a walk per element read, and has no effect beyond its answer.</param>
    /// <returns>The read's answer.</returns>
    // A list that throws as its walk is closed refuses every read of one element, elements already
    // read from the shared walk included, which those answers cannot match after the fact. The
    // read is chained (a count decides which rows a template expands to, and those rows are then
    // read), so it runs again whole rather than in part. The second run reads the places whose
    // walks threw one element at a time, as a read of one element does, and every other list from
    // a shared walk again, so a stable list beside one that threw costs a second walk rather than a
    // walk per row. A list that throws in the second run too (one whose walks behave differently
    // from read to read) leaves a third run that reads every list one element at a time.
    private static T ReadWithWalks<T>(Func<WalkedCollections?, T> read)
    {
        var walked = new WalkedCollections();
        var answer = ReadOnce(read, walked);
        if (!walked.CloseFailed)
        {
            return answer;
        }

        var again = new WalkedCollections(walked.PlacesThatFailedToClose);
        answer = ReadOnce(read, again);
        return again.CloseFailed ? read(null) : answer;
    }

    /// <summary>Runs <paramref name="read"/> with <paramref name="walked"/> and closes it as the read ends, however it ends.</summary>
    /// <typeparam name="T">What the read answers.</typeparam>
    /// <param name="read">The read.</param>
    /// <param name="walked">The record it reads through.</param>
    /// <returns>The read's answer.</returns>
    private static T ReadOnce<T>(Func<WalkedCollections?, T> read, WalkedCollections walked)
    {
        try
        {
            return read(walked);
        }
        finally
        {
            walked.Dispose();
        }
    }

    /// <summary>Asks the coverage tracker whether <paramref name="field"/> would pass submit, with the edit stamp, the submit profile and the rule selection read at this ask.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> when the engine can vouch for the field, on the terms <see cref="SubmitCoverageTracker.WouldPassSubmit"/> states.</returns>
    // The selection is offered only while CanValidateByRule holds, and both it and the profile
    // are read at each ask: the capability is a live read (a cascade-mode flip changes it with no
    // engine event anywhere) and the options are read at each use. Freezing either at
    // construction would leave the vouch answering for a configuration the form no longer runs.
    private bool WouldPassSubmit(FieldIdentifier field) =>
        _submitCoverage.WouldPassSubmit(
            field,
            _editStamp,
            _options.SubmitProfile,
            _validator is IRuleLevelValidator<TModel> ruleLevel && ruleLevel.CanValidateByRule
                ? _selectSubmitRules
                : null);

    /// <summary>The profile the live channel runs: <see cref="FormidableOptions.LiveProfile"/> when set, otherwise the submit profile instance itself.</summary>
    // The stored instance and never a copy: the verdict store's freshness check and the coverage
    // cache both key on the profile by reference, and an equal-but-distinct object would defeat
    // each of them. Resolved at each ask because LiveProfile holds a mutable instance a consumer
    // may swap at any moment.
    private ValidationProfile ResolvedLiveProfile => _options.LiveProfile ?? _options.SubmitProfile;

    /// <summary>Whether the live profile, as the options stand at this read, is the submit profile instance itself.</summary>
    // By reference, as ResolvedLiveProfile resolves. Code holding the profile a check captured as
    // it began tests that instance instead.
    private bool LiveRunsSubmitProfile => ReferenceEquals(ResolvedLiveProfile, _options.SubmitProfile);

    /// <summary>Whether a pass in flight, an armed timer, the running validity check or the running handler's coming arm is demonstrably about to re-answer the submit-selected rules, which lets the held vouch serve across an edit.</summary>
    /// <returns><see langword="true"/> for a pass younger than <see cref="SubmitCoverageTracker.HeldVouchBound"/> whose landing answers the submit selection; for a refresh armed by an edit or by an apply that held answers back, a submit-running live window, or a validity check armed while tracking is on, each behind a debounce that can fire; or for the probe a validity timer's fire started, until it ends or the bound passes; a pass past the bound answers <see langword="false"/> whatever is armed behind it.</returns>
    // The options are read here at each ask, per their read-at-each-use contract. The validity
    // timer is consulted while it is armed: its fire stands down once a submit has answered
    // (which answered the selection itself), an edit has armed the refresh (counted here in its
    // own right) or a probe, or a live check that runs the submit profile, has begun for the
    // latest edit, defers to a submit or a load in flight,
    // and otherwise starts the probe. That probe is consulted too, from the fire until one of its
    // exits, under the bound a pass has, measured from the fire. No other probe is: they are
    // fire-and-forget, with no start time to bound them by. The serve condition itself, and the
    // doctrine behind the age test, the narrowed-live fall-through and the arms, is on the engine
    // page under the submit-coverage vouch.
    private bool ReAnswerOnItsWay()
    {
        if (_currentPass is { } hung
            && _timeProvider.GetElapsedTime(hung.StartedAt) >= SubmitCoverageTracker.HeldVouchBound)
        {
            // A pass past the bound stops vouching whatever is scheduled behind it, the running
            // handler's coming arm included: a hung submit, live or load pass defers every armed
            // refresh indefinitely (RunRefreshPassAsync defers to exactly those kinds), and a
            // hung refresh is displaced by the next fire rather than deferred to, beginning a
            // pass with a bound of its own. So at this read nothing below can stand in for the
            // pass past it.
            return false;
        }

        // The running handler's arm counts from its first publish on (_reAnswerArmsBeforeReturn),
        // behind the bound as every other arm is.
        if (_reAnswerArmsBeforeReturn)
        {
            return true;
        }

        var liveAnswersSubmit = LiveRunsSubmitProfile;

        if (_currentPass is { } pass)
        {
            // A pass whose landing answers the submit selection is itself the re-answer.
            if (pass.Kind != PassKind.Live || liveAnswersSubmit)
            {
                return true;
            }

            // A narrowed live pass cannot answer the submit selection, but a submit-profile
            // refresh armed behind it will, the moment this pass ends — deferred, not absent.
            // Fall through to the arms. Only the refresh arm and the two validity arms can
            // answer there: the window arm carries the same profile conjunct this branch just
            // failed, so however many fields an edit during this flight puts back in the window,
            // it promises another narrowed pass and counts for nothing.
        }

        return (_pendingDebouncedLiveFields.Count > 0
                && liveAnswersSubmit
                && _options.LiveDebounce is { } liveDebounce
                && UsableWait(liveDebounce) is not null)
            || RefreshArmedByEdit
            // Tracking is asked again here because the fire stands down once it is off, and a
            // promise the fire will not keep holds nothing.
            || (_validityCheckArmed
                && _options.TrackFormValidity
                && UsableWait(_options.RefreshDebounce) is not null)
            // The started probe lands whatever tracking now says, so tracking is not asked here.
            || (_validityCheckRunning != 0
                && _timeProvider.GetElapsedTime(_validityCheckStartedAt)
                    < SubmitCoverageTracker.HeldVouchBound);
    }

    /// <summary>Whether a field change, or an apply that held answers back, has armed the refresh behind a <see cref="FormidableOptions.RefreshDebounce"/> that fires: the refresh arm <see cref="ReAnswerOnItsWay"/> counts, and what the validity timer's fire stands down for.</summary>
    // One predicate for both reads, so the fire never stands down for a refresh the vouch does not
    // count: green held on the armed check's promise passes to the refresh's without a gap, and
    // to the refresh pass itself as its begin empties the accumulator and the apply's record. The
    // re-check an apply arms for its held-back set counts as an edit's: it answers the edits the
    // stored answer predates, which no re-check had answered.
    private bool RefreshArmedByEdit =>
        (_pendingRefreshFields.Count > 0 || _refreshArmedByApply)
        && UsableWait(_options.RefreshDebounce) is not null;

    /// <summary>Whether the issues showing for <paramref name="field"/> include an error, a warning and an info, read across the live and submit views in one walk.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The three flags; the walk stops once all three are set.</returns>
    // GetFieldState and IValidatingFieldReader.FieldAdvisories both answer from this one walk
    // rather than each re-reading the views their own way.
    private (bool HasErrors, bool HasWarnings, bool HasInfos) ScanFieldSeverities(FieldIdentifier field)
    {
        var hasErrors = false;
        var hasWarnings = false;
        var hasInfos = false;

        if (LiveIssuesFor(field) is { } live)
        {
            ScanSeverities(live, ref hasErrors, ref hasWarnings, ref hasInfos);
        }

        if (!(hasErrors && hasWarnings && hasInfos) && SubmitErrorsFor(field) is { } submit)
        {
            ScanSeverities(submit, ref hasErrors, ref hasWarnings, ref hasInfos);
        }

        if (!(hasErrors && hasWarnings && hasInfos) && SubmitAdvisoriesFor(field) is { } advisories)
        {
            ScanSeverities(advisories, ref hasErrors, ref hasWarnings, ref hasInfos);
        }

        return (hasErrors, hasWarnings, hasInfos);
    }

    /// <summary>Whether the pass in flight covers <paramref name="field"/>, which the pass's kind decides through its pending scope.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> under a submit for a field its profile declares a rule for, or for any field when the validator cannot report its rules; for a triggering field under a live pass; for a field edited within the window or still held by a debounce window under a refresh; under either of those two, for a field whose cancelled check the pass answers in its place; and never under a load.</returns>
    // GetFieldState and IValidatingFieldReader read it through FieldPending, the reader alone for
    // the css class provider, which wants only this without the cost of a whole FieldState.
    private bool IsFieldValidating(FieldIdentifier field) =>
        IsValidating && (_validatingScope is null || _validatingScope.Contains(field));

    /// <inheritdoc cref="IValidatingFieldReader.IsFieldValidating"/>
    /// <param name="field">The field.</param>
    /// <returns>What <see cref="FieldPending"/> answers.</returns>
    bool IValidatingFieldReader.IsFieldValidating(FieldIdentifier field) => FieldPending(field, out _);

    /// <inheritdoc cref="IValidatingFieldReader.IsFieldTouched"/>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> once <see cref="MarkTouched"/> or a load has marked it, and <see cref="Forget"/> has not named it since.</returns>
    bool IValidatingFieldReader.IsFieldTouched(FieldIdentifier field) => _touched.Contains(field);

    /// <inheritdoc cref="IValidatingFieldReader.FieldAdvisories"/>
    /// <param name="field">The field.</param>
    /// <returns>The two flags from <see cref="ScanFieldSeverities"/>, the error flag dropped.</returns>
    (bool HasWarnings, bool HasInfos) IValidatingFieldReader.FieldAdvisories(FieldIdentifier field)
    {
        var (_, hasWarnings, hasInfos) = ScanFieldSeverities(field);
        return (hasWarnings, hasInfos);
    }

    /// <inheritdoc cref="IValidatingFieldReader.WouldPassSubmit"/>
    /// <param name="field">The field.</param>
    /// <returns>What <see cref="FieldWouldPassSubmit"/> answers.</returns>
    bool IValidatingFieldReader.WouldPassSubmit(FieldIdentifier field) => FieldWouldPassSubmit(field, blazorPending: null);

    /// <inheritdoc cref="IValidatingFieldReader.InlineMessageLive"/>
    string? IValidatingFieldReader.InlineMessageLive => _options.InlineMessageLive;

    /// <inheritdoc />
    /// <param name="field">The field.</param>
    /// <returns>The field's issues in the order <see cref="IFormidableEngine.GetIssues"/> states, or one shared empty list when it has none.</returns>
    // The fault trails the field's own verdict because it is about the pass rather than the field.
    // Everything after the submit errors is filtered against what is already showing, so a
    // message a later channel repeats (a server reply echoing an advisory the client disclosed, a
    // live rule failing the same way twice) reads once, where the first channel to say it put it.
    public IReadOnlyList<ValidationIssue> GetIssues(FieldIdentifier field)
    {
        var submit = SubmitErrorsFor(field);
        var advisories = SubmitAdvisoriesFor(field);
        var live = LiveIssuesFor(field);
        var fault = _faultIssue is not null && field.Equals(ModelLevelField) ? _faultIssue : null;

        if (submit is null && advisories is null && live is null && fault is null)
        {
            return NoIssues;
        }

        var result = new List<ValidationIssue>();
        var showing = new HashSet<string>(StringComparer.Ordinal);

        if (submit is not null)
        {
            AddShowing(result, showing, submit);
        }

        if (advisories is not null)
        {
            result.AddRange(ExceptShadowed(advisories, showing));
        }

        if (live is not null)
        {
            result.AddRange(ExceptShadowed(live, showing));
        }

        if (fault is not null)
        {
            result.Add(fault);
        }

        return result;
    }

    /// <inheritdoc />
    /// <returns>Every showing issue with its field and its <see cref="VisibleIssue.DisplayName"/>, collected channel by channel as <see cref="IFormidableEngine.GetVisibleIssues"/> states and sorted by the order <see cref="SetFieldOrder"/> supplied while one is in force.</returns>
    // Collecting channel by channel decides which issues are in the list at all; the sort decides
    // only their order, which is what makes a summary's order the page's rather than the
    // engine's own.
    public IReadOnlyList<VisibleIssue> GetVisibleIssues()
    {
        var result = new List<VisibleIssue>();

        // Read at each call rather than held, because options change in place: a re-voiced
        // model-level name names the next read without anything having to run first.
        var modelLevelName = _options.ModelLevelDisplayName;

        // Only the filtered phases consult the shadow map, so it exists only when there is one to
        // consult it — a summary showing submit errors alone builds nothing. Counted from the
        // sources rather than their filtered views, which errs only toward building a map that
        // then goes unconsulted.
        var showing = _liveVerdicts.Count > 0 || _submitVerdictAdvisories.Count > 0 || _serverAdvisories.Count > 0
            ? new HashSet<(FieldIdentifier Field, string Message)>()
            : null;

        if (_faultIssue is not null)
        {
            result.Add(IssueDisplayName.Named(ModelLevelField, _faultIssue, modelLevelName));
            RecordShowing(showing, ModelLevelField, _faultIssue);
        }

        foreach (var (field, issues) in SubmitErrorEntries(GateActive))
        {
            foreach (var issue in issues)
            {
                result.Add(IssueDisplayName.Named(field, issue, modelLevelName));
                RecordShowing(showing, field, issue);
            }
        }

        foreach (var (field, issues) in SubmitAdvisoryEntries())
        {
            // The live loop below runs the same test, and that copy is the reachable one:
            // _liveVerdicts holds an empty list for every engaged field with nothing to say, and
            // ExceptShadowed is an iterator, so skipping it saves a state machine per such field.
            // Neither advisory source yields an empty list — ResolveVisibleAdvisories groups, so
            // its buckets are non-empty, and a server bucket takes its issue as it is created —
            // so this copy guards a case the advisory channel cannot present. It is kept for the
            // symmetry, for the single integer test it costs, and because the live store is proof
            // that a per-field issue store can carry an empty-list path.
            if (issues.Count == 0)
            {
                continue;
            }

            foreach (var issue in ExceptShadowed(issues, field, showing!))
            {
                result.Add(IssueDisplayName.Named(field, issue, modelLevelName));
            }
        }

        if (showing is not null)
        {
            foreach (var (field, issues) in LiveEntries())
            {
                if (issues.Count == 0)
                {
                    continue;
                }

                foreach (var issue in ExceptShadowed(issues, field, showing))
                {
                    result.Add(IssueDisplayName.Named(field, issue, modelLevelName));
                }
            }
        }

        if (_fieldOrder is null)
        {
            return result;
        }

        // OrderBy is a stable sort, so several issues on one field keep the engine's own order,
        // the one they were collected in above.
        return result.OrderBy(v => _fieldOrder.TryGetValue(v.Field, out var ordinal) ? ordinal : int.MaxValue).ToList();
    }

    /// <summary>The gate's model-level issue, built from <see cref="FormidableOptions.DefensiveGateMessage"/> at each read, which the submit views synthesize while <see cref="GateActive"/> holds.</summary>
    private ValidationIssue GateIssue => new(string.Empty, _options.DefensiveGateMessage);

    /// <summary>Whether the gate shows: a blocked submit or server reply with no visible error armed it, submit or server errors stand, none a revealed or server field shows passes <see cref="IsVisible"/>, and no live error passes <see cref="IsRendered"/> or the override.</summary>
    // A predicate over the sources rather than a stored entry, recomputed on every read, which
    // is what makes it impossible for a refresh to delete. Only an error dissolves it: a warning
    // does not say why a submit was refused. The arming half matters too: an error that starts
    // failing on a never-revealed field after a submit that showed an error on a visible field
    // raises no gate, because no blocked submit or reply was ever short an explanation.
    private bool GateActive
    {
        get
        {
            if (!_gateArmed || (_submitVerdictErrors.Count == 0 && _serverErrors.Count == 0))
            {
                return false;
            }

            // A server error explains the block only while its field is on screen. The reply
            // bypasses the registry, so its errors are stored, and a summary lists them, whether
            // or not anything renders their fields. On a form with no summary, though, only a
            // field's own message shows its error, so a reply naming nothing on screen would
            // leave a refused save with nothing to say why. Asked per issue, as the arming in
            // ApplyServerIssues asks it. OnRenderedFieldsChanged republishes when a move can
            // change this answer (GateTurnsOnVisibility).
            foreach (var (serverField, serverIssues) in _serverErrors)
            {
                if (serverIssues.Any(error => IsVisible(error, serverField)))
                {
                    return false;
                }
            }

            // A revealed field explains the block only while it is on screen. It stays revealed
            // when it leaves (a summary keeps listing it, and its message is back the moment it
            // returns), but on a form with no summary nothing else shows its error, so while it
            // is off screen it counts for nothing here. Asked per issue, the way the ledger admits
            // fields: an override that forces one issue visible keeps the gate down for the whole
            // field, as it revealed the whole field. A held-back field shows none of its client
            // errors, so they explain nothing. OnRenderedFieldsChanged republishes when a move can
            // change this answer (GateTurnsOnVisibility).
            foreach (var (errorField, errors) in _submitVerdictErrors)
            {
                if (ClientErrorsShown(errorField) && errors.Any(error => IsVisible(error, errorField)))
                {
                    return false;
                }
            }

            // The live channel explains a block just as well as the submit channel does, so it
            // is read here too — through LiveEntries, which applies the hold and the one
            // LiveDisclosure policy every live surface answers from, and never through a channel
            // view, since the views synthesize the gate issue from this very predicate. Error
            // severity alone dissolves it: a warning on screen does not say why a submit was
            // refused.
            // A live error explains the block only where the page has somewhere to show it: on a
            // field IsRendered passes for, or where the override answers true for the issue. The
            // default policy discloses an engaged field nothing registers (a native input with no
            // anchor), and nothing tells the engine whether that input is still on screen, so
            // counting its error would let a hidden input take the gate down and leave a form
            // with no summary blocked in silence. Not IsVisible: it asks the override first, and
            // an override answering false for a registered field would keep the gate beside that
            // field's own live message, which the default policy shows whatever the override says.
            // Evaluated last because the arming test above is false on virtually every form, so
            // no form walks the engaged set unless a gate is actually standing. A loop rather than
            // a lambda over the issues, which would capture the field and allocate per entry.
            foreach (var (liveField, issues) in LiveEntries())
            {
                foreach (var issue in issues)
                {
                    if (issue.Severity == ValidationSeverity.Error
                        && (IsRendered(liveField) || _options.DisclosureOverride?.Invoke(issue) == true))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>Whether a move in the rendered field set may change <see cref="GateActive"/>'s answer through a server or revealed field: the gate is armed, and a server error stands or a revealed field shows its client errors.</summary>
    // The cheap test ahead of the exact one. OnRenderedFieldsChanged republishes only when this
    // holds and GateActive no longer matches the gate the store carries (_storeShowsGate), so a
    // move that leaves the gate as it was rebuilds nothing. That comparison is exact because the
    // gate is the only entry these sources put in the store that turns on which fields render: a
    // server error and a revealed field's client errors are stored whatever renders their fields.
    // A held-back field's client errors are not shown at all, so its visibility decides nothing
    // here, and the set it belongs to changes only in a dispatch that rebuilds the store.
    // A standing server error passes this test whatever field it names, a model-level one (which
    // never leaves) included, and the comparison then answers for it. The live conjunct changes
    // with a move too, and OnRenderedFieldsChanged republishes each such change through a test of
    // its own: the live view loses a departed field's verdict through the prune's rebuild, under
    // EngagedAndVisible it has a republish of its own, and a field that starts registering while
    // it carries a live error, taking the gate down, is caught by comparing the store's gate with
    // GateActive. So a page whose rows churn pays one more bool test per move for the gate, and a
    // GateActive read only while this holds or the store carries one.
    private bool GateTurnsOnVisibility =>
        _gateArmed && (_serverErrors.Count > 0 || _submitVerdictErrors.Keys.Any(ClientErrorsShown));

    /// <summary>One field's live view: the verdict the last live pass filed for it while the field is engaged, read through <see cref="LiveViewOf"/>.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The issues the view shows, empty when the field's rules passed; <see langword="null"/> when the field is not engaged, no live pass has answered it, or the submit hold keeps it from showing.</returns>
    // Under the default policy, rendering filters nothing here: an engaged field's verdict
    // discloses on every surface whether or not anything renders the field, which is the
    // native-interop bridge's contract; a field that leaves the page leaves the engaged set
    // (HasDeparted decides that). Two things narrow the view, both through LiveViewOf: the
    // opt-in policy, and a registration holding the field until a submit or a server apply has
    // answered. A held field's view comes back null and is passed through as it is, so the live
    // view of a held field reads as that of a field no pass has answered.
    private List<ValidationIssue>? LiveIssuesFor(FieldIdentifier field) =>
        _engagedFields.Contains(field) && _liveVerdicts.TryGetValue(field, out var live)
            ? LiveViewOf(field, live)
            : null;

    /// <summary>Every engaged field's live view, leaving out a field the submit hold keeps from showing.</summary>
    /// <returns>Each engaged field that has a filed verdict and a view, paired with the view <see cref="LiveViewOf"/> gives it.</returns>
    // Leaving a held field out, rather than building an empty list for it, keeps the entries
    // non-null for every caller at no allocation.
    private IEnumerable<(FieldIdentifier Field, List<ValidationIssue> Issues)> LiveEntries()
    {
        foreach (var (field, issues) in _liveVerdicts)
        {
            if (_engagedFields.Contains(field) && LiveViewOf(field, issues) is { } view)
            {
                yield return (field, view);
            }
        }
    }

    /// <summary>Applies the submit hold, then <see cref="FormidableOptions.LiveDisclosure"/>, to one engaged field's filed verdict: no view while a registration holds the field and no submit or server apply has answered, otherwise untouched by default and filtered per issue on <see cref="IsVisible"/> under <see cref="LiveIssueDisclosure.EngagedAndVisible"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="filed">The verdict the last live pass filed for it.</param>
    /// <returns>The issues that may show, and the filed list itself when nothing is filtered out; <see langword="null"/> for a held field, whatever was filed.</returns>
    // The one place the hold and the policy exist, so every live surface (the issue reads, the
    // severity scan, the visible-issue collection and the store projection through them) answers
    // alike.
    // Per issue because the override is per issue: an issue forced visible still shows from a
    // field nothing renders, one that never rendered or one that left the page and stayed
    // engaged for it (KeptByOverride). Read from the options at every evaluation, because
    // options mutate in place.
    private List<ValidationIssue>? LiveViewOf(FieldIdentifier field, List<ValidationIssue> filed)
    {
        // The submit hold, ahead of either policy: a component registered with WaitForSubmit
        // keeps its field's filed verdict off every live surface until a submit or a server
        // apply has answered. The rules still ran; only the view waits. The registry answers
        // IsHeld afresh at every read, so a hold that starts or changes is seen at once, and a
        // hold a departing registration left is seen until the reconcile settles it. The
        // answer is null, what LiveIssuesFor gives a field no pass has answered, so no read
        // builds an empty list to say that nothing shows, and an issue read with nothing else to
        // report returns the shared empty list.
        if (!HasSubmitted && Registry.IsHeld(field))
        {
            return null;
        }

        if (_options.LiveDisclosure == LiveIssueDisclosure.Engaged || filed.Count == 0)
        {
            return filed;
        }

        List<ValidationIssue>? visible = null;
        for (var i = 0; i < filed.Count; i++)
        {
            if (IsVisible(filed[i], field))
            {
                visible?.Add(filed[i]);
            }
            else if (visible is null)
            {
                visible = new List<ValidationIssue>(filed.Count - 1);
                for (var kept = 0; kept < i; kept++)
                {
                    visible.Add(filed[kept]);
                }
            }
        }

        return visible ?? filed;
    }

    /// <summary>One field's submit-error view: its client errors where the reveal ledger discloses them and nothing holds them back, the server's errors not already showing, and, while the gate shows, the gate issue on the model-level field.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The errors the view shows, or <see langword="null"/> when the channel has nothing for the field.</returns>
    private List<ValidationIssue>? SubmitErrorsFor(FieldIdentifier field)
    {
        var client = ClientErrorsShown(field)
            && _submitVerdictErrors.TryGetValue(field, out var revealed)
                ? revealed
                : null;

        var merged = MergeServer(client, _serverErrors.GetValueOrDefault(field));

        if (field.Equals(ModelLevelField) && GateActive)
        {
            merged ??= client is null ? [] : [.. client];
            merged.Add(GateIssue);
        }

        return merged ?? client;
    }

    /// <summary>One field's submit-advisory view: its client advisories where either reveal ledger holds the field and nothing holds them back, plus the server's advisories not already showing at the same severity.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The advisories the view shows, or <see langword="null"/> when there are none.</returns>
    private List<ValidationIssue>? SubmitAdvisoriesFor(FieldIdentifier field)
    {
        var client = ClientAdvisoriesShown(field)
            && _submitVerdictAdvisories.TryGetValue(field, out var revealed)
                ? revealed
                : null;

        return MergeServer(client, _serverAdvisories.GetValueOrDefault(field)) ?? client;
    }

    /// <summary>Appends the server's issues the client is not already showing at the same severity to a copy of the client's list.</summary>
    /// <param name="client">The client's issues for the field, never mutated; <see langword="null"/> when it has none.</param>
    /// <param name="server">The server's issues for the field; <see langword="null"/> when it has none.</param>
    /// <returns>The merged copy, or <see langword="null"/> when the server adds nothing.</returns>
    // A null return tells a caller with more to append that no copy has been taken yet; the
    // views hand the client's own list straight back when nothing merges.
    private static List<ValidationIssue>? MergeServer(
        List<ValidationIssue>? client,
        List<ValidationIssue>? server)
    {
        if (server is null)
        {
            return null;
        }

        List<ValidationIssue>? merged = null;
        foreach (var issue in server)
        {
            if (client is null || !client.Any(i => SameMessageAndSeverity(i, issue)))
            {
                merged ??= client is null ? [] : [.. client];
                merged.Add(issue);
            }
        }

        return merged;
    }

    /// <summary>Whether two issues carry the same message at the same severity, the test behind the views' server fold and the apply's duplicate fold.</summary>
    /// <param name="left">One issue.</param>
    /// <param name="right">The other.</param>
    /// <returns><see langword="true"/> when both match.</returns>
    // The severity half earns its place on the advisory side, where one list holds every
    // non-error severity and the same sentence can sit at two of them; in an error list it is
    // constant. The live-issue merge inside RebuildStore tests the message alone, for the reason
    // stated there.
    private static bool SameMessageAndSeverity(ValidationIssue left, ValidationIssue right) =>
        left.Message == right.Message && left.Severity == right.Severity;

    /// <summary>Every field the submit-error view has entries for, with its merged view: the gate while it shows, then revealed fields showing their client errors in report order, then the other server fields in apply order.</summary>
    /// <param name="gateShows"><see cref="GateActive"/>, read once by the caller.</param>
    /// <returns>The fields and their views; <see cref="GetVisibleIssues"/> and <see cref="RebuildStore"/> both walk this one enumeration.</returns>
    // The gate leads because a page with no reading order lists issues in this order, and a focus
    // move takes the first error listed. The gate shows only while no error listed here passes
    // the visible test: for each, an override hides it or nothing registers its field. A field
    // ahead of the gate would aim the move at such an error, usually on a field with no element
    // to take focus. Led by the gate, the move aims at the form, which is where a resolved
    // document order puts the gate too.
    private IEnumerable<(FieldIdentifier Field, List<ValidationIssue> Issues)> SubmitErrorEntries(bool gateShows)
    {
        if (gateShows)
        {
            yield return (ModelLevelField, new List<ValidationIssue> { GateIssue });
        }

        foreach (var field in _submitVerdictErrors.Keys)
        {
            if (ClientErrorsShown(field))
            {
                yield return (field, SubmitErrorsFor(field)!);
            }
        }

        foreach (var field in _serverErrors.Keys)
        {
            // A field the first loop already yielded had its server entries merged there.
            if (!(ClientErrorsShown(field) && _submitVerdictErrors.ContainsKey(field)))
            {
                yield return (field, SubmitErrorsFor(field)!);
            }
        }
    }

    /// <summary>Every field the submit-advisory view has entries for, with its merged view.</summary>
    /// <returns>The fields and their views, fields showing their client advisories first and the other server fields after.</returns>
    private IEnumerable<(FieldIdentifier Field, List<ValidationIssue> Issues)> SubmitAdvisoryEntries()
    {
        foreach (var field in _submitVerdictAdvisories.Keys)
        {
            if (ClientAdvisoriesShown(field))
            {
                yield return (field, SubmitAdvisoriesFor(field)!);
            }
        }

        foreach (var field in _serverAdvisories.Keys)
        {
            var clientShows = ClientAdvisoriesShown(field) && _submitVerdictAdvisories.ContainsKey(field);
            if (!clientShows)
            {
                yield return (field, SubmitAdvisoriesFor(field)!);
            }
        }
    }

    /// <summary>Sets the flag for each severity <paramref name="issues"/> carries, stopping once all three are set.</summary>
    /// <param name="issues">The issues to scan.</param>
    /// <param name="hasErrors">Set when an error is seen.</param>
    /// <param name="hasWarnings">Set when a warning is seen.</param>
    /// <param name="hasInfos">Set when an info is seen.</param>
    private static void ScanSeverities(
        List<ValidationIssue> issues, ref bool hasErrors, ref bool hasWarnings, ref bool hasInfos)
    {
        foreach (var issue in issues)
        {
            if (issue.Severity == ValidationSeverity.Error)
            {
                hasErrors = true;
            }
            else if (issue.Severity == ValidationSeverity.Warning)
            {
                hasWarnings = true;
            }
            else if (issue.Severity == ValidationSeverity.Info)
            {
                hasInfos = true;
            }

            if (hasErrors && hasWarnings && hasInfos)
            {
                return;
            }
        }
    }

    /// <summary>Adds every issue to <paramref name="result"/> and records each message as showing for the field.</summary>
    /// <param name="result">The list being built.</param>
    /// <param name="showing">The messages already showing for the field, which later channels are filtered against.</param>
    /// <param name="issues">The issues to add.</param>
    private static void AddShowing(
        List<ValidationIssue> result,
        HashSet<string> showing,
        List<ValidationIssue> issues)
    {
        foreach (var issue in issues)
        {
            result.Add(issue);
            showing.Add(issue.Message);
        }
    }

    /// <summary>Yields the issues whose message is not already showing for the field, recording each one it yields.</summary>
    /// <param name="issues">One channel's issues for the field.</param>
    /// <param name="showing">The messages already showing; it grows as issues pass, so a message repeated within one channel yields once.</param>
    /// <returns>The issues that add a message the field is not already showing.</returns>
    // The one shadow rule behind every merged issue read: a rule that fails in more than one
    // channel reads as one message, in the position the first channel to say it gave it.
    private static IEnumerable<ValidationIssue> ExceptShadowed(
        List<ValidationIssue> issues,
        HashSet<string> showing)
    {
        foreach (var issue in issues)
        {
            if (showing.Add(issue.Message))
            {
                yield return issue;
            }
        }
    }

    /// <summary>Records one message as showing for a field, when a shadow map is being kept.</summary>
    /// <param name="showing">The form-wide shadow map, or <see langword="null"/> when none is kept.</param>
    /// <param name="field">The field.</param>
    /// <param name="issue">The issue whose message is showing.</param>
    private static void RecordShowing(
        HashSet<(FieldIdentifier Field, string Message)>? showing,
        FieldIdentifier field,
        ValidationIssue issue) => showing?.Add((field, issue.Message));

    /// <summary>The field-keyed form of <see cref="ExceptShadowed(List{ValidationIssue}, HashSet{string})"/> for the whole-form read, where one set spans every field.</summary>
    /// <param name="issues">One channel's issues for the field.</param>
    /// <param name="field">The field the issues belong to.</param>
    /// <param name="showing">The form-wide shadow map; it grows as issues pass.</param>
    /// <returns>The issues that add a message the field is not already showing.</returns>
    private static IEnumerable<ValidationIssue> ExceptShadowed(
        List<ValidationIssue> issues,
        FieldIdentifier field,
        HashSet<(FieldIdentifier Field, string Message)> showing)
    {
        foreach (var issue in issues)
        {
            if (showing.Add((field, issue.Message)))
            {
                yield return issue;
            }
        }
    }

    /// <inheritdoc />
    /// <param name="field">The field.</param>
    /// <remarks>Raises <see cref="StateChanged"/> only on a first touch.</remarks>
    public void MarkTouched(FieldIdentifier field)
    {
        if (_touched.Add(field))
        {
            NotifyStateChanged();
        }
    }

    /// <inheritdoc />
    /// <param name="fields">The fields whose values the app changed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="fields"/> is <see langword="null"/>.</exception>
    // A disposed engine is tested for here, where MarkTouched leaves it to the publish: past this
    // line the call clears the modified flag on an EditContext that, under FormidableValidator,
    // belongs to the page and outlives the engine, and starts a check, which a disposed engine
    // refuses by throwing. The fields are copied into a set before anything is published. The
    // call publishes its removals and then goes on to read the fields again, for the window, the
    // check and the re-check it arms, so a StateChanged handler that rewrote the caller's array
    // inside that publish would otherwise change which fields those light. The set also makes a
    // field named twice one field. Nothing reads the fields once the call has returned. A call
    // that names none is no edit: the stamp stays, so a marked reply still lands.
    public void Forget(params FieldIdentifier[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (_disposed)
        {
            return;
        }

        HashSet<FieldIdentifier> named = [.. fields];
        if (named.Count == 0)
        {
            return;
        }

        FieldIdentifier[] distinct = [.. named];
        HandleEdit(distinct, forgotten: true);
    }

    /// <summary>The model-level identifier: the root model with an empty field name, which an issue with an empty path resolves to.</summary>
    internal FieldIdentifier ModelLevelField => new(_model, string.Empty);

    /// <summary>How many fields the last publish kept a view for, which bounds the work the next publish's diff does.</summary>
    internal int PublishedViewCount => _publishedViews.Count;

    /// <summary>Sets the order <see cref="GetVisibleIssues"/> lists by; an order equal to the one in force raises nothing, and <see langword="null"/> restores the engine's own order.</summary>
    /// <param name="order">Each rendered field's ordinal in document order, as the host resolved it, or <see langword="null"/>.</param>
    /// <remarks>
    /// A field absent from the map sorts after every mapped field. <see cref="FormidableForm{TModel}"/>
    /// offers the model-level field with the rest, and its element, the form itself, puts it
    /// first in document order. Only an order that differs raises <see cref="StateChanged"/>.
    /// </remarks>
    // A field absent from the map sorts last because an unrendered field cannot be scrolled to,
    // so where it lands does not matter.
    // Notifying on every resolve would put a render round behind every registration change, a
    // steady stream on a page whose registered set churns as it scrolls (a virtualized
    // collection), and one that can re-order a summary out from under a click. Staying quiet
    // about a change is not an option either: a resolve lands after the render that produced
    // the elements it measured, and a reorder that registers nothing (rows moved under @key)
    // raises no pass, no edit and no server apply for the new order to ride on. Gating on
    // difference also settles the sequence a host watching the DOM for those moves sets off: the
    // re-render a changed order provokes resolves once more, that answer matches, and the
    // sequence stops.
    internal void SetFieldOrder(IReadOnlyDictionary<FieldIdentifier, int>? order)
    {
        if (SameFieldOrder(_fieldOrder, order))
        {
            return;
        }

        _fieldOrder = order;
        NotifyStateChanged();
    }

    /// <summary>Whether two resolved orders sort visible issues identically; <see langword="null"/> is the engine's own order and differs from any map.</summary>
    /// <param name="current">The order in force.</param>
    /// <param name="replacement">The order offered.</param>
    /// <returns><see langword="true"/> when both are the same reference, or hold the same fields at the same ordinals.</returns>
    // Count first, then every ordinal: both maps hold one entry per rendered field, so this is a
    // handful of dictionary probes and cheaper by far than the render it decides against.
    private static bool SameFieldOrder(
        IReadOnlyDictionary<FieldIdentifier, int>? current,
        IReadOnlyDictionary<FieldIdentifier, int>? replacement)
    {
        if (ReferenceEquals(current, replacement))
        {
            return true;
        }

        if (current is null || replacement is null || current.Count != replacement.Count)
        {
            return false;
        }

        foreach (var (field, ordinal) in current)
        {
            if (!replacement.TryGetValue(field, out var candidate) || candidate != ordinal)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Tells the engine the rendered field set moved: departed fields the override does not keep leave the live channel, then released holds are settled, the stored verdicts and the presence map (<see cref="Requirements"/>) are dropped, and a refresh is armed.</summary>
    /// <remarks>
    /// Departed means registered once and no longer rendered, so a field nothing ever
    /// registered keeps its verdict, and a row held by keep-registered keeps its messages.
    /// An issue a departure causes shows only once a later pass computes it (by default the
    /// refresh this arms, which discloses nothing on a form never submitted). The gate alone
    /// republishes at once, whenever the move changes it. A model whose
    /// contents changed still owes a field-changed notification of its own.
    /// </remarks>
    // Nothing announces a row removed, a section collapsed or a branch swapped as a field change,
    // so this call is the engine's only word that the page its verdicts describe is not the page
    // on screen. The refresh is owed twice over: once for the submit channel's answer, and once
    // because the emptied verdict store leaves the valid class's vouch nothing of its own to
    // read. What that refresh drops is whatever the rules stop producing: a removed row's entry
    // goes because its rule no longer fires, not because the row left, and an entry for a field
    // a collapsed section hid survives because the rule still fails. That refresh replaces a
    // standing server reply only when a field departed (see SupersedesServerAnswer); a field
    // arriving leaves the reply in place.
    internal void OnRenderedFieldsChanged()
    {
        // A running submit's "checking" covers the fields its rules name on the model, and a row
        // added or removed, or an owner replaced, moves those as it moves the page. Read first, so
        // a rebuild below publishes it, and published on its own after them when neither does.
        var submitScopeMoved = RereadSubmitScope();

        // Departure ends engagement, with one exception (KeptByOverride): under
        // EngagedAndVisible, a departed field stays engaged while its live view shows an issue
        // whose path still resolves to it. Off the page that view holds only the issues
        // DisclosureOverride answers true for, so a message the override asked to show outlasts
        // the field leaving, through the re-check this arms and the field's return. The path test
        // is what drops a row deleted on screen at once: its issue's path now names the row that
        // moved into its place, or no row. It reads the paths the last live check filed, so a
        // kept row whose list shifted ahead of it before a check re-filed its verdict (an open
        // LiveDebounce window, a rule that awaits, a list edit with no notification) goes too,
        // and a row deleted while off the page stays until a live check answers it empty, a
        // later change finds its path naming another row (or none), or a Forget call names it.
        // The answer is taken again at every field-set change, so a kept field whose view stops
        // showing such an issue leaves at the next one, and a held field, whose view shows nothing,
        // is never kept. Nothing else re-decides disclosure here: on the live channel, engagement
        // decides which fields answer at all, the view's own filters (the opt-in policy and the
        // submit hold) sit in LiveViewOf, and pruning per issue, over a set keyed by field, would
        // suppress live issues the engine otherwise reports. A field that never rendered can be
        // engaged too, since a consumer may notify a change for one, and it is precisely the field
        // this must not drop: it never arrived, so it cannot have left, and every surface the
        // default discloses it on (the store a native ValidationMessage reads above all) is one it
        // reaches without a registration of its own.
        //
        // Collected first: removing from the set while enumerating it throws, and in the common
        // case (a page whose churn is rows arriving, or a virtualized one whose rows stay
        // registered) nothing leaves and there is no list to allocate. The filed live verdict
        // goes with the engagement — the view would hide it anyway, and an unreadable entry is
        // only a leak — and a republish is owed exactly when one was dropped: the store carried
        // that verdict's errors, and dropping one without the other leaves an engine read and an
        // EditContext read disagreeing, the store still offering a message whose field has no
        // element left to focus. A departure that had no verdict filed changed nothing any
        // surface shows, so it publishes nothing — the shape MarkTouched already notifies with,
        // and what keeps a churning page from paying a render round per registration change.
        List<FieldIdentifier>? departed = null;
        foreach (var field in _engagedFields)
        {
            if (HasDeparted(field))
            {
                (departed ??= []).Add(field);
            }
        }

        if (departed is not null && KeptByOverride(departed) is { Count: > 0 } kept)
        {
            departed.RemoveAll(kept.Contains);
        }

        var dropped = false;
        if (departed is not null)
        {
            foreach (var field in departed)
            {
                dropped |= LeaveLiveChannel(field).HadVerdict;
            }

            if (dropped)
            {
                RebuildStore();
            }
        }

        // After the prune, never before it. A holding registration that ended left its hold
        // standing, so its field could not show what it held while this call was still to decide
        // whether the field left. A field that left while held was never kept, so it has just
        // lost its engagement and its verdict, and ending its hold shows nothing; a field still on
        // the page shows its message from here on, through OnHeldStateChanged's patch of its store
        // entries.
        Registry.SettleReleasedHolds();

        // Under the opt-in live-disclosure policy the registered field set is one of the live
        // view's own inputs — a field REGISTERING can disclose a live verdict the store was not
        // projecting, exactly as a departure can retract one — so a field-set change with filed
        // verdicts standing owes a republish in that mode. The gate reads the registered field
        // set too, under either policy. While the visibility of a revealed field, or of a field a
        // standing server error names, decides it (GateTurnsOnVisibility), such a field returning
        // takes the gate down, and leaving again brings it back. Both are republished here, from
        // the sources as they stand, so neither runs a rule, and neither waits for the refresh
        // this arms below. No other move is republished for them: one that leaves GateActive
        // matching the store's gate (_storeShowsGate) changes nothing they put in the store
        // (GateTurnsOnVisibility says why). Otherwise the default policy consults registration
        // only through the submit hold, whose flips reach the engine through the registry's
        // HeldStateChanged (see OnHeldStateChanged): a hold starting or changing as it happens,
        // whatever rendered the change, and a hold an ended registration left at the settle
        // above. The gate's live clause reads registration too: a field that starts registering
        // while it carries a live error takes a standing gate down, which no republish above
        // covers, so a store still carrying a gate the predicate has dropped is republished here
        // as well. The other way round needs no test of its own: on a move, a gate comes back
        // through the live clause only when a registered field carrying a live error leaves.
        // The departure prune above drops that verdict and rebuilds, or, for a field it keeps,
        // the EngagedAndVisible clause below rebuilds, since a field is kept only under that
        // policy and only while a verdict stands. A move that changes no gate costs the default
        // nothing here beyond the departure-only republish above, one more bool test, and a
        // GateActive read while GateTurnsOnVisibility holds or the store carries a gate.
        // The two gate tests fold into one comparison, asked while either can hold (a move that
        // can turn the gate on or off through visibility, or a store that carries a gate), so the
        // predicate is read once.
        var republished = dropped;
        if (!dropped
            && (((GateTurnsOnVisibility || _storeShowsGate) && GateActive != _storeShowsGate)
                || (_liveVerdicts.Count > 0 && _options.LiveDisclosure == LiveIssueDisclosure.EngagedAndVisible)))
        {
            RebuildStore();
            republished = true;
        }

        // The submit's scope read again at the top, published here when neither rebuild carried
        // it. It moves only a pass's own state, so it notifies without rebuilding, as a pass's
        // begin does: the publish names each rendered field whose "checking" moved, and the
        // EditContext's notification re-renders a native input, whose pending class reads it too.
        if (submitScopeMoved && !republished)
        {
            NotifyStateChanged();
            EditContext.NotifyValidationStateChanged();
        }

        // One step earlier: a field an open live-debounce window has only accumulated is not yet
        // pending any pass's verdict, only the window's own fire. Left in, that fire would hand
        // it to RunLivePassAsync for a field the window opened for that no longer has anywhere
        // to answer — the pass's own engaged intersect would drop the verdict, but the pass
        // would still have run for nothing. LeftAndNotEngaged says which fields go: a departed
        // field the engagement prune above took out, and one Forget took out once it has left;
        // one that prune kept engaged (KeptByOverride) keeps its entry. One delegate serves the
        // three prunes of this call.
        Predicate<FieldIdentifier> leftAndNotEngaged = LeftAndNotEngaged;
        _pendingDebouncedLiveFields.RemoveWhere(leftAndNotEngaged);

        // The record of what a running submit or load displaced takes the same prune, for the
        // same fields. Pruned here rather than left to that pass's end (GiveBack), so a field
        // that leaves and returns while the record is open is dropped as one that stays away is.
        // A field that left before the record opened is out of this prune's reach, and GiveBack
        // says what becomes of it.
        if (_displaced is { } displaced)
        {
            displaced.LiveFields.RemoveWhere(leftAndNotEngaged);
            displaced.StoodDownFields.RemoveWhere(leftAndNotEngaged);
        }

        // The verdict store empties whole, and the generation moves with it. The edit counter
        // cannot see this particular change — it counts field changes, and a change to which
        // fields are on the page changes which issues may be disclosed, and possibly the model
        // behind them, without a notification ever arriving — so being dropped outright is the
        // only thing that stops the next pass reusing verdicts computed against the page as it
        // stood before the move. The generation bump extends the same argument to a pass already
        // in flight: its verdict apply checks the generation it captured at begin and declines
        // to write, so the clear cannot be undone by work that predates it.
        //
        // The departure count moves beside it, once for a reconcile that finds any field gone,
        // however many. The candidates are every field whose registration ended since the last
        // reconcile, engaged or not: a row the visitor never typed in is still a row the model
        // lost. Each is tested as HasDeparted tests the engaged set above, against the registry as
        // it stands now, so a field that left and registered again within one reconcile has not
        // left. Taken here, beside the clear, so a throw earlier in this call leaves them for the
        // next reconcile, which the reconciler runs again because it records no version for this
        // one.
        foreach (var field in Registry.TakeLeftFields())
        {
            if (HasDeparted(field))
            {
                _departures++;
                break;
            }
        }

        _verdictStore.Clear();
        // The emptied store answers for nothing, so the coverage read re-derives — or, while the
        // edit stamp says the model it described still stands, holds the answer it last gave.
        _submitCoverage.MoveVersion();

        // The presence demands are keyed by fields resolved against the model graph, and a move
        // in what the page renders is the one signal the engine has that the graph behind it may
        // have moved too — the same argument the store clear above rests on, since the edit
        // counter cannot see either. Dropping it is all that happens here: the next ask rebuilds
        // it — a walk of the declared rules, not a pass — against the graph that ask finds. Which
        // is not the same as making every ASK current: a component holds the identifier it
        // resolved at bind, so re-filing a nested member under a replaced owner is what strands
        // one (see Requirements).
        _requirements = null;

        // Unconditional, because what is owed here is owed by a form at any point in its life.
        // The submit channel needs reconciling only once it has disclosed something, but the
        // coverage the Valid class rests on was just emptied on every form alike, and this is
        // the pass that refills it. Before a submit it is the quietest pass the engine runs: no
        // ledger admits its findings, and the only fields flagged pending for it are those an
        // open debounce window holds, whose check it is answering. Answering is all it does.
        ScheduleRefresh();
    }

    /// <summary>Rewrites one field's store entries when a field still on the page starts or stops being held while its filed live verdict carries an issue, and asks for the render batch's one notification.</summary>
    /// <param name="field">The field whose held state flipped.</param>
    // The registry raises this synchronously: from inside the render batch that changed a
    // registration (a component mounting, a kept one leaving over a retention that holds, or one
    // re-rendering with a new WaitForSubmit), or from the reconcile's SettleReleasedHolds, which
    // ends the hold a holding registration left standing as it ended. The engine's own reads
    // already follow, since LiveViewOf asks the registry at every read; what a flip leaves stale
    // is the store a native ValidationMessage renders from, and every kit surface that
    // re-renders only on StateChanged. A change of hold moves neither the registry's version nor
    // its Changed, and a mount's flip is answered here apart from any rendered-field-set
    // reconcile, so a component a nested render mounts is covered under either root. After the
    // first answered submit or server apply no hold applies.
    //
    // Before then, a flip moves the flipped field's own live view and nothing else (LiveViewOf is
    // the engine's one read of the hold), and that view can show something only while the field
    // is engaged and its filed verdict carries an issue. A field with nothing filed, or whose
    // rules passed, reads the same held or not, so its flip publishes nothing, and a page that
    // mounts or re-renders waiting fields in bulk pays nothing for fields like that. Any severity
    // counts, because the kit surfaces that StateChanged re-renders show a warning or an info,
    // though the store never carries one.
    //
    // The field's store entries are rewritten here, at once, so a component rendering later in
    // the same batch (a native ValidationMessage in a mounting row) reads them. The two
    // notifications go out once per batch, from a post past it: a batch that flips many fields
    // pays one render round, a surface that rendered earlier in the batch (a summary above the
    // mounting rows) catches up in that round, and no consumer event handler runs inside the
    // registry. The rewrite itself can run one consumer delegate: for a field that stops being
    // held, under EngagedAndVisible, LiveViewOf asks DisclosureOverride per issue. A throw there
    // leaves this method with the field's entries cleared and its notification not asked for;
    // the registry takes back a registration whose arrival threw, keeps the new hold of a change
    // of hold that threw (its component already holds the handle), and settles every other field
    // before it passes a settle's throw on.
    //
    // No flip reaches this method for a field that has left the page while it is still engaged,
    // so nothing here tests for a departure. A flip at once always concerns a registered field:
    // a registration arriving, a kept one ending (its retention keeps the field registered), or
    // a change of hold, which needs a registration standing. A flip at the settle comes after the
    // reconcile's departure prune has taken every departed field that was held out of the
    // engaged set (a held field shows nothing, so the override never keeps one), and the
    // engaged test below then answers for it.
    private void OnHeldStateChanged(FieldIdentifier field)
    {
        if (_disposed || HasSubmitted)
        {
            return;
        }

        if (_engagedFields.Contains(field)
            && _liveVerdicts.TryGetValue(field, out var filed)
            && filed.Count > 0)
        {
            PatchStoreFor(field);
            _heldStatePublish.Request();
        }
    }

    /// <summary>Takes what a handler throws in work no caller waits on (the posted hold notification, and the checks and timer fires the engine starts unawaited); handed in by the root that built the engine.</summary>
    // Set by the internal constructor, which both roots reach through FormidableEngineFactory,
    // and in place before the constructor starts its first validity check. Each root hands the
    // throw to the ErrorBoundary above it as RenderedFieldSetReconciler.RunPosted hands a posted
    // reconcile's. The public constructor sets none: the hold notification's throw goes to the
    // context the notification was posted to, and a check's or a fire's stays on its task,
    // unobserved.
    internal Action<Exception>? PostedFault { get; }

    /// <summary>Hands the fault of a task the engine started without awaiting it to <see cref="PostedFault"/>, once the call that started the task has returned; with no route set, leaves the fault unobserved.</summary>
    /// <param name="task">A check, or a timer's dispatched fire, that no caller awaits.</param>
    // A task can fault before its first real await, inside the engine call that started it, and
    // a boundary that takes the throw at once removes the form and disposes this engine while
    // that call goes on to start more work. So the continuation runs where the task faulted, to
    // read the context current there, and PostFault posts the hand-off past the call stack, as
    // BatchPost posts the hold notification.
    //
    // With no route (an engine built through the public constructor) the fault is left unread,
    // so it reaches TaskScheduler.UnobservedTaskException as a discarded task's fault does.
    // Cancellation is how the engine stands work down (a newer pass, disposal), not a fault to
    // show, so neither a cancelled task nor an OperationCanceledException is handed on.
    private void ObserveBackground(Task task)
    {
        if (task.IsCompletedSuccessfully)
        {
            return;
        }

        _ = task.ContinueWith(
            static (faulted, state) => ((FormidableEngine<TModel>)state!).PostFault(faulted),
            this,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>Posts a faulted task's exception to <see cref="PostedFault"/> past the current call stack, unless no route is set or the exception is a cancellation.</summary>
    /// <param name="faulted">The task, already faulted.</param>
    // Posted to the SynchronizationContext current where the task faulted, where there is one
    // (the renderer's, on its dispatcher), so the hand-off runs once the work on the dispatcher has
    // returned. Where there is none, a work item on the thread pool runs behind the call stack in
    // the same way. That is the usual branch on every host, not only on WebAssembly, which
    // installs no context: a check whose rule awaited resumes on a pool thread, so on Blazor
    // Server any async rule's check faults there. Both roots' routes dispatch to the renderer
    // before they read anything of the root. A throw from the route itself reaches the context's
    // own handler, or stays unobserved on the work item's task, as a throw from BatchPost's
    // callback does.
    private void PostFault(Task faulted)
    {
        if (PostedFault is not { } postedFault)
        {
            return;
        }

        var aggregate = faulted.Exception!;
        var exception = aggregate.InnerExceptions is [var single] ? single : aggregate;
        if (exception is OperationCanceledException)
        {
            return;
        }

        var context = SynchronizationContext.Current;
        if (context is null)
        {
            _ = Task.Run(() => postedFault(exception));
            return;
        }

        context.Post(
            static state =>
            {
                var (route, thrown) = ((Action<Exception>, Exception))state!;
                route(thrown);
            },
            (postedFault, exception));
    }

    /// <summary>Runs the posted hold notification, handing a throw to <see cref="PostedFault"/> where a root set one.</summary>
    private void RunHeldStatePublish()
    {
        try
        {
            PublishHeldStateChanges();
        }
        catch (Exception exception) when (PostedFault is { } postedFault)
        {
            postedFault(exception);
        }
    }

    /// <summary>Raises the edit context's and the engine's notifications for the hold flips a render batch made, once for the batch; nothing once the engine is disposed.</summary>
    private void PublishHeldStateChanges()
    {
        if (_disposed)
        {
            return;
        }

        EditContext.NotifyValidationStateChanged();
        NotifyStateChanged();
    }

    /// <summary>Whether the change or forget being handled arms or starts a re-answer of the submit rules before its handler returns: a submit-profile live pass, now or behind a window that closes; the refresh after a submit; or the validity check.</summary>
    /// <returns><see langword="true"/> when one of <see cref="HandleCommittedChange"/>'s branches will leave something <see cref="ReAnswerOnItsWay"/> counts; <see langword="false"/> under a narrowed live profile with nothing else armed, a wait that never passes, or a window that never closes with tracking off and no submit yet.</returns>
    // The same conditions the branches test, read before any of them runs, so the promise can
    // never outrun the arm: a narrowed live profile is no re-answer of the submit rules, a wait
    // that never passes arms nothing the vouch counts, and the validity branch's own guards apply.
    private bool ChangeArmsReAnswer()
    {
        var liveAnswersSubmit = LiveRunsSubmitProfile;
        var refreshFires = UsableWait(_options.RefreshDebounce) is not null;

        if (liveAnswersSubmit
            && (_options.LiveDebounce is not { } window || UsableWait(window) is not null))
        {
            return true;
        }

        if (HasSubmitted || SubmitInFlight)
        {
            return refreshFires;
        }

        return _options.TrackFormValidity
            && _options.LiveDebounce is { } neverClosing
            && UsableWait(neverClosing) is null
            && !RefreshArmedByEdit
            && refreshFires;
    }

    private void HandleFieldChanged(object? sender, FieldChangedEventArgs e) =>
        HandleEdit([e.FieldIdentifier], forgotten: false);

    /// <summary>Counts one edit of <paramref name="fields"/> and runs what follows it under the promise that a re-answer is on its way: the one field a notification names, or every field one <see cref="Forget"/> call names.</summary>
    /// <param name="fields">The fields whose values changed; never empty.</param>
    /// <param name="forgotten">Whether the app changed the values in code and asked for the fields to be forgotten, where a notification reports a committed change.</param>
    private void HandleEdit(ReadOnlySpan<FieldIdentifier> fields, bool forgotten)
    {
        // First, before anything here can start a pass: a pass reads this counter as it begins
        // and stamps every verdict it writes with what it read, and a later pass reuses a
        // verdict only while the two stamps agree. Bumping it after a pass had already started
        // would let that pass's verdicts claim to answer for an edit they never saw. Each field
        // joins the edited-past-hold record in the same breath: if the held coverage answer is
        // served across this edit, these are the fields it must not vouch for. The counter moves
        // once however many fields the edit names, so a forget of several is one edit.
        _editStamp++;
        foreach (var field in fields)
        {
            _submitCoverage.NoteEdit(field);
        }

        // Decided before the first publish (a committed change's touch, a forget's removals),
        // from the conditions HandleCommittedChange's branches arm on (see
        // _reAnswerArmsBeforeReturn). A nested change (a StateChanged handler that commits one)
        // keeps an outer promise through its own run.
        var outerPromise = _reAnswerArmsBeforeReturn;
        _reAnswerArmsBeforeReturn = outerPromise || ChangeArmsReAnswer();
        try
        {
            if (forgotten)
            {
                // A forget is an edit in every way but this one: where a committed change touches
                // and engages its field, the fields the app changed in code are taken out of each
                // record that shows something for a field (ForgetAnswers lists them). Everything
                // after it runs for them as for a committed field, so they scope the checking
                // indicator of the check this starts, and that check's verdict skips them because
                // they are no longer engaged.
                ForgetAnswers(fields);
            }
            else
            {
                foreach (var field in fields)
                {
                    MarkTouched(field);

                    // A notification is a committed change, and a committed change engages the
                    // field: from here on every live pass answers it — its issue can clear, or
                    // appear, because of an edit elsewhere — until it leaves the rendered page or
                    // the page forgets it. Deliberately not folded into MarkTouched: touched is CSS
                    // disclosure a component may grant on a bare blur, while engagement is the
                    // engine's record of the fields the live channel answers for. A committed
                    // change is one way in — including one that empties the field, which is the
                    // whole of how a cleared box starts speaking; DiscloseLoadedValuesAsync is the
                    // other, for values a page loaded rather than the visitor typed.
                    _engagedFields.Add(field);
                }
            }

            HandleCommittedChange(fields);
        }
        finally
        {
            _reAnswerArmsBeforeReturn = outerPromise;
        }
    }

    /// <summary>Takes <paramref name="field"/> out of the live channel: its engagement, and with it the live verdict filed for it.</summary>
    /// <param name="field">The field.</param>
    /// <returns>Whether the field was engaged, and whether a verdict was filed for it; a dropped verdict owes a republish, since the store carried its errors.</returns>
    // The one removal a departure and a forget share. The verdict goes with the engagement
    // because the live view reads it only through the engaged set: left behind it would be
    // unreadable, and then show again, stale, the moment a commit engaged the field once more.
    private (bool WasEngaged, bool HadVerdict) LeaveLiveChannel(FieldIdentifier field) =>
        (_engagedFields.Remove(field), _liveVerdicts.Remove(field));

    /// <summary>Makes each of <paramref name="fields"/> a field nobody has answered: not touched, engaged or modified, with no live verdict, no reveal, no stored submit answer, no server issue and no hold-back. Publishes once when that removed anything or moved the gate.</summary>
    /// <param name="fields">The fields one <see cref="Forget"/> call names.</param>
    // A field nothing held leaves every view as it was, so a call that names only such fields
    // publishes nothing here unless it takes a gate down (last paragraph), as a departure with no
    // verdict filed publishes nothing; the checks the call goes on to start publish as an edit's
    // do. The store is rebuilt for any removal, not only a dropped verdict: the rebuild raises the
    // EditContext's notification too, which is what redraws a native input whose modified class has
    // just gone. The modified flag is Blazor's, read before it is cleared so the publish is owed
    // only where it was set; other validators' messages for the field, and Blazor's own pending
    // flag, are not the engine's and stay.
    //
    // Out of both reveal ledgers, the field shows nothing of the stored submit answer until a later
    // submit or server apply reveals it again. The server store and the held-back set say at their
    // declarations what losing the field means for each, and NoteForgotten says why the registry is
    // told. The stored submit answer loses the field's entries, errors and advisories: no view
    // shows them once the field is out of the ledgers, but GateActive counts a stored error whoever
    // shows it, and one kept here would speak for the value the page has just replaced. The next
    // check under the submit profile, by default the one this call starts, files what the rules say
    // of the value the field holds. The stamp that dates the answer stays, because the rest of the
    // answer is as old as it was.
    //
    // The gate latch stays as it was: a forget neither arms nor disarms it. GateActive is read
    // again after the removals, and the store is rebuilt when its answer differs from the gate the
    // store carries. So a gate that stood only for an error on the field, the server's or the
    // stored answer's, goes in the call's publish. A gate an earlier blocked submit or reply armed
    // can come up afterwards: once a check has filed an error for the field in the stored answer,
    // no revealed field and no live view shows that error.
    private void ForgetAnswers(ReadOnlySpan<FieldIdentifier> fields)
    {
        var removed = false;
        foreach (var field in fields)
        {
            removed |= _touched.Remove(field);
            var (wasEngaged, hadVerdict) = LeaveLiveChannel(field);
            removed |= wasEngaged | hadVerdict;
            removed |= EditContext.IsModified(field);
            EditContext.MarkAsUnmodified(field);

            removed |= _revealedErrorFields.Remove(field);
            removed |= _revealedAdvisoryFields.Remove(field);
            removed |= _serverErrors.Remove(field);
            removed |= _serverAdvisories.Remove(field);
            removed |= _heldBackFields.Remove(field);
            Registry.NoteForgotten(field);
            _submitVerdictErrors.Remove(field);
            _submitVerdictAdvisories.Remove(field);
        }

        if (removed || GateActive != _storeShowsGate)
        {
            RebuildStore();
        }
    }

    /// <summary>Starts or arms once what answers an edit of <paramref name="fields"/>, committed or forgotten: the live pass or window, the refresh after a submit, or the validity check.</summary>
    /// <param name="fields">The fields the edit names.</param>
    private void HandleCommittedChange(ReadOnlySpan<FieldIdentifier> fields)
    {
        if (_options.LiveDebounce is { } debounce)
        {
            foreach (var field in fields)
            {
                _pendingDebouncedLiveFields.Add(field);
            }

            ScheduleLiveDebounce(debounce);
        }
        else
        {
            // Read before the live check starts, as that check reads it as it begins. One that
            // runs the submit profile answers IsFormValid as it lands, and a probe beside it would
            // run an async rule a second time, since neither could reuse what the other was still
            // computing. So the probe starts only beside a narrowed one.
            var liveAnswersSubmit = LiveRunsSubmitProfile;
            ObserveBackground(RunLivePassAsync(fields.ToArray()));

            if (_options.TrackFormValidity && !liveAnswersSubmit)
            {
                ObserveBackground(ProbeFormValidityAsync());
            }
        }

        if (HasSubmitted || SubmitInFlight)
        {
            // Armed at plain RefreshDebounce, whatever the live window's own width: verdict
            // reuse is keyed by rule and stamp rather than by which pass ran first, so a refresh
            // landing ahead of a still-open live window simply does the work and leaves that
            // window's pass nothing to execute — the same total cost in the other order.
            foreach (var field in fields)
            {
                _pendingRefreshFields.Add(field);
            }

            // The refresh this change arms answers IsFormValid for the whole model, so a validity
            // check armed or waiting beside it is dropped here, at the arm, as ArmDeferredFires
            // drops one. Left to its fire, the check stands down only while this refresh has still
            // to begin. Due with the refresh, it could fire once the refresh had begun and emptied
            // the list that test reads, then run an async rule the refresh was still computing.
            // Decided before the arm, because a zero wait can start the refresh inside it.
            if (_validityCheckArmed && RefreshArmedByEdit)
            {
                StandDownValidityCheck();
            }

            ScheduleRefresh();
        }
        else if (_options.TrackFormValidity
                 && _options.LiveDebounce is { } window
                 && UsableWait(window) is null
                 && !RefreshArmedByEdit)
        {
            // A window that never closes never fires, so before a submit or server reply nothing
            // this change starts would move IsFormValid or put the vouch back; the validity check
            // answers for it. A refresh an edit armed answers both for the whole model, and a
            // check beside it would run an async rule a second time,
            // since neither could reuse what the other was still computing: due with the refresh
            // or after it, its fire could follow the refresh's begin, when no refresh is armed
            // for it to stand down for. So the branch above drops a check armed or waiting,
            // whatever armed it, and this one arms none while such a refresh has still to begin.
            // Here that happens only after a first submit that ended unanswered, when an edit
            // made during it armed the refresh; the refresh begins after this change and answers
            // it. A refresh already running began before this change, so the check is armed for
            // it. Under a null or finite window the live check answers IsFormValid, or the probe
            // beside a narrowed one does.
            ScheduleValidityCheck();
        }
    }

    /// <summary>Whether the pass in flight is a live pass, which a refresh fire stands down for.</summary>
    private bool LiveInFlight => _currentPass?.Kind == PassKind.Live;

    /// <summary>Whether the pass in flight is a submit, which every live pass, the refresh fire and the probe stand down for.</summary>
    // The load never reads it: a caller starts and awaits a load as it does a submit, so two of
    // them overlapping resolve the way two submits do, the later one taking the descriptor.
    private bool SubmitInFlight => _currentPass?.Kind == PassKind.Submit;

    /// <summary>Whether the pass in flight is a refresh, which only a debounced live fire stands down for; an immediate live pass supersedes it instead.</summary>
    // Read only by RunDebouncedLivePassAsync. An immediate live pass may supersede a refresh
    // because of what re-arms it: after a submit the same edit re-arms it through
    // ScheduleRefresh, and before a submit the refresh belonged to a field-set change that
    // nothing re-arms, so the submit-selected coverage waits for whatever next answers that
    // profile (the live pass itself where LiveProfile resolves to the submit profile, the probe
    // under TrackFormValidity, else a submit, a load or the next field-set change). A live check
    // given back after a submit or load ends has no edit of its own to re-arm the refresh, and
    // never meets one: a refresh fire between that end and the give-back waits for it
    // (_giveBacksPending), and a fire after the give-back waits for the live check. A debounced
    // fire must defer: the edit that opened its window already happened, so nothing would re-arm
    // a refresh it cancelled, and the refresh's verdict would go stale for good.
    private bool RefreshInFlight => _currentPass?.Kind == PassKind.Refresh;

    /// <summary>Whether the pass in flight is the load <see cref="DiscloseLoadedValuesAsync"/> runs, which every live pass, the refresh fire and the probe stand down for.</summary>
    // On the grounds a submit is stood down for: the load is awaited by its caller, and its
    // verdict decides disclosure rather than refreshing it, so a pass that superseded it would
    // leave the loaded values neither vouched for nor spoken about.
    private bool LoadInFlight => _currentPass?.Kind == PassKind.Load;

    /// <summary>How many submit checks have begun on this engine; <see cref="FormidableForm{TModel}"/> reads it on each side of starting a submit to tell whether that submit's check began.</summary>
    // Counted at the begin, on the caller's context, so a submit that throws before its check
    // begins (a model whose Normalize throws, say) leaves it where it was.
    internal int SubmitChecksBegun { get; private set; }

    /// <summary>Records the new pass as current under a moved version, which supersedes any pass in flight, and hands back the previous pass's token source for the caller to cancel; a submit or load first records the check it cancels.</summary>
    /// <param name="kind">The new pass's kind.</param>
    /// <param name="profile">The profile the new pass runs, as its caller resolved it.</param>
    /// <param name="external">The caller's token, linked into the pass's own; <see cref="CancellationToken.None"/> for a live or refresh pass.</param>
    /// <param name="previous">The token source of the pass recorded before this one, or <see langword="null"/> before the first; the caller cancels and disposes it.</param>
    /// <returns>The new pass's descriptor.</returns>
    /// <exception cref="ObjectDisposedException">The engine is disposed.</exception>
    // Cancelling is left to RunPassAsync, inside the try whose finally ends this pass, because
    // Cancel can throw after this pass is recorded (see the cancel there).
    private PassScope BeginPass(PassKind kind, ValidationProfile profile, CancellationToken external, out CancellationTokenSource? previous)
    {
        // A disposed engine starts no pass. Past this test a call would put a live token source
        // where Dispose left a disposed one, so it, or the call after it, would run a whole pass.
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (kind == PassKind.Submit)
        {
            SubmitChecksBegun++;
        }

        if (kind is PassKind.Submit or PassKind.Load)
        {
            RecordDisplaced(kind);
        }

        previous = _passCts;
        _passCts = CancellationTokenSource.CreateLinkedTokenSource(external);
        _version++;
        var pass = new PassScope(kind, _version, _passCts.Token, _timeProvider.GetTimestamp(), _editStamp, profile);
        _currentPass = pass;
        return pass;
    }

    /// <summary>Opens the record of what the beginning submit or load displaces, or takes over the one a submit or load it supersedes kept, and adds the re-check or live check in flight with the fields it was answering.</summary>
    /// <param name="kind">The beginning pass's kind, a submit or a load; a load marks the record as holding a change no edit made.</param>
    // Only a re-check or a live check is recorded: a submit or load in flight already keeps this
    // record, and the probe is not a pass, so nothing cancels it. A re-check is recorded even with
    // an empty scope (a field-set change armed it), since restarting it is what is owed; its fields
    // and the live check's are kept for the check that answers them in its place.
    private void RecordDisplaced(PassKind kind)
    {
        var displaced = _displaced ??= new DisplacedChecks { OpenedAtEditStamp = _editStamp };
        if (kind == PassKind.Load)
        {
            displaced.LoadBegan = true;
        }

        switch (_currentPass?.Kind)
        {
            case PassKind.Refresh:
                (displaced.RecheckFields ??= []).UnionWith(_currentPassScope ?? []);
                break;

            case PassKind.Live when _currentPassScope is { } scope:
                displaced.LiveFields.UnionWith(scope);
                break;
        }

        // A live check cancelled here lands nothing, so its record must not count it as on its way
        // to answering IsFormValid: the beginning pass answers in its place, or gives it back, and
        // an end without an answer owes IsFormValid a check for it (GiveBack).
        if (_currentPass is { Kind: PassKind.Live } live && live.EditStamp == _lastSubmitLiveEditStamp)
        {
            _lastSubmitLiveEditStamp = -1;
            displaced.LiveAnswerCancelled = true;
        }
    }

    /// <summary>Passes a cancelled live check's or re-check's fields to a beginning live check or re-check that answers them in its place, and hands a re-check's fields to <see cref="HoldForNextRefresh"/> when a narrowed live check cancels it.</summary>
    /// <param name="cancelledKind">The kind of the pass the beginning one cancelled.</param>
    /// <param name="fields">That pass's pending scope.</param>
    /// <param name="kind">The beginning pass's kind.</param>
    /// <param name="profile">The profile the beginning pass runs.</param>
    /// <returns>The fields the beginning pass lights beside its own, or <see langword="null"/> when it lights none of them.</returns>
    // A stored answer stays fresh only while no edit is made anywhere on the form, so the check
    // that cancels another runs the cancelled one's rules again, and the cancelled fields' answer
    // comes from the next check to run those rules. A live check answers every engaged field, so
    // a newer one answers an older one's fields, and one that runs the submit profile answers a
    // re-check's as well. A newer re-check answers an older one's. A narrowed live check leaves
    // part of the submit profile unanswered, so a re-check's fields wait for the next answer under
    // that profile (HoldForNextRefresh). A submit or a load keeps what it cancels in its record
    // instead (RecordDisplaced). Only a pass still running is cancelled, so a pass that has landed
    // hands no field on. A later check lights such a field only for a reason of its own, such as
    // an edit within a re-check's window.
    private HashSet<FieldIdentifier>? CarryCancelledFields(
        PassKind cancelledKind, HashSet<FieldIdentifier> fields, PassKind kind, ValidationProfile profile)
    {
        switch ((cancelledKind, kind))
        {
            case (PassKind.Live, PassKind.Live):
            case (PassKind.Refresh, PassKind.Refresh):
            case (PassKind.Refresh, PassKind.Live) when ReferenceEquals(profile, _options.SubmitProfile):
                return fields;

            case (PassKind.Refresh, PassKind.Live):
                HoldForNextRefresh(fields);
                return null;

            default:
                return null;
        }
    }

    /// <summary>Holds a cancelled re-check's fields for the next re-check, or a live check that runs the submit profile, to light, once a submit or a server reply has answered.</summary>
    /// <param name="fields">The cancelled re-check's pending scope.</param>
    // Before that, every field a re-check lights has a live check of its own: a field an open
    // LiveDebounce window holds has the window's, and a field edited while a submit ran has the
    // one that follows once that submit ends unanswered (see RunRefreshPassAsync and GiveBack). A
    // field held for a later re-check would be lit after that check had answered it.
    private void HoldForNextRefresh(IEnumerable<FieldIdentifier> fields)
    {
        if (HasSubmitted)
        {
            _returnedRefreshFields.UnionWith(fields);
        }
    }

    /// <summary>Retires the current pass: clears <see cref="IsValidating"/>, its scope and the descriptor together, and moves the coverage version.</summary>
    /// <remarks>
    /// The caller establishes that the pass is still current: the verdict dispatch through its
    /// own version guard, <see cref="EndPassWithoutLandingAsync"/> through the one
    /// <see cref="PublishPassStateAsync"/> applies.
    /// </remarks>
    // The three clear together so nothing that runs afterwards can read a pass that has ended.
    // The coverage version moves whatever the outcome: a landing can have written verdicts the
    // coverage read derives from, live passes included, and a pass that ends without landing is
    // no longer the re-answer a held vouch was served on the promise of. Either way the next
    // coverage read must re-decide rather than stand on a cache that predates the end.
    private void EndPass()
    {
        IsValidating = false;
        _validatingScope = null;
        _scopedSubmitVersion = null;
        _currentPass = null;
        _currentPassScope = null;
        _submitCoverage.MoveVersion();
    }

    /// <summary>Publishes that <paramref name="pass"/> began: sets <see cref="IsValidating"/>, narrows the checking indicator to <paramref name="fields"/>, and for a submit records which submit that scope belongs to.</summary>
    /// <param name="pass">The pass, which must still be current for the write to land.</param>
    /// <param name="fields">The pending scope: a live pass's triggering fields, a refresh's fields edited within its window and those a debounce window still holds, each with the fields of a cancelled check the pass answers in its place; an empty set for a load; and for a submit the fields its profile declares, or <see langword="null"/>, which covers every field, when the validator cannot report its rules.</param>
    private Task BeginValidatingAsync(PassScope pass, HashSet<FieldIdentifier>? fields) =>
        PublishPassStateAsync(pass, () =>
        {
            IsValidating = true;
            _validatingScope = fields;
            _scopedSubmitVersion = pass.Kind == PassKind.Submit ? pass.Version : null;
        });

    /// <summary>Retires a pass that ended without landing, whatever ended it, and abandons the held coverage answer, when the pass is still current.</summary>
    /// <param name="pass">The pass that ended.</param>
    /// <param name="retired">Runs beside <see cref="EndPass"/> when the pass was still current, before the notifications, so a handler that throws cannot hide that the pass ended.</param>
    // Retraction is immediate rather than bound-delayed: EndPass moves the coverage version out
    // from under the cache, and abandoning the held answer keeps the serve route from handing it
    // straight back for a still-armed window or the bound's remainder. A landed pass ended at its
    // verdict dispatch and never reaches here, and a superseded pass fails the version gate
    // PublishPassStateAsync applies, so neither costs a hold anything.
    private Task EndPassWithoutLandingAsync(PassScope pass, Action retired) =>
        PublishPassStateAsync(pass, () =>
        {
            _submitCoverage.Abandon();
            EndPass();
            retired();
        });

    /// <summary>Applies a pass-state change on the renderer's dispatcher and raises both the engine's and the <see cref="EditContext"/>'s notifications, when <paramref name="pass"/> is still current.</summary>
    /// <param name="pass">The pass the change belongs to; a superseded pass's change is skipped rather than written over a newer pass's state.</param>
    /// <param name="change">The state write.</param>
    // The EditContext's own notification is what re-renders a native InputBase, which does not
    // subscribe to StateChanged: without it the pending class a native input takes through
    // FormidableFieldCssClassProvider would light at the next store rebuild and have no later
    // trigger to clear it once the pass ends.
    private Task PublishPassStateAsync(PassScope pass, Action change) =>
        _renderDispatch(() =>
        {
            if (pass.Version == _version)
            {
                change();
                NotifyStateChanged();
                EditContext.NotifyValidationStateChanged();
            }
            return Task.CompletedTask;
        });

    /// <summary>Runs one pass: begins it, validates under <paramref name="profile"/>, applies the verdict only while the pass is still current, and ends it exactly once however it left; a submit whose answer an edit outdated validates again first, at most twice more.</summary>
    /// <param name="kind">The pass kind, which decides the fault policy and whether stored verdicts are served; a submit executes its whole selection.</param>
    /// <param name="profile">The profile the model is validated under.</param>
    /// <param name="external">The caller's token; only a submit and a load carry one, so a cancellation with none requested means supersession.</param>
    /// <param name="beginScope">Produces the pending scope once the pass has begun; for a refresh, producing it clears the refresh's own accumulator, so when it runs matters. A pass that a check started inside its own begin has superseded never calls it.</param>
    /// <param name="applyVerdict">Writes the verdict into engine state, on the dispatcher, in the same dispatch as the store rebuild that publishes it; it receives the report and the edit stamp read as the answering check began.</param>
    /// <param name="faulted">Told what a failed rule threw, once the fault is reported, and whether the fault message was filed for it, which it is only while the pass is still current.</param>
    /// <returns>The report, or <see langword="null"/> when the validation was cancelled by supersession or faulted; a pass superseded at its verdict dispatch returns the report it never applied, as does a submit whose last check passed once its restarts were spent but an edit outdated.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="external"/> was cancelled during a submit or a load before the verdict landed, whether or not the validator read it; one of Formidable's own refusals of the app's setup propagates from either kind as well.</exception>
    // One skeleton for every kind: the kinds differ in what they hand in, not in how they run,
    // and a copy hand-rolled per kind is one where a single copy can quietly stop raising a
    // notification, or stop clearing a flag, that the others still do.
    private async Task<ValidationReport?> RunPassAsync(
        PassKind kind,
        ValidationProfile profile,
        CancellationToken external,
        Func<HashSet<FieldIdentifier>?> beginScope,
        Action<ValidationReport, int> applyVerdict,
        Action<Exception, bool>? faulted = null)
    {
        // The check this pass cancels as it begins, and the fields its "checking" covered, read
        // before the begin records this pass in their place (see CarryCancelledFields).
        var superseded = _currentPass;
        var supersededFields = _currentPassScope;
        var pass = BeginPass(kind, profile, external, out var previous);

        // Whether this pass ended as the current one, landed or not, which is what owes the fires
        // that deferred to it their arm (see ArmDeferredFires). A superseded pass's end owes
        // nothing: the pass that superseded it ends later. A submit or load that ended without
        // landing also detaches the record of what it displaced, to give back (see GiveBack), and
        // a submit that landed an answer an edit made while it ran had outdated detaches the
        // fields whose live check stood down.
        var ended = false;
        DisplacedChecks? owed = null;

        // Whether a rule failed under this pass, read where its end asks for the re-check a server
        // reply left to it. Kept apart from the fault issue, which a reply applied from a handler
        // as the fault is reported clears before that end. After such a failure the client's
        // record (_lastCheckFaulted) is still set at that end in every case but one: the latest
        // TrackFormValidity probe lands an answer between the failure and the end, which clears it.
        var passFaulted = false;

        // Whether this pass got through its begin: the cancel of the check before it, and the
        // notification that it began. A live check that ends short of that ran no rule.
        var begun = false;

        // How many more times a submit checks again before it reports an answer an edit made
        // while it ran has outdated (see the verdict dispatch). Read only for a submit: no other
        // kind checks again.
        var restartsLeft = SubmitRestarts;

        try
        {
            // The previous pass's token is cancelled here, after this pass is recorded, as Dispose
            // does it. Cancelling can run the superseded pass's end at once: a rule waiting with
            // WaitAsync(ct) resumes inside Cancel, and with no synchronization context (a
            // WebAssembly host) the rest of that pass runs inline behind it. That end must find
            // this pass in its place, so it writes no state, raises no StateChanged, gives nothing
            // back and arms nothing. Cancel throws once every callback has run if one of them threw
            // (a rule's own registration on its token), and the finally below then ends this pass.
            try
            {
                previous?.Cancel();
            }
            finally
            {
                previous?.Dispose();
            }

            // Captured synchronously with the begin, on the caller's own context, before anything
            // here awaits: the stamp names the model state this pass's verdicts will answer for —
            // recording it any later would let a verdict claim an edit the validation never saw —
            // and the generation names the rendered field set they are computed against, which is
            // what the verdict apply below checks before it writes the store. The departure count
            // is read with them, for the landing's test against a server answer.
            var editStamp = _editStamp;
            var generation = _verdictStore.Generation;
            var departures = _departures;

            // A callback on the cancelled token can start a check that supersedes this pass inside
            // the cancel and records its own scope: with no LiveDebounce, a callback that edits a
            // field starts the edit's live check, which does so unless this pass is a submit or a
            // load. This pass then produces no scope. Writing one would replace the newer check's,
            // and a refresh's would take the fields edited within its window, which the next
            // refresh lights instead. It ends as any superseded pass does.
            //
            // The carry runs whether or not this pass is still current, because one of its effects
            // stays this pass's: a narrowed live check hands the fields of a re-check it cancelled
            // to the next re-check (HoldForNextRefresh). The check that superseded it cannot do
            // that in its place, because it read those fields, still on record, as this pass's own
            // and judged them by this pass's kind. It runs ahead of the scope, which it cannot
            // change: it calls no consumer code, and it writes only for a narrowed live check,
            // whose scope never reads what it writes.
            var carried = superseded is { } cancelledPass && supersededFields is { Count: > 0 }
                ? CarryCancelledFields(cancelledPass.Kind, supersededFields, kind, profile)
                : null;
            HashSet<FieldIdentifier>? scope = null;
            if (pass.Version == _version)
            {
                scope = beginScope();
                if (carried is not null)
                {
                    scope?.UnionWith(carried);
                }

                _currentPassScope = scope;
            }

            await BeginValidatingAsync(pass, scope).ConfigureAwait(false);
            begun = true;

            while (true)
            {
                ValidationReport report;
                List<SetVerdict>? executed;
                try
                {
                    (report, executed, _) = await EvaluateAsync(
                        profile,
                        executeAll: kind == PassKind.Submit,
                        editStamp,
                        pass.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (pass.Token.IsCancellationRequested && !external.IsCancellationRequested)
                {
                    return null; // superseded by a newer pass or by Dispose, not cancelled by the caller
                }
                catch (Exception exception) when (IsRuleFailure(kind, exception, external))
                {
                    // A rule that failed is an answer of its own beside valid and invalid, whichever
                    // kind of check met it: the form shows its fault message while the pass is still
                    // current, and raises the event either way.
                    // A rule that cancels its own work, with neither the caller's token nor this
                    // pass's cancelled, has failed the same way (an HttpClient timeout arrives like
                    // this). A submit and a load also log it, before the event a handler could throw
                    // from, because their caller gets an outcome where a throw would have reached
                    // the host's error handling; the submit's outcome carries the exception.
                    // Recorded first, so a handler that throws below cannot hide it.
                    passFaulted = true;
                    if (kind is PassKind.Submit or PassKind.Load)
                    {
                        ReportFaultedCheck(kind, exception);
                    }

                    var filed = await ReportFaultAsync(pass, exception).ConfigureAwait(false);
                    faulted?.Invoke(exception, filed);
                    return null;
                }

                var cancelled = false;
                var restart = false;
                await _renderDispatch(() =>
                {
                    // The caller's cancellation is read here rather than left to the validator: a
                    // rule that ignores its token runs to completion, and its answer must land
                    // nothing, as the answer of a rule that honoured the token never arrives. Read
                    // in the dispatch that lands, so nothing lands between the read and the writes
                    // below, and a token cancelled after them changes nothing. Read before the
                    // version, so a pass both superseded and cancelled throws to its caller, as one
                    // whose rule honoured the token does.
                    if (external.IsCancellationRequested)
                    {
                        cancelled = true;
                        return Task.CompletedTask;
                    }

                    if (pass.Version != _version)
                    {
                        return Task.CompletedTask; // superseded by a newer pass, or by Dispose
                    }

                    // A submit's answer is for the model it read, and an edit made while it ran
                    // has changed that model. Reporting the answer would let a page save a value
                    // nothing checked, so the submit checks again instead, normalizing first as
                    // it did at the start. Nothing is written and the pass stays current, so the
                    // form-wide indicator stays on with nothing raised in between, every fire
                    // that waits for a submit keeps waiting, and the record of what it displaced
                    // stays whole for the check that answers in its place. The stamp and the
                    // generation are read again here, on the dispatcher, before that check reads
                    // the model; the departure count is not, because a submit's test against a
                    // server answer never reads it. Once the restarts are spent, a passing answer
                    // ends the submit unanswered, in the finally below, as a cancelled submit
                    // ends. A blocking answer lands, since it lets nothing be saved, and the edit
                    // is checked after it (see the end of the landing below).
                    if (kind == PassKind.Submit && editStamp != _editStamp)
                    {
                        if (restartsLeft > 0)
                        {
                            restartsLeft--;
                            restart = true;
                            NormalizeForSubmit();
                            editStamp = _editStamp;
                            generation = _verdictStore.Generation;
                            return Task.CompletedTask;
                        }

                        if (report.IsValid)
                        {
                            return Task.CompletedTask;
                        }
                    }

                    _faultIssue = null;
                    _lastCheckFaulted = false;

                    // The store write, gated one notch further than the channel writes around it:
                    // the version says this pass is still the current one, and the generation says
                    // the rendered field set its verdicts were computed against is still the one
                    // on the page. A pass that crossed a field-set change still publishes its
                    // verdict — the channels have their own reconciliation — but the store must
                    // not take back entries the change's clear just removed. A faulted pass never
                    // reaches this dispatch, and a superseded one stops at the version gate above,
                    // so neither writes anything, store included.
                    _verdictStore.TryFile(executed, generation);

                    if (SupersedesServerAnswer(kind, pass.Version, editStamp, departures))
                    {
                        _serverErrors.Clear();
                        _serverAdvisories.Clear();
                    }

                    applyVerdict(report, editStamp);

                    // An answer under the submit profile is the answer the fields a cancelled
                    // re-check left waiting were owed, so no re-check lights them after it.
                    if (AnswersSubmitProfile(pass))
                    {
                        _returnedRefreshFields.Clear();
                    }

                    // Coverage bookkeeping, after the apply so the submit channel's source is the
                    // one this pass just rebuilt. A submit, a refresh and a load each run the
                    // submit profile itself, so any of them landing is a completed whole-model
                    // SubmitProfile evaluation whose begin stamp and resolved error fields become
                    // the capability-less coverage source — the apply resolved every error,
                    // undisclosed ones included, which is exactly what "would fail submit" needs.
                    // A live pass is excluded by kind rather than by the profile it ran:
                    // LiveProfile decides that, and a narrowed one answers for fewer rules than a
                    // submit would. One that ran the submit profile records its own answer where it
                    // adopts IsFormValid (RunLivePassAsync), since no probe starts beside such a
                    // pass to record one. The coverage version moves with EndPass below, for every
                    // landing, live passes included: any landing can have written verdicts the
                    // coverage read derives from.
                    if (kind != PassKind.Live)
                    {
                        _submitCoverage.RecordWholeModelAnswer(
                            editStamp, [.. _submitVerdictErrors.Keys]);
                    }

                    // The pass ends here, not only in the finally below: retiring it before
                    // RebuildStore's notification means the verdict and the cleared pending
                    // indicator reach every subscriber in one round instead of two back-to-back
                    // ones — and the descriptor is gone before any notification, so a handler that
                    // reacts by letting a deferred refresh run cannot still see this pass as the
                    // one in flight. A landing submit or load drops what it displaced: its answer
                    // is the whole model's as its check began, which covers every check it
                    // cancelled. A submit lands an answer an edit made while it ran has outdated
                    // only once its restarts are spent, and then only a blocking one. The fields
                    // whose live check stood down for it are detached, to be given back in the
                    // dispatch after this one (see GiveBack), since the answer is for the value
                    // before the edit. Each is then checked as the same edit made just after the
                    // landing would be. A load gives back nothing, because the live check that
                    // follows it answers every engaged field. The stamp test keeps the record
                    // dropped when every edit came before the answering check began, which that
                    // answer covers: a live check given back by an earlier submit or load that
                    // ended unanswered can stand down for a submit begun after that check's edit.
                    EndPass();
                    ended = true;
                    if (kind is PassKind.Submit or PassKind.Load)
                    {
                        if (kind == PassKind.Submit
                            && editStamp != _editStamp
                            && _displaced is { StoodDownFields.Count: > 0 } displaced)
                        {
                            owed = new DisplacedChecks { OpenedAtEditStamp = displaced.OpenedAtEditStamp };
                            owed.StoodDownFields.UnionWith(displaced.StoodDownFields);
                            _giveBacksPending++;
                        }

                        _displaced = null;
                        _validityCheckOwedByLoad = false;
                    }

                    RebuildStore();
                    return Task.CompletedTask;
                }).ConfigureAwait(false);

                if (cancelled)
                {
                    // The pass ends in the finally below, as a pass whose rule honoured the token
                    // ends: without landing, and arming the fires that deferred to it.
                    throw new OperationCanceledException(external);
                }

                if (!restart)
                {
                    // Landed, superseded at the verdict dispatch, or a passing answer an edit
                    // outdated after the restarts were spent, which ends in the finally below.
                    return report;
                }
            }
        }
        finally
        {
            // The paths that never land (a superseded pass, a cancelled one, a faulted one, whether
            // or not they reached the verdict dispatch) end here instead, and this no-ops once the
            // dispatch has landed and ended the pass itself. It reaches one step further back than
            // a per-kind hand-roll needs to: the start notification is inside the try as well, so
            // a subscriber throwing from there leaves the flag cleared and costs one extra round,
            // rather than leaving it stuck on. The descriptor decides, not the flag. A pass that
            // threw before its start notification ran (the cancel above, or its scope) has not
            // raised the flag. The flag also stays raised while a newer pass validates, and the
            // end's own version test would then skip this pass anyway.
            try
            {
                if (_currentPass?.Version == pass.Version)
                {
                    await EndPassWithoutLandingAsync(pass, () =>
                    {
                        ended = true;

                        // A live check that ends before it got through its begin ran no rule, so
                        // nothing answers the edit it began at, and its record must not say a check
                        // is on its way to IsFormValid (see _lastSubmitLiveEditStamp). One that got
                        // through it keeps the record however it ends here: a check whose rule
                        // failed has given its answer, which a validity check for the same edit
                        // would only repeat.
                        if (kind == PassKind.Live && !begun && _lastSubmitLiveEditStamp == pass.EditStamp)
                        {
                            _lastSubmitLiveEditStamp = -1;
                        }

                        // Detached in the dispatch that ends the pass, so a submit or load that
                        // begins before the dispatch below opens a record of its own rather than
                        // taking over this one.
                        if (kind is PassKind.Submit or PassKind.Load)
                        {
                            owed = _displaced;
                            _displaced = null;
                            if (owed is not null)
                            {
                                _giveBacksPending++;
                            }
                        }
                    }).ConfigureAwait(false);
                }
            }
            finally
            {
                // In a dispatch of its own, after the landing's: a fire armed at zero can run
                // inside the arm under a clock that fires a zero due time inside Change
                // (FakeTimeProvider does) and start a pass, and that must not happen before the
                // landing's store rebuild has run. Either end records itself before its
                // notification, and this runs in a finally of its own, so a handler that throws
                // as the pass ends still leaves the deferred fires armed and what was displaced
                // owed; nothing else would arm them. What the end detached is given back first,
                // since it sets the records the rest reads: all that an unanswered submit or load
                // displaced, or the fields whose live check stood down for a submit that landed
                // an answer an edit made while it ran had outdated. Whether anything answers the
                // latest edit's IsFormValid is asked before the deferred fires are armed, while
                // their records still say they are coming: a zero wait could start the refresh
                // inside its arm and leave nothing armed to ask about.
                if (ended)
                {
                    await _renderDispatch(() =>
                    {
                        if (owed is not null)
                        {
                            _giveBacksPending--;
                            GiveBack(owed);
                        }

                        var recheck = _validityRecheckOwed
                            && _options.TrackFormValidity
                            && !EditValidityAnswered();
                        _validityRecheckOwed = false;
                        ArmDeferredFires();
                        if (recheck)
                        {
                            RecheckFormValidity(owedByLoad: owed is { LoadBegan: true });
                        }

                        // Last comes the re-check a server reply skipped while this submit or load
                        // ran, because the pass was on its way to an answer that empties the
                        // held-back set (HeldBackAnswerOnItsWay). An end that detached a record of
                        // what the pass displaced came without such an answer, so the re-check is
                        // asked for again under the apply's own guards. A submit that lands an
                        // outdated answer detaches no record when no live check stood down for it,
                        // and needs no ask: the edit that outdated it armed the refresh, as every
                        // edit made while a submit runs does. A rule that failed under this pass, or
                        // a client check that faulted with no answer landed since, means the client
                        // is still throwing, and the re-check would run that rule again, so none is
                        // owed, as none is after a faulted probe (EndProbe). Both are read apart
                        // from the fault issue, because a reply clears the issue: one applied from
                        // a handler as the failure is reported, or any before this dispatch. This
                        // comes after the IsFormValid question and the deferred fires, because a
                        // zero wait can start the re-check inside its arm, and a question asked
                        // after that would find nothing armed and arm a validity check beside it.
                        // Asked here, the arm stands down any validity check they armed, as an
                        // apply's arm does.
                        if (owed is not null)
                        {
                            RecheckHeldBackAnswers(clientFaulted: passFaulted || _lastCheckFaulted);
                        }

                        return Task.CompletedTask;
                    }).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Gives back what a submit or load displaced: restarts the re-check, runs the live check again for its fields engaged or not departed, and owes <see cref="IsFormValid"/> a check where it can be stale; a disposed engine gives back nothing.</summary>
    /// <param name="owed">The record the submit or load detached as it ended: all it displaced when it ended without an answer, or only the stood-down fields when a submit landed an answer an edit made while it ran had outdated.</param>
    // A landed submit's record carries no re-check and no cancelled live check, because its answer
    // covers both; its stood-down fields are owed because an edit made while its last check ran
    // came after that check read the model. A submit lands such an answer only once its restarts
    // are spent, and only a blocking one. For that edit the IsFormValid clause below repeats what
    // the landing's AdoptFormValidity already owed with tracking on, and with tracking off the end
    // of the pass asks nothing.
    //
    // Run in the dispatch after the end, before the IsFormValid question and ArmDeferredFires,
    // because it sets what both read. The re-check is given back as a refresh fire that deferred
    // is, through its record, so ArmDeferredFires arms it once at RefreshDebounce, and its fields
    // are held (HoldForNextRefresh) for it, or for a live check that runs the submit profile and
    // begins first, to light. The live check goes back through the debounce window when
    // LiveDebounce is set, through the live timer's record, so it joins whatever the window
    // already holds; with no window it runs at once, as the edit's own check did, and ahead of
    // ArmDeferredFires, so a re-check due at zero defers to it rather than being cancelled by it.
    // No refresh is running for it to cancel: a refresh fire between the end and this dispatch
    // waited for it (_giveBacksPending), and this dispatch's ArmDeferredFires arms that refresh
    // again.
    //
    // A field LeftAndNotEngaged names is given nothing. A field Forget took out of the engaged set
    // is given back unless it has left the page: its verdict is skipped, and the check is what
    // answers the other engaged fields for the value the page changed. A field that leaves while
    // the record is open is not given back even if it returns before the end, because the field-set
    // change that found it gone pruned the record by the same test (OnRenderedFieldsChanged). That
    // prune reaches no field that left before the record opened, or after the end detached it, so
    // the test here decides for those: still away and not engaged, the field is given nothing; back
    // on the page, it is given back. One that left before the record opened came into it with the
    // scope of the live check the submit or load cancelled: a field of that check's own, or one it
    // lit for a cancelled re-check. If another submit or load has begun since, the live check
    // stands down for it and that one's record keeps the fields. Every field given back had a
    // committed change, a loaded value or a Forget call, so nothing here checks a field the visitor
    // only entered and left.
    //
    // IsFormValid is owed a check only where it can be stale, because a check where it is not
    // would run an async rule again for an answer already given. It can be stale in four cases:
    // a load's own change, which no edit armed anything for; a cancelled re-check, which was
    // going to answer it; an edit made since the record opened, whether or not its live check
    // stood down; and a cancelled live check that runs the submit profile, which was going to
    // answer it too.
    // Any other change has its own answer: its live check where that runs the submit profile, a
    // probe the edit or its window started beside a narrowed one, a validity check or re-check
    // it armed, or a landing that adopted it. A cancelled narrowed live check had a probe started
    // beside it, and a landed load already answered. The owed check then takes the existing
    // route, which stands down when the restarted re-check, an open window that can pass, a
    // live check run again above or a check already armed will answer it. So a cancelled live
    // check run again at once, or behind a window that passes, costs nothing more, and one that
    // runs nowhere (its fields left the page, it had none of its own, or a window that never
    // closes holds them) gets the check.
    private void GiveBack(DisplacedChecks owed)
    {
        if (_disposed)
        {
            return;
        }

        if (owed.RecheckFields is not null)
        {
            _refreshFireDeferred = true;
            HoldForNextRefresh(owed.RecheckFields);
        }

        var live = new HashSet<FieldIdentifier>(owed.LiveFields);
        live.UnionWith(owed.StoodDownFields);
        live.RemoveWhere(LeftAndNotEngaged);
        if (live.Count > 0)
        {
            if (_options.LiveDebounce is not null)
            {
                _pendingDebouncedLiveFields.UnionWith(live);
                _liveFireDeferred = true;
            }
            else
            {
                ObserveBackground(RunLivePassAsync(live));
            }
        }

        if (owed.LoadBegan
            || owed.RecheckFields is not null
            || owed.OpenedAtEditStamp != _editStamp
            || owed.LiveAnswerCancelled)
        {
            _validityRecheckOwed = true;
        }
    }

    /// <summary>Arms, once each, the timers whose fires found a pass in flight that they defer to, at each one's own debounce, and clears their records; a disposed engine arms nothing.</summary>
    // Called once the pass a fire deferred to has ended as the current pass, after GiveBack has
    // added the checks a submit or load gave back to the same records. Re-arming from
    // the fire itself would poll: at a debounce of zero the fire would run back to back for the
    // whole flight. The validity check and the refresh both arm at RefreshDebounce here, so both come
    // due at one instant, and a real timer gives no order for two timers due together. So whether
    // a refresh an edit or an apply armed answers the check (the fire's own stand-down) is decided
    // here: the check is dropped rather than armed, so no check is left for a refresh that begins
    // first to strip of its reason to stand down. A live fire whose LiveDebounce was cleared while
    // it waited closes its window, as a fire that finds the option cleared does.
    private void ArmDeferredFires()
    {
        if (_validityFireDeferred)
        {
            if (RefreshArmedByEdit)
            {
                StandDownValidityCheck();
            }
            else
            {
                _validityFireDeferred = false;
                ScheduleValidityCheck();
            }
        }

        if (_liveFireDeferred)
        {
            _liveFireDeferred = false;
            if (_options.LiveDebounce is { } liveDebounce)
            {
                ScheduleLiveDebounce(liveDebounce);
            }
            else
            {
                _pendingDebouncedLiveFields.Clear();
            }
        }

        if (_refreshFireDeferred)
        {
            _refreshFireDeferred = false;
            ScheduleRefresh();
        }
    }

    /// <summary>Whether something on its way answers <see cref="IsFormValid"/> for the latest edit: a check begun at the current edit stamp, an armed validity check, an armed or waiting refresh, or an open live window, each behind a wait that passes.</summary>
    /// <returns><see langword="true"/> when the check behind a landing that predates the edit would only repeat one of them.</returns>
    // Read at the end of a pass whose landing adopted nothing because an edit came after it began.
    // Each answers the edit's IsFormValid on its own: a probe lands it, a live check that runs the
    // submit profile and a refresh each adopt their own report, an armed validity check starts a
    // probe, and a live window's fire starts a live check, which answers it when it runs the
    // submit profile, or a probe beside a narrowed one. A check beside any of them would execute
    // a still-unanswered async rule a second time, since freshness is the whole engine's edit
    // stamp and neither could reuse what the other was still computing. An armed refresh counts
    // however it was armed; one waiting for a pass in flight, and the validity check and the live
    // window, count only while the option their next arm reads can pass, since that arm is still
    // to come.
    private bool EditValidityAnswered() =>
        ValidityAnswerBegunAtLatestEdit
        || (_validityCheckArmed && UsableWait(_options.RefreshDebounce) is not null)
        || _refreshArmed
        || (_refreshFireDeferred && UsableWait(_options.RefreshDebounce) is not null)
        || ((_pendingDebouncedLiveFields.Count > 0 || _liveFireDeferred)
            && _options.LiveDebounce is { } liveDebounce
            && UsableWait(liveDebounce) is not null);

    /// <summary>Checks <see cref="IsFormValid"/> behind a landing an edit outdated, or an unanswered submit or load: through the validity check while <see cref="FormidableOptions.RefreshDebounce"/> can pass, else by starting the probe, or by leaving it to the end of a submit or load in flight.</summary>
    /// <param name="owedByLoad">Whether the check answers a load's own change, which an answered submit does not stand the check down for.</param>
    // The validity check is the debounced route, so a burst of edits behind a landing is one
    // check. At a RefreshDebounce that never passes its timer never fires, which is why the probe
    // starts directly there instead, and the probe has no answered-submit stand-down to pass. A
    // disposed engine checks nothing.
    //
    // The probe stands down for a submit or load in flight, as the timer's fire waits for one. A
    // submit or load can have begun since the pass that owes this check ended, from a handler of
    // that end's notification or a work item queued before this dispatch. So the owe is kept for
    // that pass's end instead, which asks again; if it lands an answer for the latest edit, its
    // adoption settles the owe (AdoptFormValidity).
    private void RecheckFormValidity(bool owedByLoad)
    {
        if (_disposed)
        {
            return;
        }

        if (UsableWait(_options.RefreshDebounce) is not null)
        {
            // Assigned, not merged: this runs only when no validity check is armed or waiting
            // (EditValidityAnswered counts both), so the flag can describe no other check.
            _validityCheckOwedByLoad = owedByLoad;
            ScheduleValidityCheck();
            return;
        }

        if (SubmitInFlight || LoadInFlight)
        {
            _validityRecheckOwed = true;
            return;
        }

        ObserveBackground(ProbeFormValidityAsync());
    }

    /// <summary>Whether a landing pass's answer is newer than the server's current one, and so replaces it.</summary>
    /// <param name="kind">The landing pass's kind.</param>
    /// <param name="version">The version the pass took at begin.</param>
    /// <param name="editStamp">The edit stamp the pass read at begin.</param>
    /// <param name="departures">The departure count the pass read at begin.</param>
    /// <returns><see langword="true"/> for a submit begun after the apply, and for a refresh or load that read an edit or a departure since it; never for a live pass.</returns>
    // Two passes know nothing the reply does not. One was already running when the reply arrived;
    // the other is a refresh armed before the reply that fires after it. Either would erase the
    // newer answer with an older one, and on a filled-in form nothing the client says takes its
    // place. A submit is the visitor asking again, so any submit begun after the reply supersedes
    // it, changed or not. A refresh or load supersedes it only once the model may have moved
    // since: an edit, a load's own declared change, or a field leaving the page (the one route by
    // which a removed row's silent change to the model reaches the engine). A reading that moved
    // was taken after the apply, so its pass began after it too. A field joining the page moves
    // neither reading: nothing the reply named has gone, so the re-check it arms leaves the reply
    // standing, and a server-only message on a field just opened stays. A row added after the
    // reply joins in the same way, and the reply stands beside the new row's own answer. A live
    // pass is an edit's own answer, not the settling point the server's snapshot yields to.
    private bool SupersedesServerAnswer(PassKind kind, int version, int editStamp, int departures) =>
        kind switch
        {
            PassKind.Live => false,
            PassKind.Submit => version > _serverAnswerVersion,
            _ => editStamp > _serverAnswerEditStamp || departures > _serverAnswerDepartures,
        };

    /// <summary>Validates the model under <paramref name="profile"/>, rule by rule against the verdict store when the validator allows it and as the whole profile in one call otherwise; writes nothing.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="executeAll">Whether to serve nothing from the store and execute the whole selection, as a submit does.</param>
    /// <param name="editStamp">The edit stamp the evaluation began at, which the executed verdicts carry.</param>
    /// <param name="token">Cancels the validation.</param>
    /// <returns>The report, always a whole-profile answer; the sets executed, <see langword="null"/> when none ran; and whether the rule-level path ran, which the verdict list alone cannot say.</returns>
    // Nothing is caught and nothing is written, because the callers' fault policies differ: a
    // pass tells supersession from its caller's cancellation, and a rule failure from one of
    // Formidable's own refusals, which only a submit or a load hands on, where a probe nobody
    // awaits has only the event. Each caller files the verdicts through its
    // own version- and generation-gated apply.
    private async Task<(ValidationReport Report, List<SetVerdict>? Executed, bool RuleCapable)> EvaluateAsync(
        ValidationProfile profile,
        bool executeAll,
        int editStamp,
        CancellationToken token)
    {
        if (_validator is IRuleLevelValidator<TModel> ruleLevel && ruleLevel.CanValidateByRule)
        {
            // The store is only ever touched on the dispatcher, so the decision about what is
            // left to execute rides one dispatch of its own — the same channel every other
            // store mutation uses — rather than racing a clear or a write from off it. A
            // selection error (a typo'd ruleset name, say) surfaces here exactly as a
            // whole-profile validation surfaces it, through the caller's fault policy.
            RulePlan plan = null!;
            await _renderDispatch(() =>
            {
                plan = _verdictStore.Plan(ruleLevel.SelectRules(profile), executeAll, editStamp, profile);
                return Task.CompletedTask;
            }).ConfigureAwait(false);

            var (report, executed) = await ExecuteRulePlanAsync(ruleLevel, profile, plan, editStamp, token)
                .ConfigureAwait(false);
            return (report, executed, true);
        }

        var wholeProfile = await _validator.ValidateAsync(_model, profile, token).ConfigureAwait(false);
        return (wholeProfile, null, false);
    }

    /// <summary>Executes the plan's remainder one validator call per selection class and assembles the report from the sets served and the sets just run.</summary>
    /// <param name="ruleLevel">The validator's rule-level seam.</param>
    /// <param name="profile">The profile the rules run under.</param>
    /// <param name="plan">The sets to serve and the rules to execute.</param>
    /// <param name="editStamp">The edit stamp the executed verdicts are stamped with.</param>
    /// <param name="token">Cancels the execution.</param>
    /// <returns>The assembled report and the executed sets, <see langword="null"/> when the remainder was empty; nothing here touches the store, so a superseded or faulted pass's work goes with its locals.</returns>
    /// <exception cref="InvalidOperationException">The validator's groups do not hold the remainder's rules exactly once, by count.</exception>
    // Per selection class rather than the whole remainder as one set: a verdict for a set that
    // mixes in rules a narrower profile does not select could never serve that profile, so the
    // two passes over one edit would each run the rules they share. The partition costs one
    // validator call per class and keeps a set servable to whichever selection contains it. The
    // count check compares totals, so a drop and a repeat that cancel out pass it; only the drop
    // is a wrong answer, a repeat costing the second execution alone.
    private async Task<(ValidationReport Report, List<SetVerdict>? Executed)> ExecuteRulePlanAsync(
        IRuleLevelValidator<TModel> ruleLevel,
        ValidationProfile profile,
        RulePlan plan,
        int editStamp,
        CancellationToken token)
    {
        List<ValidationIssue>? issues = null;

        foreach (var stored in plan.Reused)
        {
            if (stored.Issues.Count > 0)
            {
                (issues ??= []).AddRange(stored.Issues);
            }
        }

        List<SetVerdict>? executed = null;
        if (plan.Remainder.Count > 0)
        {
            var grouped = 0;
            foreach (var group in ruleLevel.GroupBySelectionClass(plan.Remainder))
            {
                grouped += group.Count;
                if (group.Count == 0)
                {
                    continue;
                }

                var result = await ruleLevel.ValidateRulesAsync(_model, profile, group, token).ConfigureAwait(false);
                (executed ??= []).Add(new SetVerdict(
                    [.. group], result.Report.Issues, editStamp, result.IsProfileScoped, profile));
                if (result.Report.Issues.Count > 0)
                {
                    (issues ??= []).AddRange(result.Report.Issues);
                }
            }

            // One addition per group, against the failure the assembled report cannot show: a
            // rule left out of every group is a rule this pass never runs, and its issues are
            // missing from a report that looks complete. An equality rather than a floor, so a
            // grouping that repeats a rule is caught by the same count.
            if (grouped != plan.Remainder.Count)
            {
                throw FormidableConfigurationError.Mark(new InvalidOperationException(
                    $"GroupBySelectionClass on this validator " +
                    $"('{ruleLevel.GetType().Name}') returned {grouped} rules for a set of " +
                    $"{plan.Remainder.Count} — the groups must hold each of the set's rules " +
                    "exactly once, because they are the only thing a caller runs."));
            }
        }

        return (issues is null ? ValidationReport.Empty : new ValidationReport(issues), executed);
    }

    /// <summary>Files the form-level fault issue while <paramref name="pass"/> is still current, then raises <see cref="ValidationFaulted"/> either way.</summary>
    /// <param name="pass">The pass that faulted; a superseded pass's exception still happened, so the event is raised for it too.</param>
    /// <param name="exception">What the validator threw.</param>
    /// <returns>Whether the fault issue was filed, which it is only while <paramref name="pass"/> is still current.</returns>
    // The sentence is read from ValidationFaultMessage at the one moment it is filed, so the
    // stored issue keeps the wording in force when it was written. The event is raised inside the
    // same dispatch, because a rule that throws after an await resumes here off the dispatcher,
    // and a handler that renders (a banner calling StateHasChanged, say) needs the renderer's
    // dispatcher. A handler that throws faults the dispatch, and the throw takes the route any
    // throw from this pass takes.
    private async Task<bool> ReportFaultAsync(PassScope pass, Exception exception)
    {
        var filed = false;
        await _renderDispatch(() =>
        {
            if (pass.Version == _version)
            {
                _faultIssue = new ValidationIssue(string.Empty, _options.ValidationFaultMessage);
                _lastCheckFaulted = true;
                filed = true;
                RebuildStore();
            }

            ValidationFaulted?.Invoke(this, new FormidableValidationFaultedEventArgs(exception));
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        return filed;
    }

    /// <summary>Whether <paramref name="exception"/>, thrown while a check of <paramref name="kind"/> ran, is a failure the form reports as a fault rather than one that reaches the caller.</summary>
    /// <param name="kind">The kind of the check that threw.</param>
    /// <param name="exception">What the check threw.</param>
    /// <param name="external">The caller's token; <see cref="CancellationToken.None"/> for a check nobody awaits.</param>
    /// <returns><see langword="false"/> for the caller's own cancellation, and for one of Formidable's own refusals of the app's setup thrown under a submit or a load.</returns>
    // A refusal (a profile that selects nothing, a ruleset name no validator registered) fails
    // every time it is reached, so a submit or a load hands it to the caller as the bug it is
    // rather than showing a message about a check that could not finish. A check nobody awaits
    // has no caller to hand it to, so it reports even a refusal.
    private static bool IsRuleFailure(PassKind kind, Exception exception, CancellationToken external) =>
        !(exception is OperationCanceledException && external.IsCancellationRequested)
        && (kind is not (PassKind.Submit or PassKind.Load) || !FormidableConfigurationError.IsMarked(exception));

    /// <summary>Writes a warning that a submit's or a load's check could not finish, with the exception, to Trace and the host's logger.</summary>
    /// <param name="kind">The submit or the load.</param>
    /// <param name="exception">What the check threw.</param>
    // Worded for what is known, which is that the check did not finish: the exception can come
    // from the work around a rule as well as from the rule itself.
    private void ReportFaultedCheck(PassKind kind, Exception exception)
    {
        var model = FriendlyTypeName.Of(typeof(TModel));
        var check = kind == PassKind.Submit ? "submit" : "load of values";
        var outcome = kind == PassKind.Submit ? ", so the submit is blocked" : string.Empty;
        FormidableDiagnostics.Warn(
            _logger,
            exception,
            $"Formidable: the {check} on the form for {model} could not finish its check{outcome}: " +
            $"{exception.GetType().Name}: {exception.Message}",
            "Formidable: the {Check} on the form for {Model} could not finish its check{Outcome}.",
            check,
            model,
            outcome);
    }

    /// <summary>Runs a live pass for <paramref name="triggeringFields"/> that answers every engaged field as snapshotted at begin, unless a submit or a load is in flight.</summary>
    /// <param name="triggeringFields">The field an edit committed, the fields a Forget call named, every field an open debounce window accumulated, the fields a submit or load gave back, or the fields a load adopted; they scope the checking indicator, with the fields of a cancelled check this pass answers in its place, while the verdict covers the engaged set.</param>
    // The indicator shows where the user acted, or which fields the page forgot, and the verdict
    // covers every engaged field, which is how a cross-field issue clears, or appears, on a field
    // the triggering edit never named.
    private async Task RunLivePassAsync(IReadOnlyCollection<FieldIdentifier> triggeringFields)
    {
        if (SubmitInFlight || LoadInFlight)
        {
            // Submit is the higher-intent operation; live/refresh passes never supersede it. A
            // load pass is stood down for on the same terms — see LoadInFlight. The fields go
            // into the record that pass opened as it began, so an end without an answer runs this
            // check after all (GiveBack). An edit made while a submit runs makes the submit check
            // again, and the check that answers in its place answers this field too, so its
            // landing drops the record. Once the restarts are spent, a blocking answer that an
            // edit outdated lands and runs this check after all, since the answer is for the
            // value before that edit; a load's landing runs a live check of its own instead. The
            // record is there: BeginPass opens it before it makes the submit or load current, and
            // the dispatch that ends the pass drops it only after EndPass has retired the pass.
            _displaced!.StoodDownFields.UnionWith(triggeringFields);
            return;
        }

        // Snapshotted as the pass begins rather than when its verdict lands: the report answers
        // for the engaged set as this pass reads it. A field engaged after this line, under an
        // open debounce window, made an edit this report predates — its own window's fire
        // answers it, and with no debounce the engaging edit's own pass supersedes this one
        // outright. (The edit stamp the verdicts are filed under is captured the same way, at
        // the shared pass skeleton's own begin.)
        var engagedSnapshot = new HashSet<FieldIdentifier>(_engagedFields);

        // Captured beside the snapshot, and handed to the pass rather than read again later: the
        // option holds a mutable instance a consumer may swap at any moment, so the profile this
        // pass ran under is only knowable by remembering it here.
        var liveProfile = ResolvedLiveProfile;

        // A pass that runs the submit profile adopts IsFormValid as it lands, so from here it is
        // on its way to answering the edit stamp the pass is about to read, as a probe begun here
        // would be (ValidityAnswerBegunAtLatestEdit).
        if (ReferenceEquals(liveProfile, _options.SubmitProfile))
        {
            _lastSubmitLiveEditStamp = _editStamp;
        }

        await RunPassAsync(
            PassKind.Live,
            liveProfile,
            CancellationToken.None,
            () =>
            {
                // A pass that runs the submit profile gives the answer the fields a cancelled
                // re-check left waiting are owed (_returnedRefreshFields), and its landing empties
                // that set, so it lights them while it runs, as it would had it cancelled that
                // re-check itself (CarryCancelledFields). Read and not taken, so a later live
                // check or re-check that gives that answer lights them if this pass is cancelled.
                var scope = new HashSet<FieldIdentifier>(triggeringFields);
                if (ReferenceEquals(liveProfile, _options.SubmitProfile))
                {
                    scope.UnionWith(_returnedRefreshFields);
                }

                return scope;
            },
            (report, liveBeganAt) =>
            {
                // Every engaged field, not just the fields that triggered this pass: each live
                // pass answers the whole model under the same resolved profile — executing what
                // is stale, assembling the rest from the store — so this report is a
                // complete answer for every field the user has committed a change to — a
                // superseded pass's fields included, since they were engaged before this pass
                // began. A field the report says nothing about gets an empty verdict, not a
                // skipped one, which is what lets a cross-field error clear when the fixing edit
                // lands on the OTHER field; the complement is the blank-row silence, where a
                // field never engaged gets no entry at all. Intersected with the engaged set as
                // it stands here, so a field pruned mid-pass (it left the page, or Forget named
                // it) does not have its entry restored.
                var byField = GroupByResolvedField(ResolveEach(report.Issues));
                foreach (var field in engagedSnapshot)
                {
                    if (_engagedFields.Contains(field))
                    {
                        _liveVerdicts[field] = byField.TryGetValue(field, out var forField) ? forField : [];
                    }
                }

                // When the live channel ran the submit profile itself — the default — this
                // report IS a completed whole-model submit-profile answer, indistinguishable from
                // the one a refresh produces, so it rebuilds the submit channel's source too. The
                // server source is NOT cleared here, unlike a refresh: a live pass is an edit's
                // own answer, not the debounced settling point the server snapshot yields to.
                // Both projections split byField rather than re-walking the report: a severity
                // filter and a field filter commute over one fixed issue order, so splitting the
                // grouping already built above reproduces what grouping report.Errors and the
                // non-error remainder separately would, resolving each issue once instead of
                // three times.
                if (ReferenceEquals(liveProfile, _options.SubmitProfile))
                {
                    (_submitVerdictErrors, _submitVerdictAdvisories) = SplitBySeverity(byField);
                    RecordSubmitAnswer(liveBeganAt);

                    // The same answer IsFormValid tracks, so it is adopted as a submit's, a
                    // refresh's and a load's are, under the same stamp rule, and no probe starts
                    // beside this pass. Where it is adopted it is also the coverage source a
                    // validator the engine cannot take rule by rule reads, as the probe's answer
                    // would have been. With tracking off neither is written, so such a validator's
                    // green still waits for a whole-form check.
                    if (AdoptFormValidity(report, liveBeganAt))
                    {
                        _submitCoverage.RecordWholeModelAnswer(liveBeganAt, [.. _submitVerdictErrors.Keys]);
                    }
                }
            }).ConfigureAwait(false);
    }

    /// <summary>Evaluates the submit profile as a standalone probe for <see cref="FormidableOptions.TrackFormValidity"/>, writing <see cref="IsFormValid"/> only when it flips, only while this probe is the latest and no edit has arrived since it began, and only while tracking is still on as it lands.</summary>
    /// <param name="validityCheckRun">The number of the validity timer's fire that started this probe, which its exits end the running check under; zero for every other probe.</param>
    /// <remarks>
    /// Not a pass: it never calls <see cref="BeginPass"/>, discloses nothing, touches no
    /// indicator, and stands down for a submit or a load in flight. Its store filing and its
    /// sharing with the passes are on the engine page under the <c>TrackFormValidity</c> probe.
    /// </remarks>
    private async Task ProbeFormValidityAsync(int validityCheckRun = 0)
    {
        if (SubmitInFlight || LoadInFlight)
        {
            // A probe the validity timer's fire started never reaches here: the fire defers to
            // these two kinds instead, so this exit has no running check to end.
            return;
        }

        var stamp = ++_formValidityStamp;

        // Captured synchronously, mirroring a pass's own begin: the edit stamp names the model
        // state this probe's answer — and any verdicts it lands — speaks for, the generation
        // names the rendered field set they were computed against, and the profile is
        // remembered because the options holding it are settable. The stamp is also recorded
        // for EditValidityAnswered: from here this probe is on its way to answering IsFormValid
        // for that edit.
        var editStamp = _editStamp;
        _lastProbeEditStamp = editStamp;
        _probeOut = stamp;
        var generation = _verdictStore.Generation;
        var profile = _options.SubmitProfile;

        ValidationReport report;
        List<SetVerdict>? executed;
        bool ruleCapable;
        try
        {
            (report, executed, ruleCapable) = await EvaluateAsync(
                profile,
                executeAll: false,
                editStamp,
                _probeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_probeCts.IsCancellationRequested)
        {
            // Disposal cancels the probe's token, and then nothing is left to write into. A rule
            // that cancels its own work, with the token still live, is the validator's fault and
            // takes the catch below, as it does in a pass.
            await EndValidityCheckWithoutLandingAsync(validityCheckRun, stamp, faulted: false).ConfigureAwait(false);
            return;
        }
        catch (Exception exception)
        {
            // The event, and no form-level fault issue: that would disclose something an
            // invisible probe promises never to. Without the event, a validator that throws on
            // the submit profile (a narrowed LiveProfile can keep a live pass from ever selecting
            // the throwing rule) would freeze IsFormValid at its last value with no diagnostic
            // anywhere, stranding a disable-submit button in whatever state it was last in. A
            // fired validity check drops the hold it was carrying before the event is raised, as
            // a pass publishes its fault before raising it, so a handler that throws cannot leave
            // green held on a check that has already died. The event has a dispatch of its own,
            // as a pass's has (see ReportFaultAsync), and one that runs whether or not the exit
            // dispatched anything, so a disposed engine raises it too.
            await EndValidityCheckWithoutLandingAsync(validityCheckRun, stamp, faulted: true).ConfigureAwait(false);
            await _renderDispatch(() =>
            {
                ValidationFaulted?.Invoke(this, new FormidableValidationFaultedEventArgs(exception));
                return Task.CompletedTask;
            }).ConfigureAwait(false);
            return;
        }

        await _renderDispatch(() =>
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            // The probe's exit sits in a finally. A handler that throws as the landing publishes
            // must not leave a re-check an apply owes this probe waiting for good, as the fault
            // exit leaves no green held when a handler throws. It runs last, once what the probe
            // answered is filed, so the re-check it arms reuses those answers.
            try
            {
                // The landing is a fired check's last exit: what it files below is the answer the
                // hold was waiting for. A filing refused because an edit arrived meanwhile needs no
                // promise from here, since that edit armed a check of its own, unless LiveDebounce
                // and RefreshDebounce both never pass: then an edit arms nothing.
                EndValidityCheck(validityCheckRun);

                // The probe's stricter write gate is the store's four-argument overload:
                // generation-checked like a pass's filing, and additionally refused when an edit
                // has arrived since the probe began — a probe has no version for a fresher
                // landing to supersede it through.
                var movedCoverage = _verdictStore.TryFile(executed, generation, editStamp, _editStamp);

                if (stamp == _formValidityStamp)
                {
                    _lastCheckFaulted = false;
                    if (!ruleCapable)
                    {
                        // The completed whole-profile answer is the capability-less coverage
                        // source; its errors resolve to fields here, once per probe, so the
                        // per-field coverage read never resolves per render. Deliberately no
                        // editStamp guard on this record, unlike the store write above: a record
                        // whose stamp trails the edit counter can never compare fresh, and any
                        // fresher writer bumped _formValidityStamp first — the gate this branch
                        // already sits behind.
                        _submitCoverage.RecordWholeModelAnswer(editStamp, [.. ResolveIssues(report.Errors)]);
                        movedCoverage = true;
                    }

                    // The option is read as the probe lands, so a page that turned tracking off
                    // while it ran keeps IsFormValid's last answer (AdoptFormValidity says why).
                    // An answer an edit has outdated writes nothing, as a landing's does. The
                    // stamp alone cannot refuse it: on the default profiles the edit's own live
                    // check takes no stamp as it starts, and inside a LiveDebounce window no
                    // check has started for the edit yet. That edit armed a check of its own,
                    // which answers IsFormValid in this one's place, unless LiveDebounce and
                    // RefreshDebounce both never pass: then an edit arms nothing that answers it.
                    if (_options.TrackFormValidity && editStamp == _editStamp)
                    {
                        SetFormValidity(report.IsValid);
                    }
                }

                if (movedCoverage)
                {
                    _submitCoverage.MoveVersion();
                    NotifyStateChanged();
                    EditContext.NotifyValidationStateChanged();
                }
            }
            finally
            {
                EndProbe(stamp, faulted: false);
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);
    }

    /// <summary>Records that probe <paramref name="probe"/> reached an exit, and arms the re-check an apply left waiting for it, unless the probe faulted.</summary>
    /// <param name="probe">The probe's number, the <c>_formValidityStamp</c> it took.</param>
    /// <param name="faulted">Whether the probe's validator threw, which the re-check would only repeat.</param>
    // An exit of any probe but the latest changes nothing: the latest is the only one that can
    // have begun at the current edit stamp. The re-check goes through RecheckHeldBackAnswers, so
    // every guard is asked again: an edit or a landing since the apply may have armed a re-check
    // or emptied the set already. A faulted probe drops the wait, as an apply drops the re-check
    // for a client that had faulted, and the set then waits for the next whole-form check. Its
    // fault is recorded for the applies after it (_lastCheckFaulted).
    private void EndProbe(int probe, bool faulted)
    {
        if (_probeOut != probe)
        {
            return;
        }

        _probeOut = 0;
        if (faulted)
        {
            _lastCheckFaulted = true;
        }

        if (!_heldBackRecheckOwed)
        {
            return;
        }

        _heldBackRecheckOwed = false;
        RecheckHeldBackAnswers(clientFaulted: faulted);
    }

    /// <summary>Adopts a whole-model submit-profile report's validity into <see cref="IsFormValid"/>, ahead of any probe still in flight, when no edit arrived after the pass began; a no-op when <see cref="FormidableOptions.TrackFormValidity"/> is off.</summary>
    /// <param name="report">The report of the submit, refresh, load or submit-profile live pass that just landed.</param>
    /// <param name="beganAtEditStamp">The edit stamp the pass read as it began.</param>
    /// <returns><see langword="true"/> when the report's validity was adopted, so <see cref="IsFormValid"/> answers the latest edit.</returns>
    // Each of those passes computes exactly this quantity for the model it read, so there is
    // nothing for a probe begun no later to add, and the stamp moves whether or not the value
    // changes: a probe that started earlier, or one already reaching its write-back, discards its
    // answer rather than land after this one. On a rule-capable validator the adopted report is
    // assembled from the store the pass just repopulated, so this is the store's own reading
    // landing. An answer an edit has outdated writes neither IsFormValid nor the stamp, so a probe
    // begun after that edit still lands; the end of the pass then checks for the edit unless
    // something already on its way answers it (EditValidityAnswered). With tracking off there is
    // nothing to keep current, so the adoption writes nothing. A probe started before the page
    // turned tracking off still files its rule answers and coverage, and leaves IsFormValid as it
    // was.
    //
    // An adopted answer is IsFormValid's for the latest edit, so a validity check armed or waiting
    // has nothing left to answer, whichever kind of landing adopted it, and is dropped here. Kept,
    // it would stand in for the check a later load owes as it ends unanswered, since
    // EditValidityAnswered counts an armed check. Once a submit has answered, that check's fire
    // stands down, and the load's own change would go unanswered. An outdated answer keeps the
    // check, as that edit's answer. For the same reason an adopted answer settles the check owed
    // at a pass's end (_validityRecheckOwed), whether an earlier pass's end kept it for this pass
    // or a pass still ending set it.
    private bool AdoptFormValidity(ValidationReport report, int beganAtEditStamp)
    {
        if (!_options.TrackFormValidity)
        {
            return false;
        }

        if (beganAtEditStamp != _editStamp)
        {
            _validityRecheckOwed = true;
            return false;
        }

        StandDownValidityCheck();
        _validityRecheckOwed = false;
        _formValidityStamp++;

        // Written with no notification of its own. Every caller is a landing's verdict apply, and
        // the store rebuild that ends the same dispatch publishes the change beside the verdict,
        // once the pass has ended (RunPassAsync). A publish from here would reach handlers while
        // the pass and its fields still read checking and before the store is rebuilt.
        _isFormValid = report.IsValid;
        return true;
    }

    /// <summary>Writes <see cref="IsFormValid"/> and raises <see cref="StateChanged"/> only when the value changes.</summary>
    /// <param name="value">The answer a probe computed.</param>
    // The probe recomputes at its own cadence and the answer mostly comes back the same, so an
    // unconditional notify would publish a render round for a value nothing on the page could
    // tell from the last. A landing's adoption publishes through the landing's own store rebuild
    // instead (AdoptFormValidity).
    private void SetFormValidity(bool value)
    {
        if (value != _isFormValid)
        {
            _isFormValid = value;
            NotifyStateChanged();
        }
    }

    /// <summary>The introspector's answers for <paramref name="paths"/>, resolved against the model in one call; none, and no call, for no paths.</summary>
    /// <param name="paths">Paths a validator declared or issues reported, or the collections a template opens.</param>
    /// <returns>One answer per path, in order.</returns>
    // Every path the engine resolves comes through here with all the paths of its read at once
    // (a whole report, a whole declared set, the collections one level of a template opens), and
    // every answer that names a field becomes one through ToFieldIdentifier, so a demand and the
    // failure it describes cannot land on different fields. In one call the default introspector
    // reads a collection it reaches only by walking it, met again as the same instance, from one
    // walk rather than a walk per row (IModelIntrospector.ResolveAll). Two cases walk again: a
    // member that builds a new collection on each read shares no walk, and a path the default
    // introspector answers again on its own, because the walk it read threw as it closed or
    // refused it partway, walks the collections on that path afresh.
    private IReadOnlyList<ResolvedField> ResolveAll(IReadOnlyList<string> paths) =>
        paths.Count == 0 ? [] : _introspector.ResolveAll(_model, paths);

    /// <summary>Resolves the issues' paths in one call (<see cref="ResolveAll"/>) and turns each answer into a <see cref="FieldIdentifier"/>.</summary>
    /// <param name="issues">The issues.</param>
    /// <returns>For each issue, in order, the identifier of the object and member it lands on, keyed on the root model and the whole path where the walk ends on a struct.</returns>
    private FieldIdentifier[] ResolveIssues(IReadOnlyList<ValidationIssue> issues)
    {
        var paths = new string[issues.Count];
        WritePaths(issues, paths, 0);
        var resolved = ResolveAll(paths);
        var fields = new FieldIdentifier[paths.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i] = resolved[i].ToFieldIdentifier(_model, paths[i]);
        }

        return fields;
    }

    /// <summary>Pairs each issue with the field it lands on, resolving them all in one call (<see cref="ResolveAll"/>).</summary>
    /// <param name="issues">The issues.</param>
    /// <returns>Each issue with its field, in order.</returns>
    private List<(ValidationIssue Issue, FieldIdentifier Field)> ResolveEach(IReadOnlyList<ValidationIssue> issues)
    {
        var paths = new string[issues.Count];
        WritePaths(issues, paths, 0);
        return Paired(issues, ResolveAll(paths), paths, 0);
    }

    /// <summary>Pairs each of a report's errors and advisories with the field it lands on, resolving both kinds in one call (<see cref="ResolveAll"/>), errors first.</summary>
    /// <param name="report">The report.</param>
    /// <returns>The errors with their fields and the advisories with theirs, each in report order.</returns>
    private (List<(ValidationIssue Issue, FieldIdentifier Field)> Errors, List<(ValidationIssue Issue, FieldIdentifier Field)> Advisories)
        ResolveEach(ValidationReport report)
    {
        var errors = report.Errors;
        var advisories = report.Advisories;
        var paths = new string[errors.Count + advisories.Count];
        WritePaths(errors, paths, 0);
        WritePaths(advisories, paths, errors.Count);
        var resolved = ResolveAll(paths);
        return (Paired(errors, resolved, paths, 0), Paired(advisories, resolved, paths, errors.Count));
    }

    /// <summary>Writes each issue's path into <paramref name="paths"/>, from <paramref name="offset"/> on.</summary>
    /// <param name="issues">The issues.</param>
    /// <param name="paths">The paths one resolve call takes.</param>
    /// <param name="offset">Where the first issue's path goes.</param>
    private static void WritePaths(IReadOnlyList<ValidationIssue> issues, string[] paths, int offset)
    {
        for (var i = 0; i < issues.Count; i++)
        {
            paths[offset + i] = issues[i].Path;
        }
    }

    /// <summary>Pairs each issue with the field its answer names.</summary>
    /// <param name="issues">The issues, whose paths sit in <paramref name="paths"/> from <paramref name="offset"/> on.</param>
    /// <param name="resolved">The answers for <paramref name="paths"/>.</param>
    /// <param name="paths">The paths the answers were resolved from.</param>
    /// <param name="offset">Where the first issue's path and answer sit.</param>
    /// <returns>Each issue with its field, in order.</returns>
    private List<(ValidationIssue Issue, FieldIdentifier Field)> Paired(
        IReadOnlyList<ValidationIssue> issues, IReadOnlyList<ResolvedField> resolved, string[] paths, int offset)
    {
        var pairs = new List<(ValidationIssue Issue, FieldIdentifier Field)>(issues.Count);
        for (var i = 0; i < issues.Count; i++)
        {
            var at = offset + i;
            pairs.Add((issues[i], resolved[at].ToFieldIdentifier(_model, paths[at])));
        }

        return pairs;
    }

    /// <summary>Writes the one Information-level diagnostic for a validator that cannot report its rules: no required marks from the rules, and no load confirmations.</summary>
    // Information rather than Warning, because an uninspectable validator is a supported
    // configuration and the form validates correctly through it; what it costs is invisible on
    // the page, which is the reason for saying it somewhere. The line names the state rather
    // than the mistake, because the capability test reads the same for a wrapper that dropped
    // the capability as for a validator that never had one.
    private void ReportInspectionUnavailable()
    {
        var model = FriendlyTypeName.Of(typeof(TModel));
        var validator = FriendlyTypeName.Of(_validator.GetType());
        FormidableDiagnostics.Write(
            _logger,
            LogLevel.Information,
            $"Formidable: the validator for {model} ('{validator}') cannot report its own rules. " +
            "Validation is unaffected, but nothing is marked required from the rules, so a " +
            "required indicator and aria-required reach only the fields " +
            "FormidableOptions.RequiredOverride declares required, and a " +
            "DiscloseLoadedValuesAsync load confirms nothing. A validator that wraps another " +
            "keeps what the validator underneath has by deriving from DelegatingModelValidator " +
            "rather than implementing IModelValidator alone; one that is not a FluentValidation " +
            "AbstractValidator has no rules Formidable can read.",
            "Formidable: the validator for {Model} ('{Validator}') cannot report its own rules. " +
            "Validation is unaffected, but nothing is marked required from the rules, so a " +
            "required indicator and aria-required reach only the fields " +
            "FormidableOptions.RequiredOverride declares required, and a " +
            "DiscloseLoadedValuesAsync load confirms nothing. A validator that wraps another " +
            "keeps what the validator underneath has by deriving from DelegatingModelValidator " +
            "rather than implementing IModelValidator alone; one that is not a FluentValidation " +
            "AbstractValidator has no rules Formidable can read.",
            model, validator);
    }

    /// <summary>Writes a Trace line and a logged warning, once per option per engine, when <paramref name="due"/> is a value <see cref="UsableWait"/> does not take as given, naming the option, its value and what the form reads it as.</summary>
    /// <param name="option">The option's name on <see cref="FormidableOptions"/>.</param>
    /// <param name="due">The option's value.</param>
    // Called as the engine is built and at every arm, because the options are read at each use and
    // a value set after the build is first met as its wait starts. One latch serves both calls, so
    // a form misconfigured from the start hears once, at build, and a value changed later is named
    // once, at the first wait it would have started. The latch is per option rather than per value:
    // the note says which values the option takes, and a second unusable value earns no second
    // note. The upper limit is the timer's own, in whole milliseconds, probed on
    // TimeProvider.System; a value the timer truncates to it is usable and is not named.
    private void ReportUnusableDebounce(string option, TimeSpan due)
    {
        if (due == Timeout.InfiniteTimeSpan)
        {
            return;
        }

        var negative = due < TimeSpan.Zero;
        if (!negative && UsableWait(due) is not null)
        {
            return;
        }

        var bit = option == nameof(FormidableOptions.RefreshDebounce) ? RefreshDebounceNamed : LiveDebounceNamed;
        if ((Interlocked.Or(ref _unusableDebouncesNamed, bit) & bit) != 0)
        {
            return;
        }

        var model = FriendlyTypeName.Of(typeof(TModel));
        var value = due.ToString("c", CultureInfo.InvariantCulture);
        if (negative)
        {
            FormidableDiagnostics.Warn(
                _logger,
                $"Formidable: FormidableOptions.{option} is {value}, which the form for {model} cannot " +
                "use as a wait. A negative wait other than Timeout.InfiniteTimeSpan has nothing to " +
                "wait for, so the form treats it as zero: the wait ends at once. Use " +
                "Timeout.InfiniteTimeSpan for a wait that never ends, or a wait from zero up to " +
                "4294967294 milliseconds (49.17:02:47.294).",
                "Formidable: FormidableOptions.{Option} is {Value}, which the form for {Model} cannot " +
                "use as a wait. A negative wait other than Timeout.InfiniteTimeSpan has nothing to " +
                "wait for, so the form treats it as zero: the wait ends at once. Use " +
                "Timeout.InfiniteTimeSpan for a wait that never ends, or a wait from zero up to " +
                "4294967294 milliseconds (49.17:02:47.294).",
                option, value, model);
            return;
        }

        FormidableDiagnostics.Warn(
            _logger,
            $"Formidable: FormidableOptions.{option} is {value}, which the form for {model} cannot " +
            "use as a wait. It is longer than the longest wait the timer takes, 4294967294 " +
            "milliseconds (49.17:02:47.294), so the form treats it as Timeout.InfiniteTimeSpan: the " +
            "wait never ends. Use Timeout.InfiniteTimeSpan for a wait that never ends, or a wait " +
            "from zero up to that limit.",
            "Formidable: FormidableOptions.{Option} is {Value}, which the form for {Model} cannot " +
            "use as a wait. It is longer than the longest wait the timer takes, 4294967294 " +
            "milliseconds (49.17:02:47.294), so the form treats it as Timeout.InfiniteTimeSpan: the " +
            "wait never ends. Use Timeout.InfiniteTimeSpan for a wait that never ends, or a wait " +
            "from zero up to that limit.",
            option, value, model);
    }

    /// <summary>Reads a debounce as the wait the form takes: <see langword="null"/> for one that never passes, zero for any other negative one, the value itself otherwise.</summary>
    /// <param name="configured">The option's value.</param>
    /// <returns><see langword="null"/> for <see cref="Timeout.InfiniteTimeSpan"/> and for a value past <see cref="MaxTimerMilliseconds"/> once truncated to whole milliseconds; <see cref="TimeSpan.Zero"/> for any other negative value; otherwise <paramref name="configured"/>.</returns>
    // The one reading of a debounce. ArmTimer arms nothing for null, and every question of whether
    // a wait can pass (ReAnswerOnItsWay's live-window and validity arms, RefreshArmedByEdit,
    // HandleFieldChanged's never-closing window, the refresh's pending scope) asks here, so the arm
    // and the vouch cannot disagree. A value past the limit is read as never because that is what
    // TimeSpan.MaxValue is set to mean, and armed at the limit instead it would be a 49.7-day wait
    // the vouch counts as on its way. A negative value is read as zero, the reading the timer
    // itself gives a value between -1 ms and zero; a lower one it rejects or reads as never.
    private static TimeSpan? UsableWait(TimeSpan configured)
    {
        if (configured == Timeout.InfiniteTimeSpan)
        {
            return null;
        }

        if (configured < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return (long)configured.TotalMilliseconds > MaxTimerMilliseconds ? null : configured;
    }

    /// <summary>Writes the one-time note for a read of <see cref="IsFormValid"/> while <see cref="FormidableOptions.TrackFormValidity"/> is off: a Trace line and a logged warning.</summary>
    // With tracking off, a Submit button disabled on IsFormValid stays disabled and nothing on the
    // page says why. Once per engine rather than per read, because the read sits on the render
    // path; the exchange keeps two threads reading at once from both writing it.
    private void ReportUntrackedFormValidityRead()
    {
        if (Interlocked.Exchange(ref _untrackedReadNoted, 1) != 0)
        {
            return;
        }

        var model = FriendlyTypeName.Of(typeof(TModel));
        FormidableDiagnostics.Warn(
            _logger,
            $"Formidable: IsFormValid was read on the form for {model} while " +
            "FormidableOptions.TrackFormValidity is off, so it keeps its last answer: false on a " +
            "form that has never tracked. Turn TrackFormValidity on where anything, such as a " +
            "disabled Submit button, depends on IsFormValid.",
            "Formidable: IsFormValid was read on the form for {Model} while " +
            "FormidableOptions.TrackFormValidity is off, so it keeps its last answer: false on a " +
            "form that has never tracked. Turn TrackFormValidity on where anything, such as a " +
            "disabled Submit button, depends on IsFormValid.",
            model);
    }

    /// <summary>Reports one suppressed issue: a Trace line, a logged warning, <see cref="FormidableOptions.SuppressedIssueDiagnostic"/>, and <see cref="FormidableOptions.NeverRegisteredFieldDiagnostic"/> for a field nothing ever registered.</summary>
    /// <param name="issue">The issue that will not show.</param>
    /// <param name="field">The field the issue resolved to, which both callers already hold.</param>
    /// <remarks>
    /// Two sites call it: a submit, for the errors its reveal ledger leaves undisclosed, and
    /// <see cref="ApplyServerIssues(IEnumerable{ValidationIssue})"/>, for an advisory its
    /// visibility answer hides. Other drops are silent: a submit's non-visible advisories, the
    /// live issues <see cref="LiveViewOf"/> filters, and a server error
    /// <see cref="FormidableOptions.DisclosureOverride"/> hides.
    /// </remarks>
    // One place for both sites keeps the three channels from drifting apart. The logged warning
    // needs no wiring on WebAssembly, whose default provider is the browser console. The field
    // is handed in rather than resolved again, so a submit suppressing every row of a walked
    // collection costs no second walk per row.
    private void ReportSuppressed(ValidationIssue issue, FieldIdentifier field)
    {
        var path = DiagnosticPathSanitizer.ForDiagnostic(issue.Path);
        FormidableDiagnostics.Warn(
            _logger,
            $"Formidable: issue at '{path}' is suppressed - nothing renders its field, or a disclosure override answered no.",
            "Formidable: issue at '{Path}' is suppressed - nothing renders its field, or a disclosure override answered no.",
            path);

        // The callbacks receive the issue as received. The sanitized path above is for the two
        // text channels the library writes itself; a callback that writes text of its own owes
        // the path the same treatment, and the options' documentation says so.
        _options.SuppressedIssueDiagnostic?.Invoke(issue);

        if (_options.NeverRegisteredFieldDiagnostic is not null && !Registry.HasEverRegistered(field))
        {
            _options.NeverRegisteredFieldDiagnostic(issue);
        }
    }

    /// <summary>Writes the stale-registration diagnostic for <see cref="FormidableOptions.ReportStaleRegistrations"/>: a Trace line, a logged warning and <see cref="FormidableOptions.StaleRegistrationDiagnostic"/>, in that order.</summary>
    /// <param name="report">The component and the two fields its accessor named, described through <see cref="FormidableComponentBase.DescribeChange"/> as the row-key throw describes them.</param>
    // Beside the other diagnostics, behind one seam every bound component routes through, so the
    // channels cannot drift apart. The names echoed come from the component's own accessor
    // expression (compiler-written member and type names, never a payload's strings), so unlike
    // the suppressed-issue report's path there is nothing for DiagnosticPathSanitizer to
    // neutralize.
    void IStaleRegistrationReporter.Report(StaleRegistrationReport report)
    {
        var component = FriendlyTypeName.Of(report.ComponentType);
        var change = FormidableComponentBase.DescribeChange(report.RegisteredField, report.CurrentField);
        var fix = FormidableComponentBase.DescribeIndexedRowFix(report.RegisteredField, report.CurrentField) ??
            "Key the component by the owning object (@key=\"item\" on the element the loop " +
            "renders) so a replacement rebuilds it.";
        FormidableDiagnostics.Warn(
            _logger,
            $"Formidable: {component} {change}, without having been rebuilt in between - its " +
            "registration, element id, aria attributes and messages stay with the field it " +
            $"registered. {fix} (Reported by " +
            "FormidableOptions.ReportStaleRegistrations; FormidableOptions.VerifyRowKeys throws " +
            "for this instead.)",
            "Formidable: {Component} {Change}, without having been rebuilt in between - its " +
            "registration, element id, aria attributes and messages stay with the field it " +
            "registered. {Fix} (Reported by " +
            "FormidableOptions.ReportStaleRegistrations; FormidableOptions.VerifyRowKeys throws " +
            "for this instead.)",
            component, change, fix);

        // The callback receives the identifiers as the component holds them; the composed text
        // above is the library's own two channels. A page rendering them encodes as any Blazor
        // render does.
        _options.StaleRegistrationDiagnostic?.Invoke(report);
    }

    /// <summary>Whether <paramref name="issue"/> may show for <paramref name="field"/>: <see cref="FormidableOptions.DisclosureOverride"/>'s answer when it gives one, asked per issue at every read, else whether the field is rendered.</summary>
    /// <param name="issue">The issue.</param>
    /// <param name="field">The field it resolved to.</param>
    /// <returns><see langword="true"/> when the override says so, or says nothing and <see cref="IsRendered"/> holds.</returns>
    private bool IsVisible(ValidationIssue issue, FieldIdentifier field)
    {
        var overridden = _options.DisclosureOverride?.Invoke(issue);
        if (overridden is not null)
        {
            return overridden.Value;
        }

        return IsRendered(field);
    }

    /// <summary>Whether <paramref name="field"/> is the model-level field or is registered, kept registrations included.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> when the page shows somewhere the field's issues could be read.</returns>
    // The registration half of IsVisible, shared with OnRenderedFieldsChanged through HasDeparted
    // so the two cannot disagree about what having left the page means. The model-level field's
    // element is the form's own, on the page as long as the form is, and it never registers.
    private bool IsRendered(FieldIdentifier field) =>
        field.Equals(ModelLevelField) || Registry.IsRegistered(field);

    /// <summary>Whether <paramref name="field"/> has left the page: something registered it once and nothing renders it any longer.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> for a departed field; <see langword="false"/> for one nothing ever registered, which has not left because it never arrived.</returns>
    // The engagement lifetime's own test, and deliberately not IsRendered's negation: under the
    // default policy a never-registered field's live verdict is what the native-interop bridge
    // keeps, and an anchor-free native input registers nothing at any point, so a prune reading
    // the two states as one would retract its error the first time anything else on the page
    // registered or unregistered. Disclosure asks IsVisible instead: not whether the field ever
    // arrived, but whether the page shows somewhere its issue could be read at this moment.
    private bool HasDeparted(FieldIdentifier field) =>
        Registry.HasEverRegistered(field) && !IsRendered(field);

    /// <summary>Whether <paramref name="field"/> has left the page and is not engaged, which makes it a field no live check is owed to.</summary>
    /// <param name="field">The field.</param>
    /// <returns><see langword="true"/> for a departed field that is not engaged; <see langword="false"/> for a field on the page, one nothing ever registered, or a departed one still engaged.</returns>
    // The one test that drops a field from the open live window, from the record of what a running
    // submit or load displaced (both in OnRenderedFieldsChanged) and from what the end of that pass
    // gives back (GiveBack). A departed field the override keeps engaged (KeptByOverride) keeps its
    // check: dropped, the value committed before it left would go unchecked, and the message the
    // override keeps would describe a value the field no longer holds. A field Forget took out of
    // the engaged set keeps its check while it is on the page, because that check is what answers
    // the other engaged fields, and loses it once it has left.
    private bool LeftAndNotEngaged(FieldIdentifier field) =>
        HasDeparted(field) && !_engagedFields.Contains(field);

    /// <summary>Which of the departed <paramref name="departed"/> fields stay engaged: under <see cref="LiveIssueDisclosure.EngagedAndVisible"/>, each whose live view shows an issue whose path still resolves to it.</summary>
    /// <param name="departed">Engaged fields that have left the page.</param>
    /// <returns>The fields whose live message shows and still describes them; <see langword="null"/> under any other policy, or when no departed field's view shows an issue.</returns>
    // Every departed field's shown issues are resolved in one call (ResolveAll).
    private HashSet<FieldIdentifier>? KeptByOverride(List<FieldIdentifier> departed)
    {
        if (_options.LiveDisclosure != LiveIssueDisclosure.EngagedAndVisible)
        {
            return null;
        }

        var owners = new List<FieldIdentifier>();
        var shown = new List<ValidationIssue>();
        foreach (var field in departed)
        {
            if (_liveVerdicts.TryGetValue(field, out var filed) && LiveViewOf(field, filed) is { } view)
            {
                foreach (var issue in view)
                {
                    owners.Add(field);
                    shown.Add(issue);
                }
            }
        }

        if (shown.Count == 0)
        {
            return null;
        }

        var kept = new HashSet<FieldIdentifier>();
        var resolved = ResolveIssues(shown);
        for (var i = 0; i < resolved.Length; i++)
        {
            if (resolved[i].Equals(owners[i]))
            {
                kept.Add(owners[i]);
            }
        }

        return kept;
    }

    /// <summary>The advisories whose field may show, grouped by field.</summary>
    /// <param name="advisories">A submit's advisories with the fields they resolved to; both branches of <see cref="ValidateForSubmitAsync"/> use it alike.</param>
    /// <returns>Each visible field's advisories, in report order.</returns>
    private Dictionary<FieldIdentifier, List<ValidationIssue>> ResolveVisibleAdvisories(
        List<(ValidationIssue Issue, FieldIdentifier Field)> advisories) =>
        GroupByResolvedField(advisories.Where(x => IsVisible(x.Issue, x.Field)));

    /// <summary>Groups issues whose field the caller has already resolved, keeping each field's arrival order.</summary>
    /// <param name="resolved">The issues paired with their fields.</param>
    /// <returns>Each field's issues.</returns>
    // The caller resolves every issue it groups in one call (ResolveEach) and keeps the pairs
    // where it has its own use for them (a visibility filter, a reveal-ledger union), so no issue
    // is resolved twice.
    private static Dictionary<FieldIdentifier, List<ValidationIssue>> GroupByResolvedField(
        IEnumerable<(ValidationIssue Issue, FieldIdentifier Field)> resolved)
    {
        var grouped = new Dictionary<FieldIdentifier, List<ValidationIssue>>();

        foreach (var (issue, field) in resolved)
        {
            if (!grouped.TryGetValue(field, out var forField))
            {
                grouped[field] = forField = [];
            }

            forField.Add(issue);
        }

        return grouped;
    }

    /// <summary>Splits field-grouped issues into their error and advisory projections, keeping each field's order.</summary>
    /// <param name="byField">The issues grouped by field.</param>
    /// <returns>The errors and the advisories, each grouped by field; a field with none of a kind has no entry on that side.</returns>
    // A severity filter and a field filter commute over one fixed issue order, so this equals
    // grouping the report's errors and its remainder separately without resolving any issue
    // twice.
    private static (Dictionary<FieldIdentifier, List<ValidationIssue>> Errors, Dictionary<FieldIdentifier, List<ValidationIssue>> Advisories)
        SplitBySeverity(Dictionary<FieldIdentifier, List<ValidationIssue>> byField)
    {
        var errors = new Dictionary<FieldIdentifier, List<ValidationIssue>>();
        var advisories = new Dictionary<FieldIdentifier, List<ValidationIssue>>();

        foreach (var (field, issues) in byField)
        {
            List<ValidationIssue>? fieldErrors = null;
            List<ValidationIssue>? fieldAdvisories = null;
            foreach (var issue in issues)
            {
                if (issue.Severity == ValidationSeverity.Error)
                {
                    (fieldErrors ??= []).Add(issue);
                }
                else
                {
                    (fieldAdvisories ??= []).Add(issue);
                }
            }

            if (fieldErrors is not null)
            {
                errors[field] = fieldErrors;
            }

            if (fieldAdvisories is not null)
            {
                advisories[field] = fieldAdvisories;
            }
        }

        return (errors, advisories);
    }

    /// <summary>Rebuilds the <see cref="ValidationMessageStore"/> from the fault issue, the submit-error view and the live errors not already showing, then notifies.</summary>
    // The EditContext API takes writes, so the projection runs at every round that moves what the
    // store projects, and the store between rebuilds is what the views said the last time a
    // source moved. Those rounds: a pass's verdict apply, a server apply, a fault report, a
    // Forget call that removed anything or moved the gate, a departure that dropped a filed
    // verdict, a field-set change that turns the gate on or off through the visibility of a
    // revealed field or a server error's field, a field-set change that took down a gate the store
    // still carries, and under EngagedAndVisible a field-set change with verdicts standing. The
    // gate issue enters the store here alone, so _storeShowsGate is written here alone. A hold
    // starting or stopping, before the first answered submit or server apply, on a field that is
    // engaged, has an issue filed and has not departed rewrites that field's entries alone
    // (PatchStoreFor, from OnHeldStateChanged). A round that moves only a pass's own state or the
    // submit coverage notifies without rebuilding (PublishPassStateAsync, and the validity probe's
    // ends).
    private void RebuildStore()
    {
        _store.Clear();
        _storeShowsGate = GateActive;

        if (_faultIssue is not null)
        {
            _store.Add(ModelLevelField, _faultIssue.Message);
        }

        foreach (var (field, issues) in SubmitErrorEntries(_storeShowsGate))
        {
            foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
            {
                _store.Add(field, issue.Message);
            }
        }

        foreach (var (field, issues) in LiveEntries())
        {
            AddLiveErrors(field, issues);
        }

        EditContext.NotifyValidationStateChanged();
        NotifyStateChanged();
    }

    /// <summary>Rewrites one field's entries in the <see cref="ValidationMessageStore"/> from its live view and leaves every other field's as they stand, without notifying.</summary>
    /// <param name="field">The field whose held state flipped.</param>
    // Called only before the first answered submit or server apply. Until then every submit view
    // is empty: the reveal ledgers and the server store fill only in a submit's verdict apply and
    // in ApplyServerIssues, and both set HasSubmitted first. The fault issue sits on the
    // model-level field, which no kit component registers. So a field's whole share of a rebuild
    // is its live errors, and this writes exactly that share, through the loop RebuildStore uses.
    private void PatchStoreFor(FieldIdentifier field)
    {
        _store.Clear(field);
        if (LiveIssuesFor(field) is { } live)
        {
            AddLiveErrors(field, live);
        }
    }

    /// <summary>Adds one field's live errors to the <see cref="ValidationMessageStore"/>, leaving out any whose message the field's submit-error view already shows.</summary>
    /// <param name="field">The field.</param>
    /// <param name="issues">The field's live view.</param>
    // Deliberately not the shadow rule the issue reads share: the against-list here is this
    // field's submit issues alone and never grows, so two live errors carrying the same message
    // both reach the store, where ExceptShadowed would collapse them to one. The store is the
    // interop surface a native ValidationMessage/ValidationSummary renders straight out, so
    // narrowing the merge here would change what those components show rather than what an
    // engine read returns.
    private void AddLiveErrors(FieldIdentifier field, List<ValidationIssue> issues)
    {
        var existing = SubmitErrorsFor(field);
        foreach (var issue in issues.Where(i => i.Severity == ValidationSeverity.Error))
        {
            if (existing is null || !existing.Any(s => s.Message == issue.Message))
            {
                _store.Add(field, issue.Message);
            }
        }
    }

    /// <summary>Publishes a state change, naming the fields whose view moved: through the root's relay as one render batch where one is attached, else straight to the handlers.</summary>
    private void NotifyStateChanged()
    {
        if (_disposed)
        {
            // The raise reaches no handler once disposed, so the diff would be work for nothing.
            return;
        }

        var args = DescribeChange();
        if (_relay is { } relay)
        {
            relay.Publish(args);
            return;
        }

        ((IStateChangedPublisher)this).RaiseStateChanged(args);
    }

    /// <summary>Names the fields whose view moved since the last publish, and whether a form-level value did, then keeps the views of the fields the engine still holds as the next publish's baseline.</summary>
    /// <returns>The arguments for this publish.</returns>
    // One self-contained diff through the same reads the components render from, in place of
    // dirty tracking across every store: a field's view is GetFieldState plus GetIssues, which is
    // exactly what a FormidableField hands its ChildContent and what the inputs and messages
    // draw. The key set is every field the engine holds anything for; a message-only field
    // nothing registers is reached through the issue stores, which is what the key-set test pins.
    // A field the baseline lacks is compared against DefaultView. A field the baseline holds and
    // nothing live does any more is compared once more, so the publish that lets it go still
    // names its last move, and is then dropped: the baseline is bounded by what the engine holds,
    // where keeping every field once seen would grow it by every row a page ever rendered and
    // charge a state read per dead field at every later publish. Nothing the kit renders draws a
    // dropped field (a component registers its field; a message needs a verdict), so a view that
    // moves while nothing holds the field goes unnamed, as a never-held field's does. A dropped
    // field that returns is compared against DefaultView again and may be named once more than
    // its view warrants: a render for a component that has just mounted, never a stale one.
    private FormidableStateChangedEventArgs DescribeChange()
    {
        var keys = ViewKeys();
        var changed = new HashSet<FieldIdentifier>();
        var next = new Dictionary<FieldIdentifier, FieldView>(keys.Count);
        foreach (var field in keys)
        {
            var view = CurrentView(field);
            next[field] = view;
            if (!_publishedViews.TryGetValue(field, out var previous))
            {
                previous = DefaultView;
            }

            if (previous != view)
            {
                changed.Add(field);
            }
        }

        foreach (var (field, previous) in _publishedViews)
        {
            if (!keys.Contains(field) && previous != CurrentView(field))
            {
                changed.Add(field);
            }
        }

        var formChanged = !ReferenceEquals(_publishedOrder, _fieldOrder)
            || _publishedIsFormValid != _isFormValid
            || _publishedIsValidating != IsValidating
            || _publishedIsSubmitting != IsSubmitting
            || _publishedHasSubmitted != HasSubmitted
            || _submitScopeMovedSincePublish;

        _publishedViews = next;
        _publishedOrder = _fieldOrder;
        _publishedIsFormValid = _isFormValid;
        _publishedIsValidating = IsValidating;
        _publishedIsSubmitting = IsSubmitting;
        _publishedHasSubmitted = HasSubmitted;
        _submitScopeMovedSincePublish = false;

        return new FormidableStateChangedEventArgs { ChangedFields = changed, FormChanged = formChanged };
    }

    /// <summary>Every field the engine holds anything for: the fields <see cref="DescribeChange"/> compares at each publish.</summary>
    /// <returns>A new set: the registered, touched and engaged fields, every field a verdict or server issue names, the running check's scope unless it is a submit's, and the model-level field.</returns>
    private HashSet<FieldIdentifier> ViewKeys()
    {
        var keys = new HashSet<FieldIdentifier>(Registry.RegisteredFields);
        keys.UnionWith(_touched);
        keys.UnionWith(_engagedFields);
        keys.UnionWith(_liveVerdicts.Keys);
        keys.UnionWith(_submitVerdictErrors.Keys);
        keys.UnionWith(_submitVerdictAdvisories.Keys);
        keys.UnionWith(_serverErrors.Keys);
        keys.UnionWith(_serverAdvisories.Keys);

        // A submit's scope stays out: it lists every field the submit profile declares, rows the
        // page never rendered included. A field nothing else holds has its pending state move
        // with FormChanged, as FormidableStateChangedEventArgs tells a handler: IsValidating
        // moves as the submit starts and ends, and the scope's own moves while it runs.
        if (_validatingScope is not null && _currentPass?.Kind != PassKind.Submit)
        {
            keys.UnionWith(_validatingScope);
        }

        keys.Add(ModelLevelField);
        return keys;
    }

#if NET11_0_OR_GREATER
    /// <summary>Publishes when Blazor's own async state for a field the engine holds has moved since it last looked: a check that started, ended or threw.</summary>
    /// <param name="sender">The edit context; not read.</param>
    /// <param name="e">The notification's arguments; not read.</param>
    // A kit input, FormidableField and every other surface reading GetFieldState redraw only on the
    // engine's publish, and an async validator registered on the EditContext tells the engine
    // nothing. Blazor raises this notification as such a check starts, ends, throws or is cancelled,
    // so the publish follows it and names each field whose view moved, as a native input redraws
    // on the notification itself. The engine raises the notification too, around its own
    // publishes, and those move no Blazor state. One still publishes: a notification that comes as
    // the engine's fields grow onto one Blazor is checking (a reply's error on it, say) finds the
    // pending set moved, and of its publish and the engine's own, the later names nothing new.
    // Telling those apart from Blazor's own notifications would miss a check starting on a field
    // registered since the last one, which no publish of the engine's has named.
    private void HandleValidationStateChanged(object? sender, ValidationStateChangedEventArgs e)
    {
        if (!_disposed && BlazorFieldStateMoved())
        {
            NotifyStateChanged();
        }
    }

    /// <summary>Reads which of the engine's fields Blazor reports pending and which faulted, and keeps both for the next look.</summary>
    /// <returns><see langword="true"/> when either set differs from the last look's.</returns>
    // Over the fields a publish compares (ViewKeys), so a move here is one the diff can name. Each
    // look builds that key set, as each publish does, and asks two lookups per field; the pending
    // and faulted sets stay null while Blazor reports nothing, which is every form with no async
    // validator of Blazor's own.
    private bool BlazorFieldStateMoved()
    {
        HashSet<FieldIdentifier>? pending = null;
        HashSet<FieldIdentifier>? faulted = null;
        foreach (var field in ViewKeys())
        {
            if (EditContext.IsValidationPending(field))
            {
                (pending ??= []).Add(field);
            }

            if (EditContext.IsValidationFaulted(field))
            {
                (faulted ??= []).Add(field);
            }
        }

        var moved = !SameFields(pending, _blazorPendingFields) || !SameFields(faulted, _blazorFaultedFields);
        _blazorPendingFields = pending;
        _blazorFaultedFields = faulted;
        return moved;

        static bool SameFields(HashSet<FieldIdentifier>? now, HashSet<FieldIdentifier>? before) =>
            (now?.Count ?? 0) == (before?.Count ?? 0) && (now is null || before is null || now.SetEquals(before));
    }
#endif

    /// <summary>The field's view as the kit would draw it at this moment: its state and its messages.</summary>
    /// <param name="field">The field.</param>
    /// <returns>What <see cref="DescribeChange"/> compares and keeps.</returns>
    private FieldView CurrentView(FieldIdentifier field) => new(GetFieldState(field), IssueText(field));

    /// <summary>The field's messages as one comparable string: severity and text per issue, in the order <see cref="GetIssues"/> lists them.</summary>
    /// <param name="field">The field.</param>
    /// <returns>The empty string for a field with no issue.</returns>
    private string IssueText(FieldIdentifier field)
    {
        var issues = GetIssues(field);
        if (issues.Count == 0)
        {
            return string.Empty;
        }

        var text = new System.Text.StringBuilder();
        foreach (var issue in issues)
        {
            text.Append((int)issue.Severity).Append(':').Append(issue.Message).Append('\u001f');
        }

        return text.ToString();
    }

    void IStateChangedPublisher.AttachRelay(StateChangedRelay relay) => _relay = relay;

    void IStateChangedPublisher.DetachRelay(StateChangedRelay relay)
    {
        if (ReferenceEquals(_relay, relay))
        {
            _relay = null;
        }
    }

    void IStateChangedPublisher.RaiseStateChanged(FormidableStateChangedEventArgs args)
    {
        if (!_disposed)
        {
            StateChanged?.Invoke(this, args);
        }
    }

    /// <inheritdoc />
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <exception cref="ObjectDisposedException">The engine was disposed; the returned task faults with it. The model is still normalized under <see cref="FormidableOptions.NormalizeOnSubmit"/> before it does, and no rule runs.</exception>
    /// <returns>The outcome; a pass a newer submit or load, or the engine's disposal, displaced reports blocked with an empty summary, its report empty when the validator honoured the cancellation and its own otherwise, as does a submit edited during each of its three checks whose last check found no error, with that check's report; a check a rule failure ended reports blocked with the exception as <see cref="SubmitOutcome.Fault"/>, unless a newer submit or load had taken its place, and then as a displaced submit does.</returns>
    public async Task<SubmitOutcome> ValidateForSubmitAsync(CancellationToken cancellationToken = default)
    {
        NormalizeForSubmit();

        // Written once, by the landing: a check an edit outdated writes nothing, and the pass
        // checks again (see RunPassAsync), so these always describe the check that answered.
        var canProceed = false;
        var summary = new List<string>();
        Exception? fault = null;
        var faultFiled = false;
        var profile = _options.SubmitProfile;

        var passReport = await RunPassAsync(
            PassKind.Submit,
            profile,
            cancellationToken,
            () => SubmitPendingScope(profile),
            (report, beganAtEditStamp) =>
            {
                HasSubmitted = true;
                _submitAnswered = true;

                // Both branches below replace the stored answer, so this is recorded first: the
                // summary's gate read at the end then sees the held-back set this answer leaves.
                RecordSubmitAnswer(beganAtEditStamp);

                // Submit takes the live channel over wholesale: every engaged field's verdict is
                // this report's. The engaged set itself stands: a submit neither engages a field
                // nor disengages one, whichever route put it there — so the first post-submit
                // live pass re-answers every engaged field.
                _liveVerdicts.Clear();

                // The server's answer has already been cleared by the time this runs, when this
                // submit began after it (see SupersedesServerAnswer), both branches alike. A
                // client rule that fails the same way keeps its message showing through the
                // client's own answer.

                // Submit already IS the whole-model SubmitProfile validation IsFormValid tracks —
                // adopting it here means a disable-submit button reflects the submit's own answer
                // the instant it lands, rather than waiting on the next field-change probe, unless
                // an edit made while it ran has outdated that answer.
                AdoptFormValidity(report, beganAtEditStamp);

                if (report.IsValid)
                {
                    // No error-severity issues, so nothing blocks the submit - but the report can
                    // still carry warnings/infos (e.g. an error-free field with an advisory-severity
                    // rule). Warning lifetime is symmetric with errors: submit is the disclosure
                    // event regardless of which severity it reveals, so advisories are captured here
                    // exactly as the invalid branch below captures them, even though there is no
                    // error to pair them with. A successful submit is also the one event that
                    // resets the reveal ledgers: errors un-reveal wholesale, advisories re-freeze
                    // to the fresh sites.
                    canProceed = true;
                    _submitVerdictErrors = [];
                    _revealedErrorFields.Clear();
                    _gateArmed = false;

                    _submitVerdictAdvisories = ResolveVisibleAdvisories(ResolveEach(report.Advisories));
                    _revealedAdvisoryFields.Clear();
                    _revealedAdvisoryFields.UnionWith(_submitVerdictAdvisories.Keys);
                }
                else
                {
                    var (resolvedErrors, resolvedAdvisories) = ResolveEach(report);

                    // Reveal is field-granular, and the ledger unions first so everything below
                    // answers from the state the views will actually read. An issue whose own
                    // visibility answer is yes — registration, or an override saying so —
                    // reveals its FIELD; a field an earlier blocked submit or a server apply
                    // revealed is watched already. A revealed field's errors then disclose
                    // whole: the view carries no per-issue filter, so an issue an override
                    // answered no for still shows beside the sibling that revealed their shared
                    // field. The override's authority is over revealing, not over filtering a
                    // revealed field's answer.
                    _revealedErrorFields.UnionWith(
                        resolvedErrors.Where(x => IsVisible(x.Issue, x.Field)).Select(x => x.Field));

                    // A field an apply held back shows none of its client errors, so it discloses
                    // none here either: the summary leaves it out, and the gate's arming below
                    // does not count its errors as on screen. The set survives this landing only
                    // when an edit outdated the answer after every restart.
                    var disclosed = resolvedErrors
                        .Where(x => ClientErrorsShown(x.Field))
                        .ToList();

                    // Suppressed means the views will not show it — the same post-union ledger
                    // read they answer from, so the diagnostic can never name an issue that is
                    // in fact on screen. Once per suppressed issue per submit, as ever. A
                    // held-back field is not suppressed: a newer answer shows it, so the
                    // diagnostic, which names a field nothing renders, leaves it out.
                    foreach (var suppressed in resolvedErrors
                        .Where(x => !_revealedErrorFields.Contains(x.Field)))
                    {
                        ReportSuppressed(suppressed.Issue, suppressed.Field);
                    }

                    // The full resolved answer is the channel's source; the ledger is what the
                    // view reads it through. Arming asks what is on screen: a blocked submit
                    // whose disclosed errors all sit on fields IsVisible fails now (none at all,
                    // or only fields an earlier submit revealed that have since left the page)
                    // is the case the defensive gate explains. The views synthesize its
                    // form-level issue for as long as GateActive holds. There is no entry to
                    // write, so there is no entry a refresh can delete.
                    _submitVerdictErrors = GroupByResolvedField(resolvedErrors);
                    _gateArmed = !disclosed.Any(x => IsVisible(x.Issue, x.Field));

                    // Advisory sites are not necessarily error sites: a visible field can carry a
                    // warning while passing every error rule. The advisory ledger unions the same
                    // way the error ledger does, so a field once shown a warning keeps that
                    // warning refreshed across later submits that found it momentarily clean.
                    _submitVerdictAdvisories = ResolveVisibleAdvisories(resolvedAdvisories);
                    _revealedAdvisoryFields.UnionWith(_submitVerdictAdvisories.Keys);

                    // The summary names what the submit view shows as this submit lands: its own
                    // disclosed errors first, in report order, then a server reply's errors on
                    // fields its own do not already name, so a field both sides flag is listed
                    // once, under the client's display name. A reply only stands here when it
                    // arrived while this submit ran (see SupersedesServerAnswer). The gate's own
                    // entry is listed under the model-level name only while the gate shows, which
                    // is never beside a server error on a field on screen. Every entry names the
                    // model level the same way, because each is naming the same nameless thing: an
                    // issue that resolved to no field of its own.
                    var modelLevelName = _options.ModelLevelDisplayName;
                    string NameOf(ValidationIssue issue) => IssueDisplayName.Resolve(issue, modelLevelName);

                    var named = disclosed.Select(x => x.Field).ToHashSet();
                    summary = disclosed
                        .Select(x => NameOf(x.Issue))
                        .Concat(_serverErrors
                            .Where(entry => !named.Contains(entry.Key))
                            .SelectMany(entry => entry.Value)
                            .Select(NameOf))
                        .Distinct()
                        .ToList();
                    if (GateActive)
                    {
                        summary.Add(modelLevelName);
                    }
                }
            },
            (exception, filed) =>
            {
                fault = exception;
                faultFiled = filed;
            }).ConfigureAwait(false);

        // A rule failure blocks the submit, and the outcome carries what was thrown along with the
        // fault message's model-level name, as the gate's is listed. A submit a newer check had
        // already displaced filed no message, so it reports as any displaced submit does, and only
        // the event and the warning record its exception: a page that reacts to the outcome's
        // fault would otherwise speak of a check the visitor never saw, after the newer one saved.
        if (fault is not null && faultFiled)
        {
            return new SubmitOutcome(false, ValidationReport.Empty, [_options.ModelLevelDisplayName])
            {
                Fault = fault,
            };
        }

        // No report at all means the pass was superseded before one existed — report blocked
        // quietly. A pass superseded at the verdict dispatch has a report but never ran the writes
        // above, so the untouched locals are what it has to say: blocked, with nothing to point at.
        // So does a passing answer that edits kept outdating through every restart: the model now
        // holds values no check has answered, so nothing may proceed on it.
        return passReport is null
            ? new SubmitOutcome(false, ValidationReport.Empty, [])
            : new SubmitOutcome(canProceed, passReport, summary);
    }

    /// <summary>Normalizes the model under <see cref="FormidableOptions.NormalizeOnSubmit"/>, before a submit's check reads it.</summary>
    // Mirrors the AspNetCore filters: normalize before the profile runs, not after, so the
    // profile - and the messages a blocked submit re-discloses - answer for the same normalized
    // values the model is left holding once the submit returns. A submit that checks again
    // normalizes again first, because the edit that outdated its answer can bring a value the
    // first normalization never saw.
    private void NormalizeForSubmit()
    {
        if (_options.NormalizeOnSubmit)
        {
            (_model as INormalizableModel)?.Normalize();
        }
    }

    /// <inheritdoc />
    // The two readings the marked apply compares, taken on the renderer's synchronization context
    // where both move: the edit stamp, and the verdict store's generation, which only a
    // rendered-field-set change moves. The engine's mark token stands for the reset, since a reset
    // builds a new engine whose stamps start again from zero.
    public ServerRequestMark MarkServerRequest() => new(_markToken, _editStamp, _verdictStore.Generation);

    /// <inheritdoc />
    // The test the marked apply drops a reply by, whose comment gives each part's reason: this
    // engine's token, both readings where the mark found them, and the engine not disposed. The
    // default mark carries no token, so it is never current. It reads nothing else and writes
    // nothing.
    public bool IsCurrent(ServerRequestMark mark) =>
        !_disposed
        && ReferenceEquals(mark.Owner, _markToken)
        && mark.EditStamp == _editStamp
        && mark.Generation == _verdictStore.Generation;

    /// <inheritdoc />
    /// <param name="issues">The server's issues for the marked request.</param>
    /// <param name="sentAt">The mark taken as the request was sent.</param>
    /// <returns><see langword="true"/> when the reply was applied; <see langword="false"/> when it was dropped.</returns>
    // Dropped exactly when the mark is no longer current (IsCurrent): an edit since the mark, a
    // Forget call that names a field, or a load, each of which moves the edit stamp; a
    // rendered-field-set change, which moves the generation; or a mark another engine took. A field
    // arriving drops the reply as a field leaving does, which is wider than the refresh rule in
    // SupersedesServerAnswer, where a field arriving leaves an applied reply standing. The two
    // answer different questions. This one asks whether the reply was computed for the form as it
    // stands, and a reply to a request sent before the page's fields changed was not. That one asks
    // whether a re-check knows more than a reply already applied to this form. A disposed engine
    // drops its own marks too, since a page that held it across a reset is applying to a form no
    // longer on the page. The test reads nothing else and writes nothing, so a dropped reply leaves
    // every source, the message store, focus and both events exactly as they were. The default mark
    // carries no token, so it is never current, and it applies as the unmarked overload does.
    public bool ApplyServerIssues(IEnumerable<ValidationIssue> issues, ServerRequestMark sentAt)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (!sentAt.IsDefault && !IsCurrent(sentAt))
        {
            return false;
        }

        ApplyServerIssues(issues);
        return true;
    }

    /// <inheritdoc />
    /// <param name="issues">The server's current issues.</param>
    public void ApplyServerIssues(IEnumerable<ValidationIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);

        // The reply is read once and its paths resolved in one call (ResolveAll). The new server
        // stores are then built apart from the engine's, and every consumer callback the apply
        // raises is asked as they are: the disclosure override, the diagnostics a dropped advisory
        // reports through, and the override again as the gate asks whether an error is on screen.
        // All of it happens before anything is written, so a reply that throws as it is read, a
        // path the introspector throws on, or a callback that throws leaves the engine as it was.
        ValidationIssue[] reply = [.. issues];
        var replyFields = ResolveIssues(reply);
        var errors = new Dictionary<FieldIdentifier, List<ValidationIssue>>();
        var advisories = new Dictionary<FieldIdentifier, List<ValidationIssue>>();
        var landing = new List<(ValidationIssue Issue, FieldIdentifier Field)>(reply.Length);

        for (var at = 0; at < reply.Length; at++)
        {
            var issue = reply[at];
            var field = replyFields[at];

            if (issue.Severity == ValidationSeverity.Error)
            {
                // Server-declared errors bypass the registry rather than defer to it: the server
                // judged what was actually submitted, and a verdict that blocks the save has to
                // reach the user whether or not the client happened to render the field. Only an
                // explicit override hides one. Where none of the reply's errors is on a field on
                // screen, the gate armed below explains the block.
                if (_options.DisclosureOverride?.Invoke(issue) == false)
                {
                    continue;
                }
            }
            else if (!IsVisible(issue, field))
            {
                // An advisory blocks nothing, so it follows the same disclosure rule the client's
                // own advisories follow rather than the bypass above. Nowhere to render it means it
                // is not shown, the diagnostic names the registration that would have shown it —
                // once per suppressed issue per apply, since a suppressed advisory is never
                // stored — and no defensive gate stands in for it either: that gate exists
                // because a hidden error would otherwise fail a submit silently, and an advisory
                // fails nothing.
                ReportSuppressed(issue, field);
                continue;
            }

            // A payload can carry the same sentence twice at the same severity; a reader has no
            // use for it twice, so the second copy folds into the first exactly as the views fold
            // a server copy into a client one.
            var channel = issue.Severity == ValidationSeverity.Error ? errors : advisories;
            if (!channel.TryGetValue(field, out var forField))
            {
                channel[field] = forField = [];
            }

            if (!forField.Any(i => SameMessageAndSeverity(i, issue)))
            {
                forField.Add(issue);
            }

            landing.Add((issue, field));
        }

        // A reply that landed errors, none of them on a field on screen, arms the gate as a
        // blocked submit with nothing on screen does: a summary lists those errors, but on a form
        // with no summary nothing else would say why the save was refused. Asked per issue, the
        // test a blocked submit's arming asks. It never disarms: only a submit does that.
        var armsGate = errors.Count > 0
            && !errors.Any(entry => entry.Value.Any(error => IsVisible(error, entry.Key)));

        HasSubmitted = true;

        // A verdict has arrived, so the caveat that the last one was incomplete has nothing left
        // to qualify. Unconditional on purpose, and it is one of only two places the fault issue
        // is cleared: the client may still be faulting, and a pass may never run again on a form
        // the server alone judges, so waiting for a clean pass would leave the caveat standing
        // over an answer that superseded it. Whether the client had faulted is read for the
        // re-check below, which would run the validator that was still throwing, from the record
        // no apply clears: an earlier reply has cleared the fault issue, and a probe files none.
        var clientFaulted = _lastCheckFaulted;
        _faultIssue = null;

        // The payload is the server's CURRENT verdict, not an addition to its last one: replacing
        // it is swapping the server source wholesale. The client's own answer lives in its own
        // source and is untouched — an identical client message keeps showing through the client
        // view, because the views merge client-first and drop the server's same-text copy.
        _serverErrors.Clear();
        _serverAdvisories.Clear();
        foreach (var (field, forField) in errors)
        {
            _serverErrors.Add(field, forField);
        }

        foreach (var (field, forField) in advisories)
        {
            _serverAdvisories.Add(field, forField);
        }

        // Read beside the swap, on the renderer's synchronization context this method requires,
        // which is where all three move: a pass that took these readings or earlier ones knows
        // nothing this answer does not.
        _serverAnswerVersion = _version;
        _serverAnswerEditStamp = _editStamp;
        _serverAnswerDepartures = _departures;

        // Whether the stored client answer is older than the latest edit, so that what it says
        // of a field this apply reveals may be about a value the field no longer holds.
        var clientStale = _submitAnswerEditStamp != _editStamp;
        var landed = landing.Count > 0;

        foreach (var (issue, field) in landing)
        {
            // A server apply is a disclosure event: it only ever unions, so the ledger takes the
            // field in and the views watch it from here until the form passes or resets, or the
            // page forgets the field — the client's own last answer for it included, unless that
            // answer is older than the latest edit. Then the field joins the held-back set, and its
            // submit view shows the server's answer alone until an answer for the values as they
            // stand replaces the stored one; a field the ledgers already reveal for this kind of
            // issue, and not held back, keeps its client answer. The hold is the whole field's
            // while the test is per issue, so a field revealed as an advisory site but not as an
            // error site loses its client warning when the reply brings it an error. The two
            // ledgers are separate because the two channels reveal independently: a field can be an
            // advisory site without ever having been an error site, and keeps its advisory
            // refreshed either way.
            var shownBefore = issue.Severity == ValidationSeverity.Error
                ? ClientErrorsShown(field)
                : ClientAdvisoriesShown(field);
            (issue.Severity == ValidationSeverity.Error ? _revealedErrorFields : _revealedAdvisoryFields)
                .Add(field);
            if (clientStale && !shownBefore)
            {
                _heldBackFields.Add(field);
            }
        }

        if (armsGate)
        {
            _gateArmed = true;
        }

        // The arm sits in a finally: a handler that throws as the rebuild publishes the reply has
        // already seen the held-back set, and without the re-check those fields would show the
        // server's answer alone until the next edit, submit or load. The rebuild's publish counts
        // the arm that follows it when the arm's own guards say it will happen (see
        // _reAnswerArmsBeforeReturn).
        var outerPromise = _reAnswerArmsBeforeReturn;
        _reAnswerArmsBeforeReturn = outerPromise || (landed && HeldBackRecheckArms(clientFaulted));
        try
        {
            RebuildStore();
        }
        finally
        {
            _reAnswerArmsBeforeReturn = outerPromise;
            if (landed)
            {
                RecheckHeldBackAnswers(clientFaulted);
            }
        }
    }

    /// <summary>Whether the held-back set's re-check is due: the set holds fields, the client had not faulted, the engine lives, no refresh is armed or deferred, nothing on its way answers the latest edit, and the wait passes.</summary>
    /// <param name="clientFaulted">Whether the client's last check faulted, which the re-check would only repeat.</param>
    /// <returns><see langword="true"/> when <see cref="RecheckHeldBackAnswers"/> arms the re-check or waits for a probe to do so.</returns>
    private bool HeldBackRecheckDue(bool clientFaulted) =>
        _heldBackFields.Count > 0
        && !clientFaulted
        && !_disposed
        && !_refreshArmed
        && !_refreshFireDeferred
        && !HeldBackAnswerOnItsWay
        && UsableWait(_options.RefreshDebounce) is not null;

    /// <summary>Whether a check that answers <see cref="IsFormValid"/> began at the latest edit stamp: a probe, or a live check that runs the submit profile; either is on its way to answering that edit, or has.</summary>
    private bool ValidityAnswerBegunAtLatestEdit =>
        _lastProbeEditStamp == _editStamp || _lastSubmitLiveEditStamp == _editStamp;

    /// <summary>Whether a <see cref="FormidableOptions.TrackFormValidity"/> probe begun at the latest edit stamp is still out, computing the rules an apply's re-check would run.</summary>
    private bool ProbeComputesLatestEdit => _probeOut != 0 && _lastProbeEditStamp == _editStamp;

    /// <summary>Whether <see cref="RecheckHeldBackAnswers"/> arms the re-check itself for this argument, rather than arming nothing or waiting for a probe.</summary>
    /// <param name="clientFaulted">Whether the client's last check faulted, which the re-check would only repeat.</param>
    /// <returns><see langword="true"/> when the arm follows the apply's publish.</returns>
    private bool HeldBackRecheckArms(bool clientFaulted) =>
        HeldBackRecheckDue(clientFaulted) && !ProbeComputesLatestEdit;

    /// <summary>Arms the whole-form re-check at zero for the held-back set, unless the client had faulted, the re-check cannot run, or something on its way answers the latest edit; waits for a probe still computing that edit.</summary>
    /// <param name="clientFaulted">Whether the client's last check faulted, which the re-check would only repeat.</param>
    // After the store rebuild, because a zero wait can start the refresh inside the arm under a
    // clock that fires one there, and the apply's own view publishes first. Through the refresh
    // timer, so the refresh's deferral holds: behind a live pass, a submit or a load in flight it
    // waits for their end. Each guard keeps a run from being wasted or harmful: an empty apply
    // reveals nothing, a re-check already on its way brings the answer, a client that faulted
    // would only put back the fault the apply cleared, and a check in flight that began at the
    // latest edit stamp replaces the stored answer with one the set no longer needs to hold back.
    // A submit counts whenever it runs, since one an edit outdates checks again. A submit or a
    // load counted this way can still end without that answer, and the re-check is then asked for
    // again at its end, under the same guards (RunPassAsync). A
    // RefreshDebounce that never passes arms nothing, so the set waits for the next check that
    // replaces the stored answer: a submit, a load, or a live check under the submit profile.
    //
    // A TrackFormValidity probe is not a pass, but one begun at the latest edit stamp and still out
    // is running the same rules, and a re-check beside it would run an async rule a second time.
    // So the arm waits for that probe instead (_heldBackRecheckOwed), and its exit arms the
    // re-check (EndProbe), which then reuses what the probe filed.
    //
    // The validity check stands down here as an edit that arms the refresh makes it stand down
    // (HandleFieldChanged), for the same reason: the re-check answers IsFormValid for the whole
    // model, and a check beside it could run an async rule the re-check was still computing. The
    // record the arm sets is what keeps the green vouch counting the re-check until it begins
    // (RefreshArmedByEdit), so standing the check down drops no field's valid class.
    private void RecheckHeldBackAnswers(bool clientFaulted)
    {
        if (!HeldBackRecheckDue(clientFaulted))
        {
            return;
        }

        if (ProbeComputesLatestEdit)
        {
            _heldBackRecheckOwed = true;
            return;
        }

        _refreshArmedByApply = true;
        if (_validityCheckArmed && RefreshArmedByEdit)
        {
            StandDownValidityCheck();
        }

        _refreshArmed = true;
        ArmTimer(ref _refreshTimer, RunRefreshPassAsync, TimeSpan.Zero, nameof(FormidableOptions.RefreshDebounce));
    }

    /// <summary>Whether the check in flight will replace the stored submit answer with one that empties the held-back set: a submit, or a refresh, a load or a submit-profile live pass begun at the latest edit stamp.</summary>
    // A live pass is judged by AnswersSubmitProfile, the test its landing makes. A submit or a
    // load counted here can still end without that answer (cancelled, faulted, or a submit whose
    // restarts are spent), and the re-check is then asked for again at its end, under the same
    // guards (RunPassAsync).
    private bool HeldBackAnswerOnItsWay =>
        _currentPass is { } pass
        && (pass.Kind == PassKind.Submit
            || (pass.EditStamp == _editStamp && AnswersSubmitProfile(pass)));

    /// <summary>Whether <paramref name="pass"/> answers under the submit profile: a submit, a refresh or a load always does, running the one it read as it began, and a live pass does when its profile is the instance <see cref="FormidableOptions.SubmitProfile"/> holds now.</summary>
    /// <param name="pass">The pass.</param>
    /// <returns><see langword="true"/> for a submit, a refresh or a load, and for a live pass whose profile is the instance <see cref="FormidableOptions.SubmitProfile"/> holds as this is asked.</returns>
    // A live pass is judged by the profile it captured as it began, against the submit profile as
    // the options stand: a page that widens LiveProfile, or swaps SubmitProfile, while a narrowed
    // or default live pass runs does not change what that pass checks. The landing asks this
    // before it empties the fields a cancelled re-check left waiting, and HeldBackAnswerOnItsWay
    // asks it of the pass in flight, so the two cannot disagree about which answer that is.
    private bool AnswersSubmitProfile(PassScope pass) =>
        pass.Kind != PassKind.Live || ReferenceEquals(pass.Profile, _options.SubmitProfile);

    /// <summary>Records the edit stamp a replacement of the stored submit answer was computed at, and empties the held-back set when the check that produced it read the current edit stamp.</summary>
    /// <param name="beganAtEditStamp">The edit stamp the replacing check read as it began.</param>
    // Called in the landing's dispatch, whose store rebuild publishes the emptied set, so the
    // store's gate never trails it. A check that read an earlier stamp answers for values the
    // model no longer holds, whether the edit came before the reply or after it, so its answer
    // keeps the set: releasing it would show exactly the message the set exists to hold back.
    // Nothing is stranded by that: once a reply has been applied, every edit arms the re-check
    // while RefreshDebounce can pass, and that re-check, or the next submit, load or
    // submit-profile live check, lands an answer for the values as they stand.
    private void RecordSubmitAnswer(int beganAtEditStamp)
    {
        _submitAnswerEditStamp = beganAtEditStamp;
        if (beganAtEditStamp == _editStamp)
        {
            _heldBackFields.Clear();
        }
    }

    /// <summary>Replaces the stored submit answer with every error and advisory of <paramref name="report"/>, each grouped by the field it lands on, and records the edit stamp it was computed at.</summary>
    /// <param name="report">A load's or a refresh's whole-model answer under the submit profile.</param>
    /// <param name="beganAtEditStamp">The edit stamp the check that produced it read as it began.</param>
    private void StoreWholeModelAnswer(ValidationReport report, int beganAtEditStamp)
    {
        var (errors, advisories) = ResolveEach(report);
        _submitVerdictErrors = GroupByResolvedField(errors);
        _submitVerdictAdvisories = GroupByResolvedField(advisories);
        RecordSubmitAnswer(beganAtEditStamp);
    }

    /// <inheritdoc />
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <exception cref="ObjectDisposedException">The engine was disposed; the returned task faults with it. The call still moves the edit stamp and drops the held submit-coverage answer before it does, and no rule runs.</exception>
    /// <returns>Completes when the load pass and the live pass that follows it, while anything is engaged, have ended.</returns>
    public async Task DiscloseLoadedValuesAsync(CancellationToken cancellationToken = default)
    {
        // The model has moved and nothing told the engine so, which is this call's whole
        // premise: values written straight onto the model raise no field-changed
        // notification, so every verdict the store holds describes a model that is no longer
        // there. Moving the edit stamp before the pass reads it is what strands those
        // verdicts and leaves the pass owing an answer for every rule it selects. Without it a
        // form something has already answered for — the reconciling refresh a first render
        // arms, say — assembles its whole report from the store and reports on values the
        // visitor never had.
        _editStamp++;

        // The held coverage answer describes the values this call just declared gone, and the
        // serve routes would otherwise keep it standing — this very pass is a re-answer on its
        // way. Nothing between here and the landing may vouch from values the load replaces;
        // the pass re-answers and re-holds.
        _submitCoverage.Abandon();

        var profile = _options.SubmitProfile;
        HashSet<FieldIdentifier>? adopted = null;

        await RunPassAsync(
            PassKind.Load,
            profile,
            cancellationToken,
            // Empty, not form-wide. The pass answers for the whole model, so IsValidating says
            // so and a page-level spinner works; but no field is waiting on it in the sense the
            // pending indicator means — nobody asked, and the visitor has done nothing. A
            // form-wide scope lights every input on the page, a field carrying no rules at all
            // included, before the form has said anything about what it loaded.
            () => [],
            (report, beganAtEditStamp) =>
            {
                // The refresh apply, for the reason a refresh makes it: this IS a completed
                // whole-model submit-profile answer, so it becomes the submit channel's client
                // source, and a server reply applied before this load began went as it landed,
                // since the load declared the model changed (see SupersedesServerAnswer); one that
                // arrived while it ran still stands. Nothing is revealed by
                // it — a load is not a submit — so on a form that has never submitted the
                // ledgers stay empty and that channel shows nothing at all.
                //
                // An adopted answer drops a validity check armed or waiting for this load, which
                // keeps its probe from running an async rule a second time (AdoptFormValidity).
                AdoptFormValidity(report, beganAtEditStamp);
                StoreWholeModelAnswer(report, beganAtEditStamp);
                adopted = AdoptLoadedValues(_submitVerdictErrors, profile);
            }).ConfigureAwait(false);

        // Back onto the renderer's dispatcher before engine state is touched again. The pass
        // above resumes on whatever thread its last rule completed on, and what follows reads
        // _engagedFields and then, through the live pass it starts, takes the pass bookkeeping
        // that every pass start holds on the dispatcher alone. The engine's timers marshal here
        // for the same reason. The await above does not hold the caller's context, so where
        // the dispatcher queues this is a real hop rather than a free one; it costs the delegate
        // alone wherever the dispatcher runs inline, which a single-threaded WASM host, an
        // unsupplied one, and a pass that completed without leaving the dispatcher all do.
        await _renderDispatch(async () =>
        {
            if (!_disposed && adopted is not null && _engagedFields.Count > 0)
            {
                // The disclosure itself. Engagement alone shows nothing — the live view is the
                // filed verdicts read THROUGH the engaged set — so the fields just engaged need
                // a live pass to file one, and an ordinary live pass is what files it: under the
                // live channel's own profile, so what a load discloses is exactly what that
                // channel goes on disclosing rather than something the next edit would quietly
                // replace. Its cost is the pass skeleton and nothing else wherever the two
                // profiles resolve to the same instance, which is the default: the rules were
                // answered a moment ago at this same edit stamp, so the plan finds every one of
                // them fresh and executes none.
                //
                // The condition is the whole engaged set rather than the fields just adopted,
                // because that is what the pass answers for. A load can replace a value the
                // visitor had already engaged — and can adopt nothing at all while doing it, if
                // what it loaded leaves every readable field merely unfilled — and skipping the
                // pass there would leave that field's filed verdict describing the values the
                // load overwrote. A null adopted set is the other case: the pass faulted, which
                // discloses nothing, or was superseded, either by a newer pass, which owns what
                // happens next, or by Dispose, after which nothing does. A cancelled load never
                // gets here: it throws first. Nor does
                // a load whose engine was disposed after it landed: the landing and this dispatch
                // are separate turns, and a live pass begun on a disposed engine would throw
                // ObjectDisposedException, as every arm site's own stand-down says.
                await RunLivePassAsync(adopted);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Marks touched and engaged every field whose loaded value is non-empty, among the load's error sites and the fields the validator declares rules for.</summary>
    /// <param name="errors">The load's errors grouped by field, the same grouping the submit channel's source holds.</param>
    /// <param name="profile">The profile whose declared fields are the vouching half's universe, expanded against the rows the model holds.</param>
    /// <returns>The adopted fields, for the live pass that discloses them to answer.</returns>
    /// <remarks>
    /// Empty means what <c>NotEmpty()</c> means against the member's declared type
    /// (<see cref="IsEmptyValue"/>), so <see langword="false"/> in a <see langword="bool"/> is
    /// empty and in a <c>bool?</c> is an answer. A value that cannot be read (a null
    /// intermediate, a model-level failure, a path naming no member) claims nothing. Only an
    /// error makes a value wrong: a field carrying an advisory is adopted on the same terms as a
    /// passing one, and the advisory shows through the live channel.
    /// </remarks>
    // The split between wrong and not-reached-yet is the value, never which kind of rule failed:
    // presence written as Must(s => !string.IsNullOrWhiteSpace(s)) is indistinguishable from a
    // range check, and reading it as one paints an untouched field red the moment a form loads.
    // Where the rules are FluentValidation's own the reading is theirs; a validator written
    // another way is judged by the same definition without being asked to agree. An empty field
    // is left alone because nobody has reached it, and nagging about every unfilled required
    // field at load is what engagement gating prevents; an unreadable value takes the same
    // direction, silence, which is what the form does anyway until this is called.
    private HashSet<FieldIdentifier> AdoptLoadedValues(
        Dictionary<FieldIdentifier, List<ValidationIssue>> errors, ValidationProfile profile)
    {
        // Every value the load reads is read here, in one turn, so a list it meets again as the
        // same instance shares one walk across all of its reads (ReadWithWalks says when the read
        // runs again), and the record goes when this returns: no later read can meet elements the
        // model has since replaced.
        var adopted = ReadWithWalks(walked => ChooseAdopted(errors, profile, walked));

        foreach (var field in adopted)
        {
            // Both, and for the reason a committed change does both: touched is what lets a state
            // class paint at all, engagement is what makes the live channel speak. Touching alone
            // would put green on the good fields and leave the bad one silent among them, which
            // reads as "not filled in yet" rather than "this is wrong".
            _touched.Add(field);
            _engagedFields.Add(field);
        }

        return adopted;
    }

    /// <summary>The fields whose loaded value is non-empty, among the load's error sites and the fields the validator declares rules for.</summary>
    /// <param name="errors">The load's errors grouped by field.</param>
    /// <param name="profile">The profile whose declared fields are read.</param>
    /// <param name="walked">The load's record of the lists it walks; <see langword="null"/> walks such a list afresh for each read.</param>
    /// <returns>The fields to adopt.</returns>
    private HashSet<FieldIdentifier> ChooseAdopted(
        Dictionary<FieldIdentifier, List<ValidationIssue>> errors, ValidationProfile profile, WalkedCollections? walked)
    {
        var adopted = new HashSet<FieldIdentifier>();
        var considered = new HashSet<FieldIdentifier>();

        foreach (var (field, issues) in errors)
        {
            Consider(field, issues[0].Path);
        }

        var (fields, paths) = DeclaredFields(profile, walked);
        for (var i = 0; i < fields.Length; i++)
        {
            Consider(fields[i], paths[i]);
        }

        return adopted;

        void Consider(FieldIdentifier field, string path)
        {
            if (!considered.Add(field))
            {
                return;
            }

            if (TryReadLoadedValue(field, path, walked, out var value, out var declaredType)
                && !IsEmptyValue(value, declaredType))
            {
                adopted.Add(field);
            }
        }
    }

    /// <summary>Reads the value <paramref name="field"/> names for the load: a list or array element from the collection itself, any other member through the introspector.</summary>
    /// <param name="field">An error site or a declared field, as <see cref="ResolvedFieldExtensions.ToFieldIdentifier"/> names it.</param>
    /// <param name="path">The path the field was resolved from, which places an element in the list it belongs to.</param>
    /// <param name="walked">The load's record of the lists it has walked, which an element of a list read only by walking comes from; <see langword="null"/> walks the list afresh.</param>
    /// <param name="value">The value read.</param>
    /// <param name="declaredType">The type the emptiness test reads the value as.</param>
    /// <returns><see langword="true"/> when a value was read; <see langword="false"/> for a member or element that cannot be read.</returns>
    // An element is named by its index (ToFieldIdentifier), and the introspector reads members,
    // never elements (IModelIntrospector.TryReadValue reports false for an index), so the element
    // comes from the collection itself (TryReadElement). Only a list ToFieldIdentifier names
    // by index is read this way: a dictionary's entry is never read by position, an
    // OrderedDictionary's included, since FluentValidation's position and Blazor's key name
    // different entries. Its declared type is the one DeclaredElementType finds; for any other
    // list the value's own type stands in, which reads an element declared as a Nullable<T>,
    // object or an interface and holding a value type's default as empty, the silent direction
    // IsEmptyValue already errs in. A digits-only name is never a member, so no member read is
    // displaced.
    private bool TryReadLoadedValue(FieldIdentifier field, string path, WalkedCollections? walked, out object? value, out Type? declaredType)
    {
        if (ResolvedFieldExtensions.IsIndexedList(field.Model)
            && ResolvedFieldExtensions.TryParseIndex(field.FieldName, out var index))
        {
            var elements = field.Model;
            declaredType = null;
            if (!TryReadElement(elements, index, walked, ListPlace(path), out value))
            {
                return false;
            }

            declaredType = DeclaredElementType(elements) ?? value?.GetType() ?? typeof(object);
            return true;
        }

        return _introspector.TryReadValue(field.Model, field.FieldName, out value, out declaredType);
    }

    /// <summary>Reads the element at <paramref name="index"/> from a list <see cref="ResolvedFieldExtensions.IsIndexedList"/> accepts, the read the load and the collection count share.</summary>
    /// <param name="elements">The list.</param>
    /// <param name="index">The element's index.</param>
    /// <param name="walked">The record of the lists the read in hand has walked, which an element of a list read only by walking comes from; <see langword="null"/> walks the list afresh.</param>
    /// <param name="place">The path that reached the list, which tells a list met again from a new one.</param>
    /// <param name="value">The element read; <see langword="null"/> when it cannot be read.</param>
    /// <returns><see langword="true"/> when the element was read; <see langword="false"/> past the end, or when the list refuses the read.</returns>
    private static bool TryReadElement(object elements, int index, WalkedCollections? walked, string place, out object? value)
    {
        value = null;
        try
        {
            if (elements is System.Collections.IList list)
            {
                if (index >= list.Count)
                {
                    return false;
                }

                value = list[index];
                return true;
            }

            // A list known only by its generic interface has no indexer this code can call
            // without knowing its element type, so the element is found by walking it.
            // FluentValidation numbers a collection's items in the order it enumerates them, so
            // the item the walk reaches at an index is the one FluentValidation reported there.
            // A load, the required marks and a submit's "checking" each read every row they
            // name, and a walk per read would grow with the square of the row count, so a list
            // met again as the same instance shares one walk per record, taken only as far as the
            // furthest row asked, and its rows are read from that walk. That walk stays open across
            // reads, so a getter read since it began can change the list under it (a
            // version-checked list throws at the walk's next step). A row from such a refusal on is
            // read by a walk of its own, as a read of that row alone reads it; a list that refuses
            // every walk refuses that one too.
            var collection = (System.Collections.IEnumerable)elements;
            if (walked is null)
            {
                return WalkedCollections.WalkTo(collection, index, out value);
            }

            return walked.TryRead(collection, place, index, out value)
                || (walked.RefusedPartway(collection) && WalkedCollections.WalkTo(collection, index, out value));
        }
        catch
        {
            // A list that refuses the read (an array of rank two, a consumer's own list) cannot
            // be read, which claims nothing, as for a member whose getter throws.
            value = null;
            return false;
        }
    }

    /// <summary>The path that reaches the list an element path names: the path without its last index, so <c>Matrix[2][5]</c> gives <c>Matrix[2]</c>.</summary>
    /// <param name="path">A path whose last segment is an index.</param>
    /// <returns>The path up to the list.</returns>
    private static string ListPlace(string path)
    {
        var open = path.LastIndexOf('[');
        return open < 0 ? path : path[..open];
    }

    /// <summary>The element type <paramref name="elements"/> declares, where it can be read: an array's element type, the type argument of the <see cref="List{T}"/> or <see cref="System.Collections.ObjectModel.Collection{T}"/> the list is or derives from, or that of the list interface a list known only by <see cref="IList{T}"/> or <see cref="IReadOnlyList{T}"/> implements.</summary>
    /// <param name="elements">The list a loaded element is read from.</param>
    /// <returns>The declared element type; <see langword="null"/> for any other list.</returns>
    // The closed IList<T> a list implements would answer for every list, but finding it walks the
    // type's interfaces, which the trimming analysers flag (IL2075) in this AOT-compatible package.
    // An array's element type and a walk up the base types are both clean, and between them they
    // cover the lists a form binds: arrays, List<T>, and Collection<T> with ObservableCollection<T>.
    // A list outside the non-generic IList was already read once for its interfaces, to name its
    // elements by index (ResolvedFieldExtensions.IsIndexedList), so its element type comes from
    // that read; any other non-generic list keeps no declared type.
    private static Type? DeclaredElementType(object elements)
    {
        var type = elements.GetType();
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        // No type derives from both List<T> and Collection<T>, so which is asked first decides
        // nothing.
        if ((ClosedGenericType.Of(type, typeof(List<>))
                ?? ClosedGenericType.Of(type, typeof(System.Collections.ObjectModel.Collection<>))) is { } list)
        {
            return list.GetGenericArguments()[0];
        }

        return elements is System.Collections.IList ? null : ResolvedFieldExtensions.GenericListElementType(type);
    }

    /// <summary>The fields the validator declares for <paramref name="profile"/>, each collection template expanded to one field per row the model holds.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="walked">The load's record of the lists it has walked, which the rows of a list read only by walking are counted from; <see langword="null"/> walks such a list afresh for each read.</param>
    /// <returns>The fields (<c>Attendees[].Name</c> becomes one per attendee, none for an empty list) with the paths they were resolved from; empty when the validator cannot be inspected or its selection throws.</returns>
    // A selection that throws (a mistyped ruleset name) answers with nothing rather than taking
    // the load down: the pass beside this one surfaces the exception through its own fault
    // policy, which is where a configuration error belongs.
    private (FieldIdentifier[] Fields, List<string> Paths) DeclaredFields(ValidationProfile profile, WalkedCollections? walked)
    {
        if (_validator is not IRuleInspectingValidator<TModel> inspector || !inspector.CanInspectRules)
        {
            return ([], []);
        }

        IReadOnlySet<string> declared;
        try
        {
            declared = inspector.GetDeclaredFieldPaths(profile);
        }
        catch (Exception)
        {
            return ([], []);
        }

        List<string> declaredPaths = [.. declared];
        var (resolved, paths, _) = FieldsNamedBy(declaredPaths, walked, withEnds: false);
        var fields = new FieldIdentifier[paths.Count];
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i] = resolved[i].ToFieldIdentifier(_model, paths[i]);
        }

        return (fields, paths);
    }

    /// <summary>The element counts of the collections at <paramref name="paths"/>, their paths resolved in one call.</summary>
    /// <param name="paths">The collections' paths, each distinct.</param>
    /// <param name="walked">The record of the lists the read in hand has walked; <see langword="null"/> walks such a list afresh for each read.</param>
    /// <returns>Each collection's count, in the order of <paramref name="paths"/>, as <see cref="CollectionCount"/> gives it.</returns>
    private int[] CollectionCounts(List<string> paths, WalkedCollections? walked)
    {
        var resolved = ResolveAll(paths);
        var counts = new int[paths.Count];
        for (var i = 0; i < counts.Length; i++)
        {
            counts[i] = CollectionCount(resolved[i], paths[i], walked);
        }

        return counts;
    }

    /// <summary>The element count of the collection a path resolved to.</summary>
    /// <param name="resolved">The collection's path, resolved.</param>
    /// <param name="path">The collection's path, which tells a list met again from a new one.</param>
    /// <param name="walked">The record of the lists the read in hand has walked; <see langword="null"/> walks such a list afresh.</param>
    /// <returns>The count; zero when the path resolves to nothing, to a non-collection, to an empty collection, or to a collection that refuses the walk or throws as it is counted, which all mean no rows to expand into.</returns>
    // A collection that is itself an element (a row of a list of lists: Matrix[0], as Matrix[][]
    // expands) is read from its list through the load's element read, under the test
    // ToFieldIdentifier's list branch makes, because the introspector reads members and never
    // elements. Read as a member, such a row counts no cells, so its cells get no required mark
    // and a load confirms none of them. Anything else is a member, a collection a struct holds
    // included. A list read only by walking, met again from the same place as the same instance,
    // is counted from the read's walk of it, which the reads of its rows then share; one that
    // refused that walk partway, or that its place builds afresh on each read, is counted by a walk
    // of its own, which meets the same refusal. A collection that refuses the walk (a consumer's own
    // list over a source it reads once) counts zero, the rows before the refusal included, as one
    // that cannot be read at all does. So does one whose own count throws (a default
    // ImmutableArray<T>). The refusal stays with that collection: the required marks, a load and a
    // submit's "checking" all expand through here, and each keeps every other declared path.
    private int CollectionCount(ResolvedField resolved, string path, WalkedCollections? walked)
    {
        object? value;
        if (ResolvedFieldExtensions.IsIndexedList(resolved.Owner)
            && resolved.PropertyName is ['[', .., ']'] token
            && ResolvedFieldExtensions.TryParseIndex(token.AsSpan(1, token.Length - 2), out var index))
        {
            if (!TryReadElement(resolved.Owner, index, walked, ListPlace(path), out value))
            {
                return 0;
            }
        }
        else if (!_introspector.TryReadValue(resolved.Owner, resolved.PropertyName, out value, out _))
        {
            return 0;
        }

        switch (value)
        {
            case System.Collections.ICollection collection:
                try
                {
                    return collection.Count;
                }
                catch
                {
                    return 0;
                }
            case System.Collections.IEnumerable list
                when walked is not null
                    && ResolvedFieldExtensions.IsIndexedList(list)
                    && walked.TryCount(list, path, out var walkedCount):
                return walkedCount;
            case System.Collections.IEnumerable sequence:
                try
                {
                    var count = 0;
                    foreach (var _ in sequence)
                    {
                        count++;
                    }

                    return count;
                }
                catch
                {
                    return 0;
                }
            default:
                return 0;
        }
    }

    /// <summary>Whether <paramref name="value"/> is empty as FluentValidation's <c>NotEmpty()</c> reads it: null, a blank string, an empty sequence, or the default of <paramref name="declaredType"/>.</summary>
    /// <param name="value">The value read from the model.</param>
    /// <param name="declaredType">The member's declared type, which is what makes the reading faithful; <see langword="null"/> reads as empty.</param>
    /// <returns><see langword="true"/> for an absence; a sequence that throws on enumeration reads as empty too.</returns>
    /// <remarks>
    /// A reference type or a <c>Nullable&lt;T&gt;</c> holding anything is an answer. A
    /// non-nullable value type holding its default reads as empty (<see langword="false"/> in a
    /// <see langword="bool"/>, zero in an <see langword="int"/>, an enum's zero value), so model
    /// an optional value as <c>T?</c> for a load to read it exactly.
    /// </remarks>
    // The non-nullable value types are exactly the ambiguous set, and every one of them errs
    // towards absence, the direction that stays silent rather than claiming something.
    private static bool IsEmptyValue(object? value, Type? declaredType)
    {
        if (value is null || declaredType is null)
        {
            return true;
        }

        if (value is string text)
        {
            return string.IsNullOrWhiteSpace(text);
        }

        if (value is System.Collections.IEnumerable sequence)
        {
            System.Collections.IEnumerator? enumerator = null;
            try
            {
                enumerator = sequence.GetEnumerator();
                return !enumerator.MoveNext();
            }
            catch
            {
                // A sequence that cannot even be asked whether it is empty — an uninitialised
                // ImmutableArray is the reachable one — is a value that cannot be read, and an
                // unreadable value claims nothing rather than being claimed either way.
                return true;
            }
            finally
            {
                (enumerator as IDisposable)?.Dispose();
            }
        }

        if (!declaredType.IsValueType || Nullable.GetUnderlyingType(declaredType) is not null)
        {
            // A reference type holding anything, and a Nullable<T> holding anything at all, are
            // both answers: the only absence either can express is null, and that is gone.
            return false;
        }

        // The default of the declared type, obtained without asking for a constructor: a zeroed
        // block the size of one instance, boxed as that type, is that default. Building it from
        // the declared type keeps the comparison the one NotEmpty() makes, for a struct nobody
        // here has to know about. A one-element array of the type would hold the same default,
        // but a Native AOT app lacks an array type its own code never uses, and cannot build
        // one when asked.
        var handle = declaredType.TypeHandle;
        var zeroed = new byte[RuntimeHelpers.SizeOf(handle)];
        return value.Equals(RuntimeHelpers.Box(ref zeroed[0], handle));
    }

    /// <summary>Arms or re-arms the refresh timer at <see cref="FormidableOptions.RefreshDebounce"/>, from every arm site but a server apply's, which arms it at zero (<see cref="RecheckHeldBackAnswers"/>); a disposed engine arms nothing.</summary>
    // A refresh that comes due while a live window is still open is not a race worth scheduling
    // around: whichever pass runs first executes the stale rules and stamps their verdicts, and
    // the other finds nothing left to do.
    private void ScheduleRefresh()
    {
        if (_disposed)
        {
            // A pass that ends after the owning component went away still arms the fires that
            // deferred to it, and a fire dispatched before Dispose can still land; a disposed
            // engine arms no timer.
            return;
        }

        // Recorded before the arm, because a zero wait can fire inside it and the fire clears the
        // record.
        var due = _options.RefreshDebounce;
        _refreshArmed = UsableWait(due) is not null;
        ArmTimer(ref _refreshTimer, RunRefreshPassAsync, due, nameof(FormidableOptions.RefreshDebounce));
    }

    /// <summary>Arms or re-arms the one timer behind <see cref="FormidableOptions.LiveDebounce"/>, shared by every field that changes while the window is open; a disposed engine arms nothing.</summary>
    /// <param name="debounce">The window's width.</param>
    private void ScheduleLiveDebounce(TimeSpan debounce)
    {
        if (_disposed)
        {
            // A pass that ends after the owning component went away still arms the fires that
            // deferred to it, and a field change notification racing Dispose could still reach
            // here; a disposed engine arms no timer.
            return;
        }

        ArmTimer(ref _liveTimer, RunDebouncedLivePassAsync, debounce, nameof(FormidableOptions.LiveDebounce));
    }

    /// <summary>Drops the validity check, whether armed or waiting for the pass in flight: disarms its timer and clears its flag, its deferral record and its load claim.</summary>
    // For a landing that has just answered IsFormValid for the latest edit, and for an edit that
    // arms the refresh, or an apply that arms it for answers it held back, since that refresh
    // answers it for the whole model. The fire's own stand-down and ArmDeferredFires' drop come
    // here too. Disarming the timer stops a fire still to come, which would find the check's flag
    // clear and do nothing; a waiting check has fired already, and clearing its record keeps
    // ArmDeferredFires from arming it again.
    private void StandDownValidityCheck()
    {
        _validityTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _validityCheckArmed = false;
        _validityFireDeferred = false;
        _validityCheckOwedByLoad = false;
    }

    /// <summary>Arms or re-arms the validity timer at <see cref="FormidableOptions.RefreshDebounce"/>: for a change under a <see cref="FormidableOptions.LiveDebounce"/> that never closes, at the end of a pass its fire waited for, or behind a landing an edit outdated; a disposed engine arms nothing.</summary>
    // RefreshDebounce rather than a width of its own: it is the wait the form already gives
    // whole-form work, and the re-arm makes it a sliding window, so a burst of changes is one
    // check. At a wait that never passes it never fires, and neither does the refresh.
    private void ScheduleValidityCheck()
    {
        if (_disposed)
        {
            // A field change notification racing Dispose, or a pass ending after it, could
            // still reach here.
            return;
        }

        _validityCheckArmed = true;
        ArmTimer(ref _validityTimer, RunValidityCheckAsync, _options.RefreshDebounce, nameof(FormidableOptions.RefreshDebounce));
    }

    /// <summary>The validity timer's handler: stands down when disposed or untracked, or when an answered submit, a <see cref="RefreshArmedByEdit"/> refresh or a check begun for the latest edit answers; otherwise defers to a submit or load in flight, or starts the <see cref="FormidableOptions.TrackFormValidity"/> probe.</summary>
    /// <returns>A completed task; the probe it starts runs fire-and-forget.</returns>
    // A stand-down leaves the timer unarmed, because what it would have answered is answered
    // elsewhere or not wanted: an answered submit arms the refresh behind every later edit, a
    // refresh an edit armed (after a server reply, or during a submit), or one an apply armed for
    // answers it held back, adopts IsFormValid for the whole model and counts for the vouch, and
    // with tracking off nothing reads the answer. A probe beside that refresh would run a
    // still-unanswered async rule a second time, since neither could reuse what the other was
    // still computing. A server reply alone is no stand-down: it answers nothing this check
    // computes, and the edit before it would go unanswered. A probe, or a live check that runs
    // the submit profile, already begun at the current edit stamp answers that edit itself: under
    // a window that never closes no edit starts either (the live check that follows a load is the
    // exception), but the check armed behind a landing an edit outdated (RecheckFormValidity) can
    // come due after a later edit has started its own, and a probe at that stamp would run a
    // still-unanswered async rule again. The refresh is tested before the deferral below because
    // it waits out a submit in flight too, and runs whether that submit answers or is cancelled.
    // Behind a submit or a
    // load in flight the fire records that it deferred and keeps its flag, as the live timer's
    // fire does, and the end of that pass arms it once more (ArmDeferredFires), because a submit
    // that ends without answering, or a load whose answer predates the edit, leaves the edit to
    // this check. So the probe this fire starts never meets the probe's own stand-down. A check an
    // unanswered load owes (_validityCheckOwedByLoad) answers a change no edit made, so no refresh
    // was armed for it: an answered submit stands it down while a refresh is armed, waiting or
    // running, any of which adopts IsFormValid in its place, and once a later submit or load has
    // landed and cleared that claim.
    //
    // A fire whose check is no longer armed is stale. On a dispatcher that queues work, the timer
    // can post this fire before a landing drops its check (StandDownValidityCheck), and disarming
    // the timer cannot recall a post already made; the dropped check has nothing left to answer.
    // Every arm sets the flag before the timer can fire, and a deferral keeps it, so no fire that
    // still has a check to answer finds it clear.
    private Task RunValidityCheckAsync()
    {
        if (!_validityCheckArmed)
        {
            return Task.CompletedTask;
        }

        var answeredSubmitStandsDown = _submitAnswered
            && (!_validityCheckOwedByLoad || _refreshArmed || _refreshFireDeferred || RefreshInFlight);

        if (_disposed
            || !_options.TrackFormValidity
            || answeredSubmitStandsDown
            || RefreshArmedByEdit
            || ValidityAnswerBegunAtLatestEdit)
        {
            StandDownValidityCheck();
            return Task.CompletedTask;
        }

        if (SubmitInFlight || LoadInFlight)
        {
            _validityFireDeferred = true;
            return Task.CompletedTask;
        }

        _validityCheckArmed = false;
        _validityCheckOwedByLoad = false;
        var run = ++_validityChecksStarted;
        _validityCheckRunning = run;
        _validityCheckStartedAt = _timeProvider.GetTimestamp();
        ObserveBackground(ProbeFormValidityAsync(run));
        return Task.CompletedTask;
    }

    /// <summary>Ends the running validity check when <paramref name="run"/> is the one the latest fire started.</summary>
    /// <param name="run">The fire number the probe carries; zero for a probe no fire started.</param>
    /// <returns><see langword="true"/> when this ended the running check.</returns>
    private bool EndValidityCheck(int run)
    {
        if (run == 0 || run != _validityCheckRunning)
        {
            return false;
        }

        _validityCheckRunning = 0;
        return true;
    }

    /// <summary>Ends a probe at an exit that did not land (a fault or a cancellation): where a fire started it, ends the running validity check and drops the held coverage answer; then records the exit (<see cref="EndProbe"/>).</summary>
    /// <param name="run">The fire number the probe carries; zero for a probe no fire started.</param>
    /// <param name="probe">The probe's number, which <see cref="EndProbe"/> matches against the latest probe out.</param>
    /// <param name="faulted">Whether the validator threw.</param>
    /// <returns>The dispatch, or a completed task once the engine is disposed.</returns>
    // On the renderer's dispatcher, because the exits it serves resume wherever the probe's last
    // rule completed. Abandoning and publishing mirror EndPassWithoutLandingAsync: the hold was
    // served on this probe's promise, and a surface wearing it must hear that the promise is gone.
    // Disposal is what cancels a probe's token, and a disposed engine owes no exit anything, so
    // that exit dispatches nothing.
    private Task EndValidityCheckWithoutLandingAsync(int run, int probe, bool faulted) =>
        _disposed
            ? Task.CompletedTask
            : _renderDispatch(() =>
            {
                if (_disposed)
                {
                    return Task.CompletedTask;
                }

                // In a finally, as at the landing exit: a handler that throws at the notifications
                // must not leave the probe counted as out, which would keep a re-check an apply
                // owes it, and any later apply's, waiting on a probe that has already ended. Nor
                // may it leave a fault unrecorded, which a later apply's re-check would repeat.
                try
                {
                    if (EndValidityCheck(run))
                    {
                        _submitCoverage.Abandon();
                        _submitCoverage.MoveVersion();
                        NotifyStateChanged();
                        EditContext.NotifyValidationStateChanged();
                    }
                }
                finally
                {
                    EndProbe(probe, faulted);
                }

                return Task.CompletedTask;
            });

    /// <summary>Creates <paramref name="timer"/> on first use and arms it to run <paramref name="fire"/> once on the renderer's dispatcher after <paramref name="due"/>, read through <see cref="UsableWait"/>; a wait that never passes disarms it instead.</summary>
    /// <param name="timer">The timer field, created here on its first arming.</param>
    /// <param name="fire">The handler.</param>
    /// <param name="due">The option's value; <see cref="Timeout.InfiniteTimeSpan"/> or a value past the timer's limit leaves the timer unarmed, and a negative value arms it at zero.</param>
    /// <param name="option">The <see cref="FormidableOptions"/> property behind <paramref name="due"/>, which an unusable value's note names.</param>
    // Created with no due time and no period, so arming is entirely the Change: a timer that
    // fires only when asked, and once per ask, is what makes every debounce a sliding window
    // rather than a repeating tick. A wait that never passes changes the timer to the infinite
    // wait, which is what arming with Timeout.InfiniteTimeSpan does, so a fire an earlier arm left
    // pending goes too. The caller decides whether arming is safe at all, because how a call can
    // still arrive after disposal differs per caller.
    private void ArmTimer(ref ITimer? timer, Func<Task> fire, TimeSpan due, string option)
    {
        ReportUnusableDebounce(option, due);

        if (UsableWait(due) is not { } wait)
        {
            timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        timer ??= _timeProvider.CreateTimer(
            _ => ObserveBackground(_renderDispatch(fire)),
            state: null,
            dueTime: Timeout.InfiniteTimeSpan,
            period: Timeout.InfiniteTimeSpan);
        timer.Change(wait, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The live timer's handler: stands down for a submit, refresh or load in flight, else runs one live pass for the fields accumulated while the window was open.</summary>
    /// <remarks>
    /// Standing down records the deferral, and the end of the pass in flight arms the timer once
    /// more while <see cref="FormidableOptions.LiveDebounce"/> is still set; with the option
    /// cleared mid-window the window closes and the accumulator empties. A snapshot left empty,
    /// every accumulated field having been pruned as it left, starts no pass; the
    /// <see cref="FormidableOptions.TrackFormValidity"/> probe still runs, because it answers for
    /// the model rather than for any field.
    /// </remarks>
    private Task RunDebouncedLivePassAsync()
    {
        if (_disposed)
        {
            // A dispatched fire can still run after the owning component went away; there is
            // nothing left here to validate against.
            return Task.CompletedTask;
        }

        if (SubmitInFlight || RefreshInFlight || LoadInFlight)
        {
            if (_options.LiveDebounce is not null)
            {
                // Wait for the pass in flight to end, touching neither the accumulator nor a pass:
                // its end arms this timer once more (ArmDeferredFires). Re-arming here would poll,
                // and at a window of zero the fire would run back to back for the whole flight.
                // Snapshotting here regardless (the shape every other fire
                // handler in this file uses) would still lose the fields: RunLivePassAsync's own
                // stand-down guard bails without writing them anywhere, and starting a live pass
                // against an in-flight refresh would cancel it via BeginPass without anything left to
                // re-arm it — the edit that would normally do that (see RefreshInFlight's remarks)
                // already happened when this window opened, so the refresh's own verdict would go
                // stale with no edit left to fix it. A load pass is deferred to on the grounds
                // LoadInFlight gives, which are the submit case's. LiveInFlight is deliberately
                // not checked: one live pass superseding another is the existing, correct
                // contract, and the winner's verdict answers every engaged field — the
                // superseded pass's fields among them.
                _liveFireDeferred = true;
                return Task.CompletedTask;
            }

            // Options mutate in place, and this fire can land after a consumer has since cleared
            // LiveDebounce out from under an already-open window. There is no duration left to
            // arm with, so the window closes here instead of throwing, and the accumulator
            // empties with it. A field accumulated here keeps the verdict it last had until a
            // later check answers it: the next live check, which answers every engaged field (a
            // departed field the override keeps included), or a submit. So nothing here needs to
            // survive the debounce feature being turned off while it was mid-window.
            _pendingDebouncedLiveFields.Clear();
            return Task.CompletedTask;
        }

        var fields = new HashSet<FieldIdentifier>(_pendingDebouncedLiveFields);
        _pendingDebouncedLiveFields.Clear();

        if (_options.TrackFormValidity
            && (fields.Count == 0 || !LiveRunsSubmitProfile))
        {
            // A live pass that runs the submit profile answers IsFormValid as it lands, so the
            // probe runs only where none will: beside a narrowed one, or where the snapshot is
            // empty and no pass runs. It rides the same debounced cadence as the live pass below
            // rather than the raw per-keystroke field-changed event this window exists to
            // collapse, but it is not itself an engine pass (see ProbeFormValidityAsync's own
            // remarks: no BeginPass, no pending indicator, no field scope), so it runs ahead of the
            // empty-scope guard below rather than under it. An edit that accumulated a
            // now-departed field still moved the model before that field left, and this is what
            // keeps IsFormValid answering for it.
            ObserveBackground(ProbeFormValidityAsync());
        }

        if (fields.Count == 0)
        {
            // Every field the window accumulated has since left the page and the live channel:
            // OnRenderedFieldsChanged already pruned them out, leaving nothing here for an engine
            // pass to answer for. Starting one anyway would still validate the whole model under
            // the live profile for no field's sake, and would still flip IsValidating on for an
            // instant with an empty scope behind it.
            return Task.CompletedTask;
        }

        return RunLivePassAsync(fields);
    }

    /// <summary>The refresh timer's handler: defers to a submit, live pass or load in flight or a pending give-back, else re-checks the whole model under the submit profile, lighting the fields edited in the window and those a debounce window holds.</summary>
    private async Task RunRefreshPassAsync()
    {
        if (_disposed)
        {
            // A dispatched fire can still run after the owning component went away; there is
            // nothing left here to validate against, and BeginPass would throw
            // ObjectDisposedException.
            return;
        }

        _refreshArmed = false;

        if (SubmitInFlight || LiveInFlight || LoadInFlight || _giveBacksPending > 0)
        {
            // Defer: the edit must still be revalidated once the pass in flight finishes, and that
            // pass's end arms this timer once more (ArmDeferredFires). Re-arming here would poll,
            // and at a RefreshDebounce of zero the fire would run back to back for the whole
            // flight. Submit is the higher-intent operation and no refresh ever supersedes it,
            // and a load pass is stood down for on the same grounds (see LoadInFlight); a live
            // pass is waited out for a different reason: starting here would cancel it (see
            // BeginPass) and this pass would then discard its own verdict for any field that was
            // not an error site at the last submit, so a single edit's answer would be lost on
            // both channels at once. An OPEN debounce window, by contrast, holds nothing back:
            // verdict reuse is keyed by rule and stamp, so a refresh that runs ahead
            // of the window simply executes the stale rules first and the window's own pass then
            // finds them answered. Waiting can in principle be starved by passes that never
            // quiesce — the same exposure the submit case has always carried, and a form whose
            // passes never settle has no moment at which a refresh would be meaningful anyway.
            // A give-back still owed by a submit or load that has just ended is waited for the
            // same way: the live check it starts at once would cancel this pass, and that end's
            // own dispatch arms this timer once more (see _giveBacksPending).
            _refreshFireDeferred = true;
            return;
        }

        await RunPassAsync(
            PassKind.Refresh,
            _options.SubmitProfile,
            CancellationToken.None,
            () =>
            {
                // Snapshot-and-clear: this window's refresh flags the fields the user edited since
                // the last refresh (or since submit, for the first one), plus any a debounce
                // window is still holding (below). Fields
                // edited while this pass is in flight land in the now-empty accumulator and are
                // flagged by the NEXT refresh instead — they are not lost, just deferred one
                // window (the deferral branch above is the analogous case). If THIS pass is
                // cancelled before it lands (the live pass an edit starts at once does not defer
                // to a refresh, though a debounced live fire does), its scope
                // passes to the check that answers in its place (CarryCancelledFields): a newer
                // refresh, or a live pass that runs the submit profile, lights it itself; after a
                // narrowed live pass on a submitted form it waits for the next answer under the
                // submit profile (below); and a submit or load keeps it in its record
                // (RecordDisplaced), to hand back if it ends unanswered.

                // The empty case is reachable, and answers silently: a rendered-field-set change
                // (a virtualized panel scrolling rows into registration, a row departing) arms a
                // refresh with no field ever having been edited, and a re-armed timer can also
                // fire after an earlier refresh already snapshotted the union, leaving nothing
                // new accumulated. Either way the indicator's contract is "the fields edited
                // within this window" — an empty accumulator IS that answer, not a signal to fall
                // back to form-wide. The pass still answers for the whole model under the submit
                // profile; only which fields the indicator lights narrows.
                var edited = new HashSet<FieldIdentifier>(_pendingRefreshFields);
                _pendingRefreshFields.Clear();

                // Any re-check an apply armed for its held-back set has begun: every arm site
                // shares this timer, so this pass is that re-check. It lights no field for that
                // set, whose fields show the server's answer while it runs.
                _refreshArmedByApply = false;

                // A field an open debounce window is still holding is one this pass answers for
                // as well. Before a submit nothing else puts it in the scope above, and the
                // debounced pass stands down behind this one; on a validator the engine can take
                // rule by rule it then answers from this pass's verdicts at once, so this pass is
                // the only moment the field's check is out. Read and not cleared: the window's own
                // fire still owns the accumulator. A window whose wait never passes
                // (Timeout.InfiniteTimeSpan, or a value past the timer's limit) never fires, so its
                // accumulator only grows and a field in it waits on no live check; it is left out.
                if (_options.LiveDebounce is not { } window || UsableWait(window) is not null)
                {
                    edited.UnionWith(_pendingDebouncedLiveFields);
                }

                // The fields of a refresh cancelled before it answered them, whose answer this
                // pass gives in its place: taken, so no later refresh lights them again.
                edited.UnionWith(_returnedRefreshFields);
                _returnedRefreshFields.Clear();

                return edited;
            },
            (report, beganAtEditStamp) =>
            {
                // A refresh pass answers for the whole model under SubmitProfile too (its "scope"
                // parameter above narrows only the pending indicator, never what the verdict
                // answers for), so it is exactly as authoritative a source for IsFormValid as a
                // submit is, for the model it read.
                AdoptFormValidity(report, beganAtEditStamp);

                // Landing the verdict is the whole apply: the fresh whole-model answer replaces
                // the submit channel's source. The server's answer went as this pass landed if
                // an edit or a departure came after it arrived (see SupersedesServerAnswer),
                // and a client rule failing the same way keeps the message showing through the
                // client view. What the channel SHOWS is the views'
                // business: the reveal ledgers decide which of these entries surface — fixed
                // fields clear because the rules stopped producing them, fields revealed after
                // submit stay quiet until the next submit because no ledger watches them — and
                // the gate needs nothing here to survive, because it was never an entry a rebuild
                // could drop.
                StoreWholeModelAnswer(report, beganAtEditStamp);
            }).ConfigureAwait(false);
    }

    /// <summary>Unsubscribes from the edit context, stops every timer, supersedes the pass and cancels any probe in flight, clears the message store and notifies once; later calls to <c>Dispose</c> do nothing.</summary>
    /// <exception cref="AggregateException">A callback a rule registered on its cancellation token threw as the disposal cancelled that token. It holds every such throw, with the throw of a validation-state handler beside them, and is raised once the disposal has finished.</exception>
    /// <exception cref="Exception">A validation-state handler threw and no callback did. The handler's own exception is raised, unwrapped, once the disposal has finished.</exception>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _relay = null;
        EditContext.OnFieldChanged -= HandleFieldChanged;
#if NET11_0_OR_GREATER
        EditContext.OnValidationStateChanged -= HandleValidationStateChanged;
#endif
        _refreshTimer?.Dispose();
        _liveTimer?.Dispose();
        _validityTimer?.Dispose();

        // Moving the version is what supersedes the pass in flight; cancelling its token stops
        // only a rule that reads it. A rule that ignores the token still answers, and its pass
        // then finds the version moved and lands nothing: a submit reports blocked, a load
        // discloses nothing, and the pass's end arms nothing. A superseded pass's end is skipped,
        // so the pass is retired here instead, or IsValidating would read true for good.
        _version++;
        EndPass();

        // A rule can leave a callback on its token that throws when the token is cancelled, and
        // both tokens outlive the rule's answer: the last pass's until the next pass, the probe's
        // for the engine's whole life. Cancel then throws once every callback has run. Each token
        // is cancelled and released whether or not the other threw, the rest of the disposal
        // runs, and the callbacks' throws reach the caller last, as one AggregateException, as a
        // pass's cancel of the pass it overtakes hands them on (see RunPassAsync). A throw from a
        // state handler joins them.
        List<Exception>? callbackThrows = null;
        CancelAndRelease(_passCts, ref callbackThrows);
        CancelAndRelease(_probeCts, ref callbackThrows);
        _store.Clear();

        // A handler that throws here joins the callbacks' throws rather than replacing them. With
        // none collected, its throw reaches the caller unchanged.
        try
        {
            EditContext.NotifyValidationStateChanged();
        }
        catch (Exception exception) when (callbackThrows is not null)
        {
            callbackThrows.Add(exception);
        }

        if (callbackThrows is not null)
        {
            throw new AggregateException(callbackThrows);
        }
    }

    /// <summary>Cancels <paramref name="source"/> and disposes it, collecting what its callbacks threw into <paramref name="callbackThrows"/> rather than stopping there.</summary>
    /// <param name="source">The token source, or <see langword="null"/> when there is none.</param>
    /// <param name="callbackThrows">The throws collected so far; created at the first.</param>
    private static void CancelAndRelease(CancellationTokenSource? source, ref List<Exception>? callbackThrows)
    {
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (AggregateException exception)
        {
            (callbackThrows ??= []).AddRange(exception.InnerExceptions);
        }
        finally
        {
            source.Dispose();
        }
    }
}

/// <summary>The kind of a running pass, which decides what stands down for it, whether a rule failure is logged, and whether one of Formidable's own refusals of the app's setup reaches the caller awaiting the pass.</summary>
internal enum PassKind
{
    /// <summary>A live pass: an edit's own check under the live profile, answering every engaged field.</summary>
    Live,

    /// <summary>A submit: the form-wide pass under the submit profile.</summary>
    Submit,

    /// <summary>A refresh: the debounced whole-model re-check under the submit profile.</summary>
    Refresh,

    /// <summary>A load: the whole-model submit-profile check <see cref="FormidableEngine{TModel}.DiscloseLoadedValuesAsync"/> runs, which only a submit or another load may supersede.</summary>
    // Its own kind rather than a refresh, because the deference rules are written in kinds:
    // nothing an edit starts may supersede it, because its verdict is the only thing that engages
    // the fields it speaks for. A pass a caller starts and awaits still can, the way two submits
    // resolve (see SubmitInFlight).
    Load,
}

/// <summary>The identity of a running pass: its kind, the version that says whether it is still current, its token, when it began and the edit stamp it read as it began.</summary>
/// <param name="Kind">The pass kind.</param>
/// <param name="Version">The engine version the pass took at begin; every write it makes is gated on this still being the engine's own, because a pass is superseded, never waited for.</param>
/// <param name="Token">The pass's token, linked to the caller's where it supplied one.</param>
/// <param name="StartedAt">The <see cref="TimeProvider"/> timestamp the pass began at, which bounds how long a held coverage vouch may count the pass as a re-answer on its way.</param>
/// <param name="EditStamp">The edit stamp as the pass began, which says whether its answer will see the latest edit; a submit that checks again reads a later one for that check.</param>
/// <param name="Profile">The profile the pass runs, captured as it began, which decides whether its landing answers the submit rules: options a page changes while it runs do not change what it checks.</param>
internal readonly record struct PassScope(
    PassKind Kind, int Version, CancellationToken Token, long StartedAt, int EditStamp, ValidationProfile Profile);

/// <summary>What a submit or load in flight displaced: kept while a submit checks again, given back if it ends unanswered, and dropped if it lands, except the stood-down fields behind a blocking answer an edit outdated.</summary>
// Mutable sets, because a live check that stands down while the submit or load runs adds to the
// record after it is opened. The sets keep the fields apart by how they were displaced, so the
// check that answers them in place of the cancelled one can tell which it took over.
internal sealed class DisplacedChecks
{
    /// <summary>The pending scope of the re-check cancelled as the submit or load began, which may be empty; <see langword="null"/> when no re-check was running.</summary>
    public HashSet<FieldIdentifier>? RecheckFields { get; set; }

    /// <summary>The triggering fields of the live check cancelled as the submit or load began.</summary>
    public HashSet<FieldIdentifier> LiveFields { get; } = [];

    /// <summary>The fields whose live check stood down for the submit or load while it ran.</summary>
    public HashSet<FieldIdentifier> StoodDownFields { get; } = [];

    /// <summary>Whether a load opened the record or took it over: its declared change moved the edit stamp with no edit behind it, so no refresh was armed to answer it.</summary>
    public bool LoadBegan { get; set; }

    /// <summary>The edit stamp as the record opened; a stamp moved since then means an edit was made, or a later load declared a change, while the record was open.</summary>
    public int OpenedAtEditStamp { get; init; }

    /// <summary>Whether the submit or load that began cancelled a live check that runs the submit profile, which was on its way to answering <c>IsFormValid</c>.</summary>
    public bool LiveAnswerCancelled { get; set; }
}
