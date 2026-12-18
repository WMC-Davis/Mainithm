"""Build the search-only alias index from the adjacent clients checkout.

    python -B tools/import_aliases.py
    python -B tools/import_aliases.py --refresh

The optional refresh calls only fetch_aliases() from the two clients generators.
It uses Yuzuchan, LXNS and AmethystTim/chunithm-alias, without regenerating
the CSVs or downloading chart files. The clients' No. is a display ordinal,
so aliases are always keyed by game and normalized title, never by that number.
The launcher's optional aliases.tsv belongs to the user and is not an output.
"""
import argparse
import csv
from http.client import HTTPException
import importlib.util
from pathlib import Path
import sys
from tempfile import NamedTemporaryFile

ROOT = Path(__file__).resolve().parents[1]
CLIENTS = ROOT.parent / "clients"
OUTPUT = ROOT / "aliases.builtin.tsv"


def generator(name):
    path = CLIENTS / (name + ".py")
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def table(name):
    with (CLIENTS / name).open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def refresh(client, game):
    # A failed upstream should not prevent the other two from being used.
    incomplete = False
    fetch = client.fetch_json
    sources = {client.ALIAS_URL: "Yuzuchan" if game == "mai" else "AmethystTim/chunithm-alias"}
    if game == "mai":
        sources[client.LXNS_SONG_URL] = "LXNS songs"
        sources[client.LXNS_ALIAS_URL] = "LXNS aliases"

    def optional_fetch(url):
        nonlocal incomplete
        label = sources[url]
        try:
            payload = fetch(url)
            if label == "Yuzuchan":
                rows = payload
            else:
                rows = payload["aliases" if label == "LXNS aliases" else "songs"]
            if not isinstance(rows, list) or not rows:
                raise ValueError("no records")
            print(f"{label} returned {len(rows)} rows")
            return payload
        except (HTTPException, KeyError, OSError, ValueError, TypeError) as error:
            incomplete = True
            print(f"{label} unavailable ({error}), keeping local data", file=sys.stderr)
            return [] if label == "Yuzuchan" else {}

    client.fetch_json = optional_fetch
    try:
        aliases = client.fetch_aliases()
        return aliases, incomplete
    finally:
        client.fetch_json = fetch


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--refresh", action="store_true", help="also fetch public aliases with the clients tools")
    options = parser.parse_args()
    sys.dont_write_bytecode = True
    clients = {"mai": generator("generate_maimai_master_csv"), "chu": generator("generate_chunithm_songs_csv")}
    index = {}

    def add(game, title, raw):
        title = " ".join(title.split())
        normalize = clients[game].normalize_title
        key = normalize(title)
        if not key or not raw:
            return
        _, names = index.setdefault((game, key), (title, {}))
        for value in raw.split("|"):
            alias = " ".join(value.split())
            normalized = normalize(alias)
            if normalized and normalized != key:
                names.setdefault(normalized, alias)

    for game, filename in (("mai", "maimai_master_songs.csv"), ("chu", "chunithm_songs.csv")):
        for item in table(filename):
            add(game, item["曲名"], item["别名"])
    # Only the explicitly shared song list joins vocabulary across games.
    # Both the full and the compact CSV can have additional local edits.
    shared = {}
    for item in table("maimai_chunithm_shared_songs.csv"):
        for game, field in (("mai", "舞萌别名"), ("chu", "中二别名")):
            add(game, item["曲名"], item[field])
        shared[clients["mai"].normalize_title(item["曲名"])] = item["曲名"]
    for item in table("shared_songs.csv"):
        if clients["mai"].normalize_title(item["title"]) in shared:
            for game in clients:
                add(game, item["title"], item["aliases"])
    if options.refresh:
        for game, client in clients.items():
            current, incomplete = refresh(client, game)
            if incomplete and OUTPUT.exists():
                with OUTPUT.open(encoding="utf-8-sig", newline="") as stream:
                    for side, title, names in csv.reader(stream, delimiter="\t", quoting=csv.QUOTE_NONE):
                        if side == game:
                            add(side, title, names)
            for title, values in current.items():
                add(game, title, values)
    for key, title in shared.items():
        for game, other in (("mai", "chu"), ("chu", "mai")):
            names = index.get((other, key), ("", {}))[1]
            add(game, title, "|".join(names.values()))

    lines = []
    for game in clients:
        rows = [(title, aliases) for (side, _), (title, aliases) in sorted(index.items())
                if side == game and aliases]
        if not rows:
            raise ValueError(f"Missing {game} aliases")
        print(f"{game} {len(rows)} titles, {sum(len(v) for _, v in rows)} aliases")
        for title, names in rows:
            lines.append(f"{game}\t{title}\t{'|'.join(names.values())}\n")
    with NamedTemporaryFile("w", dir=ROOT, encoding="utf-8", newline="", delete=False) as stream:
        stream.writelines(lines)
    Path(stream.name).replace(OUTPUT)


if __name__ == "__main__":
    main()

