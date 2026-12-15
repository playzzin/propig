import type { PartnershipChapterId } from './PartnershipHubExperience';

export interface LedgerEntry {
  id: string;
  name: string;
  expected: number;
  actual: number;
  detail: string;
  excuse: string;
  pitch: string;
  hopeAlt: string;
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
        pitch: '가게 열쇠는 내 손에. 이제 건물만 사면 돼요.',
        hopeAlt: '열쇠를 흔들며 손님을 반기는 그뚠이',
        alt: '손님이 떠난 가게에서 빈 금고를 보는 그뚠이',
      },
      {
        id: 'ice', name: '무인 아이스크림점', expected: 3000000, actual: 270000,
        detail: '남은 돈 42만 원 중 분실 재고가 15만 원',
        excuse: '무인인데 제가 종일 녹화 영상을 봐요.',
        pitch: '무인이면 저는 집에서 쉬어도 되죠?',
        hopeAlt: '아이스크림을 든 무인 매장 주인',
        alt: '아이스크림이 녹는 줄도 모르고 CCTV를 보는 주인',
      },
      {
        id: 'order', name: '온라인 소품점', expected: 2000000, actual: 0,
        detail: '첫 주문 1건 · 가족 할인으로 전액 환불',
        excuse: '엄마, 별 다섯 개는 남겨 주고 가.',
        pitch: '드디어 첫 주문! 단골 냄새가 납니다.',
        hopeAlt: '첫 주문을 선물처럼 포장한 그뚠이',
        alt: '하트가 붙은 택배가 돌아오자 실망한 그뚠이',
      },
      {
        id: 'delivery', name: '퇴근 후 배달', expected: 4000000, actual: 1860000,
        detail: '월 480건 · 기름값과 정비비 30만 원 차감',
        excuse: '무릎은 아직 견적을 안 받아 봤어요.',
        pitch: '계단이요? 운동도 하고 돈도 벌죠.',
        hopeAlt: '배달 가방을 메고 계단 앞에서 엄지를 든 그뚠이',
        alt: '배달을 마치고 계단에 앉아 무릎을 감싼 그뚠이',
      },
      {
        id: 'goods', name: '그뚠이 인형 공방', expected: 10000000, actual: -1480000,
        detail: '샘플·금형비 150만 원에 판매 마진 2만 원',
        excuse: '재고 두 박스가 저를 빤히 봐요.',
        pitch: '이 얼굴이면 품절은 시간문제죠.',
        hopeAlt: '자기 얼굴을 본뜬 인형을 자랑하는 그뚠이',
        alt: '팔리지 않은 인형에 파묻힌 그뚠이',
      },
      {
        id: 'erp', name: '업무 관리 프로그램', expected: 7000000, actual: 0, even: true,
        detail: '첫 달 이용료 36만 원과 서버비가 똑같아요.',
        excuse: '서버는 살았고요. 저는 배달 갑니다.',
        pitch: '이제 자는 동안에도 돈이 들어옵니다.',
        hopeAlt: '서버 옆에서 프로그램을 완성한 그뚠이',
        alt: '텅 빈 지갑을 들고 배달에 나서는 그뚠이',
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
        pitch: '한 장에 한 통씩만 와도 전화기 터져요.',
        hopeAlt: '길모퉁이에서 전단지를 내미는 그뚠이',
        alt: '바람에 흩날리는 전단지를 놓친 그뚠이',
      },
      {
        id: 'video', name: '직접 찍은 짧은 영상', expected: 3000000, actual: 0,
        detail: '조회 목표 100만 회 · 실제 312회, 주문 0건',
        excuse: '156번쯤은 제가 편집 확인한 거예요.',
        pitch: '이 정도 각도면 백만은 나오겠는데요?',
        hopeAlt: '조명 앞에서 직접 광고를 찍는 그뚠이',
        alt: '휴대폰을 들여다보며 축 처진 그뚠이',
      },
      {
        id: 'cat', name: '동네 소식지', expected: 500000, actual: -50000,
        detail: '단골 목표 50명 · 매일 찾아오는 고양이 한 마리',
        excuse: '얘는 밥값도 제가 내요.',
        pitch: '오늘부터 이 골목 단골은 다 제 겁니다.',
        hopeAlt: '확성기로 동네 가게를 홍보하는 그뚠이',
        alt: '유일하게 찾아온 고양이를 먹이는 그뚠이',
      },
      {
        id: 'search', name: '검색어 광고', expected: 2000000, actual: -470000,
        detail: '클릭 940회 × 500원 · 결제 완료 0건',
        excuse: '다들 장바구니 구경을 좋아하시네요.',
        pitch: '클릭 소리가 돈 들어오는 소리 같아요.',
        hopeAlt: '돋보기로 상품 가득한 카트를 살피는 그뚠이',
        alt: '돋보기로 텅 빈 카트를 들여다보는 그뚠이',
      },
      {
        id: 'review', name: '체험단 10명', expected: 800000, actual: -300000,
        detail: '샘플·배송비 30만 원 · 후기 3개, 평점 2.7',
        excuse: '배송 상자는 다들 칭찬해 주셨어요.',
        pitch: '별 다섯 개 받을 준비 끝났습니다.',
        hopeAlt: '케이크와 포장 상자를 자랑하는 그뚠이',
        alt: '별 모양 과자 하나를 들고 당황한 그뚠이',
      },
      {
        id: 'banner', name: '골목 현수막', expected: 600000, actual: 20000,
        detail: '정식 게시료 8만 원 · 단체 주문 마진 10만 원',
        excuse: '철거하던 날 드디어 전화가 왔어요.',
        pitch: '저 현수막, 옆 동네에서도 보이겠죠?',
        hopeAlt: '골목에 현수막을 거는 그뚠이',
        alt: '내린 현수막에 둘둘 감겨 전화를 받는 그뚠이',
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
        pitch: '작업 속도 두 배면 매출도 두 배죠.',
        hopeAlt: '새 컴퓨터를 선보이는 그뚠이',
        alt: '최신 장비 앞에서 게임에 빠진 그뚠이',
      },
      {
        id: 'friend', name: '친구의 두 번째 가게', expected: 15000000, actual: -5000000,
        detail: '500만 원 출자 · 폐업 정산금 0원',
        excuse: '통화 연결음만 끝까지 들어 봤어요.',
        pitch: '친구 따라 2호점. 3호점은 제 몫이죠.',
        hopeAlt: '식당 앞에서 친구와 악수하는 그뚠이',
        alt: '문 닫은 식당 앞에서 연결되지 않는 전화를 든 그뚠이',
      },
      {
        id: 'tip', name: '귀가 솔깃했던 주식', expected: 2000000, actual: -630000,
        detail: '원금 100만 원 · 기대 수익률 200%, 매도 손실 63%',
        excuse: '바닥인 줄 알았는데 지하가 있더군요.',
        pitch: '여기서 세 배 간대요. 아는 분의 아는 분이.',
        hopeAlt: '오르는 주가를 보며 신난 그뚠이',
        alt: '급락한 주가에 머리를 감싼 그뚠이',
      },
      {
        id: 'course', name: '부자 되는 강의', expected: 5000000, actual: -990000,
        detail: '수강료 99만 원 · 배운 걸로 번 돈 0원',
        excuse: '강사님은 확실히 자유로워지셨어요.',
        pitch: '마지막 강의만 들으면 경제적 자유!',
        hopeAlt: '돈 버는 강의를 열심히 듣는 그뚠이',
        alt: '수료증과 빈 지갑을 든 그뚠이',
      },
      {
        id: 'savings', name: '꼬박꼬박 예금', expected: 35000, actual: 35000,
        detail: '100만 원을 1년 넣고 세전 이자 3만 5천 원',
        excuse: '제가 손도 안 댄 게 제일 잘됐어요.',
        pitch: '딱 1년, 손 안 대고 참아 봅니다.',
        hopeAlt: '돼지저금통에 동전을 넣는 그뚠이',
        alt: '작은 이자에 감격해 저금통을 안은 그뚠이',
      },
      {
        id: 'gym', name: '체력에 투자', expected: 1200000, actual: -600000,
        detail: '연간 회원권 60만 원 · 세 번 출석, 한 번에 20만 원',
        excuse: '운동복은 매주 빨았어요.',
        pitch: '일단 1년 끊으면 매일 가게 되죠.',
        hopeAlt: '헬스장에서 팔 근육을 뽐내는 그뚠이',
        alt: '작은 덤벨 하나에 땀을 쏟는 그뚠이',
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
        pitch: '첫 방송 기념으로 통장도 열어 놨어요.',
        hopeAlt: '생방송 마이크 앞에서 두 손을 모은 그뚠이',
        alt: '첫 후원에 놀라 마이크를 떨어뜨리는 그뚠이',
      },
      {
        id: 'lunch', name: '친구의 응원', expected: 500000, actual: 0,
        detail: '송금 대신 따끈한 국밥 한 그릇',
        excuse: '특으로 시켜도 된댔어요. 진짜 친구죠.',
        pitch: '친구가 오늘 크게 한턱낸답니다.',
        hopeAlt: '친구가 내민 봉투를 기대하는 그뚠이',
        alt: '봉투 대신 뜨끈한 국밥을 받은 그뚠이',
      },
      {
        id: 'crowd', name: '첫 모금 프로젝트', expected: 10000000, actual: 0,
        detail: '달성률 3% · 목표 미달로 30만 원 전액 환불',
        excuse: '마음은 받았고 돈은 돌려드렸어요.',
        pitch: '이 모금함, 하나 더 준비할까요?',
        hopeAlt: '가득 찬 모금함을 안고 웃는 그뚠이',
        alt: '모금액을 돌려주고 빈 모금함을 안은 그뚠이',
      },
      {
        id: 'grant', name: '창업 지원사업', expected: 50000000, actual: 0,
        detail: '사업계획서 48쪽 · 서류 심사 탈락',
        excuse: '제본은 기가 막혔는데 말이에요.',
        pitch: '계획서 두께만 보면 제가 대상입니다.',
        hopeAlt: '두꺼운 사업계획서를 내미는 그뚠이',
        alt: '반려된 계획서를 품에 안은 그뚠이',
      },
      {
        id: 'gift', name: '팬이 보낸 선물', expected: 1800000, actual: 0,
        detail: '노트북 살 돈 대신 비타민 음료 한 상자',
        excuse: '노트북보다 제가 먼저 충전됐어요.',
        pitch: '이 크기, 이 무게… 노트북이네요!',
        hopeAlt: '선물 상자의 리본을 풀어 보는 그뚠이',
        alt: '비타민 음료 상자를 열고 한 병을 마시는 그뚠이',
      },
      {
        id: 'members', name: '꾸준한 정기 후원', expected: 3000000, actual: 988000,
        detail: '한 번에 9,500원씩 · 한 해 동안 104번',
        excuse: '104번이나 제 편이 되어 주셨네요.',
        pitch: '다음 달에도 저를 기억해 주실까요?',
        hopeAlt: '우편함에서 하트 편지를 꺼내는 그뚠이',
        alt: '하트가 붙은 후원 편지들을 꼭 끌어안은 그뚠이',
      },
    ],
  },
};
