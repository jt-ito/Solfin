#!/bin/sh
# PostgreSQL refuses to run as root, so a container started as root drops to PUID:PGID first.
set -e
uid=${PUID:-1000} gid=${PGID:-1000}
if [ "$(id -u)" = 0 ] && [ "$uid" != 0 ]; then
    # initdb needs a name for the user it runs as
    getent passwd "$uid" >/dev/null || echo "solfin:x:$uid:$gid::/config:/usr/sbin/nologin" >> /etc/passwd
    for dir in /config /cache; do
        [ -z "$(find "$dir" ! -user "$uid" -print -quit)" ] || chown -R "$uid:$gid" "$dir"
    done
    # Graphics cards belong to their own groups; keep those given with --group-add too
    groups=$gid
    for group in $(id -G) $(stat -c %g /dev/dri/* /dev/nvidia* 2>/dev/null); do
        [ "$group" = 0 ] || groups="$groups,$group"
    done
    export HOME=/config
    exec setpriv --reuid "$uid" --regid "$gid" --groups "$groups" /jellyfin/jellyfin "$@"
fi
exec /jellyfin/jellyfin "$@"
