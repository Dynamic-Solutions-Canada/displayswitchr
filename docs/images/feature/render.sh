#!/usr/bin/env bash
# Draws the README's Home Assistant feature image (docs/images/home-assistant-feature.png) from home-assistant.html,
# the app icon and the two Home Assistant screenshots, in Playwright's Chromium in Docker (nothing installed on the
# host). Uses the Noto Sans fonts devkit's hero downloads (npm run hero fetches them into ~/.cache/devkit/fonts).
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
fonts="${DEVKIT_FONTS_DIR:-$HOME/.cache/devkit/fonts}"
playwright_version="1.65.2"

if [[ ! -f "$fonts/NotoSans-Regular.ttf" || ! -f "$fonts/NotoSans-Bold.ttf" ]]; then
    echo "Noto Sans is missing from $fonts; run: external/winui-app-kit/scripts/devkit hero --fetch-fonts" >&2
    exit 1
fi

# Stage the page with everything it loads, so the container sees one folder.
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
cp "$here/home-assistant.html" "$stage/index.html"
cp "$repo/assets/generated/icon-256.png" "$stage/"
cp "$repo/docs/images/home-assistant-dashboard.png" "$repo/docs/images/home-assistant-device.png" "$stage/"
mkdir "$stage/fonts"
cp "$fonts/NotoSans-Regular.ttf" "$fonts/NotoSans-Bold.ttf" "$stage/fonts/"

cat > "$stage/render.mjs" <<'EOF'
import { chromium } from "playwright";
const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1366, height: 768 }, deviceScaleFactor: 2 });
await page.goto("file:///page/index.html");
await page.evaluate(() => document.fonts.ready);
await page.screenshot({ path: "/page/out.png" });
await browser.close();
EOF

docker run --rm --memory=2g --memory-swap=2g --ipc=host --user "$(id -u):$(id -g)" -e HOME=/tmp \
    -v "$stage:/page" -w /tmp "mcr.microsoft.com/playwright:v$playwright_version-noble" \
    sh -c "npm i -s --no-audit --no-fund playwright@$playwright_version >/dev/null 2>&1 && cp /page/render.mjs . && node render.mjs"

cp "$stage/out.png" "$repo/docs/images/home-assistant-feature.png"
echo "Wrote docs/images/home-assistant-feature.png"
