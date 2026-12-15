#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
#
# Builds the demo and runs it headless (MAUI NT's headless platform): it drives the viewer (sidebar panels, search,
# form filling, editing tools, redaction, menus, real pointer and keyboard input, the dark theme, the phone layout),
# writes PNGs to the folder (default artifacts/snapshots) and exits with 0 when every check passed.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:-$root/artifacts/snapshots}"
dotnet build "$root/samples/PdfViewerDemo" -c Debug -v:q -nologo
dll="$root/samples/PdfViewerDemo/bin/Debug/net10.0/PdfViewerDemo.dll"
MAUINT_PLATFORM=headless PDFVIEWER_SNAPSHOTS="$out" dotnet "$dll"
