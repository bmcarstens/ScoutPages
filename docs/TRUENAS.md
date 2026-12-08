# Deploying ScoutPages on TrueNAS

This guide puts ScoutPages on a TrueNAS SCALE server, with the code on GitHub (or another git host). GitHub builds
a Docker image every time you push, and TrueNAS runs it as an app. Your database, documents and sign-in keys live on
a ZFS dataset, where TrueNAS snapshots can protect them.

```
 your computer ──push──▶ GitHub ──Actions build──▶ ghcr.io/<owner>/scoutpages
                                                         │ pull
 people ──https──▶ reverse proxy (TLS) ──▶ TrueNAS app :30080 ──▶ /mnt/<pool>/apps/scoutpages/{db,storage,keys}
```

**You need:**
- TrueNAS SCALE 24.10 ("Electric Eel") or later. These versions run apps with Docker and can install an app from a
  Docker Compose YAML.
- A GitHub account.
- A domain name you control, such as `scouts.example.org`, so people can reach the site with HTTPS.
- Optionally, an email relay (SMTP, SendGrid or Mailgun) so the site can send email.

---

## 1. Put the code on GitHub

From the project folder on your computer:

```bash
git init
git add .
git commit -m "ScoutPages"
git branch -M main
git remote add origin https://github.com/OWNER/scoutpages.git   # create the empty repository on GitHub first
git push -u origin main
```

`.gitignore` already leaves out local data, `.env` (your secrets), build output and backups. Never commit `.env`.

### Image builds

`.github/workflows/docker-publish.yml` builds the image for both `amd64` and `arm64` on every push to `main`, and
publishes it to GitHub Container Registry:

| You push | Image tags |
|---|---|
| a commit to `main` | `ghcr.io/OWNER/scoutpages:latest` and `:sha-<commit>` |
| a tag `v1.2.0` (`git tag v1.2.0 && git push --tags`) | `:1.2.0` and `:1.2` |
| a pull request | built to check it, not published |

Watch the build under the repository's **Actions** tab. The first build takes about 10 minutes, later ones are
faster.

### Let TrueNAS pull the image

New packages on GitHub are **private**. Choose one:
- **Public image (simplest):** on GitHub, open your profile → **Packages** → **scoutpages** → **Package settings** →
  **Change visibility** → Public. The image contains no secrets; those are set on TrueNAS.
- **Private image:** create a GitHub personal access token (classic) with only the `read:packages` scope. Then, on
  TrueNAS versions that have it, add a registry under **Apps → Configuration → Manage Docker Registries** (the exact
  name varies by version): registry `ghcr.io`, your GitHub user name and the token. Otherwise, use a public image.

### Other git hosts

- **GitLab:** add a CI job that runs `docker buildx build -f docker/Dockerfile --push -t registry.gitlab.com/OWNER/scoutpages:latest .`
  and use that image name in step 4.
- **Any git host:** TrueNAS can build the image itself. In the YAML in step 4, replace the `image:` line with:
  ```yaml
      build:
        context: https://github.com/OWNER/scoutpages.git#main
        dockerfile: docker/Dockerfile
  ```
  The repository must be reachable from TrueNAS without signing in. Building on the NAS takes several minutes and
  needs some RAM.

---

## 2. Prepare TrueNAS

1. **Apps pool.** If you haven't used apps before, open **Apps**, choose **Configuration → Choose Pool**, and pick
   a pool.
2. **Dataset for ScoutPages.** In **Datasets**, select your pool (for example `tank`) and **Add Dataset**:
   - Name: `apps/scoutpages`. Create `apps` first if it doesn't exist.
   - Dataset Preset: **Apps**.
