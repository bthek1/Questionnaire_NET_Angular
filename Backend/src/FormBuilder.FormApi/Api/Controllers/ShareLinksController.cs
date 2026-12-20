using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// The tenant of a share link from before the link named it.
public record ShareLinkDto(Guid TenantId);

// For /take/:token and /take-battery/:token. Answers only someone who may open the
// form or battery, so it does not tell that a private one exists.
[ApiController]
[Route("api/share-links")]
[Tags("Public")]
[AllowAnonymous]
public sealed class ShareLinksController : ControllerBase
{
    [HttpGet("{token:guid}")]
    [EndpointName("GetShareLink")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<ShareLinkDto>, ProblemHttpResult>> Get(Guid token, RegistryDbContext catalog, IServiceScopeFactory scopes)
    {
        if (await catalog.OldShareLinks.FindAsync(token) is not { TenantId: var tenant }) return ApiResults.NotFound("Share link");
        // Its own scope: the session may be of another tenant.
        await using var scope = scopes.CreateTenantScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
        return await db.Forms.ReachableIn(tenant, User).AnyAsync(x => x.ShareToken == token)
            || await db.Batteries.ReachableIn(tenant, User).AnyAsync(x => x.ShareToken == token)
            ? TypedResults.Ok(new ShareLinkDto(tenant))
            : ApiResults.NotFound("Share link");
    }
}
