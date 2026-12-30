# Has yt-dlp say what Naqel asks it about itself: a plugin of yt-dlp's own, which asks nothing of the network. The link
# naqel:sites answers which links yt-dlp knows, for Naqel to give it those: each site's name and the patterns (Python
# regular expressions) of its links; and which sites it can sign in to with a user name and a password: the name yt-dlp
# looks them up by, and the hosts its test links to them are at. naqel:nothing answers nothing, for a run that's only to
# read a browser's cookies. Left out are the sites yt-dlp knows only to turn them away, those it says are broken, and its
# look at any page, which would take every link.
from yt_dlp.extractor.common import InfoExtractor


class NaqelNothingIE(InfoExtractor):
    _VALID_URL = r'naqel:nothing$'

    def _real_extract(self, url):
        return {'_type': 'playlist', 'id': 'nothing', 'title': 'nothing', 'entries': []}


class NaqelSitesIE(InfoExtractor):
    _VALID_URL = r'naqel:sites$'

    def _real_extract(self, url):
        import urllib.parse

        from yt_dlp.extractor import gen_extractor_classes
        sites = []
        logins = {}
        for site in gen_extractor_classes():
            patterns = getattr(site, '_VALID_URL', None)
            if site.IE_NAME in ('generic', 'Piracy') or site.__module__ == __name__ or not patterns or not site.working():
                continue
            sites.append({'name': site.IE_NAME, 'patterns': [patterns] if isinstance(patterns, str) else list(patterns)})
            # YouTube has a sign-in, but only to say that it takes cookies alone
            machine = getattr(site, '_NETRC_MACHINE', None)
            if not machine or machine == 'youtube' or getattr(site, 'real_class', site)._perform_login is InfoExtractor._perform_login:
                continue
            hosts = {urllib.parse.urlparse(test['url']).hostname or '' for test in site.get_testcases(include_onlymatching=True)}
            logins.setdefault(machine, set()).update(host for host in hosts if '.' in host and not host.endswith('.onion'))
        return {
            '_type': 'playlist', 'id': 'sites', 'title': 'sites', 'entries': [], 'sites': sites,
            'logins': [{'machine': machine, 'hosts': sorted(hosts)} for machine, hosts in sorted(logins.items()) if hosts],
        }
