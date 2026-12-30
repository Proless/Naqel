# Has yt-dlp ask Naqel for room before it downloads a video, as the folder it downloads into may be on a small disk that
# other transfers use too: a plugin of yt-dlp's own, run with --use-postprocessor "NaqelRoom:when=before_dl;answers=<folder>".
# It prints how much the video needs there at most, and waits for the answer: a file Naqel puts into that folder, empty
# once there's room, or else with why this video is passed over.
import json
import os
import time

from yt_dlp.networking import HEADRequest
from yt_dlp.postprocessor.common import PostProcessor
from yt_dlp.utils import ExtractorError


class NaqelRoomPP(PostProcessor):
    def __init__(self, downloader=None, answers=''):
        super().__init__(downloader)
        self._answers = answers
        self._asked = 0

    def run(self, info):
        folder = os.path.join(self._downloader.params['paths']['home'], self._answers)
        self._asked += 1
        answer = os.path.join(folder, str(self._asked))
        self._downloader.to_stdout('[naqel-room] ' + json.dumps({'answer': self._asked, 'needs': self._needs(info)}))
        refusal = self._read(answer, folder)
        if refusal:
            raise ExtractorError(refusal, expected=True)
        return [], info

    def _read(self, answer, folder):
        while True:
            try:
                with open(answer, encoding='utf-8') as file:
                    return file.read()
            except (FileNotFoundError, PermissionError):
                # Not there yet, or only just: Windows lets nobody read it for a moment
                if not os.path.isdir(folder):
                    # Naqel is gone, or began anew
                    raise SystemExit(1)
                time.sleep(0.1)

    # How many bytes the video has in the folder at most, or None where nothing says how large it is
    def _needs(self, info):
        formats = info.get('requested_formats') or [info]
        sizes = [each.get('filesize') or each.get('filesize_approx') for each in formats]
        # A file as it is, whose size only its server knows
        whole = len(formats) == 1 and formats[0].get('protocol') in ('http', 'https')
        if whole and not sizes[0]:
            sizes = [self._length_of(formats[0])]
        if not all(sizes):
            return None
        size = sum(sizes)
        start, end, duration = info.get('section_start'), info.get('section_end'), info.get('duration')
        if start is not None or end is not None:
            if not duration:
                return None
            size = size * max(0, min(end or duration, duration) - (start or 0)) / duration
        # What joins, converts or adds to it writes another file beside it, before it deletes the first
        again = not whole or any(self._downloader._pps.get(when) for when in ('post_process', 'after_move'))
        return int(size * 2 if again else size)

    def _length_of(self, format):
        try:
            with self._downloader.urlopen(HEADRequest(format['url'], headers=format.get('http_headers') or {})) as response:
                return int(response.headers.get('Content-Length') or 0)
        except Exception:
            # Then nothing says it
            return 0
