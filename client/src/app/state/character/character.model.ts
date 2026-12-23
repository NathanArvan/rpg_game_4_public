import { CharacterDto } from '../../contracts/api-contracts.generated';

// CharacterSummary is an alias for the generated wire type (CharacterDto, H2.1: class-based) so state code keeps working
export type CharacterSummary = CharacterDto;

export interface CharacterStateModel {
  characters: CharacterSummary[];
  selected: CharacterSummary | null;
  loading: boolean;
}
