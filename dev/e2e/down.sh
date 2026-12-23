#!/usr/bin/env bash
# Removes everything that up.sh started.
podman rm -f -v hopparr-e2e-hopparr hopparr-e2e-jellyfin hopparr-e2e-qbittorrent hopparr-e2e-seeder
podman volume rm hopparr-e2e-seed hopparr-e2e-downloads hopparr-e2e-media hopparr-e2e-data
podman network rm hopparr-e2e hopparr-e2e-local
podman rmi localhost/hopparr-e2e
podman image prune -f --filter label=hopparr-e2e # The build stage.
