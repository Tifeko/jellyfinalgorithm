#!/usr/bin/env bash
# Creates a small fake library: 10-second clips named after real titles, so Jellyfin
# fetches real metadata (genres, cast, posters) from TMDB. Uses ffmpeg from the Jellyfin image.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
source "$ROOT/scripts/engine.sh"
MEDIA="$ROOT/docker/media"
IMAGE=docker.io/jellyfin/jellyfin:12.4

MOVIES=(
  # sci-fi
  "The Matrix (1999)" "Inception (2010)" "Interstellar (2014)" "Blade Runner 2049 (2017)"
  "Arrival (2016)" "Dune (2021)" "Ex Machina (2014)" "Alien (1979)"
  # action
  "Mad Max Fury Road (2015)" "John Wick (2014)" "Die Hard (1988)" "Top Gun Maverick (2022)"
  # comedy
  "Superbad (2007)" "The Grand Budapest Hotel (2014)" "Groundhog Day (1993)" "Hot Fuzz (2007)" "Booksmart (2019)"
  # animation
  "Spirited Away (2001)" "Toy Story (1995)" "Coco (2017)" "Spider-Man Into the Spider-Verse (2018)"
  # drama
  "The Shawshank Redemption (1994)" "Parasite (2019)" "Whiplash (2014)" "The Godfather (1972)"
  # horror
  "Get Out (2017)" "Hereditary (2018)" "The Shining (1980)"
  # romance
  "La La Land (2016)" "Before Sunrise (1995)"
  # crime / thriller
  "Se7en (1995)" "Heat (1995)" "Prisoners (2013)"
  # more Denis Villeneuve and Keanu Reeves
  "Sicario (2015)" "Enemy (2014)" "Incendies (2010)" "Dune Part Two (2024)"
  "Speed (1994)" "Constantine (2005)" "Point Break (1991)" "The Matrix Reloaded (2003)"
  # more sci-fi
  "The Terminator (1984)" "Gravity (2013)" "Moon (2009)" "District 9 (2009)" "The Martian (2015)" "Back to the Future (1985)"
  # more comedy
  "Shaun of the Dead (2004)" "Airplane! (1980)" "Monty Python and the Holy Grail (1975)" "Some Like It Hot (1959)"
  # more animation
  "Finding Nemo (2003)" "Up (2009)" "My Neighbor Totoro (1988)" "WALL-E (2008)" "Ratatouille (2007)"
  # more horror
  "A Quiet Place (2018)" "The Exorcist (1973)" "The Conjuring (2013)"
)
SHOWS=("Breaking Bad (2008)" "The Expanse (2015)" "Brooklyn Nine-Nine (2013)" "Severance (2022)")
EPISODES=5

mkdir -p "$MEDIA/movies" "$MEDIA/shows"
SAMPLE="$MEDIA/.sample.mkv"
if [[ ! -f "$SAMPLE" ]]; then
  echo "Rendering sample clip..."
  $ENGINE run --rm -v "$MEDIA:/out" --entrypoint /usr/lib/jellyfin-ffmpeg/ffmpeg "$IMAGE" \
    -loglevel error -f lavfi -i testsrc2=size=640x360:rate=24 -f lavfi -i sine=frequency=440 \
    -t 10 -c:v libx264 -preset veryfast -pix_fmt yuv420p -c:a aac -shortest /out/.sample.mkv
fi

for m in "${MOVIES[@]}"; do
  mkdir -p "$MEDIA/movies/$m"
  [[ -f "$MEDIA/movies/$m/$m.mkv" ]] || cp "$SAMPLE" "$MEDIA/movies/$m/$m.mkv"
done
for s in "${SHOWS[@]}"; do
  title="${s% (*}"
  mkdir -p "$MEDIA/shows/$s/Season 01"
  for e in $(seq -w 1 $EPISODES); do
    f="$MEDIA/shows/$s/Season 01/$title S01E$e.mkv"
    [[ -f "$f" ]] || cp "$SAMPLE" "$f"
  done
done
echo "Test media ready: ${#MOVIES[@]} movies, ${#SHOWS[@]} shows in $MEDIA"
