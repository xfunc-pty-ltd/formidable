using System.Linq.Expressions;
using Bunit;
using FluentValidation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Formidable.Blazor.Tests;

/// <summary>
/// <see cref="IFormidableEngine.Forget"/>, before a submit and after one, a server reply or a
/// load: the app changed a field's value in code, and the field reads as one nobody has
/// answered. The form is a payment agreement with one
/// student row. Course is required, and Fee is required only while Course holds a value, so
/// emptying Course in code changes what the rules say of Fee. Each test states its property and
/// the mutation of the engine that must break it.
/// </summary>
public class FormidableEngineForgetTests : BunitContext
{
    private const string CourseRequired = "Course required";
    private const string CourseBad = "Course bad";
    private const string FeeRequired = "Fee required";
    private const string CourseAdvised = "Course advised";
    private const string CourseRefused = "Course refused";
    private const string CourseQueried = "Course queried";
    private const string ReferenceRefused = "Reference refused";
    private const string ReferenceQueried = "Reference queried";
    private const string CoursePath = "Students[0].Course";

    private static readonly string FormLevelMessage = new FormidableOptions().DefensiveGateMessage;

    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan PastRefresh = new FormidableOptions().RefreshDebounce + TimeSpan.FromMilliseconds(1);

    private readonly FakeTimeProvider _clock = new();
    private AgreementValidator _validator = new(heldRules: false);

