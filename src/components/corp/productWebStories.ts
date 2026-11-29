import type { ProductId } from './productCatalogData';

export const WEB_STORY_MS = 12_000;
export const WEB_STORY_CUTS = [0, 3000, 6000, 9000] as const;

type WebStoryShot = { label: string; line: string; alt: string };

export type WebStory = {
  id: 'pc-web' | 'mobile-web' | 'erp-settlement';
  label: string;
  productId: ProductId<'web-app'>;
  screen: 'orders' | 'inventory' | 'settlement';
  feature: string;
  title: string;
  premise: string;
  image: string;
  video: string;
  shots: readonly [WebStoryShot, WebStoryShot, WebStoryShot, WebStoryShot];
};

export const ERP_ORDER_NUMBER = 'ORD-042';

const directory = '/images/corp/products/web-stories';

export const WEB_STORIES = [
  {
    id: 'pc-web', label: '그뚠웹', title: '송장이 왜 날아와?',
    productId: 'web-product-starter', screen: 'orders', feature: '웹 주문 접수',
    premise: '커피 한 모금 마시려던 그뚠이에게 주문 알림이 들어옵니다. 웹에서 주문을 승인하고 출고할 상자에 송장을 붙입니다.',
    image: `${directory}/erp-orders.webp`, video: '/videos/corp/erp-orders.mp4',
    shots: [
      { label: '주문 도착', line: '커피 한 모금이면… 벌써 주문이?', alt: '그뚠이가 커피잔에 손을 뻗자 모니터의 주문 목록에 노란 알림이 들어온다.' },
      { label: '송장 폭주', line: '잠깐! 송장이 왜 날아와?', alt: '주문 화면 주변으로 노란 송장이 우수수 날아오르고 그뚠이가 두 손을 들어 놀란다.' },
      { label: '주문 승인', line: '승인! 이제 한 줄로 서 주세요.', alt: '그뚠이가 ERP 주문 화면의 초록색 확인 표시를 누르자 주문이 반듯하게 정리된다.' },
      { label: '출고 준비', line: '42번 상자, 출고 준비 끝!', alt: '그뚠이가 민트색 상자에 노란 송장을 붙이고 출고 확인 표시 앞에서 장난스럽게 경례한다.' },
    ],
  },
  {
    id: 'mobile-web', label: '그뚠앱', title: '제 소매는 재고가 아닙니다',
    productId: 'web-product-starter', screen: 'inventory', feature: '앱 재고·출고',
    premise: '웹에서 넘어온 주문의 상자를 앱으로 스캔합니다. 그뚠이가 먼저 찍은 바코드는 소매에 붙어 있었습니다.',
    image: `${directory}/erp-inventory.webp`, video: '/videos/corp/erp-inventory.mp4',
    shots: [
      { label: '스캔 준비', line: '42번 상자, 제가 데리러 왔어요!', alt: '창고에서 그뚠이가 바코드 스캔 앱을 켜고 민트색 상자를 향해 달려간다.' },
      { label: '소매 오인', line: '삑? 제 소매는 재고가 아닙니다.', alt: '그뚠이가 소매에 붙은 스티커를 비추자 휴대폰에 주황색 오류 표시가 뜬다.' },
      { label: '재고 확인', line: '이번엔 진짜. 재고 24개에서 22개!', alt: '그뚠이가 상자 옆에 쪼그려 앉아 올바른 바코드를 찍고 앱의 초록색 확인 표시를 본다.' },
      { label: '출고 완료', line: '출고 끝! 정산팀, 보냅니다.', alt: '그뚠이가 상자를 출고 카트에 올리고 휴대폰의 완료 화면을 뿌듯하게 들어 보인다.' },
    ],
  },
  {
    id: 'erp-settlement', label: 'ERP 정산', title: '4,500원 차액의 범인',
    productId: 'cy-integrated-suite', screen: 'settlement', feature: 'ERP 주문·출고 정산',
    premise: '그뚠이가 ERP에서 주문·출고·정산을 대조합니다. 커피잔 밑 영수증을 찾고 나서 차액이 맞아떨어집니다.',
    image: `${directory}/erp-settlement.webp`, video: '/videos/corp/erp-settlement.mp4',
    shots: [
      { label: '내역 대조', line: '42번, 주문이랑 출고부터 맞춰 보자.', alt: '그뚠이가 송장을 내려놓고 ERP 대시보드에서 주문, 출고, 정산 내역을 비교한다.' },
      { label: '차액 발견', line: '어라? 4,500원이 왜 더 있지?', alt: '정산표의 한 줄이 노랗게 켜지고 그뚠이의 눈이 커다란 돋보기 너머로 보인다.' },
      { label: '범인 발견', line: '커피값이었네. 주문 장부에서 빼야지!', alt: '그뚠이가 커피잔 밑에 붙은 작은 영수증을 떼고 웃는다.' },
      { label: '정산 완료', line: '차액 0원. 커피는 이제 제 돈으로!', alt: '주문, 상자, 정산 장부가 화면에서 초록색 체크 표시로 이어지고 그뚠이가 커피잔을 들어 올린다.' },
    ],
  },
] as const satisfies readonly WebStory[];
