#!/usr/bin/env bash
# Puts the built-in PostgreSQL into <dest>/postgres. usage: postgres.sh <rid> <dest>
# The programs come from the zonky embedded-postgres-binaries packages on Maven Central.
set -euo pipefail
rid=$1 dest=$2 version=17.5.0
case $rid in
    linux-x64) arch=linux-amd64 sum=646f3269075d1a23904127374e3cdbcef96beb32979fedee25d835877400fcbe ;;
    linux-arm64) arch=linux-arm64v8 sum=e02f27ff50ff2d90b6541d54f3f108505aacd84ea53c2890e976a684bfea2752 ;;
    osx-x64) arch=darwin-amd64 sum=fb70f783928e77c3d6ef5ca8ed644f1ac502f740fcfc032a375c8347820f2bdd ;;
    osx-arm64) arch=darwin-arm64v8 sum=e9d3398e10c2ec926395498b03e75ad1a24eeaed82895e756a7e173b202cf6de ;;
    win-x64) arch=windows-amd64 sum=06ced3b3267c569ffb3f85544aac0075926dd81bf78bd5247abb1aa9fe994d6b ;;
    *) echo "unknown rid $rid" >&2; exit 1 ;;
esac
name=embedded-postgres-binaries-$arch
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
curl -fsSL -o "$tmp/pg.jar" "https://repo1.maven.org/maven2/io/zonky/test/postgres/$name/$version/$name-$version.jar"
got=$( { sha256sum "$tmp/pg.jar" 2>/dev/null || shasum -a 256 "$tmp/pg.jar"; } | cut -c1-64)
[ "$got" = "$sum" ] || { echo "checksum of $name does not match" >&2; exit 1; }
mkdir -p "$dest/postgres"
unzip -p "$tmp/pg.jar" '*.txz' | tar -xJf - -C "$dest/postgres"
ls "$dest/postgres/bin" | grep -q pg_ctl || { echo "pg_ctl not found in $name" >&2; exit 1; }
# Only needed to compile against PostgreSQL
rm -rf "$dest/postgres/lib/pkgconfig" "$dest"/postgres/lib/*.a
