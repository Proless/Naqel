# A Samba server, whose user me signs in with the password secret to the share media, and to sealed, the same encrypted.
# What it makes, anyone can change, so tests can delete it from outside
FROM alpine:3.21
RUN apk add --no-cache samba-server samba-common-tools \
    && adduser -D me && mkdir /media/share && chown me /media/share \
    && printf '%s\n' '[global]' 'server role = standalone server' 'server min protocol = SMB2_02' 'map to guest = never' \
        'force create mode = 0666' 'force directory mode = 0777' \
        '[media]' 'path = /media/share' 'read only = no' 'valid users = me' \
        '[sealed]' 'path = /media/share' 'read only = no' 'valid users = me' 'smb encrypt = required' > /etc/samba/smb.conf \
    && printf 'secret\nsecret\n' | smbpasswd -a -s me
CMD ["smbd", "--foreground", "--no-process-group", "--debug-stdout"]
