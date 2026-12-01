"""Use ego lite's own macOS keychain item for its Chromium cookie database."""
import subprocess

from yt_dlp import cookies


_original_password = cookies._get_mac_keyring_password


def _ego_password(browser_keyring_name, logger):
    if browser_keyring_name != 'Chromium':
        return _original_password(browser_keyring_name, logger)
    # ego lite 0.6.2 uses this case-sensitive service name, unlike Chromium.
    result = subprocess.run(
        ['/usr/bin/security', 'find-generic-password', '-w',
         '-a', 'ego', '-s', 'ego safe storage'],
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
    )
    if result.returncode:
        logger.warning('find-generic-password failed for ego lite')
        return None
    return result.stdout.rstrip(b'\n')


# Only this app's ego lite download invokes yt-dlp with this plugin directory.
# Private yt-dlp hook: recheck this adapter when upgrading yt-dlp's cookie reader.
cookies._get_mac_keyring_password = _ego_password
