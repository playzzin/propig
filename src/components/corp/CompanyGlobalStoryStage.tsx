import Image from 'next/image';
import CompanyGlobalStoryEffects from './CompanyGlobalStoryEffects';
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

const actionFiles: Partial<Record<GlobalIntroPose, string>> = {
  room: 'unfold',
  nationwide: 'plug',
  dream: 'flight',
  contract: 'handshake',
  cash: 'sweep',
};

export function getStoryActionArtwork(pose: GlobalIntroPose) {
  const frame = actionFiles[pose];
  return frame ? `${globalIntroArtwork}/story/action/${frame}.webp` : undefined;
}

export default function CompanyGlobalStoryStage({ pose, reaction, badge }: { pose: GlobalIntroPose; reaction: string; badge?: string }) {
  const { width, height, description } = poses[pose];
  const artwork = getStoryArtwork(pose);
  const actionArtwork = getStoryActionArtwork(pose);
  const isFlight = pose === 'dream';

  return (
    <div className={styles.stage} data-stage-effect={pose}>
      <div className={styles.backdrop} aria-hidden="true" />
      <div className={styles.figure} data-scene-camera>
        <Image
          data-scene-art
          src={artwork}
          alt={description}
          width={width}
          height={height}
          unoptimized
          fetchPriority={pose === 'room' ? 'high' : 'auto'}
          loading="eager"
        />
        {actionArtwork && !isFlight && (
          <picture data-action-frame className={styles.actionFrame}>
            <source media="(prefers-reduced-motion: no-preference)" srcSet={actionArtwork} />
            <Image src={artwork} alt="" width={width} height={height} unoptimized loading="eager" />
          </picture>
        )}
      </div>
      {pose === 'wake' && (
        <div className={styles.sleepFrame} data-desk-sleep aria-hidden="true">
          <Image src={deskSleepArtwork} alt="" width={1000} height={667} unoptimized loading="eager" />
        </div>
      )}
      <CompanyGlobalStoryEffects pose={pose} flightArtwork={isFlight ? actionArtwork : undefined} fallback={artwork} />
      {pose === 'wake' ? (
        <>
          <svg className={styles.smoke} data-wake-smoke viewBox="0 0 90 120" aria-hidden="true">
            <path d="M49 117C39 106 21 105 23 87c3-17 23-22 15-40-5-11-20-10-16-34" />
            <path d="M49 117C27 111 12 99 17 83c4-16 18-20 9-34C19 39 9 29 12 8" />
            <path d="M49 117C52 98 33 98 40 79c5-12 18-19 5-37" />
          </svg>
          <span className={styles.sigh} aria-hidden="true">{reaction}</span>
          <p id="company-intro-punchline" className={styles.punchline}><span>잘되면 세계로~</span>{' '}<strong>안되면 지하로...</strong></p>
        </>
      ) : <span className={styles.reaction} aria-hidden="true">{reaction}</span>}
      {badge && <span className={styles.badge} data-chapter-badge aria-hidden="true">{badge}</span>}
      <span className={styles.wipe} data-scene-wipe aria-hidden="true" />
      <span className={styles.flashFrame} aria-hidden="true" />
    </div>
  );
}
