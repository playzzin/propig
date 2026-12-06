'use client';

import { DesktopSession } from '@/components/desktop/DesktopSession';
import DesktopTodoWidget, { LocalDesktopTodoWidget, OfflineDesktopTodoWidget } from '../_components/DesktopTodoWidget';

export default function PropigDesktopTodoPage() {
  return <DesktopSession localWorkspace={({ uid, authenticated }) => <LocalDesktopTodoWidget uid={uid} authenticated={authenticated} />}
    offlineTodo={uid => <OfflineDesktopTodoWidget key={uid} uid={uid} />}>
    {() => <DesktopTodoWidget />}
  </DesktopSession>;
}
