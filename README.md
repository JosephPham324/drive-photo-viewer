# Google Drive Headless Photo Gallery

A production-ready, zero-dependency photo gallery solution that uses **Google Drive as a headless image database**. The architecture pairs a static **GitHub Pages** frontend with a high-performance **.NET 8 Minimal API** proxy hosted behind **Nginx** and **systemd** on an **AWS Lightsail** Ubuntu server.

---

## Architecture Overview

```
+-------------------------------------------------------------+
|                     Google Drive Folder                     |
|  - Images stored in a public/shared folder                 |
|  - Tagging via descriptions (#hashtags or comma-separated)  |
+-------------------------------------------------------------+
                               ^
                               | Google Drive REST API v3
                               | (cached for 5 minutes)
+-------------------------------------------------------------+
|                AWS Lightsail (Ubuntu Server)               |
|                                                             |
|  [Nginx Reverse Proxy :443 (SSL)]                           |
|    - Rate limiting: 10 req/s per IP (burst 20)              |
|    - Terminating TLS / Let's Encrypt                        |
|                     | proxy_pass :5050                      |
|                     v                                       |
|  [DriveGalleryApi: .NET 8 Minimal API]                      |
|    - GET  /api/drive-gallery       (5-min in-memory cache)   |
|    - POST /api/drive-gallery/invalidate (X-Admin-Secret)   |
|    - GET  /health                  (system health check)    |
|    - Managed by systemd (drive-gallery.service)             |
+-------------------------------------------------------------+
                               ^
                               | REST JSON
                               | Strict CORS
+-------------------------------------------------------------+
|            Static Frontend (GitHub Pages)                   |
|  - Zero-dependency: HTML5, CSS3, Vanilla JS (ES6+)          |
|  - Shimmer skeleton loading placeholders                    |
|  - Auto-generated tag navigation & real-time search         |
|  - Responsive aspect-ratio grid & touch-enabled lightbox    |
|  - Direct CDN thumbnail (s600) & full-res (s1600) rendering |
+-------------------------------------------------------------+
```

---

## Project Structure

```
drive-photo-viewer/
├── backend/
│   ├── DriveGalleryApi/
│   │   ├── Models/
│   │   │   ├── DriveFileDto.cs
│   │   │   ├── GoogleDriveApiResponse.cs
│   │   │   └── GoogleDriveOptions.cs
│   │   ├── Services/
│   │   │   ├── IGoogleDriveService.cs
│   │   │   ├── GoogleDriveService.cs
│   │   │   ├── GoogleDriveApiException.cs
│   │   │   └── TagParser.cs
│   │   ├── Program.cs
│   │   ├── DriveGalleryApi.csproj
│   │   ├── appsettings.json
│   │   └── appsettings.Example.json
│   └── DriveGalleryApi.Tests/
│       ├── TagParserTests.cs
│       ├── GoogleDriveServiceTests.cs
│       └── ApiEndpointsIntegrationTests.cs
├── deployment/
│   ├── drive-gallery.service
│   ├── nginx-drive-gallery.conf
│   ├── appsettings.Production.json.example
│   └── deploy.sh
├── frontend/
│   ├── index.html
│   ├── styles.css
│   └── app.js
└── README.md
```

---

## 1. Quick Local Run (Docker or .NET)

You can run the entire solution locally either via **Docker Compose** or directly using the **.NET 8 SDK**.

> [!TIP]
> **Zero-Setup Mock Mode**: If `GoogleDrive:ApiKey` is left empty in `Development` mode, the API automatically serves a high-quality set of sample photos with tags, dimensions, and full-res views so you can test the entire UI immediately without setting up Google Cloud Console credentials first!

### Option A: Running with Docker Compose

1. *(Optional)* Edit `.env` to supply your Google Drive credentials or leave them blank to test with sample photos:
   ```bash
   cp .env.example .env
   ```

2. Build and run both the API (`:5050`) and static frontend (`:5500`):
   ```bash
   docker compose up --build
   ```

3. Open **`http://localhost:5500`** in your browser!

To stop containers:
```bash
docker compose down
```

---

### Option B: Running Directly with .NET 8 SDK & Python

#### On Windows (PowerShell):
```powershell
.\run-local.ps1
```

#### On Linux / macOS (Bash):
```bash
chmod +x run-local.sh
./run-local.sh
```

#### Manual Step-by-Step:
1. Start the API:
   ```bash
   cd backend/DriveGalleryApi
   dotnet run --urls http://localhost:5050
   ```
2. In a separate terminal, serve the frontend:
   ```bash
   cd frontend
   python -m http.server 5500
   ```
3. Open `http://localhost:5500` in your browser.

---

## 2. Google Drive & Cloud Console Setup (For Live Data)

