using Formidable.Blazor.Tests.Fixtures;
using Microsoft.AspNetCore.Components.Forms;

namespace Formidable.Blazor.Tests;

public class FieldRegistryTests
{
    private readonly FieldRegistry _registry = new();
    private readonly EngineOrder _order = new();

    private FieldIdentifier Field(string name) => new(_order, name);

    [Fact]
    public void Unregistered_field_is_not_registered()
    {
        Assert.False(_registry.IsRegistered(Field("Description")));
    }

    [Fact]
    public void Registration_holds_until_disposed()
    {
        var registration = _registry.Register(Field("Description"));

        Assert.True(_registry.IsRegistered(Field("Description")));

        registration.Dispose();

        Assert.False(_registry.IsRegistered(Field("Description")));
    }

    [Fact]
    public void Duplicate_registrations_are_ref_counted()
    {
        var first = _registry.Register(Field("Description"));
        var second = _registry.Register(Field("Description"));

        first.Dispose();
        Assert.True(_registry.IsRegistered(Field("Description")));

        second.Dispose();
        Assert.False(_registry.IsRegistered(Field("Description")));
    }

    [Fact]
    public void Keep_registered_field_stays_registered_after_dispose()
    {
        var registration = _registry.Register(Field("Description"), keepRegistered: true);

        registration.Dispose();

        Assert.True(_registry.IsRegistered(Field("Description")));
    }

    [Fact]
    public void Identity_is_instance_keyed()
    {
        var itemA = new EngineItem();
        var itemB = new EngineItem();
        _registry.Register(new FieldIdentifier(itemA, "Sku"));

        Assert.True(_registry.IsRegistered(new FieldIdentifier(itemA, "Sku")));
        Assert.False(_registry.IsRegistered(new FieldIdentifier(itemB, "Sku")));
    }

    [Fact]
    public void Double_dispose_is_idempotent()
    {
        var registration = _registry.Register(Field("Description"));

        registration.Dispose();
        registration.Dispose();

        Assert.False(_registry.IsRegistered(Field("Description")));
    }

    [Fact]
    public void Later_non_kept_disposal_reverses_an_earlier_keep()
    {
        _registry.Register(Field("Description"), keepRegistered: true).Dispose();
        Assert.True(_registry.IsRegistered(Field("Description")));

        var second = _registry.Register(Field("Description"));
        second.Dispose();

        Assert.False(_registry.IsRegistered(Field("Description")));
    }

    [Fact]
    public void Never_seen_field_has_never_registered()
    {
        Assert.False(_registry.HasEverRegistered(Field("Description")));
    }

    [Fact]
    public void Registered_then_unregistered_field_has_ever_registered()
    {
        var registration = _registry.Register(Field("Description"));
        registration.Dispose();

        Assert.True(_registry.HasEverRegistered(Field("Description")));
    }

    // Property: a registration that asked to hear when its field is forgotten hears of that field
    // alone, once for each time it is named, and only while the registration stands: once its
    // handle is disposed, kept or not, it hears nothing, and a second registration for the same
    // field goes on hearing. Mutations that must break it: tell every field's registrations
    // whichever field is named; leave a disposed registration's callback in place.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_registration_hears_of_its_own_field_being_forgotten_until_it_is_disposed(bool keepRegistered)
    {
        var first = 0;
        var second = 0;
        var other = 0;
        var registration = _registry.RegisterWithHold(Field("Description"), keepRegistered, holdsLiveMessages: false, () => first++);
        using var beside = _registry.RegisterWithHold(Field("Description"), keepRegistered: false, holdsLiveMessages: false, () => second++);
        using var elsewhere = _registry.RegisterWithHold(Field("Quantity"), keepRegistered: false, holdsLiveMessages: false, () => other++);
        using var silent = _registry.Register(Field("Description"));

        _registry.NoteForgotten(Field("Description"));
        _registry.NoteForgotten(Field("Never rendered"));
        Assert.Equal((1, 1, 0), (first, second, other));

        registration.Dispose();
        _registry.NoteForgotten(Field("Description"));
        Assert.Equal((1, 2, 0), (first, second, other));
    }
}
