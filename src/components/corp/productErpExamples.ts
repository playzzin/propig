export const ERP_ORDER_NUMBER = 'ORD-042';

const images = '/images/corp/products/web-stories';

export const ERP_DEMO_EXAMPLES = {
  'project-web': {
    screen: 'orders', label: '웹 주문', image: `${images}/erp-orders.webp`,
    alt: '그뚠이가 주문을 승인하고 민트색 상자에 송장을 붙인다.',
  },
  'project-app': {
    screen: 'inventory', label: '앱 출고', image: `${images}/erp-inventory.webp`,
    alt: '그뚠이가 상자를 출고 카트에 올리고 스캔 완료 화면을 보여 준다.',
  },
  'project-erp': {
    screen: 'settlement', label: 'ERP 정산', image: `${images}/erp-settlement.webp`,
    alt: '주문과 출고 및 정산이 맞아떨어지자 그뚠이가 커피잔을 들어 올린다.',
  },
} as const;

export type ErpDemo = (typeof ERP_DEMO_EXAMPLES)[keyof typeof ERP_DEMO_EXAMPLES];
