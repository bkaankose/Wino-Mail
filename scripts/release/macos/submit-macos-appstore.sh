#!/usr/bin/env bash
# Submits an uploaded Mac App Store build of Wino Mail for App Review through the App Store Connect API:
# finds or creates the App Store version, waits until the build has processed, attaches it, sets
# "What's New" in every localization and submits the version for review.
# Run after: bash scripts/release/macos/build-macos-appstore.sh --upload
# Run: bash scripts/release/macos/submit-macos-appstore.sh [--version 2.2.19] [--notes-file <file>] [--dry-run]
# See docs/releases-macos.md ("Mac App Store package") and docs/local-script-environment.md.
set -euo pipefail

BUNDLE_ID="com.winomail.macos"

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
MANIFEST="$REPO_ROOT/src/Wino.Mail.WinUI/Package.appxmanifest"

VERSION=""
NOTES_FILE=""
BUILD_NUMBER=""
WAIT_MINUTES=90
DRY_RUN=0
NON_INTERACTIVE=0

usage() {
  cat <<'EOF'
Usage: submit-macos-appstore.sh [options]

  --version <x.y.z>      App Store version. Default: the Package.appxmanifest version.
  --notes-file <file>    "What's New" text for every localization.
                         Default: release-notes/.out/<x.y.z>/store.txt (release.ps1 publish <x.y.z> -DryRun).
  --build <n>            Build number (CFBundleVersion) to submit. Default: the newest upload of the version.
  --wait-minutes <n>     How long to wait for the build to finish processing (default: 90).
  --dry-run              Read the app, versions, builds and review submissions and print what would
                         happen. Changes nothing in App Store Connect.
  --non-interactive      Do not ask before changing App Store Connect.
  -h, --help             Show this help.

Requires python3, openssl, WINO_NOTARY_KEY_PATH, WINO_NOTARY_KEY_ID and WINO_NOTARY_ISSUER_ID.
A new App Store version is created with manual release: press Release in App Store Connect after approval.
EOF
}

step() { printf '\n==> %s\n' "$*"; }
info() { printf '    %s\n' "$*"; }
fail() { printf '\nERROR: %s\n' "$*" >&2; exit 1; }

while [ $# -gt 0 ]; do
  case "$1" in
    --version) [ $# -ge 2 ] || fail "--version needs a value such as 2.2.19."; VERSION="$2"; shift 2 ;;
    --version=*) VERSION="${1#*=}"; shift ;;
    --notes-file) [ $# -ge 2 ] || fail "--notes-file needs a path."; NOTES_FILE="$2"; shift 2 ;;
    --notes-file=*) NOTES_FILE="${1#*=}"; shift ;;
    --build) [ $# -ge 2 ] || fail "--build needs a build number."; BUILD_NUMBER="$2"; shift 2 ;;
    --build=*) BUILD_NUMBER="${1#*=}"; shift ;;
    --wait-minutes) [ $# -ge 2 ] || fail "--wait-minutes needs a value."; WAIT_MINUTES="$2"; shift 2 ;;
    --wait-minutes=*) WAIT_MINUTES="${1#*=}"; shift ;;
    --dry-run) DRY_RUN=1; shift ;;
    --non-interactive) NON_INTERACTIVE=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) usage >&2; fail "Unknown argument: $1" ;;
  esac
done

if [ "$DRY_RUN" -eq 0 ] && [ "$NON_INTERACTIVE" -eq 0 ] && [ ! -t 0 ]; then
  fail "No terminal for prompts. Run from Terminal or pass --non-interactive."
fi

# ---------------------------------------------------------------- preflight
step "Preflight"
for tool in python3 openssl; do
  command -v "$tool" >/dev/null 2>&1 || fail "$tool was not found."
done
[ -n "${WINO_NOTARY_KEY_PATH:-}" ] || fail "WINO_NOTARY_KEY_PATH is not set (App Store Connect API key .p8 file)."
[ -r "$WINO_NOTARY_KEY_PATH" ] || fail "WINO_NOTARY_KEY_PATH does not point to a readable file."
[ -n "${WINO_NOTARY_KEY_ID:-}" ] || fail "WINO_NOTARY_KEY_ID is not set."
[ -n "${WINO_NOTARY_ISSUER_ID:-}" ] || fail "WINO_NOTARY_ISSUER_ID is not set."
info "App Store Connect key: $WINO_NOTARY_KEY_ID"

