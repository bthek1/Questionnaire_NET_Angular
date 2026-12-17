using EndpointStyles.Shared;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.Controllers;

// Style 1: MVC controller. One class per resource, routes in attributes, dependencies in the
// constructor, the user in ControllerBase.User. [ApiController] runs the DataAnnotations on the
// request and answers 400 before the action runs.
[ApiController]
[Route("api/samples/controller/battery-types")]
[Tags("Samples: controller")]
[Produces("application/json")]
public sealed class BatteryTypesController(TenantDbContext db) : ControllerBase
{
    [HttpGet("{id:guid}", Name = "SampleControllerGetBatteryType")]
    [ProducesResponseType<BatteryTypeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<BatteryTypeDto>> Get(Guid id, CancellationToken ct)
    {
        var type = await db.BatteryTypes.AsNoTracking().OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (type is null) return Problem(statusCode: StatusCodes.Status404NotFound, detail: $"{BatteryTypeRules.NotFound} not found.");
        return BatteryTypeDto.From(type);
    }

    [HttpPatch("{id:guid}", Name = "SampleControllerUpdateBatteryType")]
    [ProducesResponseType<BatteryTypeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<BatteryTypeDto>> Update(Guid id, UpdateBatteryTypeRequest req, CancellationToken ct)
    {
        var type = await db.BatteryTypes.OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (type is null) return Problem(statusCode: StatusCodes.Status404NotFound, detail: $"{BatteryTypeRules.NotFound} not found.");

        // Checks that need the database go into ModelState, so they come back in the same shape
        // as the attribute errors.
        foreach (var error in await BatteryTypeRules.MissingFormTypes(req.FormTypeIds, User, db, ct))
            ModelState.AddModelError("formTypeIds", error);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        BatteryTypeRules.Apply(type, req.Title, req.Description, req.FormTypeIds);
        await db.SaveChangesAsync(ct);
        return BatteryTypeDto.From(type);
    }
}
