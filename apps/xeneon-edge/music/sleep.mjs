// The bridge owns the countdown. MV3 sessions and temporary page IDs are not account identities.
export function createSleep(now = Date.now) {
  const catchUp = 120000;
  let plan, previous, stopping, owner, notice, sequence = 0;
  const known = key => /^[a-f0-9]{64}$/.test(key);
  function clear(reason) {
    if (plan && reason) notice = { id: ++sequence, reason, at: now() };
    if (!reason) notice = undefined;
    plan = previous = stopping = owner = undefined;
  }
  function set(value, state, scope) {
    if (value === 'cancel') { clear(); return true; }
    if (!state || ![15,30,60,'end'].includes(value) || scope === 'out') return false;
    if (value === 'end' && !(state.duration > 0)) return false;
    clear();
    owner = known(scope) ? scope : undefined;
    plan = value === 'end' ? { song: state.id } : { until: now() + value * 60000 };
    previous = state;
    return true;
  }
  function observe(scope) {
    if (!plan) return;
    if (scope === 'out') return clear('logout');
    if (known(scope)) {
      if (owner && owner !== scope) return clear('account');
      owner = scope;
    }
  }
  function expire() {
    if (plan?.until && now() > plan.until + catchUp) clear('expired');
  }
  function sample(state) {
    expire();
    if (!plan || !state) return;
    if (stopping) {
      if (!state.playing) return clear('paused');
      if (state.id !== stopping.id) return clear('changed');
      if (now() >= stopping.timeout) {
        // A lost pause packet must not cancel a timed pause while reconnection is still possible.
        if (!plan.until) return clear('unconfirmed');
        stopping = undefined;
      }
    }
    // An unsettled Music progress bar is not the end of a song.
    if (plan.song && !state.duration) return;
    const left = state.duration - state.position;
    if (plan.song && state.id !== plan.song && previous?.duration - previous?.position > 3) return clear('changed');
    const due = plan.until ? now() >= plan.until : state.id !== plan.song ||
      (previous?.position > state.position + 2 && previous.duration - previous.position <= 2) ||
      left <= .38;
    previous = state;
    if (!due && !stopping) return;
    if (!state.playing) return clear('paused');
    stopping ||= { id: state.id, timeout: now() + 3200 };
    return stopping.id;
  }
  return {
    clear, set, observe, sample, gone() { if (plan?.song) clear('gone'); },
    view() { expire(); return plan; },
    notice: () => notice && now() - notice.at < 300000 ? notice : undefined,
    fast: () => !!plan && (plan.song ? previous?.duration - previous?.position < 3 : plan.until - now() < 2000)
  };
}
