#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT_DIR="$ROOT_DIR/ListsAdministratorApp"
PROJECT_FILE="$PROJECT_DIR/ListsAdministratorApp.csproj"
APP_NAME="ListsAdministratorApp"
APP_DIR="$ROOT_DIR/dist/$APP_NAME.app"
PUBLISH_DIR="$ROOT_DIR/dist/publish"

ARCH="$(uname -m)"
case "$ARCH" in
  arm64)
    RID="osx-arm64"
    ;;
  x86_64)
    RID="osx-x64"
    ;;
  *)
    echo "Unsupported architecture: $ARCH"
    exit 1
    ;;
esac

echo "Publishing $APP_NAME for $RID..."
rm -rf "$PUBLISH_DIR" "$APP_DIR"
dotnet publish "$PROJECT_FILE" -c Release -r "$RID" --self-contained true -o "$PUBLISH_DIR"

mkdir -p "$APP_DIR/Contents/MacOS" "$APP_DIR/Contents/Resources"

cat > "$APP_DIR/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>$APP_NAME</string>
  <key>CFBundleDisplayName</key>
  <string>$APP_NAME</string>
  <key>CFBundleIdentifier</key>
  <string>com.seosgamer93.$APP_NAME</string>
  <key>CFBundleVersion</key>
  <string>1.0.0</string>
  <key>CFBundleShortVersionString</key>
  <string>1.0.0</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleExecutable</key>
  <string>$APP_NAME</string>
  <key>NSHighResolutionCapable</key>
  <true/>
</dict>
</plist>
EOF

cp -R "$PUBLISH_DIR"/. "$APP_DIR/Contents/MacOS/"

if [[ -f "$APP_DIR/Contents/MacOS/$APP_NAME" ]]; then
  chmod +x "$APP_DIR/Contents/MacOS/$APP_NAME"
fi

echo "Created app bundle at: $APP_DIR"
echo "You can open it with: open \"$APP_DIR\""
