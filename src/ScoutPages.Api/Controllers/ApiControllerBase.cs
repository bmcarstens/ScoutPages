using Microsoft.AspNetCore.Mvc;
using ScoutPages.Api.Services;

namespace ScoutPages.Api.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected CurrentUser Me => HttpContext.RequestServices.GetRequiredService<CurrentUser>();
    /// <summary>The unit this request works in (see TenantMiddleware).</summary>
    protected TenantContext Tenant => HttpContext.RequestServices.GetRequiredService<TenantContext>();
    /// <summary>The current unit's type (troop or pack): which ranks, dens/patrols and positions it uses.</summary>
    protected ScoutPages.Core.Enums.OrgType UnitType => Tenant.UnitType;

    protected ObjectResult Forbidden(string message = "You don't have permission to do that.") =>
        StatusCode(StatusCodes.Status403Forbidden, new { error = message });

    protected BadRequestObjectResult Problem400(params string[] errors) => BadRequest(new { error = string.Join(" ", errors), errors });
}