    public FormidableEngineForgetTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddFormidableBlazor();
        Services.AddSingleton<IValidator<Agreement>>(_ => _validator);
    }

    // Property: a field the person answered, then the app emptied and forgot, shows nothing
    // on any surface and is neither touched nor modified, though its rule fails for the value it
    // holds. Mutation that must break it: leave the field in the engaged set, so the check the
    // call starts files "Course required" on it.
    [Fact]
    public async Task A_forgotten_field_shows_nothing_after_the_app_empties_it()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        Assert.Contains("formidable-valid", ClassesOf(cut, "course0"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));

        AssertSilent(cut, "course0", CourseOf(agreement));
        var state = Engine(cut).GetFieldState(CourseOf(agreement));
        Assert.False(state.IsTouched);
        Assert.False(state.HasErrors);
    }

    // Property: the answer the live check filed for a field goes when the field is forgotten,
    // so a later commit on it shows nothing from before while its own check waits. Mutation that
    // must break it: leave the field's filed live verdict in place, so the commit that engages the
    // field again shows the old "Course required" until the window closes.
    [Fact]
    public async Task A_forgotten_field_that_is_committed_again_shows_no_message_from_before()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, new FormidableOptions { LiveDebounce = Window });
        await EditAsync(cut, "course0", "c1");
        await CloseWindowAsync(cut);
        await EditAsync(cut, "course0", string.Empty);
        await CloseWindowAsync(cut);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));
        await CloseWindowAsync(cut);
        AssertSilent(cut, "course0", CourseOf(agreement));

        // The commit engages the field at once, and its check waits for the window.
        await EditAsync(cut, "course0", "c2");

        Assert.Empty(MessagesOf(cut, "course0"));
        Assert.Empty(Engine(cut).GetIssues(CourseOf(agreement)));
        Assert.Empty(Engine(cut).EditContext.GetValidationMessages(CourseOf(agreement)));
    }

    // Property: Blazor's modified flag for the field is cleared. Mutation that must break it:
    // drop the MarkAsUnmodified call.
    [Fact]
    public async Task Forget_clears_the_modified_flag()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);
        Assert.True(Engine(cut).EditContext.IsModified(course));
        Assert.True(Engine(cut).GetFieldState(course).IsModified);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);

        Assert.False(Engine(cut).EditContext.IsModified(course));
        Assert.False(Engine(cut).GetFieldState(course).IsModified);
    }

    // Property: the call starts the live check an edit starts, so a message on another field
    // that the changed value settles goes with no other edit. Mutation that must break it: move
    // the edit stamp and start no check.
    [Fact]
    public async Task Forget_brings_other_fields_up_to_date()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", string.Empty);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));

        Assert.Empty(MessagesOf(cut, "fee0"));
        Assert.Empty(Engine(cut).GetIssues(FeeOf(agreement)));
        Assert.Contains("formidable-valid", ClassesOf(cut, "fee0"));
        AssertSilent(cut, "course0", CourseOf(agreement));
    }

    // Property: under TrackFormValidity the call brings IsFormValid up to date for the value
    // the app set, with no other edit. Mutation that must break it: move the edit stamp and start
    // no check, which leaves IsFormValid true over an empty required field.
    [Fact]
    public async Task Forget_brings_IsFormValid_up_to_date()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, new FormidableOptions { TrackFormValidity = true });
        await EditAsync(cut, "course0", "c1");
        Assert.True(Engine(cut).IsFormValid);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));

        Assert.False(Engine(cut).IsFormValid);
        AssertSilent(cut, "course0", CourseOf(agreement));
    }

    // Property: one call is one round of checks, however many fields it names, and each call is
    // an edit of its own, so two calls check twice. Either way both fields end silent. Mutations
    // that must break it: run the edit path once per named field, which checks twice for the one
    // call; move the edit stamp and start no check, which runs none.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task Each_Forget_call_runs_one_check_however_many_fields_it_names(bool oneCall, int checks)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", "f1");
        var before = _validator.ReferenceRuns;

        if (oneCall)
        {
            await ForgetAsync(
                cut,
                () =>
                {
                    agreement.Students[0].Course = null;
                    agreement.Students[0].Fee = null;
                },
                CourseOf(agreement),
                FeeOf(agreement));
        }
        else
        {
            await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));
            await ForgetAsync(cut, () => agreement.Students[0].Fee = null, FeeOf(agreement));
        }

        Assert.Equal(checks, _validator.ReferenceRuns - before);
        AssertSilent(cut, "course0", CourseOf(agreement));
        AssertSilent(cut, "fee0", FeeOf(agreement));
    }

    // Property: a field named twice counts once, and a field the engine holds nothing for
    // (its row never rendered) still makes the call an edit: nothing throws, the form is checked
    // once, and a mark taken before the call is no longer current. Mutation that must break it:
    // return early when no named field is in any record.
    [Fact]
    public async Task A_field_named_twice_or_never_seen_counts_once_and_throws_nothing()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);
        var neverSeen = new FieldIdentifier(new Student(), nameof(Student.Course));

        var before = _validator.ReferenceRuns;
        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course, neverSeen, course);
        Assert.Equal(1, _validator.ReferenceRuns - before);
        AssertSilent(cut, "course0", course);

        var mark = Engine(cut).MarkServerRequest();
        before = _validator.ReferenceRuns;
        await ForgetAsync(cut, () => { }, neverSeen);
        Assert.Equal(1, _validator.ReferenceRuns - before);
        Assert.False(Engine(cut).IsCurrent(mark));
    }

    // Property: the call is an edit, so a request marked before it gets its reply dropped.
    // Mutation that must break it: do not move the edit stamp.
    [Fact]
    public async Task Forget_drops_a_marked_reply_in_flight()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var engine = Engine(cut);
        var mark = engine.MarkServerRequest();
        Assert.True(engine.IsCurrent(mark));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));

        Assert.False(engine.IsCurrent(mark));
        var applied = await cut.InvokeAsync(() => engine.ApplyServerIssues(
            [new ValidationIssue("Students[0].Course", "Server says no")],
            mark));
        Assert.False(applied);
        Assert.False(engine.HasSubmitted);
        AssertSilent(cut, "course0", CourseOf(agreement));
    }

    // Property: what the call removes reaches the page in one publish however many fields it
    // names, made once the call counts as an edit and before any check begins; it names each
    // forgotten field and not a field the engine held nothing for. Mutations that must break it:
    // publish before the edit stamp moves, so a handler asking IsCurrent inside the publish still
    // hears true; publish once per field, so the page is shown one field forgotten and the next
    // not yet.
    [Fact]
    public async Task The_removals_publish_once_and_name_the_forgotten_field()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, new FormidableOptions { LiveDebounce = Window });
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", "f1");
        await CloseWindowAsync(cut);
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        var fee = FeeOf(agreement);
        var neverSeen = new FieldIdentifier(new Student(), nameof(Student.Course));
        var mark = engine.MarkServerRequest();
        var runsBefore = _validator.ReferenceRuns;

        // The window holds the check, so the call's own publish is the only one it makes.
        var publishes = await AtEachPublishAsync(
            engine,
            e => (Changed: e.ChangedFields, MarkCurrent: engine.IsCurrent(mark), Checking: engine.IsValidating, Runs: _validator.ReferenceRuns - runsBefore),
            () => cut.InvokeAsync(() =>
            {
                agreement.Students[0].Course = null;
                agreement.Students[0].Fee = null;
                engine.Forget(course, fee, neverSeen);
            }));

        var publish = Assert.Single(publishes);
        Assert.NotNull(publish.Changed);
        Assert.Contains(course, publish.Changed);
        Assert.Contains(fee, publish.Changed);
        Assert.DoesNotContain(neverSeen, publish.Changed);
        Assert.False(publish.MarkCurrent);
        Assert.False(publish.Checking);
        Assert.Equal(0, publish.Runs);
    }

    // Property: the call's publish is made under the promise an edit makes before its first
    // publish, so a field the changed value leaves valid keeps its valid class through every
    // publish of the call. Mutation that must break it: publish the removals after the edit stamp
    // has moved without first setting the promise that a check follows.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_fields_valid_class_does_not_blink(bool liveWindow)
    {
        var agreement = new Agreement();
        var options = new FormidableOptions { LiveDebounce = liveWindow ? Window : null };
        var cut = await RenderSettledAsync(agreement, options);
        await EditAsync(cut, "course0", "c1");
        await CloseWindowAsync(cut);
        await EditAsync(cut, "fee0", "f1");
        await CloseWindowAsync(cut);
        var engine = Engine(cut);
        var fee = FeeOf(agreement);
        Assert.True(engine.GetFieldState(fee).WouldPassSubmit);

        var readings = await AtEachPublishAsync(
            engine,
            _ => engine.GetFieldState(fee).WouldPassSubmit,
            async () =>
            {
                await ForgetAsync(cut, () => agreement.Students[0].Course = null, CourseOf(agreement));
                await CloseWindowAsync(cut);
            });

        Assert.NotEmpty(readings);
        Assert.DoesNotContain(false, readings);
        Assert.Contains("formidable-valid", ClassesOf(cut, "fee0"));
    }

    // Property: a forgotten field is one nobody has answered, so entering and leaving it
    // shows nothing, and a committed change engages it again: from then on the live check speaks
    // for it. Mutation that must break it: leave the field in the engaged set, so "Course required"
    // shows before the person has typed in the field again.
    [Fact]
    public async Task Entering_and_leaving_a_forgotten_field_shows_nothing_and_a_commit_engages_it_again()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);
        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);

        // What a control that reports a visit does when the person leaves it without typing.
        await cut.InvokeAsync(() =>
        {
            Engine(cut).MarkTouched(course);
            cut.Instance.Refresh();
        });
        await SettleAsync(cut);

        Assert.True(Engine(cut).GetFieldState(course).IsTouched);
        AssertSilent(cut, "course0", course);

        await EditAsync(cut, "course0", "c2");
        Assert.Contains("formidable-valid", ClassesOf(cut, "course0"));
        await EditAsync(cut, "course0", string.Empty);

        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Contains("formidable-invalid", ClassesOf(cut, "course0"));
        Assert.True(Engine(cut).GetFieldState(course).IsTouched);
    }

    // Property: the required mark comes from the rules, so forgetting a field changes
    // neither what GetFieldRequirement answers nor the rendered aria-required. Mutation that must
    // break it: have GetFieldRequirement answer NotRequired for a field that is neither touched nor
    // engaged.
    [Fact]
    public async Task A_forgotten_required_field_keeps_its_required_mark()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);
        Assert.Equal(FieldRequirement.Required, Engine(cut).GetFieldRequirement(course));
        Assert.Equal("true", cut.Find("div[data-entry=course0] input").GetAttribute("aria-required"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);

        Assert.Equal(FieldRequirement.Required, Engine(cut).GetFieldRequirement(course));
        Assert.Equal("true", cut.Find("div[data-entry=course0] input").GetAttribute("aria-required"));
    }

    // Property: the check a forget starts lights the forgotten field as checking while it
    // runs, and leaves nothing on it once it lands. Mutation that must break it: leave the field
    // in the engaged set, so the landing files the held rule's "Course required".
    [Fact]
    public async Task A_forgotten_field_may_show_checking_while_its_own_check_runs()
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);

        var hold = _validator.HoldCourse();
        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);

        Assert.True(Engine(cut).GetFieldState(course).IsValidating);
        Assert.Contains("formidable-pending", ClassesOf(cut, "course0"));
        Assert.Empty(MessagesOf(cut, "course0"));

        _validator.Release(hold);
        await SettleAsync(cut);

        Assert.False(Engine(cut).GetFieldState(course).IsValidating);
        AssertSilent(cut, "course0", course);
    }

    // Property: a check whose rule had already started on the field's old value files nothing on
    // the field once it is forgotten, whether the forget's own check takes its place (no window) or
    // the older check lands first (a window holds the forget's check). Mutation that must break
    // it: leave the field in the engaged set, so the older check's "Course bad" (under a window)
    // or the newer check's "Course required" (without one) is filed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_forget_does_not_take_back_a_verdict_from_an_older_check(bool liveWindow)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var options = new FormidableOptions { LiveDebounce = liveWindow ? Window : null };
        var cut = await RenderSettledAsync(agreement, options);
        await EditAsync(cut, "course0", "c1");
        await CloseWindowAsync(cut);
        var course = CourseOf(agreement);

        // The check waits inside Course's own rule, which has already read the value "bad".
        var hold = _validator.HoldCourse();
        var courseRunsBefore = _validator.CourseRuns;
        await EditAsync(cut, "course0", "bad", settle: false);
        await PassWindowAsync(cut);
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsValidating);
        Assert.Equal(1, _validator.CourseRuns - courseRunsBefore);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);
        Assert.Empty(MessagesOf(cut, "course0"));

        _validator.Release(hold);
        await SettleAsync(cut);
        AssertSilent(cut, "course0", course);

        await CloseWindowAsync(cut);
        AssertSilent(cut, "course0", course);
        var state = Engine(cut).GetFieldState(course);
        Assert.False(state.IsTouched);
        Assert.False(state.IsModified);
        Assert.False(state.IsValidating);
        Assert.False(state.HasErrors);
        Assert.DoesNotContain(CourseBad, SummaryOf(cut));
    }

    // Property: a page that empties and forgets a dependent field inside another input's change
    // callback, ahead of that input's own change notification, ends with the forgotten field
    // silent, the picked field judged, and the dependent message settled. The two edits of that
    // turn cost one start of the forgotten field's async rule, and two of the picked field's
    // without a live window (the pick's own check takes the forget's place) or one with a window
    // (both edits share it). Mutation that must break it: leave the field in the engaged set, so
    // the pick's check files "Course required" on it.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task A_forget_inside_a_change_callback_leaves_the_field_silent(bool liveWindow, int personRuleStarts)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var options = new FormidableOptions { LiveDebounce = liveWindow ? Window : null };
        var cut = await RenderSettledAsync(
            agreement,
            options,
            (student, engine) =>
            {
                student.Course = null;
                engine.Forget(new FieldIdentifier(student, nameof(Student.Course)));
            });
        await EditAsync(cut, "course0", "c1");
        await CloseWindowAsync(cut);
        await EditAsync(cut, "fee0", string.Empty);
        await CloseWindowAsync(cut);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));
        var course = CourseOf(agreement);
        var personBefore = _validator.PersonRuns;
        var courseBefore = _validator.CourseRuns;

        var hold = _validator.HoldBoth();
        await EditAsync(cut, "person0", "p2", settle: false);
        await PassWindowAsync(cut);
        await TurnAsync(cut);
        _validator.Release(hold);
        await SettleAsync(cut);

        AssertSilent(cut, "course0", course);
        Assert.False(Engine(cut).GetFieldState(course).IsTouched);
        Assert.False(Engine(cut).GetFieldState(course).IsModified);
        var person = Engine(cut).GetFieldState(new FieldIdentifier(agreement.Students[0], nameof(Student.Person)));
        Assert.True(person.IsTouched);
        Assert.True(person.IsModified);
        Assert.Contains("formidable-valid", ClassesOf(cut, "person0"));
        Assert.Empty(MessagesOf(cut, "fee0"));
        Assert.Equal(personRuleStarts, _validator.PersonRuns - personBefore);
        Assert.Equal(1, _validator.CourseRuns - courseBefore);
    }

    // Property: a forget of a field made from that field's own change callback does not last
    // where the input reports its change at once. The input reports the change after the
    // callback returns, and that report is a committed change: the field is touched, engaged and
    // judged for the value the callback left in it. An input that holds its report for a blur
    // has that report dropped by the call, so the field stays silent through the blur. Mutation
    // that must break it: have an input skip its report when its field was forgotten during the
    // commit, which leaves the field silent in both modes.
    [Theory]
    [InlineData(InputUpdateMode.OnChange, true)]
    [InlineData(InputUpdateMode.OnBlur, false)]
    public async Task A_forget_from_the_fields_own_change_callback_is_followed_by_the_inputs_report(InputUpdateMode updateOn, bool engagedAgain)
    {
        var agreement = new Agreement();
        var calls = 0;
        var cut = await RenderSettledAsync(
            agreement,
            onCourseChanged: (student, engine) =>
            {
                calls++;
                student.Course = null;
                engine.Forget(new FieldIdentifier(student, nameof(Student.Course)));
            },
            courseUpdateOn: updateOn);
        var course = CourseOf(agreement);

        await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Change("c1"));
        await SettleAsync(cut);
        if (updateOn == InputUpdateMode.OnBlur)
        {
            await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Blur());
            await SettleAsync(cut);
        }

        Assert.Equal(1, calls);
        Assert.Null(agreement.Students[0].Course);
        var state = Engine(cut).GetFieldState(course);
        Assert.Equal(engagedAgain, state.IsTouched);
        Assert.Equal(engagedAgain, state.IsModified);
        if (engagedAgain)
        {
            Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
            Assert.Contains("formidable-invalid", ClassesOf(cut, "course0"));
        }
        else
        {
            AssertSilent(cut, "course0", course);
        }
    }

    // Property: a StateChanged handler that forgets a field while that field's first committed
    // change is being taken in does not keep it forgotten: the change engages the field once the
    // handler has returned, and the field shows the message for the value the handler left in
    // it. Mutation that must break it: engage a committed field before its first touch is
    // published, so the handler's forget is the last word and the field stays silent.
    [Fact]
    public async Task A_StateChanged_handler_that_forgets_the_field_being_committed_is_followed_by_its_engagement()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        var fired = 0;

        void ForgetCourse(object? sender, FormidableStateChangedEventArgs e)
        {
            if (fired > 0 || !e.Includes(course))
            {
                return;
            }

            fired++;
            agreement.Students[0].Course = null;
            engine.Forget(course);
        }

        engine.StateChanged += ForgetCourse;
        try
        {
            await EditAsync(cut, "course0", "c1");
        }
        finally
        {
            engine.StateChanged -= ForgetCourse;
        }

        Assert.Equal(1, fired);
        Assert.Null(agreement.Students[0].Course);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Equal([CourseRequired], engine.GetIssues(course).Select(issue => issue.Message));
    }

    // Property: the call works from its own copy of the fields it was given. A StateChanged
    // handler that rewrites the caller's array while the call's removals publish changes neither
    // the fields forgotten nor the fields that show "checking" for the check the call starts.
    // Mutation that must break it: hand the caller's array on to the rest of the call, so the
    // field the handler wrote in shows "checking" and the forgotten field does not.
    [Fact]
    public async Task A_handler_that_rewrites_the_callers_array_mid_call_changes_nothing()
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", "f1");
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        var fee = FeeOf(agreement);
        FieldIdentifier[] named = [course];
        var rewrites = 0;

        void Rewrite(object? sender, FormidableStateChangedEventArgs e)
        {
            rewrites++;
            named[0] = fee;
        }

        var hold = _validator.HoldCourse();
        engine.StateChanged += Rewrite;
        try
        {
            await cut.InvokeAsync(() =>
            {
                agreement.Students[0].Course = null;
                engine.Forget(named);
                cut.Instance.Refresh();
            });
            await TurnAsync(cut);
        }
        finally
        {
            engine.StateChanged -= Rewrite;
        }

        Assert.True(rewrites > 0);
        Assert.Equal(fee, named[0]);
        Assert.True(engine.IsValidating);
        Assert.True(engine.GetFieldState(course).IsValidating);
        Assert.False(engine.GetFieldState(fee).IsValidating);

        _validator.Release(hold);
        await SettleAsync(cut);
        AssertSilent(cut, "course0", course);
        Assert.True(engine.GetFieldState(fee).IsTouched);
        Assert.Contains("formidable-valid", ClassesOf(cut, "fee0"));
    }

    // Property: under LiveDebounce the call's check waits for the window as an edit's does:
    // no rule runs until the window's width has passed since the call, a window already open
    // starts again from the call, and one check runs when it closes. Mutation that must break it:
    // start the live check at once whatever LiveDebounce says.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forget_under_a_live_window_checks_when_the_window_closes(bool windowAlreadyOpen)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, new FormidableOptions { LiveDebounce = Window });
        await EditAsync(cut, "course0", "c1");
        await CloseWindowAsync(cut);
        await EditAsync(cut, "fee0", string.Empty);
        await CloseWindowAsync(cut);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));
        var course = CourseOf(agreement);

        if (windowAlreadyOpen)
        {
            await EditAsync(cut, "course0", "c2");
            await AdvanceAsync(cut, TimeSpan.FromMilliseconds(150));
        }

        var before = _validator.ReferenceRuns;
        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        AssertSilent(cut, "course0", course);

        // 199 ms after the call, which is 349 ms after the edit that opened the window.
        await AdvanceAsync(cut, TimeSpan.FromMilliseconds(199));
        Assert.Equal(0, _validator.ReferenceRuns - before);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));
        AssertSilent(cut, "course0", course);

        await AdvanceAsync(cut, TimeSpan.FromMilliseconds(2));
        await SettleAsync(cut);
        Assert.Equal(1, _validator.ReferenceRuns - before);
        Assert.Empty(MessagesOf(cut, "fee0"));
        AssertSilent(cut, "course0", course);
    }

    // Property: a field a blocked submit showed stops showing what that submit and the re-checks
    // after it say of it once it is forgotten. Its error and its warning stay away through two
    // re-checks, no form-level message comes up in their place, and the next submit is blocked by
    // the field and shows both again. Mutations that must break it: leave the field among the
    // fields a submit showed an error on, so "Course required" comes back as the call's own check
    // lands; leave it among the fields a submit showed a warning on, so "Course advised" does;
    // have every blocked submit arm the form-level message, so it comes up over the forgotten
    // field's error.
    [Fact]
    public async Task After_a_blocked_submit_a_forgotten_field_is_silent_until_the_next_submit()
    {
        _validator = new AgreementValidator(heldRules: false, courseAdvice: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        var course = CourseOf(agreement);

        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([CourseRequired, CourseAdvised], MessagesOf(cut, "course0"));
        await EditAsync(cut, "course0", "c1");
        await RecheckAsync(cut);
        Assert.Empty(MessagesOf(cut, "course0"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        AssertSilent(cut, "course0", course);
        Assert.Empty(FormLevelOf(cut));

        await RecheckAsync(cut);
        AssertSilent(cut, "course0", course);
        Assert.Empty(FormLevelOf(cut));

        await EditAsync(cut, "reference", "r2");
        await RecheckAsync(cut);
        AssertSilent(cut, "course0", course);
        Assert.Empty(FormLevelOf(cut));

        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([CourseRequired, CourseAdvised], MessagesOf(cut, "course0"));
        Assert.Contains("formidable-invalid", ClassesOf(cut, "course0"));
    }

    // Property: a server reply's messages for a forgotten field go in the call itself, its error
    // and its warning alike, while the reply's messages for other fields stay until the form is
    // re-checked. Mutations that must break it: leave the server's errors for the field in place,
    // so "Course refused" still shows; leave its other messages in place, so "Course queried" does.
    [Fact]
    public async Task Forget_drops_the_server_messages_that_name_the_field_and_keeps_the_rest()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);
        await ApplyAsync(
            cut,
            new ValidationIssue(CoursePath, CourseRefused),
            new ValidationIssue(CoursePath, CourseQueried, ValidationSeverity.Warning),
            new ValidationIssue(nameof(Agreement.Reference), ReferenceRefused),
            new ValidationIssue(nameof(Agreement.Reference), ReferenceQueried, ValidationSeverity.Warning));
        Assert.Equal([CourseRefused, CourseQueried], MessagesOf(cut, "course0"));
        Assert.Equal([ReferenceRefused, ReferenceQueried], MessagesOf(cut, "reference"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);

        AssertSilent(cut, "course0", course);
        Assert.Equal([ReferenceRefused, ReferenceQueried], MessagesOf(cut, "reference"));

        await RecheckAsync(cut);
        Assert.Empty(MessagesOf(cut, "reference"));
        AssertSilent(cut, "course0", course);
    }

    // Property: where a server reply's only error names a field on the page, forgetting that
    // field takes the error away and brings no form-level message up in its place, before or
    // after a blocked submit; the next submit is blocked by the emptied field and shows its own
    // message. Mutations that must break it: leave the server's error in place; have every reply
    // that carries an error arm the form-level message, so it comes up over the forgotten field's
    // error.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forgetting_the_last_server_error(bool afterBlockedSubmit)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        var course = CourseOf(agreement);
        if (afterBlockedSubmit)
        {
            Assert.False((await SubmitAsync(cut)).CanProceed);
        }

        await EditAsync(cut, "course0", "c1");
        await RecheckAsync(cut);
        await ApplyAsync(cut, new ValidationIssue(CoursePath, CourseRefused));
        Assert.Equal([CourseRefused], MessagesOf(cut, "course0"));
        Assert.Empty(FormLevelOf(cut));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        AssertSilent(cut, "course0", course);
        Assert.Empty(FormLevelOf(cut));
        Assert.Empty(SummaryOf(cut));

        await RecheckAsync(cut);
        await EditAsync(cut, "reference", "r2");
        await RecheckAsync(cut);
        AssertSilent(cut, "course0", course);
        Assert.Empty(FormLevelOf(cut));
        Assert.Empty(SummaryOf(cut));

        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Empty(FormLevelOf(cut));
    }

    // Property: a reply whose only error names a field off the page raises the form-level
    // message, and forgetting that field takes the message down in the call's own publish, since
    // no error is left for it to stand for. Set to a value that passes, the field brings nothing
    // back: the message shows at no publish of the call. Emptied, the field fails the check the
    // call starts, so the form would be refused for an error nothing on the page shows, and the
    // message returns as that check lands. Either way the re-check changes nothing, and nothing
    // is said of the field itself. Mutations that must break it: leave the server's error in
    // place, so the message still stands at the first publish the call causes; have the call
    // stand the form-level message down, so it does not return for the emptied field.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Forgetting_the_field_a_replys_only_error_named_takes_the_form_level_message_down(bool passes)
    {
        var agreement = new Agreement();
        agreement.Students[0].Course = "c1";
        var cut = await RenderSettledAsync(agreement, courseOffPage: true);
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        await ApplyAsync(cut, new ValidationIssue(CoursePath, CourseRefused));
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));

        var formLevelAtEachPublish = await AtEachPublishAsync(
            engine,
            _ => FormLevelOf(cut),
            () => ForgetAsync(cut, () => agreement.Students[0].Course = passes ? "c2" : null, course));

        string[] afterwards = passes ? [] : [FormLevelMessage];
        Assert.NotEmpty(formLevelAtEachPublish);
        Assert.Empty(formLevelAtEachPublish[0]);
        if (passes)
        {
            Assert.All(formLevelAtEachPublish, shown => Assert.Empty(shown));
        }

        Assert.Equal(afterwards, formLevelAtEachPublish[^1]);
        Assert.Equal(afterwards, FormLevelOf(cut));
        AssertNothingSaidOf(cut, course);

        await RecheckAsync(cut);
        Assert.Equal(afterwards, FormLevelOf(cut));
        AssertNothingSaidOf(cut, course);
    }

    // Property: the form-level message can come up after a forget. A submit blocked while the
    // field was off the page showed that message; the field then returned and the person filled
    // it, which took the message down. When the app empties and forgets the field, the form
    // would again be refused for an error nothing on the page shows, so the message returns and
    // stays until the next submit shows the field's own. The field itself stays silent.
    // Mutation that must break it: have the call stand the form-level message down.
    [Fact]
    public async Task Forgetting_a_field_a_blocked_submit_could_not_show_brings_the_form_level_message_back()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, courseOffPage: true);
        var course = CourseOf(agreement);
        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));

        await ShowCourseAsync(cut, show: true);
        await RecheckAsync(cut);
        await EditAsync(cut, "course0", "c1");
        await RecheckAsync(cut);
        Assert.Empty(FormLevelOf(cut));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));
        Assert.Empty(MessagesOf(cut, "course0"));
        Assert.Empty(Engine(cut).GetIssues(course));
        Assert.Empty(ClassesOf(cut, "course0"));

        await RecheckAsync(cut);
        await EditAsync(cut, "reference", "r2");
        await RecheckAsync(cut);
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));
        Assert.Empty(MessagesOf(cut, "course0"));

        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Empty(FormLevelOf(cut));
    }

    // Property: forgetting a field takes the form's stored answer for it away with everything
    // else, so the call's own publish cannot raise the form-level message for a value the page
    // has just replaced. A
    // submit blocked while the field was off the page armed that message; the field returned and
    // its own error on screen kept the message down. The page then sets the field to a value
    // that passes and forgets it: the message shows at no publish, while the call's check waits
    // (in an async rule, or for the live window) or after it. Mutation that must break it: keep
    // the form's stored errors for a forgotten field, so the message comes up at the call's own
    // publish and stays until the check lands.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forgetting_a_field_whose_error_kept_the_form_level_message_down_does_not_raise_it(bool liveWindow)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var options = new FormidableOptions { LiveDebounce = liveWindow ? Window : null };
        var cut = await RenderSettledAsync(agreement, options, courseOffPage: true);
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));
        await ShowCourseAsync(cut, show: true);
        await RecheckAsync(cut);
        await EditAsync(cut, "course0", "bad");
        await CloseWindowAsync(cut);
        await RecheckAsync(cut);
        Assert.Equal([CourseBad], MessagesOf(cut, "course0"));
        Assert.Empty(FormLevelOf(cut));

        var hold = _validator.HoldCourse();
        var formLevelAtEachPublish = await AtEachPublishAsync(
            engine,
            _ => FormLevelOf(cut),
            async () =>
            {
                await ForgetAsync(cut, () => agreement.Students[0].Course = "c2", settle: false, course);
                await TurnAsync(cut);

                // The call's check has not answered yet: it waits in Course's rule, or for the window.
                Assert.Equal(!liveWindow, engine.IsValidating);
                Assert.Empty(FormLevelOf(cut));
                Assert.DoesNotContain(FormLevelMessage, SummaryOf(cut));

                _validator.Release(hold);
                await CloseWindowAsync(cut);
                await RecheckAsync(cut);
            });

        Assert.NotEmpty(formLevelAtEachPublish);
        Assert.All(formLevelAtEachPublish, shown => Assert.Empty(shown));
        Assert.Empty(SummaryOf(cut));
        AssertSilent(cut, "course0", course);
    }

    // Property: a form-level message that stands for a field's own error goes when the field is
    // forgotten, in the call's own publish and from the edit context's messages with it, and
    // comes back only when a check finds the field failing for the value it then holds. A submit
    // blocked while the field was off the page raised the message, and the field's return left
    // it standing. With the defaults the call's own check brings it back for a field left empty,
    // and nothing does for a field set to a passing value. Mutations that must break it: keep the
    // form's stored errors for a forgotten field, so the message still stands at the call's
    // first publish; publish only when a record of the field's own went, so the edit context
    // keeps the message; have the call disarm the form-level message, so it never comes back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forgetting_the_field_a_standing_form_level_message_speaks_for(bool passes)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, courseOffPage: true);
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        var form = new FieldIdentifier(agreement, string.Empty);
        Assert.False((await SubmitAsync(cut)).CanProceed);
        await ShowCourseAsync(cut, show: true);
        await RecheckAsync(cut);
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));
        Assert.Equal([FormLevelMessage], engine.EditContext.GetValidationMessages(form));

        var atEachPublish = await AtEachPublishAsync(
            engine,
            _ => (Engine: FormLevelOf(cut), EditContext: engine.EditContext.GetValidationMessages(form).ToArray()),
            () => ForgetAsync(cut, () => agreement.Students[0].Course = passes ? "c2" : null, course));

        string[] afterwards = passes ? [] : [FormLevelMessage];
        Assert.NotEmpty(atEachPublish);
        Assert.Empty(atEachPublish[0].Engine);
        Assert.Empty(atEachPublish[0].EditContext);
        Assert.Equal(afterwards, atEachPublish[^1].Engine);
        Assert.Equal(afterwards, FormLevelOf(cut));
        Assert.Equal(afterwards, engine.EditContext.GetValidationMessages(form));
        AssertSilent(cut, "course0", course);

        await RecheckAsync(cut);
        Assert.Equal(afterwards, FormLevelOf(cut));
        AssertSilent(cut, "course0", course);

        Assert.Equal(passes, (await SubmitAsync(cut)).CanProceed);
        Assert.Empty(FormLevelOf(cut));
    }

    // Property: where neither wait ever passes, no check follows a forget, so the form-level
    // message that stood for the forgotten field's own error is gone until the next submit,
    // though the field still fails. That submit is blocked by the field and shows its message.
    // IsFormValid does not turn true in between. Mutations that must break it: keep the form's
    // stored errors for a forgotten field, so the message stays; publish only when a record of
    // the field's own went, so the edit context keeps the message.
    [Fact]
    public async Task With_no_check_to_follow_a_forgotten_fields_form_level_message_waits_for_the_next_submit()
    {
        var agreement = new Agreement();
        var options = new FormidableOptions
        {
            TrackFormValidity = true,
            LiveDebounce = Timeout.InfiniteTimeSpan,
            RefreshDebounce = Timeout.InfiniteTimeSpan,
        };
        var cut = await RenderSettledAsync(agreement, options, courseOffPage: true);
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        var form = new FieldIdentifier(agreement, string.Empty);
        Assert.False((await SubmitAsync(cut)).CanProceed);
        await ShowCourseAsync(cut, show: true);
        await RecheckAsync(cut);
        Assert.Equal([FormLevelMessage], FormLevelOf(cut));
        Assert.False(engine.IsFormValid);
        var before = _validator.ReferenceRuns;

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        await RecheckAsync(cut);

        Assert.Equal(0, _validator.ReferenceRuns - before);
        Assert.Empty(FormLevelOf(cut));
        Assert.Empty(engine.EditContext.GetValidationMessages(form));
        Assert.Empty(SummaryOf(cut));
        Assert.False(engine.IsFormValid);
        AssertSilent(cut, "course0", course);

        var outcome = await SubmitAsync(cut);
        Assert.False(outcome.CanProceed);
        Assert.Equal("Course", Assert.Single(outcome.VisibleErrorSummary));
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Empty(FormLevelOf(cut));
    }

    // Property: a field a server reply named while the form's own answer was out of date shows
    // the server's message alone, the form's own being kept back. Forgetting the field ends that
    // too, so a submit that then lands blocked, edited through every one of its checks, shows the
    // field's own message and names the field in its summary. Mutation that must break it: leave
    // the field among those kept back, so that submit shows nothing for it and names only the form.
    [Fact]
    public async Task A_held_back_field_is_released_by_Forget()
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);

        // The submit's first check waits. An edit made meanwhile puts the form's stored answer
        // behind the values, so the reply that follows keeps the form's own answer for Course back.
        var hold = _validator.HoldBoth();
        var submit = cut.InvokeAsync(() => Form(cut).SubmitAsync());
        await TurnAsync(cut);
        await EditAsync(cut, "reference", "r2", settle: false);
        await cut.InvokeAsync(() => Engine(cut).ApplyServerIssues([new ValidationIssue(CoursePath, CourseRefused)]));
        await TurnAsync(cut);
        Assert.Equal([CourseRefused], MessagesOf(cut, "course0"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);
        Assert.Empty(MessagesOf(cut, "course0"));

        // Each of the two checks the submit makes again is edited in its turn, so the third
        // lands for values that have moved since it read them.
        hold = await _validator.ReleaseIntoNextHoldAsync(hold);
        await EditAsync(cut, "reference", "r3", settle: false);
        hold = await _validator.ReleaseIntoNextHoldAsync(hold);
        await EditAsync(cut, "reference", "r4", settle: false);
        _validator.Release(hold);
        var outcome = await submit;

        Assert.False(outcome.CanProceed);
        Assert.Equal("Course", Assert.Single(outcome.VisibleErrorSummary));
        await SettleAsync(cut);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Empty(FormLevelOf(cut));
    }

    // Property: a field forgotten while a submit is checking does not get past that submit. The
    // submit checks again for the changed value, is blocked by the emptied field, names it in
    // its outcome and shows its message, as it would for a value the person emptied by hand; the
    // field is still neither touched nor modified. Mutation that must break it: do not count the
    // call as an edit, so the submit reports the answer it computed for the old value and passes.
    [Fact]
    public async Task Forget_during_a_submit()
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, new FormidableOptions { TrackFormValidity = true });
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);
        Assert.True(Engine(cut).IsFormValid);

        // The submit's first check has read every value, the filled Course among them, and
        // waits in its last rule.
        var hold = _validator.HoldLast();
        var personRunsBefore = _validator.PersonRuns;
        var submit = cut.InvokeAsync(() => Form(cut).SubmitAsync());
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsSubmitting);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);
        Assert.Contains("formidable-pending", ClassesOf(cut, "course0"));

        _validator.Release(hold);
        var outcome = await submit;
        await SettleAsync(cut);

        Assert.False(outcome.CanProceed);
        Assert.Equal(2, _validator.PersonRuns - personRunsBefore);
        var error = Assert.Single(outcome.Report.Errors);
        Assert.Equal(CoursePath, error.Path);
        Assert.Equal(CourseRequired, error.Message);
        Assert.Equal("Course", Assert.Single(outcome.VisibleErrorSummary));
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.Contains("formidable-invalid", ClassesOf(cut, "course0"));
        var state = Engine(cut).GetFieldState(course);
        Assert.False(state.IsTouched);
        Assert.False(state.IsModified);
        Assert.False(Engine(cut).IsFormValid);

        await RecheckAsync(cut);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
    }

    // Property: forgetting a field exempts it from nothing. With no edit beside the call, a
    // submit started in the same turn checks the value the app set, is blocked by it and shows
    // its message. Mutation that must break it: do not count the call as an edit, and let a
    // submit report from the answers already stored, so it passes on the answer for the old value.
    [Fact]
    public async Task A_submit_never_passes_a_forgotten_field_that_fails()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var course = CourseOf(agreement);

        var outcome = await cut.InvokeAsync(() =>
        {
            agreement.Students[0].Course = null;
            Engine(cut).Forget(course);
            return Form(cut).SubmitAsync();
        });
        await SettleAsync(cut);

        Assert.False(outcome.CanProceed);
        var error = Assert.Single(outcome.Report.Errors);
        Assert.Equal(CourseRequired, error.Message);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
    }

    // Property: a field that shows what its loaded value earned (valid for "c1", its message for
    // "bad") is forgotten like one the person answered: nothing shows and it is no longer touched,
    // through the re-check as well. Mutations that must break it: leave the field touched; leave
    // it in the engaged set, so the call's own check files "Course required" on it.
    [Theory]
    [InlineData("c1")]
    [InlineData("bad")]
    public async Task Forget_after_a_load(string loaded)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        agreement.Students[0].Course = loaded;
        var cut = await RenderSettledAsync(agreement);
        var course = CourseOf(agreement);
        await cut.InvokeAsync(() => Form(cut).DiscloseLoadedValuesAsync());
        await SettleAsync(cut);
        Assert.True(Engine(cut).GetFieldState(course).IsTouched);
        if (loaded == "bad")
        {
            Assert.Equal([CourseBad], MessagesOf(cut, "course0"));
        }
        else
        {
            Assert.Contains("formidable-valid", ClassesOf(cut, "course0"));
        }

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        AssertSilent(cut, "course0", course);
        Assert.False(Engine(cut).GetFieldState(course).IsTouched);

        await RecheckAsync(cut);
        AssertSilent(cut, "course0", course);
        Assert.False(Engine(cut).GetFieldState(course).IsTouched);
    }

    // Property: a field emptied and forgotten while a load is checking is not taken up by that
    // load when it lands, since the load reads the values as they then stand: nothing shows on
    // it and it is not touched, while a field whose loaded value stands is. Mutation that must
    // break it: leave the field in the engaged set, so the check after the load files "Course
    // required" on it.
    [Fact]
    public async Task A_field_emptied_and_forgotten_while_a_load_runs_stays_silent()
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        agreement.Students[0].Course = "c1";
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c9");
        var course = CourseOf(agreement);

        var hold = _validator.HoldBoth();
        var load = cut.InvokeAsync(() => Form(cut).DiscloseLoadedValuesAsync());
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsValidating);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);
        _validator.Release(hold);
        await load;
        await SettleAsync(cut);

        AssertSilent(cut, "course0", course);
        Assert.False(Engine(cut).GetFieldState(course).IsTouched);
        Assert.True(Engine(cut).GetFieldState(new FieldIdentifier(agreement.Students[0], nameof(Student.Person))).IsTouched);

        await RecheckAsync(cut);
        AssertSilent(cut, "course0", course);
    }

    // Property: a forgotten field that still holds a value when a running load lands is taken up
    // by that load like any other loaded value, because the load speaks for the values the model
    // holds as it lands: the field shows valid and is touched again. Mutation that must break
    // it: have a load skip a field that is neither touched nor engaged as it lands.
    [Fact]
    public async Task A_field_forgotten_while_a_load_runs_is_taken_up_by_the_load_if_it_holds_a_value()
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        agreement.Students[0].Course = "c1";
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c9");
        var course = CourseOf(agreement);

        var hold = _validator.HoldBoth();
        var load = cut.InvokeAsync(() => Form(cut).DiscloseLoadedValuesAsync());
        await TurnAsync(cut);

        await ForgetAsync(cut, () => agreement.Students[0].Course = "c2", settle: false, course);
        await TurnAsync(cut);
        Assert.False(Engine(cut).GetFieldState(course).IsTouched);
        _validator.Release(hold);
        await load;
        await SettleAsync(cut);

        Assert.True(Engine(cut).GetFieldState(course).IsTouched);
        Assert.Contains("formidable-valid", ClassesOf(cut, "course0"));
        Assert.Empty(MessagesOf(cut, "course0"));
    }

    // Property: a forgotten field whose input leaves the page while its live window is open
    // leaves the form as a field the person emptied by hand does in the same sequence: the
    // window's check is not run for it, the re-check the departure arms runs once and leaves the
    // dependent field's message standing, and the check the next edit starts is what brings
    // that message up to date. Mutation that must break it: keep a departed field in the open
    // window whether or not it is engaged, so the window's check runs for it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_forgotten_field_that_leaves_the_page_inside_its_live_window(bool forgotten)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, new FormidableOptions { LiveDebounce = Window });
        await EditAsync(cut, "course0", "c1");
        await CloseWindowAsync(cut);
        await EditAsync(cut, "fee0", string.Empty);
        await CloseWindowAsync(cut);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));
        var course = CourseOf(agreement);
        var before = _validator.ReferenceRuns;

        await EmptyCourseAsync(cut, agreement, inCode: forgotten);

        await ShowCourseAsync(cut, show: false);
        await PassWindowAsync(cut);
        await SettleAsync(cut);
        Assert.Equal(0, _validator.ReferenceRuns - before);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));
        AssertNothingSaidOf(cut, course);

        await RecheckAsync(cut);
        Assert.Equal(1, _validator.ReferenceRuns - before);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));
        AssertNothingSaidOf(cut, course);

        await EditAsync(cut, "reference", "r2");
        await CloseWindowAsync(cut);
        Assert.Empty(MessagesOf(cut, "fee0"));
        AssertNothingSaidOf(cut, course);
    }

    // Property: a forget made while a submit or a load is checking still brings the other fields
    // up to date when that submit or load ends without an answer (cancelled, or stopped by a rule
    // that throws): the message on the field that depended on the emptied value goes with no
    // other edit, as it does when the person empties the value by hand, and the forgotten field
    // stays silent. Mutation that must break it: when a submit or load that ended unanswered gives
    // back the checks it displaced, drop every field that is no longer engaged.
    [Theory]
    [InlineData("a submit that is cancelled", true)]
    [InlineData("a submit that is cancelled", false)]
    [InlineData("a submit whose rule throws", true)]
    [InlineData("a submit whose rule throws", false)]
    [InlineData("a load that is cancelled", true)]
    [InlineData("a load that is cancelled", false)]
    public async Task A_forget_made_while_a_submit_or_load_runs_is_checked_when_that_pass_ends_unanswered(string pass, bool forgotten)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        var course = CourseOf(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", string.Empty);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));

        // The pass has read every value, the filled Course among them, and waits in its last rule.
        using var cancellation = new CancellationTokenSource();
        var hold = _validator.HoldLast();
        Task<SubmitOutcome>? rootSubmit = null;
        Task running;
        switch (pass)
        {
            case "a submit that is cancelled":
                running = cut.InvokeAsync(() => Engine(cut).ValidateForSubmitAsync(cancellation.Token));
                break;
            case "a submit whose rule throws":
                running = rootSubmit = cut.InvokeAsync(() => Form(cut).SubmitAsync());
                break;
            default:
                running = cut.InvokeAsync(() => Engine(cut).DiscloseLoadedValuesAsync(cancellation.Token));
                break;
        }

        await TurnAsync(cut);
        Assert.True(Engine(cut).IsValidating);

        await EmptyCourseAsync(cut, agreement, inCode: forgotten, settle: false);

        await TurnAsync(cut);
        Assert.True(Engine(cut).IsValidating);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));

        if (rootSubmit is not null)
        {
            _validator.Fail(hold, new InvalidOperationException("The rule failed."));
            var outcome = await rootSubmit;
            Assert.False(outcome.CanProceed);
            Assert.NotNull(outcome.Fault);
        }
        else
        {
            await CancelAsync(cut, cancellation, hold, running);
        }

        await SettleAsync(cut);

        Assert.False(Engine(cut).HasSubmitted);
        Assert.Empty(MessagesOf(cut, "fee0"));
        Assert.Empty(Engine(cut).GetIssues(FeeOf(agreement)));
        if (forgotten)
        {
            AssertSilent(cut, "course0", course);
        }
        else
        {
            Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        }
    }

    // Property: a forget whose own check is still running when a submit begins is checked after
    // all when that submit is cancelled. The submit takes the running check's place, and ends with
    // no answer, so the message on the field that depended on the emptied value goes once the
    // submit has ended, with no other edit, as for a value the person emptied by hand. Mutation
    // that must break it: when a submit or load that ended unanswered gives back the checks it
    // displaced, drop every field that is no longer engaged.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_forget_whose_check_a_submit_displaced_is_checked_when_that_submit_is_cancelled(bool forgotten)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        var course = CourseOf(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", string.Empty);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));

        var hold = _validator.HoldBoth();
        await EmptyCourseAsync(cut, agreement, inCode: forgotten, settle: false);

        await TurnAsync(cut);
        Assert.True(Engine(cut).IsValidating);
        Assert.False(Engine(cut).IsSubmitting);

        using var cancellation = new CancellationTokenSource();
        var submit = cut.InvokeAsync(() => Engine(cut).ValidateForSubmitAsync(cancellation.Token));
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsSubmitting);

        await CancelAsync(cut, cancellation, hold, submit);
        await SettleAsync(cut);

        Assert.False(Engine(cut).HasSubmitted);
        Assert.Empty(MessagesOf(cut, "fee0"));
        Assert.Empty(Engine(cut).GetIssues(FeeOf(agreement)));
        if (forgotten)
        {
            AssertSilent(cut, "course0", course);
        }
        else
        {
            Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        }
    }

    // Property: a change whose field leaves the page while a submit runs is not checked for when
    // that submit is cancelled, whether the field stays away or comes back before the submit
    // ends: no rule runs until the re-check the field's leaving armed. The field that stays away
    // is the control. Mutation that must break it, for the field that comes back: stop dropping
    // a field from what a running submit displaced as the field leaves the page.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_whose_field_left_the_page_is_not_checked_when_a_cancelled_submit_ends(bool fieldReturns)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", string.Empty);

        using var cancellation = new CancellationTokenSource();
        var hold = _validator.HoldLast();
        var submit = cut.InvokeAsync(() => Engine(cut).ValidateForSubmitAsync(cancellation.Token));
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsSubmitting);

        await EditAsync(cut, "course0", string.Empty, settle: false);
        await TurnAsync(cut);
        await cut.InvokeAsync(() => cut.Instance.ShowCourse(false));
        await TurnAsync(cut);
        if (fieldReturns)
        {
            await cut.InvokeAsync(() => cut.Instance.ShowCourse(true));
            await TurnAsync(cut);
        }

        var before = _validator.ReferenceRuns;
        await CancelAsync(cut, cancellation, hold, submit);
        await SettleAsync(cut);

        Assert.Equal(0, _validator.ReferenceRuns - before);
        Assert.False(Engine(cut).GetFieldState(CourseOf(agreement)).IsValidating);

        await RecheckAsync(cut);
        Assert.Equal(1, _validator.ReferenceRuns - before);
    }

    // Property: with no forget anywhere, a change whose own check is still running when a submit
    // begins over it is checked again when that submit is cancelled, unless its field is off the
    // page by then. The person empties a value and its check waits in an async rule; a submit
    // begins and is cancelled. Where the field's input stayed, or left the page and returned
    // before the submit began, one check runs as the submit ends and the message on the field
    // that depended on the emptied value goes. Where the input left and stayed away, no check
    // runs and that message stands. Mutation that must break it, for the field that left and
    // returned: when a submit that ended unanswered gives back the checks it displaced, drop
    // every field that is no longer engaged.
    [Theory]
    [InlineData("stays", 1)]
    [InlineData("leaves and stays away", 0)]
    [InlineData("leaves and returns", 1)]
    public async Task A_change_whose_running_check_a_cancelled_submit_displaced_is_checked_again_unless_its_field_is_off_the_page(string move, int checks)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        await EditAsync(cut, "fee0", string.Empty);
        Assert.Equal([FeeRequired], MessagesOf(cut, "fee0"));

        var hold = _validator.HoldLast();
        await EditAsync(cut, "course0", string.Empty, settle: false);
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsValidating);
        Assert.False(Engine(cut).IsSubmitting);

        if (move != "stays")
        {
            await cut.InvokeAsync(() => cut.Instance.ShowCourse(false));
            await TurnAsync(cut);
        }

        if (move == "leaves and returns")
        {
            await cut.InvokeAsync(() => cut.Instance.ShowCourse(true));
            await TurnAsync(cut);
        }

        using var cancellation = new CancellationTokenSource();
        var submit = cut.InvokeAsync(() => Engine(cut).ValidateForSubmitAsync(cancellation.Token));
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsSubmitting);

        var before = _validator.ReferenceRuns;
        await CancelAsync(cut, cancellation, hold, submit);
        await SettleAsync(cut);

        Assert.Equal(checks, _validator.ReferenceRuns - before);
        string[] feeMessages = checks == 1 ? [] : [FeeRequired];
        Assert.Equal(feeMessages, MessagesOf(cut, "fee0"));
    }

    // Property: a forget that names a field whose input is off the page, made while a submit
    // runs, is not checked for when that submit is cancelled: no rule runs as the submit ends.
    // The same forget of a field on the page is checked for then. Mutation that must break it:
    // give back every field a cancelled submit displaced, whether or not it has left the page.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task A_forget_of_a_field_off_the_page_is_not_checked_when_a_cancelled_submit_ends(bool onPage, int checks)
    {
        _validator = new AgreementValidator(heldRules: true);
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        var course = CourseOf(agreement);
        await EditAsync(cut, "course0", "c1");
        if (!onPage)
        {
            await ShowCourseAsync(cut, show: false);
            await RecheckAsync(cut);
        }

        using var cancellation = new CancellationTokenSource();
        var hold = _validator.HoldLast();
        var submit = cut.InvokeAsync(() => Engine(cut).ValidateForSubmitAsync(cancellation.Token));
        await TurnAsync(cut);
        Assert.True(Engine(cut).IsSubmitting);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);

        var before = _validator.ReferenceRuns;
        await CancelAsync(cut, cancellation, hold, submit);
        await SettleAsync(cut);

        Assert.Equal(checks, _validator.ReferenceRuns - before);
        AssertNothingSaidOf(cut, course);
    }

    // Property: an input that holds its change for a blur drops that report when its field is
    // forgotten, so the blur that follows says nothing of a value the page has already replaced:
    // the field stays silent, neither touched nor modified. A change committed after the call is
    // held and delivered as ever. Two controls hold with or without the drop: a blur with nothing
    // committed, and a change whose blur came before the call. Mutation that must break it: do
    // not tell the field's inputs that it was forgotten, so the blur reports the earlier change.
    [Theory]
    [InlineData("a change, then the call, then the blur")]
    [InlineData("the call, then a blur with nothing committed")]
    [InlineData("a change and its blur, then the call, then a blur")]
    public async Task A_forget_drops_the_change_an_input_holds_for_a_blur(string order)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, courseUpdateOn: InputUpdateMode.OnBlur);
        var engine = Engine(cut);
        var course = CourseOf(agreement);

        if (order != "the call, then a blur with nothing committed")
        {
            await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Change("c1"));
            await SettleAsync(cut);
            Assert.Equal("c1", agreement.Students[0].Course);
            Assert.False(engine.GetFieldState(course).IsTouched);
        }

        if (order == "a change and its blur, then the call, then a blur")
        {
            await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Blur());
            await SettleAsync(cut);
            Assert.True(engine.GetFieldState(course).IsTouched);
        }

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Blur());
        await SettleAsync(cut);

        AssertSilent(cut, "course0", course);
        Assert.False(engine.GetFieldState(course).IsTouched);
        Assert.False(engine.GetFieldState(course).IsModified);

        // A change made after the call is the person's own, and its blur reports it.
        await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Change(string.Empty));
        await SettleAsync(cut);
        AssertSilent(cut, "course0", course);
        await cut.InvokeAsync(() => cut.Find("div[data-entry=course0] input").Blur());
        await SettleAsync(cut);

        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
        Assert.True(engine.GetFieldState(course).IsTouched);
    }

    // Property: a field whose input waits for Submit is forgotten like any other. After a
    // blocked submit showed its message, the message goes; before any submit, where the wait was
    // keeping it back, nothing shows once a server reply for another field ends the wait. Either
    // way the next submit shows it. Mutations that must break it: leave the field among the
    // fields a submit showed an error on (after a submit); leave it in the engaged set (before one).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_field_that_waits_for_Submit_is_silent_once_forgotten(bool submitted)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, courseWaitsForSubmit: true);
        var course = CourseOf(agreement);
        await RaiseCourseRequiredAsync(cut, bySubmit: submitted);
        string[] standing = submitted ? [CourseRequired] : [];
        Assert.Equal(standing, MessagesOf(cut, "course0"));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        AssertSilent(cut, "course0", course);
        await RecheckAsync(cut);
        AssertSilent(cut, "course0", course);

        await ApplyAsync(cut, new ValidationIssue(nameof(Agreement.Reference), ReferenceRefused));
        AssertSilent(cut, "course0", course);

        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
    }

    // Property: a field whose input is kept registered is forgotten like any other, on the page
    // or while its input is off it: its standing message goes from every surface in the call,
    // stays away through the re-check and the input's return, and the next submit shows it.
    // Mutations that must break it: leave the field among the fields a submit showed an error on
    // (after a submit); leave it in the engaged set (before one).
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_field_kept_registered_is_silent_once_forgotten(bool submitted, bool offPage)
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement, courseKeptRegistered: true);
        await ShownThenForgottenAsync(cut, agreement, submitted, offPage);
    }

    // Property: a field DisclosureOverride answers true for is forgotten like any other, under
    // either live disclosure policy, on the page or while its input is off it: its standing
    // message goes from every surface in the call and the override does not bring it back at the
    // re-check or the input's return; the next submit shows it. Under the default policy a field
    // that leaves the page before any submit has already lost its message, so that case is not
    // listed. Mutations that must break it: leave the field among the fields a submit showed an
    // error on (after a submit); leave it in the engaged set (before one).
    [Theory]
    [InlineData(false, LiveIssueDisclosure.Engaged, false)]
    [InlineData(true, LiveIssueDisclosure.Engaged, false)]
    [InlineData(true, LiveIssueDisclosure.Engaged, true)]
    [InlineData(false, LiveIssueDisclosure.EngagedAndVisible, false)]
    [InlineData(true, LiveIssueDisclosure.EngagedAndVisible, false)]
    [InlineData(false, LiveIssueDisclosure.EngagedAndVisible, true)]
    [InlineData(true, LiveIssueDisclosure.EngagedAndVisible, true)]
    public async Task A_field_the_disclosure_override_speaks_for_is_silent_once_forgotten(
        bool submitted, LiveIssueDisclosure policy, bool offPage)
    {
        var agreement = new Agreement();
        var options = new FormidableOptions
        {
            LiveDisclosure = policy,
            DisclosureOverride = issue => issue.Path.EndsWith("Course", StringComparison.Ordinal) ? true : null,
        };
        var cut = await RenderSettledAsync(agreement, options);
        await ShownThenForgottenAsync(cut, agreement, submitted, offPage);
    }

    // Property: a reply applied with no mark after a forget lands as any unmarked reply does:
    // its message shows on the forgotten field, beside the form's own message for the value the
    // field holds, while a reply marked before the call is dropped. Mutation that must break it:
    // have an apply skip an issue whose field is neither touched nor engaged.
    [Fact]
    public async Task An_unmarked_reply_applied_after_Forget_lands()
    {
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var engine = Engine(cut);
        var course = CourseOf(agreement);
        var mark = engine.MarkServerRequest();
        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        var reply = new ValidationIssue(CoursePath, CourseRefused);

        Assert.False(await cut.InvokeAsync(() => engine.ApplyServerIssues([reply], mark)));
        AssertSilent(cut, "course0", course);

        await ApplyAsync(cut, reply);
        Assert.Equal([CourseRequired, CourseRefused], MessagesOf(cut, "course0"));
        Assert.True(engine.HasSubmitted);
    }

