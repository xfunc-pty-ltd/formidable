using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Formidable.Blazor;

/// <summary>The root that attaches the engine to an <see cref="EditForm"/> the page already owns, for a page that keeps its own <c>&lt;form&gt;</c> and submit handler.</summary>
/// <typeparam name="TModel">The type of the cascaded <see cref="EditContext"/>'s model.</typeparam>
/// <remarks>
/// It renders no <c>&lt;form&gt;</c> and resolves no field order, so a summary beside it lists
/// issues in the engine's order rather than the page's. Replacing the cascaded
/// <see cref="EditContext"/> rebuilds the engine. Its <c>net11.0</c> build also answers the
/// <see cref="EditContext"/>'s <c>ValidateAsync()</c> with its own submit, so the
/// <see cref="EditForm"/>'s <c>OnValidSubmit</c> and <c>OnInvalidSubmit</c> follow that submit's
/// answer.
/// </remarks>
public sealed class FormidableValidator<TModel> : ComponentBase, IDisposable
    where TModel : class
{
    private FormidableEngine<TModel>? _engine;
    private FormidableOptions? _boundOptions;
    private FormidableFormContext? _context;

    // The rendered-field-set reconcile, shared in shape with FormidableForm, reset whenever the
    // engine is rebuilt. Built on first use, because its delegates read this component's fields
    // and a field initializer cannot reach the instance.
    private RenderedFieldSetReconciler? _reconciler;

    // Forwarded for the tests: the only way to tell a batch of N registry changes that coalesced
    // into one reconcile, or one post, from one that ran N times and reached the same state.
    internal int ReconcileCount => Reconciler.ReconcileCount;

    internal int ReconcilePostCount => Reconciler.PostCount;

    // The displaced-click guard's half. The module is this component's own, on the same terms
    // FormidableForm holds one: whoever holds a FormidableJsModule disposes it, and this is the
    // only thing that knows when the root it registered stops being the current one. What the
    // guard itself holds is ClickRecoveryGuard's, shared with the other root.
    private FormidableJsModule? _jsModule;
    private readonly ClickRecoveryGuard _clickRecovery = new();

    // The element the guard is scoped to, cached alongside the engine it is derived from rather
    // than recomputed on every render — the same idea FormidableForm applies to its own copy.
    private string _modelLevelFieldId = string.Empty;

    // Set the moment Dispose begins, so the guard's own establish can tell a component on its way
    // out from one merely between renders, and so a call that comes too late is dropped rather
    // than told the engine is not built yet. Every other path reads _engine, which Dispose nulls
    // for that purpose.
    private bool _disposed;

    // The engine's logger, resolved as the engine is built and kept for the one report written
    // after Dispose (a handler's throw that arrives once this component has left the page), when
    // TearDownEngine has already cleared the engine.
    private ILogger? _logger;

    [CascadingParameter]
    private EditContext? CascadedEditContext { get; set; }

    /// <inheritdoc cref="FormidableForm{TModel}.Options"/>
    [Parameter]
    public FormidableOptions? Options { get; set; }

    /// <inheritdoc cref="FormidableForm{TModel}.Validator"/>
    [Parameter]
    public IModelValidator<TModel>? Validator { get; set; }

    /// <summary>The markup rendered inside the cascade, handed the <see cref="FormidableFormContext"/>; needs <c>Context="..."</c> on this element or on the <see cref="EditForm"/> around it.</summary>
    /// <remarks>
    /// With none, the component renders nothing, cascade included. An inline read of engine
    /// state refreshes when this component re-renders, not on every check; a live indicator
    /// subscribes to <see cref="IFormidableEngine.StateChanged"/> itself.
    /// </remarks>
    [Parameter]
    // Typed, and the Context= rename is always owed here because EditForm's own child content
    // also declares the implicit context name: measured on canonical Blazor, EditForm plus
    // Virtualize alone emit the same RZ9999, so the tax is the platform's own. What collides is
    // the declaration, not any use of it. The attach-mode sample puts the rename on this element.
    public RenderFragment<FormidableFormContext>? ChildContent { get; set; }

    /// <summary>Whether a submit blocked through <see cref="ValidateForSubmitAsync"/>, or in the <c>net11.0</c> build through the <see cref="EditContext"/>'s <c>ValidateAsync()</c>, moves focus to the first error, in the engine's order. Defaults to <see langword="true"/>.</summary>
    [Parameter]
    public bool FocusFirstErrorOnInvalidSubmit { get; set; } = true;

    /// <summary>Called once when a focus move misses; return <see langword="true"/> after making the field reachable and the move retries once, unless cancelled as the remarks say; <see langword="false"/> leaves the miss.</summary>
    /// <remarks>
    /// The same delegate shape as <see cref="FormidableForm{TModel}.FocusFallback"/> and
    /// <see cref="FormidableSummary.FocusFallback"/>, so one callback serves all three; unset, a
    /// miss logs a diagnostic naming this parameter. A newer focus move through the same focus
    /// service instance, made before the callback answers, cancels the retry. Under the focus service
    /// <see cref="FormidableBlazorServiceCollectionExtensions.AddFormidableBlazor(Microsoft.Extensions.DependencyInjection.IServiceCollection)"/>
    /// registers, so does a key or pointer press of the visitor's while it runs, if focus has moved
    /// to another control, outside any closed shadow root, by the time it answers.
    /// </remarks>
    [Parameter]
    public Func<FieldIdentifier, ValueTask<bool>>? FocusFallback { get; set; }

    /// <summary>Awaited before either focus move this component makes, with the field about to be focused, so the page can make it reachable first.</summary>
    /// <remarks>
    /// Complete it when the page is ready to take focus: on a dialog's closed event, not on the
    /// state change that starts the close. It runs once per move, ahead of the first attempt, and
    /// only for a move that is about to happen. Applying server issues here moves no focus, so a
    /// throw surfaces from <see cref="ValidateForSubmitAsync"/> or <see cref="FocusFirstErrorAsync"/>.
    /// From the move the <c>net11.0</c> build makes after the <see cref="EditContext"/>'s
    /// <c>ValidateAsync()</c>, it reaches the nearest error boundary.
    /// </remarks>
    [Parameter]
    // A Func rather than an EventCallback, for the reason FormidableForm's parameter of the same
    // name gives: invoking an EventCallback routes through IHandleEvent on the supplying
    // component, whose ComponentBase implementation calls StateHasChanged for it, and this hook
    // is awaited in the middle of a move, where a render belongs to what the page changed.
    public Func<FieldIdentifier, ValueTask>? PrepareFocus { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = default!;

    /// <summary>The engine, also cascaded through the <see cref="FormidableFormContext"/>; <see langword="null"/> until the engine is built, and <see langword="null"/> again after <see cref="Dispose"/>.</summary>
    public IFormidableEngine? Engine => _engine;

    /// <summary>Builds the engine over the cascaded <see cref="EditContext"/>'s model on the first parameter set, and rebuilds it when that <see cref="EditContext"/> is replaced.</summary>
    /// <exception cref="InvalidOperationException">No <see cref="EditContext"/> is cascaded, its model is not a <typeparamref name="TModel"/>, <see cref="Options"/> is a different instance than the engine was built with, the container resolves no <c>IModelIntrospector</c>, or, with <see cref="Validator"/> unset, it resolves no <see cref="IModelValidator{TModel}"/>.</exception>
    protected override void OnParametersSet()
    {
        if (CascadedEditContext is null)
        {
            throw new InvalidOperationException(
                $"{nameof(FormidableValidator<TModel>)} must be placed inside an EditForm (no cascading EditContext found).");
        }

        if (CascadedEditContext.Model is not TModel model)
        {
            throw new InvalidOperationException(
                $"The EditForm model is '{(CascadedEditContext.Model is { } actual ? FriendlyTypeName.Of(actual.GetType()) : "null")}' but {nameof(FormidableValidator<TModel>)} expects '{FriendlyTypeName.Of(typeof(TModel))}'.");
        }

        if (_engine is not null && !ReferenceEquals(_engine.EditContext, CascadedEditContext))
        {
            TearDownEngine();
        }

        // _context is rebuilt only when _engine is: it is the cascaded CascadingValue's Value
        // under an IsFixed cascade below, and IsFixed's whole premise is that Value does not
        // change on a render where nothing about the underlying engine actually did.
        if (_engine is null)
        {
            _boundOptions = Options;
            _engine = FormidableEngineFactory.Create(
                model,
                CascadedEditContext,
                Services,
                Validator,
                Options,
                renderDispatch: work => InvokeAsync(work),
                postedFault: DispatchPostedFault);
            _logger = FormidableEngineFactory.ResolveLogger(Services);
            // The reader answers the engine this component holds when it is called: the one a
            // replaced EditContext rebuilt here, or null once Dispose has cleared it. The submit
            // flag reads false, never the engine's: this component's focus move runs inside
            // ValidateForSubmitAsync, before the page's handler resumes and renders, so a lock
            // bound to the engine's flag would still stand at the move and the move would miss.
            // The page that runs the handler keeps the flag.
            _context = new FormidableFormContext(
                _engine, FocusFirstErrorAsync, () => _engine, static () => false);
            _modelLevelFieldId = FormidableFieldId.For(_engine.ModelLevelField);
            Reconciler.Reset();
            _engine.Registry.Changed += Reconciler.OnRegistryChanged;
#if NET11_0_OR_GREATER
            CascadedEditContext.OnValidationRequested += JoinValidationRequest;
#endif
        }
        else
        {
            FormidableEngineFactory.VerifyOptionsUnchanged(
                nameof(FormidableValidator<TModel>),
                _boundOptions,
                Options,
                "swap the EditForm's model alongside Options, so a new EditContext rebuilds the engine");
        }
    }

    /// <summary>After each render, establishes the displaced-click guard once per engine, and reports once when the page offers it no element to scope to.</summary>
    /// <param name="firstRender">Whether this is the component's first render; not consulted, because the guard follows the engine and a replaced <see cref="EditContext"/> re-establishes it.</param>
    // The one place the guard has to hunt for a root, and so the one place its answer is worth
    // reading: a component that renders no element of its own has none to register, so the script
    // is offered the element carrying the model-level field id and, failing that, the nearest
    // <form> ancestor of a registered field. A page offering neither gets a diagnostic rather than
    // silence, because attach mode is the migration path, and a consumer who has to name a root
    // by hand to keep a working submit would simply keep the defect instead. ClickRecoveryGuard
    // owns everything up to that answer, on the same terms for both roots.
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_engine is null)
        {
            return;
        }

        var registered = await _clickRecovery.EstablishAsync(
            _context,
            _modelLevelFieldId,
            _engine.Options,
            _engine.Registry,
            ResolveJsModule,
            () => _disposed);

        if (registered is false)
        {
            ReportNoClickRecoveryRoot();
        }
    }

    /// <summary>This component's own script module, created on first use and released with it.</summary>
    /// <returns>The module, or <see langword="null"/> when the host resolves no <see cref="IJSRuntime"/>, which the guard treats as no browser to ask.</returns>
    private FormidableJsModule? ResolveJsModule() =>
        Services.GetService<IJSRuntime>() is { } jsRuntime
            ? _jsModule ??= new FormidableJsModule(jsRuntime)
            : null;

    /// <summary>Writes the diagnostic for a page that gives the click guard no element to scope to, naming the three ways to fix it, through <see cref="FormidableDiagnostics"/>.</summary>
    private void ReportNoClickRecoveryRoot()
    {
        const string message =
            "Formidable: no element could be found to scope the displaced-click guard to, so a click the " +
            "page moves out from under the pointer is lost. Put the model-level FormidableFieldId on the " +
            "EditForm this attaches to, or place a <form> element around a field this component " +
            "registers, or set FormidableOptions.ClickRecovery to None to ask for no guard at all.";

        FormidableDiagnostics.Warn(FormidableEngineFactory.ResolveLogger(Services), message);
    }

    /// <summary>Releases the guard this component registered and the module it was registered through, without awaiting the browser.</summary>
    // Worth doing on its own account, exactly as disconnecting the layout observer is under
    // FormidableForm: the script module outlives this component, and a guard left registered
    // scopes itself to an element no longer in the document. Disposal here is synchronous and the
    // release is not, so it rides a discarded task; an interop boundary that is already gone has
    // taken the guard with it anyway.
    private void ReleaseClickRecovery()
    {
        var module = _jsModule;
        var releasing = _clickRecovery.Take();

        _jsModule = null;

        if (module is null)
        {
            return;
        }

        _ = ReleaseClickRecoveryAsync(module, releasing);
    }

    private static async Task ReleaseClickRecoveryAsync(FormidableJsModule module, string releasing)
    {
        try
        {
            await ClickRecoveryGuard.ReleaseAsync(module, releasing);
            await module.DisposeAsync();
        }
        catch (Exception exception) when (FormidableJsModule.IsInteropFailure(exception))
        {
            // A boundary that is gone, disconnected or never loaded has nothing left holding the
            // guard, and a component being torn down is no place to raise that as a failure.
        }
    }

    /// <summary>Runs the submit and returns the outcome for the page's own <see cref="EditForm"/> handler to route; a blocked submit moves focus to the first error under <see cref="FocusFirstErrorOnInvalidSubmit"/>.</summary>
    /// <returns>The submit's outcome; blocked with an empty summary when a newer submit or load answered in its place, and when values were edited during each of its three checks and the last found no error; blocked, with the fault message showing and <see cref="SubmitOutcome.Fault"/> set, when a rule failed during the check while no newer submit or load had taken its place (focus moves, as for any blocked submit); blocked and empty when the cascaded <see cref="EditContext"/> was replaced, or this component was disposed, while the submit awaited its answer, and when this component was disposed before the call.</returns>
    /// <exception cref="InvalidOperationException">No engine has been built yet, or the submit profile leaves out the default rules and selects no rule of the validator, or names a ruleset a <see cref="Formidable.ProfiledValidator{T}"/> never registered, or the validator's <c>GroupBySelectionClass</c> returns more or fewer rules than it was handed.</exception>
    /// <remarks>
    /// A value edited while the check runs makes it check again before it reports, at most twice,
    /// so an outcome that may proceed answers for the values the model holds as the check ends. A
    /// replaced <see cref="EditContext"/> or a disposal while the submit awaits its answer
    /// abandons it, and focus stays. Focus also stays once a newer submit has begun, and on a
    /// static render or a prerender. Call it from the renderer's synchronization context.
    /// </remarks>
    public async Task<SubmitOutcome> ValidateForSubmitAsync()
    {
        if (_disposed)
        {
            return RootSubmit.Superseded;
        }

        var engine = RequireEngine();
        var submit = RootSubmit.RunAsync(engine, () => _engine);

        // Read once this submit's check has begun (see BlockedSubmitMovesFocus).
        var checksBegun = engine.SubmitChecksBegun;
        var outcome = await submit;
        if (outcome is null)
        {
            // The engine that started this submit is gone, and its answer must not surface as if
            // it were current. Cancelling the abandoned check's token is what usually stops it
            // short, but a validator that does not honour the token can still run to completion,
            // so the empty blocked outcome is returned instead of whatever that check decided.
            return RootSubmit.Superseded;
        }

        if (BlockedSubmitMovesFocus(outcome, engine, checksBegun))
        {
            await FocusFirstErrorAsync();
        }

        return outcome;
    }

    /// <summary>Whether a submit that answered <paramref name="outcome"/> moves focus to the first error: it blocked, <see cref="FocusFirstErrorOnInvalidSubmit"/> asks for the move, no newer submit has begun, and the renderer has not said it is static.</summary>
    /// <param name="outcome">The submit's outcome; <see langword="null"/> for a submit whose engine this component no longer holds.</param>
    /// <param name="engine">The engine the submit ran on.</param>
    /// <param name="checksBegun">The engine's count of submit checks begun, read once that submit's check had begun.</param>
    /// <returns><see langword="true"/> when the move is owed.</returns>
    // Both submit routes ask this, ValidateForSubmitAsync and the EditContext's ValidateAsync(),
    // so the two cannot disagree about when focus moves. The count is read once the submit's
    // check has begun, so any later count is a newer submit's, through either route. The newer
    // submit decides, as under FormidableForm: it moves focus if it blocks, and nothing should
    // move if it passed. A load is not a submit, so a submit a load took the place of still moves
    // focus, to the first error the form then shows. No move on a renderer that says it is
    // static: a form posted on a static render, or in the prerender of a page that names its
    // form, runs the submit where no script can run, and the blocked answer stands rather than
    // an error for a move that cannot happen.
    private bool BlockedSubmitMovesFocus(SubmitOutcome? outcome, FormidableEngine<TModel> engine, int checksBegun) =>
        outcome is { CanProceed: false }
        && FocusFirstErrorOnInvalidSubmit
        && engine.SubmitChecksBegun == checksBegun
        && !RendererReading.DeclaresItselfStatic(this, static validator => validator.RendererInfo);

