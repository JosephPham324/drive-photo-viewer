# ==============================================================================
# Helper Script to Run Drive Gallery Locally on Windows (without Docker)
# ==============================================================================

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " Starting Drive Gallery locally (.NET 8 + Static Frontend) " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Start Backend API
Write-Host "--> Launching backend API on http://localhost:5050..." -ForegroundColor Green
$backendProcess = Start-Process -FilePath "dotnet" `
    -ArgumentList "run --project backend/DriveGalleryApi --urls http://localhost:5050" `
    -PassThru

# 2. Open frontend
Start-Sleep -Seconds 3

# Check if Python is available to serve frontend or open directly in browser
if (Get-Command python -ErrorAction SilentlyContinue) {
    Write-Host "--> Launching static frontend server on http://localhost:5500..." -ForegroundColor Green
    Start-Process "http://localhost:5500"
    Set-Location frontend
    python -m http.server 5500
} else {
    Write-Host "--> Opening frontend/index.html in default browser..." -ForegroundColor Green
    Start-Process "frontend/index.html"
    Write-Host "Backend API is running (PID: $($backendProcess.Id)). Press Ctrl+C in this terminal to stop." -ForegroundColor Yellow
    Wait-Process -Id $backendProcess.Id
}
