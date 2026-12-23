using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RpgGame.Api.Classes;
using RpgGame.Api.Contracts.Classes;
using RpgGame.Api.Progression;
using RpgGame.Api.Services;

namespace RpgGame.Api.Controllers;

/// <summary>The classes (H2.1, SPRINT_H2_1 K1), for the character screen's class picker.</summary>
[ApiController]
[Route("api/classes")]
[Authorize]
[Produces("application/json")]
public class ClassesController(ClassCatalog classes) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<ClassSummaryDto>), 200, "application/json")]
    public ActionResult<IEnumerable<ClassSummaryDto>> GetClasses() =>
        Ok(classes.All.Select(c => Summary(c, classes)));

    internal static ClassSummaryDto Summary(ClassDefinition c, ClassCatalog classes)
    {
        var profile = CharacterBuild.Build(BuildInput.Of(c.Id, 1), classes);
        return new ClassSummaryDto(
            c.Id, c.Name, c.Role, c.Description, c.PrimaryAccuracy,
            CombatantDtos.Profile(profile, c.Description),
            c.Traits.Select(classes.Traits.Find).OfType<TraitDefinition>()
                .Select(t => new ClassTraitDto(t.Id, t.Name, t.Description, t.StandIn, t.ComingSoon)).ToList(),
            c.LeyAffinities.Select(classes.Affinities.Find).OfType<RpgGame.Domain.Entities.AffinityValues>()
                .Select(a => new ClassAffinityDto(a.Id, a.Name, a.Description)).ToList(),
            new ClassProficienciesDto(c.WeaponProficiencies, c.ArmourProficiencies));
    }
}