if [ -z "$VERSION" ]; then
  [ -f "$MANIFEST" ] || fail "Manifest not found: $MANIFEST. Pass --version."
  VERSION="$(awk '/<Identity/{f=1} f && match($0, /Version="[^"]*"/){print substr($0, RSTART+9, RLENGTH-10); exit}' "$MANIFEST")"
fi
[[ "$VERSION" =~ ^([0-9]+)\.([0-9]+)\.([0-9]+)(\.0)?$ ]] || fail "The version must be x.y.z or x.y.z.0, not '$VERSION'."
VERSION="${BASH_REMATCH[1]}.${BASH_REMATCH[2]}.${BASH_REMATCH[3]}"
[ -z "$BUILD_NUMBER" ] || [[ "$BUILD_NUMBER" =~ ^[1-9][0-9]*$ ]] || fail "--build must be a positive integer ($BUILD_NUMBER)."
[[ "$WAIT_MINUTES" =~ ^[0-9]+$ ]] || fail "--wait-minutes must be a whole number ($WAIT_MINUTES)."

[ -n "$NOTES_FILE" ] || NOTES_FILE="$REPO_ROOT/release-notes/.out/$VERSION/store.txt"
[ -f "$NOTES_FILE" ] || fail "$NOTES_FILE is missing. Run: pwsh scripts/release/release.ps1 publish $VERSION -DryRun"
info "Version: $VERSION"
info "Notes: $NOTES_FILE"

TEMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TEMP_DIR"' EXIT
API_SCRIPT="$TEMP_DIR/submit.py"

cat >"$API_SCRIPT" <<'PY'
import base64, json, os, subprocess, sys, time, urllib.error, urllib.parse, urllib.request

API = "https://api.appstoreconnect.apple.com"
KEY_PATH = os.environ["WINO_NOTARY_KEY_PATH"]
KEY_ID = os.environ["WINO_NOTARY_KEY_ID"]
ISSUER_ID = os.environ["WINO_NOTARY_ISSUER_ID"]
BUNDLE_ID = os.environ["SUBMIT_BUNDLE_ID"]
VERSION = os.environ["SUBMIT_VERSION"]
NOTES_FILE = os.environ["SUBMIT_NOTES_FILE"]
BUILD_NUMBER = os.environ.get("SUBMIT_BUILD", "")
WAIT_MINUTES = int(os.environ["SUBMIT_WAIT_MINUTES"])
DRY_RUN = os.environ["SUBMIT_DRY_RUN"] == "1"
NON_INTERACTIVE = os.environ["SUBMIT_NON_INTERACTIVE"] == "1"
WHATS_NEW_LIMIT = 4000
EDITABLE_STATES = {"PREPARE_FOR_SUBMISSION", "DEVELOPER_REJECTED", "REJECTED", "METADATA_REJECTED", "INVALID_BINARY"}
OPEN_REVIEW_STATES = {"WAITING_FOR_REVIEW", "IN_REVIEW", "UNRESOLVED_ISSUES", "CANCELING", "COMPLETING"}

_token = {"value": None, "expires": 0}


def step(text):
    print("\n==> " + text, flush=True)


def info(text):
    print("    " + text, flush=True)


def fail(text):
    print("\nERROR: " + text, file=sys.stderr, flush=True)
    sys.exit(1)


