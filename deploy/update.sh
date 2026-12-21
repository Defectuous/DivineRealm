#!/usr/bin/env bash
# Updates a hosted DIVINE REALM server to the latest code on GitHub.
# Run on the host, from anywhere:   ~/divinerealm/deploy/update.sh
# The database keeps its data; the server applies any new migrations when it starts.
set -euo pipefail
cd "$(dirname "$0")/.."

git pull --ff-only
docker compose up -d --build
docker image prune -f > /dev/null   # remove the old, now unused server image
docker compose ps
