#!/bin/sh
# Starts NetSurfer from its AppImage. The AppImage adds --no-sandbox as soon as the system limits "user namespaces", also when the AppArmor rule of NetSurfer is there and Chromium's sandbox would work.
# So with the rule this takes the word away again. If Chromium then finds no sandbox after all, it stops at once, and NetSurfer starts without it and says so.
here=$(dirname "$(readlink -f "$0")")
if [ "$1" = --no-sandbox ] && [ -f /etc/apparmor.d/netsurfer-browser ] && [ "$(id -u)" != 0 ]; then
  shift; from=$(date +%s)
  "$here/netsurfer-browser" "$@"; code=$?
  case $code in 133|134) [ $(($(date +%s) - from)) -gt 5 ] || exec "$here/netsurfer-browser" --no-sandbox "$@" ;; esac
  exit $code
fi
exec "$here/netsurfer-browser" "$@"
