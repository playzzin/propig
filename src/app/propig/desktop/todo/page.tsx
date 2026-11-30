'use client';

import { DesktopSession } from '@/components/desktop/DesktopSession';
import DesktopTodoWidget, { OfflineDesktopTodoWidget } from '../_components/DesktopTodoWidget';

export default function PropigDesktopTodoPage() {
  return <DesktopSession offlineTodo={uid => <OfflineDesktopTodoWidget key={uid} uid={uid} />}>
    {() => <DesktopTodoWidget />}
  </DesktopSession>;
}
