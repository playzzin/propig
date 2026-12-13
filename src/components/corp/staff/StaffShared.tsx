import type { CSSProperties } from 'react';
import styles from '../StaffGddooniExperience.module.css';
import { CORE_EXECUTIVES, DIVISIONS, EXECUTIVES, PROFILE_ATLAS_PATHS, buildTeamPerson, type Person } from '../staffDirectory';

export type Style = CSSProperties & Record<`--${string}`, string | number>;

export const img = (name: string) => `/images/corp/staff/gddooni/${name}.webp`;
export const C_SUITE: Person[] = [...EXECUTIVES, ...CORE_EXECUTIVES];
export const TEAM_PEOPLE = DIVISIONS.flatMap((division) => division.teams.map((team) => ({ division, person: buildTeamPerson(division, team) })));

export function Face({ photoIndex, name, size, accent, className }: { photoIndex: number; name: string; size?: number; accent?: string; className?: string }) {
  const atlas = PROFILE_ATLAS_PATHS[Math.floor(photoIndex / 16)] ?? PROFILE_ATLAS_PATHS[0];
  const local = photoIndex % 16;
  return (
    <span
      className={`${styles.face} ${className ?? ''}`}
      style={{ '--col': local % 4, '--row': Math.floor(local / 4), '--accent': accent ?? '#6edfff', ...(size ? { '--size': `${size}px` } : {}) } as Style}
    >
      <img src={atlas} alt={name} loading="lazy" decoding="async" />
    </span>
  );
}
