export const FOUNDER_STORY_BASE = '/images/corp/founder-story';

export const episodes = [
  { title: '내 첫 목표는, 화장실 있는 방', description: '수중의 17만 원에서 시작한 다시 살기.', summary: '출소 후 보호소와 작은 방을 거쳐, 현장에서 일하며 화장실이 있는 방을 마련합니다.', behind: [
    { id: '1-1', title: '당연했던 것들이 행복이 되기까지', summary: '혼자 천장을 보고 눕는 일과 내 화장실이 있는 방. 예전에는 몰랐던 작은 행복을 발견합니다.' },
  ] },
  { title: '일할수록 마이너스', description: '현장일, 배달, 대리운전. 내 오토바이를 사기까지.', summary: '하루를 꽉 채워 일해도 수수료와 렌트료가 빠져나갑니다. 조금씩 돈을 모아 자신의 오토바이를 마련합니다.', behind: [
    { id: '2-1', title: '같은 수수료, 달라진 자리', summary: '직업소개소를 운영하며 받던 수수료를, 직접 현장에서 일하고 내게 되면서 일하는 사람의 입장을 돌아봅니다.' },
    { id: '2-2', title: '작은 오토바이에서 찾은 행복', summary: '외제차를 타던 때를 지나 대중교통과 킥보드를 배웁니다. 작은 오토바이에서 이동의 자유와 행복을 느낍니다.' },
    { id: '2-3', title: '일을 바꾸기 전에, 나부터', summary: '현장의 고단함, 배달 실수, 대리운전 중 손님과의 다툼을 겪으며 자신도 달라져야 함을 깨닫습니다.' },
  ] },
  { title: '현장노가다에서 디지털노가다로...', description: '겨울을 지나며 찾기 시작한 새로운 가능성.', summary: '추위와 몸 상태에 흔들리는 일 대신 꾸준히 할 수 있는 일을 찾기 위해 중고 컴퓨터를 사고 공부를 시작합니다.', behind: [
    { id: '3-1', title: '현장에서 책상으로, 끝까지 해보자', summary: '컴퓨터 앞에서 더 오래 일해도 수입은 기대에 미치지 못했습니다. 공부와 실습을 거듭하며 만드는 재미를 찾지만, 오래 앉아 있는 사이 몸무게도 150kg까지 늘어납니다.' },
  ] },
  { title: '남의 일을 끝내던 밤, 내 일을 꿈꾸다', description: '프리랜서 개발을 거쳐 내 프로젝트를 준비하는 시간.', summary: '프리랜서로 개발하며 긴 노동시간과 수수료를 경험합니다. 실력이 늘면서 직접 프로젝트를 맡을 꿈을 키웁니다.', behind: [
    { id: '4-1', title: '중간을 지나, 고객과 직접 만나다', summary: '고객과 직접 소통하며 프로젝트 대금과 자신의 정산액 차이를 알게 됩니다. 기존 일을 소개하던 사람과 관계가 끊긴 뒤에도 작은 의뢰를 이어가며 시간당 2만 원을 벌기 시작합니다.' },
  ] },
  { title: '이제, 내 이름으로 시작한다', description: '오랜 친구와의 재회, 그리고 첫 수주.', summary: '친구의 장례식에서 건설회사를 운영하는 친구와 다시 만납니다. 첫 프로젝트와 착수금 100만 원을 받아 자신의 이름으로 일을 시작합니다.', behind: [
    { id: '5-1', title: '첫 프로젝트, 그 뒤의 진짜 이야기', summary: '첫 결과물에 대한 냉정한 피드백을 받고 다시 고칩니다. 고객이 편해졌다고 말하고 새 의뢰가 들어오지만, 자신감이 자만으로 바뀌는 모습도 돌아봅니다.' },
  ] },
];

export type FounderEpisode = typeof episodes[number];

/** 책 한 장(본편 또는 비하인드)에 실리는 웹툰 한 쪽 */
export type FounderSheet = {
  file: string;
  episode: number;
  kind: 'main' | 'behind';
  label: string;
  title: string;
  summary: string;
  description?: string;
};

export const founderSheets: FounderSheet[] = episodes.flatMap((episode, index) => [
  {
    file: `episode-${index + 1}`, episode: index + 1, kind: 'main' as const, label: `${index + 1}화`,
    title: episode.title, summary: episode.summary, description: episode.description,
  },
  ...episode.behind.map((story) => ({
    file: `behind-${story.id}`, episode: index + 1, kind: 'behind' as const, label: `${index + 1}화 비하인드`,
    title: story.title, summary: story.summary,
  })),
]);

export const founderBehindCount = episodes.reduce((total, episode) => total + episode.behind.length, 0);