#if NET11_0_OR_GREATER
    // Property: what another validator holds for a forgotten field is not the engine's to
    // clear. A message in another store stays in the edit context and never reaches the engine's
    // own surfaces; a check Blazor is running for the field keeps running, keeps the field
    // marked as checking until it ends, and is not started again, because the call announces no
    // field change. Mutation that must break it: have the call announce each field through
    // EditContext.NotifyFieldChanged, which starts Blazor's check again.
    [Fact]
    public async Task Another_validators_message_on_the_field_stays()
    {
        const string othersMessage = "Another validator says no";
        var agreement = new Agreement();
        var cut = await RenderSettledAsync(agreement);
        await EditAsync(cut, "course0", "c1");
        var engine = Engine(cut);
        var editContext = engine.EditContext;
        var course = CourseOf(agreement);
        var others = new ValidationMessageStore(editContext);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var othersRuns = 0;
        var fieldChanges = 0;

        await cut.InvokeAsync(() =>
        {
            others.Add(course, othersMessage);
            editContext.RegisterAsyncFieldValidator(course, async cancellationToken =>
            {
                othersRuns++;
                await gate.Task.WaitAsync(cancellationToken);
            });
            editContext.OnFieldChanged += (_, _) => fieldChanges++;
            editContext.OnValidationStateChanged += (_, _) =>
            {
                if (!editContext.IsValidationPending(course))
                {
                    ended.TrySetResult();
                }
            };
            editContext.NotifyValidationStateChanged();
        });
        await TurnAsync(cut);
        Assert.True(editContext.IsValidationPending(course));
        Assert.Equal(1, othersRuns);

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, settle: false, course);
        await TurnAsync(cut);

        Assert.Equal([othersMessage], editContext.GetValidationMessages(course));
        Assert.True(editContext.IsValidationPending(course));
        Assert.Contains("formidable-pending", ClassesOf(cut, "course0"));
        Assert.Empty(MessagesOf(cut, "course0"));
        Assert.Empty(engine.GetIssues(course));
        Assert.Empty(SummaryOf(cut));
        Assert.Equal(1, othersRuns);
        Assert.Equal(0, fieldChanges);
        Assert.False(engine.GetFieldState(course).IsTouched);
        Assert.False(engine.GetFieldState(course).IsModified);

        gate.SetResult();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await TurnAsync(cut);

        Assert.False(editContext.IsValidationPending(course));
        Assert.Equal([othersMessage], editContext.GetValidationMessages(course));
        Assert.Empty(ClassesOf(cut, "course0"));
        Assert.Empty(MessagesOf(cut, "course0"));
        Assert.Equal(1, othersRuns);
    }
