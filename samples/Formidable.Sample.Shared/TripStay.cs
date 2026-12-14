using FluentValidation;

namespace Formidable.Sample.Shared;

public class TripStay
{
    public string City { get; set; } = string.Empty;
    public string Suburb { get; set; } = string.Empty;
}

public class TripStayValidator : AbstractValidator<TripStay>
{
    public TripStayValidator()
    {
        RuleFor(s => s.City).NotEmpty().WithMessage("Choose a city");

        // Nothing here ties a suburb to its city: the page keeps the two in step, by emptying
        // Suburb when the city changes. The rule only asks for a suburb.
        RuleFor(s => s.Suburb).NotEmpty().WithMessage("Choose a suburb");
    }
}
