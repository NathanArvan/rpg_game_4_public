using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RpgGame.Api.Contracts.Maps;
using RpgGame.Api.Maps;

namespace RpgGame.Api.Controllers;

/// <summary>Map files (3M.2), for the GM's map picker before Start Encounter.</summary>
[ApiController]
[Route("api/maps")]
[Authorize]
[Produces("application/json")]
public class MapsController(MapCatalog maps) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<MapSummaryDto>), 200, "application/json")]
    public ActionResult<IEnumerable<MapSummaryDto>> GetMaps() =>
        Ok(maps.All.Select(m => new MapSummaryDto(m.Id, m.Name, m.Description, m.Map.Width, m.Map.Height)));
}
