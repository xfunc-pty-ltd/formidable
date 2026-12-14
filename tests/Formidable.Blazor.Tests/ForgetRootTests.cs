using System.Linq.Expressions;
using Bunit;
using FluentValidation;
using Formidable.Blazor.Tests.Fixtures;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Formidable.Blazor.Tests;

/// <summary>
/// <c>Forget</c> as each root offers it: <see cref="FormidableForm{TModel}.Forget"/> and
/// <see cref="FormidableValidator{TModel}.Forget"/> hand the call to the engine, and name a null
/// in place of the fields whatever state the root is in. Every test runs under both roots, with
/// Blazor's own inputs and <c>ValidationMessage</c> on the page. What a root does with the call
/// once it is disposed is in <see cref="RootDisposalTests"/>, and before it has an engine in
/// each root's own tests, beside the root's other calls. What the call does to a form is in
/// <see cref="FormidableEngineForgetTests"/>.
/// </summary>
public class ForgetRootTests : BunitContext
{
    private static readonly TimeSpan PastRefresh = new FormidableOptions().RefreshDebounce + TimeSpan.FromMilliseconds(1);

    private readonly FakeTimeProvider _clock = new();
    private readonly RuleRunCountingValidator _validator = new();

    public ForgetRootTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddFormidableBlazor();
        Services.AddSingleton<IValidator<EngineOrder>>(_validator);
    }

    // Property: a field the person emptied shows its message under Blazor's own
    // ValidationMessage; after the root's Forget names it, that message is gone and the field is
    // neither touched nor modified. Mutation that must break it: the root's Forget returns
    // without calling the engine.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Forget_on_the_root_leaves_a_native_message_empty(bool attached)
    {
        var order = NewOrder();
        var cut = await RenderSettledAsync(order, attached);
        var description = DescriptionOf(order);
        await EditAsync(cut, "description", "x");
        await EditAsync(cut, "description", string.Empty);
        Assert.Equal([RuleRunCountingValidator.SubmitMessage], MessagesOf(cut, "description"));
        Assert.True(Engine(cut).GetFieldState(description).IsTouched);
        Assert.True(Engine(cut).EditContext.IsModified(description));

        await ForgetAsync(cut, description);

        Assert.Empty(MessagesOf(cut, "description"));
        Assert.Empty(Engine(cut).GetIssues(description));
        Assert.Empty(Engine(cut).EditContext.GetValidationMessages(description));
        var state = Engine(cut).GetFieldState(description);
        Assert.False(state.IsTouched);
        Assert.False(state.IsModified);
    }

    // Property: one call on the root is one call on the engine, with every field it was given:
    // each named field is forgotten, the form is checked once, and a mark taken before the call
    // is no longer current. Mutations that must break it: the root hands the engine only the
    // first field, which leaves the second touched; the root calls the engine once for each
    // field, which checks the form twice.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_call_on_the_root_is_one_edit_that_names_every_field(bool attached)
    {
        var order = NewOrder();
        var cut = await RenderSettledAsync(order, attached);
        var description = DescriptionOf(order);
        var name = NameOf(order);
        await EditAsync(cut, "description", "x");
        await EditAsync(cut, "name", "n");
        var runs = _validator.SubmitRuleRuns;
        var stillCurrent = true;

        await cut.InvokeAsync(() =>
        {
            var mark = Engine(cut).MarkServerRequest();
            ForgetOn(cut, description, name);
            stillCurrent = Engine(cut).IsCurrent(mark);
        });
        await SettleAsync(cut);

        Assert.False(stillCurrent);
        Assert.False(Engine(cut).GetFieldState(description).IsTouched);
        Assert.False(Engine(cut).GetFieldState(name).IsTouched);
        Assert.False(Engine(cut).EditContext.IsModified(name));
        Assert.Equal(runs + 1, _validator.SubmitRuleRuns);
    }

    // Property: a null in place of the fields is the caller's mistake and is named as one
    // whatever state the root is in: before it has an engine and once it is disposed. Mutations
    // that must break it: drop the root's null test, so the early call reports a missing engine;
    // make the null test after the disposed test, so the late call reports nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Forget_with_null_in_place_of_the_fields_throws_on_either_root(bool attached)
    {
        Assert.Throws<ArgumentNullException>("fields", () => ForgetOfUnrenderedRoot(attached, disposed: false)(null!));
        Assert.Throws<ArgumentNullException>("fields", () => ForgetOfUnrenderedRoot(attached, disposed: true)(null!));
    }

    private static EngineOrder NewOrder() => new() { Customer = new EngineCustomer() };

    private static FieldIdentifier DescriptionOf(EngineOrder order) => new(order, nameof(EngineOrder.Description));

    private static FieldIdentifier NameOf(EngineOrder order) => new(order.Customer!, nameof(EngineCustomer.Name));

    private static FormidableForm<EngineOrder> Form(IRenderedComponent<RootHost> cut) =>
        cut.FindComponent<FormidableForm<EngineOrder>>().Instance;

    private static FormidableValidator<EngineOrder> Validator(IRenderedComponent<RootHost> cut) =>
        cut.FindComponent<FormidableValidator<EngineOrder>>().Instance;

    private static IFormidableEngine Engine(IRenderedComponent<RootHost> cut) =>
        (cut.Instance.Attached ? Validator(cut).Engine : Form(cut).Engine)!;

    private static string[] MessagesOf(IRenderedComponent<RootHost> cut, string entry) =>
        [.. cut.FindAll($"div[data-entry={entry}] .validation-message:not([hidden])").Select(message => message.TextContent)];

    private static async Task SettleAsync(IRenderedComponent<RootHost> cut)
    {
        cut.WaitForState(() => !Engine(cut).IsValidating);
        await cut.InvokeAsync(() => { });
        await cut.InvokeAsync(() => { });
    }

    private static async Task EditAsync(IRenderedComponent<RootHost> cut, string entry, string value)
    {
        await cut.InvokeAsync(() => cut.Find($"div[data-entry={entry}] input").Change(value));
        await SettleAsync(cut);
    }

    /// <summary>The page forgets the field through its root and renders again, with no person's edit beside it.</summary>
    private static async Task ForgetAsync(IRenderedComponent<RootHost> cut, FieldIdentifier field)
    {
        await cut.InvokeAsync(() =>
        {
            ForgetOn(cut, field);
            cut.Instance.Refresh();
        });
        await SettleAsync(cut);
    }

    /// <summary>Calls <c>Forget</c> on whichever root the page has.</summary>
    private static void ForgetOn(IRenderedComponent<RootHost> cut, params FieldIdentifier[] fields)
    {
        if (cut.Instance.Attached)
        {
            Validator(cut).Forget(fields);
        }
        else
        {
            Form(cut).Forget(fields);
        }
    }

    /// <summary>The <c>Forget</c> of a root that never rendered, so it has no engine; disposed first when asked.</summary>
    private static Action<FieldIdentifier[]> ForgetOfUnrenderedRoot(bool attached, bool disposed)
    {
        if (attached)
        {
            var root = new FormidableValidator<EngineOrder>();
            if (disposed)
            {
                root.Dispose();
            }

            return root.Forget;
        }
        else
        {
            var root = new FormidableForm<EngineOrder>();
            if (disposed)
            {
                root.Dispose();
            }

            return root.Forget;
        }
    }

    private async Task<IRenderedComponent<RootHost>> RenderSettledAsync(EngineOrder order, bool attached)
    {
        var cut = Render<RootHost>(p => p
            .Add(x => x.Model, order)
            .Add(x => x.Attached, attached));

        // The re-check a form's first render arms runs before the test's own steps.
        await cut.InvokeAsync(() => _clock.Advance(PastRefresh));
        await SettleAsync(cut);
        return cut;
    }

    /// <summary>One page under either root: Blazor's own text inputs for Description and the customer's Name, each beside Blazor's own <c>ValidationMessage</c>.</summary>
    public sealed class RootHost : ComponentBase
    {
        [Parameter]
        public EngineOrder Model { get; set; } = default!;

        /// <summary>Whether the page is an <c>EditForm</c> with a <see cref="FormidableValidator{TModel}"/> inside it, where otherwise it is a <see cref="FormidableForm{TModel}"/>.</summary>
        [Parameter]
        public bool Attached { get; set; }

        public void Refresh() => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Attached)
            {
                builder.OpenComponent<EditForm>(0);
                builder.AddComponentParameter(1, nameof(EditForm.Model), Model);
                builder.AddComponentParameter(2, nameof(EditForm.ChildContent), (RenderFragment<EditContext>)(_ => inner =>
                {
                    inner.OpenComponent<FormidableValidator<EngineOrder>>(0);
                    inner.CloseComponent();
                    Content(inner);
                }));
                builder.CloseComponent();
            }
            else
            {
                builder.OpenComponent<FormidableForm<EngineOrder>>(3);
                builder.AddComponentParameter(4, nameof(FormidableForm<EngineOrder>.Model), Model);
                builder.AddComponentParameter(
                    5,
                    nameof(FormidableForm<EngineOrder>.ChildContent),
                    (RenderFragment<FormidableFormContext>)(_ => Content));
                builder.CloseComponent();
            }
        }

        private void Content(RenderTreeBuilder builder)
        {
            AddEntry(builder, 10, "description", () => Model.Description, value => Model.Description = value ?? string.Empty);
            AddEntry(builder, 11, "name", () => Model.Customer!.Name, value => Model.Customer!.Name = value ?? string.Empty);
        }

        private void AddEntry(RenderTreeBuilder builder, int region, string entry, Expression<Func<string>> field, Action<string?> assign)
        {
            builder.OpenRegion(region);
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "data-entry", entry);
            builder.OpenComponent<InputText>(2);
            builder.AddComponentParameter(3, nameof(InputText.Value), field.Compile()());
            builder.AddComponentParameter(4, nameof(InputText.ValueChanged), EventCallback.Factory.Create(this, assign));
            builder.AddComponentParameter(5, nameof(InputText.ValueExpression), field);
            builder.CloseComponent();
            builder.OpenComponent<ValidationMessage<string>>(6);
            builder.AddComponentParameter(7, nameof(ValidationMessage<string>.For), field);
            builder.CloseComponent();
            builder.CloseElement();
            builder.CloseRegion();
        }
    }
}
