using FluentValidation;
using Formidable.Blazor.Tests.Fixtures;
using Formidable.Introspection;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Time.Testing;

namespace Formidable.Blazor.Tests;

/// <summary>
/// The edges of <see cref="IFormidableEngine.Forget"/> as a member: an engine written before it
/// existed, the forms a call takes, a call that names no field, and a call on a disposed engine.
/// What the call does to a form is in <see cref="FormidableEngineForgetTests"/>.
/// </summary>
public class ForgetSurfaceTests
{
    // Property: the member has a default body, so an IFormidableEngine written without it still
    // compiles, and calling it through the interface does nothing. The engine written without it
    // is the fixture RequiredMembersOnlyEngine. Mutation that must break it: remove the default
    // body from the interface member, which stops that fixture, and so the test project,
    // compiling.
    [Fact]
    public void A_double_that_does_not_implement_Forget_compiles_and_the_call_does_nothing()
    {
        var order = new EngineOrder { Description = "x" };
        using var real = CreateEngine(order);
        var description = new FieldIdentifier(order, nameof(EngineOrder.Description));
        real.EditContext.NotifyFieldChanged(description);
        Assert.True(real.GetFieldState(description).IsTouched);
        var raised = 0;
        real.StateChanged += (_, _) => raised++;

        IFormidableEngine withoutForget = new RequiredMembersOnlyEngine(real);
        withoutForget.Forget(description);
        withoutForget.Forget(description, description);
        withoutForget.Forget(new List<FieldIdentifier> { description }.ToArray());

        Assert.Equal(0, raised);
        Assert.True(real.GetFieldState(description).IsTouched);
        Assert.True(real.EditContext.IsModified(description));
    }

    // Property: the call takes its fields in three forms, and each is one edit that forgets every
    // field it names: one field as the argument, two fields as two arguments, and an array built
    // at run time (here from a list, with one field in it twice). Each call checks the form once
    // and leaves a mark taken before it no longer current. Mutations that must break it: forget
    // only the first field of the array, which leaves the name touched after the second and third
    // calls; run the edit once for each element of the array, which checks more than once a call.
    [Fact]
    public void One_field_two_fields_and_an_array_built_at_run_time_each_forget_what_they_name()
    {
        var order = new EngineOrder { Description = "x", Customer = new EngineCustomer { Name = "n" } };
        var validator = new RuleRunCountingValidator();
        using var engine = CreateEngine(order, validator);
        var description = new FieldIdentifier(order, nameof(EngineOrder.Description));
        var name = new FieldIdentifier(order.Customer, nameof(EngineCustomer.Name));

        void Touch()
        {
            engine.EditContext.NotifyFieldChanged(description);
            engine.EditContext.NotifyFieldChanged(name);
            Assert.True(engine.GetFieldState(description).IsTouched);
            Assert.True(engine.GetFieldState(name).IsTouched);
        }

        void AssertOneEdit(Action forget, bool nameForgotten)
        {
            Touch();
            var mark = engine.MarkServerRequest();
            var runs = validator.SubmitRuleRuns;

            forget();

            Assert.Equal(runs + 1, validator.SubmitRuleRuns);
            Assert.False(engine.IsCurrent(mark));
            Assert.False(engine.GetFieldState(description).IsTouched);
            Assert.False(engine.EditContext.IsModified(description));
            Assert.Equal(!nameForgotten, engine.GetFieldState(name).IsTouched);
            Assert.Equal(!nameForgotten, engine.EditContext.IsModified(name));
        }

        AssertOneEdit(() => engine.Forget(description), nameForgotten: false);
        AssertOneEdit(() => engine.Forget(description, name), nameForgotten: true);

        var held = new List<FieldIdentifier> { description, name, description };
        FieldIdentifier[] builtAtRunTime = held.ToArray();
        AssertOneEdit(() => engine.Forget(builtAtRunTime), nameForgotten: true);

        IFormidableEngine asInterface = engine;
        AssertOneEdit(() => asInterface.Forget(description), nameForgotten: false);
        AssertOneEdit(() => asInterface.Forget(description, name), nameForgotten: true);
        AssertOneEdit(() => asInterface.Forget(builtAtRunTime), nameForgotten: true);
    }

    // Property: a call that names no field is no edit: nothing is published, no rule runs,
    // and a mark taken before it is still current. Mutation that must break it: remove the return
    // for a call with no fields, so the edit stamp moves and a check starts.
    [Fact]
    public void Forget_with_no_fields_changes_nothing()
    {
        var order = new EngineOrder { Description = "x" };
        var validator = new RuleRunCountingValidator();
        using var engine = CreateEngine(order, validator);
        var description = new FieldIdentifier(order, nameof(EngineOrder.Description));
        engine.EditContext.NotifyFieldChanged(description);
        var mark = engine.MarkServerRequest();
        var runs = validator.SubmitRuleRuns;
        var raised = 0;
        engine.StateChanged += (_, _) => raised++;

        IFormidableEngine asInterface = engine;
        asInterface.Forget();
        asInterface.Forget(new List<FieldIdentifier>().ToArray());

        Assert.Equal(0, raised);
        Assert.Equal(runs, validator.SubmitRuleRuns);
        Assert.True(engine.IsCurrent(mark));
        Assert.True(engine.GetFieldState(description).IsTouched);
    }

    // Property: a disposed engine ignores the call: nothing throws, and the edit context the
    // page still holds keeps its modified flag. The flag is the pin: the check a disposed engine
    // refuses does not raise ValidationFaulted, so a count of that event reads zero with the
    // guard or without it. Mutation that must break it: remove the disposed test at the top of
    // the call.
    [Fact]
    public void Forget_on_a_disposed_engine_does_nothing()
    {
        var order = new EngineOrder { Description = "x" };
        var engine = CreateEngine(order);
        var description = new FieldIdentifier(order, nameof(EngineOrder.Description));
        engine.EditContext.NotifyFieldChanged(description);
        Assert.True(engine.EditContext.IsModified(description));

        engine.Dispose();
        ((IFormidableEngine)engine).Forget(description);

        Assert.True(engine.EditContext.IsModified(description));
    }

    // Property: a null in place of the fields is the caller's mistake and is named as one, on a
    // live engine and on a disposed one alike. Mutation that must break it: remove the null test
    // at the top of the call, so a disposed engine swallows the mistake.
    [Fact]
    public void Forget_with_null_in_place_of_the_fields_throws()
    {
        var order = new EngineOrder { Description = "x" };
        var engine = CreateEngine(order);

        Assert.Throws<ArgumentNullException>("fields", () => engine.Forget(null!));
        engine.Dispose();
        Assert.Throws<ArgumentNullException>("fields", () => engine.Forget(null!));
    }

    private static FormidableEngine<EngineOrder> CreateEngine(EngineOrder order, IValidator<EngineOrder>? validator = null) =>
        new(order, new EditContext(order),
            new FluentValidationModelValidator<EngineOrder>(validator ?? new RuleRunCountingValidator()),
            new ReflectionModelIntrospector(),
            new FormidableOptions(),
            new FakeTimeProvider());
}
