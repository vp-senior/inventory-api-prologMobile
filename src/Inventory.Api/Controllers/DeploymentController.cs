using Inventory.Api.Deployment;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Api.Controllers;

[ApiController]
[Route("api/deployment")]
public sealed class DeploymentController(DeploymentInfo deployment) : ControllerBase
{
    /// <summary>
    /// Which build answers, from which slot. Used to check a staging deployment before a swap, and
    /// to see the swap happen: the version moves to production, the slot names stay put.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DeploymentInfo>(StatusCodes.Status200OK)]
    public IActionResult Get() => Ok(deployment);
}
