"""Generate an expiring last-resort seed from Proton's anonymous public DNS record."""
import argparse
import base64
import ipaddress
import json
import time
from pathlib import Path
from urllib.parse import urlencode
from urllib.request import urlopen


API_HOST = "vpn-api.proton.me"
ZONE = ".protonpro.xyz"
QUESTION = "d" + base64.b32encode(API_HOST.encode("ascii")).decode("ascii").rstrip("=").lower() + ZONE
RESOLVER = "https://dns.google/resolve"
MAX_HOSTS = 8
# This is a stale bootstrap hint, not an extension of the authoritative DNS TTL.
FALLBACK_LIFETIME_SECONDS = 24 * 60 * 60


def extract_hosts(body):
    if body.get("Status") != 0 or body.get("TC"):
        raise ValueError("Proton alternative routing DNS lookup failed or was truncated")
    answers = body.get("Answer", [])
    owners = {QUESTION}
    for _ in range(8):
        aliases = {
            record["data"].lower().rstrip(".")
            for record in answers
            if record["type"] == 5 and record["name"].lower().rstrip(".") in owners
            and record["data"].lower().rstrip(".").endswith(ZONE)
        }
        if aliases <= owners:
            break
        owners.update(aliases)

    hosts = []
    for record in answers:
        if record["type"] != 16 or record["name"].lower().rstrip(".") not in owners:
            continue
        try:
            data = record["data"]
            if data.startswith('"'):
                data = json.loads(data)
            address = ipaddress.IPv4Address(data)
        except (ValueError, TypeError):
            continue
        if address.is_global and not address.is_multicast and str(address) not in hosts:
            hosts.append(str(address))
    if not hosts:
        raise ValueError("Proton DNS published no usable public IPv4 addresses")
    return hosts[:MAX_HOSTS]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    query = urlencode({"name": QUESTION, "type": "TXT"})
    with urlopen(f"{RESOLVER}?{query}", timeout=15) as response:
        hosts = extract_hosts(json.load(response))
    expires = int(time.time()) + FALLBACK_LIFETIME_SECONDS
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text("\n".join([str(expires), *hosts]) + "\n", encoding="ascii")
    print(f"Embedded seed prepared: {len(hosts)} public IPv4 hosts; expires in 24 hours.")


if __name__ == "__main__":
    main()
