#!/bin/sh
# Turns EGRESS_ALLOW (space separated host names or addresses) into rules that precede the deny.
set -euf
# Docker may list an IPv6 host-gateway address that this container has no route to.
grep -v '^[0-9a-fA-F]*:' /etc/hosts > /tmp/hosts
: > /tmp/allowed.conf
for host in ${EGRESS_ALLOW:-}; do
  case "$host" in
    *[!A-Za-z0-9.:_-]*) echo "Ignoring invalid EGRESS_ALLOW entry: $host" >&2 ;;
    *) printf 'acl allowed dstdomain -n %s\n' "$host" >> /tmp/allowed.conf ;;
  esac
done
if [ -s /tmp/allowed.conf ]; then echo 'http_access allow allowed' >> /tmp/allowed.conf; fi
exec squid -N -f /etc/squid/squid.conf
