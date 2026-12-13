#!/usr/bin/env bash
# One-shot setup for a fresh test server: finishes the setup wizard, creates user "test"
# (password "test"), adds the Movies/Shows libraries, scans them, and fakes some watch history
# (sci-fi heavy, one half-watched movie, a show in progress) so every home section has content.
set -euo pipefail
BASE="${BASE:-http://127.0.0.1:8096}"
USER_NAME="${USER_NAME:-test}"
PASS="${PASS:-test}"
AUTH_BASE='MediaBrowser Client="HomeAlgorithmSeed", Device="script", DeviceId="homealgorithm-seed", Version="1.0"'

j() { curl -fsS -H "Content-Type: application/json" -H "Authorization: $AUTH" "$@"; }
AUTH="$AUTH_BASE"

# During startup Jellyfin answers some requests from a temporary server; /health is only OK on the real one.
for _ in $(seq 1 60); do
  [[ "$(curl -s "$BASE/health")" == "Healthy" ]] && break
  sleep 1
done

if curl -fsS "$BASE/System/Info/Public" | grep -q '"StartupWizardCompleted":false'; then
  echo "Running setup wizard..."
  j -X POST "$BASE/Startup/Configuration" -d '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null
  j "$BASE/Startup/User" >/dev/null || true
  j -X POST "$BASE/Startup/User" -d "{\"Name\":\"$USER_NAME\",\"Password\":\"$PASS\"}" >/dev/null
  j -X POST "$BASE/Startup/RemoteAccess" -d '{"EnableRemoteAccess":true}' >/dev/null || true
  j -X POST "$BASE/Startup/Complete" >/dev/null
fi

echo "Signing in as $USER_NAME..."
LOGIN=$(j -X POST "$BASE/Users/AuthenticateByName" -d "{\"Username\":\"$USER_NAME\",\"Pw\":\"$PASS\"}")
TOKEN=$(sed -E 's/.*"AccessToken":"([^"]+)".*/\1/' <<<"$LOGIN")
USER_ID=$(sed -E 's/.*"User":\{[^}]*"Id":"([^"]+)".*/\1/' <<<"$LOGIN")
AUTH="$AUTH_BASE, Token=\"$TOKEN\""

if ! j "$BASE/Library/VirtualFolders" | grep -q '"Name":"Movies"'; then
  echo "Adding libraries..."
  j -X POST "$BASE/Library/VirtualFolders?name=Movies&collectionType=movies&paths=%2Fmedia%2Fmovies&refreshLibrary=false" -d '{"LibraryOptions":{}}' >/dev/null
  j -X POST "$BASE/Library/VirtualFolders?name=Shows&collectionType=tvshows&paths=%2Fmedia%2Fshows&refreshLibrary=false" -d '{"LibraryOptions":{}}' >/dev/null
fi

echo "Scanning library (fetches metadata from TMDB, takes a minute)..."
j -X POST "$BASE/Library/Refresh" >/dev/null
# Wait until the scan task is idle and items have genres.
for _ in $(seq 1 120); do
  sleep 3
  state=$(j "$BASE/ScheduledTasks?isHidden=false" | jq -r '.[] | select(.Key=="RefreshLibrary") | .State')
  if [[ "$state" == "Idle" ]]; then break; fi
  echo -n .
done
echo

item_id() { # $1 = exact name, $2 = type
  j "$BASE/Items?userId=$USER_ID&recursive=true&includeItemTypes=$2&searchTerm=$(printf %s "$1" | jq -sRr @uri)&limit=5" \
    | jq -r --arg n "$1" '.Items[] | select(.Name|ascii_downcase==($n|ascii_downcase)) | .Id' | head -1
}

mark_played() {
  local id; id=$(item_id "$1" "${2:-Movie}")
  if [[ -n "$id" ]]; then j -X POST "$BASE/UserPlayedItems/$id?userId=$USER_ID" >/dev/null && echo "  watched: $1"; else echo "  (not found: $1)"; fi
}

echo "Creating watch history..."
for t in "The Matrix" "Interstellar" "Arrival" "Blade Runner 2049" "John Wick"; do mark_played "$t"; done

# Favourite one, half-watch another.
id=$(item_id "Arrival" Movie); [[ -n "$id" ]] && j -X POST "$BASE/UserFavoriteItems/$id?userId=$USER_ID" >/dev/null && echo "  favourite: Arrival"
id=$(item_id "Dune" Movie)
if [[ -n "$id" ]]; then
  j -X POST "$BASE/UserItems/$id/UserData?userId=$USER_ID" -d '{"PlaybackPositionTicks":50000000,"LastPlayedDate":"'"$(date -u +%Y-%m-%dT%H:%M:%SZ)"'"}' >/dev/null && echo "  half-watched: Dune"
fi

# First two episodes of The Expanse, so Next up has episode 3.
series=$(item_id "The Expanse" Series)
if [[ -n "$series" ]]; then
  for ep in $(j "$BASE/Shows/$series/Episodes?userId=$USER_ID&limit=2" | jq -r '.Items[].Id'); do
    j -X POST "$BASE/UserPlayedItems/$ep?userId=$USER_ID" >/dev/null
  done
  echo "  watched: The Expanse S01E01–E02"
fi

# Not watched yet, but marked with a heart.
id=$(item_id "Spirited Away" Movie); [[ -n "$id" ]] && j -X POST "$BASE/UserFavoriteItems/$id?userId=$USER_ID" >/dev/null && echo "  favourite, unwatched: Spirited Away"

# Finished long ago, for "Watch again".
id=$(item_id "Groundhog Day" Movie)
if [[ -n "$id" ]]; then
  j -X POST "$BASE/UserPlayedItems/$id?userId=$USER_ID&datePlayed=$(date -u -d '1 year ago' +%Y-%m-%dT%H:%M:%SZ)" >/dev/null && echo "  watched a year ago: Groundhog Day"
fi

# Extra viewers, because "Popular on this server" needs two other people to have watched a title.
for n in $(seq 1 "${EXTRA_VIEWERS:-2}"); do
  viewer="viewer$n"
  vid=$(j "$BASE/Users" | jq -r --arg n "$viewer" '.[] | select(.Name==$n) | .Id')
  [[ -n "$vid" ]] || vid=$(j -X POST "$BASE/Users/New" -d "{\"Name\":\"$viewer\",\"Password\":\"$viewer\"}" | jq -r .Id)
  for t in "Parasite" "Toy Story" "The Godfather" "Coco" "The Matrix"; do
    id=$(item_id "$t" Movie); [[ -n "$id" ]] && j -X POST "$BASE/UserPlayedItems/$id?userId=$vid" >/dev/null
  done
  echo "  extra viewer: $viewer"
done

cat <<INFO

Done. Open $BASE and sign in as $USER_NAME / $PASS.
API check:
  curl -H 'Authorization: MediaBrowser Token="$TOKEN"' $BASE/HomeAlgorithm/Home | jq '.Sections[] | {Title, n: (.Items|length)}'
INFO
echo "$TOKEN" > "$(dirname "$0")/../docker/.token"
