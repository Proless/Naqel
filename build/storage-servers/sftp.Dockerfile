# An SSH server with SFTP, whose user me signs in with the password secret or the key it made, /key
FROM alpine:3.21
RUN apk add --no-cache openssh-server openssh-sftp-server openssh-keygen \
    && ssh-keygen -A \
    && adduser -D me && echo 'me:secret' | chpasswd \
    && mkdir -p /home/me/.ssh /home/me/upload && ssh-keygen -q -t ed25519 -N '' -C e2e -f /key \
    && cp /key.pub /home/me/.ssh/authorized_keys && chown -R me:me /home/me && chmod 700 /home/me/.ssh
CMD ["/usr/sbin/sshd", "-D", "-e"]
