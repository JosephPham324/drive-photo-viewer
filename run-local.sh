#!/usr/bin/env bash
# ==============================================================================
# Helper Script to Run Drive Gallery Locally on macOS / Linux
# ==============================================================================

set -e

echo "--> Starting .NET 8 Backend API on http://localhost:5050..."
dotnet run --project backend/DriveGalleryApi --urls http://localhost:5050 &
BACKEND_PID=$!

cleanup() {
    echo "--> Stopping backend API (PID: $BACKEND_PID)..."
    kill "$BACKEND_PID" 2>/dev/null || true
}
trap cleanup EXIT INT TERM

sleep 3

echo "--> Starting frontend static server on http://localhost:5500..."
cd frontend
python3 -m http.server 5500
