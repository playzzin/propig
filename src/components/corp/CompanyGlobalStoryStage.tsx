import Image from 'next/image';
import type { CSSProperties } from 'react';
import styles from './CompanyGlobalStoryStage.module.css';

export const globalIntroArtwork = '/images/corp/global-intro';

const poses = {
  room: { width: 1040, height: 693, description: '좁은 방에서 노트북을 켜는 그뚠이' },
  launch: { width: 630, height: 689, description: '로켓 의자를 타고 방을 떠나는 그뚠이' },
  orbit: { width: 760, height: 695, description: '지구를 꼭 안은 그뚠이' },
  build: { width: 525, height: 532, description: '노트북을 두드리는 그뚠이' },
  connect: { width: 625, height: 417, description: '플러그를 들고 뛰어오르는 그뚠이' },
  contract: { width: 630, height: 689, description: '웃으며 계약서를 공중에 뿌리는 그뚠이' },
  cash: { width: 650, height: 594, description: '지폐와 동전을 상자에 쓸어 담는 그뚠이' },
  story: { width: 525, height: 525, description: '책에서 별을 꺼내는 그뚠이' },
};

export type GlobalIntroPose = keyof typeof poses;

const papers = [
  [-24, -15, -72, 80], [-19, 13, 63, 180], [-7, -21, 112, 250],
  [9, -17, -112, 300], [31, -13, 126, 390], [41, 4, -130, 480],
  [48, 22, 100, 585], [-28, 25, -115, 610],
] as const;

const money = [
  [-41, -17, -105, 100], [36, -24, 108, 145], [-35, 10, -112, 220],
  [39, -4, 86, 290], [-23, -35, -98, 355], [23, -33, 36, 420],
  [31, 18, 135, 480], [-37, 14, -44, 540], [-19, -24, 96, 600],
  [22, -17, 49, 650], [28, 11, -75, 710],
] as const;

function FlyingProps({ kind }: { kind: 'contract' | 'cash' }) {
  const isCash = kind === 'cash';
  const flight = isCash ? money : papers;

  return (
    <div className={styles.particles} aria-hidden="true">
      {flight.map(([x, y, spin, delay], index) => (
        <span
          key={delay}
          className={isCash ? styles.money : styles.paper}
          data-motion-token={isCash ? (index % 3 === 2 ? 'coin' : 'note') : 'paper'}
          style={{ '--x': `${x}cqw`, '--y': `${y}cqw`, '--spin': `${spin}deg`, '--delay': `${delay}ms` } as CSSProperties}
        />
      ))}
    </div>
  );
}

export default function CompanyGlobalStoryStage({ pose, reaction }: { pose: GlobalIntroPose; reaction: string }) {
  const { width, height, description } = poses[pose];
  const fliesProps = pose === 'contract' || pose === 'cash';

  return (
    <div className={styles.stage} data-stage-effect={pose}>
      <div className={styles.backdrop} aria-hidden="true" />
      <div className={styles.figure}>
        <Image
          data-scene-art
          src={`${globalIntroArtwork}/${pose}.webp`}
          alt={description}
          width={width}
          height={height}
          unoptimized
          loading="eager"
        />
      </div>
      {fliesProps && <FlyingProps kind={pose} />}
      <span className={styles.reaction} aria-hidden="true">{reaction}</span>
    </div>
  );
}
