import type { PartnershipChapterId } from './PartnershipHubExperience';

export interface LedgerEntry {
  id: string;
  name: string;
  expected: number;
  actual: number;
  detail: string;
  excuse: string;
  alt: string;
  even?: boolean;
}

interface Account {
  basis: string;
  closing: string;
  entries: LedgerEntry[];
}

// All totals use whole won. Counts, in-kind gifts and percentages stay in the notes.
export const ledgers: Record<PartnershipChapterId, Account> = {
  business: {
    basis: '한 달 순이익 · 매출에서 원가와 운영비를 뺐어요.',
    closing: '다섯 사장님을 배달 기사 한 명이 먹여 살렸습니다. 다 접니다.',
    entries: [
      {
        id: 'shop', name: '그뚠상회', expected: 5000000, actual: -380000,
        detail: '마진 82만 원에서 월세·전기료 120만 원 지출',
        excuse: '문은 제가 열고, 수익은 건물주가 챙겼죠.',
        alt: '작은 가게 앞에서 열쇠를 든 그뚠이',
      },
      {
        id: 'ice', name: '무인 아이스크림점', expected: 3000000, actual: 270000,
        detail: '남은 돈 42만 원 중 분실 재고가 15만 원',
        excuse: '무인인데 제가 종일 녹화 영상을 봐요.',
        alt: '아이스크림과 매장 카메라를 살피는 그뚠이',
      },
      {
        id: 'order', name: '온라인 소품점', expected: 2000000, actual: 0,
        detail: '첫 주문 1건 · 가족 할인으로 전액 환불',
        excuse: '엄마, 별 다섯 개는 남겨 주고 가.',
        alt: '하트가 붙은 택배 하나를 품은 그뚠이',
      },
      {
        id: 'delivery', name: '퇴근 후 배달', expected: 4000000, actual: 1860000,
        detail: '월 480건 · 기름값과 정비비 30만 원 차감',
        excuse: '무릎은 아직 견적을 안 받아 봤어요.',
        alt: '땀을 흘리며 배달에 나선 그뚠이',
      },
      {
        id: 'goods', name: '그뚠이 인형 공방', expected: 10000000, actual: -1480000,
        detail: '샘플·금형비 150만 원에 판매 마진 2만 원',
        excuse: '재고 두 박스가 저를 빤히 봐요.',
        alt: '자기 얼굴 인형 더미에 파묻힌 그뚠이',
      },
      {
        id: 'erp', name: '업무 관리 프로그램', expected: 7000000, actual: 0, even: true,
        detail: '첫 달 이용료 36만 원과 서버비가 똑같아요.',
        excuse: '서버는 살았고요. 저는 배달 갑니다.',
        alt: '노트북과 서버 앞에서 정산하는 그뚠이',
      },
    ],
  },
  advertising: {
    basis: '캠페인별 손익 · 광고로 더 번 이익에서 집행비를 뺐어요.',
    closing: '전단지는 3천 장, 주문서는 한 장. 그 한 장도 인쇄소 거예요.',
    entries: [
      {
        id: 'flyer', name: '전단지 3,000장', expected: 1200000, actual: -240000,
        detail: '문의 목표 100건 중 전화 2통 · 인쇄비 24만 원',
        excuse: '두 분 다 길을 물어보셨어요.',
        alt: '비바람에 전단지를 놓친 그뚠이',
      },
      {
        id: 'video', name: '직접 찍은 짧은 영상', expected: 3000000, actual: 0,
        detail: '조회 목표 100만 회 · 실제 312회, 주문 0건',
        excuse: '156번쯤은 제가 편집 확인한 거예요.',
        alt: '조명 앞에서 셀프 광고를 찍는 그뚠이',
      },
      {
        id: 'cat', name: '동네 소식지', expected: 500000, actual: -50000,
        detail: '단골 목표 50명 · 매일 찾아오는 고양이 한 마리',
        excuse: '얘는 밥값도 제가 내요.',
        alt: '고양이에게 확성기로 홍보하는 그뚠이',
      },
      {
        id: 'search', name: '검색어 광고', expected: 2000000, actual: -470000,
        detail: '클릭 940회 × 500원 · 결제 완료 0건',
        excuse: '다들 장바구니 구경을 좋아하시네요.',
        alt: '돋보기로 빈 장바구니를 들여다보는 그뚠이',
      },
      {
        id: 'review', name: '체험단 10명', expected: 800000, actual: -300000,
        detail: '샘플·배송비 30만 원 · 후기 3개, 평점 2.7',
        excuse: '배송 상자는 다들 칭찬해 주셨어요.',
        alt: '별 하나와 시식용 케이크를 든 그뚠이',
      },
      {
        id: 'banner', name: '골목 현수막', expected: 600000, actual: 20000,
        detail: '정식 게시료 8만 원 · 단체 주문 마진 10만 원',
        excuse: '철거하던 날 드디어 전화가 왔어요.',
        alt: '현수막에 칭칭 감긴 그뚠이',
      },
    ],
  },
  investment: {
    basis: '1년 결산 · 회수한 돈과 남은 가치에서 지출을 뺐어요.',
    closing: '유일하게 늘어난 건 이자와 헬스장까지의 심리적 거리.',
    entries: [
      {
        id: 'server', name: '작업용 장비', expected: 6000000, actual: -3200000,
        detail: '장비값 500만 원 · 1년 뒤 중고가 180만 원',
        excuse: '일은 그대로인데 게임은 안 끊겨요.',
        alt: '새 컴퓨터 옆에서 게임하는 그뚠이',
      },
      {
        id: 'friend', name: '친구의 두 번째 가게', expected: 15000000, actual: -5000000,
        detail: '500만 원 출자 · 폐업 정산금 0원',
        excuse: '통화 연결음만 끝까지 들어 봤어요.',
        alt: '연락이 끊긴 휴대폰을 바라보는 그뚠이',
      },
      {
        id: 'tip', name: '귀가 솔깃했던 주식', expected: 2000000, actual: -630000,
        detail: '원금 100만 원 · 기대 수익률 200%, 매도 손실 63%',
        excuse: '바닥인 줄 알았는데 지하가 있더군요.',
        alt: '빨간 하락 그래프에 놀란 그뚠이',
      },
      {
        id: 'course', name: '부자 되는 강의', expected: 5000000, actual: -990000,
        detail: '수강료 99만 원 · 배운 걸로 번 돈 0원',
        excuse: '강사님은 확실히 자유로워지셨어요.',
        alt: '수료증을 들고 빈 지갑을 터는 그뚠이',
      },
      {
        id: 'savings', name: '꼬박꼬박 예금', expected: 35000, actual: 35000,
        detail: '100만 원을 1년 넣고 세전 이자 3만 5천 원',
        excuse: '제가 손도 안 댄 게 제일 잘됐어요.',
        alt: '돼지저금통과 동전을 안고 감격한 그뚠이',
      },
      {
        id: 'gym', name: '체력에 투자', expected: 1200000, actual: -600000,
        detail: '연간 회원권 60만 원 · 세 번 출석, 한 번에 20만 원',
        excuse: '운동복은 매주 빨았어요.',
        alt: '덤벨 하나를 힘겹게 들어 올리는 그뚠이',
      },
    ],
  },
  sponsorship: {
    basis: '1년간 받은 현금 · 선물과 식사, 환불액은 합계에서 뺐어요.',
    closing: '통장에 안 찍힌 밥 한 끼까지, 정말 고맙습니다.',
    entries: [
      {
        id: 'live', name: '첫 라이브 방송', expected: 1000000, actual: 12000,
        detail: '두 시간 생방송 · 세 분이 보내 주신 1만 2천 원',
        excuse: '첫 후원 소리에 마이크를 떨어뜨렸어요.',
        alt: '마이크 앞에서 두 손을 모은 그뚠이',
      },
      {
        id: 'lunch', name: '친구의 응원', expected: 500000, actual: 0,
        detail: '송금 대신 따끈한 국밥 한 그릇',
        excuse: '특으로 시켜도 된댔어요. 진짜 친구죠.',
        alt: '뜨끈한 국밥을 받아 든 그뚠이',
      },
      {
        id: 'crowd', name: '첫 모금 프로젝트', expected: 10000000, actual: 0,
        detail: '달성률 3% · 목표 미달로 30만 원 전액 환불',
        excuse: '마음은 받았고 돈은 돌려드렸어요.',
        alt: '동전 두 개가 든 모금함을 안은 그뚠이',
      },
      {
        id: 'grant', name: '창업 지원사업', expected: 50000000, actual: 0,
        detail: '사업계획서 48쪽 · 서류 심사 탈락',
        excuse: '제본은 기가 막혔는데 말이에요.',
        alt: '반려된 서류 뭉치를 들고 있는 그뚠이',
      },
      {
        id: 'gift', name: '팬이 보낸 선물', expected: 1800000, actual: 0,
        detail: '노트북 살 돈 대신 비타민 음료 한 상자',
        excuse: '노트북보다 제가 먼저 충전됐어요.',
        alt: '음료수 선물 상자를 받은 그뚠이',
      },
      {
        id: 'members', name: '꾸준한 정기 후원', expected: 3000000, actual: 988000,
        detail: '한 번에 9,500원씩 · 한 해 동안 104번',
        excuse: '104번이나 제 편이 되어 주셨네요.',
        alt: '하트가 붙은 후원 봉투들을 안은 그뚠이',
      },
    ],
  },
};
