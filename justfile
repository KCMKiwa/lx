app := "build/lx.app"

# Build a release binary.
build:
    swift build -c release

# Assemble lx.app, sign it ad hoc, install it into ~/Applications and start it.
install: build
    rm -rf {{app}}
    mkdir -p {{app}}/Contents/MacOS
    cp "$(swift build -c release --show-bin-path)/lx" {{app}}/Contents/MacOS/lx
    cp Info.plist {{app}}/Contents/Info.plist
    mkdir -p {{app}}/Contents/Resources
    xcrun actool assets/AppIcon.icon --compile {{app}}/Contents/Resources \
        --platform macosx --minimum-deployment-target 26.0 --app-icon AppIcon \
        --output-partial-info-plist /dev/null >/dev/null
    codesign --force --sign - {{app}}
    pkill -x lx || true
    mkdir -p ~/Applications
    rm -rf ~/Applications/lx.app
    cp -R {{app}} ~/Applications/lx.app
    open ~/Applications/lx.app

# Set the version, bump the build number, commit and tag, e.g. `just release 0.2.0`.
release version:
    #!/usr/bin/env bash
    set -euo pipefail
    [[ "{{version}}" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "version must be X.Y.Z" >&2; exit 1; }
    [[ -z "$(git status --porcelain)" ]] || { echo "working tree not clean" >&2; exit 1; }
    ! git rev-parse -q --verify "refs/tags/v{{version}}" >/dev/null || { echo "tag v{{version}} exists" >&2; exit 1; }
    just check
    build=$(/usr/libexec/PlistBuddy -c "Print :CFBundleVersion" Info.plist)
    # sed, not PlistBuddy, which reindents the whole file.
    sed -i '' -e "/CFBundleShortVersionString/{n;s|<string>.*</string>|<string>{{version}}</string>|;}" \
        -e "/<key>CFBundleVersion</{n;s|<string>.*</string>|<string>$((build + 1))</string>|;}" Info.plist
    git commit -qm "release {{version}}" Info.plist
    git tag "v{{version}}"
    echo "tagged v{{version}} (build $((build + 1)))"

test:
    swift test

lint:
    swift format lint --strict --recursive Package.swift Sources Tests

# Format Swift and Markdown.
fmt:
    swift format --in-place --recursive Package.swift Sources Tests
    rumdl fmt .

# Everything that must pass before a commit.
check: lint
    rumdl check .
    swift test
