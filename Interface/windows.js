// Leave the OS control box clear even when WebView2 is zoomed out.
window.chrome?.webview?.addEventListener('message', ({data}) => {
    if (data.type !== 'frame') return;
    const style = document.documentElement.style;
    style.setProperty('--caption-height', data.top + 'px');
    style.setProperty('--caption-right', Math.max(180, data.right + 8) + 'px');
});