#if NET11_0_OR_GREATER
    /// <summary>Answers the <see cref="EditContext"/>'s validation request with this component's submit, so the <see cref="EditForm"/> around it chooses its callback on that submit's answer.</summary>
    /// <param name="sender">The <see cref="EditContext"/> that raised the request.</param>
    /// <param name="args">The request; asynchronous work can be added to it only when it comes from <c>ValidateAsync</c>.</param>
    // EditForm awaits EditContext.ValidateAsync() before it calls OnValidSubmit or OnInvalidSubmit,
    // and a page may call it too. Blazor raises the same event for the obsolete synchronous
    // Validate(), whose request gives no public sign of being synchronous: AddAsyncValidator throws
    // InvalidOperationException on it, and that refusal is the sign. The try holds that one call,
    // and the delegate it takes is an async method, so nothing the submit throws can surface
    // inside the try; the filter takes the exact type, so ObjectDisposedException and every other
    // subclass still escape. Nothing is registered for a synchronous request, so Validate() reads
    // the messages as it did before this component answered anything.
    private void JoinValidationRequest(object? sender, ValidationRequestedEventArgs args)
    {
        if (_engine is not { } engine)
        {
            return;
        }

        try
        {
            args.AddAsyncValidator(cancellationToken => JoinSubmitAsync(engine, cancellationToken));
        }
        catch (InvalidOperationException refusal) when (refusal.GetType() == typeof(InvalidOperationException))
        {
        }
    }

    /// <summary>Runs the submit <see cref="ValidateForSubmitAsync"/> runs, starts the focus move it makes for one that blocks, and fails its own task unless that submit may proceed, so the <see cref="EditForm"/> blocks.</summary>
    /// <param name="engine">The engine this component held when the request arrived.</param>
    /// <param name="cancellationToken">The caller's token, which ends the wait but not the submit.</param>
    /// <returns>A task that completes when the submit may proceed or the caller cancels its wait, and fails otherwise.</returns>
    // ValidateAsync answers true only when no task it awaited failed and the EditContext then holds
    // no message, and it reads those messages after every task it awaits has ended. So the messages
    // alone cannot carry a blocked answer. An edit made while another task on the same request
    // still runs can clear them; a submit a newer submit or a load took the place of, or one an
    // edit outdated during each of its checks, writes none; and a handler can clear a rule
    // failure's message. Failing the task for every outcome that may not proceed (a blocked one,
    // and one whose engine this component let go, whatever that engine showed) makes
    // ValidateAsync false for all of them. CanProceed is true only for a submit that landed. Blazor
    // logs nothing for a failed task, and records it in the form-level IsValidationFaulted(). An
    // exception from the submit goes where it goes through OnSubmit, the nearest boundary, before
    // the task fails. Being async, the method never throws before Blazor holds its task: a throw
    // there would escape EditForm's submit handler and end the circuit.
    private async Task JoinSubmitAsync(FormidableEngine<TModel> engine, CancellationToken cancellationToken)
    {
        SubmitOutcome? outcome;
        try
        {
            var submit = RootSubmit.RunAsync(engine, () => _engine);

            // Read once the submit's check has begun (see BlockedSubmitMovesFocus).
            var checksBegun = engine.SubmitChecksBegun;
            outcome = await submit.WaitAsync(cancellationToken);

            // The move is not awaited here: it waits for Blazor's form-level flag to go down,
            // which this request lowers only once this task has ended.
            if (BlockedSubmitMovesFocus(outcome, engine, checksBegun))
            {
                _ = MoveFocusOnceValidatedAsync(engine, checksBegun);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ValidateAsync throws the caller's cancellation itself. The submit runs on and shows
            // what it finds, as one the page stopped waiting for.
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            DispatchPostedFault(exception);
            throw new BlockedSubmitException(exception);
        }

        // A null outcome is a submit whose engine this component no longer holds.
        if (outcome is not { CanProceed: true })
        {
            throw new BlockedSubmitException(null);
        }
    }

    /// <summary>Makes a blocked submit's focus move once the <see cref="EditContext"/>'s form-level <c>IsValidationPending()</c> reads <see langword="false"/>, unless a newer submit has begun or this component has let the engine go by then.</summary>
    /// <param name="engine">The engine whose submit blocked.</param>
    /// <param name="checksBegun">The engine's count of submit checks begun, read as that submit's check began.</param>
    /// <returns>A task that never fails: an exception from the move goes to the nearest boundary.</returns>
    // Blazor's form-level IsValidationPending() stays up until every task the request registered has
    // ended, and a page may disable its inputs on it, the use .NET 11 documents. A move made before
    // then aims at a control the lock still disables. Once the flag is down, the call that lowered it
    // has returned within the same work item: EditForm has called its callback and rendered, or the
    // page's own code has resumed. Blazor keeps one flag for every call, so with two calls running
    // the first to end lowers it. An older call's move then stands down on the count below, and a
    // newer call's move finds a lock bound to the flag already lifted.
    private async Task MoveFocusOnceValidatedAsync(FormidableEngine<TModel> engine, int checksBegun)
    {
        try
        {
            await FormValidationEndedAsync(engine.EditContext);
            if (_disposed || !ReferenceEquals(_engine, engine) || engine.SubmitChecksBegun != checksBegun)
            {
                return;
            }

            // A focus-service call that fails as a script call does (a lost connection, a script
            // error) ends the move with nothing moved. What PrepareFocus or FocusFallback throws is
            // the page's own failure, whatever its type, and reaches the boundary below.
            await FirstErrorFocus.MoveAsync(Services, engine, FocusFallback, PrepareFocus, scriptFailureEndsMove: true);
        }
        catch (Exception exception)
        {
            DispatchPostedFault(exception);
        }
    }

    /// <summary>Completes once the <see cref="EditContext"/>'s form-level <c>IsValidationPending()</c> reads <see langword="false"/>, and never inside the work item that called it.</summary>
    /// <param name="editContext">The form's <see cref="EditContext"/>.</param>
    /// <returns>A task that completes once no form-level validation is pending.</returns>
    // The first step leaves the work item that ends this component's task, because the request
    // raises the flag only after every registered task has started, and reads its messages and
    // returns to its caller only after every one has ended: a look from inside that work item can
    // see the flag down before it has even gone up. Blazor lowers the flag and then raises
    // OnValidationStateChanged; the wait resumes off that notification's work item for the same
    // reason. The wait is for the flag, not for one request: a newer request raises it again and the
    // wait goes on, and an older request's end can lower it while a newer one still runs.
    private static async Task FormValidationEndedAsync(EditContext editContext)
    {
        await Task.Yield();
        while (editContext.IsValidationPending())
        {
            var lowered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnStateChanged(object? sender, ValidationStateChangedEventArgs args)
            {
                if (!editContext.IsValidationPending())
                {
                    lowered.TrySetResult();
                }
            }

            editContext.OnValidationStateChanged += OnStateChanged;
            try
            {
                await lowered.Task;
            }
            finally
            {
                editContext.OnValidationStateChanged -= OnStateChanged;
            }
        }
    }

    /// <summary>What a submit that may not proceed fails its validation task with; Blazor keeps it to itself and the <see cref="EditForm"/> blocks.</summary>
    /// <param name="inner">The exception the submit threw, or <see langword="null"/> when it threw none.</param>
    private sealed class BlockedSubmitException(Exception? inner)
        : Exception("The submit this validation request started may not proceed, so the form blocks.", inner);
#endif

    /// <summary>Moves focus to the first visible error, or to the first visible issue when no error shows, and reports whether an element took it.</summary>
    /// <returns><see langword="true"/> when an element took focus; <see langword="false"/> when nothing moved, whether the form shows no issue, no <see cref="IFormidableFocusService"/> is registered, the field is out of reach, a newer focus move took over, the visitor pressed a key or pointer button while <see cref="FocusFallback"/> ran and focus ended on another control outside any closed shadow root (under the focus service <see cref="FormidableBlazorServiceCollectionExtensions.AddFormidableBlazor(Microsoft.Extensions.DependencyInjection.IServiceCollection)"/> registers), or this component has been disposed.</returns>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>
    /// The move a blocked submit makes, with <see cref="PrepareFocus"/> and
    /// <see cref="FocusFallback"/>, offered to a page that chose the moment: a page that opens a
    /// dialog instead sets <see cref="FocusFirstErrorOnInvalidSubmit"/> to <see langword="false"/>
    /// and calls this when the dialog closes. Once this component is disposed it moves nothing and
    /// throws nothing. Call it from the renderer's synchronization context.
    /// </remarks>
    public async Task<bool> FocusFirstErrorAsync() =>
        !_disposed && await FirstErrorFocus.MoveAsync(Services, RequireEngine(), FocusFallback, PrepareFocus);

    /// <summary>Says the app changed these fields' values in code, through <see cref="IFormidableEngine.Forget"/>: each is treated as never answered, and the form is checked once for the call, as for a committed change. Values are left alone.</summary>
    /// <param name="fields">The fields whose values the app changed; a field named twice counts once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="fields"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>
    /// The contract is <see cref="IFormidableEngine.Forget"/>'s. Once this component is disposed the call
    /// is dropped: nothing is forgotten and no check starts. Call it from the renderer's
    /// synchronization context.
    /// </remarks>
    public void Forget(params FieldIdentifier[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (_disposed)
        {
            return;
        }

        RequireEngine().Forget(fields);
    }

    /// <summary>Applies a server reply's issues through <see cref="IFormidableEngine.ApplyServerIssues(IEnumerable{ValidationIssue})"/> as the server's current answer; unlike <see cref="FormidableForm{TModel}.ApplyServerIssues(IEnumerable{ValidationIssue})"/>, it moves no focus.</summary>
    /// <param name="issues">The server's current issues; enumerated once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="issues"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>Once this component is disposed a reply is dropped: nothing is applied and nothing throws.</remarks>
    public void ApplyServerIssues(IEnumerable<ValidationIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (_disposed)
        {
            return;
        }

        RequireEngine().ApplyServerIssues(issues);
    }

    /// <summary>Applies a deserialized 400 body by flattening it with <see cref="FormidableValidationProblem.ToIssues"/>, exactly as <see cref="ApplyServerIssues(IEnumerable{ValidationIssue})"/> does.</summary>
    /// <param name="problem">The deserialized response body.</param>
    /// <exception cref="ArgumentNullException"><paramref name="problem"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>Once this component is disposed a reply is dropped, as the other overload drops it.</remarks>
    public void ApplyServerIssues(FormidableValidationProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        if (_disposed)
        {
            return;
        }

        RequireEngine().ApplyServerIssues(problem.ToIssues());
    }

    /// <summary>Marks where the form stands as the page sends a request whose reply it will apply with <see cref="ApplyServerIssues(IEnumerable{ValidationIssue}, ServerRequestMark)"/>, first taking in any field that has started or stopped rendering, as <see cref="NotifyFieldSetChanged"/> does.</summary>
    /// <returns>The mark to hand back with the reply; once this component is disposed, the default mark, which marks nothing.</returns>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>
    /// Taking a field in can rebuild the form's messages, so the call can raise
    /// <see cref="EditContext.OnValidationStateChanged"/> and <see cref="IFormidableEngine.StateChanged"/>,
    /// and a throw from a handler of either comes out of it. The rest of the contract is
    /// <see cref="IFormidableEngine.MarkServerRequest"/>'s. Call it from the renderer's
    /// synchronization context.
    /// </remarks>
    // This component takes a render's field changes in from a post that runs after the render, so
    // a page that drops a row and yields can mark before that post runs. A change taken in after
    // the mark would drop the reply, so it is taken in here first, and the post then finds nothing
    // left to do.
    public ServerRequestMark MarkServerRequest()
    {
        if (_disposed)
        {
            return default;
        }

        var engine = RequireEngine();
        Reconciler.ReconcileIfChanged();
        return engine.MarkServerRequest();
    }

    /// <summary>Whether the form still stands where <paramref name="mark"/> found it, counting a field that has started or stopped rendering although this component has not yet taken that change in.</summary>
    /// <param name="mark">The mark taken as the request was sent.</param>
    /// <returns><see langword="true"/> when nothing that drops a reply marked with <paramref name="mark"/> has happened since; <see langword="false"/> otherwise, for the default mark, after a new <see cref="EditContext"/> rebuilds the engine, and once this component is disposed.</returns>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>
    /// Unlike <see cref="MarkServerRequest"/> and the marked
    /// <see cref="ApplyServerIssues(IEnumerable{ValidationIssue}, ServerRequestMark)"/>, it takes no
    /// such change in and raises no event: while one waits it answers <see langword="false"/>, as a
    /// marked apply would then drop the reply. The rest of the contract is
    /// <see cref="IFormidableEngine.IsCurrent"/>'s. Call it from the renderer's synchronization
    /// context.
    /// </remarks>
    // A change the post has not yet taken in counts as a move; the reconciler answers for both
    // roots.
    public bool IsCurrent(ServerRequestMark mark)
    {
        if (_disposed)
        {
            return false;
        }

        var engine = RequireEngine();
        return Reconciler.IsCurrent(engine, mark);
    }

    /// <summary>Applies a server reply through <see cref="IFormidableEngine.ApplyServerIssues(IEnumerable{ValidationIssue}, ServerRequestMark)"/>, unless the form has moved on since <paramref name="sentAt"/> was taken; like the unmarked apply, it moves no focus.</summary>
    /// <param name="issues">The server's issues for the request <paramref name="sentAt"/> marks; enumerated at most once.</param>
    /// <param name="sentAt">The mark taken as the request was sent.</param>
    /// <returns><see langword="true"/> when the reply was applied; <see langword="false"/> when it was dropped, and once this component is disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="issues"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>
    /// A new <see cref="EditContext"/> handed to the <see cref="EditForm"/> after the mark rebuilds
    /// the engine, so it drops the reply as a reset does. Unless <paramref name="sentAt"/> is the
    /// default mark, the call first takes in any field that has started or stopped rendering, as
    /// <see cref="MarkServerRequest"/> does, so it can raise
    /// <see cref="EditContext.OnValidationStateChanged"/> and <see cref="IFormidableEngine.StateChanged"/>,
    /// and a throw from a handler of either comes out of it.
    /// </remarks>
    public bool ApplyServerIssues(IEnumerable<ValidationIssue> issues, ServerRequestMark sentAt)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (_disposed)
        {
            return false;
        }

        var engine = RequireEngine();

        // The reply's twin of the mark's own take-in: a field change that rendered after the mark
        // counts only once taken in, and a reply that lands before the post runs would otherwise
        // apply to rows that have moved. The default mark marks nothing and applies as the
        // unmarked overload does, so it takes nothing in.
        if (!sentAt.IsDefault)
        {
            Reconciler.ReconcileIfChanged();
        }

        return engine.ApplyServerIssues(issues, sentAt);
    }

    /// <summary>Applies a deserialized 400 body by flattening it with <see cref="FormidableValidationProblem.ToIssues"/>, exactly as <see cref="ApplyServerIssues(IEnumerable{ValidationIssue}, ServerRequestMark)"/> does.</summary>
    /// <param name="problem">The deserialized response body.</param>
    /// <param name="sentAt">The mark taken as the request was sent.</param>
    /// <returns><see langword="true"/> when the reply was applied; <see langword="false"/> when it was dropped, and once this component is disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="problem"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    public bool ApplyServerIssues(FormidableValidationProblem problem, ServerRequestMark sentAt)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return !_disposed && ApplyServerIssues(problem.ToIssues(), sentAt);
    }

    /// <summary>Says what the values already in the model have earned: a field holding a value shows what the submit profile says of it, valid, or its message unless it waits for Submit, and a field holding nothing stays silent.</summary>
    /// <param name="cancellationToken">Cancels the check; a cancelled call throws and discloses nothing.</param>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    /// <remarks>
    /// The contract is <see cref="IFormidableEngine.DiscloseLoadedValuesAsync"/>'s. Call it once
    /// after filling the model from a saved draft or a loaded record; unlike a blocked submit it
    /// moves no focus. A field a component renders with <c>WaitForSubmit</c> keeps its message
    /// back until a submit answers (not one displaced or faulted) or a server reply is applied; a
    /// passing value still shows valid. Once this component is disposed it does nothing and throws
    /// nothing. Call it from the renderer's synchronization context.
    /// </remarks>
    // Takes a token where the submit method takes none, for the reason FormidableForm's own
    // overload gives: a submit is UI-event-driven, while this call is data-driven and the caller
    // that filled the model typically holds the token that cancels the fetch.
    public Task DiscloseLoadedValuesAsync(CancellationToken cancellationToken = default) =>
        _disposed ? Task.CompletedTask : RequireEngine().DiscloseLoadedValuesAsync(cancellationToken);

    /// <summary>Tells the engine at once that the rendered field set changed, ahead of the reconcile this component runs on its own shortly after the render that changed it.</summary>
    /// <remarks>
    /// Ordinary use never needs it. Call it to read <see cref="Engine"/> synchronously right after
    /// removing a field, from the renderer's synchronization context; with no engine, or no change
    /// after the last reconcile, it does nothing.
    /// </remarks>
    public void NotifyFieldSetChanged() => Reconciler.ReconcileIfChanged();

    /// <summary>The component's rendered-field-set reconciler, built on first use over whichever engine the component holds when it runs.</summary>
    // Every batch of registry changes posts one reconcile, because this component has no render of
    // its own that reconciles. The registry reader answers null once TearDownEngine has cleared
    // the engine, which keeps a reconcile posted before Dispose from reaching the engine Dispose
    // tore down.
    private RenderedFieldSetReconciler Reconciler => _reconciler ??= new RenderedFieldSetReconciler(
        registry: () => _engine?.Registry,
        reconcile: () => _engine!.OnRenderedFieldsChanged(),
        renderWillReconcile: static () => false,
        postedFault: DispatchPostedFault);

    /// <summary>Hands a posted callback's throw to the nearest <c>ErrorBoundary</c> above this component, or to the renderer's unhandled path where there is none; once it is disposed it logs the throw and drops it.</summary>
    /// <param name="exception">What the callback threw, from a consumer's handler.</param>
    // As FormidableForm's own: the throw goes where one from this component's lifecycle would, and
    // a component the renderer has removed has no place left to dispatch from, so a throw that
    // arrives after Dispose is written to Trace and the host's logger and then dropped, never
    // dispatched or rethrown, as every late call on a disposed component does nothing. The check
    // runs on the dispatcher, as the form's does and for the same reason.
    private void DispatchPostedFault(Exception exception) =>
        _ = InvokeAsync(() =>
        {
            if (_disposed)
            {
                FormidableEngineFactory.ReportDroppedThrow<TModel>(_logger, nameof(FormidableValidator<TModel>), exception);
                return;
            }

            _ = DispatchExceptionAsync(exception);
        });

    /// <summary>The engine, or an <see cref="InvalidOperationException"/> saying the call arrived before the component bound to its cascaded <see cref="EditContext"/>.</summary>
    /// <returns>The built engine.</returns>
    /// <exception cref="InvalidOperationException">No engine has been built yet.</exception>
    // Every caller has already returned on a disposed component, whose engine Dispose cleared: a
    // late call (a server reply that arrives after the component is disposed) is dropped there,
    // with nothing for the page to guard. Only a call too early reaches the throw.
    private FormidableEngine<TModel> RequireEngine()
    {
        if (_engine is not null)
        {
            return _engine;
        }

        throw new InvalidOperationException(
            $"{nameof(FormidableValidator<TModel>)} has no engine yet — one is built when it first " +
            "binds to its cascaded EditContext, and this call arrived before that. Capture it with " +
            "@ref and call it from an event handler rather than from a lifecycle method that runs " +
            "ahead of the first render.");
    }

    /// <summary>Renders the cascaded <see cref="FormidableFormContext"/> around <see cref="ChildContent"/>, or nothing at all when there is no engine or no content.</summary>
    /// <param name="builder">The render tree builder.</param>
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (_context is null || ChildContent is null)
        {
            return;
        }

        builder.OpenComponent<CascadingValue<FormidableFormContext>>(0);
        builder.AddComponentParameter(1, "IsFixed", true);
        builder.AddComponentParameter(2, "Value", _context);
        var content = ChildContent(_context);
        builder.AddComponentParameter(3, "ChildContent", (RenderFragment)(inner =>
        {
            inner.OpenComponent<StateChangedRelay>(0);
            inner.AddComponentParameter(1, nameof(StateChangedRelay.Publisher), _engine!);
            inner.CloseComponent();
            inner.AddContent(2, content);
        }));
        builder.CloseComponent();
        // IsFixed: same reasoning as FormidableForm's identical cascade — a non-fixed
        // CascadingValue re-supplies every subscriber's parameters from a stale snapshot on every
        // re-render, which is what let a kit input's just-committed Value be overwritten with its
        // pre-keystroke value. Safe here for the same structural reason: the enclosing EditForm
        // (owned by the consumer, not this component) renders its subtree inside a region keyed on
        // its EditContext, so an EditContext swap tears down and rebuilds this component — and
        // everything cascaded from it — rather than leaving it in place to observe a replacement.
    }

    /// <summary>Tears down the engine and releases the click guard.</summary>
    public void Dispose()
    {
        // Recorded first, so an establish still awaiting its round trip finds this set rather
        // than registering a guard the release below has already gone past.
        _disposed = true;
        try
        {
            TearDownEngine();
        }
        finally
        {
            // Released whether or not the engine's disposal threw, as a rule's cancellation
            // callback can make it.
            ReleaseClickRecovery();
        }
    }

    /// <summary>Unsubscribes from the engine's registry, and in the <c>net11.0</c> build from its <see cref="EditContext"/>'s validation request, clears the field and disposes the engine; a no-op with no engine, and shared by the <see cref="EditContext"/> swap and disposal.</summary>
    private void TearDownEngine()
    {
        if (_engine is not { } engine)
        {
            return;
        }

        engine.Registry.Changed -= Reconciler.OnRegistryChanged;
#if NET11_0_OR_GREATER
        engine.EditContext.OnValidationRequested -= JoinValidationRequest;
#endif

        // Cleared before the disposal. Disposing cancels the engine's check, and with no
        // synchronization context (a WebAssembly host) a submit waiting on it resumes inside this
        // call: it must find the engine gone, or it would move focus for an engine this component
        // has let go of. A disposal that throws (a rule's cancellation callback) then leaves no
        // disposed engine behind, and the next parameter set builds a new one.
        _engine = null;
        engine.Dispose();
    }
}
