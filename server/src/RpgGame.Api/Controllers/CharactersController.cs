using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RpgGame.Api.Classes;
using RpgGame.Api.Contracts.Characters;
using RpgGame.Api.Contracts.Classes;
using RpgGame.Api.Progression;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Controllers;

/// <summary>Persistent characters (H2.1, SPRINT_H2_1 P2): created by class, built by <see cref="CharacterBuild"/>.</summary>
[ApiController]
[Route("api/characters")]
[Authorize]
[Produces("application/json")]
public class CharactersController(AppDbContext db, ICurrentUserAccessor user, ClassCatalog classes) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(CharacterDto), 201, "application/json")]
    public async Task<ActionResult<CharacterDto>> CreateCharacter([FromBody] CreateCharacterRequest request)
    {
        var userId = user.UserId;
        if (userId is null) return Unauthorized();
        if (InvalidName(request.Name) is { } badName) return badName;
        var classId = request.ClassId?.Trim() ?? "";
        if (classes.Find(classId) is null)
        {
            ModelState.AddModelError(nameof(CreateCharacterRequest.ClassId), $"Unknown class '{request.ClassId}'.");
            return ValidationProblem(ModelState);
        }

        var character = new Character
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = request.Name.Trim(),
            ClassId = classId,
            Level = 1,
        };

        db.Characters.Add(character);
        await db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetCharacter), new { id = character.Id }, ToDto(character, activeEncounterId: null));
    }

    [HttpGet("mine")]
    [ProducesResponseType(typeof(IEnumerable<CharacterDto>), 200, "application/json")]
    public async Task<ActionResult<IEnumerable<CharacterDto>>> GetMyCharacters()
    {
        var userId = user.UserId;
        if (userId is null) return Unauthorized();

        var characters = await db.Characters.Where(c => c.UserId == userId).OrderBy(c => c.Name).ToListAsync();
        var active = await CharacterEncounters.ActiveAsync(db, characters.Select(c => c.Id).ToList());

        return Ok(characters.Select(c => ToDto(c, active.TryGetValue(c.Id, out var e) ? e : null)));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(CharacterDto), 200, "application/json")]
    public async Task<ActionResult<CharacterDto>> GetCharacter(Guid id)
    {
        var userId = user.UserId;
        if (userId is null) return Unauthorized();

        var character = await db.Characters.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (character is null) return NotFound();

        return Ok(ToDto(character, await CharacterEncounters.ActiveAsync(db, id)));
    }

    /// <summary>Renames the character; nothing else about it can be changed here.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(CharacterDto), 200, "application/json")]
    public async Task<ActionResult<CharacterDto>> UpdateCharacter(Guid id, [FromBody] UpdateCharacterRequest request)
    {
        var userId = user.UserId;
        if (userId is null) return Unauthorized();
        if (InvalidName(request.Name) is { } badName) return badName;

        var character = await db.Characters.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (character is null) return NotFound();

        character.Name = request.Name.Trim();
        await db.SaveChangesAsync();

        return Ok(ToDto(character, await CharacterEncounters.ActiveAsync(db, id)));
    }

    /// <summary>
    /// A stopgap rest (SPRINT_H2_1 P6): full HP and no injuries, until the world map's rest replaces it (H2.4). Refused
    /// while the character is in an active encounter.
    /// </summary>
    [HttpPost("{id:guid}/rest")]
    [ProducesResponseType(typeof(CharacterDto), 200, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    public async Task<ActionResult<CharacterDto>> Rest(Guid id)
    {
        var userId = user.UserId;
        if (userId is null) return Unauthorized();

        var character = await db.Characters.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (character is null) return NotFound();
        if (await CharacterEncounters.ActiveAsync(db, id) is not null)
            return Problem(statusCode: 409, detail: $"{character.Name} can't rest during a battle.");

        character.CurrentHp = null;
        character.Injuries = 0;
        await db.SaveChangesAsync();

        return Ok(ToDto(character, activeEncounterId: null));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ProblemDetails), 409, "application/problem+json")]
    public async Task<IActionResult> DeleteCharacter(Guid id)
    {
        var userId = user.UserId;
        if (userId is null) return Unauthorized();

        var character = await db.Characters.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (character is null) return NotFound();
        if (await CharacterEncounters.ActiveAsync(db, id) is not null)
            return Problem(statusCode: 409, detail: $"{character.Name} is in a battle; end it first.");

        db.Characters.Remove(character);
        await db.SaveChangesAsync();

        return NoContent();
    }

    private CharacterDto ToDto(Character c, Guid? activeEncounterId)
    {
        var profile = CharacterBuild.For(c, classes);
        var uninjured = c.Injuries == 0
            ? profile.MaxHp
            : CharacterBuild.Build(BuildInput.Of(c.ClassId, c.Level, c.Choices), classes).MaxHp;
        var classDef = classes.Find(c.ClassId)!; // the build just found it
        return new CharacterDto(
            c.Id,
            c.Name,
            c.ClassId,
            classDef.Name,
            c.Level,
            c.Xp,
            c.Choices.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            c.Injuries,
            profile.MaxHp,
            uninjured,
            CharacterBuild.CurrentHp(c.CurrentHp, profile.MaxHp),
            CombatantDtos.Profile(profile, classDef.Description),
            (profile.Traits ?? []).Select(t => classes.Traits.Find(t.Id) is { } d
                    ? new ClassTraitDto(d.Id, d.Name, d.Description, d.StandIn, d.ComingSoon)
                    : new ClassTraitDto(t.Id, t.Name, t.Description, false, false))
                .ToList(),
            activeEncounterId);
    }

    private ActionResult? InvalidName(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 40) return null;
        ModelState.AddModelError("Name", "A name of 1–40 characters is required.");
        return ValidationProblem(ModelState);
    }
}
