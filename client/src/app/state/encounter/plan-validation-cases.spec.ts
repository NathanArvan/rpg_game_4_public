import cases from '../../../../../contracts/plan-validation-cases.json';
import terrainFile from '../../../../../contracts/terrain-types.json';
import { AbilityDto, PlannedActionEntry } from '../../contracts/hub-contracts.generated';
import { leyPointFromFile, makeAbility } from '../../testing/builders';
import { compileLeyField, leyAt } from '../../rules/ley-field';
import { blankGrid, gridFromTerrain, parseHeights, TerrainInfo } from '../../rules/pathfinder';

/** The server's terrain table (3M PR 5), as MapDto.terrainTypes sends it. */
const terrainTypes = (terrainFile as unknown as { terrainTypes: TerrainInfo[] }).terrainTypes;
import { Position } from '../map/map.state.model';
import { DEFAULT_AP_COSTS, entry, validatePlan } from './plan-queue';

/**
 * The plan-validation cases shared with the server (contracts/plan-validation-cases.json,
 * TESTING_ROADMAP item 5): the server's PlanValidator runs the same table, so validatePlan can't
 * drift from it unnoticed. Messages are the server's.
 */
interface SharedCase {
  name: string;
  maxAp?: number;
  movementRange?: number;
  start?: number[] | null;
  abilities?: string[];
  cooldowns?: Record<string, number>;
  positions?: Record<string, number[]>;
  conditions?: { name: string; movement?: number; ap?: number; blocks?: string[] }[];
  /** The map's terrain rows (3M.2); absent: the blank grid. */
  terrain?: string[];
  /** Height rows (3M PR 6), the terrain's size; absent: flat. */
  heights?: string[];
  /** Ley points (3M.5), as in a map file, and the planner's affinities (per power). */
  leyPoints?: Parameters<typeof leyPointFromFile>[0][];
  affinities?: { name: string; movement: number; ap: number }[];
  /** A "callout" encounter (3C PR 3): the server lists `call_out` among the AP costs. */
  callOutAllowed?: boolean;
  /** The stamina rules mode: the phase's AP costs don't list Defend. */
  staminaRules?: boolean;
  /** Trait hooks (SPRINT_H2_1 T6): the combatant's own basic-action costs, merged over the phase's. */
  apCosts?: Record<string, number>;
  queue: string[];
  expect: { error?: string; ap?: number; cells?: number };
}

interface LibraryAbility {
  name: string; apCost: number; cooldown: number;
  targeting: { kind: string; count: number | null };
  move: AbilityDto['move'];
  /** 'prepared' for a prepared reaction (3B.6 PR 2); active otherwise. */
  activation?: string;
  /** Only does anything while Channeling (3M.5). */
  requiresChanneling?: boolean;
}

const file = cases as unknown as {
  grid: { width: number; height: number };
  defaults: { maxAp: number; movementRange: number; start: number[] };
  abilities: Record<string, LibraryAbility>;
  cases: SharedCase[];
};

const at = ([x, y]: number[]): Position => ({ x, y });

function toAbility(id: string): AbilityDto {
  const a = file.abilities[id];
  if (!a) throw new Error(`ability '${id}' isn't in the library`);
  return makeAbility({
    id, name: a.name, apCost: a.apCost, cooldown: a.cooldown, targeting: { ...a.targeting }, move: a.move,
    activation: a.activation ?? 'active', requiresChanneling: a.requiresChanneling ?? false,
  });
}

/** The table's compact queue syntax (see its "about"). */
function parse(text: string): PlannedActionEntry {
  const [verb, ...rest] = text.trim().split(/\s+/);
  const cell = (s: string): Position => at(s.replace('@', '').split(',').map(Number));
  switch (verb) {
    case 'move': return entry('move', rest[0] ? { targetCell: cell(rest[0]) } : {});
    case 'disengage': return entry('disengage', rest[0] ? { targetCell: cell(rest[0]) } : {});
    case 'melee': return entry('melee_attack', { targetCombatantId: rest[0] });
    case 'ranged': return entry('ranged_attack', { targetCombatantId: rest[0] });
    case 'stabilize': return entry('stabilize', { targetCombatantId: rest[0] });
    case 'defend': return entry('defend');
    case 'call_out': return entry('call_out');
    case 'escape': return entry('escape');
    case 'ability': {
      const [abilityId, ...args] = rest;
      const fields: Partial<PlannedActionEntry> = { abilityId };
      for (const arg of args) {
        if (arg.startsWith('@')) fields.targetCell = cell(arg);
        else if (arg.startsWith('[')) fields.targetCombatantIds = arg.slice(1, -1).split(',');
        else fields.targetCombatantId = arg;
      }
      return entry('ability', fields);
    }
    default: throw new Error(`can't parse "${text}"`);
  }
}

describe('validatePlan: shared plan-validation cases', () => {
  it('loads the table', () => {
    expect(file.cases.length).toBeGreaterThan(0);
  });

  for (const c of file.cases) {
    it(c.name, () => {
      const start = c.start === undefined ? file.defaults.start : c.start;
      // The server sends the effective budgets and blocks (3B.4 PR 3); this works them out the same way.
      const conditions = c.conditions ?? [];
      const sum = (f: (x: typeof conditions[number]) => number | undefined) => conditions.reduce((n, x) => n + (f(x) ?? 0), 0);
      const firstBlocking = (kind: string) => conditions.find(x => x.blocks?.includes('all'))
        ?? (kind === 'move' ? conditions.find(x => x.blocks?.includes('move')) : undefined);
      const blocks = (['all', 'move'] as const).flatMap(kind => {
        const by = firstBlocking(kind);
        return by ? [{ kind, conditionName: by.name }] : [];
      });
      // So does Channeling where the queue starts (3M.5): affinities × the cell's power.
      const grid = c.terrain ? gridFromTerrain(c.terrain, terrainTypes) : blankGrid(file.grid.width, file.grid.height);
      const ley = compileLeyField((c.leyPoints ?? []).map(leyPointFromFile), grid);
      const power = (start && leyAt(ley, at(start))?.power) || 0;
      const channel = (f: 'movement' | 'ap') => (c.affinities ?? []).reduce((n, a) => n + a[f], 0) * power;
      const { defend, ...withoutDefend } = DEFAULT_AP_COSTS;
      const phaseCosts: Record<string, number> = c.staminaRules ? withoutDefend : { ...withoutDefend, defend };
      const result = validatePlan(c.queue.map(parse), {
        maxAp: Math.max(0, (c.maxAp ?? file.defaults.maxAp) + sum(x => x.ap) + channel('ap')),
        movementRange: Math.max(0, (c.movementRange ?? file.defaults.movementRange) + sum(x => x.movement) + channel('movement')),
        ley,
        blocks,
        abilities: (c.abilities ?? []).map(toAbility),
        cooldowns: c.cooldowns ?? {},
        start: start ? at(start) : undefined,
        positions: Object.fromEntries(Object.entries(c.positions ?? {}).map(([id, p]) => [id, at(p)])),
        gridWidth: file.grid.width,
        gridHeight: file.grid.height,
        terrain: c.terrain,
        terrainTypes,
        heights: parseHeights(c.heights),
        costs: { ...phaseCosts, ...(c.callOutAllowed ? { call_out: 1 } : {}), ...(c.apCosts ?? {}) },
      });

      if (c.expect.error !== undefined) {
        expect(result.error).toBe(c.expect.error);
      } else {
        expect(result.error).toBeNull();
        expect({ ap: result.ap, cells: result.cells }).toEqual({ ap: c.expect.ap!, cells: c.expect.cells! });
      }
    });
  }
});
