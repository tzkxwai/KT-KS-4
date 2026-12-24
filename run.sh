#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
dotnet build Shop.sln -m:1
pids=()
stop_shop() {
    for pid in "${pids[@]}"; do kill "$pid" 2>/dev/null || true; done
}
trap stop_shop EXIT
trap 'exit 0' TERM INT
port=5100
for service in Gateway Identity Products Orders; do
    (cd "$service" && exec dotnet "bin/Debug/net8.0/$service.dll" --urls "http://127.0.0.1:$port") &
    pids+=("$!")
    port=$((port+1))
done
wait