3. **Folders and owner.** Open **System → Shell** and run (use your pool's name):
   ```bash
   mkdir -p /mnt/tank/apps/scoutpages/{db,storage,keys}
   chown -R 568:568 /mnt/tank/apps/scoutpages        # 568 = TrueNAS's "apps" user, which the container runs as
   chmod -R 750 /mnt/tank/apps/scoutpages
   ```
4. **Secrets.** Generate them in the same shell and save them in a password manager:
   ```bash
   openssl rand -base64 32     # STORAGE_ENCRYPTION_KEY: encrypts stored documents, including health forms
   ```
   **Keep this key.** Without it, encrypted documents can't be read, and you'll need it again to restore a backup.
   Never change it once documents exist. `JWT_SECRET` can stay blank: the app generates one and keeps it in `keys`.

---

## 3. Choose the site's address and HTTPS

ScoutPages serves plain HTTP on port 8080 inside the container. Put a reverse proxy in front of it for HTTPS. Two
common choices:

### A. Nginx Proxy Manager (on TrueNAS)

1. **Install it.** Install **Nginx Proxy Manager** from **Apps → Discover Apps**.
2. **Free ports 80 and 443.** The TrueNAS web interface already uses them, so do one of these:
   - Move the TrueNAS interface (**System → General Settings → GUI → Settings**: for example HTTP 8081 and
     HTTPS 8443), then give the proxy 80 and 443.
   - Or give the proxy other ports (for example 30443) and have your router forward external 443 to them.
3. **Router.** Forward ports 80 and 443 from the internet to the proxy.
4. **DNS.** Point your domain's DNS record (`scouts.example.org`) at your public IP address, or use dynamic DNS.
5. **Proxy Host.** In Nginx Proxy Manager, add a **Proxy Host**:
   - Domain: `scouts.example.org`
   - Forward to `http`, the TrueNAS IP, port `30080`
   - Turn on **Websockets Support** (live messaging needs it) and **Block Common Exploits**.
   - **SSL** tab: request a Let's Encrypt certificate, with **Force SSL** and **HTTP/2** on.
   - **Advanced** tab: add `client_max_body_size 60m;` so uploads up to `MAX_UPLOAD_MB` (50 MB) get through.

### B. Cloudflare Tunnel (no open ports)

1. Install **Cloudflared** from **Apps → Discover Apps** with your tunnel token.
2. In the Cloudflare dashboard, add a public hostname `scouts.example.org` → service `http://<truenas-ip>:30080`.

Cloudflare provides the certificate. On the free plan, uploads are limited to 100 MB per request.

### Multi-unit sites (`DEPLOYMENT_MODE=multi`)

- **Path addresses** (`https://scouts.example.org/troop-12/`) work with the single host above.
- **Subdomains** (`troop-12.scouts.example.org`) need a wildcard DNS record `*.scouts.example.org` and a wildcard
  certificate. In Nginx Proxy Manager, use a DNS challenge and add both `scouts.example.org` and
  `*.scouts.example.org` to the proxy host.
- **A unit's own domain** (`troop4.com`) is set on that unit's Admin page (Unit tab). Point its DNS at you and add a proxy host
  for `troop4.com` and `www.troop4.com` with its own certificate, forwarding to the same port.

The app reads the forwarded host and protocol headers, so the proxy only needs to pass them, which both options do.

---

## 4. Install the app

1. Open **Apps → Discover Apps**, then the **⋮** menu → **Install via YAML**. On older versions, use **Custom App**
   and fill in the same values in the form.
2. Name it `scoutpages`, and paste the contents of [`docker/docker-compose.truenas.yml`](../docker/docker-compose.truenas.yml).
3. Edit:
   - **`image`:** `ghcr.io/OWNER/scoutpages:latest`, with OWNER in lowercase. Use a version tag (`:1.2.0`) once
     you're set up.
   - **Volumes:** your pool and dataset paths from step 2.
   - **`PUBLIC_URL`:** the HTTPS address from step 3. It's used in emails and social sign-in.
   - **`STORAGE_ENCRYPTION_KEY`:** the key from step 2.
   - **`SITE_NAME`, `TZ`, `DEPLOYMENT_MODE` and the email settings.** Every setting is explained in
     [`.env.example`](../.env.example) and, once the app runs, on **System → Environment**.
4. **Save.** TrueNAS pulls the image and starts it. The app shows **Running**, and the container shows healthy
   after about a minute.
5. Open `https://scouts.example.org`, or `http://<truenas-ip>:30080` before the proxy is ready.
   - **Single unit:** register. The first account gets every role.
   - **Multi-unit:** choose **Create a unit**. The first unit becomes the System Admin unit; then register its first
     account.

Database changes are applied automatically each time the app starts.

### Email and social sign-in

- **Your own mail relay (optional).** The YAML has a commented-out Postfix relay that signs mail with DKIM for your
  domain; see [EMAIL-RELAY.md](EMAIL-RELAY.md).
- **Email.** Set `EMAIL_PROVIDER` to `smtp` with your relay's host, port, user and password (or use SendGrid or
  Mailgun; see `.env.example`). To check it, send yourself an invitation (**Invite**); the email relay settings are shown on
  **System → Environment**.
