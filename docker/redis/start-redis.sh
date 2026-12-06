#!/bin/sh
set -eu

secret=/run/secrets/redis_password
password=$(cat "$secret")
if [ -z "$password" ]; then
    printf '%s\n' 'The Redis password file must contain a password.' >&2
    exit 1
fi

# Keep the ACL outside the data volume and Redis arguments.
umask 077
acl_file=$(mktemp /tmp/dealdrop-redis-acl.XXXXXX)
digest=$(printf '%s' "$password" | sha256sum)
unset password
printf 'user default on resetpass #%s ~* &* +@all -@admin -@dangerous\n' "${digest%% *}" > "$acl_file"

exec redis-server --aclfile "$acl_file" --appendonly yes \
    --maxmemory 64mb --maxmemory-policy noeviction
