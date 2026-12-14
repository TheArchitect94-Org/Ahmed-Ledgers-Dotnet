#!/usr/bin/env bash
# Packs the library and publishes it to nuget.org with Trusted Publishing.
#
# GitLab provides NUGET_ID_TOKEN (an OIDC token whose audience is https://www.nuget.org). It is exchanged for a short-lived
# API key, which is kept in a shell variable and never printed. NUGET_USERNAME is the nuget.org profile name, set as a
# CI/CD variable so that it stays out of this public file.
set -euo pipefail

NUGET_TOKEN_ENDPOINT="https://www.nuget.org/api/v2/token"
NUGET_SOURCE="https://www.nuget.org/api/v2/package"
: "${NUGET_USERNAME:?Set NUGET_USERNAME in the project CI/CD variables}"
: "${NUGET_ID_TOKEN:?The job must request an id_tokens entry named NUGET_ID_TOKEN}"

dotnet pack src/Ahmed.Ledgers/Ahmed.Ledgers.csproj --configuration Release --output artifacts

response=$(curl -s -w $'\n%{http_code}' -X POST "$NUGET_TOKEN_ENDPOINT" \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer $NUGET_ID_TOKEN" \
  -d "{\"username\": \"$NUGET_USERNAME\", \"tokenType\": \"ApiKey\"}")

status=$(printf '%s' "$response" | tail -n 1)
body=$(printf '%s' "$response" | sed '$d')

if [ "$status" != "200" ]; then
  echo "Token exchange failed with HTTP $status" >&2
  exit 1
fi

api_key=$(printf '%s' "$body" | jq -r '.apiKey')
dotnet nuget push artifacts/*.nupkg --source "$NUGET_SOURCE" --api-key "$api_key"