#endif

    /// <summary>Puts Course's required message up, takes its input off the page when asked, forgets the field with the message standing, and checks that nothing speaks for it until the next submit.</summary>
    private async Task ShownThenForgottenAsync(IRenderedComponent<ForgetHost> cut, Agreement agreement, bool submitted, bool offPage)
    {
        var course = CourseOf(agreement);
        await RaiseCourseRequiredAsync(cut, bySubmit: submitted);
        if (offPage)
        {
            await ShowCourseAsync(cut, show: false);
            await RecheckAsync(cut);
        }

        Assert.Equal([CourseRequired], Engine(cut).GetIssues(course).Select(issue => issue.Message));

        await ForgetAsync(cut, () => agreement.Students[0].Course = null, course);
        AssertNothingSaidOf(cut, course);
        await RecheckAsync(cut);
        AssertNothingSaidOf(cut, course);

        if (offPage)
        {
            await ShowCourseAsync(cut, show: true);
            await RecheckAsync(cut);
        }

        AssertSilent(cut, "course0", course);

        Assert.False((await SubmitAsync(cut)).CanProceed);
        Assert.Equal([CourseRequired], MessagesOf(cut, "course0"));
    }

    private static IFormidableEngine Engine(IRenderedComponent<ForgetHost> cut) =>
        cut.FindComponent<FormidableForm<Agreement>>().Instance.Engine!;

    private static FieldIdentifier CourseOf(Agreement agreement) => new(agreement.Students[0], nameof(Student.Course));

    private static FieldIdentifier FeeOf(Agreement agreement) => new(agreement.Students[0], nameof(Student.Fee));

    private static string[] MessagesOf(IRenderedComponent<ForgetHost> cut, string entry) =>
        [.. cut.FindAll($"div[data-entry={entry}] li").Select(li => li.TextContent.Trim())];

    private static string[] ClassesOf(IRenderedComponent<ForgetHost> cut, string entry) =>
        [.. cut.Find($"div[data-entry={entry}] input").ClassList];

    private static string[] SummaryOf(IRenderedComponent<ForgetHost> cut) =>
        [.. cut.FindAll("li.formidable-summary__item").Select(li => li.TextContent.Trim())];

    /// <summary>Nothing speaks for the field: no kit message, no issue from the engine, no entry in the edit context or the summary, and no state class on its input.</summary>
    private static void AssertSilent(IRenderedComponent<ForgetHost> cut, string entry, FieldIdentifier field)
    {
        Assert.Empty(MessagesOf(cut, entry));
        AssertNothingSaidOf(cut, field);
        Assert.Empty(ClassesOf(cut, entry));
    }

    /// <summary>What <see cref="AssertSilent"/> asks of a field whose input may be off the page: no issue from the engine, and no entry in the edit context or the summary.</summary>
    private static void AssertNothingSaidOf(IRenderedComponent<ForgetHost> cut, FieldIdentifier field)
    {
        var engine = Engine(cut);
        Assert.Empty(engine.GetIssues(field));
        Assert.Empty(engine.EditContext.GetValidationMessages(field));
        Assert.DoesNotContain(engine.GetVisibleIssues(), visible => visible.Field.Equals(field));
        Assert.DoesNotContain(SummaryOf(cut), text => text.Contains(field.FieldName, StringComparison.Ordinal));
    }

    private static FormidableForm<Agreement> Form(IRenderedComponent<ForgetHost> cut) =>
        cut.FindComponent<FormidableForm<Agreement>>().Instance;

    /// <summary>The messages the form shows for itself, where the sentence about information not on display goes.</summary>
    private static string[] FormLevelOf(IRenderedComponent<ForgetHost> cut) =>
        [.. Engine(cut).GetIssues(new FieldIdentifier(cut.Instance.Agreement, string.Empty)).Select(issue => issue.Message)];

    private static async Task<SubmitOutcome> SubmitAsync(IRenderedComponent<ForgetHost> cut)
    {
        var outcome = await cut.InvokeAsync(() => Form(cut).SubmitAsync());
        await SettleAsync(cut);
        return outcome;
    }

    private static async Task ApplyAsync(IRenderedComponent<ForgetHost> cut, params ValidationIssue[] reply)
    {
        await cut.InvokeAsync(() => Engine(cut).ApplyServerIssues(reply));
        await SettleAsync(cut);
    }

    private static async Task ShowCourseAsync(IRenderedComponent<ForgetHost> cut, bool show)
    {
        await cut.InvokeAsync(() => cut.Instance.ShowCourse(show));
        await SettleAsync(cut);
    }

    /// <summary>Puts "Course required" up for an empty Course: by a blocked submit, or by a commit the person then empties by hand.</summary>
    private static async Task RaiseCourseRequiredAsync(IRenderedComponent<ForgetHost> cut, bool bySubmit)
    {
        if (bySubmit)
        {
            Assert.False((await SubmitAsync(cut)).CanProceed);
        }
        else
        {
            await EditAsync(cut, "course0", "c1");
            await EditAsync(cut, "course0", string.Empty);
        }
    }

    private static async Task SettleAsync(IRenderedComponent<ForgetHost> cut)
    {
        cut.WaitForState(() => !Engine(cut).IsValidating);
        await TurnAsync(cut);
    }

    private static async Task TurnAsync(IRenderedComponent<ForgetHost> cut)
    {
        await cut.InvokeAsync(() => { });
        await cut.InvokeAsync(() => { });
    }

    private static async Task EditAsync(IRenderedComponent<ForgetHost> cut, string entry, string value, bool settle = true)
    {
        await cut.InvokeAsync(() => cut.Find($"div[data-entry={entry}] input").Change(value));
        if (settle)
        {
            await SettleAsync(cut);
        }
    }

    /// <summary>The app changes values in code, forgets the named fields in the same turn and renders again, with no person's edit beside it.</summary>
    private static Task ForgetAsync(IRenderedComponent<ForgetHost> cut, Action change, params FieldIdentifier[] fields) =>
        ForgetAsync(cut, change, settle: true, fields);

    private static async Task ForgetAsync(IRenderedComponent<ForgetHost> cut, Action change, bool settle, params FieldIdentifier[] fields)
    {
        await cut.InvokeAsync(() =>
        {
            change();
            Engine(cut).Forget(fields);
            cut.Instance.Refresh();
        });
        if (settle)
        {
            await SettleAsync(cut);
        }
    }

    /// <summary>Empties Course: the app in code, forgetting the field in the same turn, or the person by hand.</summary>
    private static Task EmptyCourseAsync(IRenderedComponent<ForgetHost> cut, Agreement agreement, bool inCode, bool settle = true) =>
        inCode
            ? ForgetAsync(cut, () => agreement.Students[0].Course = null, settle, CourseOf(agreement))
            : EditAsync(cut, "course0", string.Empty, settle);

    /// <summary>Runs <paramref name="act"/> with a <c>StateChanged</c> handler that takes <paramref name="read"/> at each publish, and returns the readings in order.</summary>
    private static async Task<List<T>> AtEachPublishAsync<T>(
        IFormidableEngine engine,
        Func<FormidableStateChangedEventArgs, T> read,
        Func<Task> act)
    {
        var readings = new List<T>();
        void Record(object? sender, FormidableStateChangedEventArgs e) => readings.Add(read(e));

        engine.StateChanged += Record;
        try
        {
            await act();
        }
        finally
        {
            engine.StateChanged -= Record;
        }

        return readings;
    }

    private async Task<IRenderedComponent<ForgetHost>> RenderSettledAsync(
        Agreement agreement,
        FormidableOptions? options = null,
        Action<Student, IFormidableEngine>? onPersonPicked = null,
        bool courseWaitsForSubmit = false,
        bool courseKeptRegistered = false,
        bool courseOffPage = false,
        Action<Student, IFormidableEngine>? onCourseChanged = null,
        InputUpdateMode courseUpdateOn = InputUpdateMode.OnChange)
    {
        var cut = Render<ForgetHost>(p => p
            .Add(x => x.Agreement, agreement)
            .Add(x => x.Options, options ?? new FormidableOptions())
            .Add(x => x.OnPersonPicked, onPersonPicked)
            .Add(x => x.CourseWaitsForSubmit, courseWaitsForSubmit)
            .Add(x => x.CourseKeptRegistered, courseKeptRegistered)
            .Add(x => x.CourseStartsOffPage, courseOffPage)
            .Add(x => x.OnCourseChanged, onCourseChanged)
            .Add(x => x.CourseUpdateOn, courseUpdateOn));

        // The re-check the first render arms runs before the test's own steps.
        await RecheckAsync(cut);
        return cut;
    }

    /// <summary>Lets the whole-form re-check that waits for <see cref="FormidableOptions.RefreshDebounce"/> run and land.</summary>
    private async Task RecheckAsync(IRenderedComponent<ForgetHost> cut)
    {
        await AdvanceAsync(cut, PastRefresh);
        await SettleAsync(cut);
    }

    private async Task AdvanceAsync(IRenderedComponent<ForgetHost> cut, TimeSpan by)
    {
        await cut.InvokeAsync(() => _clock.Advance(by));
        await TurnAsync(cut);
    }

    /// <summary>Lets an open live window close and its check land; with no window set it only waits for a running check.</summary>
    private async Task CloseWindowAsync(IRenderedComponent<ForgetHost> cut)
    {
        await PassWindowAsync(cut);
        await SettleAsync(cut);
    }

    /// <summary>Moves the clock past the live window where one is set, without waiting for the check it starts, which a held rule may keep running.</summary>
    private async Task PassWindowAsync(IRenderedComponent<ForgetHost> cut)
    {
        if (cut.Instance.Options.LiveDebounce is not null)
        {
            await AdvanceAsync(cut, Window + TimeSpan.FromMilliseconds(1));
        }
    }

    /// <summary>Cancels a submit or load that waits in a held rule, lets the rule go, and expects the cancellation to come out of the call.</summary>
    private async Task CancelAsync(IRenderedComponent<ForgetHost> cut, CancellationTokenSource cancellation, TaskCompletionSource hold, Task running)
    {
        await cut.InvokeAsync(() => cancellation.Cancel());
        _validator.Release(hold);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    public sealed class Agreement
    {
        public string? Reference { get; set; } = "r1";

        public List<Student> Students { get; set; } = [new Student()];
    }

    public sealed class Student
    {
        public string? Person { get; set; } = "p1";

        public string? Course { get; set; }

        public string? Fee { get; set; } = "f0";
    }

    /// <summary>
    /// Reference, Person and Course are required, and Fee is required only while Course holds a
    /// value. The Reference rule counts its runs, one per check. With <c>heldRules</c> on, Person
    /// and Course each carry an async rule that counts its starts and waits while the test holds
    /// it; Course's fails for the value "bad", which it reads before it waits. A last async rule,
    /// on Fee, always passes and can hold a check that has already read every value. With
    /// <c>courseAdvice</c> on, an empty Course also earns a warning.
    /// </summary>
    public sealed class AgreementValidator : AbstractValidator<Agreement>
    {
        private int _referenceRuns;
        private int _personRuns;
        private int _courseRuns;
        private volatile Task _personHold = Task.CompletedTask;
        private volatile Task _courseHold = Task.CompletedTask;
        private volatile Task _lastHold = Task.CompletedTask;

        public AgreementValidator(bool heldRules, bool courseAdvice = false)
        {
            RuleFor(m => m.Reference)
                .Must(reference =>
                {
                    Interlocked.Increment(ref _referenceRuns);
                    return !string.IsNullOrEmpty(reference);
                })
                .WithMessage("Reference required");
            RuleForEach(m => m.Students).ChildRules(student =>
            {
                if (heldRules)
                {
                    student.RuleFor(x => x.Person).MustAsync(async (_, _) =>
                    {
                        Interlocked.Increment(ref _personRuns);
                        await _personHold;
                        return true;
                    });
                    student.RuleFor(x => x.Course).MustAsync(async (value, _) =>
                    {
                        Interlocked.Increment(ref _courseRuns);
                        await _courseHold;
                        return value != "bad";
                    }).WithMessage(CourseBad);
                }

                student.RuleFor(x => x.Person).NotEmpty().WithMessage("Person required");
                student.RuleFor(x => x.Course).NotEmpty().WithMessage(CourseRequired);
                if (courseAdvice)
                {
                    student.RuleFor(x => x.Course)
                        .Must(course => !string.IsNullOrEmpty(course))
                        .WithSeverity(Severity.Warning)
                        .WithMessage(CourseAdvised);
                }

                student.RuleFor(x => x.Fee).NotEmpty().When(x => !string.IsNullOrEmpty(x.Course)).WithMessage(FeeRequired);
                if (heldRules)
                {
                    student.RuleFor(x => x.Fee).MustAsync(async (_, _) =>
                    {
                        await _lastHold;
                        return true;
                    });
                }
            });
        }

        /// <summary>How many times the Reference rule has run: once per check that runs the rules.</summary>
        public int ReferenceRuns => Volatile.Read(ref _referenceRuns);

        /// <summary>How many times Person's async rule has started.</summary>
        public int PersonRuns => Volatile.Read(ref _personRuns);

        /// <summary>How many times Course's async rule has started.</summary>
        public int CourseRuns => Volatile.Read(ref _courseRuns);

        /// <summary>Makes Course's async rule wait from its next start.</summary>
        public TaskCompletionSource HoldCourse()
        {
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _courseHold = hold.Task;
            return hold;
        }

        /// <summary>Makes both async rules wait from their next start.</summary>
        public TaskCompletionSource HoldBoth()
        {
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _personHold = hold.Task;
            _courseHold = hold.Task;
            return hold;
        }

        /// <summary>Makes a check wait in its last rule, once every other rule has read its value.</summary>
        public TaskCompletionSource HoldLast()
        {
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _lastHold = hold.Task;
            return hold;
        }

        /// <summary>Lets every waiting run answer, and every later run answer at once.</summary>
        public void Release(TaskCompletionSource hold)
        {
            _personHold = Task.CompletedTask;
            _courseHold = Task.CompletedTask;
            _lastHold = Task.CompletedTask;
            hold.SetResult();
        }

        /// <summary>Makes every run waiting on <paramref name="hold"/> throw <paramref name="exception"/>, and lets every later run answer at once.</summary>
        public void Fail(TaskCompletionSource hold, Exception exception)
        {
            _personHold = Task.CompletedTask;
            _courseHold = Task.CompletedTask;
            _lastHold = Task.CompletedTask;
            hold.SetException(exception);
        }

        /// <summary>Lets the check waiting on <paramref name="hold"/> answer and makes the next check wait in Person's rule in its turn, returning once that rule has started again.</summary>
        public async Task<TaskCompletionSource> ReleaseIntoNextHoldAsync(TaskCompletionSource hold)
        {
            var startsBefore = PersonRuns;
            var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _personHold = next.Task;
            _courseHold = Task.CompletedTask;
            hold.SetResult();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (PersonRuns == startsBefore)
            {
                Assert.True(DateTime.UtcNow < deadline, "The next check never started.");
                await Task.Delay(5);
            }

            return next;
        }
    }

    /// <summary>A form with a summary and four kit inputs, each beside its message: Reference, and one student's Person, Course and Fee.</summary>
    public sealed class ForgetHost : ComponentBase
    {
        [Parameter]
        public Agreement Agreement { get; set; } = default!;

        [Parameter]
        public FormidableOptions Options { get; set; } = default!;

        /// <summary>Runs inside Person's change callback, after the value is assigned and before the input announces the change.</summary>
        [Parameter]
        public Action<Student, IFormidableEngine>? OnPersonPicked { get; set; }

        /// <summary>Runs inside Course's own change callback, after the value is assigned and before the input announces the change.</summary>
        [Parameter]
        public Action<Student, IFormidableEngine>? OnCourseChanged { get; set; }

        /// <summary>Which event Course's input commits on, and whether it holds its report for a blur.</summary>
        [Parameter]
        public InputUpdateMode CourseUpdateOn { get; set; } = InputUpdateMode.OnChange;

        [Parameter]
        public bool CourseWaitsForSubmit { get; set; }

        [Parameter]
        public bool CourseKeptRegistered { get; set; }

        /// <summary>Whether the first render leaves Course's input and message out, until <see cref="ShowCourse"/> brings them in.</summary>
        [Parameter]
        public bool CourseStartsOffPage { get; set; }

        private bool? _courseOnPage;

        public void Refresh() => StateHasChanged();

        public void ShowCourse(bool show)
        {
            _courseOnPage = show;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<FormidableForm<Agreement>>(0);
            builder.AddComponentParameter(1, nameof(FormidableForm<Agreement>.Model), Agreement);
            builder.AddComponentParameter(2, nameof(FormidableForm<Agreement>.Options), Options);
            builder.AddComponentParameter(3, nameof(FormidableForm<Agreement>.ChildContent), (RenderFragment<FormidableFormContext>)(context => inner => Content(inner, context)));
            builder.CloseComponent();
        }

        private void Content(RenderTreeBuilder builder, FormidableFormContext context)
        {
            builder.OpenComponent<FormidableSummary>(0);
            builder.CloseComponent();

            AddEntry(builder, 1, "reference", () => Agreement.Reference, value => Agreement.Reference = value);

            var student = Agreement.Students[0];
            builder.OpenElement(2, "section");
            builder.SetKey(student);
            AddEntry(
                builder,
                3,
                "person0",
                () => student.Person,
                value =>
                {
                    student.Person = value;
                    OnPersonPicked?.Invoke(student, context.Engine);
                });
            if (_courseOnPage ?? !CourseStartsOffPage)
            {
                AddEntry(
                    builder,
                    4,
                    "course0",
                    () => student.Course,
                    value =>
                    {
                        student.Course = value;
                        OnCourseChanged?.Invoke(student, context.Engine);
                    },
                    CourseWaitsForSubmit,
                    CourseKeptRegistered,
                    CourseUpdateOn);
            }

            AddEntry(builder, 5, "fee0", () => student.Fee, value => student.Fee = value);
            builder.CloseElement();
        }

        private void AddEntry(
            RenderTreeBuilder builder,
            int region,
            string entry,
            Expression<Func<string?>> field,
            Action<string?> assign,
            bool waitForSubmit = false,
            bool keepRegistered = false,
            InputUpdateMode updateOn = InputUpdateMode.OnChange)
        {
            builder.OpenRegion(region);
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "data-entry", entry);
            builder.OpenComponent<FormidableInputText>(2);
            builder.AddComponentParameter(3, "For", field);
            builder.AddComponentParameter(4, "Value", field.Compile()());
            builder.AddComponentParameter(5, "ValueChanged", EventCallback.Factory.Create(this, assign));
            builder.AddComponentParameter(6, "WaitForSubmit", waitForSubmit);
            builder.AddComponentParameter(7, "KeepRegistered", keepRegistered);
            builder.AddComponentParameter(8, "UpdateOn", updateOn);
            builder.CloseComponent();
            builder.OpenComponent<FormidableFieldMessage<string?>>(9);
            builder.AddComponentParameter(10, "For", field);
            builder.CloseComponent();
            builder.CloseElement();
            builder.CloseRegion();
        }
    }
}
