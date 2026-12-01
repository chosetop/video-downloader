"""Run with yt-dlp's Python interpreter; never reads the user's keychain."""
import importlib.util
from pathlib import Path
from subprocess import CompletedProcess
from unittest.mock import Mock, patch

from yt_dlp import cookies
from yt_dlp.globals import plugin_dirs
from yt_dlp.plugins import load_all_plugins


root = Path(__file__).resolve().parent / 'egolite-plugins'
plugin_dirs.value = [str(root)]
original = Mock(return_value=b'other-browser-password')
with patch.object(cookies, '_get_mac_keyring_password', original):
    load_all_plugins()
    reader = cookies._get_mac_keyring_password
    assert reader is not original, 'yt-dlp did not load the bundled ego lite adapter'
    logger = Mock()
    with patch('subprocess.run', return_value=CompletedProcess([], 0, b'fixture-password\n')) as run:
        assert reader('Chromium', logger) == b'fixture-password'
        assert run.call_args.args[0] == [
            '/usr/bin/security', 'find-generic-password', '-w',
            '-a', 'ego', '-s', 'ego safe storage',
        ]
        assert reader('Chrome', logger) == b'other-browser-password'
        assert run.call_count == 1
    with patch('subprocess.run', return_value=CompletedProcess([], 1, b'')):
        assert reader('Chromium', logger) is None
        logger.warning.assert_called_once_with('find-generic-password failed for ego lite')

print('yt-dlp plugin discovery, ego lite keychain mapping, other browsers, and denied access passed.')
