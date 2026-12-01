"""Douyin web request signing; based on yt-dlp PR #17826 (Unlicense)."""
import hashlib
import time
from urllib.parse import urlencode

from yt_dlp.extractor.tiktok import DouyinIE as BaseDouyinIE
from yt_dlp.utils import ExtractorError, int_or_none, url_or_none


class DouyinIE(BaseDouyinIE, plugin_name='videodownloader'):
    @staticmethod
    def _add_separate_audio(result, video):
        audio_formats = []
        for index, audio in enumerate(video.get('bit_rate_audio') or []):
            meta = audio.get('audio_meta') or {}
            for source, url in (meta.get('url_list') or {}).items():
                if not url_or_none(url):
                    continue
                audio_formats.append({
                    'format_id': f'audio-{index}-{source}', 'url': url,
                    'ext': 'm4a', 'vcodec': 'none',
                    'abr': int_or_none(meta.get('bitrate'), scale=1000),
                    'filesize': int_or_none(meta.get('size')),
                })
        if not audio_formats:
            return
        separate_video_urls = set()
        if video.get('format') == 'dash':
            for key in ('play_addr', 'play_addr_h264', 'play_addr_265', 'play_addr_bytevc1'):
                separate_video_urls.update((video.get(key) or {}).get('url_list') or [])
        for rate in video.get('bit_rate') or []:
            if rate.get('format') == 'dash':
                separate_video_urls.update((rate.get('play_addr') or {}).get('url_list') or [])
        for fmt in result['formats']:
            if fmt['url'] in separate_video_urls:
                fmt['acodec'] = 'none'
        result['formats'].extend(audio_formats)

    def _real_extract(self, url):
        video_id = self._match_id(url)
        cookies = self._get_cookies(self._WEBPAGE_HOST)
        uifid = next((cookies[name].value for name in (
            'uifid', 'uifid_temp', 'uifidtemp', 'UIFID', 'UIFID_TEMP', 'UIFIDTEMP',
        ) if name in cookies), None)
        if not uifid:
            raise ExtractorError('请先在系统默认浏览器打开这条抖音视频，完成网页验证后重试。', expected=True)
        timestamp = str(int(time.time()))
        query = {'aweme_id': video_id, 'aid': 6383, 'uifid': uifid, 'timestamp': timestamp}
        signature = hashlib.md5(
            f'{uifid}_{timestamp}_A96D855A08C0A9707F8BEF0D9A527E4E_{urlencode(query)}'.encode(),
        ).hexdigest()
        query['x-secsdk-web-signature'] = signature
        response = self._download_json(
            'https://www.douyin.com/aweme/v1/web/aweme/detail/', video_id,
            query=query, headers={'Referer': self._WEBPAGE_HOST},
        )
        detail = response.get('aweme_detail')
        if not isinstance(detail, dict):
            raise ExtractorError('抖音没有返回这条作品的视频信息，请确认作品在浏览器中可以播放。', expected=True)
        result = self._parse_aweme_video_app(detail)
        self._add_separate_audio(result, detail.get('video') or {})
        return {**result, 'http_headers': {'Referer': self._WEBPAGE_HOST}}
