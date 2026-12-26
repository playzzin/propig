import Link from 'next/link';
import { getCareerTrack } from '@/constants/careersExperience';
import { GddooniReaction } from '@/components/corp/CorpGuide';
import { GDDOONI_JOBS, JOB_TO_TRACK, type GddooniJob, type GddooniJobId } from './careersGddooni';
import styles from './CareersBrief.module.css';

export const fields = {
  rookie: { label: '운영', work: '고객 문의와 일정을 정리하고 반복 업무를 자동화해요.', pose: 'phone', item: 'note' },
  career: { label: '콘텐츠', work: '글과 이미지, 영상, 이모티콘을 기획하고 다듬어요.', pose: 'dance', item: 'star' },
  tech: { label: '제품', work: '기능을 기획·디자인·개발하고 사용자가 겪는 불편을 해결해요.', pose: 'work', item: 'bulb' },
  girlfriend: { label: '새 역할', work: '함께 풀고 싶은 문제와 첫 작업을 제안해요.', pose: 'think', item: 'question' },
} as const;

export function CareerFacts({ job }: { job: GddooniJob }) {
  return (
    <dl className={styles.facts}>
      <div><dt>모집 부문</dt><dd>{getCareerTrack(JOB_TO_TRACK[job.id]).label}{job.id !== 'girlfriend' && ` · ${job.title}`}</dd></div>
      <div><dt>하는 일</dt><dd>{fields[job.id].work}</dd></div>
      <div><dt>근무 방식</dt><dd>아직 미정이에요. 실제 채용 시 역할·급여와 함께 서면으로 정해요.</dd></div>
      <div><dt>지원 방법</dt><dd>{job.id === 'girlfriend' ? '제안서에 경험과 맡고 싶은 역할을 적어 이메일로 보내세요.' : '지원서에 경험과 동기를 적고 이메일 앱에서 직접 보내세요.'}</dd></div>
    </dl>
  );
}

interface CareersBriefProps {
  active: GddooniJob;
  ready: boolean;
  onSelect: (id: GddooniJobId) => void;
  onDetails: () => void;
  onApply: () => void;
}

export function CareersBrief({ active, ready, onSelect, onDetails, onApply }: CareersBriefProps) {
  const field = fields[active.id];
  const open = active.id === 'girlfriend';
  return (
    <article className={styles.paper} aria-label="인재풀 지원 안내">
      <div className={styles.tabs} role="group" aria-label="모집 부문">
        {GDDOONI_JOBS.map(({ id }) => (
          <button type="button" key={id} aria-pressed={active.id === id} aria-controls="career-facts"
            onClick={() => onSelect(id)} disabled={!ready}>{fields[id].label}</button>
        ))}
      </div>
      <div id="career-facts" aria-live="polite">
        <CareerFacts job={active} />
      </div>
      <div className={styles.links}>
        <GddooniReaction key={active.id} pose={field.pose} item={field.item} size={54} />
        <button type="button" disabled={!ready} onClick={onDetails}>{open ? '패러디 보기' : '공고 보기'}</button>
        <Link href={open ? '/corp/careers/apply?track=open' : `/corp/careers/apply?job=${active.id}`} data-apply-brief onNavigate={onApply}>
          {open ? '새 역할 제안하기' : `${field.label} 지원하기`} →
        </Link>
      </div>
    </article>
  );
}