def b64url(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=")


def der_to_raw(der):
    # openssl writes ECDSA-Sig-Value (SEQUENCE of two INTEGERs); JWT ES256 needs r || s, 32 bytes each.
    index = 2 if der[1] < 0x80 else 2 + (der[1] & 0x7F)
    raw = b""
    for _ in range(2):
        if der[index] != 0x02:
            raise ValueError("Unexpected signature format from openssl.")
        length = der[index + 1]
        value = der[index + 2:index + 2 + length].lstrip(b"\x00")
        raw += value.rjust(32, b"\x00")
        index += 2 + length
    return raw


def token():
    now = int(time.time())
    if _token["value"] and now < _token["expires"] - 120:
        return _token["value"]
    header = {"alg": "ES256", "kid": KEY_ID, "typ": "JWT"}
    claims = {"iss": ISSUER_ID, "iat": now, "exp": now + 1200, "aud": "appstoreconnect-v1"}
    signing_input = b64url(json.dumps(header, separators=(",", ":")).encode()) + b"." + b64url(json.dumps(claims, separators=(",", ":")).encode())
    result = subprocess.run(["openssl", "dgst", "-sha256", "-sign", KEY_PATH], input=signing_input, capture_output=True)
    if result.returncode != 0:
        fail("openssl could not sign the App Store Connect token with WINO_NOTARY_KEY_PATH.")
    _token["value"] = (signing_input + b"." + b64url(der_to_raw(result.stdout))).decode()
    _token["expires"] = now + 1200
    return _token["value"]


def describe_errors(text):
    try:
        errors = json.loads(text).get("errors", [])
        return "; ".join("{} {}".format(e.get("title", ""), e.get("detail", "")).strip() for e in errors) or text
    except ValueError:
        return text


# GET is retried on transient failures. Changes are not: a retried POST could act twice.
def call(method, path, body=None, query=None):
    url = path if path.startswith("https://") else API + path
    if query:
        url += "?" + urllib.parse.urlencode(query, safe="[],.")
    data = json.dumps(body).encode() if body is not None else None
    for attempt in range(1, 7):
        request = urllib.request.Request(url, data=data, method=method)
        request.add_header("Authorization", "Bearer " + token())
        if data is not None:
            request.add_header("Content-Type", "application/json")
        try:
            with urllib.request.urlopen(request, timeout=120) as response:
                raw = response.read()
                return json.loads(raw) if raw else {}
        except urllib.error.HTTPError as error:
            text = error.read().decode("utf-8", "replace")
            if method == "GET" and (error.code == 429 or error.code >= 500) and attempt < 6:
                print("    {} {} failed ({}); retrying.".format(method, path, error.code), flush=True)
                time.sleep(min(60, 10 * attempt))
                continue
            fail("{} {} failed ({}): {}".format(method, path, error.code, describe_errors(text)))
        except urllib.error.URLError as error:
            if method == "GET" and attempt < 6:
                print("    {} {} failed ({}); retrying.".format(method, path, error.reason), flush=True)
                time.sleep(min(60, 10 * attempt))
                continue
            fail("{} {} failed: {}".format(method, path, error.reason))


def version_state(version):
    attributes = version["attributes"]
    return attributes.get("appVersionState") or attributes.get("appStoreState") or "UNKNOWN"


def find_builds(app_id):
    query = {
        "filter[app]": app_id,
        "filter[preReleaseVersion.version]": VERSION,
        "filter[preReleaseVersion.platform]": "MAC_OS",
        "sort": "-uploadedDate",
        "limit": "20",
        "fields[builds]": "version,processingState,uploadedDate,usesNonExemptEncryption,expired",
    }
    if BUILD_NUMBER:
        query["filter[version]"] = BUILD_NUMBER
    return call("GET", "/v1/builds", query=query).get("data", [])


def describe_build(build):
    a = build["attributes"]
    return "{} ({}, uploaded {})".format(a.get("version"), a.get("processingState"), a.get("uploadedDate"))


def wait_for_build(app_id):
    deadline = time.time() + WAIT_MINUTES * 60
    while True:
        builds = [b for b in find_builds(app_id) if not b["attributes"].get("expired")]
        if builds:
            build = builds[0]
            state = build["attributes"].get("processingState")
            if state == "VALID":
                return build
            if state in ("FAILED", "INVALID"):
                fail("Build {} is {}. Upload a new build.".format(build["attributes"].get("version"), state))
            label = "Build " + describe_build(build)
        else:
            label = "No build of {} has reached App Store Connect yet".format(VERSION)
        if time.time() > deadline:
            fail("{} after {} minutes. Run the script again later.".format(label, WAIT_MINUTES))
        info(label + "; waiting.")
        time.sleep(60)


with open(NOTES_FILE, encoding="utf-8") as handle:
    notes = handle.read().replace("\r\n", "\n").strip()
if not notes:
    fail("{} is empty.".format(NOTES_FILE))
if len(notes) > WHATS_NEW_LIMIT:
    fail("{} has {} characters; App Store Connect allows {}.".format(NOTES_FILE, len(notes), WHATS_NEW_LIMIT))

step("Reading App Store Connect")
apps = call("GET", "/v1/apps", query={"filter[bundleId]": BUNDLE_ID, "fields[apps]": "name,bundleId"}).get("data", [])
apps = [a for a in apps if a["attributes"].get("bundleId") == BUNDLE_ID]
if not apps:
    fail("No App Store Connect app has the bundle ID {}.".format(BUNDLE_ID))
app = apps[0]
app_id = app["id"]
info("App: {} ({}, {})".format(app["attributes"].get("name"), BUNDLE_ID, app_id))

versions = call("GET", "/v1/apps/{}/appStoreVersions".format(app_id), query={"filter[platform]": "MAC_OS", "limit": "50"}).get("data", [])
target = next((v for v in versions if v["attributes"].get("versionString") == VERSION), None)
editable = next((v for v in versions if version_state(v) in EDITABLE_STATES and v is not target), None)
if target is not None:
    state = version_state(target)
    info("Version {}: {}, release {}".format(VERSION, state, target["attributes"].get("releaseType")))
    if state not in EDITABLE_STATES and state != "READY_FOR_REVIEW":
        fail("Version {} is {}; it cannot be submitted again.".format(VERSION, state))
    version_action = "use"
elif editable is not None:
    info("Version {}: none. Editable version {} ({}) will be renamed to {}.".format(
        VERSION, editable["attributes"].get("versionString"), version_state(editable), VERSION))
    version_action = "rename"
else:
    info("Version {}: none. It will be created with manual release.".format(VERSION))
    version_action = "create"
live = [v["attributes"].get("versionString") for v in versions if version_state(v) == "READY_FOR_SALE"]
if live:
    info("Live version: " + ", ".join(live))

review_submissions = call("GET", "/v1/reviewSubmissions", query={"filter[app]": app_id, "filter[platform]": "MAC_OS", "limit": "20"}).get("data", [])
in_review = [r for r in review_submissions if r["attributes"].get("state") in OPEN_REVIEW_STATES]
draft = next((r for r in review_submissions if r["attributes"].get("state") == "READY_FOR_REVIEW"), None)
for r in in_review:
    info("Review submission {}: {}".format(r["id"], r["attributes"].get("state")))
if draft is not None:
    info("Review submission {}: READY_FOR_REVIEW (unsubmitted; it will be used)".format(draft["id"]))
blocked = "A Mac review submission is already {}. Wait for it or cancel it in App Store Connect.".format(
    in_review[0]["attributes"].get("state")) if in_review else ""

builds = [b for b in find_builds(app_id) if not b["attributes"].get("expired")]
if builds:
    for build in builds[:5]:
        info("Build " + describe_build(build))
    chosen = builds[0]
    info("Build to attach: {}{}".format(chosen["attributes"].get("version"),
        "" if chosen["attributes"].get("processingState") == "VALID" else " once it has processed"))
else:
    chosen = None
    info("No build of {}{} has reached App Store Connect yet.".format(VERSION, " ({})".format(BUILD_NUMBER) if BUILD_NUMBER else ""))

localizations = []
if target is not None or editable is not None:
    version_id = (target or editable)["id"]
    localizations = call("GET", "/v1/appStoreVersions/{}/appStoreVersionLocalizations".format(version_id), query={"limit": "50"}).get("data", [])
    attached = call("GET", "/v1/appStoreVersions/{}/build".format(version_id)).get("data")
    if attached:
        info("Attached build: {}".format(attached["attributes"].get("version")))
locales = [l["attributes"].get("locale") for l in localizations]
info("What's New: {} characters for {}".format(len(notes), ", ".join(locales) if locales else "every localization of the new version"))

if DRY_RUN:
    if blocked:
        print("    Warning: " + blocked, flush=True)
    print("\nDry run: a real run would {} version {}, wait for the build to process, attach it, set What's New and submit it for review. Nothing was changed.".format(
        version_action, VERSION), flush=True)
    sys.exit(0)
if blocked:
    fail(blocked)
if not NON_INTERACTIVE:
    answer = input("\nSubmit Wino Mail {} for Mac App Review? [y/N]: ".format(VERSION)).strip().lower()
    if answer not in ("y", "yes"):
        print("Cancelled.")
        sys.exit(0)

step("Preparing version " + VERSION)
if version_action == "use":
    version_id = target["id"]
elif version_action == "rename":
    version_id = editable["id"]
    call("PATCH", "/v1/appStoreVersions/" + version_id, {"data": {"type": "appStoreVersions", "id": version_id, "attributes": {"versionString": VERSION}}})
    info("Renamed version {} to {}".format(editable["attributes"].get("versionString"), VERSION))
else:
    created = call("POST", "/v1/appStoreVersions", {"data": {
        "type": "appStoreVersions",
        "attributes": {"platform": "MAC_OS", "versionString": VERSION, "releaseType": "MANUAL"},
        "relationships": {"app": {"data": {"type": "apps", "id": app_id}}}}})
    version_id = created["data"]["id"]
    info("Created version {} ({})".format(VERSION, version_id))

step("Waiting for the build")
build = wait_for_build(app_id)
build_id = build["id"]
info("Build " + describe_build(build))
if build["attributes"].get("usesNonExemptEncryption") is None:
    # Wino uses only the system's TLS and HTTPS, as the iOS Info.plist declares (ITSAppUsesNonExemptEncryption false).
    call("PATCH", "/v1/builds/" + build_id, {"data": {"type": "builds", "id": build_id, "attributes": {"usesNonExemptEncryption": False}}})
    info("Export compliance: no non-exempt encryption")
call("PATCH", "/v1/appStoreVersions/{}/relationships/build".format(version_id), {"data": {"type": "builds", "id": build_id}})
info("Attached build {}".format(build["attributes"].get("version")))

step("Setting What's New")
localizations = call("GET", "/v1/appStoreVersions/{}/appStoreVersionLocalizations".format(version_id), query={"limit": "50"}).get("data", [])
if not localizations:
    fail("Version {} has no localizations.".format(VERSION))
for localization in localizations:
    call("PATCH", "/v1/appStoreVersionLocalizations/" + localization["id"], {"data": {
        "type": "appStoreVersionLocalizations", "id": localization["id"], "attributes": {"whatsNew": notes}}})
    info(localization["attributes"].get("locale"))

step("Submitting for review")
if draft is not None:
    submission_id = draft["id"]
else:
    created = call("POST", "/v1/reviewSubmissions", {"data": {
        "type": "reviewSubmissions", "attributes": {"platform": "MAC_OS"},
        "relationships": {"app": {"data": {"type": "apps", "id": app_id}}}}})
    submission_id = created["data"]["id"]
items = call("GET", "/v1/reviewSubmissions/{}/items".format(submission_id), query={"include": "appStoreVersion", "limit": "50"}).get("data", [])
has_version = any(((i.get("relationships", {}).get("appStoreVersion") or {}).get("data") or {}).get("id") == version_id for i in items)
if not has_version:
    call("POST", "/v1/reviewSubmissionItems", {"data": {"type": "reviewSubmissionItems", "relationships": {
        "reviewSubmission": {"data": {"type": "reviewSubmissions", "id": submission_id}},
        "appStoreVersion": {"data": {"type": "appStoreVersions", "id": version_id}}}}})
result = call("PATCH", "/v1/reviewSubmissions/" + submission_id, {"data": {
    "type": "reviewSubmissions", "id": submission_id, "attributes": {"submitted": True}}})
info("Review submission {}: {}".format(submission_id, result["data"]["attributes"].get("state")))
print("\nDone. Version {} with build {} is submitted for review. Press Release in App Store Connect after approval.".format(
    VERSION, build["attributes"].get("version")), flush=True)
PY

SUBMIT_BUNDLE_ID="$BUNDLE_ID" SUBMIT_VERSION="$VERSION" SUBMIT_NOTES_FILE="$NOTES_FILE" SUBMIT_BUILD="$BUILD_NUMBER" \
SUBMIT_WAIT_MINUTES="$WAIT_MINUTES" SUBMIT_DRY_RUN="$DRY_RUN" SUBMIT_NON_INTERACTIVE="$NON_INTERACTIVE" \
  python3 -I "$API_SCRIPT"
