#!/usr/bin/env bash
# Runs the Docker Compose deployment of deploy-compose.yml against the local Docker daemon, with samples/Factory.Sample:
#
#   1. builds the sample's image the way container.yml does (an SDK container archive, then docker load), plus a
#      broken variant that listens on the wrong port, so its health check fails;
#   2. renders the bundle with the workflow's own "Write the .env file" and "Check the compose file" steps;
#   3. runs the workflow's own deploy script, as the host would run it, for: a first deployment, an update, a broken
#      update that must roll back, and an update after the rollback.
#
# Only the SSH hop and the registry pull are left out: the script runs here instead of on a remote host, and the
# service's images are local (DEPLOY_SKIP_PULL=1). Needs Docker with Compose v2, curl, python3 and the .NET SDK.
#
# With --service, it deploys a service generated with `--ci github` instead: its API project and its
# deploy/docker-compose.yml, with the database the compose file starts (pulled if it is not on this machine).
#
# Usage: eng/verify-deploy-compose.sh [--service <generated service folder>] [port]     (default port 18080)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WORKFLOW="$ROOT/.github/workflows/deploy-compose.yml"
SERVICE=""
if [ "${1:-}" = --service ]; then SERVICE="$(cd "$2" && pwd)"; shift 2; fi
PORT="${1:-18080}"
WORK="$ROOT/artifacts/verify-deploy"
HEALTH="http://localhost:$PORT/health"
if [ -z "$SERVICE" ]; then
  PROJECT="factory-sample-verify"
  CSPROJ="$ROOT/samples/Factory.Sample/Factory.Sample.csproj"
  COMPOSE="$ROOT/samples/Factory.Sample/deploy/docker-compose.yml"
  PORT_KEY=SAMPLE_PORT
  TIMEOUT=30
else
  PROJECT="factory-service-verify"
  CSPROJ=$(find "$SERVICE" -name '*.Presentation.API.csproj' -not -path '*/bin/*' -not -path '*/obj/*' | head -1)
  [ -n "$CSPROJ" ] || CSPROJ=$(find "$SERVICE" -name '*.Presentation.Web.csproj' -not -path '*/bin/*' -not -path '*/obj/*' | head -1)
  [ -n "$CSPROJ" ] || CSPROJ=$(find "$SERVICE" -name '*.Api.csproj' -not -path '*/bin/*' -not -path '*/obj/*' | head -1)
  [ -n "$CSPROJ" ] || { echo "FAIL: no API or Web project in $SERVICE" >&2; exit 1; }
  COMPOSE="$SERVICE/deploy/docker-compose.yml"
  PORT_KEY=API_PORT
  # The first deployment also starts the database.
  TIMEOUT=180
fi
IMAGE="$PROJECT"
PYTHON=""
for candidate in python3 python py; do
  if command -v "$candidate" > /dev/null && "$candidate" -c '' 2> /dev/null; then PYTHON=$candidate; break; fi
done
[ -n "$PYTHON" ] || { echo "FAIL: python3 is needed to read the workflow's steps." >&2; exit 1; }

fail() { echo "FAIL: $*" >&2; exit 1; }
# Runs one step's script from the workflow; fails if the step cannot be read.
run_step() {
  local script
  script=$("$PYTHON" "$ROOT/eng/workflow-step.py" "$WORKFLOW" "$1") || fail "cannot read step '$1'"
  bash -euo pipefail -c "$script"
}

cleanup() {
  if [ -d "$WORK/host/current" ]; then
    docker compose --project-name "$PROJECT" --project-directory "$WORK/host/current" --env-file "$WORK/host/current/.env" \
      -f "$WORK/host/current/docker-compose.yml" down --volumes --remove-orphans > /dev/null 2>&1 || true
  fi
}
trap cleanup EXIT
# The images are removed again by: docker image rm $IMAGE:sha-good1 $IMAGE:sha-good2 $IMAGE:sha-broken
# (factory-sample-verify, or factory-service-verify with --service)

rm -rf "$WORK" && mkdir -p "$WORK/host" "$WORK/temp"
export RUNNER_TEMP="$WORK/temp"

