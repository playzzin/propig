import Image from 'next/image';
import type { CSSProperties } from 'react';
import styles from './CompanyGlobalStoryStage.module.css';

export const globalIntroArtwork = '/images/corp/global-intro';
export const deskSleepArtwork = `${globalIntroArtwork}/story/sleep.webp`;

const poses = {
  room: { width: 1000, height: 667, description: '어질러진 방에서 종이 한국 지도를 펼쳐 서울을 가리키는 그뚠이' },
  seoul: { width: 1000, height: 667, description: '서울의 첫 주문을 받고 플러그와 소포를 들어 보이는 그뚠이' },
  nationwide: { width: 1000, height: 667, description: '그뚠이가 책상 위 서울 모형에 플러그를 꽂자 불빛이 전국의 도시로 퍼지는 모습' },
  growth: { width: 1000, height: 667, description: '전국에서 일이 늘어 상자와 서류를 동시에 받는 그뚠이' },
  dream: { width: 1000, height: 667, description: '지구를 두 팔로 안고 사무용 의자째 하늘로 날아오르는 그뚠이' },
  wake: { width: 1000, height: 667, description: '같은 책상에서 몸을 일으킨 그뚠이가 담배를 들고 한숨을 내쉬는 모습' },
  orbit: { width: 760, height: 695, description: '지구를 꼭 안은 그뚠이' },
  build: { width: 525, height: 532, description: '노트북을 두드리는 그뚠이' },
  connect: { width: 625, height: 417, description: '플러그를 들고 뛰어오르는 그뚠이' },
  contract: { width: 1000, height: 667, description: '꿈속 회의실에서 악수하며 계약서를 공중에 뿌리는 그뚠이' },
  cash: { width: 1000, height: 667, description: '꿈속에서 정산을 마치고 지폐와 동전을 금빛 상자에 쓸어 담는 그뚠이' },
  story: { width: 525, height: 525, description: '책에서 별을 꺼내는 그뚠이' },
};

export type GlobalIntroPose = keyof typeof poses;

const storyFiles: Partial<Record<GlobalIntroPose, string>> = {
  room: 'story/room',
  nationwide: 'story/nationwide',
  dream: 'story/world',
  contract: 'story/contract',
  cash: 'story/cash',
  wake: 'story/wake',
};

export function getStoryArtwork(pose: GlobalIntroPose) {
  return `${globalIntroArtwork}/${storyFiles[pose] ?? pose}.webp`;
}

const papers = [
  [-19, -17, -72, 80], [-11, -8, 63, 180], [8, -21, 112, 250],
  [20, -19, -112, 300], [34, -13, 126, 390], [45, -14, -130, 480],
  [58, 4, 100, 585], [66, 9, -115, 610],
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
          src={getStoryArtwork(pose)}
          alt={description}
          width={width}
          height={height}
          unoptimized
          loading="eager"
        />
      </div>
      {fliesProps && <FlyingProps kind={pose} />}
      {pose === 'wake' ? (
        <>
          <div className={styles.sleepFrame} data-desk-sleep aria-hidden="true">
            <Image src={deskSleepArtwork} alt="" width={1000} height={667} unoptimized loading="eager" />
          </div>
          <svg className={styles.smoke} data-wake-smoke viewBox="0 0 90 120" aria-hidden="true">
            <path d="M49 117C39 106 21 105 23 87c3-17 23-22 15-40-5-11-20-10-16-34" />
            <path d="M49 117C27 111 12 99 17 83c4-16 18-20 9-34C19 39 9 29 12 8" />
          </svg>
          <span className={styles.sigh} aria-hidden="true">{reaction}</span>
          <p id="company-intro-punchline" className={styles.punchline}><span>잘되면 세계로~</span>{' '}<strong>안되면 지하로...</strong></p>
        </>
      ) : <span className={styles.reaction} aria-hidden="true">{reaction}</span>}
    </div>
  );
}
