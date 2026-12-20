# SWIFTCORE STUDIO

**Windows 11 Swift Analysis & Quality Workspace — Preview 0.1.1**

This private repository contains the source snapshot and Windows CI pipeline for SwiftCore Studio.

## Build

The `Windows Build & Installer` GitHub Actions workflow:
1. Sets up the pinned .NET 10 SDK.
2. Extracts the source snapshot.
3. Publishes the WinUI 3 app for Windows x64.
4. Packages the published app with Inno Setup.
5. Uploads `SwiftCoreStudioSetup.exe` as a workflow artifact.

Run it from **Actions → Windows Build & Installer → Run workflow**, or push a new source snapshot.

## Important limits

- The current preview is a source-analysis and Swift Package build/test foundation.
- iOS app builds, XCTest on iOS Simulator, and physical-device testing require macOS and Xcode.
- The installer is not code-signed yet. A production release needs a trusted code-signing certificate.
- Do not run build/test commands on untrusted Swift packages: package manifests and plugins can execute code.

See `README_TR.md` inside the source archive for the detailed Turkish project notes.
