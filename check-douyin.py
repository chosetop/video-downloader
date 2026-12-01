"""Check the signed request with fixture cookies; no network or keychain access."""
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

from yt_dlp import YoutubeDL
from yt_dlp.globals import plugin_dirs
from yt_dlp.plugins import load_all_plugins
from yt_dlp.utils import ExtractorError


plugin_dirs.value = [str(Path(__file__).resolve().parent / 'download-plugins')]
load_all_plugins()
from yt_dlp.extractor.tiktok import DouyinIE

assert DouyinIE.PLUGIN_NAME == 'videodownloader'
video_id = '7698381168520989978'
url = f'https://www.douyin.com/video/{video_id}'
with YoutubeDL({'quiet': True}) as ydl:
    ie = DouyinIE(ydl)
    ie._get_cookies = Mock(return_value={'UIFID_TEMP': SimpleNamespace(value='fixture-uifid')})
    ie._download_json = Mock(return_value={'aweme_detail': {'aweme_id': video_id}})
    ie._parse_aweme_video_app = Mock(return_value={'id': video_id, 'formats': []})
    with patch('time.time', return_value=1700000000):
        result = ie._real_extract(url)
    request = ie._download_json.call_args
    assert request.args == ('https://www.douyin.com/aweme/v1/web/aweme/detail/', video_id)
    assert request.kwargs['query'] == {
        'aweme_id': video_id, 'aid': 6383, 'uifid': 'fixture-uifid', 'timestamp': '1700000000',
        'x-secsdk-web-signature': '100fef8ccdb908c73718b78397c00ae5',
    }
    assert request.kwargs['headers']['Referer'] == 'https://www.douyin.com/'
    assert result['http_headers']['Referer'] == 'https://www.douyin.com/'
    ie._parse_aweme_video_app.assert_called_once_with({'aweme_id': video_id})

    ie._get_cookies.return_value = {}
    ie._download_json.reset_mock()
    try:
        ie._real_extract(url)
        raise AssertionError('Missing verification cookies must fail clearly')
    except ExtractorError as error:
        assert error.expected
    ie._download_json.assert_not_called()

    ie._get_cookies.return_value = {'UIFID': SimpleNamespace(value='fixture-uifid')}
    ie._download_json.return_value = {'status_code': 0}
    try:
        ie._real_extract(url)
        raise AssertionError('Missing video information must fail clearly')
    except ExtractorError as error:
        assert error.expected

formats = {'formats': [
    {'url': 'https://example.com/dash-video', 'acodec': 'aac'},
    {'url': 'https://example.com/muxed-video', 'acodec': 'aac'},
]}
DouyinIE._add_separate_audio(formats, {
    'format': 'dash', 'play_addr': {'url_list': ['https://example.com/dash-video']},
    'bit_rate': [{'format': 'mp4', 'play_addr': {'url_list': ['https://example.com/muxed-video']}}],
    'bit_rate_audio': [{'audio_meta': {
        'bitrate': 193000, 'size': 1000,
        'url_list': {'main_url': 'https://example.com/audio', 'backup_url': 'invalid'},
    }}],
})
assert formats['formats'][0]['acodec'] == 'none'
assert formats['formats'][1]['acodec'] == 'aac'
assert formats['formats'][2] == {
    'format_id': 'audio-0-main_url', 'url': 'https://example.com/audio',
    'ext': 'm4a', 'vcodec': 'none', 'abr': 193, 'filesize': 1000,
}
unchanged = {'formats': [{'url': 'https://example.com/video', 'acodec': 'aac'}]}
DouyinIE._add_separate_audio(unchanged, {'format': 'mp4'})
assert len(unchanged['formats']) == 1 and unchanged['formats'][0]['acodec'] == 'aac'

print('Signed requests, Referer, error handling, separate audio, and muxed videos passed.')
