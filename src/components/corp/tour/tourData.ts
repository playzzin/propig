// IDs belong to the tour, not to products, menu entries or individual employees.
export const stops = [
  { key: '01', floor: '1F', name: '로비', stamp: '종', path: '/corp', hints: ['안내 데스크에서 노란 종을 찾아보세요.', '기분 미터의 서로 다른 표정을 두 번 직접 골라 보세요.'] },
  { key: '02', floor: '1F', name: '회사소개', stamp: '지도 핀', path: '/corp/company/introduction', hints: ['지도 아래에 나침반 바늘이 하나 더 있어요.', '브랜드 네 곳의 설명을 하나씩 열어 보세요.'] },
  { key: '03', floor: '7F', name: '대표소개', stamp: '마이크', path: '/corp/company/ceo-intro', hints: ['무대 아래 손바닥을 찾아보세요.', '이력서의 기술정보에서 용의 결말을 보고 연필을 찾아보세요.'] },
  { key: '04', floor: '2F', name: '직원소개', stamp: '사원증', path: '/corp/company/staff-intro', hints: ['점심시간의 예약 표지 밑에 번호표가 있어요.', '23시 퇴근을 직접 골라 책상 아래를 살펴보세요.'] },
  { key: '05', floor: '3F', name: '제품소개', stamp: '상자', path: '/corp/company/product-introduction', hints: ['시연 상자 송장에 접힌 귀퉁이가 있어요.', '다른 분야의 시연 두 개를 직접 선택하면 청소 도구가 보여요.'] },
  { key: '06', floor: '4F', name: '사업제휴', stamp: '발바닥', path: '/corp/partnership/business', hints: ['극장에 발도장이 찍힌 그릇이 있어요.', '연습용 사전을 열고 ‘시너지’를 세 번 골라 보세요.'] },
  { key: '07', floor: '4F', name: '광고제휴', stamp: '확성기', path: '/corp/partnership/advertising', hints: ['몸통 광고판에 달린 세탁 라벨을 살펴보세요.', '웹툰과 세로 영상 예시 둘 다 보고 자막을 찾아보세요.'] },
  { key: '08', floor: '4F', name: '투자제휴', stamp: '돋보기', path: '/corp/partnership/investment', hints: ['계획서 옆 이름 없는 종이 탭을 잡아 보세요.', '정산 장면까지 가면 저금통 아래 날개가 남아요.'] },
  { key: '09', floor: 'B1', name: '후원', stamp: '라면', path: '/corp/partnership/sponsorship', hints: ['금고에서 컵라면 뚜껑을 찾아보세요.', '결산표에서 영수증 보관함 옆 클립을 찾아보세요.'] },
  { key: '10', floor: '6F', name: '채용정보', stamp: '빈 의자', path: '/corp/careers/jobs', hints: ['공고를 열고 비어 있는 의자의 방석을 살펴보세요.', '한 공고에서 사진 두 장을 직접 선택하면 작은 거울이 보여요.'] },
  { key: '11', floor: '5F', name: '지원하기', stamp: '종이비행기', path: '/corp/careers/apply', hints: ['작성란 밖의 연습 그림에 넥타이가 삐뚤어졌어요.', '연습용 빈 종이를 한 번 접고 한 번 더 눌러 보세요.'] },
] as const;

export type StopKey = (typeof stops)[number]['key'];
export type EggId = `${StopKey}${'A' | 'B'}`;

export const titles: Record<EggId, string> = {
  '01A': '잠시만요, 담당자 바꿔 드릴게요', '01B': '빈 의자에 남은 온기',
  '02A': '출장비 0원', '02B': '명함이 네 장인 이유',
  '03A': '앙코르 인건비', '03B': '용의 반론권',
  '04A': '회식 인원 재확인', '04B': '퇴근 후의 마지막 불빛',
  '05A': '취급주의, 사장 재중', '05B': '마지막으로 남은 일',
  '06A': '첫 손님의 요구사항', '06B': '시너지 금지어',
  '07A': '광고판 뒷면', '07B': '무음 광고의 첫 팬',
  '08A': '엑셀 101번째 탭', '08B': '나방의 실사 보고서',
  '09A': '비상식량의 비상식량', '09B': '영수증을 보관하는 비용',
  '10A': '의자의 전임자', '10B': '면접관 사전 면접',
  '11A': '사장님 긴장 풀기', '11B': '발송 안 되는 종이비행기',
};

export const isEgg = (value: unknown): value is EggId =>
  typeof value === 'string' && Object.hasOwn(titles, value);

export const stamps = (found: readonly EggId[]) => new Set(found.map(id => id.slice(0, 2))).size;

export function ending(found: readonly EggId[]) {
  const count = stamps(found);
  return count === 11 ? 3 : count >= 7 ? 2 : count >= 3 ? 1 : 0;
}

export function hasBonus(id: EggId, found: readonly EggId[]) {
  return (id === '07B' && found.includes('03B')) || (id === '09A' && found.includes('06A'));
}

export function nextHint(found: readonly EggId[]) {
  for (const stop of stops) {
    if (!found.includes(`${stop.key}A`)) return stop.name + ' · ' + stop.hints[0];
  }
  for (const stop of stops) {
    if (!found.includes(`${stop.key}B`)) return stop.name + ' · ' + stop.hints[1];
  }
  return '단체사진 뒷면에 한 장 남았어요.';
}