### Step 1: Create a Google Cloud Project & Enable Drive API
1. Navigate to the [Google Cloud Console](https://console.cloud.google.com/).
2. Create a new project (e.g., `drive-photo-gallery`).
3. Open **APIs & Services** > **Library**.
4. Search for **Google Drive API** and click **Enable**.

### Step 2: Generate and Restrict an API Key
1. Go to **APIs & Services** > **Credentials**.
2. Click **Create Credentials** > **API Key**. Copy the generated key.
3. Click on the newly created key to configure restrictions:
   - **API restrictions**: Select **Restrict key** and choose only **Google Drive API**.
   - Click **Save**.

### Step 3: Create & Share the Drive Folder
1. Go to [Google Drive](https://drive.google.com/).
2. Create a dedicated folder for your gallery (e.g., `Public Photo Gallery`).
3. Right-click the folder > **Share** > change General access to **Anyone with the link can view** (Role: **Viewer**).
4. Copy the folder URL. The URL format is:
   ```
   https://drive.google.com/drive/folders/1a2b3c4d5e6f7g8h9i0j_EXAMPLE
   ```
   Your `FolderId` is the string after `/folders/` (`1a2b3c4d5e6f7g8h9i0j_EXAMPLE`).

### Step 4: Tagging Photos in Google Drive
When you upload images into the folder, you can tag them directly in the **Description** field in Google Drive:
- **Hashtags format**: `#nature #travel #sunset #mountains`
- **Comma-separated format**: `nature, travel, sunset, mountains`
- **Prefix format**: `Tags: nature, travel`

The API parser automatically extracts, normalizes, and groups these tags for frontend filtering.

---

## 3. AWS Lightsail & Nginx Deployment

### Step 1: Prepare the Lightsail Ubuntu Instance
Connect to your Lightsail instance via SSH:
```bash
sudo apt update && sudo apt upgrade -y
sudo apt install -y nginx curl rsync
```

*(Optional: If deploying framework-dependent binaries, install the .NET 8 runtime)*:
```bash
sudo apt install -y dotnet-runtime-8.0
```

### Step 2: Configure Production Settings
Create the application directory:
```bash
sudo mkdir -p /var/www/drive-gallery
```

Create `/var/www/drive-gallery/appsettings.Production.json`:
```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "GoogleDrive": {
    "ApiKey": "AIzaSyYOUR_PRODUCTION_GOOGLE_DRIVE_API_KEY",
    "FolderId": "YOUR_PRODUCTION_GOOGLE_DRIVE_FOLDER_ID",
    "AdminSecret": "GENERATE_A_SECURE_RANDOM_SECRET_KEY"
  },
  "Cors": {
    "AllowedOrigins": [
      "https://<username>.github.io"
    ]
  }
}
```
Secure permissions on the production settings file:
```bash
sudo chown www-data:www-data /var/www/drive-gallery/appsettings.Production.json
sudo chmod 600 /var/www/drive-gallery/appsettings.Production.json
```

### Step 3: Configure Systemd Service
Copy `deployment/drive-gallery.service` to `/etc/systemd/system/drive-gallery.service`:
```bash
sudo cp deployment/drive-gallery.service /etc/systemd/system/drive-gallery.service
sudo systemctl daemon-reload
sudo systemctl enable drive-gallery
```

### Step 4: Configure Nginx & SSL
1. In `/etc/nginx/nginx.conf`, ensure the rate limit zone is defined inside the `http { ... }` block:
   ```nginx
   http {
       ...
       limit_req_zone $binary_remote_addr zone=drive_gallery_limit:10m rate=10r/s;
       ...
   }
   ```

2. Add the reverse proxy location block to your server configuration (e.g. `/etc/nginx/sites-available/api.yourdomain.com` or include `deployment/nginx-drive-gallery.conf`):
   ```nginx
   server {
       listen 443 ssl http2;
       server_name api.yourdomain.com;

       ssl_certificate /etc/letsencrypt/live/api.yourdomain.com/fullchain.pem;
       ssl_certificate_key /etc/letsencrypt/live/api.yourdomain.com/privkey.pem;

       location /api/drive-gallery {
           limit_req zone=drive_gallery_limit burst=20 nodelay;
           limit_req_status 429;

           proxy_pass http://127.0.0.1:5050;
           proxy_http_version 1.1;
           proxy_set_header Upgrade $http_upgrade;
           proxy_set_header Connection keep-alive;
           proxy_set_header Host $host;
           proxy_set_header X-Real-IP $remote_addr;
           proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
           proxy_set_header X-Forwarded-Proto $scheme;
       }

       location /health {
           proxy_pass http://127.0.0.1:5050/health;
           proxy_http_version 1.1;
           proxy_set_header Host $host;
           proxy_set_header X-Real-IP $remote_addr;
           proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
           proxy_set_header X-Forwarded-Proto $scheme;
       }
   }
   ```

3. Obtain an SSL certificate using Certbot:
   ```bash
   sudo apt install -y certbot python3-certbot-nginx
   sudo certbot --nginx -d api.yourdomain.com
   sudo nginx -t && sudo systemctl reload nginx
   ```

### Step 5: Automated Deployment Script
Use `deployment/deploy.sh` to publish and restart the service in one command:
```bash
sudo ./deployment/deploy.sh --self-contained
```
The script will:
1. Publish a single-file, compressed `linux-x64` binary.
2. Safely sync binaries to `/var/www/drive-gallery` without touching `appsettings.Production.json`.
3. Set proper `www-data` ownership.
4. Restart the `drive-gallery` systemd service.
5. Execute an immediate health check against `http://127.0.0.1:5050/health`.

---

## 4. Cache Invalidation Workflow

Responses from Google Drive are cached in `IMemoryCache` for **5 minutes** to ensure ultra-fast response times and prevent exhausting Google API quotas.

Whenever you upload or delete photos in Google Drive, you can **bust the cache immediately** without restarting the service:

```bash
curl -i -X POST https://api.yourdomain.com/api/drive-gallery/invalidate \
  -H "X-Admin-Secret: YOUR_PRODUCTION_ADMIN_SECRET"
```

**Expected Response**:
```json
{
  "message": "Drive gallery cache invalidated successfully.",
  "timestamp": "2026-11-30T10:00:00.0000000+00:00"
}
```

If the `X-Admin-Secret` is missing or invalid, the API returns `401 Unauthorized`.

---

## 5. CI/CD Deployment (GitHub Actions)

The repository includes [`.github/workflows/ci-cd.yml`](.github/workflows/ci-cd.yml), which runs on every push/PR to `main`:

1. **`test`**: Restores, builds, and runs all xUnit tests in `DriveGalleryApi.Tests`.
2. **`deploy-backend`** *(on `main`)*: Publishes a self-contained `linux-x64` .NET 8 binary on the runner, syncs it to `/var/www/drive-gallery` on AWS Lightsail via SSH, restarts `drive-gallery.service`, and verifies `http://127.0.0.1:5050/health`.
3. **`deploy-frontend`** *(after `deploy-backend`)*: Stages `frontend/`, injects `API_BASE_URL` into `config.js`, and deploys to **GitHub Pages**.

### Required Repository Configuration

- **Secrets** (**Settings > Secrets and variables > Actions > Secrets**):
  - `LIGHTSAIL_HOST` — Static IP or domain of your Lightsail instance
  - `LIGHTSAIL_USER` — SSH username (e.g., `ubuntu`)
  - `LIGHTSAIL_SSH_KEY` — Private SSH key (PEM) for Lightsail
  - `LIGHTSAIL_PORT` *(optional)* — SSH port (defaults to `22`)
- **Variables** (**Settings > Secrets and variables > Actions > Variables**):
  - `API_BASE_URL` — Public **HTTPS** URL of your Nginx reverse proxy (e.g., `https://api.yourdomain.com`). Must be HTTPS because GitHub Pages is served over HTTPS and browsers block mixed-content HTTP requests.
- **GitHub Pages** (**Settings > Pages**):
  - Set **Source** to **GitHub Actions**.
- **Verify CORS**:
  - Ensure your GitHub Pages origin (e.g. `https://<username>.github.io`) is listed in `Cors:AllowedOrigins` in `/var/www/drive-gallery/appsettings.Production.json` on your Lightsail server.

---

## 6. Security & Production Checklist

| Category | Measure Implemented |
|---|---|
| **Credential Security** | `ApiKey`, `FolderId`, and `AdminSecret` stored in environment variables / `appsettings.Production.json` with `600` file permissions. Zero hardcoded secrets. |
| **Log Sanitization** | `GoogleDriveService` automatically redacts API keys (`key=[REDACTED]`) before logging failed upstream URLs. |
| **Error Masking** | 502 Bad Gateway responses return generic messages to clients without leaking stack traces or Google API error payloads. |
| **Timing Attack Protection** | `CryptographicOperations.FixedTimeEquals` used for constant-time `X-Admin-Secret` validation. |
| **CORS** | Strict policy allowing only `GET` and `OPTIONS` from configured GitHub Pages origins. |
| **System Hardening** | Systemd unit runs as unprivileged user `www-data` with `ProtectSystem=full`, `ProtectHome=true`, and `NoNewPrivileges=true`. |
| **Rate Limiting** | Nginx `limit_req` zone restricts requests to 10 req/s per client IP with burst protection. |
| **Direct CDN Delivery** | Images served directly through Google's high-performance content delivery network (`lh3.googleusercontent.com/d/{id}=s600` and `=s1600`) without proxying heavy image bytes through the server. |
