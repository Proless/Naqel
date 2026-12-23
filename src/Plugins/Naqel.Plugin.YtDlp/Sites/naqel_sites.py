# Has yt-dlp say which links it knows, for Naqel to give it those: a plugin of yt-dlp's own, which answers the link
# naqel:sites with each site's name and the patterns (Python regular expressions) of its links, asking nothing of the
# network. Left out are the sites yt-dlp knows only to turn them away, those it says are broken, and its look at any
# page, which would take every link.
from yt_dlp.extractor.common import InfoExtractor


class NaqelSitesIE(InfoExtractor):
    _VALID_URL = r'naqel:sites$'

    def _real_extract(self, url):
        from yt_dlp.extractor import gen_extractor_classes
        sites = []
        for site in gen_extractor_classes():
            patterns = getattr(site, '_VALID_URL', None)
            if site.IE_NAME in ('generic', 'Piracy') or site is type(self) or not patterns or not site.working():
                continue
            sites.append({'name': site.IE_NAME, 'patterns': [patterns] if isinstance(patterns, str) else list(patterns)})
        return {'_type': 'playlist', 'id': 'sites', 'title': 'sites', 'entries': [], 'sites': sites}