- **Google, Microsoft and Facebook sign-in.** Create an app with the provider, then set the client ID and secret.
  Register this redirect address with the provider: `PUBLIC_URL` + `/signin-google`, `/signin-microsoft` or
  `/signin-facebook`. A unit with its own domain also needs its domain's `/signin-…` address registered.
- **Sign in with Apple** (needs an Apple Developer account). In Certificates, Identifiers & Profiles: register an App ID
  with Sign in with Apple, then a Services ID for the website (its identifier is `AUTH_APPLE_CLIENT_ID`), turn on Sign in
  with Apple for it with your domain and the return URL `PUBLIC_URL` + `/signin-apple` (HTTPS only), and create a key
  with Sign in with Apple. Set `AUTH_APPLE_TEAM_ID`, `AUTH_APPLE_KEY_ID`, and `AUTH_APPLE_PRIVATE_KEY` (the .p8 file's
  contents on one line, with `
` for its line breaks). Members can choose to hide their email: Apple then gives a
  private relay address, which only gets your mail once your sending domain is registered under Sign in with Apple's
  email sources.

---

## 5. Updates

1. **Publish an update.** Push to `main` for `:latest`, or tag a release (`git tag v1.3.0 && git push --tags`).
   Wait for the **Actions** build to finish.
2. **Take a snapshot first.** In **Datasets**, select `apps/scoutpages` → **Create Snapshot**.
3. **Deploy it on TrueNAS.** Open **Apps → Installed → scoutpages → Edit**:
   - With a version tag: change the tag (`:1.3.0`) and **Save**.
   - With `:latest`: just **Save**. `pull_policy: always` fetches the new image when the app is redeployed.
4. The app restarts and updates its database by itself. If something goes wrong, roll back the snapshot and switch
   back to the previous tag.

---

## 6. Backups

All of the site's data is in the dataset: `db` (SQLite), `storage` (documents, images and icons, in one folder per
unit) and `keys` (sign-in keys).

- **Snapshots.** **Data Protection → Periodic Snapshot Tasks**: snapshot `apps/scoutpages` every hour or day, and
  keep them for a few weeks.
- **Off-site copies.** Use **Replication Tasks** to another TrueNAS, or **Cloud Sync Tasks** (Backblaze B2, S3 and
  others).
- **Outside the NAS.** Keep the app's YAML and especially `STORAGE_ENCRYPTION_KEY` in a password manager.
- **Restore.** Stop the app, roll back the snapshot (or copy `db`, `storage` and `keys` back), keep the same
  `STORAGE_ENCRYPTION_KEY`, and start the app.

Using PostgreSQL, MySQL or SQL Server instead of SQLite? The app YAML has an optional database service for each at the
bottom: uncomment one, its `depends_on` line and its `DATABASE_PROVIDER` / `DATABASE_CONNECTION_STRING` lines, and set
the passwords. Its folder (`postgres`, `mysql` or `mssql`) sits in the same dataset, so the snapshots above cover it
(for a consistent copy, stop the app before the snapshot or also keep a regular dump). To use a database server you
already run elsewhere, just set `DATABASE_PROVIDER` and `DATABASE_CONNECTION_STRING` (examples in `.env.example`).

---

## Troubleshooting

| Symptom | What to check |
|---|---|
| The app won't start; the log shows `Permission denied` under `/data` | The folders must belong to 568: `chown -R 568:568 /mnt/tank/apps/scoutpages`. Or set the YAML's `user:` to the folders' owner. |
| `manifest unknown` or `denied` when pulling | The image name is wrong, OWNER isn't lowercase, the Actions build hasn't finished, or the package is still private (step 1). |
| The page loads, but links in emails point to the wrong address | Set `PUBLIC_URL` to the HTTPS address and save. |
| Live messages don't update until you refresh | Turn on WebSockets in the proxy (Nginx Proxy Manager: **Websockets Support**). |
| Large uploads fail (413) | Raise the proxy's limit (`client_max_body_size 60m;`) and keep `MAX_UPLOAD_MB` below it. |
| Everyone is signed out after an update | The `keys` volume isn't mapped, so new keys were made. Map it as in the YAML. |
| Documents won't open after a restore | `STORAGE_ENCRYPTION_KEY` is different from the one used to store them. |
| See what's happening | **Apps → Installed → scoutpages → Workloads →** the container's **logs** icon. The health check is `http://<truenas-ip>:30080/healthz`. |
