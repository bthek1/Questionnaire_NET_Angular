using EndpointStyles.Shared;
using FastEndpoints;
using FluentValidation;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.Repr;

// Route value and JSON body bind onto one request class.
public sealed class UpdateBatteryTypeRequest
{
    public Guid Id { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public List<Guid>? FormTypeIds { get; init; }
}

// FastEndpoints validates with FluentValidation, not DataAnnotations: the [NotBlank, MaxLength(255)]
// attributes of the API become rules here. It finds the validator by its request type.
public sealed class UpdateBatteryTypeValidator : Validator<UpdateBatteryTypeRequest>
{
    public UpdateBatteryTypeValidator()
    {
        RuleFor(x => x.Title)
            .Must(t => t is null || !string.IsNullOrWhiteSpace(t)).WithMessage("The Title field may not be blank.")
            .MaximumLength(255);
    }
}

public sealed class UpdateBatteryType(TenantDbContext db)
    : Endpoint<UpdateBatteryTypeRequest, Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>>
{
    public override void Configure()
    {
        Patch("/api/samples/repr/battery-types/{id:guid}");
        Description(b => b.WithName("SampleReprUpdateBatteryType").WithTags("Samples: REPR"));
    }

    public override async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> ExecuteAsync(UpdateBatteryTypeRequest req, CancellationToken ct)
    {
        var type = await db.BatteryTypes.OwnedBy(User).FirstOrDefaultAsync(x => x.Id == req.Id, ct);
        if (type is null) return ApiResults.NotFound(BatteryTypeRules.NotFound);
        if (await BatteryTypeRules.MissingFormTypes(req.FormTypeIds, User, db, ct) is { Length: > 0 } errors)
            return ApiResults.Invalid("formTypeIds", errors);

        BatteryTypeRules.Apply(type, req.Title, req.Description, req.FormTypeIds);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(BatteryTypeDto.From(type));
    }
}
