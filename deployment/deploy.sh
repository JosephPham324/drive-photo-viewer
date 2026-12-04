#!/usr/bin/env bash
# ==============================================================================
# Deployment Script for DriveGalleryApi on AWS Lightsail (Ubuntu)
# ==============================================================================
# Usage:
#   sudo ./deploy.sh [--self-contained | --framework-dependent]
# ==============================================================================

set -euo pipefail

# Configuration
APP_NAME="DriveGalleryApi"
SERVICE_NAME="drive-gallery"
INSTALL_DIR="/var/www/drive-gallery"
TEMP_PUBLISH_DIR="/tmp/drive-gallery-publish"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PROJECT_PATH="${REPO_ROOT}/backend/DriveGalleryApi/DriveGalleryApi.csproj"
SERVICE_FILE="${SCRIPT_DIR}/drive-gallery.service"
APP_USER="www-data"
APP_GROUP="www-data"

# Default to self-contained build for portability on fresh Lightsail instances
SELF_CONTAINED=true

# Parse arguments
while [[ $# -gt 0 ]]; do
  case $1 in
    --self-contained)
      SELF_CONTAINED=true
      shift
      ;;
    --framework-dependent)
      SELF_CONTAINED=false
      shift
      ;;
    -h|--help)
      echo "Usage: sudo ./deploy.sh [OPTIONS]"
      echo "Options:"
      echo "  --self-contained        Publish as self-contained binary (default, no .NET runtime required)"
      echo "  --framework-dependent   Publish as framework-dependent binary (requires dotnet-runtime-8.0)"
      exit 0
      ;;
    *)
      echo "Unknown parameter: $1"
      exit 1
      ;;
  esac
done

# Check root privileges
if [[ $EUID -ne 0 ]]; then
   echo "[ERROR] This script must be run as root (or with sudo)." 
   exit 1
fi

echo "=========================================================="
echo " Starting deployment of ${APP_NAME}..."
echo " Self-contained: ${SELF_CONTAINED}"
echo " Install path:   ${INSTALL_DIR}"
echo "=========================================================="

# 1. Clean temp build folder
rm -rf "${TEMP_PUBLISH_DIR}"
mkdir -p "${TEMP_PUBLISH_DIR}"

# 2. Build and publish .NET 8 application
echo "--> Publishing ${APP_NAME} for linux-x64..."
if [[ "${SELF_CONTAINED}" == "true" ]]; then
    dotnet publish "${PROJECT_PATH}" \
        -c Release \
        -r linux-x64 \
        --self-contained true \
        -p:PublishSingleFile=true \
        -p:EnableCompressionInSingleFile=true \
        -o "${TEMP_PUBLISH_DIR}"
else
    dotnet publish "${PROJECT_PATH}" \
        -c Release \
        -r linux-x64 \
        --self-contained false \
        -o "${TEMP_PUBLISH_DIR}"
fi

# 3. Ensure target directory exists
mkdir -p "${INSTALL_DIR}"

# 4. Preserve existing appsettings.Production.json if it exists
if [[ -f "${INSTALL_DIR}/appsettings.Production.json" ]]; then
    echo "--> Preserving existing appsettings.Production.json..."
    cp "${INSTALL_DIR}/appsettings.Production.json" "${TEMP_PUBLISH_DIR}/appsettings.Production.json"
fi

# 5. Stop service if running
if systemctl is-active --quiet "${SERVICE_NAME}"; then
    echo "--> Stopping running service: ${SERVICE_NAME}..."
    systemctl stop "${SERVICE_NAME}"
fi

# 6. Copy new binaries to target directory
echo "--> Syncing files to ${INSTALL_DIR}..."
rsync -av --delete --exclude='appsettings.Production.json' --exclude='data/' "${TEMP_PUBLISH_DIR}/" "${INSTALL_DIR}/"
if [[ -f "${TEMP_PUBLISH_DIR}/appsettings.Production.json" ]]; then
    cp "${TEMP_PUBLISH_DIR}/appsettings.Production.json" "${INSTALL_DIR}/appsettings.Production.json"
fi

# Clean up temp publish
rm -rf "${TEMP_PUBLISH_DIR}"

# 7. Set file permissions
echo "--> Setting permissions for ${APP_USER}:${APP_GROUP}..."
chown -R "${APP_USER}:${APP_GROUP}" "${INSTALL_DIR}"
chmod 755 "${INSTALL_DIR}"
if [[ -f "${INSTALL_DIR}/${APP_NAME}" ]]; then
    chmod +x "${INSTALL_DIR}/${APP_NAME}"
fi

# 8. Setup or update systemd unit
if [[ -f "${SERVICE_FILE}" ]]; then
    echo "--> Updating systemd service file..."
    cp "${SERVICE_FILE}" "/etc/systemd/system/${SERVICE_NAME}.service"
    systemctl daemon-reload
    systemctl enable "${SERVICE_NAME}"
fi

# 9. Start service
echo "--> Starting ${SERVICE_NAME}..."
systemctl start "${SERVICE_NAME}"

# 10. Verification
echo "--> Waiting for application to initialize..."
sleep 3

if systemctl is-active --quiet "${SERVICE_NAME}"; then
    echo "[SUCCESS] Service ${SERVICE_NAME} is active and running!"
    # Perform health check
    if curl -sSf http://127.0.0.1:5050/health > /dev/null 2>&1; then
        echo "[SUCCESS] Health check passed: http://127.0.0.1:5050/health returned 200 OK."
    else
        echo "[WARNING] Health check endpoint did not return 200. Check logs: journalctl -u ${SERVICE_NAME} -n 30"
    fi
else
    echo "[ERROR] Service ${SERVICE_NAME} failed to start."
    echo "Check logs: journalctl -u ${SERVICE_NAME} -n 50 --no-pager"
    exit 1
fi

echo "=========================================================="
echo " Deployment completed successfully!"
echo "=========================================================="