echo "== Images"
dotnet publish "$CSPROJ" -c Release -t:PublishContainer -nologo -v quiet \
  -p:ContinuousIntegrationBuild=true -p:Deterministic=true "-p:ContainerRepository=$IMAGE" \
  '-p:ContainerImageTags="sha-good1;sha-good2"' "-p:ContainerArchiveOutputPath=$WORK/image.tar.gz"
docker load --input "$WORK/image.tar.gz"
printf 'FROM %s:sha-good1\nENV ASPNETCORE_HTTP_PORTS=9999\n' "$IMAGE" | docker build --quiet --tag "$IMAGE:sha-broken" -

# Renders a bundle for <tag> with the workflow's own steps and puts it where the deploy job copies it on the host.
render() {
  export BUNDLE="$WORK/bundle" IMAGE_TAG="$1"
  if [ -z "$SERVICE" ]; then
    export EXTRA_ENV="SAMPLE_IMAGE=$IMAGE
SAMPLE_PORT=$PORT"
  else
    # As the generated pipeline passes it: the image with a {tag} placeholder.
    export EXTRA_ENV="API_IMAGE=$IMAGE:{tag}
API_PORT=$PORT"
  fi
  export SECRET_ENV="# a comment and a blank line are dropped

$PORT_KEY=$PORT
DB_PASSWORD=Verify-only-1x"
  rm -rf "$BUNDLE" && mkdir -p "$BUNDLE"
  cp "$COMPOSE" "$BUNDLE/docker-compose.yml"
  run_step 'Write the .env file' > /dev/null
  run_step 'Check the compose file'
  [ "$(grep -c "^$PORT_KEY=" "$BUNDLE/.env")" = 1 ] || fail "duplicate keys were not merged in .env"
  grep -qx "IMAGE_TAG=$1" "$BUNDLE/.env" || fail ".env has no IMAGE_TAG=$1"
  rm -rf "$WORK/host/incoming" && mkdir -p "$WORK/host/incoming"
  cp "$BUNDLE/docker-compose.yml" "$BUNDLE/.env" "$WORK/host/incoming/"
}

run_step 'Write the deploy script'

# Deploys <tag> and checks the exit code, the tag on disk and the image of the running container.
deploy() {
  local tag=$1 expect_exit=$2 expect_tag=$3 status=0
  echo "== Deploy $tag (expect exit $expect_exit, then $expect_tag running)"
  render "$tag"
  DEPLOY_SKIP_PULL=1 bash "$RUNNER_TEMP/remote-deploy.sh" "$WORK/host" "$PROJECT" "$tag" "$HEALTH" "$TIMEOUT" \
    > "$WORK/deploy-$tag.log" 2>&1 || status=$?
  sed 's/^/   | /' "$WORK/deploy-$tag.log" | grep -vE '^\s+\|\s+[a-z-]+-1\s+\|' || true
  [ "$status" = "$expect_exit" ] || fail "deploying $tag exited $status, expected $expect_exit"
  [ "$(cat "$WORK/host/current/.tag")" = "$expect_tag" ] || fail "current/.tag is $(cat "$WORK/host/current/.tag"), expected $expect_tag"
  curl --fail --silent --max-time 5 "$HEALTH" > /dev/null || fail "$HEALTH is not healthy after deploying $tag"
  local running
  running=$(docker compose --project-name "$PROJECT" --project-directory "$WORK/host/current" \
    --env-file "$WORK/host/current/.env" -f "$WORK/host/current/docker-compose.yml" ps api --format '{{.Image}}')
  [ "$running" = "$IMAGE:$expect_tag" ] || fail "running image is '$running', expected $IMAGE:$expect_tag"
  grep -q "deployed-tag=$expect_tag" "$WORK/deploy-$tag.log" || fail "the script did not report deployed-tag=$expect_tag"
  echo "   ok: $expect_tag running and healthy"
}

deploy sha-good1 0 sha-good1
deploy sha-good2 0 sha-good2
deploy sha-broken 1 sha-good2
[ -d "$WORK/host/failed" ] || fail "the failed bundle was not kept for diagnosis"
deploy sha-good1 0 sha-good1

echo "PASS${SERVICE:+ [$SERVICE]}: render, deploy, update, rollback on a failed health check, and redeploy after the rollback"
