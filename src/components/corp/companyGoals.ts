export const routes = [
  { id: 'success', label: '엑시트 성공 루트', icon: 'palm' },
  { id: 'reality', label: '현실 루트(잘 안되면)', icon: 'box' },
] as const;

export const lots = ['청연 ERP', '전국시스템', '그뚠앱', '그뚠스토리', '제품 패키지'];

export const companyGoals = [{
  number: '01',
  title: '엑시트',
  pitch: '서비스든 브랜드든 제품이든, 전부 팔고 은퇴합니다.',
  scenes: [
    { id: 'fork', route: null, ms: 4500, title: '앞면은 은퇴, 뒷면은 출근', line: '동전 한 번에 노후를 걸었습니다.', alt: '갈림길 이정표 앞에서 동전을 튕기는 그뚠이' },
    { id: 'sold', route: 'success', ms: 5300, title: '남김없이 팝니다', line: '마지막으로 도장까지 팔았습니다.', alt: '그뚠이가 다섯 매각 카드에 차례로 SOLD 도장을 찍는다.' },
    { id: 'deal', route: 'success', ms: 4000, title: '서명 한 번에 평생 휴가', line: '입금 소리에 허리부터 펴집니다.', alt: '계약서에 서명하자 휴대폰에 입금 알림이 뜬다.' },
    { id: 'paris', route: 'success', ms: 6200, title: '파리에서 뉴욕, 다시 몰디브', line: '출장 보고서 대신 사진 세 장 보냅니다.', alt: '세계 지도를 가로지르는 비행기와 그뚠이의 여행 사진들' },
    { id: 'villa', route: 'success', ms: 4300, title: '현관에서 수영장까지 2박 3일', line: '집 구경을 마치니 머리가 하얘졌습니다.', alt: '흰 머리에 안경을 쓴 시니어 그뚠이가 거대한 저택의 열쇠를 든다.' },
    { id: 'pool', route: 'success', ms: 4900, title: '그뚠 회장님, 오늘도 할 일이 없으십니다.', line: '그럼 내일 일정도 비워 주게.', alt: '집사가 지켜보는 수영장 옆 선베드에서 음료를 마시는 그뚠이' },
    { id: 'unsold', route: 'reality', ms: 5300, title: '잠깐, 동전이 뒷면이라면?', line: '문의 버튼이 고장 났나 봐요. 제가 눌러 봅니다.', alt: '다섯 매각 카드가 역순으로 거절되고 전화기를 바라보는 그뚠이' },
    { id: 'mail', route: 'reality', ms: 4200, title: '드디어 우편함에 한 통', line: '인수 제안인 줄 알고 양복까지 꺼냈습니다.', alt: '시니어 그뚠이가 우편함에서 정부지원금 안내 봉투를 꺼낸다.' },
    { id: 'hill', route: 'reality', ms: 4900, title: '다시 시작한 수집 사업', line: '오늘은 폐지, 내일은 이 동네 골판지 전부.', alt: '폐지를 산처럼 쌓은 리어카를 끌고 언덕을 오르는 그뚠이' },
    { id: 'scale', route: 'reality', ms: 4400, title: '이번에는 매각 성공', line: '한 장도 안 팔리던 기획서가 무게로 팔립니다.', alt: '고물상에서 폐지를 저울에 달고 오늘 수익을 확인하는 그뚠이' },
    { id: 'bench', route: 'reality', ms: 4900, title: '그래도 출근은 합니다. 길거리로.', line: '퇴근길 노을은 회장님 댁이랑 같은 겁니다.', alt: '노을 지는 편의점 앞 벤치에서 컵라면과 담배 한 대로 하루를 마친다.' },
    { id: 'together', route: null, ms: 0, title: '어느 쪽이든, 끝까지 갑니다.', line: '계획은 두 가지. 고집은 하나.', alt: '가운을 입은 그뚠이와 목장갑을 낀 그뚠이가 나란히 엄지를 든다.' },
  ],
}] as const;

export type Goal = typeof companyGoals[number];
export type Scene = Goal['scenes'][number];
