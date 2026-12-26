# Apache as a WebDAV server of the folder /dav, without a password. It takes files of any size, which it doesn't unless
# told. Not the Alpine image, which can't open the database for its locks
FROM httpd:2.4
RUN mkdir /dav && chown www-data /dav && printf '%s\n' \
    'LoadModule dav_module modules/mod_dav.so' \
    'LoadModule dav_fs_module modules/mod_dav_fs.so' \
    'ServerName webdav' 'User www-data' 'DavLockDB /tmp/dav-locks' 'DocumentRoot /dav' 'LimitRequestBody 0' \
    '<Directory /dav>' 'Require all granted' 'Dav On' '</Directory>' >> conf/httpd.conf
