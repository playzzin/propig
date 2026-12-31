// This WebView can propose a selection, never play it or issue remote commands.
if (window === window.top && location.protocol === 'https:' &&
    ['www.youtube.com','m.youtube.com','youtube.com','music.youtube.com'].includes(location.hostname)) {
  window.addEventListener('click', event => {
    if (!event.isTrusted || event.button !== 0) return;
    const path=event.composedPath();
    const link=path.find(node=>node instanceof HTMLAnchorElement && node.href);
    const row=path.find(node=>node.matches?.('ytd-video-renderer,ytmusic-responsive-list-item-renderer,ytd-compact-video-renderer'));
    const choice=link || row?.querySelector('a[href^="/watch?"]');
    if(!choice || (!link && !path.some(node=>node.matches?.('ytmusic-play-button-renderer'))))return;
    const url=new URL(choice.href);
    if(url.pathname!=='/watch' && !/^\/(shorts|live)\//.test(url.pathname))return;
    event.preventDefault();
    event.stopImmediatePropagation();
    const title=row?.querySelector('#video-title,.title a')?.textContent || choice.title ||
      choice.textContent || choice.getAttribute('aria-label') || '';
    window.chrome.webview.postMessage({link:choice.href,title:title.trim().slice(0,180)});
  },true);
}
