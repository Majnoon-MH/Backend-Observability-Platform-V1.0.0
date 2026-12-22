#!/bin/sh
# Creates .env from .env.example with a random value for every "change-me", readable only by its owner.
# An existing .env is never touched.
set -eu
cd "$(dirname "$0")"
umask 077

if [ -e .env ]; then
  echo ".env exists already; nothing changed." >&2
  exit 1
fi

while IFS= read -r line; do
  case $line in
    *=change-me) printf '%s%s\n' "${line%change-me}" "$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')" ;;
    *) printf '%s\n' "$line" ;;
  esac
done < .env.example > .env
echo "Created .env with random passwords. Now set the names, certificates and networks in it."
