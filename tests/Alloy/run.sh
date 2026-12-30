#!/usr/bin/env bash
set -euo pipefail

site_dir=$(cd "$(dirname "$0")" && pwd)
targets=("${@:-both}")
if [[ ${targets[*]} == both ]]; then targets=(12 13); fi
for major in "${targets[@]}"; do
    case "$major" in
        12) runtime=8 ;;
        13) runtime=10 ;;
        *) echo "Usage: $0 [12|13|both]" >&2; exit 2 ;;
    esac
    if ! dotnet --list-runtimes | grep -q "^Microsoft.AspNetCore.App $runtime\."; then
        echo "Install the ASP.NET Core $runtime runtime for CMS $major." >&2
        exit 1
    fi
done

# An isolated SQL Server, Azurite account and loopback-only website per run.
run_dir=$(mktemp -d)
sql_id= blob_id= host_pid=
stop_host() {
    if [[ -n $host_pid ]]; then
        kill "$host_pid" 2>/dev/null || true
        wait "$host_pid" 2>/dev/null || true
        host_pid=
    fi
}
cleanup() {
    stop_host
    for id in "$sql_id" "$blob_id"; do
        if [[ -n $id ]]; then docker rm -f "$id" >/dev/null; fi
    done
    rm -rf -- "$run_dir"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

npm ci --prefix "$site_dir/browser" --no-audit --no-fund
engines=(firefox)
if [[ -z ${ALLOY_CHROMIUM_PATH:-} ]]; then engines+=(chromium); fi
"$site_dir/browser/node_modules/.bin/playwright" install "${engines[@]}"
for major in "${targets[@]}"; do
    project="$site_dir/Cms$major/Alloy.Cms$major.csproj"
    dotnet restore "$project" --locked-mode
    dotnet publish "$project" --no-restore -c Release -o "$run_dir/site$major"
done

export MSSQL_SA_PASSWORD="Aa1!$(openssl rand -hex 20)"
export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"
blob_key=$(openssl rand -base64 48)
export AZURITE_ACCOUNTS="alloytest:$blob_key"
label="ao.session=${AO_SESSION_ID:-alloy-rss-local}"
sql_id=$(docker run -d --rm --label "$label" -p 127.0.0.1::1433 \
    -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD \
    "${ALLOY_SQL_IMAGE:-mcr.microsoft.com/mssql/server:2022-latest}")
blob_id=$(docker run -d --rm --label "$label" -p 127.0.0.1::10000 -e AZURITE_ACCOUNTS \
    "${ALLOY_AZURITE_IMAGE:-mcr.microsoft.com/azure-storage/azurite:3.35.0}" \
    azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck --disableTelemetry)
sql_port=$(docker port "$sql_id" 1433/tcp)
blob_port=$(docker port "$blob_id" 10000/tcp)
sql() {
    docker exec -e SQLCMDPASSWORD "$sql_id" /opt/mssql-tools18/bin/sqlcmd -C -b -l 2 -S localhost -U sa -Q "$1"
}
for ((i=0; i<90; i++)); do
    if sql "SELECT 1" >/dev/null 2>&1; then break; fi
    sleep 1
done

for major in "${targets[@]}"; do
    sql "CREATE DATABASE [AlloyCms$major]"
    export ConnectionStrings__EPiServerDB="Server=127.0.0.1,${sql_port##*:};Database=AlloyCms$major;User ID=sa;Password=$MSSQL_SA_PASSWORD;Encrypt=True;TrustServerCertificate=True"
    export ConnectionStrings__EPiServerAzureBlobs="DefaultEndpointsProtocol=http;AccountName=alloytest;AccountKey=$blob_key;BlobEndpoint=http://127.0.0.1:${blob_port##*:}/alloytest"
    export Alloy__EditorPassword="Ax1!$(openssl rand -hex 16)"
    log="$run_dir/cms$major.log"
    (cd "$run_dir/site$major" && ASPNETCORE_URLS=http://127.0.0.1:0 exec dotnet "Alloy.Cms$major.dll") >"$log" 2>&1 &
    host_pid=$!
    for ((i=0; i<120; i++)); do
        if grep -q '^Alloy ready ' "$log" || ! kill -0 "$host_pid" 2>/dev/null; then break; fi
        sleep 1
    done
    ready=$(grep '^Alloy ready ' "$log" || true)
    if [[ -z $ready ]]; then tail -80 "$log" >&2; exit 1; fi
    read -r _ _ site_url _ runtime_version <<< "$ready"
    case "$major:$runtime_version" in
        12:8.*|13:10.*) ;;
        *) echo "Unexpected runtime .NET $runtime_version for CMS $major" >&2; exit 1 ;;
    esac
    echo "CMS $major on .NET $runtime_version at $site_url"
    draft_url=$(awk '/^Alloy editor /{print $3}' "$log")
    if ! node "$site_dir/browser/feed.mjs" "$site_url" "$major" "$draft_url"; then
        tail -80 "$log" >&2
        exit 1
    fi
    stop_host
done
